using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Authenticated game datagrams, using Windows CNG AES-256-GCM. One random nonce per send.
sealed class GameCipher : IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Info {
        public int size,version;
        public IntPtr nonce;
        public int nonceSize;
        public IntPtr aad;
        public int aadSize;
        public IntPtr tag;
        public int tagSize;
        public IntPtr context;
        public int contextSize,processed;
        public long data;
        public int flags;
    }
    [DllImport("bcrypt.dll", CharSet=CharSet.Unicode)]
    static extern int BCryptOpenAlgorithmProvider(out IntPtr h,string name,string provider,int flags);
    [DllImport("bcrypt.dll", CharSet=CharSet.Unicode)]
    static extern int BCryptSetProperty(IntPtr h,string name,byte[] value,int length,int flags);
    [DllImport("bcrypt.dll")]
    static extern int BCryptGenerateSymmetricKey(IntPtr alg,out IntPtr key,IntPtr buffer,int size,byte[] secret,int length,int flags);
    [DllImport("bcrypt.dll")]
    static extern int BCryptEncrypt(IntPtr key,byte[] input,int n,ref Info info,IntPtr iv,int ivSize,[Out] byte[] output,int length,out int written,int flags);
    [DllImport("bcrypt.dll")]
    static extern int BCryptDecrypt(IntPtr key,byte[] input,int n,ref Info info,IntPtr iv,int ivSize,[Out] byte[] output,int length,out int written,int flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDestroyKey(IntPtr key);
    [DllImport("bcrypt.dll")] static extern int BCryptCloseAlgorithmProvider(IntPtr alg,int flags);
    readonly RandomNumberGenerator rng=RandomNumberGenerator.Create();
    IntPtr alg,key;
    public GameCipher(string secret) {
        try {
            var bytes=Convert.FromBase64String(secret);
            var mode=Encoding.Unicode.GetBytes("ChainingModeGCM\0");
            if(bytes.Length!=32 || BCryptOpenAlgorithmProvider(out alg,"AES",null,0)!=0 ||
                BCryptSetProperty(alg,"ChainingMode",mode,mode.Length,0)!=0 ||
                BCryptGenerateSymmetricKey(alg,out key,IntPtr.Zero,0,bytes,bytes.Length,0)!=0)
                throw new CryptographicException("Cannot initialize the gaming relay key.");
            Array.Clear(bytes,0,bytes.Length);
        } catch {Dispose();throw;}
    }
    public static int Now {get{return (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();}}
    public byte[] Seal(byte kind,long stream,int seq,byte[] payload) {
        var plain=new byte[17+payload.Length];
        plain[0]=kind;
        Buffer.BlockCopy(BitConverter.GetBytes(Now),0,plain,1,4);
        Buffer.BlockCopy(BitConverter.GetBytes(stream),0,plain,5,8);
        Buffer.BlockCopy(BitConverter.GetBytes(seq),0,plain,13,4);
        Buffer.BlockCopy(payload,0,plain,17,payload.Length);
        return Transform(plain,true);
    }
    public byte[] Open(byte[] data,long stream,byte type) {
        if(data.Length<45 || data.Length>4096) return null;
        var plain=Transform(data,false);
        if(plain==null || plain[0]!=type || Math.Abs((long)Now-BitConverter.ToInt32(plain,1))>30 ||
           BitConverter.ToInt64(plain,5)!=stream) return null;
        return plain;
    }
    byte[] Transform(byte[] data,bool encrypt) {
        lock(rng) {
            if(key==IntPtr.Zero) throw new ObjectDisposedException("Relay");
            var header=new byte[28];
            if(encrypt) rng.GetBytes(header);
            else {
                Buffer.BlockCopy(data,0,header,0,28);
                var body=new byte[data.Length-28];
                Buffer.BlockCopy(data,28,body,0,body.Length);
                data=body;
            }
            var pinned=GCHandle.Alloc(header,GCHandleType.Pinned);
            try {
                var info=new Info {size=Marshal.SizeOf(typeof(Info)),version=1,nonce=pinned.AddrOfPinnedObject(),
                    nonceSize=12,tag=pinned.AddrOfPinnedObject()+12,tagSize=16};
                var output=new byte[data.Length];
                int n;
                if(!encrypt) return BCryptDecrypt(key,data,data.Length,ref info,IntPtr.Zero,0,output,output.Length,out n,0)==0?output:null;
                if(BCryptEncrypt(key,data,data.Length,ref info,IntPtr.Zero,0,output,output.Length,out n,0)!=0)
                    throw new CryptographicException("Cannot protect relay packet.");
                var packet=new byte[28+output.Length];
                Buffer.BlockCopy(header,0,packet,0,28);
                Buffer.BlockCopy(output,0,packet,28,output.Length);
                return packet;
            } finally {pinned.Free();}
        }
    }
    public void Dispose() {
        lock(rng) {
            if(key!=IntPtr.Zero) BCryptDestroyKey(key);
            if(alg!=IntPtr.Zero) BCryptCloseAlgorithmProvider(alg,0);
            key=alg=IntPtr.Zero;
            rng.Dispose();
        }
    }
}

sealed class GamePath {
    public readonly int Port;
    public readonly string Secret;
    public GamePath(int port,string secret) {Port=port; Secret=secret;}
    public UdpClient Open() {
        var socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        socket.Client.SendBufferSize=16384;
        socket.Connect(IPAddress.Loopback,Port);
        return socket;
    }
    // A small DNS query for the root SOA is used only when there is no configured echo relay.
    static byte[] Query(int sequence) {
        return new byte[]{(byte)(sequence>>8),(byte)sequence,1,0,0,1,0,0,0,0,0,0,0,0,6,0,1};
    }
    public int[] Sample(int count,int spacing,int payload,CancellationToken cancel) {
        var values=Enumerable.Repeat(-1,count).ToArray();
        using(var socket=Open())
        using(var crypto=String.IsNullOrEmpty(Secret)?null:new GameCipher(Secret)) {
            long id=BitConverter.ToInt64(Guid.NewGuid().ToByteArray(),0);
            int start=(int)(id&32767);
            var sent=new long[count];
            var timer=Stopwatch.StartNew();
            int requested=0,received=0;
            var peer=new IPEndPoint(IPAddress.Loopback,Port);
            while(received<count && timer.ElapsedMilliseconds<(count-1)*spacing+1800) {
                cancel.ThrowIfCancellationRequested();
                if(requested<count && timer.ElapsedMilliseconds>=requested*spacing) {
                    var bytes=crypto==null?Query(start+requested):crypto.Seal(1,id,requested,new byte[payload]);
                    sent[requested++]=timer.ElapsedMilliseconds;
                    try {socket.Send(bytes,bytes.Length);} catch(SocketException) {}
                }
                try {
                    if(!socket.Client.Poll(10000,SelectMode.SelectRead)) continue;
                    var reply=socket.Receive(ref peer);
                    int index;
                    if(crypto!=null) {
                        var frame=crypto.Open(reply,id,2);
                        if(frame==null || frame.Length!=17+payload) continue;
                        index=BitConverter.ToInt32(frame,13);
                    } else {
                        if(reply.Length<17 || (reply[2]&128)==0 || (reply[3]&15)!=0 || reply[12]!=0 ||
                           reply[13]!=0 || reply[14]!=6) continue;
                        index=(reply[0]*256+reply[1])-start;
                    }
                    if(index<0 || index>=requested || values[index]!=-1) continue;
                    int elapsed=(int)(timer.ElapsedMilliseconds-sent[index]);
                    if(elapsed>1800) continue;
                    values[index]=Math.Max(1,elapsed);
                    received++;
                } catch(SocketException) {Thread.Sleep(10);}
            }
        }
        return values;
    }
}

// Xray sends only the selected game's UDP associations here. Both legs go back into
// loopback-only Xray tunnel inbounds with fixed destinations and explicit route tags.
sealed class GameBridge : IDisposable {
    readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
    readonly GamePath[] paths;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly GameCipher cipher;
    readonly SemaphoreSlim capacity=new SemaphoreSlim(128);
    readonly string pass=Guid.NewGuid().ToString("N");
    public volatile int Preferred;
    public volatile bool Redundant=true;
    public long Duplicates;
    public GameBridge(GamePath a,GamePath b) {
        paths=new[]{a,b};
        cipher=new GameCipher(a.Secret);
        try {listener.Start(32); Accept();}
        catch {Dispose();throw;}
    }
    public object Outbound() {
        return new {tag="game-relay",protocol="socks",settings=new {servers=new[]{new {
            address="127.0.0.1",port=((IPEndPoint)listener.LocalEndpoint).Port,users=new[]{new {user="unityray",pass}}
        }}}};
    }
    async void Accept() {
        try {
            while(!stop.IsCancellationRequested) {
                var client=await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                if(!capacity.Wait(0)) client.Close();
                else Serve(client);
            }
        } catch(ObjectDisposedException) {} catch(SocketException) {}
    }
    static async Task<byte[]> Read(NetworkStream stream,int size) {
        var bytes=new byte[size];
        int offset=0;
        while(offset<size) {
            int n=await stream.ReadAsync(bytes,offset,size-offset).ConfigureAwait(false);
            if(n==0) throw new EndOfStreamException();
            offset+=n;
        }
        return bytes;
    }
    static async Task<string> ReadText(NetworkStream stream) {
        int n=(await Read(stream,1).ConfigureAwait(false))[0];
        return Encoding.ASCII.GetString(await Read(stream,n).ConfigureAwait(false));
    }
    async void Serve(TcpClient client) {
        try {
            using(client)
            using(var lifetime=CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            using(lifetime.Token.Register(client.Close))
            using(var stream=client.GetStream())
            using(var local=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
            using(var a=paths[0].Open())
            using(var b=paths[1].Open()) {
                lifetime.CancelAfter(6000);
                var hello=await Read(stream,2).ConfigureAwait(false);
                if(hello[0]!=5 || !(await Read(stream,hello[1]).ConfigureAwait(false)).Contains((byte)2)) return;
                stream.Write(new byte[]{5,2},0,2);
                if((await Read(stream,1).ConfigureAwait(false))[0]!=1 ||
                    await ReadText(stream).ConfigureAwait(false)!="unityray" || await ReadText(stream).ConfigureAwait(false)!=pass) return;
                stream.Write(new byte[]{1,0},0,2);
                var request=await Read(stream,4).ConfigureAwait(false);
                if(request[0]!=5 || request[1]!=3) return;
                int len=request[3]==1?4:request[3]==4?16:request[3]==3?(await Read(stream,1).ConfigureAwait(false))[0]:-1;
                if(len<0) return;
                await Read(stream,len+2).ConfigureAwait(false);
                int port=((IPEndPoint)local.Client.LocalEndPoint).Port;
                stream.Write(new byte[]{5,0,0,1,127,0,0,1,(byte)(port>>8),(byte)port},0,10);
                lifetime.CancelAfter(Timeout.Infinite);
                var session=new Association(this,local,a,b);
                await Task.WhenAny(stream.ReadAsync(new byte[1],0,1),session.Send(),session.Listen(a),session.Listen(b)).ConfigureAwait(false);
            }
        } catch(Exception) { /* A closed or invalid association cannot affect other games. */ }
        finally {capacity.Release();}
    }
    internal sealed class Window {
        int high;
        ulong mask;
        public bool Accept(int seq) {
            lock(this) {
                if(seq<=0 || seq<=high-64) return false;
                if(seq>high) {
                    mask=seq-high>=64?0:mask<<(seq-high);
                    high=seq;
                }
                ulong bit=1UL<<(high-seq);
                if((mask&bit)!=0) return false;
                mask|=bit;
                return true;
            }
        }
    }
    sealed class Association {
        readonly GameBridge owner;
        readonly UdpClient local;
        readonly UdpClient[] legs;
        readonly long id=BitConverter.ToInt64(Guid.NewGuid().ToByteArray(),0);
        readonly Window seen=new Window();
        volatile IPEndPoint peer;
        public Association(GameBridge owner,UdpClient local,UdpClient a,UdpClient b) {
            this.owner=owner;this.local=local;legs=new[]{a,b};
        }
        public async Task Send() {
            int seq=0;
            try {
                for(;;) {
                    var packet=await local.ReceiveAsync().ConfigureAwait(false);
                    if(peer==null) peer=packet.RemoteEndPoint;
                    if(!peer.Equals(packet.RemoteEndPoint) || packet.Buffer.Length<10 || packet.Buffer.Length>2048) continue;
                    bool duplicate=owner.Redundant;
                    int first=owner.Preferred;
                    seq++;
                    for(int i=0;i<(duplicate?2:1);i++) {
                        int route=first^i;
                        var bytes=owner.cipher.Seal((byte)((duplicate?3:5)+route),id,seq,packet.Buffer);
                        try {legs[route].Send(bytes,bytes.Length);} catch(SocketException) {}
                    }
                }
            } catch(Exception) {}
        }
        public async Task Listen(UdpClient leg) {
            try {
                for(;;) {
                    UdpReceiveResult packet;
                    try {packet=await leg.ReceiveAsync().ConfigureAwait(false);}
                    catch(SocketException) {if(owner.stop.IsCancellationRequested) return;Thread.Sleep(20);continue;}
                    var frame=owner.cipher.Open(packet.Buffer,id,7);
                    if(frame==null || frame.Length<27 || peer==null) continue;
                    if(!seen.Accept(BitConverter.ToInt32(frame,13))) {Interlocked.Increment(ref owner.Duplicates);continue;}
                    lock(local) local.Client.SendTo(frame,17,frame.Length-17,SocketFlags.None,peer);
                }
            } catch(Exception) {}
        }
    }
    public void Dispose() {stop.Cancel();listener.Stop();cipher.Dispose();}
}
