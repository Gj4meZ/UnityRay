using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;

sealed class AppUsage : IDisposable {
    readonly bool tun,limited;
    readonly int port,corePid;
    readonly int self=Process.GetCurrentProcess().Id;
    Process helper;
    readonly Stopwatch clock=Stopwatch.StartNew();
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr table,ref int bytes,bool sort,int family,int tableClass,uint reserved);
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedUdpTable(IntPtr table,ref int bytes,bool sort,int family,int tableClass,uint reserved);

    public AppUsage(bool tunnel,int localPort,int pid,bool trace) {
        tun=tunnel;port=localPort;corePid=pid;
        limited=!trace;
        if(trace) try {
            helper=Process.Start(new ProcessStartInfo(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UnityEdgeGuard.exe"),tun?"apps tun":"apps proxy") {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            });
        } catch(System.ComponentModel.Win32Exception) {}
    }
    public void Dispose() {
        var child=helper;
        helper=null;
        if(child==null) return;
        try {child.StandardInput.Close();}
        catch(System.IO.IOException) {}
        finally {child.Dispose();}
    }
    public class Item {
        public string name;
        public long down,up;
    }
    readonly Dictionary<string,Item> apps=new Dictionary<string,Item>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,int> owners=new Dictionary<string,int>();
    readonly Dictionary<int,string> names=new Dictionary<int,string>();
    double seconds;
    public void Begin(bool udp) {
        apps.Clear();names.Clear();owners.Clear();
        seconds=Math.Max(0.1,clock.Elapsed.TotalSeconds);
        clock.Restart();
        if(helper!=null) return;
        Table(false,2);
        if(udp) Table(true,2);
        if(tun) {Table(false,23);if(udp) Table(true,23);}
    }
    void Table(bool udp,int family) {
        bool v6=family==23;
        int bytes=0;
        for(int attempt=0;attempt<3;attempt++) {
            IntPtr table=bytes==0?IntPtr.Zero:Marshal.AllocHGlobal(bytes);
            try {
                uint result=udp?GetExtendedUdpTable(table,ref bytes,false,family,1,0):
                    GetExtendedTcpTable(table,ref bytes,false,family,5,0);
                if(result==122) continue;
                if(result!=0 || table==IntPtr.Zero) return;
                int stride=udp?(v6?28:12):(v6?56:24);
                int count=Math.Min(Marshal.ReadInt32(table),(bytes-4)/stride);
                for(int i=0;i<count;i++) {
                    var row=IntPtr.Add(table,4+i*stride);
                    if(!udp && Marshal.ReadInt32(row,v6?48:0)!=5) continue;
                    int addr=udp || v6?0:4;
                    if(!v6) {
                        int ip=Marshal.ReadInt32(row,addr);
                        if(ip!=(tun?0x01fe1cac:0x0100007f) && !(udp && ip==0)) continue;
                        if(!udp && !tun && (Marshal.ReadInt32(row,12)!=0x0100007f || Port(row,16)!=port)) continue;
                    } else if(!udp) {
                        var ip=new byte[16];
                        Marshal.Copy(row,ip,0,16);
                        if(!new IPAddress(ip).Equals(IPAddress.Parse("fd76:554e:6974::1"))) continue;
                    }
                    int pid=Marshal.ReadInt32(row,stride-4);
                    string key=(udp?"udp":"tcp")+Port(row,v6?20:addr+4);
                    int old;
                    owners[key]=owners.TryGetValue(key,out old) && old!=pid?0:pid;
                }
                return;
            } finally {if(table!=IntPtr.Zero) Marshal.FreeHGlobal(table);}
        }
    }
    static int Port(IntPtr row,int offset) {return (ushort)IPAddress.NetworkToHostOrder(Marshal.ReadInt16(row,offset));}
    public void Add(string network,string sourcePort,string path,long down,long up) {
        if(down+up<=0) return;
        int pid;
        owners.TryGetValue(network+sourcePort,out pid);
        Add(pid,down,up,path);
    }
    void Add(int pid,long down,long up,string path=null) {
        if(pid==self || pid==corePid) return;
        string name=null;
        if(pid>4 && !names.TryGetValue(pid,out name)) {
            try {using(var p=Process.GetProcessById(pid)) name=p.ProcessName;}
            catch(Exception) {}
            names[pid]=name;
        }
        if(String.IsNullOrEmpty(name) && !String.IsNullOrEmpty(path)) {
            try {name=System.IO.Path.GetFileNameWithoutExtension(path);} catch(ArgumentException) {}
        }
        if(String.IsNullOrEmpty(name)) name=pid>4?"PID "+pid:"Unidentified";
        Item item;
        if(!apps.TryGetValue(name,out item)) apps[name]=item=new Item {name=name};
        item.down+=down;item.up+=up;
    }
    public object Snapshot(bool xray) {
        bool rates=!xray;
        var child=helper;
        if(child!=null) {
            try {
                child.StandardInput.WriteLine("sample");
                var read=child.StandardOutput.ReadLineAsync();
                if(!read.Wait(1200) || read.Result==null) throw new InvalidOperationException();
                foreach(string line in read.Result.Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries)) {
                    var row=line.Split(',');
                    Add(int.Parse(row[0]),long.Parse(row[1]),long.Parse(row[2]));
                }
                rates=true;
            } catch(Exception) {Dispose();Table(false,2);if(tun) Table(false,23);}
        }
        if(!rates) foreach(int pid in owners.Values.Distinct()) if(pid>4) Add(pid,0,0);
        return new {rates,limited,items=apps.Values.OrderByDescending(a=>a.down+a.up).ThenBy(a=>a.name)
            .Select(a=>new {a.name,down=a.down/seconds,up=a.up/seconds}).ToArray()};
    }
}
