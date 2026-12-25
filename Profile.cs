using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

partial class Profile {
    public string Label, Host;
    string protocol, id, security, transport;
    int port;
    public int Port { get { return port; } }
    public string Transport { get { return transport+" · "+security; } }
    public string Protocol { get { return protocol.ToUpperInvariant(); } }
    System.Collections.Specialized.NameValueCollection query;

    public override string ToString() { return Label; }
    static string Decode(string s) { return Uri.UnescapeDataString(s); }
    public async System.Threading.Tasks.Task<string> Resolve(bool xray) {
        if(native!=null) {
            if(!xray) throw new Exception("Select Xray for native Xray profiles.");
            return Host;
        }
        var addresses=await Dns.GetHostAddressesAsync(Host);
        return addresses.OrderBy(ip=>ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork).First().ToString();
    }

    public object Outbound(bool xray, string address) {
        if(native!=null) {
            if(!xray) throw new Exception("Select Xray for native profiles.");
            return native;
        }
        string sni=query["sni"] ?? Host;
        string path=query["path"] ?? "/";
        string host=query["host"];
        if(String.IsNullOrWhiteSpace(host)) host=transport=="httpupgrade"?sni:Host;
        string flow=query["flow"] ?? "";
        if(xray) return XrayOutbound(address,host,path,sni,flow);
        if(protocol!="vless" && protocol!="trojan") throw new Exception("Select Xray for "+Protocol+".");
        if(security!="none" && security!="tls" && security!="reality")
            throw new Exception("Unsupported security: "+security);
        if(transport!="tcp" && transport!="raw" && transport!="ws" && transport!="grpc" && transport!="httpupgrade")
            throw new Exception("Select Xray for "+transport+".");
        var outbound=new Map{{"type",protocol},{"server",address},{"server_port",port}};
        outbound[protocol=="vless"?"uuid":"password"]=id;
        if(protocol=="vless") {
            if((query["encryption"] ?? "none")!="none") throw new Exception("Use Xray for VLESS encryption.");
            outbound["flow"]=flow;
            outbound["packet_encoding"]=query["packetEncoding"]??"xudp";
        }
        if(security!="none") {
            var tls=new Map{{"enabled",true},{"server_name",sni}};
            if(query["fp"]!=null || security=="reality")
                tls["utls"]=new {enabled=true,fingerprint=query["fp"] ?? "chrome"};
            if(security=="reality") tls["reality"]=new {enabled=true,public_key=query["pbk"],short_id=query["sid"] ?? ""};
            if(query["alpn"]!=null) tls["alpn"]=query["alpn"].Split(',');
            outbound["tls"]=tls;
        }
        if(transport=="httpupgrade") outbound["transport"]=new {type="httpupgrade",host,path};
        if(transport=="ws") {
            var headers=new JavaScriptSerializer().Deserialize<Map>(query["headers"]??"{}");
            headers["Host"]=host;
            outbound["transport"]=new {type="ws",path,headers};
        }
        if(transport=="grpc") outbound["transport"]=new {type="grpc",service_name=query["serviceName"] ?? ""};
        return outbound;
    }

    public static string Adapter(bool xray,bool gaming) {
        return (gaming?"UnityEdge-Game-":"UnityEdge-")+(xray?"Xray":"sing");
    }
    public string Config(bool xray,bool tun,string address,int local,int mtu=1400,string rulesDir=null,bool gaming=false,IEnumerable<string> lanAddresses=null,int lanPort=10808) {
        bool gameTunnel=tun && gaming;
        var json=new JavaScriptSerializer();
        const string listen="127.0.0.1";
        if(xray) {
            var sniffing=new {enabled=rulesDir!=null,destOverride=new[]{"http","tls","quic"},routeOnly=true};
            var inputs=new List<object> {new {listen,port=local,protocol="socks",settings=new {udp=true,ip=listen},sniffing}};
            foreach(string host in lanAddresses??Enumerable.Empty<string>())
                inputs.Add(new {listen=host,port=lanPort,protocol="socks",settings=new {udp=true,ip=host},sniffing});
            if(tun) inputs.Insert(0,new {protocol="tun",tag="unity-tun",sniffing,settings=new {
                name=Adapter(true,gameTunnel),mtu,
                gateway=new[]{"172.28.254.1/30","fd76:554e:6974::1/126"},
                dns=new[]{"1.1.1.1","1.0.0.1"},
                autoSystemRoutingTable=new[]{"0.0.0.0/0","::/0"},
                autoOutboundsInterface="auto",autoSystemWfpBlockLeak=new[]{"dns"}
            }});
            var proxy=json.Deserialize<Map>(json.Serialize(Outbound(true,address)));
            proxy["tag"]="proxy";
            var policy=new Map();
            if(gameTunnel) policy["levels"]=new Map{{"0",new {connIdle=300,bufferSize=64}}};
            if(rulesDir==null) return json.Serialize(new {policy,inbounds=inputs,outbounds=new[]{proxy}});
            return json.Serialize(new {
                policy,inbounds=inputs, outbounds=new object[]{proxy,new {protocol="freedom",tag="direct"}},
                routing=new {domainStrategy="IPOnDemand",rules=new object[]{
                    new {type="field",domain=new[]{"domain:ir","geosite:category-ir"},outboundTag="direct"},
                    new {type="field",ip=new[]{"geoip:ir"},outboundTag="direct"},
                    new {type="field",network="tcp,udp",outboundTag="proxy"}
                }}
            });
        }
        var inbounds=new List<object> {new {type="mixed",listen,listen_port=local}};
        foreach(string host in lanAddresses??Enumerable.Empty<string>())
            inbounds.Add(new {type="mixed",listen=host,listen_port=lanPort});
        if(tun) inbounds.Insert(0,new {
            type="tun",tag="unity-tun",interface_name=Adapter(false,gameTunnel),mtu,stack="system",address=new[]{"172.28.254.1/30","fd76:554e:6974::1/126"},
            auto_route=true,strict_route=true,udp_timeout=gameTunnel?"5m":"3m",dns_address=new[]{"1.1.1.1","1.0.0.1"}
        });
        object outbound=Outbound(false,address);
        if(rulesDir!=null) {
            ((Map)outbound)["tag"]="proxy";
            var sets=new[]{"geoip-ir","geosite-category-ir"}.Select(tag=>new {
                type="local",format="binary",tag,path=System.IO.Path.Combine(rulesDir,tag+".srs")
            }).ToArray();
            return json.Serialize(new {
                inbounds,outbounds=new[]{outbound,new {type="direct",tag="direct"}},
                dns=new {servers=new[]{new {type="udp",tag="dns",server="1.1.1.1",detour="proxy"}}},
                route=new {auto_detect_interface=true,final="proxy",default_domain_resolver="dns",rule_set=sets,
                    rules=new object[]{
                        new {action="sniff",network="tcp",sniffer=new[]{"http","tls"},timeout="100ms"},
                        new {action="sniff",network="udp",port=gameTunnel?new[]{443}:new int[0],sniffer=new[]{"quic"},timeout="100ms"},
                        new {domain_suffix=new[]{".ir"},outbound="direct"},
                        new {rule_set=new[]{"geosite-category-ir"},outbound="direct"},
                        new {action="resolve"},
                        new {rule_set=new[]{"geoip-ir"},outbound="direct"}
                    }}
            });
        }
        return json.Serialize(new {inbounds,outbounds=new[]{outbound},route=new {auto_detect_interface=true}});
    }
}
