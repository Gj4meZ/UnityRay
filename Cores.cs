using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

static class Cores {
    public static string Root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"cores");
    public static string Version(string name) {
        string marker=Path.Combine(Root,name+".txt");
        return File.Exists(marker)?File.ReadAllText(marker).Trim():"missing";
    }
    public static string Exe(string name) {
        return Path.Combine(Root,name+"-"+Version(name),Binary(name));
    }
    static string Binary(string name) { return name=="xray"?"unityxray.exe":"unitysingbox.exe"; }

    public class Release {
        public string tag_name {get;set;}
        public Asset[] assets {get;set;}
    }
    public class Asset {
        public string name {get;set;}
        public string browser_download_url {get;set;}
        public string digest {get;set;}
    }
    public static string Update(string name,bool checkOnly=false) {
        bool xray=name=="xray";
        string repo=xray?"XTLS/Xray-core":"SagerNet/sing-box";
        using(var web=new WebClient()) {
            web.Headers["User-Agent"]="UnityEdge";
            var release=new JavaScriptSerializer().Deserialize<Release>(
                web.DownloadString("https://api.github.com/repos/"+repo+"/releases/latest"));
            string tag=release.tag_name;
            if(!System.Text.RegularExpressions.Regex.IsMatch(tag,@"^v[\d.]+$")) throw new Exception("Invalid release tag");
            if(checkOnly || (Version(name)==tag && File.Exists(Exe(name)))) return tag;
            string filename=xray?"Xray-windows-64.zip":"sing-box-"+tag.Substring(1)+"-windows-amd64.zip";
            var asset=release.assets.Single(a=>a.name==filename);
            string url="https://github.com/"+repo+"/releases/download/"+tag+"/"+filename;
            if(asset.browser_download_url!=url) throw new Exception("Unexpected asset URL");
            byte[] data=web.DownloadData(url);
            using(var sha=SHA256.Create()) {
                var hash=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
                if(asset.digest!="sha256:"+hash) throw new Exception("SHA256 verification failed");
            }
            string dir=Path.Combine(Root,name+"-"+tag);
            Directory.CreateDirectory(dir);
            using(var archive=new ZipArchive(new MemoryStream(data))) {
                foreach(var item in archive.Entries)
                    if(item.Name==name+".exe" || item.Name=="libcronet.dll" || item.Name=="wintun.dll" ||
                       item.Name=="LICENSE" || item.Name=="LICENSE-Wintun")
                        item.ExtractToFile(Path.Combine(dir,item.Name==name+".exe"?Binary(name):item.Name),true);
                if(!archive.Entries.Any(e=>e.Name==name+".exe")) throw new Exception("Executable missing");
            }
            string marker=Path.Combine(Root,name+".txt");
            File.WriteAllText(marker+".tmp",tag);
            if(File.Exists(marker)) File.Replace(marker+".tmp",marker,null);
            else File.Move(marker+".tmp",marker);
            return tag;
        }
    }
}
