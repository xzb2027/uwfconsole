using System.Diagnostics;
using System.Text;
using UwfConsole.Services;

namespace UwfConsole;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // 安装程序/卸载脚本使用的隐藏入口
        if (args.Any(a => a.Equals("--install-autostart-task", StringComparison.OrdinalIgnoreCase)))
        {
            var r = AutostartManager.Enable();
            return r.Ok ? 0 : 1;
        }
        if (args.Any(a => a.Equals("--remove-autostart-task", StringComparison.OrdinalIgnoreCase)))
        {
            var r = AutostartManager.Disable();
            return r.Ok ? 0 : 1;
        }
        if (args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            return RunUninstall();
        }

        // 无人值守自检（不显示界面）
        if (args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            int idx = Array.FindIndex(args, a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase));
            var outFile = idx + 1 < args.Length && !args[idx + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[idx + 1]
                : Path.Combine(Path.GetTempPath(), "uwfconsole_selftest.txt");
            bool writeTest = args.Any(a => a.Equals("--write-test", StringComparison.OrdinalIgnoreCase));
            SelfTest.Run(outFile, writeTest);
            return 0;
        }

        bool uiTest = args.Any(a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase));
        string? uiTestDir = null;
        if (uiTest)
        {
            int idx = Array.FindIndex(args, a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase));
            if (idx + 1 < args.Length && !args[idx + 1].StartsWith("--", StringComparison.Ordinal)) uiTestDir = args[idx + 1];
        }

        // 单实例：已有实例运行时，通知它弹出面板后退出
        using var mutex = new Mutex(true, "UwfConsole_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            // 注意：HWND_BROADCAST 不会把 RegisterWindowMessage 消息送达 WinForms 隐藏窗体，
            // 必须按标题找到已有实例的顶层窗口后直接 PostMessage。
            IntPtr hwnd = IntPtr.Zero;
            for (int i = 0; i < 15 && hwnd == IntPtr.Zero; i++)
            {
                hwnd = NativeMethods.FindWindow(null, NativeMethods.WindowTitle);
                if (hwnd == IntPtr.Zero) Thread.Sleep(100);
            }
            if (hwnd != IntPtr.Zero)
            {
                bool ok = NativeMethods.PostMessage(hwnd, NativeMethods.ShowPanelMessage, IntPtr.Zero, IntPtr.Zero);
                AppLogger.Log($"已有实例运行，已通知其弹出面板 hwnd=0x{hwnd.ToInt64():X} ok={ok}");
            }
            else
            {
                AppLogger.Log("已有实例运行，但未找到其窗口，无法弹出面板");
            }
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            try { AppLogger.Log("未处理异常：" + e.Exception); } catch { }
            if (!uiTest)
            {
                MessageBox.Show("程序发生未处理的错误：\n\n" + e.Exception.Message, "UWF 系统保护控制台",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        bool startHidden = args.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase) || a.Equals("--hidden", StringComparison.OrdinalIgnoreCase));
        using var form = new MainForm(startHidden, uiTest, uiTestDir);
        Application.Run(form);

        GC.KeepAlive(mutex);
        return 0;
    }

    /// <summary>由“设置 → 应用 → 已安装的应用”调用：带管理员清单，会自然弹出 UAC，然后交给 Uninstall.ps1。</summary>
    private static int RunUninstall()
    {
        var script = Path.Combine(AppContext.BaseDirectory, "Uninstall.ps1");
        if (!File.Exists(script))
        {
            MessageBox.Show("找不到卸载脚本 Uninstall.ps1，无法自动卸载。\n\n可以退出托盘里的控制台后，手动删除安装目录。",
                "卸载 UWF 控制台", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        var answer = MessageBox.Show(
            "确定卸载 UWF 系统保护控制台？\n\n· 删除开机自启任务与快捷方式\n· 按安装时记录的原始值恢复“减少写入”的系统设置\n· UWF 当前的保护设置不会被改动",
            "卸载 UWF 控制台", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes) return 0;

        var ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        try
        {
            var psi = new ProcessStartInfo(ps) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-ExecutionPolicy");
            psi.ArgumentList.Add("Bypass");
            psi.ArgumentList.Add("-File");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add("-Quiet");
            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("启动卸载程序失败：" + ex.Message, "卸载 UWF 控制台",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}