using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Text;
using System.Web;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

partial class Profile {
    Map native;
    static string Unpack(string value) {
        var data=string.Concat(value.Split((char[])null,StringSplitOptions.RemoveEmptyEntries))
            .Replace('-','+').Replace('_','/');
        return Encoding.UTF8.GetString(Convert.FromBase64String(data.PadRight((data.Length+3)/4*4,'=')));
    }
    public static bool IsProxyLink(string value) {
        Uri url;
        return Uri.TryCreate(value,UriKind.Absolute,out url) && url.UserInfo.Length>0;
    }
    static string Field(Map obj,string name,string fallback="") {
        object value;
        return obj!=null && obj.TryGetValue(name,out value) && value!=null?value.ToString():fallback;
    }
    static string Network(string name) {
        switch(name.ToLowerInvariant()) {
            case "": return "tcp";
            case "websocket": return "ws";
            case "splithttp": return "xhttp";
            case "mkcp": return "kcp";
            case "http-upgrade": return "httpupgrade";
            default: return name.ToLowerInvariant();
        }
    }
    // Only import individual outbounds. UnityEdge owns listeners, routing and control APIs.
    static void ReadNative(object value,List<Profile> result) {
        var list=value as IList;
        if(list!=null) {
            foreach(var entry in list) ReadNative(entry,result);
            return;
        }
        var obj=value as Map;
        if(obj==null) return;
        if(obj.ContainsKey("outbounds")) {
            ReadNative(obj["outbounds"],result);
            return;
        }
        string kind=Field(obj,"protocol");
        if(new[]{"","direct","freedom","block","blackhole","loopback","dns"}.Contains(kind)) return;
        var settings=obj.ContainsKey("settings")?obj["settings"] as Map:null;
        var stream=obj.ContainsKey("streamSettings")?obj["streamSettings"] as Map:null;
        var server=settings;
        foreach(string key in new[]{"vnext","servers","peers"}) {
            if(settings==null || !settings.ContainsKey(key)) continue;
            var servers=settings[key] as IList;
            if(servers!=null && servers.Count>0) server=servers[0] as Map;
        }
        string tag=Field(obj,"tag",kind);
        string endpoint=Field(server,"address",Field(server,"endpoint",tag));
        int number;
        int.TryParse(Field(server,"port"),out number);
        result.Add(new Profile {native=obj,protocol=kind,Host=endpoint,port=number,
            Label=tag+" · "+kind,security=Field(stream,"security","none"),transport=Field(stream,"network","tcp")});
    }
    static Profile Vmess(string encoded) {
        var data=new JavaScriptSerializer().Deserialize<Map>(Unpack(encoded));
        var q=new NameValueCollection();
        foreach(string key in new[]{"host","path","sni","fp","alpn","scy","aid"}) {
            if(Field(data,key)!="") q[key]=Field(data,key);
        }
        string network=Network(Field(data,"net"));
        if(network=="grpc") q["serviceName"]=q["path"];
        q["headerType"]=Field(data,"type");
        return new Profile {protocol="vmess",Host=Field(data,"add"),port=int.Parse(Field(data,"port")),
            id=Field(data,"id"),query=q,transport=network,security=Field(data,"tls")==""?"none":Field(data,"tls"),
            Label=Field(data,"ps",Field(data,"add"))+" · vmess"};
    }
    static Profile Link(string line) {
        if(line.StartsWith("vmess://",StringComparison.OrdinalIgnoreCase) && !line.Contains("@"))
            return Vmess(line.Substring(8).Split('#')[0]);
        if(line.StartsWith("ss://",StringComparison.OrdinalIgnoreCase) && !line.Contains("@")) {
            var pieces=line.Substring(5).Split(new[]{'#'},2);
            string decoded=Unpack(pieces[0]);
            int at=decoded.LastIndexOf('@');
            if(at<1) return null;
            line="ss://"+Uri.EscapeDataString(decoded.Substring(0,at))+decoded.Substring(at)+(pieces.Length==2?"#"+pieces[1]:"");
        }
        Uri uri;
        if(!Uri.TryCreate(line,UriKind.Absolute,out uri) || uri.Port<1 || uri.DnsSafeHost=="") return null;
        string kind=uri.Scheme;
        if(kind=="ss") kind="shadowsocks";
        if(kind=="socks5") kind="socks";
        if(kind=="hy2" || kind=="hysteria2") kind="hysteria";
        if(kind=="wg") kind="wireguard";
        var q=HttpUtility.ParseQueryString(uri.Query);
        string credential=Decode(uri.UserInfo);
        if(kind=="shadowsocks" && !credential.Contains(":")) credential=Unpack(credential);
        if(kind=="socks" && credential!="" && !credential.Contains(":")) {
            try {credential=Unpack(credential);}
            catch(FormatException) {return null;}
        }
        bool secure=kind=="https" || kind=="trojan" || kind=="hysteria" || kind=="masque";
        if(kind=="https") kind="http";
        if(credential=="" && kind!="socks" && kind!="http" && q["settings"]==null) return null;
        if(q["path"]==null && uri.AbsolutePath.Length>1) q["path"]=Decode(uri.AbsolutePath);
        if(q["type"]=="httpupgrade" && String.IsNullOrEmpty(q["path"])) q["path"]="/";
        string network=kind=="hysteria" || kind=="masque"?kind:"tcp";
        return new Profile {Host=uri.DnsSafeHost,port=uri.Port,id=credential,protocol=kind,query=q,
            Label=(uri.Fragment.Length>1?Decode(uri.Fragment.Substring(1)):uri.Host)+" · "+kind,
            security=(q["security"]??(secure?"tls":"none")).ToLowerInvariant(),
            transport=Network(q["type"]??q["network"]??network)};
    }
    public static Profile[] Parse(string body) {
        var result=new List<Profile>();
        body=body.Trim().TrimStart('\uFEFF').Trim();
        if(!body.Contains("://") && !body.StartsWith("{") && !body.StartsWith("[")) body=Unpack(body).Trim();
        if(body.StartsWith("{") || body.StartsWith("[")) {
            ReadNative(new JavaScriptSerializer {MaxJsonLength=16000000}.DeserializeObject(body),result);
        } else {
            foreach(var line in body.Split('\n')) {
                try {
                    var p=Link(line.Trim());
                    if(p!=null && p.port>0 && p.port<=65535 && p.Host!="") result.Add(p);
                } catch(FormatException) {} catch(ArgumentException) {} catch(OverflowException) {}
            }
        }
        if(result.Count==0) throw new Exception("No proxy links or Xray outbounds found.");
        return result.ToArray();
    }

    object ProtocolSettings(string address,string flow) {
        if(query["settings"]!=null) return new JavaScriptSerializer().Deserialize<Map>(query["settings"]);
        var login=id.Split(new[]{':'},2);
        string user=login[0],pass=login.Length==2?login[1]:"";
        switch(protocol) {
            case "vless":
                return new {vnext=new[]{new {address,port,users=new[]{new {id,flow,encryption=query["encryption"]??"none"}}}}};
            case "vmess":
                return new {vnext=new[]{new {address,port,users=new[]{new {id,security=query["scy"]??"auto",alterId=int.Parse(query["aid"]??"0")}}}}};
            case "trojan":
                return new {servers=new[]{new {address,port,password=id}}};
            case "shadowsocks":
                if(query["plugin"]!=null) throw new Exception("Use a native Xray outbound for plugin settings.");
                return new {servers=new[]{new {address,port,method=user,password=pass}}};
            case "http":
            case "socks":
                if(id=="") return new {servers=new[]{new {address,port}}};
                return new {servers=new[]{new {address,port,users=new[]{new {user,pass}}}}};
            case "hysteria": return new {version=2,address,port};
            case "masque": return new {address,port};
            case "wireguard":
                var wg=new Map {{"secretKey",id},{"noKernelTun",true},{"peers",new[]{new {
                    endpoint=(address.Contains(":")?"["+address+"]":address)+":"+port,
                    publicKey=query["publickey"]??query["pbk"],preSharedKey=query["presharedkey"]??""}}}};
                if(query["address"]!=null) wg["address"]=query["address"].Split(',');
                if(query["mtu"]!=null) wg["mtu"]=int.Parse(query["mtu"]);
                if(query["reserved"]!=null) wg["reserved"]=query["reserved"].Split(',').Select(int.Parse).ToArray();
                return wg;
            default: throw new Exception("Import the native Xray outbound JSON for "+protocol+".");
        }
    }

    object XrayOutbound(string address,string host,string path,string sni,string flow) {
        var json=new JavaScriptSerializer();
        var stream=new Map {{"network",transport},{"security",security}};
        if(security=="tls" || security=="reality") {
            var tls=new Map {{"serverName",sni},{"fingerprint",query["fp"]??"chrome"}};
            if(security=="reality") {
                tls["publicKey"]=query["pbk"]??query["password"];
                tls["shortId"]=query["sid"]??"";
                if(query["spx"]!=null) tls["spiderX"]=query["spx"];
                if(query["pqv"]!=null) tls["mldsa65Verify"]=query["pqv"];
            } else if(query["alpn"]!=null) tls["alpn"]=query["alpn"].Split(',');
            stream[security+"Settings"]=tls;
        }
        switch(transport) {
            case "ws":
            case "httpupgrade":
                var http=new Map{{"path",path},{"host",host}};
                if(query["headers"]!=null) http["headers"]=json.Deserialize<Map>(query["headers"]);
                stream[transport+"Settings"]=http;
                break;
            case "grpc":
                stream["grpcSettings"]=new {serviceName=query["serviceName"]??"",authority=query["authority"]??"",multiMode=query["mode"]=="multi"};
                break;
            case "xhttp":
                var xhttp=new Map{{"host",host},{"path",path},{"mode",query["mode"]??"auto"}};
                if(!String.IsNullOrWhiteSpace(query["extra"])) xhttp["extra"]=json.Deserialize<Map>(query["extra"]);
                stream["xhttpSettings"]=xhttp;
                break;
            case "tcp":
            case "raw":
                if(query["headerType"]=="http")
                    stream["tcpSettings"]=new {header=new {type="http",request=new {path=path.Split(','),headers=new {Host=host.Split(',')}}}};
                break;
            case "kcp":
                var kcp=new Map();
                if(query["seed"]!=null) kcp["seed"]=query["seed"];
                if(query["headerType"]!=null) kcp["header"]=new {type=query["headerType"]};
                stream["kcpSettings"]=kcp;
                break;
            case "hysteria":
                stream["hysteriaSettings"]=new {version=2,auth=query["auth"]??id};
                break;
            case "masque":
                var login=id.Split(new[]{':'},2);
                stream["masqueSettings"]=new {host,path,user=login[0],pass=login.Length>1?login[1]:""};
                break;
            case "xdrive":
                stream["xdriveSettings"]=new {remoteFolder=query["remoteFolder"]??path,service=query["service"],secrets=(query["secrets"]??"").Split(',')};
                break;
        }
        // Forward native transport options to the installed core, including future networks.
        foreach(string key in new[]{transport+"Settings",security+"Settings","finalmask","sockopt"}) {
            if(query[key]!=null) stream[key]=json.Deserialize<Map>(query[key]);
        }
        var outbound=new Map {{"protocol",protocol},{"settings",ProtocolSettings(address,flow)},{"streamSettings",stream}};
        if(query["mux"]!=null) outbound["mux"]=json.Deserialize<Map>(query["mux"]);
        return outbound;
    }
}
