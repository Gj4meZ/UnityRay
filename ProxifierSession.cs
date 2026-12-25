using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Win32;

class ProxifierSession {
    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr window,int command);
    Process child,guard;
    string file;
    public string Label {get;private set;}
    public bool Exited {get{return (child!=null && child.HasExited) || (guard!=null && guard.HasExited);}}
    public static void CheckAvailable() {
        var existing=Process.GetProcessesByName("Proxifier");
        foreach(var app in existing) app.Dispose();
        if(existing.Length!=0) throw new InvalidOperationException("Exit Proxifier from the tray first. Your open profile was left unchanged.");
    }
    static string Installed() {
        foreach(var root in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles}) {
            var path=Path.Combine(Environment.GetFolderPath(root),"Proxifier","Proxifier.exe");
            if(File.Exists(path)) return path;
        }
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
        using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
        using(var uninstall=machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")) {
            if(uninstall==null) continue;
            foreach(string name in uninstall.GetSubKeyNames()) {
                using(var entry=uninstall.OpenSubKey(name)) {
                    if(entry==null || !Convert.ToString(entry.GetValue("DisplayName")).StartsWith("Proxifier",StringComparison.OrdinalIgnoreCase)) continue;
                    var dir=entry.GetValue("InstallLocation") as string;
                    if(String.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) continue;
                    var path=Path.Combine(dir,"Proxifier.exe");
                    if(File.Exists(path)) return path;
                }
            }
        }
        return null;
    }
    public async Task Start(int port,IEnumerable<AppRoute> rules,int vpnPort) {
        CheckAvailable();
        var installed=Installed();
        string portable=Path.Combine(Cores.Root,"proxifier","Proxifier PE","Proxifier.exe");
        if(!File.Exists(portable)) portable=Path.Combine(Cores.Root,"proxifier","Proxifier.exe");
        string exe=installed??portable;
        string folder=Path.GetDirectoryName(exe);
        string id=Guid.NewGuid().ToString("N");
        Label=installed==null?"Proxifier Portable":"Proxifier Installed";
        string profiles=Path.Combine(folder,"Profiles");
        string profile=SessionProfile(port,installed==null?Path.Combine(profiles,"Default.ppx"):null,rules,vpnPort);
        if(installed!=null) {
            if(FileVersionInfo.GetVersionInfo(exe).ProductMajorPart!=4)
                throw new InvalidOperationException("Profile restoration requires Proxifier 4. Your profile was left unchanged.");
            profiles=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UnityEdge","Sessions");
            Directory.CreateDirectory(profiles);
            guard=Process.Start(new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"UnityEdgeGuard.exe"),"profile "+id) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            });
            var ready=guard.StandardOutput.ReadLineAsync();
            var result=await Task.WhenAny(ready,Task.Delay(3000));
            if(guard==null || result!=ready || await ready!="profile-ready" || guard.HasExited)
                throw new InvalidOperationException("Cannot protect your Proxifier profile. Connection cancelled.");
        }
        string path=Path.Combine(profiles,"UnityEdge-"+id.Substring(0,16)+".ppx");
        using(var stream=File.Open(path,FileMode.CreateNew,FileAccess.Write)) {
            file=path;
            var bytes=new System.Text.UTF8Encoding(false).GetBytes(profile);
            stream.Write(bytes,0,bytes.Length);
        }
        CheckAvailable();
        child=Process.Start(new ProcessStartInfo(exe,"\""+file+"\" silent-load") {
            WorkingDirectory=folder,UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden
        });
        if(child!=null) CoreLifetime.Attach(child);
        await Task.Delay(1100);
        if(child==null || Exited) throw new InvalidOperationException(Label+" could not start. Check its installation and license.");
        // Some portable builds restore the main frame despite the startup window style.
        child.Refresh();
        if(child.MainWindowHandle!=IntPtr.Zero && child.MainWindowTitle.IndexOf("UnityEdge",StringComparison.OrdinalIgnoreCase)>=0)
            ShowWindowAsync(child.MainWindowHandle,0);
    }
    internal static string SessionProfile(int port,string portableTemplate,IEnumerable<AppRoute> rules,int vpnPort) {
        string source=Path.Combine(Cores.Root,"unityfier.ppx");
        if(!File.Exists(source)) source=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"unityfier.ppx");
        if(!File.Exists(source)) throw new FileNotFoundException("Missing unityfier.ppx in the UnityEdge or cores folder.");
        string profile=File.ReadAllText(source);
        var doc=new XmlDocument {XmlResolver=null};
        doc.LoadXml(profile);
        string target="/ProxifierProfile/ProxyList/Proxy[@type='SOCKS5' and Address='127.0.0.1' and Port='"+port+"']";
        var proxy=doc.SelectSingleNode(target+"/@id");
        var fallback=doc.SelectSingleNode("/ProxifierProfile/RuleList/Rule[last()][@enabled='true' and not(Applications) and not(Targets)]/Action[@type='Proxy']");
        if(proxy==null || fallback==null || proxy.Value!=fallback.InnerText)
            throw new InvalidDataException("unityfier.ppx must use SOCKS5 127.0.0.1:"+port+" as its default route.");

        // Keep the exported header intact. Split the combined localhost + app condition only in memory.
        string direct="/ProxifierProfile/RuleList/Rule[@enabled='true' and Action/@type='Direct']";
        var apps=doc.SelectSingleNode(direct+"/Applications");
        if(apps==null || !HasApp(apps,"unityxray.exe") || !HasApp(apps,"unitysingbox.exe"))
            throw new InvalidDataException("unityfier.ppx must bypass both UnityEdge cores.");
        if(apps.ParentNode["Targets"]!=null) {
            string tag=apps.OuterXml;
            int start=profile.IndexOf(tag,StringComparison.Ordinal);
            if(start<0) throw new InvalidDataException("Cannot separate the core and localhost rules in unityfier.ppx.");
            profile=profile.Remove(start,tag.Length);
            int insert=profile.IndexOf("<Rule ",profile.IndexOf("<RuleList>",StringComparison.Ordinal),StringComparison.Ordinal);
            profile=profile.Insert(insert,"<Rule enabled=\"true\">\n\t\t\t<Action type=\"Direct\" />\n\t\t\t"+
                tag+"\n\t\t\t<Name>UnityEdge cores</Name>\n\t\t</Rule>\n\t\t");
        }
        if(rules.Any()) profile=AddAppRules(profile,port,rules,vpnPort);
        if(portableTemplate==null) return profile;
        // Portable 3.x requires its own product header and engine options.
        string portable=File.ReadAllText(portableTemplate);
        return portable.Substring(0,portable.IndexOf("<ProxyList",StringComparison.Ordinal))+
            profile.Substring(profile.IndexOf("<ProxyList",StringComparison.Ordinal));
    }
    static string AddAppRules(string profile,int port,IEnumerable<AppRoute> rules,int vpnPort) {
        var doc=new XmlDocument {XmlResolver=null,PreserveWhitespace=true};
        doc.LoadXml(profile);
        var proxies=doc.DocumentElement["ProxyList"];
        string vpnId="";
        if(vpnPort>0) {
            var vpn=(XmlElement)proxies.SelectSingleNode("Proxy[@type='SOCKS5' and Address='127.0.0.1' and Port='"+port+"']").CloneNode(true);
            int id=101;
            while(proxies.SelectSingleNode("Proxy[@id='"+id+"']")!=null) id++;
            vpnId=id.ToString();
            vpn.SetAttribute("id",vpnId);
            vpn["Port"].InnerText=vpnPort.ToString();
            proxies.AppendChild(vpn);
        }
        var list=doc.DocumentElement["RuleList"];
        var fallback=list.SelectSingleNode("Rule[last()]");
        foreach(var app in rules) {
            var rule=doc.CreateElement("Rule");
            rule.SetAttribute("enabled","true");
            var action=doc.CreateElement("Action");
            action.SetAttribute("type",app.action=="vpn"?"Proxy":"Direct");
            if(app.action=="vpn") action.InnerText=vpnId;
            rule.AppendChild(action);
            rule.AppendChild(doc.CreateElement("Applications")).InnerText="\""+app.path+"\"";
            rule.AppendChild(doc.CreateElement("Name")).InnerText=Path.GetFileName(app.path);
            list.InsertBefore(rule,fallback);
        }
        return doc.OuterXml;
    }
    static bool HasApp(XmlNode apps,string exe) {
        return Array.Exists(apps.InnerText.Split(';'),s=>String.Equals(s.Trim(),exe,StringComparison.OrdinalIgnoreCase));
    }
    public void Stop() {
        try {
            if(child!=null && !child.HasExited) {
                child.CloseMainWindow();
                if(!child.WaitForExit(500)) {
                    child.Kill();
                    child.WaitForExit(2000);
                }
            }
        } catch(InvalidOperationException) {}
        catch(System.ComponentModel.Win32Exception) {}
        finally {
            if(child!=null) {child.Dispose();child=null;}
            if(guard!=null) {
                try {
                    if(!guard.HasExited) guard.StandardInput.WriteLine("restore");
                    guard.WaitForExit(2500);
                } catch(IOException) {}
                finally {guard.Dispose();guard=null;}
            }
            if(file!=null) {
                try {File.Delete(file);} catch(IOException) {} catch(UnauthorizedAccessException) {}
                file=null;
            }
        }
    }
}
