using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Map=System.Collections.Generic.Dictionary<string,object>;

sealed class AppRoute {
    public string path,action;

    public static void SetObserved(List<AppRoute> rules,string file,string action) {
        if(action!="vpn" && action!="direct" && action!="remove")
            throw new ArgumentException("Choose VPN, Direct or remove the rule.");
        int index=rules.FindIndex(rule=>String.Equals(rule.path,file,StringComparison.OrdinalIgnoreCase));
        if(action=="remove") {
            if(index<0) throw new InvalidOperationException("This rule has already been removed.");
            rules.RemoveAt(index);
        } else {
            var rule=new AppRoute {path=file,action=action};
            if(index<0) rules.Add(rule); else rules[index]=rule;
        }
    }
}

sealed class SubscriptionRoutes {
    public IWebProxy Direct {get;private set;}
    public IWebProxy Proxy {get;private set;}
    public int AppVpnPort {get;private set;}
    readonly string password=Guid.NewGuid().ToString("N");

    // Keep these requests independent of normal per-domain rules, including in TUN mode.
    public void Configure(Map config,bool xray,bool tun,bool split,IEnumerable<AppRoute> apps,bool proxifier) {
        var inputs=((IList)config["inbounds"]).Cast<object>().ToList();
        var outputs=((IList)config["outbounds"]).Cast<object>().ToList();
        string key=xray?"routing":"route";
        if(!config.ContainsKey(key)) config[key]=new Map();
        var route=(Map)config[key];
        var rules=new List<object>();
        var sockets=new List<TcpListener>();
        try {
            Proxy=AddRoute("proxy",xray,inputs,rules,sockets);
            var appRules=(apps??Enumerable.Empty<AppRoute>()).ToArray();
            if(!split && (tun || appRules.Any(app=>app.action=="direct"))) {
                if(xray) outputs.Add(new {tag="direct",protocol="freedom"});
                else outputs.Add(new {tag="direct",type="direct"});
            }
            if(tun) Direct=AddRoute("direct",xray,inputs,rules,sockets);
            if(proxifier && appRules.Any(app=>app.action=="vpn")) {
                var socket=new TcpListener(IPAddress.Loopback,0);
                socket.Start();
                sockets.Add(socket);
                AppVpnPort=((IPEndPoint)socket.LocalEndpoint).Port;
                if(xray) {
                    inputs.Add(new {tag="app-vpn",listen="127.0.0.1",port=AppVpnPort,protocol="socks"});
                    rules.Add(new {type="field",inboundTag=new[]{"app-vpn"},outboundTag="proxy"});
                } else {
                    inputs.Add(new {tag="app-vpn",listen="127.0.0.1",listen_port=AppVpnPort,type="socks"});
                    rules.Add(new {inbound=new[]{"app-vpn"},outbound="proxy"});
                }
            }
            foreach(var group in appRules.GroupBy(app=>app.action)) {
                string outbound=group.Key=="direct"?"direct":"proxy";
                if(xray) rules.Add(new {type="field",process=group.Select(app=>app.path.Replace('\\','/')).ToArray(),outboundTag=outbound});
                else rules.Add(new {process_path=group.Select(app=>app.path).ToArray(),outbound});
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
