using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

static class ProxyGuard {
    const string KeyPath=@"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    const string Owner="UnityEdgeProxySession";
    const string Endpoint="127.0.0.1:10808";

    [DllImport("wininet.dll")]
    static extern bool InternetSetOption(IntPtr handle,int option,IntPtr buffer,int length);

    public static void Change(Action<RegistryKey> update) {
        using(var mutex=new Mutex(false,@"Local\UnityEdge.ProxySettings")) {
            try {mutex.WaitOne();}
            catch(AbandonedMutexException) {}
            try {
                using(var key=Registry.CurrentUser.OpenSubKey(KeyPath,true)) update(key);
            } finally {mutex.ReleaseMutex();}
        }
        InternetSetOption(IntPtr.Zero,39,IntPtr.Zero,0);
        InternetSetOption(IntPtr.Zero,37,IntPtr.Zero,0);
    }

    public static void Recover(string session=null) {
        using(var settings=Registry.CurrentUser.OpenSubKey(KeyPath)) {
            if(settings==null || settings.GetValue(Owner)==null) return;
        }
        Change(key=>{
            var owner=key.GetValue(Owner) as string;
            if(owner==null || (session!=null && owner!=session)) return;
            if(Equals(key.GetValue("ProxyServer"),Endpoint)) {
                key.SetValue("ProxyEnable",0);
                key.DeleteValue("ProxyServer",false);
            }
            key.DeleteValue(Owner,false);
        });
    }

#if WATCHER
    static int WatchProfile(Guid id) {
        const string settings=@"Software\Initex\Proxifier\Settings";
        const string value="ActiveProfile4";
        var name="UnityEdge-"+id.ToString("N").Substring(0,16);
        using(var key=Registry.CurrentUser.CreateSubKey(settings)) {
            var previous=key.GetValue(value) as string;
            Console.WriteLine("profile-ready");
            Console.Out.Flush();
            try {
                if(Console.ReadLine()==null) Thread.Sleep(750);
            } catch(IOException) {Thread.Sleep(750);}
            // Never replace a different selection made by the user during this session.
            var current=key.GetValue(value) as string;
            if(current==name || current==name+".ppx" || Path.GetFileNameWithoutExtension(current)==name) {
                if(previous==null) key.DeleteValue(value,false);
                else key.SetValue(value,previous);
            }
            var file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Proxifier4","Profiles",name+".ppx");
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UnityEdge","Sessions",name+".ppx"));
            if(File.Exists(file)) File.Delete(file);
        }
        return 0;
    }
    static int Main(string[] args) {
        if(args.Length==1 && args[0]=="protect") return NetworkProtection.Watch();
        if(args.Length==2 && args[0]=="apps" && (args[1]=="tun" || args[1]=="proxy")) {
            try {return NetworkEvents.Run(args[1]=="tun",10808);} catch(Exception) {return 1;}
        }
        Guid id;
        if(args.Length==2 && args[0]=="profile" && Guid.TryParseExact(args[1],"N",out id)) {
            try {return WatchProfile(id);} catch(Exception) {return 1;}
        }
        if(args.Length!=1 || !Guid.TryParseExact(args[0],"N",out id)) return 1;
        try {
            Console.WriteLine("ready");
            Console.Out.Flush();
            // The client owns the only write end of this pipe. A crash closes it too.
            if(Console.ReadLine()=="release") return 0;
        } catch(IOException) {}
        for(int i=0;i<5;i++) {
            try {Recover(args[0]);return 0;}
            catch(Exception) {Thread.Sleep(250);}
        }
        return 1;
    }
#else
    static Process watcher;
    static string session;
    static object previousServer,previousEnabled;
    static int appliedEnabled;
    public static bool Lost {get{return watcher!=null && watcher.HasExited;}}

    public static void Enable(bool enabled=true) {
        if(watcher!=null) return;
        appliedEnabled=enabled?1:0;
        session=Guid.NewGuid().ToString("N");
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UnityEdgeGuard.exe");
        watcher=Process.Start(new ProcessStartInfo(path,session) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        });
        try {
            var ready=watcher.StandardOutput.ReadLineAsync();
            if(!ready.Wait(3000) || ready.Result!="ready" || watcher.HasExited)
                throw new InvalidOperationException("Proxy guard could not start.");
            Change(key=>{
                previousServer=key.GetValue("ProxyServer");
                previousEnabled=key.GetValue("ProxyEnable",0);
                key.SetValue(Owner,session);
                key.SetValue("ProxyServer",Endpoint);
                key.SetValue("ProxyEnable",appliedEnabled);
            });
        } catch {
            Release();
            throw;
        }
    }
    public static void Clear() {
        Release();
        Change(key=>key.SetValue("ProxyEnable",0));
    }
    public static void Release() {
        if(watcher==null) return;
        Change(key=>{
            if(!Equals(key.GetValue(Owner),session)) return;
            if(Equals(key.GetValue("ProxyServer"),Endpoint) && Equals(key.GetValue("ProxyEnable"),appliedEnabled)) {
                if(previousServer==null) key.DeleteValue("ProxyServer",false);
                else key.SetValue("ProxyServer",previousServer);
                key.SetValue("ProxyEnable",Equals(previousServer,Endpoint)?0:previousEnabled);
            }
            key.DeleteValue(Owner,false);
        });
        try {
            using(var input=watcher.StandardInput) {
                if(!watcher.HasExited) input.WriteLine("release");
            }
        } catch(IOException) {}
        finally {watcher.Dispose();watcher=null;}
    }
#endif
}
