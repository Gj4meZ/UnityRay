// Loopback-only VLESS fixture. Never dials a destination.
// In the Android emulator import vless://c64364aa-33a5-4281-b32a-59f318a7cd12@10.0.2.2:19182
const net=require('node:net');
const server=net.createServer(socket=>{
    socket.on('error',()=>{});
    socket.setTimeout(10000,()=>socket.destroy());
    let data=Buffer.alloc(0),command=0,address;
    socket.on('data',d=>{
        data=Buffer.concat([data,d]);
        if(data.length>65536)return socket.destroy();
        if(!command){
            if(data.length<19)return;
            if(data.slice(1,17).toString('hex')!=='c64364aa33a54281b32a59f318a7cd12')return socket.destroy();
            if(data[18]===1){
                if(data.includes('UnityTest'))socket.end(Buffer.concat([Buffer.from([0,0]),Buffer.from('vless-ok\n')]));
                return;
            }
            if(data[18]===2&&(data.length<26||data[21]!==1))return;
            command=data[18];
            if(command!==2&&command!==3)return socket.destroy();
            socket.write(Buffer.from([0,0]));
            data=data.subarray(command===3?19:26);
        }
        while(data.length>=2) {
            // XUDP carries an extra mux header before each length-prefixed datagram.
            const offset=command===3?data.readUInt16BE(0)+2:0;
            if(data.length<offset+2)return;
            if(offset&&(offset<6||!(data[5]&1)))return socket.end();
            const end=offset+2+data.readUInt16BE(offset);
            if(data.length<end)return;
            const reply=Buffer.from(data.subarray(offset,end));
            if(reply.length>=14&&reply.subarray(14,22).toString()==='\x07example')reply[4]|=128;
            if(offset) {
                if(offset>=14)address=data.subarray(6,14);
                if(!address)return socket.destroy();
                const header=Buffer.from([0,12,data[2],data[3],2,1]);
                socket.write(Buffer.concat([header,address,reply]));
            } else socket.write(reply);
            data=data.subarray(end);
        }
    });
});
server.listen(Number(process.argv[2]||19182),'127.0.0.1');
setTimeout(()=>server.close(),300000);
