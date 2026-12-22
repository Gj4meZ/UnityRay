using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class SubscriptionRoutes {
    public IWebProxy Direct {get;private set;}
    public IWebProxy Proxy {get;private set;}
    readonly string password=Guid.NewGuid().ToString("N");

    // Keep these requests independent of normal per-domain rules, including in TUN mode.
    public void Configure(Map config,bool xray,bool tun,bool split) {
        var inputs=((IList)config["inbounds"]).Cast<object>().ToList();
        var outputs=((IList)config["outbounds"]).Cast<object>().ToList();
        string key=xray?"routing":"route";
        if(!config.ContainsKey(key)) config[key]=new Map();
        var route=(Map)config[key];
        var rules=new List<object>();
        var sockets=new List<TcpListener>();
        try {
            Proxy=AddRoute("proxy",xray,inputs,rules,sockets);
            if(tun) {
                if(!split) {
                    if(xray) outputs.Add(new {tag="direct",protocol="freedom"});
                    else outputs.Add(new {tag="direct",type="direct"});
                }
                Direct=AddRoute("direct",xray,inputs,rules,sockets);
            }
            if(route.ContainsKey("rules")) rules.AddRange(((IList)route["rules"]).Cast<object>());
            route["rules"]=rules;
            config["inbounds"]=inputs;
            config["outbounds"]=outputs;
        } finally {foreach(var socket in sockets) socket.Stop();}
    }

    IWebProxy AddRoute(string target,bool xray,List<object> inputs,List<object> rules,List<TcpListener> sockets) {
        var socket=new TcpListener(IPAddress.Loopback,0);
        socket.Start();
        sockets.Add(socket);
        int port=((IPEndPoint)socket.LocalEndpoint).Port;
        const string listen="127.0.0.1";
        string tag="subscription-"+target;
        if(xray) {
            inputs.Add(new {tag,listen,port,protocol="http",settings=new {accounts=new[]{new {user="unityedge",pass=password}}}});
            rules.Add(new {type="field",inboundTag=new[]{tag},outboundTag=target});
        } else {
            inputs.Add(new {tag,listen,listen_port=port,type="http",users=new[]{new {username="unityedge",password}}});
            rules.Add(new {inbound=new[]{tag},action="route",outbound=target});
        }
        return new WebProxy(listen,port) {Credentials=new NetworkCredential("unityedge",password)};
    }
}
