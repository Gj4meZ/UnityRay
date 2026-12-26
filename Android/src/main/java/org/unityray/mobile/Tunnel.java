package org.unityray.mobile;

import android.app.*;
import android.content.*;
import android.net.*;
import android.os.*;
import java.net.*;
import java.net.Proxy;
import java.util.*;
import java.util.concurrent.*;
import org.json.*;

public final class Tunnel extends VpnService {
    static final String STOP="org.unityray.mobile.STOP";
    static final String START="org.unityray.mobile.START";
    static volatile JSONObject pending;
    static volatile String snapshot="{\"phase\":\"off\"}";
    static final ScheduledExecutorService worker=Executors.newSingleThreadScheduledExecutor();
    private static final ExecutorService checks=Executors.newFixedThreadPool(2);
    private static Tunnel active;
    private volatile Engine engine;
    private ParcelFileDescriptor device;
    private ScheduledFuture<?> timer;
    private long start,lastCheck;
    private final long[] totals=new long[4];
    private final Map<String,Long> recent=new ConcurrentHashMap<>();
    private volatile long delay;
    private volatile String ip;
    private String problem="";
    private boolean checking;
    private long lastIpCheck;
    private JSONObject spec;

    @Override public int onStartCommand(Intent intent,int flags,int id) {
        String action=intent==null?null:intent.getAction();
        if(STOP.equals(action)) {
            worker.execute(()->finish(id,""));
            return START_NOT_STICKY;
        }
        boolean manual=START.equals(action);
        JSONObject next=manual?pending:null;
        if(manual) pending=null;
        getSystemService(NotificationManager.class).createNotificationChannel(
            new NotificationChannel("connection","Connection",NotificationManager.IMPORTANCE_LOW));
        PendingIntent open=PendingIntent.getActivity(this,0,new Intent(this,MainActivity.class),PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop=PendingIntent.getService(this,1,new Intent(this,Tunnel.class).setAction(STOP),PendingIntent.FLAG_IMMUTABLE);
        startForeground(42,new Notification.Builder(this,"connection").setSmallIcon(android.R.drawable.ic_lock_lock)
            .setContentTitle("UnityRay").setContentText(next==null||next.optBoolean("vpn")?"VPN and local proxy":"Local proxy")
            .setContentIntent(open).setOngoing(true).addAction(new Notification.Action.Builder(null,"Disconnect",stop).build()).build());
        worker.execute(()->{
            if(manual&&next!=null){
                if(isAlwaysOn()&&!next.optBoolean("vpn")) {
                    finish(id,"Turn off Always-on VPN before switching to local proxy only");
                } else start(next,id);
                return;
            }
            if(!isAlwaysOn()){finish(id,"");return;}
            try {
                JSONObject saved=new JSONObject(new Vault(this).read()).getJSONObject("startup");
                if(!saved.getBoolean("vpn"))throw new IllegalStateException();
                start(saved,id);
            } catch(Exception e){finish(id,"Select a server and save VPN routing before using Always-on");}
        });
        return isAlwaysOn()?START_STICKY:START_NOT_STICKY;
    }

    private void start(JSONObject next,int id) {
        release();
        spec=next;
        snapshot="{\"phase\":\"starting\"}";
        String error="Could not load the network core";
        try {
            engine=new Engine(this);
            error="Check the sing-box profile and transport";
            JSONObject config=engine.prepare(this,spec);
            int fd=0;
            if(spec.getBoolean("vpn")) {
                error="Check VPN permission, DNS and selected apps";
                int mtu=spec.getInt("mtu");
                if(spec.optBoolean("adapt")) {
                    ConnectivityManager manager=getSystemService(ConnectivityManager.class);
                    LinkProperties link=manager.getLinkProperties(manager.getActiveNetwork());
                    if(link!=null&&link.getMtu()>0)mtu=Math.min(mtu,Math.max(1280,link.getMtu()-100));
                    config.getJSONArray("inbounds").getJSONObject(1).getJSONObject("settings").put("mtu",mtu);
                }
                Builder builder=new Builder().setSession("UnityRay").setMtu(mtu)
                    .addAddress("172.28.0.1",30).addAddress("fdfe:dcba:9876::1",126)
                    .addRoute("0.0.0.0",0).addRoute("::",0).addDnsServer(spec.getString("dns"))
                    .setMetered(false).setBlocking(false);
                JSONArray apps=spec.getJSONArray("apps");
                String policy=spec.getString("policy");
                if("proxy".equals(spec.optString("mode"))&&"all".equals(policy)){
                    // Advertise the proxy to apps that honor it. VPN routes also cover
                    // other protocols and clients that ignore the HTTP proxy hint.
                    builder.setHttpProxy(ProxyInfo.buildDirectProxy("127.0.0.1",spec.getInt("port")));
                }
                boolean only="only".equals(policy);
                if(!only) builder.addDisallowedApplication(getPackageName());
                if(!"all".equals(policy)) {
                    if(only&&apps.length()==0) throw new IllegalArgumentException();
                    for(int i=0;i<apps.length();i++) {
                        String pkg=apps.getString(i);
                        if(pkg.equals(getPackageName())) throw new IllegalArgumentException();
                        if(only) builder.addAllowedApplication(pkg);
                        else builder.addDisallowedApplication(pkg);
                    }
                }
                device=builder.establish();
                if(device==null) throw new IllegalStateException();
                fd=device.getFd();
                engine.core.registerProcessFinder(this::owner);
            }
            error="Core rejected settings. Check profile, port and routing rules";
            engine.core.startLoop(config.toString(),fd);
            Arrays.fill(totals,0);
            start=SystemClock.elapsedRealtime();
            lastCheck=start;
            delay=-1;
            ip=problem="";
            lastIpCheck=0;
            active=this;
            timer=worker.scheduleWithFixedDelay(()->tick(id),0,1,TimeUnit.SECONDS);
            check(true);
        } catch(Exception e) {
            android.util.Log.w("UnityRay","Start failed: "+error+" ("+e.getClass().getSimpleName()+")");
            finish(id,error);
        }
    }
    private long owner(String net,String src,long sport,String dst,long dport) {
        try {
            int uid=getSystemService(ConnectivityManager.class).getConnectionOwnerUid(net.startsWith("tcp")?6:17,
                new InetSocketAddress(src,(int)sport),new InetSocketAddress(dst,(int)dport));
            if(uid>=0) {
                String[] packages=getPackageManager().getPackagesForUid(uid);
                // A shared UID cannot be attributed to a single package reliably.
                if(packages!=null&&packages.length==1) recent.put(packages[0],SystemClock.elapsedRealtime());
            }
            return uid;
        } catch(Exception ignored){return -1;}
    }
    static void retry(){
        worker.execute(()->{ if(active!=null)active.check(true); });
    }
    private void check(boolean refresh) {
        if(checking||engine==null)return;
        checking=true;
        lastCheck=SystemClock.elapsedRealtime();
        boolean lookup=spec.optBoolean("showIp",true)&&(refresh||ip.isEmpty()||lastCheck-lastIpCheck>=120000);
        if(lookup)lastIpCheck=lastCheck;
        if(refresh){delay=-1;ip=problem="";}
        Engine current=engine;
        int port=spec.optInt("port");
        String resolver=spec.optBoolean("checkDns")?spec.optString("dns"):"";
        Proxy proxy=new Proxy(Proxy.Type.HTTP,new InetSocketAddress("127.0.0.1",port));
        checks.execute(()->{
            Reachability result=Reachability.check(proxy,lookup,()->current!=engine);
            if(current!=engine)return;
            boolean dnsFailed=result.latency>=0&&!resolver.isEmpty()&&!GameProbe.resolves(port,resolver);
            worker.execute(()->{
                if(current!=engine)return;
                checking=false;
                lastCheck=SystemClock.elapsedRealtime();
                delay=result.latency;
                problem=dnsFailed?"DNS failed. Try Original in Settings → DNS transport":result.error;
                if(lookup||delay<0)ip=result.address;
                android.util.Log.i("UnityRay","Proxy check: "+(delay<0?problem:ip.isEmpty()?"HTTPS OK":"HTTPS and IP OK")+
                    (resolver.isEmpty()||delay<0?"":dnsFailed?", DNS failed":", DNS OK"));
            });
        });
    }
    private void tick(int id) {
        try {
            if(!engine.healthy()) throw new IllegalStateException();
            long[] rates=new long[4];
            for(String row:engine.core.queryAllOutboundTrafficStats().split(";")) {
                String[] parts=row.split(",");
                if(parts.length!=3||"block".equals(parts[0])) continue;
                int i=("direct".equals(parts[0])?0:2)+("uplink".equals(parts[1])?1:0);
                rates[i]+=Long.parseLong(parts[2]);
                totals[i]+=Long.parseLong(parts[2]);
            }
            long now=SystemClock.elapsedRealtime(),elapsed=(now-start)/1000;
            recent.entrySet().removeIf(e->now-e.getValue()>90000);
            snapshot=new JSONObject().put("phase","on").put("elapsed",elapsed).put("ip",ip).put("ping",delay)
                .put("checking",checking).put("problem",problem)
                .put("rates",new JSONArray(rates)).put("totals",new JSONArray(totals))
                .put("recent",new JSONArray(recent.keySet())).toString();
            if(now-lastCheck>=(!problem.isEmpty()?12000:spec.optBoolean("monitor")?20000:120000))check(false);
        } catch(Exception e){finish(id,"Network core stopped");}
    }
    private void release() {
        if(active==this)active=null;
        checking=false;
        if(timer!=null) timer.cancel(false);
        if(engine!=null) {
            engine.core.registerProcessFinder(null);
            engine.close();
            engine=null;
        }
        if(device!=null) {
            try {device.close();}catch(Exception ignored){}
            device=null;
        }
        recent.clear();
        spec=null;
    }
    private void finish(int id,String message) {
        release();
        snapshot="{\"phase\":\"off\",\"error\":"+JSONObject.quote(message)+"}";
        if(stopSelfResult(id)) stopForeground(STOP_FOREGROUND_REMOVE);
    }
    @Override public void onRevoke(){worker.execute(()->finish(-1,"VPN permission revoked"));}
    @Override public void onDestroy(){worker.execute(this::release);super.onDestroy();}
}
