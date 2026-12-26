'use strict';
const Routing=(()=>{
// In 0.1.0 and 0.1.1 proxy "all" meant local-only, and "only" was the
// workaround for automatic routing. Keep the old selection available for reuse.
function upgradeProxy(db) {
    if(db.proxyPolicyVersion===1)return false;
    db.proxy.policy='all';
    db.proxyPolicyVersion=1;
    return true;
}
function entries(input) {
    const ip=[],domain=[];
    for(const term of input.toLowerCase().split(/[\s,]+/).filter(Boolean)) {
        if(term.includes(':')||/^\d+(\.\d+){3}(\/\d+)?$/.test(term)) {
            const [addr,bits,...rest]=term.split('/');
            const v6=addr.includes(':');
            try {
                if(rest.length||!addr||!v6&&addr.split('.').some(x=>Number(x)>255)||
                   bits!=null&&(!/^\d+$/.test(bits)||Number(bits)>(v6?128:32))) throw Error();
                new URL('http://'+(v6?'['+addr+']':addr));
            } catch {throw Error('Invalid IP or subnet: '+term)}
            ip.push(term);
        } else {
            const suffix=term.replace(/^\*\./,'');
            if(!/^[a-z0-9-]+(\.[a-z0-9-]+)*$/.test(suffix)) throw Error('Invalid domain: '+term);
            domain.push('domain:'+suffix);
        }
    }
    return {ip,domain};
}
function make(opts,f,probe=false) {
    const {mode,port,mtu,lan,apps,policy,iran,dns,blockUdp,engine}=opts;
    const vpn=mode==='tun'||policy!=='local';
    if(!probe&&policy==='only'&&!apps.length) throw Error('Select at least one app in Routing');
    if(!Number.isInteger(port)||port<1024||port>65535) throw Error('Local port must be 1024–65535');
    if(!Number.isInteger(mtu)||mtu<1280||mtu>1500) throw Error('MTU must be 1280–1500');
    if(!/^\d+(\.\d+){3}$/.test(dns)||dns.split('.').some(x=>+x>255)) throw Error('Enter a valid IPv4 DNS server');
    const sing=engine==='sing-box'?Profiles.sing(f):null;
    const upstream=sing?{protocol:'socks',settings:{address:'127.0.0.1'}}:Profiles.xray(f);
    const outbounds=[{...upstream,tag:'proxy'}];
    const config={log:{loglevel:'none'},outbounds};
    if(probe) return {config,sing};
    outbounds.push({protocol:'freedom',tag:'direct'},{protocol:'blackhole',tag:'block'});
    const sniffing={enabled:true,destOverride:['http','tls','quic'],routeOnly:true};
    config.inbounds=[{tag:'local',listen:lan?'0.0.0.0':'127.0.0.1',port,protocol:'socks',settings:{udp:true,auth:'noauth'},sniffing}];
    if(vpn) config.inbounds.push({tag:'vpn',protocol:'tun',settings:{name:'UnityRay',mtu},sniffing});
    const rules=[];
    const rule=(outboundTag,params)=>rules.push({type:'field',outboundTag,...params});
    // Trigger Android UID resolution for recent connections without changing the route.
    if(vpn) rule('block',{inboundTag:['vpn'],process:['2147483647']});
    // Resolve the tunnel's own DNS requests over the proxy even for TCP-only upstreams.
    // Limit interception to the configured resolver. Other DNS destinations retain their rules.
    if(vpn&&opts.dnsMode!=='udp'){
        const servers=['1.1.1.1','8.8.8.8'].includes(dns)?
            [dns,dns==='1.1.1.1'?'8.8.8.8':'1.1.1.1'].map(ip=>'https://'+ip+'/dns-query'):['tcp://'+dns];
        config.dns={tag:'resolver',servers,enableParallelQuery:true,queryStrategy:'UseIP'};
        outbounds.push({tag:'dns-out',protocol:'dns',settings:{}});
        rule('proxy',{inboundTag:['resolver']});
        rule('dns-out',{inboundTag:['vpn','local'],ip:[dns],port:'53',network:'tcp,udp'});
    }
    if(blockUdp) rule('block',{network:'udp',port:'1-52,54-65535'});
    for(const tag of ['block','proxy','direct']) {
        if(tag==='proxy'&&(opts.defaultRoute==='direct'||opts.direct?.trim()||iran)){
            // Never credit a direct route for a successful upstream check.
            rule('proxy',{inboundTag:['local'],domain:['full:api.ipify.org','full:checkip.amazonaws.com','full:www.gstatic.com']});
        }
        const {domain,ip}=entries(opts[tag]||'');
        if(domain.length) rule(tag,{domain});
        if(ip.length) rule(tag,{ip});
    }
    if(iran) {
        rule('direct',{domain:['domain:ir','geosite:category-ir']});
        rule('direct',{ip:['geoip:ir']});
    }
    if(opts.defaultRoute==='direct') rule('direct',{network:'tcp,udp'});
    config.routing={domainStrategy:'AsIs',rules};
    config.stats={};
    config.policy={system:{statsOutboundDownlink:true,statsOutboundUplink:true}};
    const scoped=policy==='only'||policy==='except';
    return {vpn,config,sing,port,mtu,dns,apps:scoped?apps:[],policy,mode,checkDns:!!config.dns};
}
return {entries,make,upgradeProxy};
})();
if(typeof module!=='undefined') module.exports=Routing;
