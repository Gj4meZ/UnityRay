'use strict';
const Profiles=(()=>{
const kinds=['vless','vmess','trojan','shadowsocks','http','socks','wireguard','masque','hysteria'];
const split=x=>String(x||'').split(',').map(v=>v.trim()).filter(Boolean);
function decode(s) {
    return new TextDecoder('utf-8',{fatal:true}).decode(Uint8Array.from(atob(s.replace(/-/g,'+').replace(/_/g,'/')),c=>c.charCodeAt(0)));
}
function parseLink(line) {
    let [scheme,body]=line.split(/:\/\/(.*)/s);
    scheme=scheme.toLowerCase();
    const protocol=({ss:'shadowsocks',hy2:'hysteria',hysteria2:'hysteria',wg:'wireguard',https:'http',socks5:'socks'})[scheme]||scheme;
    if(!kinds.includes(protocol)||!body) throw Error('Unsupported server link');
    if(protocol==='vmess'&&!body.includes('@')) {
        const v=JSON.parse(decode(body.split('#')[0]));
        const f={protocol,name:v.ps||'',address:v.add,port:String(v.port),credential:v.id,
            security:v.tls||'none',network:v.net||'tcp'};
        for(const k of ['host','path','sni','alpn','fp','scy','aid']) if(v[k]!=null) f['q:'+k]=String(v[k]);
        if(v.net==='grpc') f['q:serviceName']=v.path||'';
        if(v.type==='http') f['q:headerType']='http';
        return f;
    }
    const [main,frag]=body.split('#'), [authority,query]=main.split('?');
    let target=authority.replace(/\/$/,'');
    if(!target.includes('@') && ['socks','shadowsocks','http'].includes(protocol)&&!target.includes(':')) target=decode(target);
    const at=target.lastIndexOf('@');
    let credential=at<0?'':decodeURIComponent(target.slice(0,at));
    if(credential && !credential.includes(':') && ['shadowsocks','socks','http'].includes(protocol)) {
        try { credential=decode(credential); } catch {}
    }
    const match=/^(\[[^\]]+\]|[^:/]+):(\d+)$/.exec(target.slice(at+1));
    if(!match) throw Error('Missing server address or port');
    const q=new URLSearchParams(query);
    const secure=['trojan','hysteria','masque'].includes(protocol)||scheme==='https';
    const f={protocol,address:match[1].replace(/^\[|\]$/g,''),port:match[2],name:decodeURIComponent(frag||''),credential,
        network:['hysteria','masque'].includes(protocol)?protocol:q.get('type')||q.get('network')||'tcp',
        security:q.get('security')||(secure||q.get('tls')==='1'?'tls':'none')};
    for(const [k,v] of q) if(!['security','type','network'].includes(k)) f['q:'+k]=v;
    return f;
}
function parse(data) {
    let s=data.trim();
    if(!s.startsWith('[')&&!s.startsWith('{')&&!s.includes('://')) {
        try {s=decode(s).trim()} catch {throw Error('Expected server links, base64 or Xray JSON')}
    }
    let result=[];
    if(/^[\[{]/.test(s)) {
        for(const item of [JSON.parse(s)].flat()) {
            for(const obj of item.outbounds||[item]) if(kinds.includes(obj.protocol))
                result.push({json:JSON.stringify(obj)});
        }
    } else {
        for(const line of s.split(/\r?\n/).map(x=>x.trim()).filter(x=>x&&!x.startsWith('#'))) {
            try {const f=parseLink(line);xray(f);result.push(f)} catch {}
        }
    }
    if(!result.length) throw Error('No compatible servers found');
    return result;
}
function parts(f) {
    const {protocol:p,address:a,credential:c='',network:n,security:s}=f, port=Number(f.port);
    if(!kinds.includes(p)||!a||/[\s/]/.test(a)||!Number.isInteger(port)||port<1||port>65535) throw Error('Check server, address and port');
    const q=Object.fromEntries(Object.entries(f).filter(([k])=>k.startsWith('q:')).map(([k,v])=>[k.slice(2),v]));
    if(!c&&!['socks','http'].includes(p)&&!q.settings) throw Error('Missing credential');
    if(!['tls','reality','none'].includes(s)) throw Error('Unsupported security type');
    if(s==='reality'&&!q.pbk&&!q.password&&!q.realitySettings) throw Error('Missing REALITY public key');
    if(q.plugin) throw Error('Shadowsocks plugins are not supported');
    const [user,pass='']=c.split(/:(.*)/s);
    return {p,a,c,n,s,port,q,user,pass};
}
function flatten(settings) {
    const list=settings.vnext||settings.servers;
    if(!list)return settings;
    if(list.length!==1||list[0].users?.length>1)throw Error('Use one endpoint and account per outbound');
    const {vnext,servers,...base}=settings;
    const {users,...server}=list[0];
    return {...base,...server,...users?.[0]};
}
function xray(f) {
    if(f.json) {
        const obj=JSON.parse(f.json);
        if(!kinds.includes(obj.protocol)||!obj.settings) throw Error('Expected a proxy outbound with settings');
        return {...obj,settings:flatten(obj.settings)};
    }
    const {p,a,c,n,s,port,q,user,pass}=parts(f), ep={address:a,port};
    let settings;
    switch(p) {
    case 'vmess':case 'vless':
        const options=p==='vmess'?{security:q.scy||'auto',alterId:+q.aid||0}:{encryption:q.encryption||'none',flow:q.flow||''};
        settings={...ep,id:c,...options};break;
    case 'hysteria':settings={version:2,...ep};break;
    case 'masque':settings=ep;break;
    case 'wireguard':
        settings={secretKey:c,address:split(q.address||'10.0.0.2/32'),mtu:+q.mtu||1420,
            peers:[{publicKey:q.publickey||q.pbk,preSharedKey:q.presharedkey,endpoint:(a.includes(':')?'['+a+']':a)+':'+port}]};
        if(q.reserved) settings.reserved=split(q.reserved).map(Number);
        break;
    case 'trojan':settings={...ep,password:c};break;
    case 'shadowsocks':settings={...ep,method:user,password:pass};break;
    default:settings={...ep,...(c?{user,pass}:{})};
    }
    const stream={network:n,security:s}, host=q.host||q.sni, path=q.path||'/';
    const headers=q.headers?JSON.parse(q.headers):{};
    if(n==='ws'||n==='httpupgrade') stream[n+'Settings']={path,host,headers};
    else if(n==='grpc') stream.grpcSettings={serviceName:q.serviceName||'',authority:q.authority,multiMode:q.mode==='multi'};
    else if(n==='xhttp') stream.xhttpSettings={host,path,mode:q.mode||'auto',extra:q.extra?JSON.parse(q.extra):undefined};
    else if(n==='kcp') stream.kcpSettings={seed:q.seed,header:{type:q.headerType||'none'}};
    else if(n==='hysteria') stream.hysteriaSettings={version:2,auth:q.auth||c};
    else if(n==='masque') stream.masqueSettings={host,path,user,pass};
    else if(n==='xdrive') stream.xdriveSettings={remoteFolder:q.remoteFolder||path,service:q.service,secrets:split(q.secrets)};
    else if(!['tcp','raw'].includes(n)) throw Error('Unsupported transport');
    else if(q.headerType==='http') stream.tcpSettings={header:{type:'http',request:{path:[path],headers:{Host:split(host||a)}}}};
    const tls={serverName:q.sni||q.serverName||q.host||a,fingerprint:q.fp||'chrome'};
    if(s==='tls') stream.tlsSettings={...tls,alpn:q.alpn?split(q.alpn):undefined};
    if(s==='reality') stream.realitySettings={...tls,password:q.pbk||q.password,shortId:q.sid||'',spiderX:q.spx||'',mldsa65Verify:q.pqv};
    for(const key of [n+'Settings',s+'Settings','sockopt','finalmask']) if(q[key]) stream[key]=JSON.parse(q[key]);
    return {tag:f.name||a,protocol:p,settings:q.settings?flatten(JSON.parse(q.settings)):settings,streamSettings:stream,mux:q.mux?JSON.parse(q.mux):undefined};
}
function sing(f) {
    if(f.json) throw Error('Use Xray for JSON profiles');
    const {p,a,c,n,s,port,q}=parts(f);
    if(!['vless','trojan'].includes(p)||!['tcp','raw','ws','httpupgrade','grpc'].includes(n)||q.encryption&&q.encryption!=='none'||q.settings||q.headerType&&q.headerType!=='none')
        throw Error('Switch to Xray for this profile');
    const out={type:p,server:a,server_port:port,...(p==='vless'?{uuid:c,flow:q.flow,packet_encoding:q.packetEncoding}:{password:c})};
    if(s!=='none') {
        out.tls={enabled:true,server_name:q.sni||q.host||a,alpn:q.alpn?split(q.alpn):undefined};
        if(q.fp||s==='reality') out.tls.utls={enabled:true,fingerprint:q.fp||'chrome'};
        if(s==='reality') out.tls.reality={enabled:true,public_key:q.pbk||q.password,short_id:q.sid||''};
    }
    if(n==='ws') out.transport={type:n,path:q.path||'/',headers:{Host:q.host,...(q.headers?JSON.parse(q.headers):{})}};
    if(n==='httpupgrade') out.transport={type:n,host:q.host,path:q.path||'/'};
    if(n==='grpc') out.transport={type:n,service_name:q.serviceName||''};
    return out;
}
function name(f) {return f.json?JSON.parse(f.json).tag||JSON.parse(f.json).protocol:f.name||f.address}
function refresh(previous,items) {
    const result=items.map(original=>({original}));
    const mapping=new Map();
    for(const old of previous) {
        const f=old.original;
        let matches=result.filter(r=>JSON.stringify(r.original)===JSON.stringify(f));
        if(!matches.length) matches=result.filter(r=>name(r.original)===name(f)&&r.original.protocol===f.protocol);
        if(matches.length!==1||[...mapping.values()].includes(matches[0])) {
            if(old.edit) throw Error('Edited server missing or ambiguous. Original list kept.');
            continue;
        }
        const item=matches[0];
        mapping.set(old,item);
        if(old.edit) {
            item.edit={...item.original};
            if(old.edit.json) item.edit=old.edit;
            else for(const k of new Set([...Object.keys(f),...Object.keys(old.edit)])) {
                if(old.edit[k]!==f[k]) {
                    if(k in old.edit) item.edit[k]=old.edit[k]; else delete item.edit[k];
                }
            }
            xray(item.edit);
        }
    }
    return {result,mapping};
}
return {parse,xray,sing,name,refresh};
})();
if(typeof module!=='undefined') module.exports=Profiles;
