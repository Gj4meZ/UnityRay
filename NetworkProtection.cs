using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;

#if WATCHER
// All objects belong to a dynamic WFP session. No firewall policy is saved to disk.
static class NetworkProtection {
    [StructLayout(LayoutKind.Sequential)]
    struct Display { public IntPtr name,description; }
    [StructLayout(LayoutKind.Sequential)]
    struct Session {
        public Guid key; public Display display; public uint flags,timeout,pid;
        public IntPtr sid,user; public int kernel;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public uint size; public IntPtr data; }
    [StructLayout(LayoutKind.Sequential)]
    struct Layer {
        public Guid key; public Display display; public ushort flags;
        public IntPtr provider; public Blob data; public ushort weight;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Value { public uint type; public IntPtr data; }
    [StructLayout(LayoutKind.Sequential)]
    struct Condition { public Guid key; public uint match; public Value value; }
    [StructLayout(LayoutKind.Sequential)]
    struct Filter {
        public Guid key; public Display display; public uint flags;
        public IntPtr provider; public Blob data; public Guid layer,sub;
        public Value weight; public uint count; public IntPtr conditions;
        public uint action; public Guid actionKey;
        public ulong context1,context2; public IntPtr reserved; public ulong id; public Value effective;
    }
    const string Lib="fwpuclnt.dll";
    [DllImport(Lib)] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,ref Session session,out IntPtr engine);
    [DllImport(Lib)] static extern uint FwpmEngineClose0(IntPtr engine);
    [DllImport(Lib)] static extern uint FwpmTransactionBegin0(IntPtr engine,uint flags);
    [DllImport(Lib)] static extern uint FwpmTransactionCommit0(IntPtr engine);
    [DllImport(Lib)] static extern uint FwpmTransactionAbort0(IntPtr engine);
    [DllImport("iphlpapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint ConvertInterfaceAliasToLuid(string alias,out ulong luid);
    [DllImport(Lib)] static extern uint FwpmSubLayerAdd0(IntPtr engine,ref Layer layer,IntPtr security);
    [DllImport(Lib)] static extern uint FwpmFilterAdd0(IntPtr engine,ref Filter filter,IntPtr security,out ulong id);
    [DllImport(Lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr app);
    [DllImport(Lib)] static extern void FwpmFreeMemory0(ref IntPtr ptr);
    static readonly Guid V4=new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82"),V6=new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    static readonly Guid App=new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971"),Flags=new Guid("632ce23b-5167-435c-86d7-e903684aa80c"),
        NextHop=new Guid("93ae8f5b-7f6f-4719-98c8-14e97429ef04"),Protocol=new Guid("3971ef2b-623e-4f9a-8cb1-6e79b806b9a7");
    static IntPtr engine;
    static Layer layer;
    static void Check(uint error) {
        if(error!=0) throw new InvalidOperationException("Windows network filter error 0x"+error.ToString("X8"));
    }
    static Condition Match(Guid key,uint type,IntPtr data,uint match=0) {
        return new Condition {key=key,match=match,value=new Value {type=type,data=data}};
    }
    static void Add(Guid family,int priority,bool permit,params Condition[] matches) {
        var pinned=GCHandle.Alloc(matches,GCHandleType.Pinned);
        try {
            var filter=new Filter {key=Guid.NewGuid(),display=layer.display,layer=family,sub=layer.key,
                weight=new Value {type=1,data=(IntPtr)priority},action=permit?4098u:4097u,
                count=(uint)matches.Length,conditions=matches.Length==0?IntPtr.Zero:pinned.AddrOfPinnedObject()};
            ulong id;
            Check(FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out id));
        } finally {pinned.Free();}
    }
    static void ApplicationRule(string path,bool browser) {
        IntPtr app;
        Check(FwpmGetAppIdFromFileName0(path,out app));
        try {
            foreach(var family in new[]{V4,V6}) {
                var executable=Match(App,12,app);
                if(browser) Add(family,13,false,executable,Match(Protocol,1,(IntPtr)17));
                else Add(family,12,true,executable);
            }
        } finally {FwpmFreeMemory0(ref app);}
    }
    static void PermitTunnel(string alias) {
        ulong luid;
        Check(ConvertInterfaceAliasToLuid(alias,out luid));
        var key=GCHandle.Alloc(new[]{luid},GCHandleType.Pinned);
        try {
            Check(FwpmTransactionBegin0(engine,0));
            foreach(var family in new[]{V4,V6})
                Add(family,10,true,Match(NextHop,4,key.AddrOfPinnedObject()));
            Check(FwpmTransactionCommit0(engine));
        } catch {FwpmTransactionAbort0(engine);throw;}
        finally {key.Free();}
    }
    static void Apply(bool kill,string core,string[] browsers) {
        var session=new Session {flags=1,timeout=4000,display=layer.display};
        Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,ref session,out engine));
        Check(FwpmTransactionBegin0(engine,0));
        Check(FwpmSubLayerAdd0(engine,ref layer,IntPtr.Zero));
        foreach(var family in new[]{V4,V6}) Add(family,15,true,Match(Flags,3,(IntPtr)1,6));
        foreach(var path in browsers) ApplicationRule(path,true);
        if(kill) {
            ApplicationRule(core,false);
            Add(V4,1,false);
            Add(V6,1,false);
        }
        Check(FwpmTransactionCommit0(engine));
    }
    public static int Watch() {
        layer=new Layer {key=Guid.NewGuid(),weight=30000,display=new Display {name=Marshal.StringToHGlobalUni("UnityEdge protection")}};
        try {
            string config=Console.ReadLine();
            if(config==null) return 1;
            var args=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(config)).Split('|');
            bool kill=args[0]=="1";
            var browsers=new List<string>(args);
            browsers.RemoveRange(0,3);
            if(!kill && browsers.Count==0) return 1;
            Apply(kill,args[2],browsers.ToArray());
            Console.WriteLine("protected");
            Console.Out.Flush();
            string command=null;
            try {
                command=Console.ReadLine();
                if(kill && args[1]=="1" && command!=null && command.StartsWith("UnityEdge-")) {
                    try {PermitTunnel(command);Console.WriteLine("allowed");}
                    catch(Exception e) {Console.WriteLine(e.Message);}
                    Console.Out.Flush();
                    command=Console.ReadLine();
                }
            } catch(IOException) {command=null;}
            if(kill && command==null)
                System.Windows.Forms.MessageBox.Show("UnityEdge stopped unexpectedly. Internet access remains blocked. Click OK to release the Kill Switch.","UnityEdge Kill Switch");
            return 0;
        } catch(Exception ex) {Console.WriteLine(ex.Message);return 1;}
        finally {
            if(engine!=IntPtr.Zero) FwpmEngineClose0(engine);
            Marshal.FreeHGlobal(layer.display.name);
        }
    }
}
#else
sealed class NetworkProtection : IDisposable {
    Process guard;
    public bool Lost {get{return guard==null || guard.HasExited;}}
    public readonly bool Kill;
    public readonly int BrowserCount;
    static HashSet<string> Browsers() {
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var relative in new[]{@"Google\Chrome\Application\chrome.exe",@"Microsoft\Edge\Application\msedge.exe",
            @"BraveSoftware\Brave-Browser\Application\brave.exe",@"Mozilla Firefox\firefox.exe",@"Vivaldi\Application\vivaldi.exe",
            @"Opera\opera.exe",@"Programs\Opera\opera.exe",@"Programs\Opera GX\opera.exe"}) {
            foreach(var root in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}) {
                var path=Path.Combine(Environment.GetFolderPath(root),relative);
                if(File.Exists(path)) files.Add(path);
            }
        }
        foreach(string name in new[]{"chrome","msedge","brave","firefox","vivaldi","opera","zen","librewolf","waterfox","chromium"}) {
            foreach(var process in Process.GetProcessesByName(name)) using(process) {
                try {var module=process.MainModule;if(module!=null) files.Add(module.FileName);}
                catch(System.ComponentModel.Win32Exception) {} catch(InvalidOperationException) {}
            }
        }
        return files;
    }
    public NetworkProtection(bool kill,bool limit,bool tun,string core) {
        var browsers=limit?Browsers():new HashSet<string>();
        if(limit && browsers.Count==0) throw new InvalidOperationException("No supported browsers found. Open your browser and retry.");
        BrowserCount=browsers.Count;
        Kill=kill;
        var fields=new List<string>{kill?"1":"0",tun?"1":"0",core};
        fields.AddRange(browsers);
        guard=Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UnityEdgeGuard.exe"),"protect"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        });
        try {
            guard.StandardInput.WriteLine(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(String.Join("|",fields))));
            var ready=guard.StandardOutput.ReadLineAsync();
            if(!ready.Wait(8000)) throw new InvalidOperationException("Network protection timed out.");
            if(ready.Result!="protected" || Lost) throw new InvalidOperationException(ready.Result??"Network protection unavailable.");
        } catch {Dispose();throw;}
    }
    public void AllowTunnel(string adapter) {
        guard.StandardInput.WriteLine(adapter);
        var response=guard.StandardOutput.ReadLineAsync();
        if(!response.Wait(5000) || response.Result!="allowed")
            throw new InvalidOperationException("Could not authorize the VPN interface. Network locked.");
    }
    public void Dispose() {
        if(guard==null) return;
        try {
            if(!guard.HasExited) guard.StandardInput.WriteLine("release");
        } catch(IOException) {}
        finally {guard.StandardInput.Close();guard.WaitForExit(2000);guard.Dispose();guard=null;}
    }
}
#endif
