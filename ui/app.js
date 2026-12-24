'use strict';
const id = key => document.getElementById(key);
const all = selector => [...document.querySelectorAll(selector)];
const text = (key, value) => id(key).textContent = value;
const bridge = window.chrome.webview;
let state, started, lastTraffic, noticeTimer,liveDelay;
let latency = [], samples = [], logs = [], paused = false, level = 'all';
let sorting = false, favoritesOnly = false;
const favorites = new Set();
let sampledAt=0;
let ipRoute='', ipRequest=0;

function send(action, value='', index=0, name='') {
    bridge.postMessage({action,value,index,name});
}
function enable(element) {
    element.disabled = false;
    element.removeAttribute('title');
    return element;
}
function click(key, fn) {
    enable(id(key)).onclick = fn;
}
function node(tag, content, style='') {
    const el = document.createElement(tag);
    el.className = style;
    el.textContent = content;
    return el;
}
function button(label, fn) {
    const el = node('button',label,'action');
    el.onclick = fn;
    return el;
}
function symbol(name) {
    return node('span',name,'material-symbols-outlined');
}
function notify(message,kind='info') {
    const notice=id('notice');
    notice.className=kind;
    notice.replaceChildren(symbol(kind==='success'?'check_circle':kind==='error'?'error':'info'),node('span',message));
    notice.hidden=false;
    clearTimeout(noticeTimer);
    noticeTimer=setTimeout(()=>notice.hidden=true,3600);
}
function navigate() {
    if(id('server-picker').matches(':popover-open')) id('server-picker').hidePopover();
    if(id('simple-menu').matches(':popover-open')) id('simple-menu').hidePopover();
    const page = location.hash.slice(1) || 'home';
    all('main').forEach(main=>main.hidden=main.id!==page);
    all('aside a').forEach(link=>link.toggleAttribute('aria-current',link.hash==='#'+page));
    all('#simple-menu a').forEach(link=>link.toggleAttribute('aria-current',link.hash==='#'+page));
    applyViewMode();
    updatePublicIp();
}
function applyViewMode() {
    const simple=Boolean(state?.simple);
    const home=id('home');
    const compact=simple && !home.hidden;
    const subpage=simple && home.hidden;
    document.body.classList.toggle('simple-subpage',subpage);
    if(compact!==document.body.classList.contains('simple-home')) {
        const modes=id('home-mode');
        const selectors=id('home-selectors');
        const activity=id('live-apps');
        const controls=id('simple-controls');
        const traffic=id('home-traffic');
        if(compact) {
            id('view-toolbar').after(modes);
            traffic.after(selectors);
            id('workspace').append(controls);
            id('home-options').after(activity);
        } else {
            selectors.prepend(modes);
            id('view-toolbar').after(selectors);
            traffic.append(activity);
            traffic.after(controls);
        }
        document.body.classList.toggle('simple-home',compact);
        id('simple-network').hidden=!compact;
        id('simple-whoer').hidden=!compact;
        id('simple-ports').hidden=!compact;
        home.scrollTop=0;
    }
    const toolbar=id('view-toolbar');
    const toolbarParent=subpage?id('workspace'):home;
    if(toolbar.parentElement!==toolbarParent) toolbarParent.prepend(toolbar);
    id('simple-mode').setAttribute('aria-pressed',String(simple));
    text('simple-mode',simple?'Full dashboard':'Simple Mode');
    if(!simple) {
        home.classList.remove('show-options');
        id('simple-more').setAttribute('aria-expanded','false');
        text('simple-more','Options');
    }
}
window.onhashchange = navigate;
navigate();
click('simple-mode',()=>send('simpleMode','',state.simple?0:1));
click('simple-whoer',()=>send('openWhoer'));
click('simple-lan',()=>{
    tab('network');
    location.hash='settings';
});
function updatePublicIp(refresh=false) {
    const compact=Boolean(state?.simple && !id('home').hidden);
    const online=compact && state.mode>=0;
    const current=!compact?'':online?'online:'+state.session:state.locked?'locked':'offline';
    if(current!==ipRoute) {
        ipRoute=current;
        ipRequest++;
        text('simple-ip-label',online?'VPN IP':'Public IP');
        text('simple-ip-value',current==='locked'?'Network locked':'—');
        id('simple-ip-flag').hidden=true;
        refresh=true;
    }
    if(refresh && current && current!=='locked' && !state.busy && !document.hidden)
        send('publicIp',String(++ipRequest));
}
setInterval(()=>updatePublicIp(true),60000);
document.addEventListener('visibilitychange',()=>{
    if(!document.hidden) updatePublicIp(true);
});
const menuButton=enable(id('simple-menu-button'));
id('simple-menu').addEventListener('toggle',event=>{
    menuButton.setAttribute('aria-expanded',String(event.newState==='open'));
});
click('simple-more',()=>{
    const home=id('home');
    const open=home.classList.toggle('show-options');
    id('simple-more').setAttribute('aria-expanded',String(open));
    text('simple-more',open?'Hide options':'Options');
    if(open) {
        const behavior=matchMedia('(prefers-reduced-motion: reduce)').matches?'instant':'smooth';
        id('home-selectors').scrollIntoView({behavior,block:'start'});
    } else {
        home.scrollTop=0;
    }
});
all('[role=switch]').forEach(toggle=>toggle.setAttribute('aria-checked','false'));
const closeToTray=document.querySelector('[data-setting="trayOnClose"]');
closeToTray.setAttribute('aria-checked','true');
closeToTray.title='Right-click the UnityRay tray icon and choose Close to exit.';

function resetTraffic() {
    lastTraffic=null;
    sampledAt=performance.now();
    id('traffic-note').hidden=true;
    for(const route of ['direct','proxy']) {
        for(const field of ['down','up','received','sent']) text(route+'-'+field,'—');
    }
    showApps(null);
}
function traffic(sample) {
    const now=performance.now();
    const elapsed=Math.max(.1,(now-sampledAt)/1000);
    sampledAt=now;
    const missed=[];
    for(const direction of ['down','up']) {
        for(const route of ['direct','proxy']) {
            const count=sample[route][direction];
            const previous=lastTraffic?.[route][direction]??0;
            text(route+'-'+direction,bytes(Math.max(0,count-previous)/elapsed)+'/s');
            text(route+(direction==='down'?'-received':'-sent'),bytes(count));
        }
        missed.push(Math.max(0,sample[direction]-sample.direct[direction]-sample.proxy[direction]));
    }
    id('traffic-note').hidden=!missed.some(Boolean);
    text('traffic-note','Unclassified · ↓ '+bytes(missed[0])+' · ↑ '+bytes(missed[1]));
    lastTraffic=sample;
    showApps(sample.apps);
}
function showApps(data,error=false) {
    if(state?.mode===4) return;
    const list=id('apps-list'), items=data?.items||[];
    const rates=data?.rates;
    text('apps-count',items.length||'');
    text('apps-state',error?'Unavailable':!data?'Waiting for data':rates?'Live · Direct + Proxy':data.limited?'TCP connections · Run as admin for speeds':'TCP connections · Speeds unavailable');
    const rows=document.createDocumentFragment();
    const peak=Math.max(1,...items.map(item=>item.down+item.up));
    for(const item of items) {
        const row=node('div','','usage-row');
        const label=node('span',item.name,'usage-name');
        label.title=item.name;
        row.append(node('b',item.name.slice(0,1).toUpperCase()),label);
        if(rates) {
            row.style.setProperty('--share',100*(item.down+item.up)/peak+'%');
            row.append(node('span','↓ '+bytes(item.down)+'/s','usage-down'),node('span','↑ '+bytes(item.up)+'/s','usage-up'));
        } else row.append(node('span','Connected','usage-connected'));
        rows.append(row);
    }
    if(!items.length) rows.append(node('div',error?'Could not read traffic':data && !rates?'No TCP connections':'Waiting for app traffic…','usage-empty'));
    list.replaceChildren(rows);
}
function updateClock() {
    const seconds=started?Math.floor((Date.now()-started)/1000):0;
    text('duration-text',[Math.floor(seconds/3600),Math.floor(seconds/60)%60,seconds%60].map(x=>String(x).padStart(2,'0')).join(':'));
}
function bytes(n) {
    const scale=Math.min(3,Math.floor(Math.log2(Math.max(1,n))/10));
    return (n/1024**scale).toFixed(scale?1:0)+' '+['B','KB','MB','GB'][scale];
}
function realDelay(i) {
    const labels={'-1':'Timeout','-2':'Failed','-3':'Core error'};
    return latency[i]>=0 ? latency[i]+' ms' : labels[latency[i]]||'—';
}
function renderServers() {
    const list=id('server-list');
    list.replaceChildren();
    const query=id('server-search').value.toLowerCase();
    const indices=state.nodes.map((_,i)=>i);
    if(sorting) indices.sort((a,b)=>(latency[a]>=0?latency[a]:Infinity)-(latency[b]>=0?latency[b]:Infinity));
    for(const i of indices) {
        const item=state.nodes[i];
        const key=item.name+item.host;
        if(favoritesOnly && !favorites.has(key)) continue;
        if(!(item.name+' '+item.host).toLowerCase().includes(query)) continue;
        const current=i===state.server;
        const row=node('div','','server'+(current?' active':''));
        const info=serverIdentity(item.name);
        const name=button('',()=>send('server','',i));
        name.className='server-name';
        name.append(serverFlag(info),node('span',info.name));
        name.title=item.host;
        const fav=button(favorites.has(key)?'★':'☆',()=>{
            if(favorites.has(key)) favorites.delete(key); else favorites.add(key);
            renderServers();
        });
        fav.className='favorite'+(favorites.has(key)?' marked':'');
        fav.title=favorites.has(key)?'Remove favorite':'Add favorite';
        const active=current && state.mode>=0;
        const connect=button(active?'Disconnect':'Connect',()=>send(active?'power':'server','connect',i));
        connect.className=active?'connect disconnect':'connect';
        const speed=node('span',realDelay(i),'speed');
        speed.dataset.index=i;
        speed.title=state.engine+' · Best of two · www.google.com/generate_204';
        if(latency[i]>=0) speed.style.color=latency[i]<100?'#58e3bf':'#ffcf81';
        row.append(name,node('span',item.protocol,'protocol'),node('span',item.transport),speed,fav,connect);
        list.append(row);
    }
    text('server-count',list.childElementCount+' nodes');
    if(!state.nodes.length) list.append(button('Import subscription',()=>location.hash='subscriptions'));
    text('active-sub-label',state.subs[state.index]||'No subscription');
}
function renderSubscriptions() {
    const list=id('sub-list');
    list.replaceChildren();
    text('sub-count',state.subs.length+' profiles');
    state.subs.forEach((name,i)=>{
        const row=node('article','','item');
        row.append(subscriptionInfo(i),button(state.index===i?'Selected':'Use',()=>send('select','',i)),
            button('Refresh',()=>send('refresh','',i)),button('Delete',()=>{
                if(confirm('Delete '+name+'?')) send('delete','',i);
            }));
        list.append(row);
    });
    if(!state.subs.length) list.append(button('Import your first subscription',openImport));
}
function openImport() {
    id('sub-dialog').showModal();
}
click('btn-add-sub',openImport);
click('btn-import-link',openImport);
click('btn-import-clipboard',()=>send('clipboard'));
document.addEventListener('keydown',event=>{
    if(!event.isTrusted || !event.ctrlKey || event.altKey || event.metaKey || event.shiftKey ||
       event.code!=='KeyV' || event.defaultPrevented || id('home').hidden ||
       document.querySelector('dialog[open],:popover-open') ||
       event.target.isContentEditable || event.target.closest('input,textarea,select')) return;
    event.preventDefault();
    if(!event.repeat) send('pasteSubscription');
});
click('btn-update-all',()=>send('refreshAll'));
click('btn-dialog-close',()=>id('sub-dialog').close());
click('btn-cancel-sub',()=>id('sub-dialog').close());
id('sub-form').onsubmit=event=>{
    event.preventDefault();
    send('import',id('input-sub-url').value.trim(),0,id('input-sub-name').value.trim());
    id('sub-dialog').close();
    event.target.reset();
};
click('btn-refresh',()=>state.subs.length?send('refresh','',state.index):openImport());
const delayProgress=node('div','','delay-progress');
const progressLabel=node('strong','');
const progressCounts=node('small','');
const progressBody=node('div','','progress-body');
const progressBar=node('progress','');
progressBody.append(progressLabel,progressCounts,progressBar);
const orbit=node('div','','orbit');
let completionTimer;
let pickerTestProgress=null;
orbit.append(symbol('check'));
const cancelDelay=button('',()=>send('cancelDelay'));
cancelDelay.append(symbol('close'));
cancelDelay.title='Cancel delay test';
cancelDelay.setAttribute('aria-label',cancelDelay.title);
delayProgress.hidden=true;
delayProgress.append(orbit,progressBody,cancelDelay);
id('app-version').parentElement.before(delayProgress);
function requestDelay(best=false) {
    if(!delayProgress.hidden && !delayProgress.classList.contains('complete')) {
        notify('A delay test is running. Cancel it from the sidebar to start another.');
        return;
    }
    send('test',best?'best':'');
}
click('btn-test-all',()=>requestDelay());
click('btn-best-server',()=>requestDelay(true));
click('btn-find-lowest',()=>requestDelay(true));
click('btn-favorites',()=>{favoritesOnly=!favoritesOnly;renderServers()});
click('btn-sort-latency',()=>{sorting=!sorting;renderServers()});
enable(id('server-search')).oninput=renderServers;
const picker=id('server-picker');
const trigger=enable(id('quick-server-select'));
const query=id('picker-query');
const updateSub=button('',()=>{
    updateSub.classList.add('refreshing');
    send('refresh','',state.index);
});
updateSub.id='home-refresh';
updateSub.type='button';
updateSub.setAttribute('aria-label','Update subscription');
const updateIcon=symbol('sync');
updateIcon.setAttribute('aria-hidden','true');
updateSub.append(updateIcon);
id('picker-actions-row').append(updateSub);
const pickerTest=enable(id('picker-test'));
pickerTest.onclick=()=>pickerTestProgress?send('cancelDelay'):requestDelay();
function renderPickerTest() {
    const progress=pickerTestProgress;
    pickerTest.disabled=Boolean(!progress && (state?.busy || !state?.nodes.length));
    pickerTest.textContent=progress?'Cancel':'Test All';
    pickerTest.title=progress?'Cancel delay test':'Measure HTTPS delay for every server in the selected subscription';
    if(progress) text('picker-count',progress.completed+' / '+progress.total);
}
function populatePicker() {
    const term=query.value.trim().toLowerCase();
    const list=id('picker-list');
    list.replaceChildren();
    const rows=state.nodes.map((item,i)=>({item,i})).filter(({item})=>
        [item.name,item.host,item.transport,item.protocol].join(' ').toLowerCase().includes(term));
    if(id('picker-sort').getAttribute('aria-pressed')==='true') {
        const score=i=>latency[i]>=0?latency[i]:Infinity;
        rows.sort((a,b)=>score(a.i)-score(b.i));
    }
    if(!pickerTestProgress) text('picker-count',rows.length+(rows.length===1?' server':' servers'));
    rows.forEach(({item,i})=>{
        const info=serverIdentity(item.name);
        const row=button('',()=>{
            picker.hidePopover();
            if(i!==state.server) send('server','',i);
            trigger.focus();
        });
        row.className='server-option';
        row.title=info.name;
        row.setAttribute('aria-pressed',String(i===state.server));
        const identity=node('span','','picker-identity');
        identity.append(node('strong',info.name),node('small',item.protocol+' · '+item.transport));
        const delay=node('span',realDelay(i),'option-delay');
        delay.dataset.index=i;
        const selected=symbol('check');
        selected.classList.add('picker-check');
        selected.setAttribute('aria-hidden','true');
        row.append(serverFlag(info),identity,delay,selected);
        list.append(row);
    });
    if(!list.childElementCount) list.append(node('p','No matching servers'));
}
query.oninput=populatePicker;
id('picker-sort').onclick=event=>{
    const control=event.currentTarget;
    control.setAttribute('aria-pressed',String(control.getAttribute('aria-pressed')!=='true'));
    populatePicker();
};
picker.onkeydown=e=>{
    const rows=[...id('picker-list').children].filter(el=>el.tagName==='BUTTON');
    if(!rows.length) return;
    if(e.key==='Enter' && e.target===query) rows[0].click();
    if(!['ArrowDown','ArrowUp'].includes(e.key)) return;
    e.preventDefault();
    const next=rows.indexOf(e.target)+(e.key==='ArrowDown'?1:-1);
    (next<0?query:rows[Math.min(rows.length-1,next)]).focus();
};
picker.ontoggle=()=>{
    const open=picker.matches(':popover-open');
    trigger.setAttribute('aria-expanded',String(open));
    if(open) {
        query.focus({preventScroll:true});
        picker.querySelector('.server-option[aria-pressed=true]')?.scrollIntoView({block:'nearest'});
    }
};
trigger.onclick=event=>{
    if(!state.nodes.length) {event.preventDefault();location.hash='subscriptions';openImport();return;}
    if(picker.matches(':popover-open')) return;
    query.value='';
    populatePicker();
    const compact=document.body.classList.contains('simple-home');
    const box=(compact?trigger.closest('.picker-area'):trigger).getBoundingClientRect();
    const width=Math.min(innerWidth-24,compact?box.width:340);
    const maxHeight=compact?240:328;
    const below=innerHeight-box.bottom-18;
    const above=box.top-18;
    const openUp=below<maxHeight && above>below;
    const available=Math.min(maxHeight,openUp?above:below);
    // Compact picker has 80px of chrome and 40px per server.
    const height=compact && available>=120?80+40*Math.floor((available-80)/40):available;
    const left=Math.max(12,Math.min(innerWidth-width-12,box.left+(box.width-width)/2));
    Object.assign(picker.style,{width:width+'px',left:left+'px',
        top:openUp?'auto':(box.bottom+6)+'px',bottom:openUp?(innerHeight-box.top+6)+'px':'auto',
        maxHeight:height+'px'});
};
window.addEventListener('resize',()=>picker.hidePopover());
id('subscription-bar').onclick=()=>location.hash='subscriptions';
click('power-button',()=>{
    if(!state.nodes.length) {location.hash='subscriptions';openImport()}
    else send('power');
});
const modeIds={clear:0,proxy:1,tun:2,proxifier:4};
all('[data-mode]').forEach(el=>enable(el).onclick=()=>send('mode','',modeIds[el.dataset.mode]));
const engineName=key=>key==='xray'?'xray':'sing-box';
all('[data-core],[data-switch]').forEach(el=>{
    enable(el).onclick=()=>send('engine',engineName(el.dataset.core||el.dataset.switch));
});
all('[data-update]').forEach(el=>enable(el).onclick=()=>send('update',engineName(el.dataset.update)));
all('[data-check]').forEach(el=>enable(el).onclick=()=>send('check',engineName(el.dataset.check)));
click('btn-check-all',()=>send('check','all'));
const shortcuts=all('[data-quick-toggle]');
for(const control of [shortcuts[0],id('toggle-gaming-master')]) {
    enable(control).onclick=()=>send('mode','',state.gaming?2:3);
}
enable(shortcuts[1]).onclick=()=>send('iran','',state.iran?0:1);
const protectionControls=[
    [shortcuts[2],'killSwitch','kill'],[document.querySelector('[data-setting=killSwitch]'),'killSwitch','kill'],
    [shortcuts[3],'webRtc','rtc'],[document.querySelector('[data-setting=webRtc]'),'webRtc','rtc']
];
for(const [control,action,key] of protectionControls)
    enable(control).onclick=()=>send(action,'',state[key]?0:1);
click('release-lock',()=>send('releaseLock'));
function renderProtection(online) {
    const held=state.locked && !online;
    for(const [control,,key] of protectionControls) {
        control.setAttribute('aria-checked',String(state[key]));
        control.disabled=state.busy||online||held;
        if(!control.closest('.quick-option')) {
            control.title=online||held?'Disconnect or release the lock to change protection':
                key==='kill'?'Blocks traffic outside UnityRay. Iran Direct uses the active core.':'Blocks browser UDP, including QUIC and some calls';
        }
    }
    const notes=[];
    if(state.kill) notes.push(state.locked?'Kill Switch active':'Kill Switch on next connect');
    if(state.rtc) notes.push(online?'WebRTC Limiter · '+state.browsers+' browser paths':'WebRTC Limiter · browser UDP blocked on connect');
    id('protection-strip').hidden=!notes.length;
    id('protection-strip').classList.toggle('blocked',held);
    text('protection-summary',held?'Internet blocked by Kill Switch. Reconnect or release the lock.':notes.join('  ·  '));
    id('release-lock').hidden=!held;
    id('release-lock').disabled=state.busy;
}
all('[data-profile]').slice(0,2).forEach((el,i)=>enable(el).onclick=()=>send('iran','',1-i));
click('btn-update-db',()=>send('rules'));
const addAppRoute=enable(id('add-app-route'));
const newAppRouteAction=enable(id('new-app-route-action'));
addAppRoute.onclick=()=>send('addAppRoute',newAppRouteAction.value);
let filter='all';
all('[data-rule-filter]').forEach(el=>enable(el).onclick=()=>{
    filter=el.dataset.ruleFilter;
    routing();
});
function routing() {
    addAppRoute.disabled=newAppRouteAction.disabled=state.busy;
    const apps=state.appRoutes||[];
    id('app-route-list').replaceChildren(...apps.map((app,i)=>{
        const row=node('div','','app-route');
        const path=node('span',app.path.split(/[/\\]/).pop(),'app-route-name');
        path.title=app.path;
        const action=node('select');
        action.setAttribute('aria-label','Routing action for '+app.path);
        for(const [value,label] of [['direct','Direct'],['vpn','VPN']]) {
            const option=node('option',label);
            option.value=value;
            action.append(option);
        }
        action.value=app.action;
        action.onchange=()=>send('editAppRoute',action.value,i);
        const remove=button('Remove',()=>send('removeAppRoute','',i));
        action.disabled=remove.disabled=state.busy;
        row.append(path,action,remove);
        return row;
    }));
    if(!apps.length) id('app-route-list').append(node('p','No application rules yet.'));
    const db=state.database;
    const missing=db.files.some(file=>file.error);
    text('db-status',missing?'Update required':db.pending?'Reconnect to apply':'Installed locally');
    id('btn-update-db').disabled=state.busy;
    id('db-files').replaceChildren(...['Xray','sing-box'].map((engine,i)=>{
        const card=node('div','','db-card');
        card.append(node('strong',engine));
        for(const file of db.files.slice(i*2,i*2+2)){
            const row=node('div','','db-row');
            row.append(node('span',file.name),node('span',file.date),node('span',file.error||bytes(file.size),file.error?'db-error':''));
            card.append(row);
        }
        return card;
    }));
    all('[data-profile]').forEach((el,i)=>el.classList.toggle('active',i===(state.iran?0:1)));
    shortcuts[1].setAttribute('aria-checked',String(state.iran));
    text('routing-status',state.iran?'Iran Direct / Others Proxy':'Global Proxy');
    id('profile-summary').hidden=!state.iran;
    const rules=state.iran?[['Domain','.ir / category-ir','Direct'],['IP / CIDR','geoip:ir','Direct'],['All','Other destinations','Proxy']]:[['All','All destinations','Proxy']];
    all('[data-rule-filter]').forEach(el=>el.setAttribute('aria-selected',String(el.dataset.ruleFilter===filter)));
    const filtered=rules.filter(rule=>filter==='all'||rule[0]===filter);
    text('rule-count',filtered.length+' rules');
    id('rules-list').replaceChildren(...filtered.map(rule=>{
        const row=node('div','','rule');
        row.append(...[rules.indexOf(rule)+1,...rule].map(v=>node('span',v)));
        return row;
    }));
}
const engineSelect=enable(document.querySelector('#panel-tun select'));
const themeSelect=enable(id('theme-select'));
function applyTheme(value) {
    themeSelect.value=value||'default';
    document.documentElement.dataset.theme=themeSelect.value;
}
themeSelect.onchange=()=>send('theme',themeSelect.value);
function tab(key) {
    all('.tab-panel').forEach(el=>el.hidden=el.id!=='panel-'+key);
    all('[data-tab]').forEach(el=>el.setAttribute('aria-selected',String(el.dataset.tab===key)));
}
all('[data-tab]').forEach(el=>enable(el).onclick=()=>tab(el.dataset.tab));
tab('tun');
enable(id('tun-mtu'));
const lanToggle=enable(id('allow-lan'));
const lanPort=enable(id('lan-port'));
let applyingLan=false;
click('allow-lan',()=>{
    const enabled=lanToggle.getAttribute('aria-checked')==='true';
    lanToggle.setAttribute('aria-checked',String(!enabled));
});
function applyLan() {
    if(!lanPort.reportValidity() || lanPort.value==='') {
        lanPort.focus();
        return;
    }
    applyingLan=true;
    send('lanSettings',lanToggle.getAttribute('aria-checked')==='true'?'enabled':'disabled',Number(lanPort.value));
}
click('lan-apply',applyLan);
function renderLan(previous) {
    const applied=applyingLan && previous?.busy && !state.busy;
    if(applied) applyingLan=false;
    if(!previous || applied || previous.lan!==state.lan || previous.lanPort!==state.lanPort) {
        lanToggle.setAttribute('aria-checked',String(state.lan));
        lanPort.value=state.lanPort;
    }
    text('simple-lan-value',state.lan?state.lanPort:'OFF');
    text('lan-addresses',state.lanAddresses?.length?
        state.lanAddresses.map(ip=>ip+':'+state.lanPort).join(' · '):
        !state.lan?'LAN sharing is off.':state.mode>=0?'No private IPv4 address found. Reconnect after joining Wi-Fi or Ethernet.':'Addresses appear after connecting.');
    for(const control of [lanToggle,lanPort,id('lan-apply')]) control.disabled=state.busy;
}
click('btn-save-settings',()=>{
    if(!id('panel-network').hidden) applyLan();
    else if(!id('panel-appearance').hidden) send('theme',themeSelect.value);
    else send('settings',engineName(engineSelect.value),Number(id('tun-mtu').value));
});
for(const key of ['mtu-slider','mtu-input']) {
    enable(id(key)).oninput=e=>id(key==='mtu-slider'?'mtu-input':'mtu-slider').value=e.target.value;
    id(key).onchange=e=>send('gamingMtu','',Number(e.target.value));
}
function renderCores() {
    text('core-active-label','Active: '+state.engine);
    for(const [i,key] of ['xray','singbox'].entries()) {
        const active=state.engine===engineName(key);
        engineSelect.options[i].text=engineName(key)+' '+state[key];
        if(active) engineSelect.selectedIndex=i;
        text(key+'-installed',state[key]);
        const latest=state.latest?.[engineName(key)];
        text(key+'-latest',latest||'—');
        text(key+'-progress-label',latest?(latest===state[key]?'Up to date':'Update available'):'GitHub Releases');
        text(key+'-progress-pct','');
        id(key+'-progress-bar').style.width='0%';
        text('status-'+key,active?'Active':'Inactive');
        text('btn-switch-'+key,active?'Active Core':'Switch Active');
    }
    all('[data-core],[data-switch]').forEach(el=>el.classList.toggle('active',engineName(el.dataset.core||el.dataset.switch)===state.engine));
}
function gaming(item) {
    if(!item) text('gaming-server-name','No server selected');
    text('gaming-server-meta',item?.transport||'—');
    for(const control of [shortcuts[0],id('toggle-gaming-master')])
        control.setAttribute('aria-checked',String(!!state.gaming));
    text('gaming-badge',state.gaming?(state.mode===3?'Gaming active':'Gaming selected'):'Gaming off');
    text('summary-stack',state.engine==='xray'?'Xray':'System');
    const summary=state.engine==='xray'
        ? 'Xray · 64 KiB buffer · 5 min idle timeout'
        : 'System stack · 5 min UDP timeout · QUIC detection on UDP 443';
    text('gaming-summary',state.gaming?summary:'Standard tunnel settings');
    text('metric-ping',realDelay(state.server));
    const values=samples.filter(v=>v>=0);
    const mean=nums=>nums.reduce((sum,v)=>sum+v,0)/nums.length;
    const changes=values.slice(1).map((v,i)=>Math.abs(v-values[i]));
    text('metric-jitter',changes.length?mean(changes).toFixed(1)+' ms':'—');
    text('metric-loss','—');
    text('metric-stability','—');
    text('range',values.length?state.engine+' · Average '+mean(values).toFixed(1)+' ms':'Run an HTTPS delay test');
    const line=document.createElementNS('http://www.w3.org/2000/svg','polyline');
    line.setAttribute('points',values.map((v,i)=>i*600/Math.max(1,values.length-1)+','+(70-v*65/Math.max(1,...values))).join(' '));
    line.setAttribute('fill','none');
    line.setAttribute('stroke','#00e5ff');
    line.setAttribute('stroke-width','2');
    id('history').replaceChildren(line);
}
function renderLogs() {
    const query=id('log-search').value.toLowerCase();
    const list=id('log-rows');
    list.replaceChildren();
    for(const record of logs) {
        if(level!=='all' && level!==record[1] || !record.join(' ').toLowerCase().includes(query)) continue;
        const row=node('div','','log');
        row.append(...record.map(value=>node('span',value)));
        list.append(row);
    }
    text('log-feedback',list.childElementCount+' entries');
    if(id('toggle-autoscroll').getAttribute('aria-checked')==='true') list.scrollTop=list.scrollHeight;
}
click('toggle-autoscroll',e=>{
    const el=e.currentTarget;
    el.setAttribute('aria-checked',String(el.getAttribute('aria-checked')!=='true'));
});
click('btn-clear-logs',()=>{logs=[];renderLogs()});
click('btn-copy-logs',()=>send('copy',id('log-rows').innerText));
click('btn-export-logs',()=>send('export',id('log-rows').innerText));
click('btn-pause-logs',()=>{
    paused=!paused;
    text('pause-label',paused?'Resume':'Pause');
    text('pause-icon',paused?'play_arrow':'pause');
    text('log-stream-badge',paused?'Paused':'Streaming');
    if(!paused) renderLogs();
});
enable(id('log-search')).oninput=renderLogs;
all('[data-level]').forEach(el=>enable(el).onclick=()=>{
    level=el.dataset.level;
    all('[data-level]').forEach(b=>b.setAttribute('aria-pressed',String(b===el)));
    renderLogs();
});
let error,refreshed=false;
function renderDashboardDelay() {
    const el=id('server-latency');
    const online=state.mode>=0;
    renderProtection(online);
    el.classList.toggle('live-delay',online);
    el.textContent=!online?realDelay(state.server):liveDelay==null?'…':
        liveDelay>0?liveDelay+' ms':liveDelay===-1?'Timeout':'Failed';
    el.style.color=!online||liveDelay==null?'':liveDelay<0?'#fdabb8':liveDelay<150?'#58e3bf':'#ffcf81';
    el.title=online?'HTTPS via '+state.engine+' · www.google.com/generate_204 · every 5 seconds':
        'HTTPS via '+state.engine+' · Best of two · www.google.com/generate_204';
    const compactValue=id('simple-ping-value');
    compactValue.textContent=online?el.textContent:'—';
    compactValue.style.color=online?el.style.color:'';
    id('simple-ping').title=online?el.title:'Connect to measure live ping';
}
function render(next) {
    if(next.busy && picker.matches(':popover-open')) picker.hidePopover();
    if(state && (state.engine!==next.engine || state.index!==next.index || JSON.stringify(state.nodes)!==JSON.stringify(next.nodes))) {
        latency=[];
        samples=[];
    }
    if(state?.server!==next.server) samples=[];
    if(next.session!==state?.session || next.mode<0) {
        liveDelay=null;
        started=null;
        resetTraffic();
    }
    const previous=state;
    const finished=previous?.busy && !next.busy;
    state=next;
    applyViewMode();
    renderLan(previous);
    updatePublicIp(Boolean(finished && id('simple-ip-value').textContent==='—'));
    const mode=state.mode>=0?state.mode:state.target;
    const coreName=state.engine==='xray'?'Xray':'sing-box';
    text('simple-selection',mode===3?'Gaming · '+coreName:coreName);
    id('simple-mode').disabled=state.busy;
    applyTheme(state.theme);
    text('app-version',state.version || '');

    const online=state.mode>=0;
    id('live-apps').hidden=!online;
    id('live-apps').classList.toggle('sleeping',state.mode===4);
    if(state.mode===4) {
        text('apps-count','');
        text('apps-state','Proxifier');
        id('apps-list').replaceChildren();
    } else if(online && !lastTraffic) showApps(null);
    if(!online) started=null;
    else if(!started) started=Date.now();
    document.body.classList.toggle('online',online);
    text('status-text',state.busy?'Working…':state.mode===0?'Local proxy':state.mode===4?'Proxifier active':online?'Connected':state.locked?'Network locked':'Disconnected');
    text('power-hint',online?'Click to disconnect':state.nodes.length?'Click to connect':'Import subscription');
    id('ring-connecting').hidden=!state.busy;
    for(const key of ['ring-outer-1','ring-outer-2']) id(key).hidden=!online;
    const item=state.nodes[state.server];
    if(item) {
        const info=serverIdentity(item.name);
        id('picker-flag').replaceChildren(serverFlag(info));
        text('server-name',info.name);
        text('server-location',item.protocol+'  ·  '+item.transport);
        trigger.title=info.name+' · '+item.host;
        if(online && [0,1,4].includes(state.mode)) text('power-hint','127.0.0.1:10808');
        id('gaming-server-name').replaceChildren(serverFlag(info),node('span',info.name));
    } else {
        id('picker-flag').replaceChildren(symbol('add_link'));
        trigger.title='Add subscription';
        text('server-name','Add subscription');
        text('server-location','Add a PasarGuard subscription');
    }
    text('picker-title',item?(online?'Connected server':'Selected server'):'Get started');
    renderDashboardDelay();
    id('server-latency').parentElement.hidden=!item;
    id('subscription-bar').replaceChildren(subscriptionInfo(state.index,true));
    text('picker-source',state.subs[state.index]||'');
    const usage=usageDetails(state.usage?.[state.index]||'');
    id('picker-subscription').hidden=!state.subs[state.index];
    updateSub.hidden=!state.subs[state.index];
    for(const [key,value] of [
        ['picker-used',usage.usedVolume],['picker-remaining',usage.remainingVolume],['picker-days',usage.daysLeft]
    ]) {
        text(key,value||'—');
        id(key).title=value||'Unavailable';
    }
    if(!state.busy) updateSub.classList.remove('refreshing');
    updateSub.disabled=state.busy || !state.canRefresh;
    updateSub.title=state.canRefresh?'Update subscription':'Select an HTTPS subscription to update';
    renderPickerTest();
    all('[data-mode]').forEach(el=>{
        const selected=modeIds[el.dataset.mode]===(state.target===3?2:state.target);
        el.classList.toggle('active',selected);
        el.setAttribute('aria-checked',String(selected));
    });
    for(const key of ['mtu-slider','mtu-input']) id(key).value=state.gamingMtu;
    id('tun-mtu').value=state.mtu;
    id('tun-name').value='UnityEdge-'+(state.gaming?'Game-':'')+(state.engine==='xray'?'Xray':'sing');
    updateClock();
    text('settings-status',state.busy?'Working…':error?'Check settings':'Saved locally');
    renderServers();
    renderSubscriptions();
    renderCores();
    routing();
    gaming(item);
    if(!state.busy) {
        logs.push([new Date().toLocaleTimeString(),error?'ERR':'INFO',state.engine,state.status]);
        if(logs.length>500) logs.shift();
        if(!paused) renderLogs();
        if(refreshed && !error) notify('Subscription updated successfully','success');
        else if(logs.length>1 || error) notify(state.status,error?'error':state.status==='Subscription added'?'success':'info');
        refreshed=false;
        error=false;
    }
    document.body.classList.add('ready');
}
bridge.addEventListener('message',({data})=>{
    if(data.kind==='pending') notify(data.message);
    if(data.kind==='state') render(data);
    if(data.kind==='publicIp' && data.request===String(ipRequest) && ipRoute && ipRoute!=='locked') {
        text('simple-ip-value',data.ip||'Unavailable');
        const flag=id('simple-ip-flag');
        flag.hidden=!data.ip || !/^[A-Z]{2}$/.test(data.code||'');
        if(!flag.hidden) {
            flag.replaceChildren(serverFlag({code:data.code}));
            flag.title=data.country||data.code;
        }
    }
    if(data.kind==='liveDelay' && state?.mode>=0 && state.session===data.session) {
        liveDelay=data.delay;
        renderDashboardDelay();
    }
    if(data.kind==='traffic') traffic(data);
    if(data.kind==='trafficError') {
        showApps(data.apps,!data.apps);
        id('traffic-note').hidden=false;
        text('traffic-note','Core counters unavailable');
        for(const route of ['direct','proxy']) {
            text(route+'-down','—');
            text(route+'-up','—');
        }
    }
    if(data.kind==='testing') {
        pickerTestProgress={completed:data.completed,total:data.total};
        renderPickerTest();
        clearTimeout(completionTimer);
        delayProgress.classList.remove('complete');
        cancelDelay.hidden=false;
        progressLabel.textContent=data.completed+' / '+data.total;
        progressCounts.textContent=(data.total-data.completed)+' left';
        progressBar.max=data.total;
        progressBar.value=data.completed;
        delayProgress.hidden=false;
        if(data.completed>0) {
            latency[data.index]=data.delay;
            for(const el of all('[data-index="'+data.index+'"]')) {
                el.textContent=realDelay(data.index);
                el.style.color=data.delay<0?'#fdabb8':data.delay<100?'#58e3bf':'#ffcf81';
            }
            if(state.server===data.index && state.mode<0) renderDashboardDelay();
        }
    }
    if(data.kind==='latency') {
        latency=data.results;
        samples=[...samples,latency[state.server]].slice(-60);
        renderServers();
        gaming(state.nodes[state.server]);
        renderDashboardDelay();
    }
    if(data.kind==='testEnd') {
        pickerTestProgress=null;
        renderPickerTest();
        if(picker.matches(':popover-open')) populatePicker();
        else if(data.completed && !data.failed && document.body.classList.contains('simple-home')) notify(data.message,'success');
        if(data.completed) {
            delayProgress.classList.add('complete');
            cancelDelay.hidden=true;
            progressLabel.textContent='Done';
            progressCounts.textContent=progressBar.max+' tested';
            completionTimer=setTimeout(()=>delayProgress.hidden=true,1500);
        } else delayProgress.hidden=true;
        if(!data.completed || data.failed) notify(data.message,data.failed?'error':'info');
    }
    if(data.kind==='refreshed') refreshed=true;
    if(data.kind==='error') error=true;
});
setInterval(updateClock,1000);
send('ready');
