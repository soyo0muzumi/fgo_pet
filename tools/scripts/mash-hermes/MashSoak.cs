using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
class Soak {
    static int Main(string[] args) {
        using (var gate = new Mutex(false, "MashDesktop_RC4_OfflineProbe")) {
            try { if (!gate.WaitOne(0)) return 2; } catch(AbandonedMutexException) {}
            var dir=AppDomain.CurrentDomain.BaseDirectory;
            var stamp=DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string duration=args.Length==1 && args[0]=="--quick" ? "18" : "86400";
            var file=Path.Combine(dir,"run-"+stamp+".jsonl");
            int result=1;
            try {
                var start=new ProcessStartInfo(@"D:\environments\python\python.exe",
                    "-I -B probe.py ../../releases/Mash-P04-20261214 --seconds "+duration+" --evidence run-"+stamp+".jsonl");
                start.WorkingDirectory=dir;
                start.UseShellExecute=false;
                start.CreateNoWindow=true;
                using (var child=Process.Start(start)) {
                    child.WaitForExit();
                    result=child.ExitCode;
                }
            } finally {
                File.WriteAllText(file+".exit",DateTime.UtcNow.ToString("o")+" exit="+result);
                gate.ReleaseMutex();
            }
            return result;
        }
    }
}
