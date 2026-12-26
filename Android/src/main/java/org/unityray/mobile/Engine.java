package org.unityray.mobile;

import android.content.Context;
import android.os.SystemClock;
import java.io.*;
import java.net.*;
import java.util.UUID;
import org.json.*;
import libv2ray.*;
import static java.nio.charset.StandardCharsets.UTF_8;

final class Engine implements AutoCloseable, CoreCallbackHandler {
    static final String CHECK = "https://www.gstatic.com/generate_204";
    private static boolean ready;
    final CoreController core;
    private Process sing;

    private static synchronized void init(Context context) throws Exception {
        if (ready) return;
        go.Seq.setContext(context.getApplicationContext());
        File dir = new File(context.getFilesDir(),"iran");
        dir.mkdirs();
        for(String name : new String[]{"geoip.dat","geosite.dat"}) {
            File target = new File(dir,name);
            if (target.isFile() && target.lastModified() >= context.getPackageManager()
                    .getPackageInfo(context.getPackageName(),0).lastUpdateTime) continue;
            File temp = new File(dir,name+".tmp");
            try (InputStream in=context.getAssets().open("iran/"+name); OutputStream out=new FileOutputStream(temp)) {
                byte[] buf=new byte[65536];
                int n;
                while ((n=in.read(buf))!=-1) out.write(buf,0,n);
            }
            if (!temp.renameTo(target)) throw new IOException();
        }
        Libv2ray.initCoreEnv(dir.getAbsolutePath(),"");
        ready=true;
    }
    Engine(Context context) throws Exception {
        init(context);
        core=Libv2ray.newCoreController(this);
    }
    public long startup(){return 0;}
    public long shutdown(){return 0;}
    public long onEmitStatus(long code,String message){return 0;}

    static int freePort() throws IOException {
        try(ServerSocket port = new ServerSocket(0,1,InetAddress.getByName("127.0.0.1"))) {
            return port.getLocalPort();
        }
    }

    // Authenticate the private hop so other Android apps cannot bypass routing via this port.
    JSONObject prepare(Context ctx, JSONObject spec) throws Exception {
        JSONObject config=spec.getJSONObject("config");
        if(!spec.isNull("sing")) {
            int port=freePort();
            String pass=UUID.randomUUID().toString();
            JSONObject auth=new JSONObject().put("username","local").put("password",pass);
            JSONObject inbound=new JSONObject().put("type","socks").put("listen","127.0.0.1")
                .put("listen_port",port).put("users",new JSONArray().put(auth));
            JSONObject data=new JSONObject().put("log",new JSONObject().put("disabled",true))
                .put("inbounds",new JSONArray().put(inbound))
                .put("outbounds",new JSONArray().put(spec.getJSONObject("sing")));
            config.getJSONArray("outbounds").getJSONObject(0).getJSONObject("settings")
                .put("port",port).put("user","local").put("pass",pass);
            String exe=ctx.getApplicationInfo().nativeLibraryDir+"/libsingbox.so";
            sing=new ProcessBuilder(exe,"run","-c","stdin").directory(ctx.getCacheDir())
                .redirectErrorStream(true).redirectOutput(new File("/dev/null")).start();
            try(OutputStream stream=sing.getOutputStream()) {stream.write(data.toString().getBytes(UTF_8));}
            long until=SystemClock.elapsedRealtime()+5000;
            while(true) {
                if(!sing.isAlive()||SystemClock.elapsedRealtime()>until) throw new IOException("sing-box");
                try(Socket socket=new Socket()) {
                    socket.connect(new InetSocketAddress("127.0.0.1",port),100);
                    break;
                } catch(IOException retry) {Thread.sleep(40);}
            }
        }
        return config;
    }
    boolean healthy() {return core.getIsRunning()&&(sing==null||sing.isAlive());}
    public void close(){
        try {core.stopLoop();} catch(Exception ignored) {}
        if(sing!=null) sing.destroyForcibly();
    }
}
