using System.Text;

namespace UwfConsoleSetup;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool silent = Has(args, "/S") || Has(args, "--silent");

        var opt = new InstallOptions
        {
            TargetDir = Value(args, "/TARGET=") ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UwfConsole"),
            Autostart = BoolValue(args, "/TASK=", true),
            LaunchAfter = BoolValue(args, "/LAUNCH=", !silent),
        };
        bool shortcuts = BoolValue(args, "/SHORTCUTS=", true);
        opt.DesktopShortcut = shortcuts;
        opt.StartMenuShortcut = shortcuts;
        opt.TweakIds = ParseTweaks(Value(args, "/TWEAKS="));

        if (silent)
        {
            bool ok = Installer.Install(opt, (_, _) => { }, out var error);
            var report = string.Join(Environment.NewLine, new[]
            {
                "uwfconsole setup",
                "target=" + opt.TargetDir,
                "autostart=" + opt.Autostart,
                "shortcuts=" + shortcuts,
                "tweaks=" + string.Join(",", opt.TweakIds),
                "uwfFeature=" + Installer.LastFeatureOutcome + " (" + Installer.LastFeatureName + ")",
                "result=" + (ok ? "OK" : "FAIL"),
                "error=" + error,
            }) + Environment.NewLine;
            var path = Value(args, "/LOG=");
            if (!string.IsNullOrWhiteSpace(path))
            {
                try { File.WriteAllText(path!, report, new UTF8Encoding(false)); } catch { }
            }
            return ok ? 0 : 1;
        }

        ApplicationConfiguration.Initialize();

        int uiIndex = Array.FindIndex(args, a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase));
        if (uiIndex >= 0)
        {
            var dir = uiIndex + 1 < args.Length && !args[uiIndex + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[uiIndex + 1]
                : Path.Combine(Path.GetTempPath(), "uwfsetup_shots");
            var wizard = new SetupForm();
            wizard.Shown += async (_, _) =>
            {
                try { await wizard.RunUiTestAsync(dir); }
                catch (Exception ex) { Installer.Log("截图测试失败：" + ex.Message); }
                finally { Application.Exit(); }
            };
            Application.Run(wizard);
            return 0;
        }

        Application.Run(new SetupForm());
        return 0;
    }

    private static bool Has(string[] args, string key) =>
        args.Any(a => a.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static string? Value(string[] args, string prefix)
    {
        var hit = args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return hit == null ? null : hit[prefix.Length..].Trim().Trim('"');
    }

    private static bool BoolValue(string[] args, string prefix, bool fallback)
    {
        var raw = Value(args, prefix);
        if (raw == null) return fallback;
        return raw is "1" or "true" or "yes" or "on";
    }

    private static List<string> ParseTweaks(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw == "0" || raw.Equals("none", StringComparison.OrdinalIgnoreCase))
            return new List<string>();
        if (raw is "1" or "default" or "true")
            return Tweaks.All.Where(t => t.DefaultOn).Select(t => t.Id).ToList();
        if (raw.Equals("all", StringComparison.OrdinalIgnoreCase))
            return Tweaks.All.Select(t => t.Id).ToList();
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(id => Tweaks.Find(id) != null)
            .Distinct()
            .ToList();
    }
}