const {chromium}=require(process.env.PLAYWRIGHT_PATH || 'playwright');
const {pathToFileURL}=require('node:url');
const path=require('node:path');
const assert=require('node:assert/strict');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.CHROME_PATH||'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true,args:['--disable-background-networking']});
 try {
 const page=await browser.newPage();
 await page.route(/^https?:/,r=>r.abort());
 const errors=[];
 page.on('pageerror',err=>errors.push(err.message));
 await page.addInitScript(()=>{
    window.mock=[];
    window.chrome.webview=new EventTarget();
    window.chrome.webview.postMessage=d=>mock.push(d);
    window.feed=data=>window.chrome.webview.dispatchEvent(new MessageEvent('message',{data}));
 });
 await page.goto(pathToFileURL(path.resolve('ui/index.html')).href);
 const fixture={kind:'state',mode:-1,target:3,busy:false,engine:'xray',version:'0.2.0',simple:false,server:0,index:0,
   status:'Ready',iran:true,lanPort:10808,lan:false,appRoutes:[],database:{files:[]},mtu:1400,gamingMtu:1380,gaming:true,
   session:0,theme:'default',xray:'v26.11.9',singbox:'1.0',subs:['UnityEdge Unlimited'],usage:['upload=34567; download=300000000; total=5000000000; expire=0'],canRefresh:true,
   nodes:[{name:'🇩🇪 Frankfurt · Germany 01',host:'example.invalid',protocol:'VLESS',transport:'RAW · REALITY'},{name:'🇹🇷 Istanbul 02',host:'example.invalid',protocol:'VLESS',transport:'WS · TLS'}],
   game:{games:[{path:'C:\\Games\\Game.exe'}],selected:0,port:42830,region:'',network:'Auto',host:'',adaptive:true,learn:true,samples:0,dual:false},
   gameResults:[{index:0,median:87,tail:102,spikes:0,jitter:4,loss:0,score:86,samples:[85,90,81,93,87,85,87,82,84,86,95,102]}]};
 const feed=d=>page.evaluate(d=>window.feed(d),d);
 const screenshot=name=>page.screenshot({path:'.build/'+name+'.png'});
 await feed(fixture);
 console.log('Initial errors',errors);
 await page.setDefaultTimeout(3000);
 await page.evaluate(()=>document.fonts.ready);
 for(const [width,height,simple] of [[1100,740,false],[950,610,false],[360,540,true],[400,540,true]]) {
    await page.setViewportSize({width,height});
    await feed({...fixture,simple});
    await page.evaluate(()=>{location.hash='home'});
    await page.waitForTimeout(340);
    const sizes=await page.evaluate(()=>['home','quick-server-select','connection-card'].map(id=>{
        const el=document.getElementById(id);
        return [id,el.clientWidth,el.clientHeight,el.scrollWidth-el.clientWidth,el.scrollHeight-el.clientHeight];
    }));
    console.log(width,sizes);
    assert(sizes.every(size=>size[3]===0 && size[4]===0),'Unexpected dashboard overflow');
    await screenshot('home-'+width);
    const active={...fixture,simple,session:7,mode:2,target:2,gaming:false};
    const app={name:'Example',path:'C:\\Apps\\Example.exe',down:987654,up:1450,route:'VPN'};
    const other={name:'Browser',path:'C:\\Tools\\Browser.exe',down:34500,up:1450};
    const sample=(items,rates=true)=>feed({kind:'traffic',apps:{rates,items},direct:{down:0,up:0},proxy:{down:0,up:0},down:0,up:0});
    await feed(active);
    if(simple) await page.click('#simple-more');
    await sample([app,other]);
    await sample([app]);
    await page.locator('#live-apps').scrollIntoViewIfNeeded();
    await page.waitForTimeout(350);
    await screenshot('activity-'+width);
    assert.equal(await page.locator('.usage-row.recent').count(),1);
    assert(await page.evaluate(()=>['home','live-apps','apps-list'].every(key=>{
        const el=document.getElementById(key);return el.scrollWidth<=el.clientWidth+1;
    })),'Activity panel overflow');
    await page.click('#activity-pause');
    await sample([{name:'Unidentified',down:3,up:4}]);
    assert.equal(await page.locator('.usage-row').count(),2);
    await page.click('.usage-row:has-text("Browser")');
    assert.equal(await page.innerText('#activity-path'),other.path);
    await page.waitForTimeout(250);
    await screenshot('rule-'+width);
    await page.click('#activity-save');
    assert.deepEqual(await page.evaluate(()=>mock.at(-1)),{action:'activityRoute',value:'vpn',index:7,name:other.path,reconnect:false});
    await feed({kind:'activitySaved'});
    await feed({...active,appRoutes:[{path:other.path,action:'vpn'}]});
    await page.click('#activity-pause');
    assert(await page.isDisabled('.usage-row:has-text("Unidentified")'));
    await sample([other],false);
    await page.click('.usage-row:has-text("VPN rule")');
    await page.selectOption('#activity-action','direct');
    await page.check('#activity-reconnect');
    await page.click('#activity-save');
    assert.deepEqual(await page.evaluate(()=>mock.at(-1)),{action:'activityRoute',value:'direct',index:7,name:other.path,reconnect:true});
    await feed({kind:'activitySaved'});
    await page.mouse.move(2,2);
    await page.evaluate(()=>{document.activeElement.blur();const start=performance.now();performance.now=()=>start+61000;});
    await sample([]);
    assert.equal(await page.locator('.usage-row').count(),0);
    await page.evaluate(()=>{delete performance.now;});
    await sample([app]);
    await feed({...active,session:8});
    assert.equal(await page.locator('.usage-row').count(),0);
    if(simple) await page.click('#simple-more');
    await feed({...fixture,simple});
    await page.evaluate(()=>{location.hash='servers'});
    await page.waitForTimeout(250);
    await screenshot('servers-'+width);
    await page.click('.edit-server');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'editServer');
    const fields={protocol:'vless',address:'example.org',port:'443',name:'Frankfurt',credential:'demo',
        network:'ws',security:'tls','q:host':'edge.example.org','q:alpn':'h2,http/1.1','q:unknown':'preserve'};
    await feed({kind:'serverEditor',index:0,fields,edited:true});
    await page.waitForTimeout(240);
    await screenshot('editor-'+width);
    assert(await page.evaluate(()=>['servers','se-body','server-editor'].every(key=>{
        const el=document.getElementById(key);return el.scrollWidth<=el.clientWidth+1;
    })),'Server editor layout overflow');
    await page.fill('#se-address','203.0.113.10');
    await page.fill('#se-port','70000');
    await page.click('#se-save');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'editServer');
    await page.fill('#se-port','8443');
    await page.fill('#se-path','/new');
    await page.fill('#se-sni','tls.example.org');
    await page.fill('#se-fp','chrome');
    await page.click('#se-save');
    const request=await page.evaluate(()=>mock.at(-1));
    assert.equal(request.action,'saveServer');
    assert.deepEqual(JSON.parse(request.value),{...fields,address:'203.0.113.10',port:'8443','q:path':'/new','q:sni':'tls.example.org','q:fp':'chrome'});
    await feed({kind:'serverError',message:'Test retry'});
    await page.selectOption('#se-network','grpc');
    await page.selectOption('#se-security','reality');
    assert(await page.isVisible('#se-pbk') && await page.isVisible('#se-serviceName'));
    await page.click('#se-reset');
    await page.click('#se-reset');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'resetServer');
    await feed({kind:'serverSaved',index:0});
    await page.click('#add-server');
    await page.selectOption('#se-protocol','trojan');
    await page.fill('#se-address','example.org');
    await page.fill('#se-credential','test');
    await page.click('#se-save');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'addServer');
    await feed({kind:'serverSaved',index:-1});
    const outbound={protocol:'vless',tag:'Native',settings:{vnext:[{address:'example.org',port:443,users:[{id:'demo',encryption:'none'}]}]},
        streamSettings:{security:'tls',tlsSettings:{serverName:'example.org',alpn:['h2'],fingerprint:'chrome'},
            network:'ws',wsSettings:{path:'/old',headers:{Host:'example.org','X-Test':'preserve'}}},mux:{enabled:false}};
    await page.click('.edit-server');
    await feed({kind:'serverEditor',index:0,fields:{json:JSON.stringify(outbound)}});
    await page.fill('#se-host','new.example.org');
    await page.fill('#se-sni','new.example.org');
    await page.fill('#se-port','8443');
    await page.click('#se-raw');
    outbound.streamSettings.tlsSettings.serverName=outbound.streamSettings.wsSettings.headers.Host='new.example.org';
    outbound.settings.vnext[0].port=8443;
    assert.deepEqual(JSON.parse(await page.inputValue('#se-json')),outbound);
    await page.click('#se-raw');
    await page.click('#se-save');
    assert.deepEqual(JSON.parse(JSON.parse(await page.evaluate(()=>mock.at(-1).value)).json),outbound);
    await feed({kind:'serverSaved',index:0});
    await page.evaluate(()=>{location.hash='home'});
    await page.click('#quick-server-select');
    assert(await page.isVisible('#server-picker'));
    await page.click('#quick-server-select');
    assert(!await page.isVisible('#server-picker'));
    await page.evaluate(()=>{location.hash='gaming'});
    await page.waitForTimeout(340);
    assert(await page.evaluate(()=>document.querySelector('#home-selectors').parentElement.id==='home'));
    await screenshot('telemetry-'+width);
    await page.click('#g-advanced summary');
    await screenshot('gaming-'+width);
    assert(await page.evaluate(()=>{const e=document.getElementById('gaming');return e.scrollWidth<=e.clientWidth+1;}));
    await page.click('#g-advanced summary');
    await page.click('#btn-find-lowest');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'gameTest');
    await feed({kind:'gameProgress',completed:0,total:2});
    await page.click('#btn-find-lowest');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'gameCancel');
    await feed({kind:'gameEnd',message:'test'});
    await feed({kind:'appUpdate',phase:'available',version:'0.2.1'});
    if(simple) await page.click('#simple-menu-button');
    await page.click(simple?'#mini-update':'#windows-update');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'appUpdate');
    await feed({kind:'appUpdate',phase:'download',version:'0.2.1',bytes:41500000,total:50100000});
    assert(await page.isVisible('#update-progress'));
    await page.waitForTimeout(300);
    await screenshot('progress-'+width);
    for(let n=5;n>=1;n--) {
        await feed({kind:'appUpdate',phase:'countdown',version:'0.2.1',bytes:50100000,total:50100000,seconds:n});
        assert.equal(await page.innerText('#update-progress strong'),'Restart in '+n+'s');
    }
    await page.click('#update-progress button');
    assert.equal(await page.evaluate(()=>mock.at(-1).action),'cancelUpdate');
    await feed({kind:'appUpdate',phase:'available',version:'0.2.1'});
 }
 assert.deepEqual(errors,[]);
 console.log('Offline activity panel, server editor, dashboard, gaming controls and updater OK');
 } finally {await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1;});
