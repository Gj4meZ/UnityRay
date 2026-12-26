package org.unityray.mobile;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.*;
import android.graphics.Color;
import android.net.*;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.webkit.*;
import java.io.*;
import java.net.*;
import java.net.Proxy;
import java.util.*;
import java.util.concurrent.*;
import javax.net.ssl.HttpsURLConnection;
import org.json.*;
import static java.nio.charset.StandardCharsets.UTF_8;

public final class MainActivity extends Activity {
    private static final String HOME="https://unityray.invalid/";
    private final ExecutorService storage=Executors.newSingleThreadExecutor();
    private final ExecutorService io=Executors.newFixedThreadPool(4);
    private WebView web;
    private Vault vault;
    private JSONObject waiting;
    private boolean readable;

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        vault=new Vault(this);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        web=new WebView(this);
        web.setBackgroundColor(Color.rgb(13,19,33));
        android.widget.FrameLayout frame=new android.widget.FrameLayout(this);
        frame.setBackgroundColor(Color.rgb(13,19,33));
        frame.addView(web);
        frame.setOnApplyWindowInsetsListener((v,w)->{
            if(Build.VERSION.SDK_INT>=30) {
                android.graphics.Insets b=w.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.ime()|WindowInsets.Type.displayCutout());
                v.setPadding(b.left,b.top,b.right,b.bottom);
                return WindowInsets.CONSUMED;
            }
            return w;
        });
        if(Build.VERSION.SDK_INT>=30) getWindow().setDecorFitsSystemWindows(false);
        WebSettings settings=web.getSettings();
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setBlockNetworkLoads(true);
        // The local UI needs JavaScript. Network, file and content loads are disabled.
        settings.setJavaScriptEnabled(true);
        if(Build.VERSION.SDK_INT>=33) getOnBackInvokedDispatcher().registerOnBackInvokedCallback(
            android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT,this::back);
        web.setWebViewClient(new WebViewClient(){
            @Override public boolean shouldOverrideUrlLoading(WebView view,WebResourceRequest req){return true;}
            @Override public WebResourceResponse shouldInterceptRequest(WebView view,WebResourceRequest req) {
                String url=req.getUrl().toString();
                if(!url.startsWith(HOME)) return null;
                String path=url.substring(HOME.length());
                if(!path.matches("(flags/)?[a-zA-Z0-9_-]+\\.(html|css|js|woff2|png|svg)"))return null;
                String type=switch(path.substring(path.lastIndexOf('.')+1)) {
                    case "js"->"application/javascript"; case "css"->"text/css";
                    case "woff2"->"font/woff2"; case "svg"->"image/svg+xml";
                    case "png"->"image/png";default->"text/html";
                };
                try {return new WebResourceResponse(type,"UTF-8",getAssets().open(path));}
                catch(IOException e){return null;}
            }
        });
        web.addJavascriptInterface(new Bridge(),"Mobile");
        setContentView(frame);
        web.loadUrl(HOME+"index.html");
    }
    // Android 10–12 deliver the legacy callback. API 33+ uses the dispatcher above.
    @Override public boolean onKeyUp(int keyCode,KeyEvent event){
        if(Build.VERSION.SDK_INT<33&&keyCode==KeyEvent.KEYCODE_BACK&&!event.isCanceled()){
            back();
            return true;
        }
        return super.onKeyUp(keyCode,event);
    }
    private void back(){
        web.evaluateJavascript("window.backPage && backPage()",handled->{
            if(!"true".equals(handled))moveTaskToBack(true);
        });
    }
    private void event(String key,String value){
        runOnUiThread(()->{
            if(!isDestroyed()) web.evaluateJavascript("receive("+JSONObject.quote(key)+","+JSONObject.quote(value)+")",null);
        });
    }
    private void connect(JSONObject spec){
        if(spec.optBoolean("vpn")) {
            Intent permission=VpnService.prepare(this);
            if(permission!=null) {
                waiting=spec;
                startActivityForResult(permission,20);
                return;
            }
        }
        try {
            Tunnel.pending=spec;
            Tunnel.snapshot="{\"phase\":\"starting\"}";
            startForegroundService(new Intent(this,Tunnel.class).setAction(Tunnel.START));
            if(Build.VERSION.SDK_INT>=33&&checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED&&
                    !getPreferences(0).getBoolean("asked",false)){
                getPreferences(0).edit().putBoolean("asked",true).apply();
                requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},21);
            }
        } catch(Exception e) {
            Tunnel.pending=null;
            Tunnel.snapshot="{\"phase\":\"off\",\"error\":\"Unable to start service\"}";
        }
    }
    @Override protected void onActivityResult(int request,int result,Intent data) {
        if(request!=20)return;
        JSONObject spec=waiting;
        waiting=null;
        if(result==RESULT_OK&&spec!=null) connect(spec);
        else {
            if(Tunnel.snapshot.contains("\"phase\":\"on\"")) startService(new Intent(this,Tunnel.class).setAction(Tunnel.STOP));
            event("error","VPN permission was not granted");
        }
    }
    static JSONObject fetch(String url,Proxy proxy) throws Exception {
        URL target=new URL(url);
        for(int i=0;i<5;i++){
            if(!target.getProtocol().equals("https")||target.getUserInfo()!=null)throw new IOException();
            HttpsURLConnection c=(HttpsURLConnection)target.openConnection(proxy);
            c.setConnectTimeout(7000);
            c.setReadTimeout(9000);
            c.setInstanceFollowRedirects(false);
            c.setRequestProperty("User-Agent","UnityRay/0.1.2 Android");
            try {
                int status=c.getResponseCode();
                if(status>=300&&status<400) {target=new URL(target,c.getHeaderField("Location"));continue;}
                if(status!=200)throw new IOException();
                try(InputStream input=c.getInputStream(); ByteArrayOutputStream bytes=new ByteArrayOutputStream()){
                    byte[] buf=new byte[8192]; int n;
                    while((n=input.read(buf))!=-1) {
                        if(bytes.size()+n>4*1024*1024)throw new IOException();
                        bytes.write(buf,0,n);
                    }
                    return new JSONObject().put("body",bytes.toString("UTF-8")).put("usage",c.getHeaderField("Subscription-Userinfo"));
                }
            } finally { c.disconnect(); }
        }
        throw new IOException();
    }
    private JSONArray apps() throws Exception {
        PackageManager pm=getPackageManager();
        Intent launcher=new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER);
        TreeMap<String,String> names=new TreeMap<>();
        for(ResolveInfo r:pm.queryIntentActivities(launcher,0)) {
            String pkg=r.activityInfo.packageName;
            if(!pkg.equals(getPackageName())) names.put(pkg,r.loadLabel(pm).toString());
        }
        JSONArray list=new JSONArray();
        for(Map.Entry<String,String> item:names.entrySet())list.put(new JSONObject().put("pkg",item.getKey()).put("name",item.getValue()));
        return list;
    }
    final class Bridge {
        @JavascriptInterface public String status(){return Tunnel.snapshot;}
        @JavascriptInterface public void post(String action,String data){
            switch(action) {
                case "retry" -> Tunnel.retry();
                case "directIp" -> io.execute(()->{
                    Reachability result=Reachability.check(Proxy.NO_PROXY,true,
                        ()->!Tunnel.snapshot.startsWith("{\"phase\":\"off\"")||isDestroyed());
                    if(isDestroyed())return;
                    android.util.Log.i("UnityRay","Direct IP: "+(result.address.isEmpty()?"unavailable":"OK"));
                    event("directIp",data+","+result.address);
                });
                case "load" -> storage.execute(()->{
                    try {
                        String value=vault.read();
                        readable=true;
                        event("load",value);
                    } catch(Exception e){event("fatal","Cannot decrypt profiles. Storage is locked to prevent data loss.");}
                });
                case "save" -> storage.execute(()->{
                    try {if(readable)vault.save(data);}catch(Exception e){event("error","Could not save profiles");}
                });
                case "apps" -> io.execute(()->{
                    try {event("apps",apps().toString());}catch(Exception e){event("error","Cannot list applications");}
                });
                case "fetch" -> io.execute(()->{
                    try {event("feed",fetch(data,Proxy.NO_PROXY).toString());}catch(Exception e){event("error","Subscription unavailable. Check the HTTPS link and network.");}
                });
                case "connect" -> runOnUiThread(()->{
                    try {connect(new JSONObject(data));}catch(Exception e){event("error","Could not request a connection");}
                });
                case "stop" -> runOnUiThread(()->startService(new Intent(MainActivity.this,Tunnel.class).setAction(Tunnel.STOP)));
                case "probe" -> io.execute(()->{
                    String token="";
                    String delay="-1";
                    try(Engine instance=new Engine(MainActivity.this)){
                        JSONObject request=new JSONObject(data);
                        token=request.getString("token");
                        JSONObject config=instance.prepare(MainActivity.this,request);
                        delay=request.optBoolean("udp")?GameProbe.run(instance,config):
                            String.valueOf(libv2ray.Libv2ray.measureOutboundDelay(config.toString(),Engine.CHECK));
                    } catch(Exception ignored){}
                    event("delay",token+","+delay);
                });
                case "settings","whoer","releases" -> runOnUiThread(()->{
                    Intent intent=action.equals("settings")?new Intent(Settings.ACTION_VPN_SETTINGS):
                        new Intent(Intent.ACTION_VIEW,Uri.parse(action.equals("whoer")?"https://whoer.net/":"https://github.com/Gj4meZ/UnityRay/releases"));
                    try {startActivity(intent);}catch(Exception e){event("error","No application available");}
                });
            }
        }
    }
    @Override protected void onDestroy(){
        storage.shutdown();
        io.shutdownNow();
        web.removeJavascriptInterface("Mobile");
        web.destroy();
        super.onDestroy();
    }
}
