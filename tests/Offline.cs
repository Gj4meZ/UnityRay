using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections;
using System.Threading;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

class Offline {
    static void Check(bool success,string label) {if(!success) throw new Exception(label);Console.WriteLine("OK "+label);}
    static void Updates() {
        string json=@"[{""tag_name"":""v0.2.1"",""assets"":[{""state"":""uploaded"",""name"":""UnityRay-0.2.1-windows-x64-setup.exe"",""size"":3,""digest"":""sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"",""browser_download_url"":""https://github.com/Gj4meZ/UnityRay/releases/download/v0.2.1/UnityRay-0.2.1-windows-x64-setup.exe""}]}]";
        var version=new Version("0.2.0");
        var asset=WindowsRelease.Select(json,version);
        Check(asset!=null && WindowsRelease.Select(json,asset.Version)==null,"version gate");
        foreach(string value in new[]{json.Replace("github.com","example.invalid"),json.Replace("setup.exe","portable.zip"),
            json.Replace("tag_name","prerelease\":true,\"tag_name"),json.Replace("sha256:","md5:"),json.Replace("tag_name","draft\":true,\"tag_name")})
            Check(WindowsRelease.Select(value,version)==null,"ignore non-release or invalid asset");
        foreach(string payload in new[]{"abc","ab","xyz","abcd"}) {
            bool valid=false;
            try {
                using(var data=new MemoryStream(Encoding.ASCII.GetBytes(payload)))
                using(var destination=new MemoryStream()) {
                    WindowsRelease.CopyVerified(data,destination,asset,n=>{},CancellationToken.None).GetAwaiter().GetResult();
                    valid=true;
                }
            } catch(InvalidDataException) {}
            Check(valid==(payload=="abc"),"size and digest "+payload.Length);
        }
    }
    static Process Run(string cfg,bool test) {
        var info=new ProcessStartInfo(Cores.Exe("xray"),test?"run -test -c stdin:":"run -c stdin:") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
        };
        info.EnvironmentVariables["XRAY_LOCATION_ASSET"]=Path.Combine(Cores.Root,"iran-bundled");
        var proc=Process.Start(info);
        proc.StandardInput.Write(cfg);proc.StandardInput.Close();
        return proc;
    }
    static int Main(string[] args) {try {Verify(args);return 0;} catch(Exception ex) {Console.WriteLine(ex.ToString());return 1;}}
    static void Verify(string[] args) {
        Cores.Root=Path.GetFullPath(args[0]);
        Updates();
        Check(RouteQuality.From(0,new[]{80,85,83,81}).score>RouteQuality.From(1,new[]{60,340,65,-1}).score,"stable route wins");
        var window=new GameBridge.Window();
        Check(window.Accept(1) && window.Accept(3) && window.Accept(2) && !window.Accept(2) && window.Accept(100) && !window.Accept(1),"dedupe and reordering");
        var json=new JavaScriptSerializer();
        var profile=Profile.Parse("trojan://demo@127.0.0.1:23456")[0];
        var settings=new GameOptions {host="127.0.0.1",port=Int32.Parse(args[1]),key=args[2],dual=true,selected=0};
        settings.games.Add(new GameEntry {path=@"C:\Games\Demo.exe"});
        Check(!json.Serialize(settings.Public()).Contains(settings.key),"relay key stays outside WebView");
        using(var cipher=new GameCipher(settings.key)) {
            var sealedPacket=cipher.Seal(1,1,1,new byte[]{1,2});
            sealedPacket[sealedPacket.Length-1]^=1;
            Check(cipher.Open(sealedPacket,1,1)==null,"tampered datagrams rejected");
        }
        foreach(bool split in new[]{true,false}) using(var standard=new GamingSession {buffer=16}) {
            var meter=new TrafficMeter(true,split);
            var cfg=meter.Configure(profile.Config(true,true,"127.0.0.1",10808,1380,split?"rules":null,true),true);
            var single=standard.Configure(cfg,new GameOptions(),GamingSession.Dedicated(profile,"127.0.0.1","game-a"),null);
            var routing=(Map)json.Deserialize<Map>(single)["routing"];
            var rules=((IList)routing["rules"]).Cast<Map>().ToArray();
            int udp=Array.FindIndex(rules,r=>r.ContainsKey("network") && (string)r["network"]=="udp");
            Check(udp>=0 && (!split || (udp==rules.Length-2 && (string)rules[udp-1]["outboundTag"]=="direct")),"Iran rules before game UDP, split="+split);
            using(var child=Run(single,true)) Check(child.WaitForExit(6000) && child.ExitCode==0,"standard Gaming config");
        }
        using(var session=new GamingSession {buffer=32}) {
            var meter=new TrafficMeter(true,true);
            string cfg=meter.Configure(profile.Config(true,true,"127.0.0.1",10808,1380,"rules",true),true);
            cfg=session.Configure(cfg,settings,GamingSession.Dedicated(profile,"127.0.0.1","game-a"),GamingSession.Dedicated(profile,"127.0.0.1","game-b"));
            using(var child=Run(cfg,true)) Check(child.WaitForExit(6000) && child.ExitCode==0,"Xray TUN config (validation only)");
            var raw=json.Deserialize<Map>(cfg);
            var ins=((IList)raw["inbounds"]).Cast<Map>().Where(i=>i.ContainsKey("tag") && ((string)i["tag"]).StartsWith("probe-")).ToList();
            var socks=((IList)raw["outbounds"]).Cast<Map>().Single(i=>(string)i["tag"]=="game-relay");
            int port;
            using(var temp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) port=((IPEndPoint)temp.Client.LocalEndPoint).Port;
            var loop=new {
                inbounds=ins.Cast<object>().Concat(new[]{new {tag="local",protocol="dokodemo-door",listen="127.0.0.1",port,
                    settings=new {address="127.0.0.1",port=Int32.Parse(args[3]),network="udp"}}}).ToArray(),
                outbounds=new object[]{new {protocol="freedom",tag="game-a"},new {protocol="freedom",tag="game-b"},socks},
                routing=new {rules=new[]{new {type="field",inboundTag=new[]{"probe-a"},outboundTag="game-a"},
                    new {type="field",inboundTag=new[]{"probe-b"},outboundTag="game-b"},
                    new {type="field",inboundTag=new[]{"local"},outboundTag="game-relay"}}}
            };
            using(var child=Run(json.Serialize(loop),false)) try {
                Thread.Sleep(500);
                Check(!child.HasExited && session.main.Sample(4,100,128,CancellationToken.None).All(n=>n>0),"authenticated UDP via Xray loopback A");
                Check(session.backup.Sample(3,110,1362,CancellationToken.None).All(n=>n>0),"padded probe via Xray loopback B");
                using(var app=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))) {
                    app.Connect(IPAddress.Loopback,port);
                    app.Client.ReceiveTimeout=4000;
                    var peer=new IPEndPoint(IPAddress.Any,0);
                    for(int i=1;i<=5;i++) {
                        session.bridge.Redundant=i!=4;
                        session.bridge.Preferred=i%2;
                        byte[] payload=Encoding.ASCII.GetBytes("loopback-"+i);
                        app.Send(payload,payload.Length);
                        Check(app.Receive(ref peer).SequenceEqual(payload),"round trip "+i);
                        Thread.Sleep(80);
                    }
                    Check(!app.Client.Poll(200000,SelectMode.SelectRead),"no duplicate packets");
                    Check(session.bridge.Duplicates>0,"return path deduplication");
                }
            } finally {if(!child.HasExited) child.Kill();child.WaitForExit();}
        }
    }
}
