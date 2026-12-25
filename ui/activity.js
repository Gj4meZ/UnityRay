'use strict';
const activityPanel=(()=>{
    const list=id('apps-list'), header=id('live-apps').querySelector('.app-head');
    const recentMs=60000;
    const entries=new Map();
    const pause=button('',()=>{paused=!paused;render();});
    pause.id='activity-pause';
    pause.title='Hold the list in place while traffic speeds keep updating';
    header.append(pause);
    const manage=node('a','Manage application rules');
    manage.href='#routing';
    id('apps-sleep').querySelector('p').after(manage);
    const empty=node('div','','usage-empty');
    const dialog=node('dialog');
    dialog.id='activity-rule';
    dialog.setAttribute('aria-labelledby','activity-title');
    dialog.innerHTML=[
        '<form><h2 id="activity-title">Proxifier rule</h2>',
        '<strong id="activity-name"></strong><p id="activity-path"></p>',
        '<label for="activity-action">Application routing</label>',
        '<select id="activity-action"><option value="vpn">VPN · Force proxy</option>',
        '<option value="direct">Direct · Bypass VPN</option><option value="remove">Default · Remove rule</option></select>',
        '<p>Applies in UnityRay and its Proxifier profile on the next connection. Your current mode stays selected.</p>',
        '<label class="reconnect"><input type="checkbox" id="activity-reconnect"> Reconnect now to apply</label>',
        '<p role="alert" id="activity-error" hidden></p>',
        '<footer><button type="button" id="activity-cancel">Cancel</button><button type="submit" id="activity-save">Save rule</button></footer></form>'
    ].join('');
    document.body.append(dialog);
    const form=dialog.firstElementChild, action=id('activity-action'), reconnect=id('activity-reconnect');
    let paused=false, latest, failed=false, selection, saving=false;
    function ruleFor(path) {
        return path && state.appRoutes?.find(rule=>rule.path.toLowerCase()===path.toLowerCase());
    }
    function openRule(item) {
        if(state.busy || dialog.open || !item.path) return;
        const rule=ruleFor(item.path);
        selection={name:item.path,index:state.session};
        text('activity-title',rule?'Edit Proxifier rule':'Add to Proxifier');
        text('activity-name',item.name);
        text('activity-path',item.path);
        action.value=rule?.action||'vpn';
        action.querySelector('[value=remove]').disabled=!rule;
        reconnect.checked=false;
        id('activity-error').hidden=true;
        text('activity-save','Save rule');
        dialog.showModal();
    }
    reconnect.onchange=()=>text('activity-save',reconnect.checked?'Save & reconnect':'Save rule');
    id('activity-cancel').onclick=()=>dialog.close();
    dialog.oncancel=e=>{if(saving)e.preventDefault();};
    form.onsubmit=e=>{
        e.preventDefault();
        if(!selection || saving) return;
        saving=form.inert=true;
        bridge.postMessage({action:'activityRoute',...selection,value:action.value,reconnect:reconnect.checked});
    };
    bridge.addEventListener('message',({data})=>{
        if(!saving) return;
        if(data.kind==='activitySaved') {
            saving=form.inert=false;
            dialog.close();
        } else if(data.kind==='error'||data.kind==='pending') {
            saving=form.inert=false;
            text('activity-error',data.message);
            id('activity-error').hidden=false;
        }
    });
    function createRow(item) {
        const row=node('button','','usage-row');
        const label=node('span',item.name,'usage-name');
        const route=node('span','','usage-route');
        const down=node('span','','usage-down'), up=node('span','','usage-up');
        const status=node('span','','usage-connected'), edit=node('span','','usage-rule');
        row.type='button';
        row.append(node('b',item.name.slice(0,1).toUpperCase()),label,route,down,up,status,edit);
        row.onclick=()=>openRule(item);
        row.title=item.path || 'Executable path unavailable. Choose the file on the Routing page.';
        row.disabled=!item.path;
        return {row,route,down,up,status,edit};
    }
    function update(entry,now,peak) {
        const {row,route,down,up,status,edit}=entry.view;
        const {item,seen,live}=entry;
        const rule=ruleFor(item.path);
        const speeds=live && latest?.rates;
        row.classList.toggle('recent',!live);
        row.style.setProperty('--share',speeds?100*(item.down+item.up)/peak+'%':'0%');
        route.textContent=live?item.route||'':'';
        down.hidden=up.hidden=!speeds;
        status.hidden=!!speeds;
        if(speeds) {
            down.textContent='↓ '+bytes(item.down)+'/s';
            up.textContent='↑ '+bytes(item.up)+'/s';
        } else {
            const age=Math.floor((now-seen)/1000);
            status.textContent=live?'Connected':age<2?'Just now':age<60?'Seen '+age+'s ago':'Seen '+Math.floor(age/60)+'m ago';
        }
        edit.textContent=!item.path?'No path':rule?(rule.action==='vpn'?'VPN rule':'Direct rule'):'+ Proxifier';
        edit.classList.toggle('saved',!!rule);
        row.setAttribute('aria-label',item.name+' · '+edit.textContent);
    }
    function render() {
        if(state?.mode===4) return;
        const now=performance.now();
        const hold=paused || dialog.open || list.matches(':hover, :has(:focus-visible)');
        const visible=[];
        let peak=1;
        for(const [key,entry] of entries) {
            if(!entry.live && now-entry.seen>=recentMs && !(hold && entry.view)) {
                entry.view?.row.remove();
                entries.delete(key);
                continue;
            }
            if(paused && !entry.view) continue;
            if(!entry.view) entry.view=createRow(entry.item);
            if(entry.live) peak=Math.max(peak,entry.item.down+entry.item.up);
            visible.push(entry);
        }
        if(!hold) visible.sort((a,b)=>Number(b.live)-Number(a.live) || b.seen-a.seen);
        if(visible.length) empty.remove();
        for(const [i,entry] of visible.entries()) {
            update(entry,now,peak);
            const row=entry.view.row;
            if(hold) {if(!row.isConnected) list.append(row);}
            else if(list.children[i]!==row) list.insertBefore(row,list.children[i]||null);
        }
        if(!visible.length) {
            empty.textContent=failed?'Could not read traffic':latest && !latest.rates?'No TCP connections':'Waiting for app traffic…';
            if(!empty.isConnected) list.append(empty);
        }
        text('apps-count',visible.length||'');
        const label=failed?'Monitor unavailable':!latest?'Waiting for data':latest.rates?'Direct + Proxy':'TCP connections';
        text('apps-state',paused?'List paused':label+' · Last 60s');
        id('apps-state').title=latest?.limited && !latest.rates?'Run as administrator for speeds':'Recent apps stay selectable for 60 seconds';
        pause.disabled=!paused && !visible.length;
        pause.setAttribute('aria-pressed',String(paused));
        pause.replaceChildren(symbol(paused?'play_arrow':'pause'),node('span',paused?'Resume':'Pause list'));
    }
    function sample(data,error=false) {
        if(state?.mode===4) return;
        latest=data;
        failed=error;
        const seen=performance.now();
        for(const entry of entries.values()) entry.live=false;
        for(const item of data?.items||[]) {
            const key=item.path?.toLowerCase()||'unknown:'+item.name;
            const entry=entries.get(key)||{};
            Object.assign(entry,{item,seen,live:true});
            entries.set(key,entry);
        }
        render();
    }
    function reset() {
        entries.clear();
        paused=failed=false;
        latest=selection=null;
        list.replaceChildren();
        if(dialog.open && !saving) dialog.close();
    }
    return {reset,sample,render};
})();
