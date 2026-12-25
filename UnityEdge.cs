using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Security.Cryptography;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("0.2.0")]
[assembly: System.Reflection.AssemblyProduct("UnityRay")]
[assembly: System.Reflection.AssemblyTitle("UnityRay")]

partial class UnityEdge : Form {
    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool GetTokenInformation(IntPtr token,int infoClass,out int value,int length,out int returned);
    static bool IsElevated() {
        using(var identity=WindowsIdentity.GetCurrent()) {
            int elevated,length;
            const int TokenElevation=20;
            if(GetTokenInformation(identity.Token,TokenElevation,out elevated,sizeof(int),out length))
                return elevated!=0;
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
    static readonly bool elevated=IsElevated();
    const string UpgradeEvent=@"Local\UnityEdge.Upgrade";
    bool resumeTun;
    [STAThread]
    static void Main(string[] args) {
        try {StartSingleInstance(args);}
        catch(UnauthorizedAccessException ex) {
            MessageBox.Show("Access denied. If UnityEdge is already running as administrator, open it from the tray.\n"+ex.Message,"UnityEdge");
        }
    }
    static void StartSingleInstance(string[] args) {
        bool resume=elevated && args.Length==1 && args[0]=="--resume-tun";
        using(var activate=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,@"Local\UnityEdge.Show"))
        using(var mutex=new System.Threading.Mutex(false,"Local\\UnityEdge.Client")) {
            try {
                if(!mutex.WaitOne(0)) {
                    if(!resume) {
                        System.Threading.EventWaitHandle request;
                        if(!elevated || !System.Threading.EventWaitHandle.TryOpenExisting(UpgradeEvent,out request)) {
                            activate.Set();
                            return;
                        }
                        using(request) request.Set();
                    }
                    if(!mutex.WaitOne(8000)) {
                        activate.Set();
                        MessageBox.Show("UnityEdge is still running. Choose Close from the tray before restarting as administrator.","UnityEdge");
                        return;
                    }
                }
            } catch(System.Threading.AbandonedMutexException) {
                // The previous owner exited without releasing the mutex. We own it now.
            }
            try {
                RunClient(activate,resume);
            } finally {mutex.ReleaseMutex();}
        }
    }
    static void RunClient(System.Threading.EventWaitHandle activate,bool resume) {
        using(var upgrade=elevated?null:new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,UpgradeEvent)) {
            ProxyGuard.Recover();
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            using(var app=new UnityEdge()) {
                app.resumeTun=resume;
                app.monitor.Tick+=(s,e)=>{
                    if(upgrade!=null && upgrade.WaitOne(0)) {
                        if(!app.busy && app.process==null && app.delayTest==null) app.ExitClient();
                        else app.RestoreWindow();
                        return;
                    }
                    if(activate.WaitOne(0)) app.RestoreWindow();
                };
                Application.Run(app);
            }
        }
    }


    static WebView2 NewView() {return new WebView2 {Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(14,19,35)};}
    WebView2 view=NewView();
    bool recovering;
    DateTime lastRecovery;
    readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=16000000 };
    readonly Timer monitor=new Timer {Interval=1000};
    readonly string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UnityEdge");
    const string origin="https://unityedge.local/";
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip trayMenu=new ContextMenuStrip();
    bool exiting;
    void RestoreWindow() {
        if(exiting) return;
        Show();
        if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
        Activate();
        view.Focus();
    }
    void ExitClient() {
        exiting=true;
        Close();
    }
    Process process;
    int mode=-1;
    readonly ProxifierSession proxifier=new ProxifierSession();
    TrafficMeter meter;
    NetworkProtection protection;
    string resolvedHost,resolvedAddress;
    bool Locked {get{return protection!=null && protection.Kill && !protection.Lost;}}
    int session;
    bool busy,ready;
    string status="Disconnected";
    readonly Dictionary<string,string> latest=new Dictionary<string,string>();
    Profile[] profiles=new Profile[0];
    string Engine {get{return prefs.Engine;}}
    internal partial class Subscription {
        public string Name,Source,Body,Usage;
    }
    class Preferences {
        public string Engine="xray",Theme="default";
        public int Mtu=1400,Selected=0,Server=0,Target=1;
        public bool Iran=true;
        public bool SimpleMode=true;
        public bool AllowLan;
        public int LanPort=10808;
        public bool KillSwitch,WebRtc;
        public List<AppRoute> AppRoutes=new List<AppRoute>();
        public int GamingMtu=1380;
        public GameOptions Gaming=new GameOptions();
        public List<Subscription> Items=new List<Subscription>();
    }
    Preferences prefs=new Preferences();
    string FileName {get{return Path.Combine(folder,"profiles.bin");}}
    void Save() {
        byte[] encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(prefs)),null,DataProtectionScope.CurrentUser);
        File.WriteAllBytes(FileName+".tmp",encrypted);
        if(File.Exists(FileName)) File.Replace(FileName+".tmp",FileName,null);
        else File.Move(FileName+".tmp",FileName);
    }
    void SelectSubscription(int index,int server=0) {
        var nodes=prefs.Items.Count==0?new Profile[0]:prefs.Items[index].Load();
        Stop(true);
        profiles=nodes;
        gameResults=null;
        prefs.Selected=index;
        prefs.Server=server>=0 && server<nodes.Length?server:0;
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window,int key,ref int value,int size);
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int dark=1,caption=ColorTranslator.ToWin32(Color.FromArgb(14,19,35));
        DwmSetWindowAttribute(Handle,20,ref dark,4);
        DwmSetWindowAttribute(Handle,35,ref caption,4);
    }
    Rectangle fullBounds;
    FormWindowState fullWindowState;
    bool compactWindow;
    void ApplyWindowLayout(bool compact) {
        if(compact==compactWindow) return;
        compactWindow=compact;
        if(compact) {
            fullWindowState=WindowState==FormWindowState.Maximized?FormWindowState.Maximized:FormWindowState.Normal;
            fullBounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
            var area=Screen.FromRectangle(fullBounds).WorkingArea;
            WindowState=FormWindowState.Normal;
            MinimumSize=new Size(360,540);
            ClientSize=new Size(400,540);
            Left=Math.Max(area.Left,Math.Min(fullBounds.Left+(fullBounds.Width-Width)/2,area.Right-Width));
            Top=Math.Max(area.Top,Math.Min(fullBounds.Top+(fullBounds.Height-Height)/2,area.Bottom-Height));
        } else {
            MinimumSize=new Size(950,640);
            Bounds=fullBounds;
            WindowState=fullWindowState;
        }
    }
    UnityEdge() {
        Text="UnityRay";
        Icon=new Icon(typeof(UnityEdge),"UnityEdge.ico");
        StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(1100,740);
        MinimumSize=new Size(950,640);
        Controls.Add(view);
        trayMenu.Items.Add("Open UnityEdge",null,(s,e)=>RestoreWindow());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Close",null,(s,e)=>ExitClient());
        tray.Text=Text;
        tray.Icon=Icon;
        tray.ContextMenuStrip=trayMenu;
        tray.MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left) RestoreWindow();};
        tray.Visible=true;
        Shown+=async(s,e)=>{
            try {
                Directory.CreateDirectory(folder);
                WindowsRelease.CleanDownloads(folder);
                if(File.Exists(FileName)) {
                    var bytes=ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser);
                    prefs=json.Deserialize<Preferences>(Encoding.UTF8.GetString(bytes));
                    SelectSubscription(prefs.Selected,prefs.Server);
                }
                ApplyWindowLayout(prefs.SimpleMode);
                await InitializeView(view);
                if(!exiting) monitor.Start();
            } catch(Exception ex) { MessageBox.Show(ex.Message,"UnityEdge"); ExitClient(); }
        };
        monitor.Tick+=(s,e)=>{
            if(exiting) return;
            if(!busy && protection!=null && protection.Lost) {
                Stop();
                status="Protection process stopped. Network filters are no longer active.";
                Publish();
            }
            if(!busy && ProxyGuard.Lost) {
                Stop(true);
                status="Proxy guard stopped. Disconnected.";
                Publish();
            }
            if(!busy && process!=null && (process.HasExited || proxifier.Exited)) {
                Stop(true);
                status="Core or Proxifier exited unexpectedly.";
                Publish();
            }
            if(ready) {
                CheckWindowsUpdate();
                Traffic();
                if(Visible && WindowState!=FormWindowState.Minimized) UpdateLiveDelay();
            }
        };
        FormClosing+=(s,e)=>{
            if(!exiting && e.CloseReason==CloseReason.UserClosing) {
                e.Cancel=true;
                Hide();
                return;
            }
            exiting=true;
            ready=false;
            lifetime.Cancel();
            if(gameTest!=null) gameTest.Cancel();
            monitor.Stop();
            if(delayTest!=null) delayTest.Cancel();
            tray.Visible=false;
            Stop();
        };
        FormClosed+=(s,e)=>{
            tray.Dispose();
            trayMenu.Dispose();
            monitor.Dispose();
        };
    }
    async Task InitializeView(WebView2 control) {
        var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(folder,"WebView"));
        if(exiting || control!=view) return;
        await control.EnsureCoreWebView2Async(env);
        if(exiting || control!=view) return;
        var web=control.CoreWebView2;
        web.SetVirtualHostNameToFolderMapping("unityedge.local",Path.Combine(Application.StartupPath,"ui"),CoreWebView2HostResourceAccessKind.Deny);
        web.Settings.AreDevToolsEnabled=false;
        web.Settings.IsStatusBarEnabled=false;
        web.Settings.AreBrowserAcceleratorKeysEnabled=false;
        web.Settings.IsSwipeNavigationEnabled=false;
        control.AllowExternalDrop=false;
        web.Settings.AreDefaultContextMenusEnabled=false;
        web.Settings.AreHostObjectsAllowed=false;
        web.Settings.IsZoomControlEnabled=false;
        web.NavigationStarting+=(sender,args)=>args.Cancel=args.Uri.Split('#')[0]!=origin+"index.html";
        web.NewWindowRequested+=(sender,args)=>args.Handled=true;
        web.ProcessFailed+=(sender,args)=>{
            if(control==view && (args.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                args.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)) RecoverView();
        };
        web.WebMessageReceived+=async(sender,args)=>{
            if(control==view && !exiting && args.Source.Split('#')[0]==origin+"index.html") await HandleRequest(args.WebMessageAsJson);
        };
        web.Navigate(origin+"index.html");
    }
    async void RecoverView() {
        if(recovering || exiting || IsDisposed || Disposing) return;
        recovering=true;
        ready=false;
        try {
            await Task.Delay(300);
            if(exiting || IsDisposed) return;
            if(DateTime.UtcNow-lastRecovery<TimeSpan.FromSeconds(15))
                throw new InvalidOperationException("WebView2 stopped repeatedly. Disconnecting to protect your settings.");
            lastRecovery=DateTime.UtcNow;
            var old=view;
            view=NewView();
            old.Dispose();
            Controls.Add(view);
            await InitializeView(view);
        } catch(Exception ex) {
            if(!exiting) {
                Stop();
                MessageBox.Show(ex.Message,"UnityEdge");
                ExitClient();
            }
        } finally {recovering=false;}
    }
    void Send(object message) {
        if(exiting || !ready || IsDisposed || Disposing) return;
        var payload=json.Serialize(message);
        try {
            var web=view.IsDisposed?null:view.CoreWebView2;
            if(web==null) {RecoverView();return;}
            web.PostWebMessageAsJson(payload);
        } catch(InvalidOperationException) {RecoverView();}
        catch(COMException) {RecoverView();}
    }
    string activeRules;
    void Publish() {
        Send(new {kind="state",busy,status,mode,latest,theme=prefs.Theme,simple=prefs.SimpleMode,engine=Engine,iran=prefs.Iran,mtu=prefs.Mtu,
            lan=prefs.AllowLan,lanPort=prefs.LanPort,lanAddresses,appRoutes=prefs.AppRoutes,
            kill=prefs.KillSwitch,rtc=prefs.WebRtc,locked=Locked,browsers=protection==null?0:protection.BrowserCount,
            database=Iran.Database(activeRules),version=typeof(UnityEdge).Assembly.GetName().Version.ToString(3),
            target=prefs.Target,index=prefs.Selected,server=prefs.Server,
            subs=prefs.Items.Select(s=>s.Name).ToArray(),
            canRefresh=prefs.Items.Count>0 && IsRemote(prefs.Items[prefs.Selected].Source),
            usage=prefs.Items.Select(s=>s.Usage).ToArray(),gaming=prefs.Target==3,gamingMtu=prefs.GamingMtu,session,
            manual=prefs.Items.Select(s=>s.Manual).ToArray(),
            nodes=profiles.Select((p,i)=>new {name=p.Label,host=p.Host,port=p.Port,protocol=p.Protocol,transport=p.Transport,
                edited=prefs.Items[prefs.Selected].Edits.Any(e=>e.Index==i)}).ToArray(),
            game=prefs.Gaming.Public(),gameLink=gameSession==null?null:gameSession.State(),gameResults,
            xray=Cores.Version("xray"),singbox=Cores.Version("sing-box")});
    }
    async void Traffic() {
        var source=meter;
        if(source==null || source.Reading || mode<0) return;
        source.Reading=true;
        try {
            object sample;
            try {sample=await Task.Run(()=>source.Read());}
            catch(Exception) {sample=new {kind="trafficError"};}
            if(source==meter && ready && !exiting) Send(sample);
        } finally { source.Reading=false; }
    }
    class DownloadedSubscription {
        public string Body,Usage;
        public Profile[] Nodes;
        public IWebProxy Route;
    }
    static HttpClient SubscriptionClient(IWebProxy route) {
        var handler=new HttpClientHandler {
            UseProxy=route!=null,UseCookies=false,
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        };
        if(route!=null) handler.Proxy=route;
        var client=new HttpClient(handler) {MaxResponseContentBufferSize=6000000};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("v2rayN/7.0");
        return client;
    }

    static async Task<DownloadedSubscription> FetchSubscription(Uri url,IWebProxy route,System.Threading.CancellationToken token) {
        try {
            using(var client=SubscriptionClient(route))
            using(var response=await client.GetAsync(url,token)) {
                if(!response.IsSuccessStatusCode || response.RequestMessage.RequestUri.Scheme!="https") return null;
                var body=Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF');
                if(String.IsNullOrWhiteSpace(body) || body.TrimStart().StartsWith("<")) return null;
                var nodes=await Task.Run(()=>Profile.Parse(body),token);
                IEnumerable<string> values;
                string usage=response.Headers.TryGetValues("Subscription-Userinfo",out values)?String.Join(";",values):"";
                return new DownloadedSubscription {Body=body,Nodes=nodes,Usage=usage,Route=route};
            }
        } catch(Exception) {return null;}
    }

    static async Task<DownloadedSubscription> FetchSystemProxy(Uri url,System.Threading.CancellationToken token) {
        try {
            var proxy=WebRequest.GetSystemWebProxy();
            if(proxy.IsBypassed(url) || token.IsCancellationRequested) return null;
            return await FetchSubscription(url,proxy,token);
        } catch(Exception) {return null;}
    }

    async Task<DownloadedSubscription> DownloadSubscription(Uri url) {
        var routes=meter==null?null:meter.Subscriptions;
        IWebProxy direct=routes==null?null:routes.Direct;
        DownloadedSubscription winner=null;
        using(var timeout=new System.Threading.CancellationTokenSource(15000)) {
            var pending=new List<Task<DownloadedSubscription>>();
            if(!Locked) pending.Add(FetchSubscription(url,direct,timeout.Token));
            var token=timeout.Token;
            pending.Add(routes!=null?FetchSubscription(url,routes.Proxy,token):Task.Run(()=>FetchSystemProxy(url,token)));
            var deadline=Task.Delay(-1,token);
            while(pending.Count>0 && winner==null && !token.IsCancellationRequested) {
                var next=Task.WhenAny(pending);
                if(await Task.WhenAny(next,deadline)==deadline) break;
                var first=await next;
                pending.Remove(first);
                winner=await first;
            }
            timeout.Cancel();
        }
        if(winner==null) throw new Exception("Could not retrieve a valid subscription. Your saved servers were kept.");
        winner.Usage=await ReadUsage(winner,url);
        return winner;
    }
    async Task<string> ReadUsage(DownloadedSubscription subscription,Uri url) {
        string header=subscription.Usage;
        if(header.IndexOf("total=",StringComparison.OrdinalIgnoreCase)>=0 &&
           header.IndexOf("expire=",StringComparison.OrdinalIgnoreCase)>=0) return header;
        try {
            var endpoint=new UriBuilder(url);
            endpoint.Path=endpoint.Path.TrimEnd('/')+"/info";
            using(var client=SubscriptionClient(subscription.Route)) {
                client.Timeout=TimeSpan.FromSeconds(3);
                var data=json.Deserialize<Dictionary<string,object>>(await client.GetStringAsync(endpoint.Uri));
                if(data==null) return header;
                if(data.ContainsKey("data_limit")) header+=";total="+(data["data_limit"]??0);
                if(data.ContainsKey("used_traffic")) header+=";upload=0;download="+data["used_traffic"];
                if(data.ContainsKey("expire")) header+=";expire="+(data["expire"]??0);
            }
        } catch(HttpRequestException) {} catch(OperationCanceledException) {} catch(ArgumentException) {} catch(InvalidOperationException) {}
        return header;
    }

    static int FindServer(Profile[] nodes,Profile current) {
        var candidates=Enumerable.Range(0,nodes.Length).Where(i=>nodes[i].Protocol==current.Protocol).ToArray();
        var named=candidates.Where(i=>nodes[i].Label==current.Label).ToArray();
        if(named.Length==1) return named[0];
        var matches=(named.Length>0?named:candidates).Where(i=>
            String.Equals(nodes[i].Host,current.Host,StringComparison.OrdinalIgnoreCase) && nodes[i].Port==current.Port).ToArray();
        if(matches.Length==1) return matches[0];
        var exact=matches.Where(i=>nodes[i].Transport==current.Transport).ToArray();
        return exact.Length==1?exact[0]:-1;
    }
    async Task ReplaceSubscription(int index,Subscription item,Profile[] nodes) {
        var previous=prefs.Items[index];
        var original=previous.Originals();
        int selected=index!=prefs.Selected || previous.Body==item.Body?prefs.Server:FindServer(nodes,original[prefs.Server]);
        item.CarryEdits(previous,original,nodes);
        if(index!=prefs.Selected) {
            prefs.Items[index]=item;
            return;
        }
        int oldServer=prefs.Server;
        var oldNodes=profiles;
        if(selected<0) throw new Exception("Selected server missing or ambiguous. Previous subscription kept.");
        int activeMode=mode;
        prefs.Items[index]=item;
        prefs.Server=selected;
        profiles=nodes;
        gameResults=null;
        if(activeMode<0 || previous.Body==item.Body) return;
        Exception failure;
        try {
            await Switch(activeMode);
            return;
        } catch(Exception ex) {failure=ex;}
        prefs.Items[index]=previous;
        prefs.Server=oldServer;
        profiles=oldNodes;
        await Switch(activeMode);
        throw new Exception("Previous server restored. "+failure.Message);
    }
    static bool IsRemote(string source) {
        string data=source.Trim();
        return data.StartsWith("https://",StringComparison.OrdinalIgnoreCase) && !Profile.IsProxyLink(data);
    }
    async Task PasteSubscription() {
        string source=Clipboard.GetText().Trim();
        Uri url;
        if(source.Length>8192 || source.Any(Char.IsWhiteSpace) ||
            !Uri.TryCreate(source,UriKind.Absolute,out url) || !IsRemote(source) ||
            String.IsNullOrEmpty(url.Host) || url.IsLoopback || url.UserInfo.Length!=0)
            throw new Exception("Copy a single HTTPS subscription link and press Ctrl+V.");
        if(prefs.Items.Any(item=>String.Equals(item.Source.Trim(),source,StringComparison.Ordinal))) {
            status="Subscription already added";
            return;
        }
        await Import(source,"",-1,true);
        status="Subscription added";
    }
    async Task Import(string source,string name,int index,bool keepConnection=false) {
        string data=source.Trim();
        var download=IsRemote(data)?await DownloadSubscription(new Uri(data)):
            new DownloadedSubscription {Body=data,Nodes=Profile.Parse(data)};
        var nodes=download.Nodes;
        var item=new Subscription {Source=source,Body=download.Body,Usage=download.Usage,
            Name=String.IsNullOrWhiteSpace(name)?nodes[0].Host:name};
        if(index>=0) {
            await ReplaceSubscription(index,item,nodes);
            status="Subscription refreshed";
            return;
        }
        prefs.Items.Add(item);
        if(!keepConnection || mode<0) SelectSubscription(prefs.Items.Count-1);
        status=nodes.Length+" servers loaded";
    }
    static Process StartCore(string config,string rules,bool validate,string engine) {
        bool xray=engine=="xray";
        string command=xray?"run -c stdin:":"run -c stdin";
        if(validate) command=xray?"run -test -c stdin:":"check -c stdin";
        var info=new ProcessStartInfo(Cores.Exe(engine),command) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            WorkingDirectory=System.IO.Path.GetDirectoryName(Cores.Exe(engine))
        };
        if(xray && rules!=null) info.EnvironmentVariables["XRAY_LOCATION_ASSET"]=rules;
        var child=Process.Start(info);
        try {
            CoreLifetime.Attach(child);
            byte[] bytes=Encoding.UTF8.GetBytes(config);
            child.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
            child.StandardInput.BaseStream.Close();
            return child;
        } catch {
            EndCore(child);
            throw;
        }
    }
    async Task ValidateConfig(Profile profile,string config,string rules) {
        var child=StartCore(config,rules,true,Engine);
        try {
            if(!await Task.Run(()=>child.WaitForExit(8000)))
                throw new TimeoutException(Engine+" configuration check timed out.");
            if(child.ExitCode!=0)
                throw new InvalidOperationException(Engine+" "+Cores.Version(Engine)+" rejected "+profile.Protocol+" / "+profile.Transport+". Check the outbound settings.");
        } finally {EndCore(child);}
    }
    static void EndCore(Process child) {
        using(child) {
            try {
                if(!child.HasExited) child.Kill();
                child.WaitForExit();
            } catch(InvalidOperationException) {}
        }
    }

    System.Threading.CancellationTokenSource delayTest;
    const string DelayUrl="https://www.google.com/generate_204";
    const string IpLookupUrl="https://ipwho.is/?fields=success,ip,country,country_code";
    public sealed class PublicIpLookup {
        public bool success {get;set;}
        public string ip {get;set;}
        public string country {get;set;}
        public string country_code {get;set;}
    }
    async Task LookupPublicIp(string request) {
        if(busy || !Visible || WindowState==FormWindowState.Minimized || (mode<0 && Locked)) return;
        bool online=mode>=0;
        var source=meter;
        var proxy=online && source!=null?source.Subscriptions.Proxy:null;
        if(online && proxy==null) return;
        IPAddress address=null;
        string country=null,code=null;
        try {
            var handler=new HttpClientHandler {UseProxy=proxy!=null,AllowAutoRedirect=false,UseCookies=false};
            if(proxy!=null) handler.Proxy=proxy;
            using(var client=new HttpClient(handler) {Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=4096}) {
                string body=await client.GetStringAsync(IpLookupUrl);
                var result=json.Deserialize<PublicIpLookup>(body);
                if(result!=null && result.success && IPAddress.TryParse(result.ip,out address)) {
                    country=result.country;
                    code=result.country_code;
                }
            }
        } catch(HttpRequestException) {}
        catch(OperationCanceledException) {}
        catch(ArgumentException) {}
        catch(InvalidOperationException) {}
        if(!busy && (mode>=0)==online && source==meter && !(mode<0 && Locked))
            Send(new {kind="publicIp",request,ip=address==null?null:address.ToString(),country,code});
    }
    HttpClient liveClient;
    bool measuring;
    readonly Stopwatch pingClock=Stopwatch.StartNew();
    long nextPing;
    async void UpdateLiveDelay() {
        if(mode<0 || meter==null || measuring || pingClock.ElapsedMilliseconds<nextPing) return;
        if(liveClient==null) {
            var handler=new HttpClientHandler {
                UseProxy=true,Proxy=meter.Subscriptions.Proxy,AllowAutoRedirect=false,UseCookies=false
            };
            liveClient=new HttpClient(handler) {Timeout=TimeSpan.FromSeconds(4)};
        }
        var client=liveClient;
        int current=session,delay=-2;
        measuring=true;
        nextPing=pingClock.ElapsedMilliseconds+5000;
        try {
            var watch=Stopwatch.StartNew();
            using(var response=await client.GetAsync(DelayUrl)) {
                if(response.StatusCode==HttpStatusCode.NoContent)
                    delay=Math.Max(1,(int)watch.ElapsedMilliseconds);
            }
        } catch(OperationCanceledException) {delay=-1;}
        catch(HttpRequestException) {}
        catch(ObjectDisposedException) {}
        finally {if(client==liveClient) measuring=false;}
        if(client==liveClient && current==session && mode>=0)
            Send(new {kind="liveDelay",session=current,delay});
    }
    static async Task<int> MeasureHttps(int port,System.Threading.CancellationToken token) {
        var handler=new HttpClientHandler {
            UseProxy=true,Proxy=new WebProxy("127.0.0.1",port),
            AllowAutoRedirect=false,UseCookies=false
        };
        using(var client=new HttpClient(handler))
        using(var budget=System.Threading.CancellationTokenSource.CreateLinkedTokenSource(token)) {
            budget.CancelAfter(8000);
            int best=-2;
            // Use one connection pool per profile, so the second GET can reuse the first tunnel.
            for(int attempt=0;attempt<2;attempt++) {
                try {
                    if(attempt>0) await Task.Delay(100,budget.Token);
                    var watch=Stopwatch.StartNew();
                    using(var response=await client.GetAsync(DelayUrl,budget.Token)) {
                        if(response.StatusCode!=HttpStatusCode.NoContent) continue;
                        int elapsed=Math.Max(1,(int)watch.ElapsedMilliseconds);
                        if(best<0 || elapsed<best) best=elapsed;
                    }
                } catch(OperationCanceledException) {
                    token.ThrowIfCancellationRequested();
                    return best>0?best:-1;
                } catch(HttpRequestException) {
                    if(budget.IsCancellationRequested) return best>0?best:-1;
                }
            }
            return best;
        }
    }
    public class Request {
        public string action {get;set;}
        public bool reconnect {get;set;}
        public string value {get;set;}
        public string name {get;set;}
        public int index {get;set;}
    }
    async Task HandleRequest(string raw) {
        var r=json.Deserialize<Request>(raw);
        if(r.action=="ready") {
            ready=true;
            Publish();
            if(updateDisplay!=null) Send(updateDisplay);
            if(resumeTun && (prefs.Target==2 || prefs.Target==3 || prefs.KillSwitch || prefs.WebRtc) && mode<0) {
                resumeTun=false;
                await HandleRequest(json.Serialize(new {action="power"}));
            }
            return;
        }
        if(r.action=="appUpdate") {await InstallUpdate();return;}
        if(r.action=="cancelUpdate") {if(updateDownload!=null) updateDownload.Cancel();return;}
        if(r.action=="previewServer") {
            try {
                var fields=json.Deserialize<Dictionary<string,string>>(r.value);
                var candidate=Profile.FromFields(fields);
                Send(new {kind="serverJson",outbound=candidate.EditorOutbound(json)});
            } catch {Send(new {kind="serverError",message="Check the address, port, credentials and advanced options."});}
            return;
        }
        if(r.action=="editServer") {
            if(busy || updateDownload!=null || gameTest!=null || delayTest!=null)
                Send(new {kind="pending",message="Finish the current action before editing."});
            else if(r.index>=0 && r.index<profiles.Length) OpenServer(r.index);
            return;
        }
        if(updateDownload!=null) {
            Send(new {kind="pending",message="Cancel the update before changing your connection."});
            return;
        }
        if(r.action=="gameCancel") {if(gameTest!=null) gameTest.Cancel();return;}
        if(r.action=="gameTest") {await TestGaming();return;}
        if(gameTest!=null) {
            Send(new {kind="pending",message="Finish or cancel the gaming test first."});
            return;
        }
        if(r.action=="cancelDelay") {
            if(delayTest!=null) delayTest.Cancel();
            return;
        }
        if(r.action=="publicIp") {
            if(prefs.SimpleMode) await LookupPublicIp(r.value);
            return;
        }
        if(r.action=="openWhoer") {
            try {
                using(var browser=Process.Start(new ProcessStartInfo("https://whoer.net/") {UseShellExecute=true})) {}
            } catch(System.ComponentModel.Win32Exception) {
                Send(new {kind="error",message="Could not open Whoer in your browser."});
            }
            return;
        }
        if(r.action=="test") {
            if(delayTest==null && !busy)
                BeginInvoke(new Action(async()=>await TestServers(r.value=="best")));
            return;
        }
        if(busy) {
            Send(new {kind="pending",message="Finishing the current action. Try again in a moment."});
            return;
        }
        if(delayTest!=null) {
            switch(r.action) {
                case "select": case "delete": case "import": case "clipboard": case "pasteSubscription":
                case "refresh": case "refreshAll": case "settings": case "engine": case "update":
                case "saveServer": case "resetServer": case "addServer":
                    delayTest.Cancel();
                    break;
                case "server": case "power": case "mode":
                    autoSelect=false;
                    break;
            }
        }
        busy=true;
        bool restart=false;
        status="Working…";
        Publish();
        try {
            switch(r.action) {
                case "saveServer": case "resetServer": case "addServer":
                    await SaveServer(r);
                    return;
                case "gameSettings": case "gameAdd": case "gameSelect": case "gameRemove": case "gameClear":
                    ChangeGame(r);
                    break;
                case "import": await Import(r.value,r.name,-1); break;
                case "clipboard": await Import(Clipboard.GetText(),"",-1); break;
                case "pasteSubscription": await PasteSubscription(); break;
                case "refreshAll":
                    for(int i=0;i<prefs.Items.Count;i++) {
                        var sub=prefs.Items[i];
                        if(IsRemote(sub.Source)) {
                            await Import(sub.Source,sub.Name,i);
                            Save();
                        }
                    }
                    status="Subscriptions refreshed";
                    break;
                case "refresh":
                    var item=prefs.Items[r.index];
                    if(item.Manual) throw new InvalidOperationException("Manual servers have no subscription to refresh.");
                    await Import(item.Source,item.Name,r.index);
                    break;
                case "select": SelectSubscription(r.index); break;
                case "delete":
                    prefs.Items.RemoveAt(r.index);
                    SelectSubscription(0);
                    break;
                case "server":
                    if(r.index<0 || r.index>=profiles.Length) throw new Exception("Invalid server");
                    if(prefs.Gaming.selected<0) gameResults=null;
                    prefs.Server=r.index;
                    if(r.value=="connect") await Switch(prefs.Target);
                    else restart=true;
                    break;
                case "releaseLock":
                    if(mode<0 && Locked) Stop();
                    break;
                case "killSwitch": case "webRtc":
                    if(mode>=0 || Locked) throw new Exception("Disconnect or release the network lock before changing protection.");
                    if(r.action=="killSwitch") prefs.KillSwitch=r.index==1;
                    else prefs.WebRtc=r.index==1;
                    status="Protection settings saved";
                    break;
                case "power":
                    if(mode>=0) Stop(); else await Switch(prefs.Target);
                    break;
                case "mode":
                    if(r.index>=0 && r.index<=4) {
                        if(r.index==4 && mode>=0 && mode!=4) ProxifierSession.CheckAvailable();
                        prefs.Target=r.index;
                        if(mode>=0 && mode<2 && r.index<2) {
                            if(mode!=r.index) {
                                if(r.index==1) ProxyGuard.Enable();
                                else ProxyGuard.Clear();
                                mode=r.index;
                            }
                            status="Local proxy · 127.0.0.1:10808";
                        } else if(mode>=0) await Switch(r.index);
                        else if(r.index==0) {
                            ProxyGuard.Clear();
                            status="Windows proxy disabled · Connect to start local proxy";
                        }
                        else {mode=-1;status="Mode selected";}
                    }
                    break;
                case "theme":
                    if(r.value!="default") throw new Exception("Unknown theme.");
                    prefs.Theme=r.value;
                    break;
                case "simpleMode":
                    prefs.SimpleMode=r.index==1;
                    ApplyWindowLayout(prefs.SimpleMode);
                    status=prefs.SimpleMode?"Simple Mode enabled":"Full dashboard enabled";
                    break;
                case "gamingMtu":
                    if(r.index<1280 || r.index>1500) throw new Exception("MTU must be 1280–1500.");
                    if(mode==3) throw new InvalidOperationException("Disconnect Gaming before changing the MTU.");
                    prefs.GamingMtu=r.index;
                    prefs.Gaming.adaptive=false;
                    break;
                case "settings":
                    if(r.index<1280 || r.index>1500) throw new Exception("MTU must be 1280–1500.");
                    prefs.Mtu=r.index;
                    goto case "engine";
                case "lanSettings":
                    await SetLanSettings(r.value=="enabled",r.index);
                    break;
                case "engine":
                    prefs.Engine=r.value=="xray"?"xray":"sing-box";
                    restart=true;
                    break;
                case "iran":
                    prefs.Iran=r.index==1; restart=true; break;
                case "activityRoute":
                    await SetAppRoute(r);
                    Send(new {kind="activitySaved"});
                    return;
                case "addAppRoute": case "editAppRoute": case "removeAppRoute":
                    await SetAppRoute(r);
                    break;
                case "check":
                    foreach(string key in new[]{"xray","sing-box"}) {
                        if(r.value=="all" || key==r.value)
                            latest[key]=await Task.Run(()=>Cores.Update(key,true));
                    }
                    status="Release check complete";
                    break;
                case "rules":
                case "update":
                    if(r.action=="rules") {
                        await Task.Run(()=>Iran.Update());
                        status=activeRules==null?"Iran rules updated":"Iran rules updated. Reconnect to apply.";
                    } else {
                        if(process!=null) throw new Exception("Disconnect before updating.");
                        string engine=r.value=="xray"?"xray":"sing-box";
                        latest[engine]=await Task.Run(()=>Cores.Update(engine));
                        status=engine+" ready · "+latest[engine];
                    }
                    break;
                case "copy": Clipboard.SetText(r.value); status="Copied"; break;
                case "export":
                    using(var picker=new SaveFileDialog {Filter="Log files|*.log",FileName="UnityEdge.log"}) {
                        if(picker.ShowDialog(this)==DialogResult.OK) File.WriteAllText(picker.FileName,r.value);
                    }
                    status="Ready";
                    break;
                default: throw new Exception("Unknown action");
            }
            if(restart && mode>=0) await Switch(mode);
            if(status=="Working…") status="Settings saved";
            Save();
            if(r.action=="refresh" && IsRemote(prefs.Items[r.index].Source)) Send(new {kind="refreshed"});
        } catch(Exception ex) {
            if(r.action=="saveServer" || r.action=="resetServer" || r.action=="addServer") {
                status=ex is InvalidOperationException || ex is TimeoutException ? ex.Message :
                    "Could not save this server. Check the settings and selected core.";
                Send(new {kind="serverError",message=status});
                return;
            }
            status=ex.Message;
            Send(new {kind="error",message=status});
        } finally {
            busy=false;
            Publish();
        }
    }
    string[] lanAddresses=new string[0];
    static bool PrivateLanAddress(IPAddress address) {
        if(address.AddressFamily!=AddressFamily.InterNetwork) return false;
        byte[] octets=address.GetAddressBytes();
        return octets[0]==10 || (octets[0]==172 && octets[1]>=16 && octets[1]<=31) ||
            (octets[0]==192 && octets[1]==168);
    }
    static IPAddress[] FindLanAddresses() {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n=>n.OperationalStatus==OperationalStatus.Up && !n.Name.StartsWith("UnityEdge-",StringComparison.OrdinalIgnoreCase) &&
                (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet ||
                 n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 ||
                 n.NetworkInterfaceType==NetworkInterfaceType.GigabitEthernet ||
                 n.NetworkInterfaceType==NetworkInterfaceType.FastEthernetFx ||
                 n.NetworkInterfaceType==NetworkInterfaceType.FastEthernetT))
            .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
            .Select(entry=>entry.Address).Where(PrivateLanAddress).Distinct().ToArray();
    }
    static void CheckListener(IPAddress address,int port) {
        var listener=new TcpListener(address,port);
        try {listener.Start();}
        catch(SocketException) {throw new InvalidOperationException("Proxy address "+address+":"+port+" is already in use or unavailable.");}
        finally {listener.Stop();}
    }
    async Task SetLanSettings(bool enabled,int port) {
        if(port<1 || port>65535) throw new ArgumentException("LAN port must be between 1 and 65535.");
        bool oldEnabled=prefs.AllowLan;
        int oldPort=prefs.LanPort;
        if(oldEnabled==enabled && oldPort==port) return;
        if(enabled && mode>=0 && FindLanAddresses().Length==0)
            throw new InvalidOperationException("Connect to an Ethernet or Wi-Fi network with a private IPv4 address first.");
        int previousMode=mode;
        prefs.AllowLan=enabled;
        prefs.LanPort=port;
        if(previousMode<0 || (!oldEnabled && !enabled)) return;
        Exception failure;
        try {
            await Switch(previousMode);
            return;
        } catch(Exception ex) {failure=ex;}
        prefs.AllowLan=oldEnabled;
        prefs.LanPort=oldPort;
        if(mode<0 && !exiting) {
            try {await Switch(previousMode);}
            catch(Exception restore) {
                throw new InvalidOperationException("Previous LAN settings restored. Reconnect after fixing: "+restore.Message,failure);
            }
        }
        throw new InvalidOperationException("Previous LAN settings restored. "+failure.Message,failure);
    }
    async Task SetAppRoute(Request request) {
        var old=prefs.AppRoutes;
        var updated=new List<AppRoute>(old);
        bool activity=request.action=="activityRoute";
        if(activity) {
            if(request.index!=session || meter==null || meter.Apps==null || !meter.Apps.CanRoute(request.name))
                throw new InvalidOperationException("Application no longer available. Choose its executable under Routing.");
            AppRoute.SetObserved(updated,request.name,request.value);
        } else if(request.action=="addAppRoute") {
            if(request.value!="direct" && request.value!="vpn") throw new ArgumentException("Choose Direct or VPN.");
            using(var picker=new OpenFileDialog {
                Filter="Windows applications (*.exe)|*.exe",CheckFileExists=true,Multiselect=true,
                Title="Choose applications for routing"
            }) {
                if(picker.ShowDialog(this)!=DialogResult.OK) {status="Selection cancelled";return;}
                foreach(string file in picker.FileNames) {
                    if(!String.Equals(Path.GetExtension(file),".exe",StringComparison.OrdinalIgnoreCase) ||
                        file.IndexOfAny(new[]{';','*','?'})>=0)
                        throw new ArgumentException("Choose an executable path without wildcard or list characters.");
                    if(!updated.Any(rule=>String.Equals(rule.path,file,StringComparison.OrdinalIgnoreCase)))
                        updated.Add(new AppRoute {path=file,action=request.value});
                }
                if(updated.Count==old.Count) {status="Selected applications already have rules";return;}
            }
        } else {
            if(request.index<0 || request.index>=old.Count) throw new ArgumentException("Application rule is missing.");
            if(request.action=="removeAppRoute") updated.RemoveAt(request.index);
            else {
                if(request.value!="direct" && request.value!="vpn") throw new ArgumentException("Choose Direct or VPN.");
                if(old[request.index].action==request.value) {status="Application rule is already active";return;}
                updated[request.index]=new AppRoute {path=old[request.index].path,action=request.value};
            }
        }
        int previousMode=activity && !request.reconnect?-1:mode;
        prefs.AppRoutes=updated;
        Exception failure=null;
        try {
            if(previousMode>=0) await Switch(previousMode);
            if(activity) Save();
        } catch(Exception ex) {failure=ex;}
        if(failure!=null) {
            prefs.AppRoutes=old;
            if(previousMode>=0 && !exiting && (activity || mode<0)) {
                try {await Switch(previousMode);}
                catch(Exception restore) {
                    throw new InvalidOperationException("Previous rules kept. Reconnect after fixing: "+restore.Message,failure);
                }
            }
            throw new InvalidOperationException("Previous rules kept. "+failure.Message,failure);
        }
        status=activity && !request.reconnect?"Rule saved for the next connection":"Application routing saved";
    }
    void Stop(bool retainLock=false) {
        if(gameSession!=null) {gameSession.Dispose();gameSession=null;}
        lanAddresses=new string[0];
        var client=liveClient;
        liveClient=null;
        if(client!=null) client.Dispose();
        measuring=false;
        nextPing=0;
        activeRules=null;
        if(meter!=null && meter.Apps!=null) meter.Apps.Dispose();
        meter=null;
        ProxyGuard.Release();
        proxifier.Stop();
        if(process!=null) {
            EndCore(process);
            process=null;
        }
        mode=-1;
        if(!retainLock || !Locked) {
            if(protection!=null) protection.Dispose();
            protection=null;
            resolvedHost=resolvedAddress=null;
        }
        status="Disconnected";
    }
    async Task Switch(int target) {
        if(target==4 && mode!=4) ProxifierSession.CheckAvailable();
        if(target==4 && prefs.KillSwitch && prefs.AppRoutes.Any(rule=>rule.action=="direct"))
            throw new InvalidOperationException("Proxifier Direct rules require turning off Kill Switch or using VPN (TUN).");
        var profile=profiles.Length==0?null:profiles[prefs.Server];
        if(profile==null) throw new Exception("Import a subscription or share link first.");
        bool gaming=target==3;
        bool tun=target==2 || gaming, xray=Engine=="xray";
        int mtu=gaming?GamingMtu():prefs.Mtu;
        if((tun || prefs.KillSwitch || prefs.WebRtc) && !elevated) {
            prefs.Target=target;
            Save();
            try {
                using(var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--resume-tun") {
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Application.StartupPath
                })) {
                    if(child==null) throw new Exception("Could not restart UnityEdge as administrator.");
                }
            } catch(System.ComponentModel.Win32Exception ex) {
                if(mode>=0) prefs.Target=mode;
                if(ex.NativeErrorCode!=1223) throw;
                status="Administrator request cancelled";
                return;
            }
            status="Restarting as administrator…";
            BeginInvoke(new Action(ExitClient));
            return;
        }
        Stop(true);
        status="Starting "+Engine+"…";
        string address=Locked && resolvedHost==profile.Host?resolvedAddress:await profile.Resolve(xray);
        if(exiting) return;
        const int port=10808;
        var lan=prefs.AllowLan?FindLanAddresses():new IPAddress[0];
        CheckListener(IPAddress.Loopback,port);
        foreach(var host in lan) CheckListener(host,prefs.LanPort);
        bool split=prefs.Iran;
        string rules=split?Iran.ForCore(xray):null;
        var counters=new TrafficMeter(xray,split);
        var lanHosts=lan.Select(ip=>ip.ToString()).ToArray();
        string config=counters.Configure(profile.Config(xray,tun,address,port,mtu,rules,gaming,lanHosts,prefs.LanPort),tun,prefs.KillSwitch,prefs.AppRoutes,target==4);
        string adapter=Profile.Adapter(xray,gaming);
        try {
            if(gaming && xray) {
                var prepared=await SetupGaming(config,profile,address,mtu);
                if(exiting) {prepared.Item1.Dispose();return;}
                gameSession=prepared.Item1;
                config=prepared.Item2;
            }
            await ValidateConfig(profile,config,rules);
            if(exiting) return;
            if(prefs.KillSwitch || prefs.WebRtc) {
                var old=protection;
                protection=new NetworkProtection(prefs.KillSwitch,prefs.WebRtc,tun,Cores.Exe(Engine));
                if(old!=null) old.Dispose();
                resolvedHost=profile.Host;
                resolvedAddress=address;
            }
            process=StartCore(config,rules,false,Engine);
            for(int i=0;i<80;i++) {
                await Task.Delay(150);
                if(exiting) return;
                if(protection!=null && protection.Lost) throw new Exception("Windows network protection stopped.");
                if(process.HasExited) throw new Exception("Core startup failed. Check transport, credentials and adapter permissions.");
                var listeners=IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                bool ready=listeners.Contains(new IPEndPoint(IPAddress.Loopback,port)) &&
                    lan.All(host=>listeners.Contains(new IPEndPoint(host,prefs.LanPort))) &&
                    (!tun || NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name==adapter && n.OperationalStatus==OperationalStatus.Up));
                if(!ready) continue;
                if(tun && prefs.KillSwitch) protection.AllowTunnel(adapter);
                if(gameSession!=null && gameSession.bridge!=null) {
                    var link=gameSession;
                    var validation=await Task.WhenAll(new[]{link.main,link.backup}.Select(path=>
                        Task.Run(()=>path.Sample(3,180,48,lifetime.Token))));
                    if(exiting) return;
                    if(validation.Any(row=>row.All(n=>n<0))) throw new InvalidOperationException("Dual Path relay unreachable on one or both routes. Retest or disable Dual Path.");
                }
                if(target==4) await proxifier.Start(port,prefs.AppRoutes,counters.Subscriptions.AppVpnPort);
                // Explicit HTTP CONNECT keeps system-proxy browsers off the
                // unreliable QUIC path. Other apps still use TUN or Proxifier.
                if(target==0) ProxyGuard.Clear();
                else ProxyGuard.Enable(target!=4 || prefs.AppRoutes.Count==0);
                mode=target;
                lanAddresses=lanHosts;
                activeRules=rules;
                if(target!=4) counters.Apps=new AppUsage(tun,port,process.Id,xray && elevated);
                meter=counters;
                session++;
                if(upgrade==null) checkAgain=DateTime.MinValue;
                if(gameSession!=null) MonitorGame(gameSession,counters);
                status=Engine+" · "+(target==4?proxifier.Label+" · SOCKS5":tun?adapter+" · MTU "+mtu:"HTTP + SOCKS5 · 127.0.0.1:10808");
                return;
            }
            throw new Exception("Timed out waiting for the local interface.");
        } catch { Stop(true); throw; }
    }
}
