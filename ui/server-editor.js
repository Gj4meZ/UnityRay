'use strict';
(()=>{
const add=button('Add server',()=>open({index:-1,fields:{
    name:'',protocol:'vless',address:'',port:'443',credential:'',network:'tcp',security:'tls'
}}));
add.id='add-server';
add.prepend(symbol('add'));
id('server-count').parentElement.append(add);
const dialog=node('dialog','','');
dialog.id='server-editor';
dialog.setAttribute('aria-labelledby','se-title');
dialog.innerHTML=[
    '<form autocomplete="off" spellcheck="false">',
    '<header><div><h2 id="se-title"></h2><p id="se-source"></p></div>',
    '<button type="button" id="se-raw"></button><button type="button" aria-label="Close" id="se-close"><span class="material-symbols-outlined">close</span></button></header>',
    '<div id="se-body"></div><p role="alert" id="se-error" hidden></p>',
    '<footer><button type="button" id="se-reset">Restore original</button>',
    '<button type="button" id="se-cancel">Cancel</button><button id="se-save" type="submit">Save</button></footer></form>'
].join('');
document.body.append(dialog);
const form=dialog.firstElementChild, body=id('se-body'), rawButton=id('se-raw');
const protocols=['vless','vmess','trojan','shadowsocks','socks','http','hysteria','wireguard','masque'];
const networks=['tcp','raw','ws','grpc','httpupgrade','xhttp','kcp','xdrive'];
const fingerprints=['chrome','firefox','safari','ios','android','edge','360','qq','random','randomized'];
const jsonKeys=['q:extra','q:headers','q:mux','q:sockopt','q:finalmask'];
let index, draft, native, raw, pending, edited, extraKeys, reconnect, custom;
function error(message='') {
    text('se-error',message);
    id('se-error').hidden=!message;
}
function wait(value) {
    pending=value;
    form.inert=value;
    text('se-save',value?'Checking…':index<0?'Add server':reconnect?'Save & reconnect':'Save');
}
function parseObject(value,label) {
    try {
        const obj=JSON.parse(value);
        if(obj && typeof obj==='object' && !Array.isArray(obj)) return obj;
    } catch {}
    throw Error('Enter a valid JSON object for '+label+'.');
}
// Patch only the fields exposed in the form, retaining other users, headers and core-specific options.
function nativeForm(obj) {
    const settings=obj.settings;
    const endpoint=settings?.vnext?.[0] || settings?.servers?.[0] || settings;
    const user=endpoint?.users?.[0] || endpoint;
    if(!endpoint?.address || !endpoint.port || !['vless','vmess','trojan'].includes(obj.protocol)) return null;
    const stream=obj.streamSettings||{}, network=stream.network||'tcp', security=stream.security||'none';
    const netKey=network+'Settings', tlsKey=security+'Settings';
    const net=stream[netKey]||{}, tls=stream[tlsKey]||{};
    const fields={protocol:obj.protocol,network,security}, writers=new Map();
    function bind(key,target,prop,convert=x=>x) {
        const value=target[prop];
        if(value!=null) fields[key]=Array.isArray(value)?value.join(','):String(value);
        writers.set(key,v=>{if(v==null || v==='') delete target[prop];else target[prop]=convert(v);});
    }
    bind('name',obj,'tag');
    bind('address',endpoint,'address');
    bind('port',endpoint,'port',Number);
    bind('credential',user,obj.protocol==='trojan'?'password':'id');
    bind('q:flow',user,'flow');
    bind('q:encryption',user,'encryption');
    bind('q:aid',user,'alterId',Number);
    bind('q:scy',user,'security');
    if(net.headers?.Host!=null && net.host==null) bind('q:host',net.headers,'Host');
    else bind('q:host',net,'host');
    for(const key of ['path','serviceName','authority','seed']) bind('q:'+key,net,key);
    if(network==='grpc') {
        fields['q:mode']=net.multiMode?'multi':'gun';
        writers.set('q:mode',v=>net.multiMode=v==='multi');
    } else bind('q:mode',net,'mode');
    bind('q:sni',tls,'serverName');
    bind('q:fp',tls,'fingerprint');
    bind('q:alpn',tls,'alpn',v=>v.split(',').map(s=>s.trim()).filter(Boolean));
    bind('q:pbk',tls,tls.password!=null?'password':'publicKey');
    bind('q:sid',tls,'shortId');
    bind('q:spx',tls,'spiderX');
    bind('q:pqv',tls,'mldsa65Verify');
    return {fields, apply(values) {
        for(const [k,write] of writers) if(fields[k]!==values[k]) write(values[k]);
        if(Object.keys(net).length) stream[netKey]=net;
        if(Object.keys(tls).length) stream[tlsKey]=tls;
        if(Object.keys(stream).length) obj.streamSettings=stream;
        return obj;
    }};
}
function open(data) {
    if(dialog.open) return;
    index=data.index;
    edited=!!data.edited;
    custom=!!data.custom;
    reconnect=index===state.server && state.mode>=0;
    native=data.fields.json?nativeForm(JSON.parse(data.fields.json)):null;
    draft={...(native?.fields || data.fields)};
    text('se-title',index<0?'Add server':'Edit server');
    text('se-source',(state.engine==='xray'?'Xray':'sing-box')+'  ·  '+(index<0?'New local profile':state.subs[state.index]));
    id('se-reset').hidden=!edited;
    id('se-reset').textContent='Restore original';
    error();wait(false);
    if(data.fields.json && !native) showJson(JSON.parse(data.fields.json),true);
    else draw();
    if(index>=0 && (state.mode===3 || (index===state.server && state.locked))) {
        error('Disconnect Gaming or release the network lock before editing this server.');
        id('se-save').disabled=id('se-reset').disabled=true;
    } else id('se-save').disabled=id('se-reset').disabled=false;
    dialog.showModal();
    body.scrollTop=0;
}
function group(title,advanced=false) {
    const section=node(advanced?'details':'section');
    section.append(node(advanced?'summary':'h3',title));
    const grid=node('div','','se-grid');
    section.append(grid);
    body.append(section);
    return grid;
}
function field(parent,key,label,opts={}) {
    const wrap=node('label','',opts.full?'se-full':'');
    const el=node(opts.choices?'select':opts.area?'textarea':'input');
    const value=draft[key]??'';
    el.name=key;
    el.id=key==='q:address'?'se-local-address':'se-'+key.replace(/^q:/,'');
    wrap.htmlFor=el.id;
    wrap.append(node('span',label));
    if(opts.choices) {
        const choices=Array.from(new Set([...opts.choices,value])).filter(v=>v || !opts.required);
        for(const v of choices) el.add(new Option(v||opts.hint||'Default',v));
    } else if(!opts.area) el.type=opts.secret?'password':opts.number?'number':'text';
    if(opts.number) {el.min=opts.number[0];el.max=opts.number[1];el.step=1;}
    el.placeholder=opts.hint||'';
    el.value=value;
    el.required=!!opts.required;
    el.disabled=!!opts.locked;
    el.autocomplete=opts.secret?'new-password':'off';
    if(opts.area) el.rows=opts.area;
    if(opts.list) {
        const list=node('datalist');
        list.id=el.id+'-options';
        for(const item of opts.list) list.append(new Option(item,item));
        el.setAttribute('list',list.id);
        wrap.append(list);
    }
    if(opts.update && !opts.locked) el.onchange=()=>{
        const before=draft[key];
        try {read();} catch(e) {el.value=before;error(e.message);return;}
        if(key==='protocol') {
            const standard=['vless','vmess','trojan'];
            if(standard.includes(el.value) && standard.includes(before)) {
                for(const k of ['flow','scy','aid','encryption','packetEncoding']) delete draft['q:'+k];
                if([before,el.value].includes('trojan')) draft.credential='';
            } else {
                for(const k of Object.keys(draft)) if(k.startsWith('q:')) delete draft[k];
                draft.credential='';
                draft.network=['hysteria','masque'].includes(el.value)?el.value:'tcp';
                draft.security=['wireguard','socks','http','shadowsocks'].includes(el.value)?'none':'tls';
            }
        }
        if(key==='network') for(const k of ['mode','headerType','extra','seed','serviceName','authority']) delete draft['q:'+k];
        error();draw();
        id(el.id)?.focus({preventScroll:true});
    };
    wrap.append(el);
    if(opts.secret) {
        const reveal=button('',()=>{
            el.type=el.type==='password'?'text':'password';
            reveal.replaceChildren(symbol(el.type==='password'?'visibility':'visibility_off'));
            reveal.setAttribute('aria-label',(el.type==='password'?'Show ':'Hide ')+label);
        });
        reveal.type='button';reveal.className='se-reveal';
        reveal.setAttribute('aria-label','Show '+label);
        reveal.append(symbol('visibility'));
        wrap.append(reveal);
    }
    parent.append(wrap);
    return el;
}
function draw() {
    body.replaceChildren();
    raw=false;
    rawButton.hidden=state.engine!=='xray';
    rawButton.textContent='Xray JSON';
    const {protocol:p,network:n,security:s}=draft, sing=state.engine==='sing-box';
    const general=group('Server');
    const choice={update:true,required:true,locked:!!native};
    field(general,'name','Name',{hint:'Optional label'});
    field(general,'protocol','Protocol',{...choice,choices:sing?['vless','trojan']:protocols});
    field(general,'address','Address',{hint:'Domain or IP address',required:true});
    field(general,'port','Port',{number:[1,65535],required:true});
    const creds={vless:'UUID',vmess:'UUID',trojan:'Password',wireguard:'Private key',hysteria:'Authentication',shadowsocks:'Method:password'};
    field(general,'credential',creds[p]||'Username:password',{full:true,secret:true,required:!['http','socks'].includes(p) && !draft['q:settings']});
    const opt=(grid,k,label,o)=>field(grid,'q:'+k,label,o);
    if(p==='vless') {
        opt(general,'flow','Flow',{list:['xtls-rprx-vision','xtls-rprx-vision-udp443'],hint:'None'});
        if(sing) opt(general,'packetEncoding','Packet encoding',{choices:['','xudp','packetaddr'],hint:'xudp'});
        else opt(general,'encryption','Encryption',{hint:'none'});
    }
    if(p==='vmess') {
        opt(general,'scy','Cipher',{list:['auto','aes-128-gcm','chacha20-poly1305','none','zero'],hint:'auto'});
        opt(general,'aid','Alter ID',{number:[0,65535],hint:'0'});
    }
    if(p==='wireguard') {
        const wg=group('WireGuard');
        opt(wg,'publickey','Peer public key',{full:true,hint:draft['q:pbk']||''});
        opt(wg,'presharedkey','Pre-shared key',{full:true,secret:true});
        opt(wg,'address','Local addresses',{hint:'Comma separated',full:true});
        opt(wg,'mtu','MTU',{number:[576,65535]});
        opt(wg,'reserved','Reserved',{hint:'0,0,0'});
    } else {
        const transport=group('Transport');
        const fixed=['hysteria','masque'].includes(p);
        field(transport,'network','Network',{...choice,choices:sing?networks.slice(0,5):networks,locked:fixed||!!native});
        if(n==='grpc') {
            opt(transport,'serviceName','Service name');
            if(!sing) {
                opt(transport,'authority','Authority');
                opt(transport,'mode','Mode',{choices:['','gun','multi'],hint:'gun'});
            }
        }
        if(['tcp','raw','kcp'].includes(n) && !native && !sing)
            opt(transport,'headerType','Header type',{choices:n==='kcp'?['','none','srtp','utp','wechat-video','dtls','wireguard']:['','none','http'],update:true,hint:'none'});
        if(['ws','httpupgrade','xhttp','masque'].includes(n) || (['tcp','raw'].includes(n) && draft['q:headerType']==='http' && !native && !sing)) {
            opt(transport,'host','Host',{hint:n==='httpupgrade'?'Defaults to SNI':'Server address'});
            opt(transport,'path','Path',{hint:'/',full:n!=='xhttp'});
        }
        if(n==='xhttp') {
            opt(transport,'mode','Mode',{choices:['','auto','packet-up','stream-up','stream-one'],hint:'auto'});
            if(!native) opt(transport,'extra','Extra · JSON',{area:2,full:true,hint:'{}'});
        }
        if(n==='kcp') opt(transport,'seed','Seed');
        if(n==='hysteria') opt(transport,'auth','Auth override',{secret:true});
        if(n==='xdrive') {
            opt(transport,'remoteFolder','Remote folder');
            opt(transport,'service','Service');
            opt(transport,'secrets','Secrets',{secret:true});
        }
        const secure=group('Security');
        field(secure,'security','Security',{...choice,choices:['none','tls','reality']});
        if(s==='tls'||s==='reality') {
            opt(secure,'sni','SNI',{hint:'Defaults to server address'});
            opt(secure,'fp','Fingerprint',{list:fingerprints,hint:sing && s==='tls'?'Default':'chrome'});
            if(s==='tls' || (sing && s==='reality')) opt(secure,'alpn','ALPN',{list:['h2,http/1.1','h2','http/1.1','h3'],hint:'h2,http/1.1'});
            if(s==='reality') {
                opt(secure,'sid','Short ID');
                opt(secure,'pbk','Public key',{full:true,hint:draft['q:password']||'',required:!draft['q:password']});
                if(!sing) {
                    opt(secure,'spx','Spider X',{hint:'/'});
                    opt(secure,'pqv','ML-DSA-65 verify');
                }
            }
        }
    }
    if(native) {
        if(custom) body.prepend(node('p','This link has custom settings. Saving stores a complete Xray-only outbound.','se-warning'));
        body.append(node('p','Use Xray JSON to change the protocol, network, security type or other outbound fields.'));
        return;
    }
    const advanced=group('Advanced options',true);
    const jsonOpt=(key,label)=>opt(advanced,key,label+' · JSON',{area:2,full:true,hint:'{}'});
    if(n==='ws' || (n==='httpupgrade' && !sing)) jsonOpt('headers','Request headers');
    if(!sing) {
        jsonOpt('sockopt','Socket options');
        jsonOpt('mux','Multiplexing');
        jsonOpt('finalmask','Final mask');
    }
    extraKeys=Object.keys(draft).filter(k=>k.startsWith('q:') && !form.elements.namedItem(k));
    const extras=Object.fromEntries(extraKeys.map(k=>[k.slice(2),draft[k]]));
    if(!sing && ['settings',n+'Settings',s+'Settings'].some(k=>Object.hasOwn(extras,k)))
        body.prepend(node('p','Custom JSON overrides some form fields. Use Xray JSON to edit the effective settings.','se-warning'));
    const other=field(advanced,'options','Other link parameters · JSON',{area:3,full:true,hint:'{}'});
    other.value=extraKeys.length?JSON.stringify(extras,null,2):'';
    advanced.append(node('p','Use string values. Only parameters supported by the selected core are applied.','se-full'));
}
function read() {
    const next={...draft};
    for(const el of body.querySelectorAll('[name]')) {
        if(el.disabled || el.name==='options') continue;
        const key=el.name;
        const value=key==='credential'?el.value:el.value.trim();
        if(key.startsWith('q:') && !value) {delete next[key];continue;}
        if(jsonKeys.includes(key)) parseObject(value,key.slice(2));
        next[key]=value;
    }
    if(!native) {
        const more=parseObject(id('se-options').value.trim()||'{}','other link parameters');
        for(const k of extraKeys) delete next[k];
        for(const [key,value] of Object.entries(more)) {
            if(!key || typeof value!=='string' || form.elements.namedItem('q:'+key) || ['security','type','network'].includes(key))
                throw Error('Use unique parameter names and string values in other link parameters.');
            next['q:'+key]=value;
        }
    }
    draft=next;
    return native?{json:JSON.stringify(native.apply(next))}:next;
}
function showJson(obj,only=false) {
    raw=true;
    body.replaceChildren();
    rawButton.hidden=only;
    rawButton.textContent=native?'Form':'Back to form';
    body.append(node('p',(native||only)&&!custom?'Edit one outbound. UnityRay manages listeners and routing.':
        'Saving JSON converts this server to an Xray-only outbound. Back to form discards JSON changes.','se-warning'));
    const area=field(body,'json','Xray outbound · JSON',{full:true,area:18,required:true});
    area.value=JSON.stringify(obj,null,2);
    body.scrollTop=0;
}
rawButton.onclick=()=>{
    error();
    try {
        if(raw) {
            if(native) {
                const mapped=nativeForm(parseObject(id('se-json').value,'outbound'));
                if(!mapped) throw Error('This outbound can only be edited in JSON.');
                native=mapped;draft={...mapped.fields};
            }
            draw();return;
        }
        if(!native && index<0 && !draft.address && !id('se-address').value) {
            showJson({protocol:id('se-protocol').value,settings:{},streamSettings:{}});
            return;
        }
        if(!form.reportValidity()) return;
        const values=read();
        if(native) showJson(JSON.parse(values.json));
        else {wait(true);send('previewServer',JSON.stringify(values),index);}
    } catch(e) {error(e.message);}
};
form.onsubmit=event=>{
    event.preventDefault();
    error();
    try {
        const values=raw?{json:JSON.stringify(parseObject(id('se-json').value,'outbound'))}:read();
        wait(true);
        send(index<0?'addServer':'saveServer',JSON.stringify(values),index);
    } catch(e) {error(e.message);}
};
id('se-reset').onclick=()=>{
    if(id('se-reset').textContent==='Restore original') {
        text('se-reset','Confirm restore');
        error('Restore the original settings and discard local changes for this server?');
    } else {wait(true);send('resetServer','',index);}
};
id('se-cancel').onclick=id('se-close').onclick=()=>dialog.close();
dialog.oncancel=e=>{if(pending)e.preventDefault();};
dialog.onclose=()=>{draft=native=null;body.replaceChildren();};
bridge.addEventListener('message',({data})=>{
    if(data.kind==='state') add.disabled=!!data.busy;
    if(data.kind==='serverEditor') open(data);
    if(!dialog.open || !pending) return;
    if(data.kind==='serverSaved') {
        if(data.index>=0) {delete latency[data.index];samples=[];}
        dialog.close();
    }
    if(data.kind==='serverJson') {wait(false);showJson(data.outbound);}
    if(data.kind==='serverError'||data.kind==='pending') {wait(false);error(data.message);}
});
})();
