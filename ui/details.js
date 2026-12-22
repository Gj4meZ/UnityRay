function serverIdentity(label) {
    const onion=/🏴\u200d?☠\ufe0f?|☠\ufe0f?|💀|🧅/u;
    const pair=label.match(/[\u{1F1E6}-\u{1F1FF}]{2}/u)?.[0];
    const code=pair ? Array.from(pair,c=>String.fromCharCode(c.codePointAt(0)-127397)).join('') : '';
    const name=label.replace(onion,'').replace(pair||'','').replace(/\s+·\s+(vless|trojan)$/i,'').trim();
    return {name:name||code||'Server',code,onion:onion.test(label)};
}

function serverFlag(info) {
    const flag=node('span','','flag');
    const fallback=()=>{
        flag.classList.add(info.onion?'onion-flag':'material-symbols-outlined');
        flag.textContent=info.onion?'🧅':'public';
        flag.title=info.onion?'Onion NET':'Unknown location';
    };
    if(info.onion || !info.code) fallback();
    else {
        const img=new Image();
        img.alt=info.code;
        img.src='flags/'+info.code.toLowerCase()+'.svg';
        img.onerror=fallback;
        flag.append(img);
        flag.title=new Intl.DisplayNames(['en'],{type:'region'}).of(info.code);
    }
    return flag;
}

function usageDetails(raw) {
    const fields={};
    for(const entry of raw.split(/[;,]/)) {
        const [key,value]=entry.trim().split('=');
        if(value?.trim()) fields[key.trim().toLowerCase()]=value.trim();
    }
    const unlimited=v=>/^(0+|-1|unlimited|infinity|∞)$/i.test(v);
    const volume=n=>n>=1024**4?(n/1024**4).toFixed(2)+' TB':bytes(n);
    const total=Number(fields.total);
    const used=Number(fields.upload??0)+Number(fields.download??0);
    const known=Number.isFinite(used) && used>=0 && ('upload' in fields || 'download' in fields);
    let quota='Quota unknown', time='Expiry unknown', ratio=null, remainingVolume='', daysLeft='';
    if(unlimited(fields.total)) {
        quota='Unlimited data';
        remainingVolume='Unlimited';
    }
    else if(total>0 && Number.isFinite(total)) {
        quota=volume(total)+' total';
        if(known) {
            remainingVolume=volume(Math.max(0,total-used));
            quota=remainingVolume+' left of '+volume(total);
            ratio=Math.max(0,1-used/total);
        }
    }
    if(unlimited(fields.expire)) time=daysLeft='No expiry';
    else if(fields.expire) {
        const value=Number(fields.expire);
        const date=new Date(Number.isFinite(value)?value*(value>1e12?1:1000):fields.expire);
        const remaining=date-Date.now();
        if(Number.isFinite(remaining)) {
            const days=Math.ceil(remaining/86400000);
            daysLeft=remaining<=0?'Expired':days===1?'1 day':days+' days';
            const left=remaining<=0?'Expired':remaining<86400000?Math.ceil(remaining/3600000)+'h left':days+'d left';
            time=left+' · '+date.toLocaleDateString('en-GB',{day:'numeric',month:'short',year:'numeric'});
        }
    }
    const usedVolume=known?volume(used):'';
    return {quota,time,ratio,used:known?usedVolume+' used':'',usedVolume,remainingVolume,daysLeft};
}

function subscriptionInfo(index,compact=false) {
    const block=node('div','','subscription-info');
    const name=state.subs[index];
    block.append(node('strong',name||'+ Add subscription'));
    if(!name) return block;
    const raw=state.usage?.[index];
    if(!raw) {
        block.append(node('small',raw===''?'Usage unavailable':'Refresh subscription for usage'));
        return block;
    }
    const info=usageDetails(raw);
    const data=compact?[info.quota,info.time]:[info.used,info.quota,info.time];
    block.append(node('small',data.filter(Boolean).join(' · ')));
    if(info.ratio!==null) {
        const meter=node('progress','');
        meter.value=info.ratio;
        meter.max=1;
        meter.title=Math.round(info.ratio*100)+'% remaining';
        block.append(meter);
    }
    return block;
}
