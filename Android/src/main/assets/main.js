'use strict';
const id=s=>document.getElementById(s);
const node=(tag,value='',cls='')=>{const el=document.createElement(tag);el.className=cls;el.textContent=value;return el};
const symbol=k=>node('span',k,'material-symbols-outlined');
const button=(name,fn)=>{const b=node('button',name);b.onclick=fn;return b};
const text=(key,value)=>id(key).textContent=value;
const bridge=new EventTarget(), emit=data=>bridge.dispatchEvent(new MessageEvent('message',{data}));
const post=(action,data='')=>Mobile.post(action,typeof data==='string'?data:JSON.stringify(data));
const state={mode:-1}, latency={};
let samples=[],db,page='home',busy=false,request=null,toastId,installed=[],selectedApps=[],statusNow={},lastRaw,scan=null,paused=false,activityKey='';
let ipRequest=0;
const defaults={mode:'tun',port:10808,dns:'1.1.1.1',dnsMode:'auto',mtu:1400,engine:'xray',lan:false,monitor:false,showIp:true,blockUdp:false};
const routes=()=>({policy:'all',apps:[],iran:false,block:'',proxy:'',direct:'',defaultRoute:'proxy'});
const options=()=>({...db.options,...db[db.options.mode]});
const group=()=>db.groups[db.group];
const items=()=>group().items;
const profile=item=>item.edit||item.original;
function save(){
    let startup=null;
    try {
        const spec=connection();
        if(spec.vpn) startup=spec;
    }catch{}
    post('save',{...db,startup});
}
function toast(message) {
    clearTimeout(toastId);
    text('toast',message);id('toast').hidden=false;
    toastId=setTimeout(()=>id('toast').hidden=true,3500);
}
function ask(message,fn) {
    text('question',message);
    id('confirm').onclick=()=>{id('ask').close();fn()};
    id('ask').showModal();
}
id('cancel').onclick=()=>id('ask').close();
function navigate(name) {
    if(!db)return;
    id('menu').close();
    id(page).hidden=true;
    page=name;id(page).hidden=false;
    if(page==='servers') servers();
    if(page==='routing') routePage();
    if(page==='settings') for(const k of ['engine','mtu','port','dns','dnsMode','lan','showIp','monitor','blockUdp','adapt'])
        id(k)[id(k).type==='checkbox'?'checked':'value']=db.options[k];
    if(page==='activity') {paused=false;activityKey='';text('pause','Pause list');activity()}
    if(page==='gaming')id('learn').checked=!!db.learn;
    window.scrollTo(0,0);
}
function backPage(){
    const modal=document.querySelector('dialog[open]');
    if(modal)modal.close();
    else if(page!=='home') navigate('home');
    else return false;
    return true;
}
for(const el of document.querySelectorAll('[data-go]')) el.onclick=()=>navigate(el.dataset.go);
id('menuKey').onclick=()=>id('menu').showModal();
id('menu').onclick=e=>{if(e.target===id('menu'))id('menu').close()};
id('homeKey').onclick=()=>navigate('home');
for(const [key,action] of [['whoer','whoer'],['release','releases'],['system','settings']]) id(key).onclick=()=>post(action);
for(const [i,title] of ['Direct','Proxy'].entries()){
    const row=node('div','','flow');
    row.append(node('strong',title));
    for(const [j,label] of ['Download','Upload','Total Down','Total Up'].entries()){
        const cell=node('div',label,'stat'),value=node('b','—');
        value.id='stat'+i+j;
        cell.append(value);row.append(cell);
    }
    id('traffic').append(row);
}
function bytes(num) {
    let unit=0;
    while(num>=1024&&unit<4){num/=1024;unit++}
    return (+num.toFixed(1))+' '+['B','KB','MB','GB','TB'][unit];
}
function home() {
    const o=options(), item=items()[db.server];
    Object.assign(state,{engine:o.engine,server:db.server,index:db.group,subs:db.groups.map(g=>g.name)});
    id('proxyMode').classList.toggle('active',o.mode==='proxy');
    id('tunMode').classList.toggle('active',o.mode==='tun');
    text('portLabel',o.port);text('lanBadge',o.lan?'LAN ON':'LAN OFF');
    text('selected',item?Profiles.name(profile(item)):'Add or import server');
    text('engineKey',(o.engine==='xray'?'Xray':'sing-box')+' · Settings');
    const scope=o.policy==='only'?o.apps.length+' selected apps':o.policy==='except'?'Bypass '+o.apps.length+' apps':o.policy==='local'?'Local proxy only':'All apps';
    text('routeLabel',scope.replace(/^1 selected apps/,'1 selected app').replace('Bypass 1 apps','Bypass 1 app')+'  ›');
    const u=Object.fromEntries((group().usage||'').split(';').map(t=>t.trim().split('=')));
    const used=(+u.upload||0)+(+u.download||0);
    text('used',u.download==null?'—':bytes(used));
    text('left',+u.total?bytes(Math.max(0,u.total-used)):'—');
    text('expiry',+u.expire?Math.max(0,Math.ceil((u.expire*1000-Date.now())/86400000))+' days':'No expiry');
    id('refresh').disabled=!group().url;
}
function directIp(){
    const token=String(++ipRequest);
    text('ipLabel','Public IP');
    text('ip',db.options.showIp?'Checking…':'Off');
    id('ipCheck').disabled=true;
    if(db.options.showIp)post('directIp',token);
}
id('ipCheck').onclick=()=>{
    if(state.mode<0)directIp();
    else {post('retry');id('ipCheck').disabled=true;text('ip','Checking…')}
};
function poll(){
    const raw=Mobile.status();
    if(!db||lastRaw===raw) return;
    lastRaw=raw;
    const s=statusNow=JSON.parse(raw),on=s.phase==='on',online=on&&s.ping>=0&&!s.problem;
    state.mode=on?1:-1;
    busy=s.phase==='starting';
    id('power').disabled=busy;
    id('power').classList.toggle('connected',online);
    id('power').classList.toggle('pending',on&&!online);
    id('power').setAttribute('aria-label',on?'Disconnect':'Connect');
    id('phase').classList.toggle('on',online);
    id('phase').classList.toggle('failed',on&&!!s.problem);
    text('phase',online?'Connected':on?s.checking?'Checking internet…':'Check failed':busy?'Connecting…':'Disconnected');
    text('elapsed',new Date((s.elapsed||0)*1000).toISOString().slice(11,19));
    text('ping',online?s.ping+' ms':'—');
    if(on||busy){
        ipRequest++;
        text('ipLabel','Proxy IP');
        text('ip',!db.options.showIp?'Off':s.ip||(s.checking||busy?'Checking…':'Unavailable'));
        id('ipCheck').disabled=busy||!!s.checking;
    } else directIp();
    const local=on&&db.options.mode==='proxy'&&db.proxy.policy==='local';
    const hint=s.problem&&s.ping>=0?s.problem+'.':s.problem?s.problem+'. Try Servers → Test or another server. Tap the power button to disconnect.':
        s.error|| (local?'Local proxy only. Choose All apps in Routing to cover the phone.':'');
    id('networkHint').hidden=!hint;
    text('networkHint',hint);
    for(let i=0;i<2;i++)for(let j=0;j<4;j++) {
        const values=j<2?s.rates:s.totals;
        text('stat'+i+j,on?bytes(values[i*2+j%2])+(j<2?'/s':''):'—');
    }
    if(s.error)toast(s.error);
    if(page==='activity') activity();
}
function connection(next=db) {
    const o={...next.options,...next[next.options.mode]};
    const item=next.groups[next.group].items[next.server];
    if(!item) throw Error('Select a server first');
    return {...Routing.make(o,profile(item)),showIp:o.showIp,monitor:o.monitor,adapt:o.adapt};
}
function launch(config) {
    ipRequest++;
    lastRaw=undefined;
    post('connect',config);
}
function apply(next) {
    try {
        if(busy)throw Error('Wait for the connection to finish');
        const config=state.mode>=0?connection(next):null;
        db=next;save();home();
        if(config)launch(config);
        navigate('home');
    }catch(e){toast(e.message)}
}
id('power').onclick=()=>{
    if(state.mode>=0)return post('stop');
    if(!items().length)return navigate('servers');
    try {launch(connection())} catch(e){toast(e.message)}
};
for(const key of ['tun','proxy']) id(key+'Mode').onclick=()=>{
    if(db.options.mode===key)return;
    apply({...db,options:{...db.options,mode:key}});
    if(key==='proxy'&&db.options.mode===key)toast(db.proxy.policy==='local'?'Point apps at 127.0.0.1:'+db.options.port:
        db.proxy.policy==='all'?'All apps · Android VPN + local proxy':'App routing · Android VPN + local proxy');
};
function servers(){
    const g=id('groups');
    g.replaceChildren(...db.groups.map((s,i)=>new Option(s.name,i)));
    g.value=db.group;
    id('updateSub').disabled=!group().url;
    id('removeGroup').disabled=!db.group;
    text('server-count',items().length);
    const list=id('list');list.replaceChildren();
    items().forEach((item,i)=>{
        const f=profile(item),name=Profiles.name(f);
        if(!name.toLowerCase().includes(id('filter').value.toLowerCase()))return;
        const row=node('div','','item');
        const pick=button(name,()=>apply({...db,server:i}));
        pick.className='name'+(db.server===i?' chosen':'');
        pick.append(node('small',(f.protocol||'Xray JSON')+(item.edit?' · Edited':'')+(db.server===i?' · Selected':'')));
        const ping=button(latency[i]==null?'Test':latency[i]<0?'Failed':latency[i]+' ms',()=>test([i],'one'));
        const edit=button('edit',()=>emit({kind:'serverEditor',index:i,fields:f,edited:!!item.edit}));
        edit.className='icon';edit.ariaLabel='Edit '+name;
        row.append(pick,ping,edit);
        if(!group().url) {
            const remove=button('delete',()=>ask('Delete '+name+'?',()=>{
                if(state.mode>=0&&db.server===i)return toast('Disconnect first');
                items().splice(i,1);
                if(db.server>=i) db.server=Math.max(0,db.server-1);
                changed();
            }));
            remove.className='icon';remove.ariaLabel='Delete '+name;
            row.append(remove);
        }
        list.append(row);
    });
    if(!list.childElementCount) list.append(node('p',items().length?'No matches':'Add a server or import a subscription to get started.'));
}
function changed() {
    for(const k in latency)delete latency[k];
    save();home();if(page==='servers')servers();
}
function send(action,raw,i) {
    try {
        const fields=raw?JSON.parse(raw):null;
        if(action==='previewServer')return emit({kind:'serverJson',outbound:Profiles.xray(fields)});
        if(fields) Profiles.xray(fields);
        if(i<0){
            if(db.group&&state.mode>=0) throw Error('Disconnect before switching to local profiles');
            db.group=0;
            items().push({original:fields});
            if(state.mode<0)db.server=items().length-1;
        } else {
            const next=structuredClone(db);
            const item=next.groups[db.group].items[i];
            if(fields)item.edit=fields;else delete item.edit;
            delete item.history;
            const config=state.mode>=0&&i===db.server?connection(next):null;
            db=next;
            if(config)launch(config);
        }
        changed();emit({kind:'serverSaved',index:i});
    } catch(e){emit({kind:'serverError',message:e.message})}
}
id('filter').oninput=servers;
id('groups').onchange=()=>{
    if(state.mode>=0||request){servers();return toast('Disconnect or wait for refresh first')}
    db.group=+id('groups').value;db.server=0;changed();
};
id('removeGroup').onclick=()=>ask('Remove this subscription and its local edits?',()=>{
    if(state.mode>=0||request)return toast('Disconnect or wait for refresh first');
    db.groups.splice(db.group,1);db.group=0;db.server=0;changed();
});
function fetchFeed(url) {
    if(request)return toast('Refresh already running');
    request=url;post('fetch',url);toast('Refreshing subscription…');
}
id('refresh').onclick=id('updateSub').onclick=()=>fetchFeed(group().url);
id('import').onclick=()=>{
    if(state.mode>=0||request)return toast('Disconnect or wait for refresh first');
    const value=id('importText').value.trim();
    if(/^https:\/\/\S+$/i.test(value)&&!value.split('/')[2].includes('@'))return fetchFeed(value);
    try {
        const servers=Profiles.parse(value);
        db.group=0;db.server=items().length;
        items().push(...servers.map(original=>({original})));
        id('importText').value='';changed();toast('Imported '+servers.length+' servers');
    } catch(e){toast(e.message)}
};
function feed(data){
    const url=request;request=null;
    const next=structuredClone(db);
    let index=next.groups.findIndex(s=>s.url===url);
    if(index<0)index=next.groups.push({url,name:new URL(url).hostname,items:[]})-1;
    const sub=next.groups[index];
    const {result,mapping}=Profiles.refresh(sub.items,Profiles.parse(data.body));
    const selected=result.indexOf(mapping.get(sub.items[db.server]));
    if(state.mode>=0&&(db.group!==index||selected<0))throw Error('Disconnect before switching servers');
    sub.items=result;sub.usage=data.usage;
    next.group=index;next.server=selected<0?0:selected;
    const config=state.mode>=0?connection(next):null;
    db=next;changed();if(config)launch(config);
    id('importText').value='';toast('Updated '+result.length+' servers');
}
function routePage(){
    const o=options();
    const tun=o.mode==='tun';
    text('routingMode',tun?'VPN (TUN)':'Set Proxy · 127.0.0.1:'+o.port);
    const policy=id('policy');
    policy.replaceChildren(new Option('All apps','all'),new Option('Only selected apps','only'),
        new Option('All except selected apps','except'));
    if(!tun)policy.add(new Option('Local proxy only','local'));
    policy.value=o.policy;
    for(const k of ['block','proxy','direct','defaultRoute'])id(k).value=o[k];
    id('iran').checked=o.iran;
    selectedApps=[...o.apps];id('search').value='';
    renderApps();post('apps');
}
function renderApps() {
    const policy=id('policy').value,tun=db.options.mode==='tun';
    id('appSelect').hidden=policy==='all'||policy==='local';
    text('policyHint',policy==='local'?'Configure HTTP or SOCKS5 in each app. This mode does not start a VPN.':
        policy==='all'?(tun?'All apps except UnityRay enter the tunnel.':'Android VPN routes all apps except UnityRay automatically. The local proxy stays available.'):
        (policy==='except'?'Selected apps bypass the VPN.':'Only selected apps use Android VPN.')+' '+selectedApps.length+' selected.');
    const filter=id('search').value.toLowerCase();
    const list=id('installed');
    const all=installed.slice();
    if(/^[a-zA-Z][\w]*(\.[a-zA-Z][\w]*)+$/.test(filter)&&!selectedApps.includes(filter)&&!all.some(x=>x.pkg===filter))
        all.push({name:'Add by package name',pkg:filter});
    for(const pkg of selectedApps)if(!all.some(x=>x.pkg===pkg))all.unshift({name:pkg,pkg});
    const scroll=list.scrollTop;
    list.replaceChildren();
    for(const {pkg,name} of all) {
        if(!(pkg+' '+name).toLowerCase().includes(filter))continue;
        const label=node('label','','item'),check=node('input'),desc=node('span',name,'name');
        desc.append(node('small',pkg));check.type='checkbox';check.checked=selectedApps.includes(pkg);
        check.onchange=()=>{
            selectedApps=selectedApps.filter(p=>p!==pkg);
            if(check.checked)selectedApps.push(pkg);
            renderApps();
        };
        label.append(desc,check);list.append(label);
    }
    list.scrollTop=scroll;
}
id('search').oninput=id('policy').onchange=renderApps;
id('saveRoutes').onclick=id('applyBottom').onclick=()=>{
    try {
        const mode=db.options.mode;
        const route={policy:id('policy').value,apps:selectedApps,iran:id('iran').checked,defaultRoute:id('defaultRoute').value};
        if(route.policy==='only'&&!route.apps.length)throw Error('Select at least one app');
        for(const key of ['block','proxy','direct'])Routing.entries(route[key]=id(key).value);
        apply({...db,[mode]:route});
    }catch(e){toast(e.message)}
};
id('pause').onclick=()=>{
    paused=!paused;
    text('pause',paused?'Resume':'Pause list');
    if(!paused)activity();
};
function activity(){
    const o=options();
    if(paused&&state.mode>=0)return;
    const key=JSON.stringify([state.mode,installed.length,statusNow.recent]);
    if(activityKey===key)return;
    activityKey=key;
    text('activityHint',state.mode<0?'Connect first to see recent tunnel activity.':
        o.mode==='proxy'&&o.policy==='local'?'A local proxy cannot identify apps. Choose All apps in Routing to use Android VPN.':
        'Identified VPN apps stay here for 90 seconds. Tap an app to change its route.');
    const list=id('recent');list.replaceChildren();
    for(const pkg of statusNow.recent||[]) {
        const title=installed.find(x=>x.pkg===pkg)?.name||pkg;
        const row=button(title+'  ›',()=>{
            navigate('routing');
            if(id('policy').value==='all'){id('policy').value='except';selectedApps=[]}
            id('search').value=pkg;
            if(!selectedApps.includes(pkg)) selectedApps.push(pkg);
            renderApps();toast('Review the selection and tap Apply');
        });
        row.className='wide';list.append(row);
    }
}
id('saveSettings').onclick=()=>{
    const o={...db.options};
    for(const k of ['engine','dns','dnsMode'])o[k]=id(k).value.trim();
    for(const k of ['port','mtu'])o[k]=+id(k).value;
    for(const k of ['showIp','monitor','blockUdp','lan','adapt'])o[k]=id(k).checked;
    try {
        Routing.make({...o,engine:'xray'}, {protocol:'http',address:'localhost',port:'80',security:'none',network:'tcp'},true);
        if(o.lan&&!db.options.lan)ask('Open the proxy to other devices on this network without a password?',()=>apply({...db,options:o}));
        else {apply({...db,options:o});if(state.mode<0)directIp()}
    }catch(e){toast(e.message)}
};
function test(indices,kind) {
    if(scan)return toast('A test is already running');
    if(!indices.length)return toast('No matching servers');
    const queue=[];
    for(const i of indices) {
        try {queue.push({i,...Routing.make(options(),profile(items()[i]),true)})} catch(e){latency[i]=-1}
    }
    if(!queue.length)return toast('No compatible servers for this core');
    scan={kind,queue,group:group(),items:items().slice(),pending:0,scores:[],total:queue.length};
    if(kind==='game')id('scores').replaceChildren();
    toast('Testing '+queue.length+'…');pump();
}
function pump() {
    while(scan.queue.length&&scan.pending<(scan.kind==='game'?2:4)){
        const spec=scan.queue.shift();scan.pending++;
        post('probe',{...spec,token:String(spec.i),udp:scan.kind==='game'});
    }
    if(scan.pending)return;
    const s=scan;scan=null;
    if(s.group!==group()||s.items.some((v,i)=>items()[i]!==v))return toast('Servers changed. Run a new test.');
    if(page==='servers')servers();
    if(s.kind==='game'&&db.learn){
        const now=Date.now();
        for(const entry of s.scores){
            const item=items()[entry.i],previous=item.history;
            if(previous&&previous.engine===db.options.engine&&now-previous.time<21600000)
                entry.score=entry.score*.85+previous.score*.15;
            item.history={score:entry.score,time:now,engine:db.options.engine};
        }
        save();
    }
    s.scores.sort((a,b)=>a.score-b.score);
    if(!s.scores.length)return toast('No server responded');
    toast('Test complete');
    if(s.kind==='auto')apply({...db,server:s.scores[0].i});
    if(s.kind==='game')for(const {i,delay,loss,jitter} of s.scores){
        const item=items()[i];
        const b=button(Profiles.name(profile(item))+' · '+delay+' ms · ±'+jitter+' ms · '+loss+'% loss',()=>{
            if(s.group===group()&&items()[i]===item)apply({...db,server:i});
            else toast('Run a new test');
        });
        b.className='wide';id('scores').append(b);
    }
}
id('learn').onchange=()=>{db.learn=id('learn').checked;save()};
id('forget').onclick=()=>{
    for(const group of db.groups)for(const item of group.items)delete item.history;
    save();id('scores').replaceChildren();toast('Test history cleared');
};
id('auto').onclick=()=>test(items().map((_,i)=>i),'auto');
id('scan').onclick=()=>test(items().map((_,i)=>i).filter(i=>Profiles.name(profile(items()[i])).toLowerCase().includes(id('region').value.toLowerCase())),'game');
function receive(key,value) {
    try {
        switch(key) {
        case 'load':
            db={options:defaults,groups:[{name:'Local profiles',items:[]}],group:0,server:0,tun:routes(),proxy:routes(),...JSON.parse(value)};
            const migrate=!('showIp' in db.options);
            db.options={...defaults,...db.options};
            delete db.startup;
            if(Routing.upgradeProxy(db)||migrate)save();
            home();poll();post('apps');setInterval(poll,600);break;
        case 'directIp':{
            const [token,ip]=value.split(',');
            if(+token===ipRequest&&statusNow.phase==='off'&&JSON.parse(Mobile.status()).phase==='off'){
                text('ip',ip||'Unavailable');
                id('ipCheck').disabled=false;
            }
            break;
        }
        case 'apps':installed=JSON.parse(value).sort((a,b)=>a.name.localeCompare(b.name));if(page==='routing')renderApps();break;
        case 'feed':feed(JSON.parse(value));break;
        case 'fatal':document.body.replaceChildren(node('p',value));break;
        case 'error':request=null;toast(value);break;
        case 'delay':
            if(!scan)break;
            const [i,delay,loss=0,jitter=0]=value.split(',').map(Number);
            if(scan.group===group()&&items()[i]){
                if(scan.kind!=='game')latency[i]=delay;
                if(delay>=0)scan.scores.push({i,delay,loss,jitter,score:delay+2*jitter+10*loss});
            }
            scan.pending--;
            if(scan.kind==='game')text('scan',scan.queue.length+scan.pending?'Testing '+(scan.total-scan.queue.length-scan.pending)+' / '+scan.total:'Test routes');
            pump();break;
        }
    }catch(e){toast(e.message)}
}
post('load');
