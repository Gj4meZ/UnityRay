'use strict';
const udp=require('node:dgram'),crypto=require('node:crypto'),assert=require('node:assert/strict');
const echo=udp.createSocket('udp4');
const {createRelay}=require('../relay/server.cjs');
const received=[],ports=new Set();
echo.on('message',(data,peer)=>{
    received.push(data.toString('ascii'));
    ports.add(peer.port);
    echo.send(data,peer.port,peer.address);
});
echo.bind(0,'127.0.0.1',()=>{
    const port=echo.address().port,key=crypto.randomBytes(32).toString('base64');
    const relay=createRelay({fixture:true,networks:['127.0.0.1/32'],ports:[port],key,bind:'127.0.0.1',port:0});
    relay.on('listening',()=>{
        const cores=require('node:fs').existsSync('dist/UnityRay/cores')?'dist/UnityRay/cores':'dist/UnityRay-0.2.0/cores';
        const child=require('node:child_process').spawn('.build/Offline.exe',[cores,String(relay.address().port),key,String(port)],
            {stdio:'inherit',windowsHide:true,timeout:25000});
        child.on('exit',code=>{
            relay.close();echo.close();
            assert.equal(code,0);
            assert.deepEqual(received,[1,2,3,4,5].map(n=>'loopback-'+n));
            assert.equal(ports.size,1);
            console.log('OK stable game endpoint across route changes, no duplicated deliveries');
        });
    });
});
