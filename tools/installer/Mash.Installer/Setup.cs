using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("Mash Desktop 安装程序")]
[assembly: AssemblyProduct("Mash Desktop")]
[assembly: AssemblyVersion("0.99.4.0")]

internal static class Setup
{
    private const string Caption = "Mash Desktop 安装程序";

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        if (MessageBox.Show("要为当前用户安装 Mash Desktop 吗？\n\n请先退出正在运行的玛修。" +
            "程序将安装到本地应用目录，并在开始菜单中添加快捷方式。\n" +
            "需要 Microsoft Edge WebView2。角色包单独提供，已保存的个人资料会保留。",
            Caption, MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) != DialogResult.OK) return 1602;

        string file = Path.Combine(Path.GetTempPath(), "Mash-" + Guid.NewGuid().ToString("N") + ".msi");
        bool created = false;
        try
        {
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Mash.msi"))
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                source.CopyTo(output);
            }

            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                "/i \"" + file + "\" /qb /norestart") {
                UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory
            };
            using (var installer = Process.Start(info))
            {
                installer.WaitForExit();
                int code = installer.ExitCode;
                if (code == 0 || code == 3010)
                    MessageBox.Show((code == 3010 ? "请重启电脑后使用。" : "安装完成。") +
                        "\n从开始菜单打开 Mash Desktop。首次使用可在设置的玛修档案中导入单独提供的角色包。",
                        Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                else if (code != 1602)
                    MessageBox.Show("安装未完成。Windows Installer 错误码 " + code, Caption,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return code;
            }
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException ||
                  ex is System.ComponentModel.Win32Exception)) throw;
            MessageBox.Show("无法启动安装，请确认临时目录可写且 Windows Installer 可用。",
                Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1603;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
