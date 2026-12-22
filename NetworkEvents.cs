using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

// x64 real-time ETW consumer. Only emits PID and byte deltas for the selected local endpoint.
static class NetworkEvents {
    static Guid provider=new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");
    delegate void OnRecord(IntPtr record);
    static readonly OnRecord callback=Count;
    static readonly Dictionary<int,long[]> counts=new Dictionary<int,long[]>();
    static bool tun;
    static int port;
    static readonly byte[] v6=System.Net.IPAddress.Parse("fd76:554e:6974::1").GetAddressBytes();
    [StructLayout(LayoutKind.Explicit,Size=448)]
    struct LogFile {
        [FieldOffset(8)] public IntPtr logger;
        [FieldOffset(28)] public uint mode;
        [FieldOffset(424)] public IntPtr record;
    }
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern uint StartTraceW(out ulong session,string name,IntPtr props);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern uint ControlTraceW(ulong session,string name,IntPtr props,uint code);
    [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong session,ref Guid provider,uint control,byte level,ulong any,ulong all,uint timeout,IntPtr parameters);
    [DllImport("advapi32.dll")] static extern ulong OpenTraceW(ref LogFile log);
    [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] handles,uint count,IntPtr start,IntPtr end);
    [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);

    static void Count(IntPtr record) {
        // EVENT_RECORD and Microsoft-Windows-Kernel-Network send/receive payloads.
        int id=Marshal.ReadInt16(record,40);
        if(id!=10 && id!=11 && id!=26 && id!=27 && id!=42 && id!=43 && id!=58 && id!=59) return;
        bool ipv6=(id&16)!=0, down=(id&1)!=0;
        if((ushort)Marshal.ReadInt16(record,86)<(ipv6?44:20)) return;
        var data=Marshal.ReadIntPtr(record,96);
        if(data==IntPtr.Zero) return;
        if(tun) {
            int offset=down?8:(ipv6?24:12);
            if(ipv6) {
                for(int i=0;i<16;i++) if(Marshal.ReadByte(data,offset+i)!=v6[i]) return;
            } else if(Marshal.ReadInt32(data,offset)!=0x01fe1cac) return; // 172.28.254.1
        } else {
            if(ipv6 || Marshal.ReadInt32(data,8)!=0x0100007f || Marshal.ReadInt32(data,12)!=0x0100007f) return;
            if((ushort)System.Net.IPAddress.NetworkToHostOrder(Marshal.ReadInt16(data,down?18:16))!=port) return;
        }
        int pid=Marshal.ReadInt32(data),size=Marshal.ReadInt32(data,4);
        if(pid<=4 || size<=0) return;
        lock(counts) {
            long[] item;
            if(!counts.TryGetValue(pid,out item)) counts[pid]=item=new long[2];
            item[down?0:1]+=size;
        }
    }

    public static int Run(bool tunnel,int localPort) {
        tun=tunnel;
        port=localPort;
        string name="UnityEdge-Apps-"+Guid.NewGuid().ToString("N");
        var props=Marshal.AllocHGlobal(1024);
        var logger=Marshal.StringToHGlobalUni(name);
        ulong session=0,handle=ulong.MaxValue;
        bool started=false;
        try {
            Marshal.Copy(new byte[1024],0,props,1024);
            // EVENT_TRACE_PROPERTIES with WNODE_FLAG_TRACED_GUID, no log file.
            Marshal.WriteInt32(props,0,1024);
            Marshal.WriteInt32(props,40,1);
            Marshal.WriteInt32(props,44,0x20000);
            Marshal.WriteInt32(props,64,0x100);
            Marshal.WriteInt32(props,68,1);
            Marshal.WriteInt32(props,116,120);
            if(StartTraceW(out session,name,props)!=0) return 1;
            started=true;
            if(EnableTraceEx2(session,ref provider,1,5,0,0,1000,IntPtr.Zero)!=0) return 1;
            var log=new LogFile {logger=logger,mode=0x10000100,record=Marshal.GetFunctionPointerForDelegate(callback)};
            handle=OpenTraceW(ref log);
            if(handle==ulong.MaxValue) return 1;
            var worker=new Thread(()=>{ProcessTrace(new[]{handle},1,IntPtr.Zero,IntPtr.Zero);});
            worker.IsBackground=true;
            worker.Start();
            while(Console.ReadLine()=="sample" && worker.IsAlive) {
                var output=new List<string>();
                lock(counts) {
                    foreach(var item in counts) output.Add(item.Key+","+item.Value[0]+","+item.Value[1]);
                    counts.Clear();
                }
                Console.WriteLine(String.Join(";",output));
                Console.Out.Flush();
            }
            return 0;
        } finally {
            if(started) ControlTraceW(session,null,props,1);
            if(handle!=ulong.MaxValue) CloseTrace(handle);
            Marshal.FreeHGlobal(logger);
            Marshal.FreeHGlobal(props);
        }
    }
}
