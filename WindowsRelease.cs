using System;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class WindowsRelease {
    const string Repo="Gj4meZ/UnityRay";
    internal static void CleanDownloads(string folder) {
        string parent=Path.Combine(folder,"Updates");
        try {
            if(!Directory.Exists(parent) || (File.GetAttributes(parent)&FileAttributes.ReparsePoint)!=0) return;
            foreach(var dir in Directory.GetDirectories(parent)) {
                if(!Regex.IsMatch(Path.GetFileName(dir),@"\A[a-f0-9]{32}\z") ||
                    (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0) continue;
                foreach(string file in Directory.GetFiles(dir,"UnityRay-*-windows-x64-setup.exe")) {
                    if(File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddDays(-1) &&
                        Regex.IsMatch(Path.GetFileName(file),@"\AUnityRay-[0-9]+\.[0-9]+\.[0-9]+-windows-x64-setup\.exe\z"))
                        File.Delete(file);
                }
                if(!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    internal class Release {
        public string tag_name {get;set;}
        public bool prerelease {get;set;}
        public bool draft {get;set;}
        public Asset[] assets {get;set;}
    }
    internal class Asset {
        public string name {get;set;}
        public string browser_download_url {get;set;}
        public string state {get;set;}
        public string digest {get;set;}
        public long size {get;set;}
        public Version Version;
    }
    internal static Asset Select(string json, Version installed) {
        var releases=new JavaScriptSerializer {MaxJsonLength=4000000}.Deserialize<Release[]>(json);
        Asset winner=null;
        foreach(var release in releases) {
            Version version;
            if(release==null || release.draft || release.prerelease ||
                !Regex.IsMatch(release.tag_name??"", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(release.tag_name.Substring(1),out version) || version<=installed ||
                (winner!=null && version<=winner.Version)) continue;
            var expected="UnityRay-"+version+"-windows-x64-setup.exe";
            var url="https://github.com/"+Repo+"/releases/download/"+release.tag_name+"/"+expected;
            var asset=(release.assets??new Asset[0]).FirstOrDefault(a=>a!=null && a.state=="uploaded" &&
                a.name==expected && a.browser_download_url==url && a.size>0 && a.size<=536870912 &&
                Regex.IsMatch(a.digest??"", @"\Asha256:[a-f0-9]{64}\z"));
            if(asset!=null) {winner=asset; winner.Version=version;}
        }
        return winner;
    }
    static HttpClient Client(IWebProxy route) {
        var h=new HttpClientHandler {AllowAutoRedirect=false,UseProxy=route!=null,UseCookies=false};
        if(route!=null) h.Proxy=route;
        var client=new HttpClient(h){Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=4000000};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("UnityRay/Windows");
        return client;
    }
    internal static async Task<Asset> Check(IWebProxy proxy,Version installed,CancellationToken cancel) {
        using(var client=Client(proxy))
        using(var response=await client.GetAsync("https://api.github.com/repos/"+Repo+"/releases?per_page=30",cancel)) {
            response.EnsureSuccessStatusCode();
            return Select(await response.Content.ReadAsStringAsync(),installed);
        }
    }
    internal static async Task CopyVerified(Stream input,Stream output,Asset asset,Action<long> progress,CancellationToken token) {
        var buffer=new byte[65536];
        long read=0,next=0;
        using(var sha=SHA256.Create()) {
            int n;
            while((n=await input.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))!=0) {
                token.ThrowIfCancellationRequested();
                read+=n;
                if(read>asset.size) throw new InvalidDataException("Unexpected installer size.");
                sha.TransformBlock(buffer,0,n,null,0);
                await output.WriteAsync(buffer,0,n,token).ConfigureAwait(false);
                if(read>=next) {progress(read);next=read+Math.Max(1L,asset.size/150);}
            }
            sha.TransformFinalBlock(buffer,0,0);
            string digest="sha256:"+BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
            if(read!=asset.size || digest!=asset.digest) throw new InvalidDataException("Installer verification failed.");
        }
    }
    internal static async Task Download(Asset asset,IWebProxy proxy,string path,Action<long> progress,CancellationToken token) {
        using(var client=Client(proxy)) {
            var url=new Uri(asset.browser_download_url);
            for(int i=0;i<4;i++) {
                using(var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)) {
                    if((int)response.StatusCode>=300 && (int)response.StatusCode<400) {
                        var next=response.Headers.Location;
                        if(next==null || !next.IsAbsoluteUri || next.Scheme!="https" || !next.IsDefaultPort ||
                            next.UserInfo!="" || !(next.Host=="github.com" || next.Host=="release-assets.githubusercontent.com" ||
                            next.Host=="objects.githubusercontent.com")) throw new InvalidDataException("Unexpected installer redirect.");
                        url=next;
                        continue;
                    }
                    response.EnsureSuccessStatusCode();
                    using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using(token.Register(()=>input.Dispose()))
                    using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
                        await CopyVerified(input,file,asset,progress,token).ConfigureAwait(false);
                    return;
                }
            }
        }
        throw new InvalidDataException("Too many installer redirects.");
    }
}

partial class UnityEdge {
    WindowsRelease.Asset upgrade;
    CancellationTokenSource updateDownload;
    readonly CancellationTokenSource lifetime=new CancellationTokenSource();
    DateTime checkAgain;
    bool checking;
    object updateDisplay;
    void DisplayUpdate(string phase,long bytes=0,int seconds=0) {
        updateDisplay=new {kind="appUpdate",phase,bytes,seconds,total=upgrade==null?0:upgrade.size,
            version=upgrade==null?"":upgrade.Version.ToString()};
        Send(updateDisplay);
    }
    IWebProxy UpdateRoute() {return mode>=0 && meter!=null?meter.Subscriptions.Proxy:null;}
    async void CheckWindowsUpdate(bool manual=false) {
        if(checking || updateDownload!=null || exiting || (!manual && checkAgain>DateTime.UtcNow)) return;
        if(Locked && mode<0) {
            if(manual) Send(new {kind="pending",message="Network locked. Reconnect to check for updates."});
            return;
        }
        checking=true;
        checkAgain=DateTime.UtcNow.AddMinutes(20);
        try {
            if(manual) DisplayUpdate("checking");
            var version=typeof(UnityEdge).Assembly.GetName().Version;
            var found=await WindowsRelease.Check(UpdateRoute(),version,lifetime.Token);
            if(exiting) return;
            checkAgain=DateTime.UtcNow.AddHours(4);
            upgrade=found;
            DisplayUpdate(found==null?"ready":"available");
            if(manual && found==null) Send(new {kind="pending",message="UnityRay is up to date."});
        } catch(Exception) {
            if(!exiting && manual) {
                DisplayUpdate(upgrade==null?"ready":"available");
                Send(new {kind="pending",message="Could not check GitHub. Try again later."});
            }
        } finally {checking=false;}
    }
    async Task InstallUpdate() {
        if(busy || checking || updateDownload!=null || delayTest!=null || gameTest!=null || (Locked && mode<0)) {
            Send(new {kind="pending",message="Finish the current task or reconnect before updating."});
            return;
        }
        if(upgrade==null) {CheckWindowsUpdate(true);return;}
        var source=updateDownload=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        source.CancelAfter(TimeSpan.FromMinutes(15));
        var token=source.Token;
        string directory=Path.Combine(folder,"Updates",Guid.NewGuid().ToString("N"));
        string path=Path.Combine(directory,upgrade.name);
        bool launched=false;
        try {
            Directory.CreateDirectory(directory);
            DisplayUpdate("download");
            var ui=new Progress<long>(n=>{if(updateDownload==source && !token.IsCancellationRequested) DisplayUpdate("download",n);});
            await WindowsRelease.Download(upgrade,UpdateRoute(),path,n=>((IProgress<long>)ui).Report(n),token);
            token.ThrowIfCancellationRequested();
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                using(var hash=SHA256.Create()) {
                    var digest=await Task.Run(()=>BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant());
                    if("sha256:"+digest!=upgrade.digest) throw new InvalidDataException("Installer changed after verification.");
                }
                for(int seconds=5;seconds>0;seconds--) {
                    DisplayUpdate("countdown",upgrade.size,seconds);
                    await Task.Delay(1000,token);
                }
                token.ThrowIfCancellationRequested();
                DisplayUpdate("install",upgrade.size);
                int pid=Process.GetCurrentProcess().Id;
                // The verified installer acknowledges the handoff before the app drops its connection.
                using(var accepted=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\UnityRay.Update."+pid))
                using(var installer=Process.Start(new ProcessStartInfo(path,"/S /UNITYRAY_PID="+pid+" /D="+Application.StartupPath) {
                    UseShellExecute=false,WorkingDirectory=directory
                })) {
                    if(installer==null || !await Task.Run(()=>accepted.WaitOne(30000)))
                        throw new InvalidOperationException("Installer did not acknowledge the update.");
                    launched=true;
                }
            }
            ExitClient();
        } catch(Exception ex) {
            if(!exiting) {
                DisplayUpdate("available");
                Send(new {kind="pending",message=token.IsCancellationRequested?"Update cancelled.":ex is InvalidDataException?ex.Message:"Could not update UnityRay. Click to retry."});
            }
        } finally {
            if(!launched) {
                try {File.Delete(path);Directory.Delete(directory);} catch(Exception) {}
            }
            updateDownload=null;
            source.Dispose();
        }
    }
}
