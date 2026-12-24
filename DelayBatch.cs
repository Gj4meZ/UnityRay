using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

partial class UnityEdge {
    const int BatchSize=15;
    sealed class ProbeNode {
        public int Index,Port;
        public Map Outbound;
    }

    static async Task<ProbeNode> PrepareProbe(Profile profile,int index,bool xray,CancellationToken token) {
        try {
            var lookup=profile.Resolve(xray);
            if(await Task.WhenAny(lookup,Task.Delay(5000,token))!=lookup) return null;
            token.ThrowIfCancellationRequested();
            var address=await lookup;
            var json=new JavaScriptSerializer();
            var outbound=json.Deserialize<Map>(json.Serialize(profile.Outbound(xray,address)));
            outbound["tag"]="out-"+index;
            return new ProbeNode {Index=index,Outbound=outbound};
        } catch(OperationCanceledException) {throw;}
        catch(Exception) {return null;}
    }

    // Every listener routes exclusively to its corresponding outbound in the same core.
    static string BatchConfig(ProbeNode[] nodes,bool xray) {
        var listeners=new List<TcpListener>();
        var inputs=new List<object>();
        var rules=new List<object>();
        try {
            foreach(var entry in nodes) {
                var listener=new TcpListener(IPAddress.Loopback,0);
                listener.Start();
                listeners.Add(listener);
                entry.Port=((IPEndPoint)listener.LocalEndpoint).Port;
                string tag="in-"+entry.Index;
                string output="out-"+entry.Index;
                const string listen="127.0.0.1";
                if(xray) {
                    inputs.Add(new {tag,listen,port=entry.Port,protocol="http"});
                    rules.Add(new {type="field",inboundTag=new[]{tag},outboundTag=output});
                } else {
                    inputs.Add(new {tag,listen,listen_port=entry.Port,type="mixed"});
                    rules.Add(new {inbound=new[]{tag},action="route",outbound=output});
                }
            }
            var config=new Map {
                {"inbounds",inputs},{"outbounds",nodes.Select(n=>n.Outbound).ToArray()},
                {xray?"routing":"route",new {rules}}
            };
            return new JavaScriptSerializer {MaxJsonLength=16000000}.Serialize(config);
        } finally {foreach(var listener in listeners) listener.Stop();}
    }

    static async Task RunBatch(ProbeNode[] nodes,string engine,Action<int,int> report,CancellationToken token) {
        if(nodes.Length==0) return;
        token.ThrowIfCancellationRequested();
        Process child=null;
        bool ready=false;
        try {
            string config=BatchConfig(nodes,engine=="xray");
            child=StartCore(config,null,false,engine);
            var startup=Stopwatch.StartNew();
            while(startup.ElapsedMilliseconds<5000) {
                await Task.Delay(60,token);
                if(child.HasExited) break;
                var ports=new HashSet<int>(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                    .Where(endpoint=>endpoint.Address.Equals(IPAddress.Loopback)).Select(endpoint=>endpoint.Port));
                if(nodes.All(n=>ports.Contains(n.Port))) {
                    ready=true;
                    break;
                }
            }
            if(ready) {
                await Task.WhenAll(nodes.Select(async entry=>{
                    int delay;
                    try {delay=await MeasureHttps(entry.Port,token);}
                    catch(OperationCanceledException) {throw;}
                    catch(Exception) {delay=-2;}
                    report(entry.Index,child.HasExited?-3:delay);
                }));
                return;
            }
        } finally {if(child!=null) EndCore(child);}
        // An invalid outbound can prevent startup. Isolate it without losing the other results.
        if(nodes.Length==1) report(nodes[0].Index,-3);
        else {
            int half=nodes.Length/2;
            await RunBatch(nodes.Take(half).ToArray(),engine,report,token);
            await RunBatch(nodes.Skip(half).ToArray(),engine,report,token);
        }
    }

    async Task TestServers(bool best) {
        if(delayTest!=null || busy || gameTest!=null || updateDownload!=null) return;
        if(profiles.Length==0) {
            Send(new {kind="testEnd",message="Import a subscription first.",failed=true});
            return;
        }
        var source=delayTest=new CancellationTokenSource();
        var token=source.Token;
        var list=profiles;
        string engine=Engine;
        var results=Enumerable.Repeat(-4,list.Length).ToArray();
        int completed=0;
        autoSelect=best && mode!=3;
        string message="Delay test cancelled";
        bool failed=false;
        try {
            Send(new {kind="testing",completed,total=list.Length,engine});
            IProgress<int> updates=new Progress<int>(i=>{
                if(delayTest!=source || token.IsCancellationRequested) return;
                completed++;
                Send(new {kind="testing",completed,total=list.Length,engine,index=i,delay=results[i]});
            });
            Action<int,int> report=(i,value)=>{
                results[i]=value;
                updates.Report(i);
            };
            await Task.Run(async()=>{
                for(int start=0;start<list.Length;start+=BatchSize) {
                    token.ThrowIfCancellationRequested();
                    var group=Enumerable.Range(start,Math.Min(BatchSize,list.Length-start)).ToArray();
                    var prepared=await Task.WhenAll(group.Select(i=>PrepareProbe(list[i],i,engine=="xray",token)));
                    for(int i=0;i<prepared.Length;i++) {
                        if(prepared[i]==null) report(group[i],-3);
                    }
                    await RunBatch(prepared.Where(n=>n!=null).ToArray(),engine,report,token);
                }
            },token);
            token.ThrowIfCancellationRequested();
            if(list!=profiles || engine!=Engine) return;
            var valid=Enumerable.Range(0,list.Length).Where(i=>results[i]>0).OrderBy(i=>results[i]).ToArray();
            Send(new {kind="latency",results});
            failed=valid.Length==0;
            message=engine+" · "+valid.Length+" / "+list.Length+" successful";
            if(!failed && autoSelect && !busy && prefs.Server!=valid[0]) {
                await HandleRequest(json.Serialize(new {action="server",index=valid[0]}));
            }
        } catch(OperationCanceledException) {}
        catch(Exception ex) {failed=true;message=ex.Message;}
        finally {
            delayTest=null;
            source.Dispose();
            Send(new {kind="testEnd",message,failed,completed=!token.IsCancellationRequested && results.All(value=>value!=-4)});
        }
    }
    bool autoSelect;
}
