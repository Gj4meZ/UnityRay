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
 console.log('Offline dashboard, gaming controls and updater OK');
 } finally {await browser.close();}
})().catch(err=>{console.error(err);process.exitCode=1;});
