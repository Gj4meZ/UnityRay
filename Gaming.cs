using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class GameEntry {
    public string path="",region="",primary="",secondary="",network="";
    public int mtu,buffer;
    public long selectedAt;
}

sealed class GameOptions {
    public List<GameEntry> games=new List<GameEntry>();
    public GameEntry standard=new GameEntry();
    public int selected=-1,port=42830;
    public string host="",key="",network="Auto";
    public bool adaptive=true,dual=false,learn=true;
    public Dictionary<string,double> history=new Dictionary<string,double>();
    public GameEntry Current() {return selected>=0 && selected<games.Count?games[selected]:standard;}
    public bool HasRelay() {return host!="" && key!="";}
    public object Public() {
        return new {games=games.Select(g=>new {g.path,g.region}).ToArray(),selected,port,host,network,adaptive,dual,learn,
            region=Current().region,configured=HasRelay(),samples=history.Count};
    }
    public string Fingerprint() {
        var nic=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
            !n.Name.StartsWith("UnityEdge-",StringComparison.OrdinalIgnoreCase) && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback &&
            n.GetIPProperties().GatewayAddresses.Count>0).OrderBy(n=>n.Id).FirstOrDefault();
        string identity=network=="Auto" && nic!=null?nic.Id+"/"+nic.GetIPProperties().GatewayAddresses[0].Address:network;
        return Hash(identity+"|"+DateTime.Now.Hour/6+"|"+host+"|"+port+"|"+Current().path+"|"+Current().region);
    }
    public static string Hash(string value) {
        using(var sha=SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
    }
    public static string Id(Profile p) {return Hash(p.Host+"|"+p.Port+"|"+p.Protocol+"|"+p.Transport+"|"+p.Label);}
    public static string Endpoint(Profile p) {return (p.Host??"").ToLowerInvariant()+"|"+p.Port+"|"+p.Protocol+"|"+p.Transport;}
}

sealed class RouteQuality {
    public int index,median,tail,spikes,score,mtu,loaded;
    public double jitter,loss;
    public int[] samples;
    public static RouteQuality From(int index,int[] readings) {
        var result=new RouteQuality {index=index,samples=readings};
        var valid=readings.Where(n=>n>0).ToArray();
        result.loss=Math.Round(100.0*(readings.Length-valid.Length)/Math.Max(1,readings.Length),1);
        if(valid.Length==0) return result;
        result.jitter=Math.Round(valid.Skip(1).Select((v,i)=>Math.Abs(v-valid[i])).DefaultIfEmpty().Average(),1);
        Array.Sort(valid);
        result.median=valid[valid.Length/2];
        result.tail=valid[(int)Math.Ceiling(.95*valid.Length)-1];
        result.spikes=valid.Count(v=>v>result.median+Math.Max(40,result.median/2));
        result.score=(int)Math.Max(1,Math.Round(100-result.median*.12-result.jitter*.65-
            (result.tail-result.median)*.12-result.loss*1.6-20.0*result.spikes/valid.Length));
        return result;
    }
    public int Overlap(RouteQuality other) {
        int count=0;
        for(int i=0;i<Math.Min(samples.Length,other.samples.Length);i++)
            if((samples[i]<0 || samples[i]>median+40) && (other.samples[i]<0 || other.samples[i]>other.median+40)) count++;
        return count;
    }
    public static int InterfaceCeiling() {
        var values=new List<int>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
            if(nic.OperationalStatus!=OperationalStatus.Up || nic.Name.StartsWith("UnityEdge-") ||
                nic.NetworkInterfaceType==NetworkInterfaceType.Loopback) continue;
            try {
                var ip=nic.GetIPProperties();
                if(ip.GatewayAddresses.Count==0 || !nic.Supports(NetworkInterfaceComponent.IPv4)) continue;
                int mtu=ip.GetIPv4Properties().Mtu;
                if(mtu>=1280) values.Add(mtu);
            } catch(NetworkInformationException) {}
        }
        return Math.Max(1280,Math.Min(1500,values.DefaultIfEmpty(1500).Min()-100));
    }
}

sealed class GamingSession : IDisposable {
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    public GameBridge bridge;
    public GamePath main,backup;
    public string label,second;
    public int mtu,buffer;
    public object State() {return new {label,second,mtu,buffer,relay=main.Secret!="",dual=bridge!=null};}
    public void Dispose() {
        stop.Cancel();
        if(bridge!=null) bridge.Dispose();
    }
    public static object Input(GameOptions settings,int port,string tag) {
        bool echo=settings.HasRelay();
        return new {listen="127.0.0.1",port,tag,protocol="dokodemo-door",
            settings=new {network="udp",address=echo?settings.host:"1.1.1.1",port=echo?settings.port:53}};
    }
    public static int Reserve(List<UdpClient> sockets) {
        var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
        sockets.Add(udp);
        return ((IPEndPoint)udp.Client.LocalEndPoint).Port;
    }
    public static Map Dedicated(Profile p,string address,string tag) {
        var json=new JavaScriptSerializer();
        var output=json.Deserialize<Map>(json.Serialize(p.Outbound(true,address)));
        output["tag"]=tag;
        Isolate(output);
        return output;
    }
    public static void Isolate(Map output) {
        output.Remove("mux");
        var settings=output.ContainsKey("settings")?output["settings"] as Map:null;
        if(settings!=null) settings.Remove("multiplex");
    }
    public string Configure(string config,GameOptions settings,Map first,Map alternate) {
        var json=new JavaScriptSerializer {MaxJsonLength=16000000};
        var root=json.Deserialize<Map>(config);
        var inputs=(IList)root["inbounds"];
        var outputs=(IList)root["outbounds"];
        var rules=(IList)((Map)root["routing"])["rules"];
        var sockets=new List<UdpClient>();
        try {
            main=new GamePath(Reserve(sockets),settings.key);
            inputs.Add(Input(settings,main.Port,"probe-a"));
            rules.Insert(0,new {type="field",inboundTag=new[]{"probe-a"},outboundTag="game-a"});
            outputs.Add(first);
            if(alternate!=null) {
                backup=new GamePath(Reserve(sockets),settings.key);
                inputs.Add(Input(settings,backup.Port,"probe-b"));
                rules.Insert(0,new {type="field",inboundTag=new[]{"probe-b"},outboundTag="game-b"});
                outputs.Add(alternate);
                bridge=new GameBridge(main,backup);
                outputs.Add(bridge.Outbound());
            }
            if(settings.selected>=0) {
                string[] paths={settings.Current().path.Replace('\\','/')};
                if(bridge!=null) rules.Insert(0,new {type="field",inboundTag=new[]{"unity-tun"},network="udp",
                    process=paths,outboundTag="game-relay"});
                rules.Insert(bridge==null?0:1,new {type="field",inboundTag=new[]{"unity-tun"},process=paths,
                    outboundTag="game-a"});
            } else {
                // Preserve manual app and Iran rules. Split UDP away from bulk traffic
                // just before the catch-all when no executable is pinned.
                var last=rules[rules.Count-1] as Map;
                bool catchAll=last!=null && last.ContainsKey("network") && (string)last["network"]=="tcp,udp";
                rules.Insert(rules.Count-(catchAll?1:0),new {type="field",inboundTag=new[]{"unity-tun"},
                    network="udp",outboundTag="game-a"});
            }
            ((Map)((Map)root["policy"])["levels"])["0"]=new {connIdle=300,bufferSize=buffer};
            return json.Serialize(root);
        } finally {foreach(var socket in sockets) socket.Close();}
    }
    public async Task Watch(Action<object> report,Func<long> traffic) {
        var cancel=stop.Token;
        var a=new List<int>();
        var b=new List<int>();
        int good=0,busyLatency=0;
        try {
            while(!cancel.IsCancellationRequested) {
                var start=traffic();
                var sample=Task.Run(()=>main.Sample(4,240,32,cancel),cancel);
                var other=backup==null?null:Task.Run(()=>backup.Sample(4,240,32,cancel),cancel);
                var readings=await sample;
                if(other!=null) b.AddRange(await other);
                cancel.ThrowIfCancellationRequested();
                a.AddRange(readings);
                if(a.Count>60) a.RemoveRange(0,a.Count-60);
                if(b.Count>60) b.RemoveRange(0,b.Count-60);
                var primary=RouteQuality.From(0,a.ToArray());
                var secondary=backup==null?null:RouteQuality.From(1,b.ToArray());
                var recent=RouteQuality.From(0,readings);
                if(traffic()-start>262144) busyLatency=recent.median;
                if(bridge!=null) {
                    var secondRecent=RouteQuality.From(1,b.Skip(b.Count-4).ToArray());
                    if(!recent.samples.Any(v=>v>0) && secondRecent.score>0) bridge.Preferred=1;
                    else if(secondRecent.score==0 || primary.score>secondary.score+8) bridge.Preferred=0;
                    else if(secondary.score>primary.score+8) bridge.Preferred=1;
                    if(recent.loss>0 || recent.jitter>12 || recent.spikes>0 || secondRecent.loss>0) good=0;
                    else good++;
                    bridge.Redundant=good<3;
                }
                report(new {kind="gameLive",primary,secondary,busyLatency,
                    copies=bridge==null?0:Interlocked.Read(ref bridge.Duplicates),
                    duplicate=bridge!=null && bridge.Redundant,preferred=bridge==null?0:bridge.Preferred});
                await Task.Delay(main.Secret==""?6500:1300,cancel);
            }
        } catch(OperationCanceledException) {}
        catch(Exception) {if(!cancel.IsCancellationRequested) report(new {kind="pending",message="Gaming telemetry unavailable."});}
    }
}

partial class UnityEdge {
    GamingSession gameSession;
    CancellationTokenSource gameTest;
    RouteQuality[] gameResults;

    class GameSettingsRequest {
        public string host="",key="",network="",region="";
        public int port {get;set;}
        public bool adaptive {get;set;}
        public bool dual {get;set;}
        public bool learn {get;set;}
        public bool clear {get;set;}
    }
    void ChangeGame(Request request) {
        if(mode==3) throw new InvalidOperationException("Disconnect Gaming before changing the match profile.");
        var g=prefs.Gaming;
        if(request.action=="gameSettings") {
            var next=json.Deserialize<GameSettingsRequest>(request.value);
            string host=(next.host??"").Trim();
            string key=next.clear?"":String.IsNullOrWhiteSpace(next.key)?g.key:next.key.Trim();
            if(next.clear) host="";
            IPAddress address;
            if(host!="" && (!IPAddress.TryParse(host,out address) || IPAddress.IsLoopback(address) ||
                address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)))
                throw new ArgumentException("Enter the IP of your UDP relay.");
            if((host=="")!=(key=="") || (key!="" && Convert.FromBase64String(key).Length!=32))
                throw new ArgumentException("A relay needs an IP and a 32-byte Base64 key.");
            if(next.port<1 || next.port>65535 || next.region==null || next.region.Length>64 ||
               next.network==null || next.network.Length>50) throw new ArgumentException("Check port, region and network.");
            if(next.dual && (host=="" || g.selected<0)) throw new ArgumentException("Select a game and configure a relay first.");
            g.Current().region=next.region.Trim();
            g.host=host;g.port=next.port;g.key=key;g.adaptive=next.adaptive;g.dual=next.dual;
            g.network=String.IsNullOrWhiteSpace(next.network)?"Auto":next.network.Trim();
            g.learn=next.learn;
            if(!g.learn) g.history.Clear();
            if(!g.dual) g.Current().secondary="";
        } else if(request.action=="gameAdd") {
            using(var picker=new OpenFileDialog {Filter="Game executable (*.exe)|*.exe",CheckFileExists=true,Title="Choose the game executable"}) {
                if(picker.ShowDialog(this)!=DialogResult.OK) {status="Selection cancelled";return;}
                if(!String.Equals(Path.GetExtension(picker.FileName),".exe",StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose a game executable.");
                int index=g.games.FindIndex(game=>String.Equals(game.path,picker.FileName,StringComparison.OrdinalIgnoreCase));
                if(index<0) {index=g.games.Count;g.games.Add(new GameEntry {path=picker.FileName});}
                g.selected=index;
            }
        } else if(request.action=="gameClear") {
            g.history.Clear();
            foreach(var entry in g.games.Concat(new[]{g.standard})) entry.network="";
        } else {
            if(request.index < -1 || request.index>=g.games.Count) throw new ArgumentException("Game profile not found.");
            if(request.action=="gameRemove") {
                if(request.index<0) throw new ArgumentException("Select a game.");
                g.games.RemoveAt(request.index);
                g.selected=-1;
            } else g.selected=request.index;
            if(g.selected<0) g.dual=false;
        }
        gameResults=null;
        status="Gaming preferences saved";
    }
    static string ProbeConfig(ProbeNode[] nodes,GameOptions settings) {
        var sockets=new List<UdpClient>();
        try {
            foreach(var n in nodes) n.Port=GamingSession.Reserve(sockets);
            return new JavaScriptSerializer {MaxJsonLength=16000000}.Serialize(new {
                inbounds=nodes.Select(n=>GamingSession.Input(settings,n.Port,"in-"+n.Index)).ToArray(),
                outbounds=nodes.Select(n=>n.Outbound).ToArray(),
                routing=new {rules=nodes.Select(n=>new {type="field",inboundTag=new[]{"in-"+n.Index},outboundTag="out-"+n.Index}).ToArray()}
            });
        } finally {foreach(var socket in sockets) socket.Close();}
    }
    static async Task WaitProbe(Process child,ProbeNode[] nodes,CancellationToken cancel) {
        for(int i=0;i<60;i++) {
            await Task.Delay(65,cancel);
            if(child.HasExited) break;
            var ports=IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners();
            if(nodes.All(n=>ports.Any(p=>p.Port==n.Port && p.Address.Equals(IPAddress.Loopback)))) return;
        }
        throw new InvalidOperationException("Xray could not start the UDP test.");
    }
    static async Task ProbeGroup(ProbeNode[] nodes,GameOptions settings,Action<RouteQuality> done,CancellationToken token) {
        if(nodes.Length==0) return;
        Process child=null;
        bool started=false;
        try {
            child=StartCore(ProbeConfig(nodes,settings),null,false,"xray");
            await WaitProbe(child,nodes,token);
            started=true;
            await Task.WhenAll(nodes.Select(n=>Task.Run(()=>new GamePath(n.Port,settings.key).Sample(1,0,24,token),token)));
            var tasks=nodes.Select(n=>Task.Run(()=>{
                var path=new GamePath(n.Port,settings.key);
                var samples=path.Sample(12,180,48,token);
                return RouteQuality.From(n.Index,samples);
            },token)).ToList();
            while(tasks.Count!=0) {
                var ready=await Task.WhenAny(tasks);
                done(await ready);
                tasks.Remove(ready);
            }
        } catch(InvalidOperationException) {if(started) throw;}
        finally {if(child!=null) EndCore(child);}
        if(started) return;
        if(nodes.Length==1) done(RouteQuality.From(nodes[0].Index,new int[0]));
        else {
            await ProbeGroup(nodes.Take(nodes.Length/2).ToArray(),settings,done,token);
            await ProbeGroup(nodes.Skip(nodes.Length/2).ToArray(),settings,done,token);
        }
    }
    static async Task Tune(ProbeNode winner,GameOptions settings,RouteQuality result,CancellationToken token) {
        var nodes=new[]{winner};
        var child=StartCore(ProbeConfig(nodes,settings),null,false,"xray");
        try {
            await WaitProbe(child,nodes,token);
            var path=new GamePath(winner.Port,settings.key);
            await Task.Run(()=>{
                var ceiling=RouteQuality.InterfaceCeiling();
                path.Sample(1,0,32,token);
                result.loaded=RouteQuality.From(0,path.Sample(40,18,1024,token)).median;
                if(!settings.adaptive) return;
                foreach(var mtu in new[]{ceiling,1380,1340,1300,1280}.Distinct().Where(m=>m<=ceiling)) {
                    // Simulate the UDP payload, SOCKS address and authenticated envelope.
                    if(path.Sample(3,110,mtu-28+10,token).All(v=>v>0)) {result.mtu=mtu;break;}
                }
            },token);
        } finally {EndCore(child);}
    }
    async Task<Tuple<GamingSession,string>> SetupGaming(string config,Profile selected,string address,int mtu) {
        var g=prefs.Gaming;
        var game=g.Current();
        bool fresh=game.network==g.Fingerprint() && DateTime.UtcNow.Ticks-game.selectedAt<TimeSpan.FromHours(6).Ticks;
        Profile first=selected,backup=null;
        if(g.selected>=0) {
            if(prefs.AppRoutes.Any(rule=>rule.action=="direct" && String.Equals(rule.path,game.path,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("The selected game has a Direct rule. Change it to VPN first.");
            if(fresh) {
                first=profiles.FirstOrDefault(p=>GameOptions.Id(p)==game.primary)??selected;
                backup=profiles.FirstOrDefault(p=>GameOptions.Id(p)==game.secondary);
            }
            if(game.region!="" && first.Label.IndexOf(game.region,StringComparison.OrdinalIgnoreCase)<0)
                throw new InvalidOperationException("Run Find Best Route for the selected game region.");
            if(g.dual && (!g.HasRelay() || backup==null || GameOptions.Endpoint(first)==GameOptions.Endpoint(backup) || GameOptions.Id(first)!=game.primary))
                throw new InvalidOperationException("Dual Path needs two tested servers. Run Find Best Route on this network.");
        }
        var a=GamingSession.Dedicated(first,first==selected?address:await first.Resolve(true),"game-a");
        Map b=null;
        if(g.dual && backup!=null)
            b=GamingSession.Dedicated(backup,backup==selected?address:await backup.Resolve(true),"game-b");
        var link=new GamingSession {label=first.Label,second=b==null?"":backup.Label,mtu=mtu,
            buffer=fresh && game.buffer>0?game.buffer:32};
        try {
            return Tuple.Create(link,link.Configure(config,g,a,b));
        } catch {link.Dispose();throw;}
    }
    int GamingMtu() {
        var g=prefs.Gaming;
        if(!g.adaptive || Engine!="xray") return prefs.GamingMtu;
        var item=g.Current();
        var detected=item.network==g.Fingerprint() && item.mtu>=1280 &&
            DateTime.UtcNow.Ticks-item.selectedAt<TimeSpan.FromHours(6).Ticks?item.mtu:1380;
        return Math.Min(detected,RouteQuality.InterfaceCeiling());
    }
    async void MonitorGame(GamingSession link,TrafficMeter counters) {
        await link.Watch(message=>{if(link==gameSession && !exiting) Send(message);},()=>counters.TotalBytes);
    }
    async Task TestGaming() {
        if(busy || delayTest!=null || gameTest!=null || updateDownload!=null || mode>=0 || Locked || Engine!="xray" || profiles.Length==0) {
            Send(new {kind="pending",message="Disconnect, select Xray and import servers before testing."});
            return;
        }
        var g=prefs.Gaming;
        var active=g.Current();
        var list=profiles;
        var candidates=Enumerable.Range(0,list.Length).Where(i=>active.region=="" ||
            list[i].Label.IndexOf(active.region,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        if(candidates.Length==0) {Send(new {kind="pending",message="No server names match your region filter."});return;}
        var source=gameTest=new CancellationTokenSource();
        var token=source.Token;
        string message="Gaming test cancelled";
        try {
            string network=g.Fingerprint();
            var results=new List<RouteQuality>();
            var nodes=new Dictionary<int,ProbeNode>();
            gameResults=null;
            Send(new {kind="gameProgress",completed=0,total=candidates.Length});
            IProgress<int> progress=new Progress<int>(n=>{if(gameTest==source) Send(new {kind="gameProgress",completed=n,total=candidates.Length});});
            await Task.Run(async()=>{
                foreach(var group in candidates.Select((v,i)=>new {v,i}).GroupBy(x=>x.i/BatchSize)) {
                    token.ThrowIfCancellationRequested();
                    var batch=group.Select(x=>x.v).ToArray();
                    var prepared=await Task.WhenAll(batch.Select(i=>PrepareProbe(list[i],i,true,token)));
                    Action<RouteQuality> report=r=>{results.Add(r);progress.Report(results.Count);};
                    for(int i=0;i<batch.Length;i++) {
                        var n=prepared[i];
                        if(n==null) report(RouteQuality.From(batch[i],new int[0]));
                        else {
                            GamingSession.Isolate(n.Outbound);
                            nodes[n.Index]=n;
                        }
                    }
                    await ProbeGroup(prepared.Where(n=>n!=null).ToArray(),g,report,token);
                }
            },token);
            token.ThrowIfCancellationRequested();
            Func<RouteQuality,string> key=r=>network+GameOptions.Id(list[r.index]);
            Func<RouteQuality,double> rank=r=>{
                double prior;
                return g.learn && g.history.TryGetValue(key(r),out prior)?r.score*.85+prior*.15:r.score;
            };
            var ordered=results.Where(r=>r.score>0 && r.loss<50).OrderByDescending(rank).ThenBy(r=>r.tail).ToArray();
            if(ordered.Length==0) throw new InvalidOperationException("No usable UDP replies. Check your routes or the configured relay.");
            var best=ordered[0];
            var alternatives=ordered.Skip(1).Where(r=>GameOptions.Endpoint(list[r.index])!=GameOptions.Endpoint(list[best.index])).Take(5).ToArray();
            // Compare coincident spikes only in a simultaneous sample window.
            if(g.dual && alternatives.Length>0) {
                var pairs=new List<RouteQuality>();
                Send(new {kind="gameProgress",completed=candidates.Length,total=candidates.Length,pairing=true});
                var pairNodes=new[]{best}.Concat(alternatives).Select(r=>nodes[r.index]).ToArray();
                await Task.Run(()=>ProbeGroup(pairNodes,g,pairs.Add,token),token);
                var current=pairs.FirstOrDefault(r=>r.index==best.index && r.loss<50);
                if(current==null) throw new InvalidOperationException("The selected relay path became unstable. Test again.");
                best=current;
                ordered[0]=best;
                alternatives=pairs.Where(r=>r!=best && r.score>0 && r.loss<50).ToArray();
            }
            var backup=alternatives
                .OrderByDescending(r=>rank(r)-best.Overlap(r)*5-(list[r.index].Host==list[best.index].Host?12:0)).FirstOrDefault();
            if(g.HasRelay()) {
                Send(new {kind="gameProgress",completed=candidates.Length,total=candidates.Length,tuning=true});
                await Task.Run(()=>Tune(nodes[best.index],g,best,token),token);
            }
            token.ThrowIfCancellationRequested();
            if(g.learn) foreach(var r in results) {
                double old;
                g.history[key(r)]=g.history.TryGetValue(key(r),out old) ? .65*old+.35*r.score:r.score;
                if(g.history.Count>500) g.history.Remove(g.history.Keys.First());
            }
            active.primary=GameOptions.Id(list[best.index]);
            active.secondary=backup==null?"":GameOptions.Id(list[backup.index]);
            active.mtu=best.mtu;
            active.network=network;
            active.buffer=best.jitter>12 || best.loaded>best.median+40?16:32;
            active.selectedAt=DateTime.UtcNow.Ticks;
            if(g.selected<0) prefs.Server=best.index;

            gameResults=new[]{best,backup}.Where(r=>r!=null).Concat(ordered.Skip(1).Where(r=>backup==null || r.index!=backup.index)).Take(8).ToArray();
            Save();
            message=g.dual && backup==null?"Primary ready. Dual Path needs two working routes.":"Best route saved for the next Gaming connection";
            status=message;
        } catch(OperationCanceledException) {}
        catch(Exception ex) {message=ex.Message;}
        finally {
            source.Dispose();
            gameTest=null;
            if(!exiting) {
                status=message;
                Send(new {kind="gameEnd",message});
                Publish();
            }
        }
    }
}
