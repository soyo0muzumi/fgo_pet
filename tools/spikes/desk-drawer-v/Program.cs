using System.IO;
using System.Text.Json;
using System.Windows;

namespace DeskDrawerPreview;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool selfTest = args.Length == 2 && args[0] is "--selftest" or "--spreadtest" or "--pointertest";
        if (!selfTest && args.Length != 0) return 2;
        string dir = selfTest ? Path.GetFullPath(args[1]) : Directory.CreateTempSubdirectory("desk-drawer-review-").FullName;
        if (selfTest && Directory.Exists(dir)) return 2;
        Directory.CreateDirectory(dir);
        var run = Guid.NewGuid().ToString("N");
        void Log(string stage, string result) => File.AppendAllText(Path.Combine(dir,"events.jsonl"),
            JsonSerializer.Serialize(new { utc=DateTimeOffset.UtcNow, run, stage, result })+Environment.NewLine);
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Log("start","assets");
            var drawer = new Drawer(new DrawerAssets(AppContext.BaseDirectory), Log, activateOnClick: !selfTest);
            app.MainWindow=drawer;
            if (selfTest)
                drawer.Loaded += async (_,_) =>
                {
                    try {
                        if(args[0]=="--spreadtest")await SpreadChecks.Run(drawer,dir);
                        else if(args[0]=="--pointertest")await PointerChecks.Run(drawer,dir);
                        else await DrawerChecks.Run(drawer,dir);
                        Log("verification","pass"); app.Shutdown(0);
                    }
                    catch(Exception e) { Log("verification",e.Message); app.Shutdown(1); }
                };
            Log("window","start");
            return app.Run(drawer);
        }
        catch (Exception error)
        {
            Log("failed",error.GetType().Name);
            if (!selfTest) MessageBox.Show("抽屉未能启动，请核对程序旁的素材清单和 layers 目录。","边缘文具抽屉");
            return 1;
        }
    }
}
