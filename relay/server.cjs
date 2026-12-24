'use strict';
// A single tenant per UDP listener. Use a distinct random 32-byte key per user.
// No unauthenticated responses, DNS resolution or general-purpose forwarding.
const udp = require('node:dgram');
const crypto = require('node:crypto');
const net = require('node:net');
const {performance} = require('node:perf_hooks');

function ipOf(buf, type) {
    if(type===1) return Array.from(buf).join('.');
    if(type===4) return Array.from({length:8},(_,i)=>buf.readUInt16BE(i*2).toString(16)).join(':');
    return '';
}
function makeList(cidrs) {
    const list=new net.BlockList();
    for(const entry of cidrs) {
        const [ip,bits]=entry.split('/'), family=net.isIP(ip);
        if(!family || !/^\d+$/.test(bits) || Number(bits)<1) throw Error('Use explicit game CIDRs');
        list.addSubnet(ip,Number(bits),family===4?'ipv4':'ipv6');
    }
    return list;
}
function createRelay({key,networks=[],ports=[],bind='0.0.0.0',port=42830,fixture=false}) {
    const secret=Buffer.from(key,'base64');
    if(secret.length!==32 || (fixture && bind!=='127.0.0.1')) throw Error('Invalid relay configuration');
    const allowed=makeList(networks);
    const reserved=makeList(['0.0.0.0/8','10.0.0.0/8','100.64.0.0/10','127.0.0.0/8','169.254.0.0/16',
        '172.16.0.0/12','192.168.0.0/16','224.0.0.0/3','::/96','::ffff:0:0/96','fc00::/7','fe80::/10','ff00::/8']);
    const ranges=ports.map(range=>{
        const [start,end=start]=String(range).split('-').map(Number);
        if(!(start>0 && start<=end && end<=65535)) throw Error('Invalid game port');
        return [start,end];
    });
    const server=udp.createSocket(net.isIP(bind)===6?'udp6':'udp4');
    const sessions=new Map(), probes=new Map();
    const clock=()=>Math.floor(Date.now()/1000);
    function seal(type,session,seq,payload) {
        const nonce=crypto.randomBytes(12);
        const cipher=crypto.createCipheriv('aes-256-gcm',secret,nonce);
        const header=Buffer.alloc(17);
        header[0]=type;
        header.writeInt32LE(clock(),1);
        session.copy(header,5);
        header.writeUInt32LE(seq,13);
        const body=Buffer.concat([cipher.update(header),cipher.update(payload),cipher.final()]);
        return Buffer.concat([nonce,cipher.getAuthTag(),body]);
    }
    function open(bytes) {
        const decipher=crypto.createDecipheriv('aes-256-gcm',secret,bytes.subarray(0,12));
        decipher.setAuthTag(bytes.subarray(12,28));
        return Buffer.concat([decipher.update(bytes.subarray(28)),decipher.final()]);
    }
    function send(data,peer) {
        server.send(data,peer.port,peer.address,()=>{});
    }
    function discard(s) {
        sessions.delete(s.id);
        try {s.socket.close();} catch {}
    }
    function forward(data,peer,now) {
        const type=data[0], session=data.subarray(5,13), seq=data.readUInt32LE(13), body=data.subarray(17);
        if(type===1 && body.length<=1500) {
            const id=session.toString('hex')+':'+seq;
            if(probes.has(id) || probes.size>=32768) return;
            probes.set(id,now);
            send(seal(2,session,seq,body),peer);
            return;
        }
        if(type<3 || type>6 || !seq || body.length<10 || body[0] || body[1] || body[2]) return;
        const offset=body[3]===1?10:body[3]===4?22:0;
        if(!offset || body.length<offset) return;
        const target=ipOf(body.subarray(4,offset-2),body[3]);
        const targetPort=body.readUInt16BE(offset-2);
        const id=session.toString('hex')+'/'+target+'/'+targetPort;
        let s=sessions.get(id);
        if(!s) {
            const family=body[3]===1?'ipv4':'ipv6';
            if(sessions.size>=512 || (!fixture && reserved.check(target,family)) || !allowed.check(target,family) ||
                !ranges.some(([a,b])=>targetPort>=a && targetPort<=b)) return;
            const socket=udp.createSocket(body[3]===1?'udp4':'udp6');
            const header=Buffer.from(body.subarray(0,offset));
            s={id,socket,ready:false,queue:[],high:0,seen:new Map(),legs:[],out:0,mode:0,last:now};
            sessions.set(id,s);
            socket.on('error',()=>discard(s));
            socket.on('message',packet=>{
                if(packet.length>2048 || performance.now()-s.last>30000) return;
                const bytes=seal(7,session,++s.out,Buffer.concat([header,packet]));
                for(const [i,leg] of s.legs.entries()) {
                    if(leg && (s.mode===2 || s.mode===i) && performance.now()-leg.at<30000) send(bytes,leg.peer);
                }
            });
            socket.connect(targetPort,target,()=>{
                s.ready=true;
                for(const packet of s.queue) socket.send(packet,()=>{});
                s.queue.length=0;
            });
        }
        const index=(type-3)%2;
        if(seq+256<=s.high) return;
        const bits=s.seen.get(seq)||0;
        if(bits & (1<<index)) return;
        s.seen.set(seq,bits|(1<<index));
        if(!s.legs[index] || s.legs[index].seq<seq) s.legs[index]={peer,at:now,seq};
        if(bits) return;
        if(seq>s.high) {
            s.high=seq;
            s.mode=type<5?2:index;
            if(s.seen.size>512) for(const n of s.seen.keys()) if(n+256<=seq) s.seen.delete(n);
        }
        s.last=now;
        if(s.ready) s.socket.send(body.subarray(offset),()=>{});
        else if(s.queue.length<32) s.queue.push(body.subarray(offset));
    }
    let second=0,used=0;
    server.on('message',(bytes,peer)=>{
        if(bytes.length<45 || bytes.length>2100) return;
        if(second!==clock()) {second=clock();used=0;}
        if(++used>4000) return;
        let data;
        try {data=open(bytes);} catch {return;}
        if(Math.abs(clock()-data.readInt32LE(1))>30) return;
        forward(data,peer,performance.now());
    });
    const timer=setInterval(()=>{
        const now=performance.now();
        for(const [id,t] of probes) if(now-t>65000) probes.delete(id);
        for(const s of sessions.values()) if(now-s.last>120000) discard(s);
    },5000);
    server.on('close',()=>{clearInterval(timer);for(const s of sessions.values()) discard(s);});
    server.bind(port,bind);
    return server;
}
module.exports={createRelay};
if(require.main===module) {
    const config=JSON.parse(require('node:fs').readFileSync(process.argv[2],'utf8'));
    if('fixture' in config) throw Error('Test-only option');
    const server=createRelay(config);
    server.on('listening',()=>console.log('UnityRay UDP relay listening on port '+server.address().port));
}
