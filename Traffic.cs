using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

class TrafficMeter {
    readonly bool xray;
    readonly bool splitRouting;
    readonly string address;
    readonly string secret=Guid.NewGuid().ToString("N");
    readonly Counters direct=new Counters(),proxy=new Counters();
    Dictionary<string,Counters> previous=new Dictionary<string,Counters>();
    public bool Reading;
    public long TotalBytes;
    public AppUsage Apps;

    public TrafficMeter(bool useXray,bool iran) {
        xray=useXray;
        splitRouting=iran;
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        try { address=listener.LocalEndpoint.ToString(); }
        finally { listener.Stop(); }
    }

    public readonly SubscriptionRoutes Subscriptions=new SubscriptionRoutes();

    public string Configure(string config,bool tun,bool locked=false,IEnumerable<AppRoute> apps=null,bool proxifier=false) {
        var json=new JavaScriptSerializer();
        var root=json.Deserialize<Map>(config);
        ((Map)((System.Collections.IList)root["outbounds"])[0])["tag"]="proxy";
        Subscriptions.Configure(root,xray,tun && !locked,splitRouting,apps,proxifier);
        if(xray) {
            root["stats"]=new {};
            root["metrics"]=new {tag="metrics",listen=address};
            ((Map)root["policy"])["system"]=new {statsOutboundUplink=true,statsOutboundDownlink=true};
        } else {
            root["experimental"]=new {clash_api=new {external_controller=address,secret}};
        }
        return json.Serialize(root);
    }
    class Counters {
        public long down,up;
        public void Add(Counters current,Counters old) {
            down+=Math.Max(0,current.down-old.down);
            up+=Math.Max(0,current.up-old.up);
        }
    }
    class Connection {
        public Metadata metadata {get;set;}
        public string id {get;set;}
        public string[] chains {get;set;}
        public long download {get;set;}
        public long upload {get;set;}
    }
    class Metadata {
        public string network {get;set;}
        public string sourcePort {get;set;}
        public string processPath {get;set;}
    }
    class Snapshot {
        public Connection[] connections {get;set;}
        public long downloadTotal {get;set;}
        public long uploadTotal {get;set;}
        public Dictionary<string,Dictionary<string,Dictionary<string,long>>> stats {get;set;}
    }
    static Counters ReadTag(Dictionary<string,Dictionary<string,long>> tags,string key) {
        var result=new Counters();
        Dictionary<string,long> tag;
        if(tags.TryGetValue(key,out tag)) {
            tag.TryGetValue("downlink",out result.down);
            tag.TryGetValue("uplink",out result.up);
        }
        return result;
    }
    public object Read() {
        if(Apps==null) return ReadCore(null);
        Apps.Begin(!xray);
        if(!xray) return ReadCore(null);
        var usage=Apps.Snapshot(true);
        try {return ReadCore(usage);}
        catch(Exception) {return new {kind="trafficError",apps=usage};}
    }
    object ReadCore(object usage) {
        var request=WebRequest.CreateHttp("http://"+address+(xray?"/debug/vars":"/connections"));
        request.Proxy=null;
        request.AllowAutoRedirect=false;
        request.Timeout=1500;
        request.ReadWriteTimeout=1500;
        if(!xray) request.Headers["Authorization"]="Bearer "+secret;
        Snapshot data;
        using(var response=request.GetResponse())
        using(var reader=new System.IO.StreamReader(response.GetResponseStream())) {
            data=new JavaScriptSerializer {MaxJsonLength=16000000}.Deserialize<Snapshot>(reader.ReadToEnd());
        }
        if(xray) {
            var tags=data.stats["outbound"];
            var d=ReadTag(tags,"direct");
            var p=ReadTag(tags,"proxy");
            foreach(var key in new[]{"game-a","game-b"}) {
                var game=ReadTag(tags,key);
                p.down+=game.down;
                p.up+=game.up;
            }
            TotalBytes=p.down+p.up+d.down+d.up;
            return new {kind="traffic",direct=d,proxy=p,down=d.down+p.down,up=d.up+p.up,apps=usage};
        }
        // Closed connections disappear from the Clash API. Keep only observed deltas by ID.
        var active=new Dictionary<string,Counters>();
        foreach(var connection in data.connections??new Connection[0]) {
            if(connection.chains==null || connection.id==null) continue;
            var current=new Counters {down=connection.download,up=connection.upload};
            Counters old;
            if(!previous.TryGetValue(connection.id,out old)) old=new Counters();
            var meta=connection.metadata;
            if(Apps!=null && meta!=null) Apps.Add(meta.network,meta.sourcePort,meta.processPath,
                Math.Max(0,current.down-old.down),Math.Max(0,current.up-old.up),
                connection.chains.Contains("direct"),connection.chains.Contains("proxy"));
            if(connection.chains.Contains("direct")) direct.Add(current,old);
            else if(connection.chains.Contains("proxy")) proxy.Add(current,old);
            active[connection.id]=current;
        }
        previous=active;
        if(!splitRouting && Subscriptions.Direct==null) {
            proxy.down=data.downloadTotal;
            proxy.up=data.uploadTotal;
        }
        return new {kind="traffic",direct,proxy,down=data.downloadTotal,up=data.uploadTotal,apps=Apps==null?null:Apps.Snapshot(false)};
    }
}
