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
    static void Editor() {
        var json=new JavaScriptSerializer();
        string first="vless://094d194f-2c02-49e8-97dc-015fda82b1c0@example.org:443?security=tls&type=ws&path=%2Fold&fp=chrome&foo=preserve#One";
        string second="trojan://demo@127.0.0.1:23456#Two";
        var sub=new UnityEdge.Subscription {Body=first+"\n"+second,Source="https://example.org/sub"};
        var original=sub.Originals();
        var fields=original[0].EditorFields();
        fields["name"]="New name";
        fields["address"]="203.0.113.2";
        fields["port"]="8443";
        fields["q:path"]="/new";
        fields["q:host"]="edge.example.org";
        fields["q:sni"]="tls.example.org";
        fields["q:alpn"]="h2, http/1.1";
        fields["q:fp"]="firefox";
        fields["q:headers"]="{\"X-Test\":\"hello\"}";
        var p=Profile.FromFields(fields);
        sub.Edits.Add(new UnityEdge.ServerEdit {Index=0,Changes=p.ChangesFrom(original[0])});
        var persisted=json.Deserialize<UnityEdge.Subscription>(json.Serialize(sub));
        var nodes=persisted.Load();
        Check(nodes[0].Host=="203.0.113.2" && nodes[0].Port==8443 && nodes[1].Label==original[1].Label,"saved edits affect one server");
        foreach(bool xray in new[]{true,false}) {
            string config=nodes[0].Config(xray,false,nodes[0].Host,10808);
            Check(new[]{"203.0.113.2","8443","/new","edge.example.org","tls.example.org","firefox","h2","http/1.1","X-Test"}.All(config.Contains),"outbound settings "+xray);
            var info=new ProcessStartInfo(Cores.Exe(xray?"xray":"sing-box"),xray?"run -test -c stdin:":"check -c stdin") {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
            };
            using(var child=Process.Start(info)) {
                child.StandardInput.Write(config);child.StandardInput.Close();
                Check(child.WaitForExit(6000) && child.ExitCode==0,"edited server passes "+(xray?"Xray":"sing-box"));
            }
        }
        var refreshed=new UnityEdge.Subscription {Body=second+"\n"+first.Replace("094d194f","12345678")};
        refreshed.CarryEdits(persisted,original,refreshed.Originals());
        var rotated=refreshed.Load()[1].EditorFields();
        Check(rotated["credential"].StartsWith("12345678") && rotated["q:path"]=="/new" && rotated["q:foo"]=="preserve","refresh matches original and rotates credentials");
        refreshed.Edits.Clear();
        Check(refreshed.Load()[1].EditorFields()["q:path"]=="/old","restore provider settings");
        var manual=new UnityEdge.Subscription {Manual=true,Body=p.ManualBody()};
        Check(json.Deserialize<UnityEdge.Subscription>(json.Serialize(manual)).Load()[0].Port==8443,"manual profile round trip");
        foreach(var scheme in new[]{"vmess","trojan","shadowsocks","http","socks","wireguard","hysteria","masque"}) {
            var other=p.EditorFields();
            other["protocol"]=scheme;
            other["address"]="2001:db8::1";
            other["credential"]="user:p+as&/@#%";
            var restored=Profile.Parse(Profile.FromFields(other).ManualBody())[0].EditorFields();
            Check(IPAddress.Parse(restored["address"]).Equals(IPAddress.Parse(other["address"])) && restored["credential"]==other["credential"] && restored["q:path"]=="/new","manual IPv6 "+scheme);
        }
        var raw=new System.Collections.Generic.Dictionary<string,string>{{"json",json.Serialize(p.Outbound(true,p.Host))}};
        var native=original[0].WithChanges(Profile.FromFields(raw).ChangesFrom(original[0]));
        Check(native.Port==8443 && native.Config(true,false,native.Host,10808).Contains("tls.example.org"),"native outbound round trip");
        fields["port"]="65536";
        bool invalid=false;
        try {Profile.FromFields(fields);} catch(InvalidOperationException) {invalid=true;}
        Check(invalid,"invalid port rejected");
        var duplicate=new UnityEdge.Subscription {Body=first+"\n"+first};
        bool ambiguous=false;
        try {duplicate.CarryEdits(persisted,original,duplicate.Originals());} catch(InvalidOperationException) {ambiguous=true;}
        Check(ambiguous,"ambiguous subscription edit never silently reassigned");
        var clean=original[0].EditorFields();
        clean.Remove("q:fp");
        var deleted=Profile.FromFields(clean).ChangesFrom(original[0]);
        var delta=json.Deserialize<System.Collections.Generic.Dictionary<string,string>>(json.Serialize(deleted));
        Check(!original[0].WithChanges(delta).EditorFields().ContainsKey("q:fp"),"cleared field survives round trip");
    }
    static void Activity() {
        var json=new JavaScriptSerializer();
        string file;
        using(var self=Process.GetCurrentProcess()) {
            file=AppUsage.ImagePath(self.Id);
            Check(String.Equals(file,self.MainModule.FileName,StringComparison.OrdinalIgnoreCase),"Windows executable path lookup");
        }
        using(var monitor=new AppUsage(false,10808,-1,false)) {
            monitor.Begin(false);
            Check(!monitor.CanRoute(file),"unobserved paths cannot be routed");
            monitor.Add("tcp","0",file,100,12,false,true);
            monitor.Add("udp","0",file.ToUpperInvariant(),10,3,true,false);
            monitor.Add("tcp","0",@"C:\Other\Offline.exe",333,11,true,false);
            var snapshot=json.Deserialize<Map>(json.Serialize(monitor.Snapshot(false)));
            var items=((IList)snapshot["items"]).Cast<Map>().ToArray();
            Check(items.Length==2 && items.Any(item=>(string)item["route"]=="Mixed") &&
                items.Any(item=>(string)item["route"]=="Direct"),"group by full executable path and retain route information");
            monitor.Begin(false);
            Check(monitor.CanRoute(file) && !monitor.CanRoute(file+";*.exe"),"recent path remains selectable across samples");
        }
        var rules=new System.Collections.Generic.List<AppRoute>();
        AppRoute.SetObserved(rules,file,"vpn");
        AppRoute.SetObserved(rules,file.ToLowerInvariant(),"direct");
        Check(rules.Count==1 && rules[0].action=="direct","one rule per executable");
        AppRoute.SetObserved(rules,file,"vpn");
        var sample=Profile.Parse("trojan://demo@127.0.0.1:23456")[0];
        foreach(bool xray in new[]{true,false}) {
            var meter=new TrafficMeter(xray,false);
            string cfg=meter.Configure(sample.Config(xray,false,"127.0.0.1",10808),false,false,rules,true);
            int port=meter.Subscriptions.AppVpnPort;
            Check(port>0 && cfg.Contains("app-vpn") && cfg.Contains(port.ToString()),"dedicated Proxifier VPN inlet "+xray);
            var doc=new System.Xml.XmlDocument {XmlResolver=null};
            doc.LoadXml(ProxifierSession.SessionProfile(10808,null,rules,port));
            var rule=doc.SelectSingleNode("//RuleList/Rule[last()-1]");
            var proxy=doc.SelectSingleNode("//ProxyList/Proxy[Port='"+port+"']");
            Check(rule["Applications"].InnerText=="\""+file+"\"" && rule["Action"].GetAttribute("type")=="Proxy" &&
                rule["Action"].InnerText==proxy.Attributes["id"].Value,"dashboard application reaches Proxifier before fallback "+xray);
        }
        AppRoute.SetObserved(rules,file,"remove");
        Check(rules.Count==0,"restore default routing");
    }
    static void Verify(string[] args) {
        Cores.Root=Path.GetFullPath(args[0]);
        Activity();
        Editor();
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
