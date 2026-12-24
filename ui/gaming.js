'use strict';
const winUpdate=id('windows-update');
const miniUpdate=winUpdate.cloneNode(true);
miniUpdate.id='mini-update';
id('simple-menu').append(miniUpdate);
const updateTile=delayProgress.cloneNode(true);
updateTile.id='update-progress';
updateTile.setAttribute('role','status');
const updateCancel=updateTile.querySelector('button');
updateCancel.title='Cancel update';
updateCancel.setAttribute('aria-label',updateCancel.title);
updateCancel.onclick=()=>send('cancelUpdate');
for(const el of [winUpdate,miniUpdate]) el.onclick=()=>{
    if(id('simple-menu').matches(':popover-open')) id('simple-menu').hidePopover();
    send('appUpdate');
};
function placeUpdater() {
    const parent=state?.simple?document.body:winUpdate.parentElement.parentElement;
    if(updateTile.parentElement!==parent) {
        if(state?.simple) parent.append(updateTile);
        else winUpdate.parentElement.before(updateTile);
    }
}
function showUpdate(data) {
    const {phase,bytes,total,version,seconds}=data;
    const available=phase==='available';
    const running=['countdown','download','install'].includes(phase);
    for(const el of [winUpdate,miniUpdate]) {
        el.classList.toggle('available',available);
        el.disabled=running || phase==='checking';
        el.title=available?'Download UnityRay '+version+' and restart':'Check for UnityRay updates';
        el.textContent=available?'Update Available':running?'Updating…':phase==='checking'?'Checking…':el===miniUpdate?'Check for updates':'Ready';
    }
    id('simple-menu-button').classList.toggle('has-update',available);
    winUpdate.parentElement.classList.toggle('upgrade-ready',available);
    updateTile.hidden=!running;
    if(!running) return;
    placeUpdater();
    const progress=updateTile.querySelector('progress');
    progress.max=total||1;
    progress.value=bytes;
    updateTile.querySelector('strong').textContent=phase==='countdown'?'Restart in '+seconds+'s':phase==='install'?'Installing…':'UnityRay '+version;
    updateTile.querySelector('small').textContent=phase==='download'?
        Math.floor(100*bytes/total)+'% · '+(bytes/1048576).toFixed(1)+' MB':phase==='install'?'Please wait':'Verified · 100%';
    updateCancel.hidden=phase==='install';
    updateTile.classList.toggle('complete',phase!=='download');
    if(phase==='countdown' && seconds===5 && !state.simple) updateTile.scrollIntoView({block:'nearest'});
}
let scanning=false, gameLast,gameSessionId,gameDirty=false,gameSaved='';
function scanGames() {
    if(!scanning && gameDirty) {notify('Save your gaming settings before testing.');return;}
    send(scanning?'gameCancel':'gameTest');
}
function renderGamingProfile() {
    const g=state.game;
    if(!g) return;
    const link=state.gameLink;
    const live=state.mode===3;
    if(!live || gameSessionId!==state.session) gameLast=null;
    gameSessionId=state.session;
    const frozen=live||scanning||state.busy||state.engine!=='xray';
    const snapshot=JSON.stringify(g);
    if(gameSaved!==snapshot || !gameDirty) {
        gameSaved=snapshot;
        for(const field of ['host','port','network','region']) id('game-'+field).value=g[field];
        for(const key of ['dual','learn']) id('game-'+key).checked=g[key];
        id('btn-auto-mtu').checked=g.adaptive;
        id('game-key').value='';
        id('game-key').placeholder=g.configured?'Saved locally · enter to replace':'32-byte Base64 key';
        gameDirty=false;
    }
    const list=id('games-list');
    const choices=[{path:'All apps · standard routing'},...g.games];
    list.replaceChildren(...choices.map((game,n)=>{
        const i=n-1;
        const row=node('div','','g-choice');
        const pick=button('',()=>send('gameSelect','',i));
        pick.append(symbol(i===g.selected?'radio_button_checked':'radio_button_unchecked'),node('span',game.path.split(/[\\/]/).pop()));
        pick.setAttribute('aria-pressed',String(i===g.selected));
        pick.title=game.path;
        row.append(pick);
        if(i>=0) {
            const remove=button('',()=>send('gameRemove','',i));
            remove.append(symbol('close'));
            remove.title='Remove game';
            remove.setAttribute('aria-label',remove.title);
            row.append(remove);
        }
        return row;
    }));
    id('btn-find-lowest').disabled=!scanning && (state.mode>=0 || state.busy || state.engine!=='xray'||!state.nodes.length);
    text('btn-find-lowest',scanning?'Cancel test':'Find best route');
    for(const el of all('#gaming .g-grid input,#gaming .g-grid button,#game-save')) el.disabled=frozen;
    id('game-forget').hidden=!g.configured;
    id('game-clear').disabled=frozen || g.samples===0;
    id('mtu-slider').disabled=id('mtu-input').disabled=live || scanning || state.busy ||
        (id('btn-auto-mtu').checked && state.engine==='xray');
    text('game-memory',g.learn?g.samples+' local records by game, network and time of day':'History disabled');
    text('g-mtu-badge','MTU '+(link?.mtu||state.gameResults?.[0]?.mtu|| (g.adaptive && state.engine==='xray'?'Auto':state.gamingMtu)));
    text('gaming-summary',state.engine!=='xray'?'System stack · 5 min UDP timeout':link?
        link.buffer+' KiB buffer · '+(link.dual?'Dual Path':'Single path')+' · Route locked':
        g.configured?'Relay probes test payload size and delay under a short load.':'MTU estimate uses the network adapter. Add a relay for payload tests.');
    text('game-help',state.engine!=='xray'?'Select Xray for game routes and UDP tests.':live?'Match protected. Disconnect to edit game settings.':
        state.mode>=0?'Disconnect before running a route test.':g.selected<0?'Find the best server for Gaming TUN or add a game to route it separately.':
        'Tests apply to this game on the next Gaming connection. Direct rules take priority.');
    text('gaming-server-meta',link?(link.second?'Backup · '+link.second:'Dedicated gaming route'):state.nodes[state.server]?.transport||'—');
    if(link || state.gameResults?.length) {
        const name=link?.label||state.nodes[state.gameResults[0].index]?.name;
        if(name) {
            const data=serverIdentity(name);
            id('gaming-server-name').replaceChildren(serverFlag(data),node('span',data.name));
        }
    }
    renderGameMeasurements();
    placeUpdater();
}
function renderGameMeasurements() {
    const row=(gameLast?.preferred?gameLast.secondary:gameLast?.primary) || state.gameResults?.[0];
    const tooltip=state.game.configured?'UDP relay':'DNS over UDP';
    const readings=row?.samples||[];
    text('metric-ping',row?.median?row.median+' ms':'—');
    text('metric-jitter',row?.median && readings.filter(x=>x>0).length>1?row.jitter+' ms':'—');
    text('metric-loss',row?row.loss+'%':'—');
    text('metric-stability',row?row.score:'—');
    text('range',tooltip+(row?' · P95 '+(row.tail?row.tail+' ms':'—')+' · '+row.spikes+' spikes · '+readings.length+' probes':' · No samples yet'));
    const details=[];
    const load=gameLast?.busyLatency||row?.loaded;
    if(load) details.push('Under load '+load+' ms');
    if(gameLast?.secondary) {
        const other=gameLast.preferred?gameLast.primary:gameLast.secondary;
        details.push((gameLast.preferred?'A ':'B ')+(other.median?other.median+' ms':'offline'));
        details.push(gameLast.duplicate?'Both paths':gameLast.preferred?'Route B':'Route A');
        details.push(gameLast.copies+' duplicates removed');
    }
    text('game-detail',details.join(' · '));
    const graph=id('history');
    graph.replaceChildren();
    const peak=Math.max(50,...readings);
    const x=i=>i*600/Math.max(1,readings.length-1);
    const points=readings.map((n,i)=>x(i)+','+(n<0?2:56-n/peak*48)).join(' ');
    const shape=(tag,attrs)=>{
        const s=document.createElementNS('http://www.w3.org/2000/svg',tag);
        for(const [k,v] of Object.entries(attrs)) s.setAttribute(k,v);
        graph.append(s);
    };
    if(points) {
        shape('polygon',{points:'0,60 '+points+' 600,60',fill:'url(#wave)'});
        shape('polyline',{points,fill:'none',stroke:'#50e3ff','stroke-width':1.7,'vector-effect':'non-scaling-stroke'});
        readings.forEach((v,i)=>{if(v<0)shape('circle',{cx:x(i),cy:3,r:3,fill:'#fe8999'});});
    }
    const results=id('game-routes');
    results.replaceChildren();
    if(!state.gameLink && !scanning && state.engine==='xray') for(const r of (state.gameResults||[]).slice(0,3)) {
        const line=node('div','','g-row');
        const item=state.nodes[r.index];
        if(!item) continue;
        const server=serverIdentity(item.name);
        line.append(serverFlag(server),node('span',server.name),node('small',r.median+' ms · '+r.loss+'% loss'),node('b',r.score));
        results.append(line);
    }
}
function saveGame(clear=false) {
    const options={clear,adaptive:id('btn-auto-mtu').checked};
    for(const field of ['host','key','network','region']) options[field]=id('game-'+field).value.trim();
    options.port=Number(id('game-port').value);
    options.dual=!clear && id('game-dual').checked;
    options.learn=id('game-learn').checked;
    if(!Number.isInteger(options.port) || options.port<1 || options.port>65535) return notify('Choose a valid relay port.','error');
    gameDirty=false;
    send('gameSettings',JSON.stringify(options));
    id('game-key').value='';
}
id('game-save').onclick=()=>saveGame();
id('game-forget').onclick=()=>saveGame(true);
click('btn-add-game',()=>send('gameAdd'));
click('game-clear',()=>send('gameClear'));
for(const el of all('#gaming input:not(#mtu-input):not(#mtu-slider)')) el.addEventListener('input',()=>{
    gameDirty=true;
    id('mtu-slider').disabled=id('mtu-input').disabled=id('btn-auto-mtu').checked;
});
bridge.addEventListener('message',({data})=>{
    if(data.kind==='appUpdate') showUpdate(data);
    if(data.kind==='gameLive' && state.mode===3) {
        gameLast=data;
        renderGameMeasurements();
    }
    if(data.kind==='gameProgress' || data.kind==='gameEnd') {
        scanning=data.kind==='gameProgress';
        id('game-scan').hidden=!scanning;
        if(scanning) {
            const meter=id('game-scan').querySelector('progress');
            meter.max=data.total;
            meter.value=data.completed;
            id('game-scan').querySelector('span').textContent=data.pairing?'Comparing route pairs…':data.tuning?'Testing load & MTU…':data.completed+' / '+data.total+' routes';
            if(data.completed===0) renderGamingProfile();
        } else renderGamingProfile();
    }
});
showUpdate({phase:'ready'});
send('ready');
