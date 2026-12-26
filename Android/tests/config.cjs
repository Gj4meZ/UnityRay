const {test}=require('node:test');
const assert=require('node:assert/strict');
global.Profiles=require('../src/main/assets/profiles.js');
const Routing=require('../src/main/assets/routing.js');
const uuid='c64364aa-33a5-4281-b32a-59f318a7cd12';
const link='vless://'+uuid+'@edge.example:443?security=tls&type=ws&path=%2Fhello&host=front.example&sni=cert.example&fp=firefox&alpn=h2%2Chttp%2F1.1#Demo';
const [server]=Profiles.parse(link);
const opts={mode:'tun',dns:'1.1.1.1',mtu:1400,port:10808,policy:'all',apps:[]};
test('both engines preserve WS transport and TLS fields',()=>{
    const x=Profiles.xray(server),s=Profiles.sing(server);
    assert.equal(x.settings.id,uuid);
    assert.equal(x.settings.address,'edge.example');
    assert.equal(x.streamSettings.wsSettings.path,'/hello');
    assert.equal(x.streamSettings.wsSettings.host,s.transport.headers.Host);
    assert.equal(s.tls.server_name,'cert.example');
    assert.equal(s.tls.utls.fingerprint,'firefox');
    assert.deepEqual(s.tls.alpn,['h2','http/1.1']);
});
test('Unicode, encoded links, IPv6 and authenticated proxy',()=>{
    const raw='http://usr:p%40ss@[2001:db8::1]:8800#'+encodeURIComponent('تهران');
    const [f]=Profiles.parse(Buffer.from(raw).toString('base64'));
    assert.equal(Profiles.name(f),'تهران');
    assert.deepEqual(Profiles.xray(f).settings,{address:'2001:db8::1',port:8800,user:'usr',pass:'p@ss'});
});
test('convert nested Windows JSON and ignore source listeners and routing',()=>{
    const [f]=Profiles.parse(JSON.stringify({inbounds:[{port:9000}],outbounds:[{protocol:'vless',settings:{vnext:[{address:'test',port:443,users:[{id:uuid}]}]}},{protocol:'freedom'}]}));
    const spec=Routing.make(opts,f);
    assert.deepEqual(spec.config.outbounds[0].settings,{address:'test',port:443,id:uuid});
    assert.equal(spec.config.inbounds[0].port,10808);
});
test('Set Proxy defaults to all apps with a local listener and tunnel DNS',()=>{
    assert.equal(Routing.make(opts,server).config.inbounds[1].protocol,'tun');
    const all=Routing.make({...opts,mode:'proxy',apps:['old.selection']},server);
    assert.equal(all.policy,'all');
    assert.equal(all.vpn,true);
    assert.deepEqual(all.apps,[]);
    assert.deepEqual(all.config.inbounds.map(i=>i.tag),['local','vpn']);
    assert.equal(all.checkDns,true);
});
test('local-only and per-app modes remain selectable',()=>{
    const local=Routing.make({...opts,mode:'proxy',policy:'local'},server);
    assert.equal(local.vpn,false);
    assert.equal(local.config.inbounds.length,1);
    assert.equal(local.config.inbounds[0].listen,'127.0.0.1');
    const hybrid={...opts,mode:'proxy',policy:'only'};
    assert.throws(()=>Routing.make(hybrid,server));
    assert.equal(Routing.make({...hybrid,apps:['android.test']},server).vpn,true);
    const except=Routing.make({...hybrid,policy:'except',apps:['android.test']},server);
    assert.equal(except.vpn,true);
    assert.deepEqual(except.apps,['android.test']);
});
test('upgrade once without erasing previous selections, TUN settings or destination rules',()=>{
    for(const previous of ['only','all']){
        const db={proxy:{policy:previous,apps:['a.b'],direct:'example.org'},tun:{policy:'except',apps:['a.c']}};
        assert.equal(Routing.upgradeProxy(db),true);
        assert.deepEqual(db.proxy,{policy:'all',apps:['a.b'],direct:'example.org'});
        assert.deepEqual(db.tun,{policy:'except',apps:['a.c']});
        db.proxy.policy='local';
        assert.equal(Routing.upgradeProxy(db),false);
        assert.equal(db.proxy.policy,'local');
    }
});
test('manual rules take precedence over Iran Direct',()=>{
    const config=Routing.make({...opts,mode:'proxy',policy:'local',iran:true,block:'bad.example',direct:'192.168.0.0/16',proxy:'ir'},server).config;
    const rules=config.routing.rules;
    assert.deepEqual(rules.map(r=>r.outboundTag),['block','proxy','proxy','direct','direct','direct']);
    assert.deepEqual(rules[1].inboundTag,['local']);
    assert.ok(rules[1].domain.includes('full:api.ipify.org'));
    assert.deepEqual(rules[2].domain,['domain:ir']);
    assert.deepEqual(rules[3].ip,['192.168.0.0/16']);
    for(const x of ['2001:db8::1/129','10.0.0.1/80','999.0.0.1','https://x'])assert.throws(()=>Routing.entries(x));
});
test('refresh keeps local changes and refuses ambiguous matches',()=>{
    const prev=[{original:server,edit:{...server,'q:path':'/mine'}}];
    const incoming={...server,address:'updated.example'};
    assert.equal(Profiles.refresh(prev,[incoming]).result[0].edit.address,'updated.example');
    assert.equal(Profiles.refresh(prev,[incoming]).result[0].edit['q:path'],'/mine');
    assert.throws(()=>Profiles.refresh(prev,[incoming,incoming]));
    assert.throws(()=>Profiles.refresh(prev,[]));
});
test('sing-box refuses unsupported transports and JSON',()=>{
    assert.throws(()=>Profiles.sing({...server,network:'xhttp'}));
    assert.throws(()=>Profiles.sing({json:'{}'}));
});
test('TUN DNS uses the proxy even when other traffic defaults to direct',()=>{
    const conf=Routing.make({...opts,defaultRoute:'direct'},server).config;
    assert.deepEqual(conf.dns.servers,['https://1.1.1.1/dns-query','https://8.8.8.8/dns-query']);
    assert.equal(conf.dns.enableParallelQuery,true);
    const dns=conf.routing.rules.find(r=>r.outboundTag==='dns-out');
    assert.deepEqual(dns.ip,['1.1.1.1']);
    assert.equal(dns.port,'53');
    assert.deepEqual(dns.inboundTag,['vpn','local']);
    assert.equal(conf.routing.rules.find(r=>r.inboundTag?.includes(conf.dns.tag)).outboundTag,'proxy');
    assert.equal(conf.routing.rules.at(-1).outboundTag,'direct');
});
test('custom and original DNS modes and local-only proxy',()=>{
    const custom=Routing.make({...opts,dns:'9.9.9.9'},server).config;
    assert.deepEqual(custom.dns.servers,['tcp://9.9.9.9']);
    for(const o of [{dnsMode:'udp'},{mode:'proxy',policy:'local'}]){
        const conf=Routing.make({...opts,...o},server).config;
        assert.equal(conf.dns,undefined);
        assert.ok(!conf.outbounds.some(r=>r.protocol==='dns'));
    }
});
