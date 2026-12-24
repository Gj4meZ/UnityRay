using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
static class UpdateFixture {
    static int Main(string[] args) {
        try {
            var path=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if(args.Length==0) {
                if(!File.Exists(Path.Combine(path,"installed.txt"))) return 3;
                File.WriteAllText(Path.Combine(path,"reopened.txt"),"OK");
                return 0;
            }
            int pid=Process.GetCurrentProcess().Id;
            using(var gate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\UnityRay.Update."+pid))
            using(var file=new FileStream(args[0],FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var child=Process.Start(new ProcessStartInfo(args[0],"/S /UNITYRAY_PID="+pid+" /D="+path){UseShellExecute=false})) {
                if(!gate.WaitOne(12000)) return 4;
                Thread.Sleep(400);
                return File.Exists(Path.Combine(path,"installed.txt"))?5:0;
            }
        } catch {return 6;}
    }
}
