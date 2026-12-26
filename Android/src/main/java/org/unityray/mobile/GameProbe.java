package org.unityray.mobile;

import android.os.SystemClock;
import java.net.*;
import java.io.*;
import java.util.concurrent.ThreadLocalRandom;
import org.json.*;

// RFC 1928 UDP association, measuring replies to a small DNS query through the outbound.
final class GameProbe {
    static String run(Engine engine,JSONObject config) throws Exception {
        int port=Engine.freePort();
        JSONObject inbound=new JSONObject().put("listen","127.0.0.1").put("port",port).put("protocol","socks")
            .put("settings",new JSONObject().put("udp",true).put("ip","127.0.0.1"));
        config.put("inbounds",new JSONArray().put(inbound));
        engine.core.startLoop(config.toString(),0);
        return measure(port,"1.1.1.1",5,false);
    }
    // Exercise the same DNS outbound as the VPN, without depending on Android's own DNS cache.
    static boolean resolves(int port,String resolver){
        try{return !measure(port,resolver,1,true).equals("-1");}
        catch(Exception ignored){return false;}
    }
    private static String measure(int port,String resolver,int attempts,boolean requireAnswer) throws Exception {
        InetAddress loop=InetAddress.getByName("127.0.0.1");
        try(Socket control=new Socket(loop,port); DatagramSocket socket=new DatagramSocket(0,loop)) {
            control.setSoTimeout(2000);
            DataInputStream input=new DataInputStream(control.getInputStream());
            OutputStream output=control.getOutputStream();
            output.write(new byte[]{5,1,0});
            if(input.readUnsignedShort()!=0x0500) throw new IOException();
            output.write(new byte[]{5,3,0,1,0,0,0,0,0,0});
            if(input.readInt()!=0x05000001) throw new IOException();
            input.readInt();
            int relay=input.readUnsignedShort();
            socket.connect(loop,relay);
            socket.setSoTimeout(requireAnswer?6500:1800);
            int count=0,previous=0,jitter=0,total=0;
            byte[] query={0,0,0,1,1,1,1,1,0,53,0,0,1,0,0,1,0,0,0,0,0,0,7,'e','x','a','m','p','l','e',3,'c','o','m',0,0,1,0,1};
            System.arraycopy(android.net.InetAddresses.parseNumericAddress(resolver).getAddress(),0,query,4,4);
            for(int n=0;n<attempts;n++) {
                int tx=ThreadLocalRandom.current().nextInt(65536);
                query[10]=(byte)(tx>>8);query[11]=(byte)tx;
                long start=SystemClock.elapsedRealtime();
                socket.send(new DatagramPacket(query,query.length));
                DatagramPacket answer=new DatagramPacket(new byte[1500],1500);
                try {socket.receive(answer);} catch(SocketTimeoutException timeout){continue;}
                byte[] data=answer.getData();
                if(answer.getLength()<22||data[10]!=query[10]||data[11]!=query[11]||(data[12]&128)==0)continue;
                if(requireAnswer&&((data[13]&15)!=0||(data[16]==0&&data[17]==0)))continue;
                int ms=(int)(SystemClock.elapsedRealtime()-start);
                if(count>0) jitter+=Math.abs(previous-ms);
                previous=ms;total+=ms;count++;
            }
            return count==0?"-1":(total/count)+","+((attempts-count)*100/attempts)+","+(jitter/Math.max(1,count-1));
        }
    }
}
