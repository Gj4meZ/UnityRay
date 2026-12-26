package org.unityray.mobile;

import android.net.InetAddresses;
import android.os.SystemClock;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.function.BooleanSupplier;
import javax.net.ssl.HttpsURLConnection;

/** Keep direct and tunnel probes separate. Never retry a failed proxy request directly. */
final class Reachability {
    private static final String[] SERVICES={
        "https://api.ipify.org/", "https://checkip.amazonaws.com/"
    };
    final String address;
    final long latency;
    final String error;

    private Reachability(String address,long latency,String error){
        this.address=address;
        this.latency=latency;
        this.error=error;
    }
    static Reachability check(Proxy route,boolean lookup,BooleanSupplier cancelled) {
        String error="No HTTPS response";
        for(int i=lookup?0:SERVICES.length;i<=SERVICES.length;i++){
            if(cancelled.getAsBoolean())break;
            boolean ip=i<SERVICES.length;
            HttpsURLConnection connection=null;
            long start=SystemClock.elapsedRealtime();
            try {
                URL endpoint=new URL(ip?SERVICES[i]:Engine.CHECK);
                connection=(HttpsURLConnection)endpoint.openConnection(route);
                connection.setInstanceFollowRedirects(false);
                connection.setUseCaches(false);
                connection.setConnectTimeout(4000);
                connection.setReadTimeout(4000);
                connection.setRequestProperty("Connection","close");
                connection.setRequestProperty("Cache-Control","no-cache");
                int code=connection.getResponseCode();
                if(!ip&&code==204)return new Reachability("",SystemClock.elapsedRealtime()-start,"");
                if(!ip||code!=200)continue;
                String value;
                try(InputStream input=connection.getInputStream()){
                    byte[] bytes=new byte[64];
                    int n=0,count;
                    while(n<bytes.length&&(count=input.read(bytes,n,bytes.length-n))>0)n+=count;
                    if(n==bytes.length)continue;
                    value=new String(bytes,0,n,StandardCharsets.US_ASCII).trim();
                }
                if(InetAddresses.isNumericAddress(value)){
                    InetAddress addr=InetAddresses.parseNumericAddress(value);
                    if(!addr.isAnyLocalAddress()&&!addr.isLoopbackAddress()&&!addr.isSiteLocalAddress()&&
                        !addr.isLinkLocalAddress()&&!addr.isMulticastAddress())
                        return new Reachability(value,SystemClock.elapsedRealtime()-start,"");
                }
            } catch(UnknownHostException e) {error="DNS lookup failed";}
              catch(SocketTimeoutException e) {error="Connection timed out";}
              catch(javax.net.ssl.SSLException e) {error="TLS handshake failed";}
              catch(IOException e) {error="Network request failed";}
            finally {if(connection!=null)connection.disconnect();}
            if(route==Proxy.NO_PROXY&&i==SERVICES.length-1)break;
        }
        return new Reachability("",-1,error);
    }
}
