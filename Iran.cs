using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

static class Iran {
    static readonly string marker=Path.Combine(Cores.Root,"iran.txt");
    static readonly string bundled=Path.Combine(Cores.Root,"iran-bundled");
    static readonly string[] Files={"geoip.dat","geosite.dat","geoip-ir.srs","geosite-category-ir.srs"};
    public static string Current {
        get {
            try {
                if(File.Exists(marker)) {
                    string name=File.ReadAllText(marker).Trim();
                    Guid id;
                    if(name.StartsWith("iran-",StringComparison.Ordinal) && Guid.TryParseExact(name.Substring(5),"N",out id)) {
                        string updated=Path.Combine(Cores.Root,name);
                        if(Files.All(file=>Inspect(updated,file)==null)) return updated;
                    }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            return bundled;
        }
    }
    static string Inspect(string folder,string name) {
        if(folder==null) return "Missing";
        try {
            using(var f=File.OpenRead(Path.Combine(folder,name))) {
                if(f.Length<8) return "Incomplete";
                if(name.EndsWith(".dat")) return f.ReadByte()==10?null:"Invalid";
                return f.ReadByte()=='S' && f.ReadByte()=='R' && f.ReadByte()=='S'?null:"Invalid";
            }
        } catch(FileNotFoundException) {return "Missing";}
        catch(DirectoryNotFoundException) {return "Missing";}
        catch(Exception) {return "Unreadable";}
    }
    public static object Database(string active) {
        string dir=null;
        try {dir=Current;} catch(Exception) {}
        var files=Files.Select(name=>{
            string error=Inspect(dir,name);
            long size=0;
            string date="";
            if(error==null) try {
                var info=new FileInfo(Path.Combine(dir,name));
                size=info.Length;
                date=info.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
            } catch(Exception) {error="Unreadable";}
            return new {name,error,size,date};
        }).ToArray();
        return new {files,pending=active!=null && active!=dir};
    }
    public static string ForCore(bool xray) {
        string dir=Current;
        foreach(string name in Files.Where(f=>f.EndsWith(xray?".dat":".srs"))) {
            string error=Inspect(dir,name);
            if(error!=null) throw new Exception(error+" "+name+". Open Routing and update from GitHub.");
        }
        return dir;
    }
    public static void Check(Profile profile,bool xray,bool tun,string folder) {
        var info=new ProcessStartInfo(Cores.Exe(xray?"xray":"sing-box"),xray?"run -test -c stdin:":"check -c stdin") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true
        };
        if(xray) info.EnvironmentVariables["XRAY_LOCATION_ASSET"]=folder;
        using(var test=Process.Start(info)) {
            test.StandardInput.Write(profile.Config(xray,tun,"192.0.2.1",18988,1400,folder));
            test.StandardInput.Close();
            if(!test.WaitForExit(30000)) {
                test.Kill();
                throw new Exception("Rule validation timed out.");
            }
            if(test.ExitCode!=0) throw new Exception((xray?"Xray":"sing-box")+" rejected Iran rules.");
        }
    }
    public static void Update() {
        string name="iran-"+Guid.NewGuid().ToString("N");
        string dir=Path.Combine(Cores.Root,name);
        Directory.CreateDirectory(dir);
        try {
            using(var web=new WebClient()) {
                web.Headers["User-Agent"]="UnityEdge";
                var json=new JavaScriptSerializer();
                var release=json.Deserialize<Cores.Release>(web.DownloadString(
                    "https://api.github.com/repos/FDeghy/Iran-v2ray-rules/releases/latest"));
                foreach(var file in new[]{"geoip.dat","geosite.dat"}) {
                    var asset=release.assets.Single(a=>a.name==file);
                    if(!asset.browser_download_url.StartsWith("https://github.com/FDeghy/Iran-v2ray-rules/releases/download/",StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Invalid rule URL.");
                    byte[] data=web.DownloadData(asset.browser_download_url);
                    using(var sha=SHA256.Create()) {
                        string digest=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
                        if("sha256:"+digest!=asset.digest) throw new Exception("Invalid "+file+" checksum.");
                    }
                    File.WriteAllBytes(Path.Combine(dir,file),data);
                }
                web.Headers["User-Agent"]="UnityEdge";
                var commit=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(web.DownloadString(
                    "https://api.github.com/repos/Chocolate4U/Iran-sing-box-rules/commits/rule-set"))["sha"];
                foreach(var file in new[]{"geoip-ir.srs","geosite-category-ir.srs"})
                    web.DownloadFile("https://raw.githubusercontent.com/Chocolate4U/Iran-sing-box-rules/"+commit+"/"+file,Path.Combine(dir,file));
            }
            var sample=Profile.Parse("trojan://test@example.org:443")[0];
            foreach(bool xray in new[]{true,false}) Check(sample,xray,true,dir);
            File.WriteAllText(marker+".tmp",name);
            if(File.Exists(marker)) File.Replace(marker+".tmp",marker,null);
            else File.Move(marker+".tmp",marker);
        } catch {
            Directory.Delete(dir,true);
            throw;
        }
    }
}
