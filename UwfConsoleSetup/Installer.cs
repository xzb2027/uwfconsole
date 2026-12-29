using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace UwfConsoleSetup;

internal sealed class InstallOptions
{
    public string TargetDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UwfConsole");
    public bool Autostart = true;
    public bool DesktopShortcut = true;
    public bool StartMenuShortcut = true;
    public bool LaunchAfter = true;
    public List<string> TweakIds = new();
}

internal sealed class SetupState
{
    public string Version { get; set; } = "";
    public string InstalledAt { get; set; } = "";
    public string TargetDir { get; set; } = "";
    public List<StateItem> Items { get; set; } = new();
}

internal sealed class StateItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public List<RevertEntry> Reverts { get; set; } = new();
}

internal static class Installer
{
    public const string AppName = "UWF 系统保护控制台";
    public const string ExeName = "UwfConsole.exe";
    public const string ScriptName = "Uninstall.ps1";
    public const string StateName = "setup-state.json";
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\UwfConsole";

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "2.0.0";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string LogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "UwfConsole", "setup.log");

    public static void Log(string message)
    {
        try
        {
            var dir = Path.GetDirectoryName(LogPath)!;
            Directory.CreateDirectory(dir);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}",
                new UTF8Encoding(false));
        }
        catch { }
    }

    /// <summary>当前会话是否已开启 UWF：开启时安装内容重启后会丢失。</summary>
    public static bool? IsUwfEnabledNow()
    {
        try
        {
            var uwfmgr = Path.Combine(Environment.SystemDirectory, "uwfmgr.exe");
            if (!File.Exists(uwfmgr)) return null;
            var psi = new ProcessStartInfo(uwfmgr, "get-config")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.Unicode,
                StandardErrorEncoding = Encoding.Unicode,
            };
            using var p = Process.Start(psi);
            if (p == null) return null;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(8000);
            foreach (var line in text.Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith("筛选状态", StringComparison.Ordinal))
                    return t.Contains("开启", StringComparison.Ordinal) || t.Contains("启用", StringComparison.Ordinal);
                if (t.StartsWith("Filter state", StringComparison.OrdinalIgnoreCase))
                    return t.Contains("ON", StringComparison.OrdinalIgnoreCase);
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------ UWF 可选功能（组件）

    public enum UwfFeatureOutcome
    {
        Unknown,              // 尚未检查
        AlreadyEnabled,       // 系统已经启用
        EnabledNeedsRestart,  // 本次已自动启用，重启后生效
        Unavailable,          // 当前 Windows 版本不含该可选功能
        Failed,               // 自动启用失败（DISM 报错 / 权限 / 组件存储等）
    }

    public static UwfFeatureOutcome LastFeatureOutcome { get; internal set; } = UwfFeatureOutcome.Unknown;
    public static string LastFeatureName { get; private set; } = "";
    public static bool LastAutostartOk { get; internal set; }

    /// <summary>
    /// UWF 在 Windows 里是可选功能（Optional Feature）。全新系统只装系统没开这个功能时，
    /// uwfmgr.exe 不存在，所有 UWF 设置都无从谈起，必须先用 DISM 启用：
    ///   dism /online /enable-feature /featurename:Client-UnifiedWriteFilter /all /norestart
    /// 客户端（企业版 / 教育版 / IoT 企业版）叫 Client-UnifiedWriteFilter，Server 叫 UnifiedWriteFilter。
    /// </summary>
    private static readonly string[] UwfFeatureCandidates =
    {
        "Client-UnifiedWriteFilter",
        "UnifiedWriteFilter",
    };

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int MultiByteToWideChar(uint codePage, uint flags, byte[] multiByteStr, int cbMultiByte,
        [Out] char[]? wideCharStr, int cchWideChar);

    private const uint CpAcp = 0;

    /// <summary>DISM 重定向输出是系统 ANSI 代码页（中文系统为 GBK），不能按 UTF-8 / UTF-16 读。</summary>
    private static string DecodeAnsi(byte[] bytes)
    {
        if (bytes.Length == 0) return "";
        try
        {
            int n = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, null, 0);
            if (n <= 0) return Encoding.Latin1.GetString(bytes);
            var chars = new char[n];
            MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, chars, n);
            return new string(chars);
        }
        catch
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>运行 dism.exe，原始字节读取 stdout/stderr 再按 ANSI 解码，避免中文系统乱码。</summary>
    private static bool RunDism(string arguments, int timeoutMs, out int exitCode, out string output)
    {
        exitCode = -1;
        output = "";
        try
        {
            var dism = Path.Combine(Environment.SystemDirectory, "dism.exe");
            if (!File.Exists(dism))
            {
                output = "系统里没有 dism.exe";
                return false;
            }
            var psi = new ProcessStartInfo(dism, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null)
            {
                output = "无法启动 dism.exe";
                return false;
            }
            var outTask = Task.Run(() =>
            {
                using var ms = new MemoryStream();
                p.StandardOutput.BaseStream.CopyTo(ms);
                return ms.ToArray();
            });
            var errTask = Task.Run(() =>
            {
                using var ms = new MemoryStream();
                p.StandardError.BaseStream.CopyTo(ms);
                return ms.ToArray();
            });
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                output = $"dism 超时（>{timeoutMs / 1000} 秒）";
                return false;
            }
            // 必须拿到退出码后再取输出：WaitForExit(int) 不保证异步输出已冲刷完
            byte[] ob = outTask.GetAwaiter().GetResult();
            byte[] eb = errTask.GetAwaiter().GetResult();
            exitCode = p.ExitCode;
            output = (DecodeAnsi(ob) + "\n" + DecodeAnsi(eb)).Trim();
            return true;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return false;
        }
    }

    private static string? ParseDismFeatureState(string output)
    {
        foreach (var raw in output.Split('\n'))
        {
            var t = raw.Trim();
            int colon = t.IndexOf(':');
            int full = t.IndexOf('：');
            if (full >= 0 && (colon < 0 || full < colon)) colon = full;
            if (colon <= 0) continue;
            var key = t[..colon].Trim();
            var val = t[(colon + 1)..].Trim();
            if (key.Equals("状态", StringComparison.Ordinal) || key.Equals("State", StringComparison.OrdinalIgnoreCase))
                return val;
        }
        return null;
    }

    private enum FeatureStateKind { Unknown, Disabled, Enabled, PendingEnable, PendingDisable }

    private static FeatureStateKind ClassifyFeatureState(string state)
    {
        var s = state.Trim();
        if (s.Length == 0) return FeatureStateKind.Unknown;
        bool pending = s.Contains("挂起", StringComparison.Ordinal) || s.Contains("等待", StringComparison.Ordinal) ||
                       s.Contains("pending", StringComparison.OrdinalIgnoreCase);
        bool disabled = s.Contains("已禁用", StringComparison.Ordinal) || s.Contains("未启用", StringComparison.Ordinal) ||
                        s.Contains("禁用", StringComparison.Ordinal) ||
                        s.Contains("Disabled", StringComparison.OrdinalIgnoreCase) ||
                        s.StartsWith("Disable", StringComparison.OrdinalIgnoreCase);
        bool enabled = !disabled &&
                       (s.Contains("已启用", StringComparison.Ordinal) || s.StartsWith("Enabled", StringComparison.OrdinalIgnoreCase) ||
                        s.StartsWith("Enable", StringComparison.OrdinalIgnoreCase));
        if (pending) return disabled ? FeatureStateKind.PendingDisable : FeatureStateKind.PendingEnable;
        if (enabled && !disabled) return FeatureStateKind.Enabled;
        if (disabled) return FeatureStateKind.Disabled;
        return FeatureStateKind.Unknown;
    }

    /// <summary>取 DISM 输出里最有用的报错行（含“错误/Error/0x”的那一行，否则最后一行）。</summary>
    private static string DismKeyLine(string output)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        var hit = lines.LastOrDefault(l => l.Contains("错误", StringComparison.Ordinal) ||
                                           l.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                                           l.Contains("0x", StringComparison.OrdinalIgnoreCase));
        var text = hit ?? lines.LastOrDefault() ?? "";
        return text.Length > 160 ? text[..160] + "…" : text;
    }

    /// <summary>
    /// 确保 Windows 的 UWF 可选功能已启用；全新机器上由安装程序自动启用，不再需要用户自己进 cmd 手动开启。
    /// 已启用时什么都不做；从“未启用”启用后通常需要重启 Windows 才会出现 uwfmgr 并生效。
    /// 不会开启写保护，也不会改动任何覆盖层/排除项配置。
    /// </summary>
    public static UwfFeatureOutcome EnsureUwfFeature(Action<string> note)
    {
        LastFeatureName = "";
        string? feature = null;
        string state = "";
        string lastError = "";
        foreach (var candidate in UwfFeatureCandidates)
        {
            bool started = RunDism($"/online /get-featureinfo /featurename:{candidate}", 60000, out var code, out var output);
            if (started && code == 0)
            {
                feature = candidate;
                state = ParseDismFeatureState(output) ?? "";
                break;
            }
            if (started) lastError = $"exit={code} {DismKeyLine(output)}";
            else lastError = output;
        }

        if (feature == null)
        {
            LastFeatureOutcome = UwfFeatureOutcome.Unavailable;
            note($"未找到 Windows 可选功能 Client-UnifiedWriteFilter（{lastError}）；当前系统版本可能不支持 UWF，安装继续");
            return LastFeatureOutcome;
        }
        LastFeatureName = feature;

        var kind = ClassifyFeatureState(state);
        if (kind == FeatureStateKind.Enabled)
        {
            LastFeatureOutcome = UwfFeatureOutcome.AlreadyEnabled;
            note($"UWF 可选功能 {feature} 已启用（状态：{state}），无需改动");
            return LastFeatureOutcome;
        }
        if (kind == FeatureStateKind.PendingEnable)
        {
            LastFeatureOutcome = UwfFeatureOutcome.EnabledNeedsRestart;
            note($"UWF 可选功能 {feature} 已启用（状态：{state}），等待重启后生效");
            return LastFeatureOutcome;
        }

        note(kind == FeatureStateKind.Unknown
            ? $"未能识别 UWF 可选功能 {feature} 的当前状态（{state}），尝试自动启用"
            : $"检测到 UWF 可选功能 {feature} 尚未启用（状态：{state}），正在自动启用…");

        bool ran = RunDism($"/online /enable-feature /featurename:{feature} /all /norestart", 600000,
            out var exitCode, out var enableOutput);
        if (ran && (exitCode == 0 || exitCode == 3010))
        {
            LastFeatureOutcome = UwfFeatureOutcome.EnabledNeedsRestart;
            note($"已自动启用 UWF 可选功能 {feature}（DISM exit={exitCode}），重启 Windows 后生效");
            return LastFeatureOutcome;
        }

        LastFeatureOutcome = UwfFeatureOutcome.Failed;
        var keyLine = ran ? DismKeyLine(enableOutput) : enableOutput;
        note($"自动启用 UWF 可选功能 {feature} 失败（DISM exit={exitCode}：{keyLine}）");
        note("可手动以管理员身份运行：dism /online /enable-feature /featurename:Client-UnifiedWriteFilter /all");
        return LastFeatureOutcome;
    }

    public static string? InstalledVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
            return key?.GetValue("DisplayVersion") as string;
        }
        catch { return null; }
    }

    /// <summary>规范化并校验安装目录：只允许新目录、空目录或本程序上一次的安装目录。</summary>
    public static bool TryNormalizeTargetDir(string? raw, out string dir, out string error)
    {
        dir = "";
        error = "";
        var input = (raw ?? "").Trim().Trim('"');
        if (input.Length == 0 || !Path.IsPathRooted(input))
        {
            error = "请输入完整路径，例如 C:\\Program Files\\UwfConsole";
            return false;
        }

        string fullPath;
        try { fullPath = Path.GetFullPath(input); }
        catch (Exception ex)
        {
            error = "安装路径无效：" + ex.Message;
            return false;
        }
        var root = Path.GetPathRoot(fullPath)?.TrimEnd('\\') ?? "";
        var full = fullPath.TrimEnd('\\');
        if (full.Length == 0 || full.Equals(root, StringComparison.OrdinalIgnoreCase))
        {
            error = "不能直接安装到磁盘根目录，请使用单独的子目录";
            return false;
        }
        if (File.Exists(full))
        {
            error = "安装路径指向一个已存在的文件，请换一个目录";
            return false;
        }
        if (Directory.Exists(full))
        {
            bool empty;
            try { empty = !Directory.EnumerateFileSystemEntries(full).Any(); }
            catch (Exception ex)
            {
                error = "无法检查安装目录：" + ex.Message;
                return false;
            }
            if (!empty && !IsPreviousInstallDir(full))
            {
                error = "该目录不是空目录，也不是本程序上一次的安装目录，请换一个新目录";
                return false;
            }
        }
        dir = full;
        return true;
    }

    private static bool IsPreviousInstallDir(string fullDir)
    {
        try
        {
            if (File.Exists(Path.Combine(fullDir, StateName))) return true;
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
            var loc = (key?.GetValue("InstallLocation") as string)?.Trim().TrimEnd('\\');
            return !string.IsNullOrEmpty(loc) && string.Equals(loc, fullDir, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool Install(InstallOptions opt, Action<int, string> report, out string error,
        Action<string>? uiLog = null)
    {
        error = "";
        LastAutostartOk = false;
        void Note(string message)
        {
            Log(message);
            uiLog?.Invoke(message);
        }
        try
        {
            if (!TryNormalizeTargetDir(opt.TargetDir, out var dir, out var pathError))
                throw new InvalidOperationException(pathError);

            Note($"=== 安装开始：{dir} ===");
            report(3, "检查运行中的控制台");

            foreach (var p in Process.GetProcessesByName("UwfConsole"))
            {
                try { p.Kill(true); p.WaitForExit(3000); } catch { }
            }

            report(9, "创建安装目录");
            Directory.CreateDirectory(dir);

            report(15, "写入控制台程序");
            var exePath = Path.Combine(dir, ExeName);
            ExtractResource("payload.UwfConsole.exe", exePath);
            Note("已写入 " + exePath);

            report(30, "写入使用说明");
            ExtractResource("payload.README.md", Path.Combine(dir, "使用说明.md"));

            report(38, "写入卸载程序");
            var scriptPath = Path.Combine(dir, ScriptName);
            File.WriteAllText(scriptPath, UninstallScript, new UTF8Encoding(true));
            Note("已写入 " + scriptPath);

            report(46, "创建快捷方式");
            var links = new List<string>();
            if (opt.DesktopShortcut)
            {
                var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    AppName + ".lnk");
                Shortcut.Create(lnk, exePath, dir, "统一写入筛选器控制台（UWF）");
                links.Add(lnk);
            }
            if (opt.StartMenuShortcut)
            {
                var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    "Programs", AppName + ".lnk");
                Shortcut.Create(lnk, exePath, dir, "统一写入筛选器控制台（UWF）");
                links.Add(lnk);
            }
            Note("快捷方式：" + (links.Count == 0 ? "未创建" : string.Join("; ", links)));

            report(54, "登记卸载信息");
            WriteUninstallEntry(dir, exePath);

            report(62, "创建开机自启任务");
            if (opt.Autostart)
            {
                var (code, output) = Tweaks.Run(exePath, "--install-autostart-task", 30000);
                LastAutostartOk = code == 0;
                Note($"自启任务 exit={code} {output}");
                if (!LastAutostartOk) Note("提示：自启任务创建失败，可在控制台设置里重试");
            }

            var state = new SetupState
            {
                Version = Version,
                InstalledAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                TargetDir = dir,
            };

            if (opt.TweakIds.Count > 0)
            {
                report(70, "应用减少写入优化");
                var applied = Tweaks.Apply(opt.TweakIds, Note);
                state.Items = applied.Select(a => new StateItem { Id = a.Id, Title = a.Title, Reverts = a.Reverts }).ToList();
            }

            report(84, "自动启用 UWF 组件");
            EnsureUwfFeature(Note);

            report(92, "写入安装状态");
            var statePath = Path.Combine(dir, StateName);
            MergePreviousState(statePath, state, Note);
            File.WriteAllText(statePath,
                JsonSerializer.Serialize(state, JsonOptions), new UTF8Encoding(false));
            Note($"状态文件已写入，优化项 {state.Items.Count} 组、可还原条目 {state.Items.Sum(i => i.Reverts.Count)} 条");

            report(96, "完成");
            Note("=== 安装完成 ===");

            if (opt.LaunchAfter)
            {
                try { Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true }); }
                catch (Exception ex) { Note("启动控制台失败：" + ex.Message); }
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Note("安装失败：" + ex);
            return false;
        }
    }

    private static void ExtractResource(string name, string target)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("安装包缺少资源：" + name);

        var tmp = target + ".new";
        using (var file = File.Create(tmp)) stream.CopyTo(file);
        if (File.Exists(target))
        {
            try { File.SetAttributes(target, FileAttributes.Normal); } catch { }
        }
        File.Move(tmp, target, true);
    }

    /// <summary>
    /// 覆盖安装时保留上一次记录的原始值：这一次因为“已经是目标状态”而跳过的项，
    /// 卸载时仍然要还原到最早的原值。
    /// </summary>
    private static void MergePreviousState(string statePath, SetupState state, Action<string> note)
    {
        if (!File.Exists(statePath)) return;
        try
        {
            var old = JsonSerializer.Deserialize<SetupState>(File.ReadAllText(statePath), JsonOptions);
            if (old?.Items == null || old.Items.Count == 0) return;
            int merged = 0;
            foreach (var oldItem in old.Items)
            {
                var item = state.Items.FirstOrDefault(i => i.Id == oldItem.Id);
                if (item == null)
                {
                    state.Items.Add(oldItem);
                    merged += oldItem.Reverts.Count;
                    continue;
                }
                foreach (var rv in oldItem.Reverts)
                {
                    // 同键冲突时保留上一次（更早）的原始值，不能用本次读到的现值覆盖
                    var idx = item.Reverts.FindIndex(x => x.Kind == rv.Kind && x.Name == rv.Name && x.Path == rv.Path);
                    if (idx >= 0)
                    {
                        item.Reverts[idx] = rv;
                        merged++;
                        continue;
                    }
                    item.Reverts.Add(rv);
                    merged++;
                }
            }
            if (merged > 0) note($"已合并上次安装的还原记录：保留/补充 {merged} 条");
        }
        catch (Exception ex)
        {
            note("读取上次安装的还原记录失败：" + ex.Message);
        }
    }

    private static void WriteUninstallEntry(string dir, string exePath)
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey, writable: true)
            ?? throw new InvalidOperationException("无法写入卸载信息（需要管理员权限）。");

        long sizeKb = 0;
        try { sizeKb = new FileInfo(exePath).Length / 1024; } catch { }

        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "UwfConsole");
        key.SetValue("InstallLocation", dir);
        key.SetValue("DisplayIcon", exePath + ",0");
        key.SetValue("UninstallString", $"\"{exePath}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
        Log("已登记卸载信息");
    }

    // ------------------------------------------------------------ 卸载脚本

    /// <summary>
    /// 卸载脚本：删除任务与快捷方式 → 按 setup-state.json 还原系统设置 → 删除卸载信息 → 只删程序自己的文件，目录为空才移除。
    /// 由 UwfConsole.exe --uninstall 以管理员身份调用（-Quiet），也可直接右键运行。
    /// </summary>
    public const string UninstallScript = """
param([switch]$Quiet)
$ErrorActionPreference = 'SilentlyContinue'
$dir = $PSScriptRoot
$logDir = Join-Path $env:ProgramData 'UwfConsole'
New-Item -ItemType Directory -Path $logDir -Force | Out-Null
$log = Join-Path $logDir 'uninstall.log'

function Write-Log([string]$message) {
    ('[{0}] {1}' -f (Get-Date -Format 'HH:mm:ss'), $message) | Out-File -LiteralPath $log -Append -Encoding utf8
}

Add-Type -AssemblyName System.Windows.Forms
if (-not $Quiet) {
    $answer = [System.Windows.Forms.MessageBox]::Show(
        "将卸载 UWF 系统保护控制台。`n`n· 删除开机自启计划任务与快捷方式`n· 按安装时记录的原始值恢复「减少写入」的系统设置`n`nUWF 当前的保护设置不会被改动。",
        '卸载 UWF 系统保护控制台', 'YesNo', 'Question')
    if ($answer -ne 'Yes') { exit 0 }
}

Write-Log '=== 卸载开始 ==='
Stop-Process -Name 'UwfConsole' -Force
Start-Sleep -Milliseconds 500

& "$env:SystemRoot\System32\schtasks.exe" /Delete /TN 'UWF Console Autostart' /F | Out-Null
Write-Log '已删除自启任务（若存在）'

$links = @(
    (Join-Path $env:PUBLIC 'Desktop\UWF 系统保护控制台.lnk'),
    (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\UWF 系统保护控制台.lnk')
)
foreach ($link in $links) {
    if (Test-Path -LiteralPath $link) {
        Remove-Item -LiteralPath $link -Force
        Write-Log ('已删除快捷方式 ' + $link)
    }
}

$statePath = Join-Path $dir 'setup-state.json'
if (Test-Path -LiteralPath $statePath) {
    try {
        $state = Get-Content -LiteralPath $statePath -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($item in @($state.items)) {
            foreach ($rv in @($item.reverts)) {
                if ($null -eq $rv) { continue }
                switch ($rv.kind) {
                    'svc' {
                        # 用 sc.exe 还原：部分服务的注册表键只允许 SYSTEM 写
                        $startTypes = @{ 0 = 'boot'; 1 = 'system'; 2 = 'auto'; 3 = 'demand'; 4 = 'disabled' }
                        $type = $startTypes[[int]$rv.number]
                        if ($type) {
                            & "$env:SystemRoot\System32\sc.exe" config $rv.name 'start=' $type | Out-Null
                        }
                        if ($rv.wasRunning) { & "$env:SystemRoot\System32\sc.exe" start $rv.name | Out-Null }
                        Write-Log ('恢复服务 ' + $rv.name + ' -> ' + $type)
                    }
                    'task' {
                        & "$env:SystemRoot\System32\schtasks.exe" /Change /TN $rv.path /ENABLE | Out-Null
                        Write-Log ('恢复计划任务 ' + $rv.path)
                    }
                    'regdword' {
                        if ($rv.exists) {
                            Set-ItemProperty -Path $rv.path -Name $rv.name -Value ([int]$rv.number) -Type DWord
                        } else {
                            Remove-ItemProperty -Path $rv.path -Name $rv.name
                        }
                        Write-Log ('恢复注册表 ' + $rv.path + ' \ ' + $rv.name)
                    }
                    'cmd' {
                        & "$env:SystemRoot\System32\cmd.exe" /c $rv.value | Out-Null
                        Write-Log ('执行恢复命令 ' + $rv.value)
                    }
                }
            }
        }
    } catch {
        Write-Log ('还原系统设置时出错：' + $_.Exception.Message)
    }
} else {
    Write-Log '未找到 setup-state.json，跳过系统设置还原'
}

Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\UwfConsole' -Recurse -Force
Write-Log '已删除卸载信息'

# 清理任务栏「其他系统托盘图标」里本程序的显示偏好记录
try {
    $iconRoot = 'HKCU:\Control Panel\NotifyIconSettings'
    if (Test-Path -LiteralPath $iconRoot) {
        $own = (Join-Path $dir 'UwfConsole.exe')
        foreach ($k in Get-ChildItem -LiteralPath $iconRoot) {
            $exe = (Get-ItemProperty -LiteralPath $k.PSPath -ErrorAction SilentlyContinue).ExecutablePath
            if ($exe -and ($exe -eq $own)) {
                Remove-Item -LiteralPath $k.PSPath -Recurse -Force -ErrorAction SilentlyContinue
                Write-Log ('已清理托盘图标记录 ' + $k.PSChildName)
            }
        }
    }
} catch {
    Write-Log ('清理托盘图标记录失败：' + $_.Exception.Message)
}
Remove-Item -LiteralPath 'HKCU:\Software\UwfConsole' -Recurse -Force -ErrorAction SilentlyContinue
Write-Log '=== 卸载结束 ==='

if (-not $Quiet) {
    [System.Windows.Forms.MessageBox]::Show('卸载完成。UWF 的保护设置未被改动。', '卸载 UWF 控制台') | Out-Null
}

# 只删除本程序写入的文件，不用 rmdir /s：避免误删用户放在同一目录里的其他文件
foreach ($name in @('UwfConsole.exe', 'UwfConsole.exe.new', '使用说明.md', 'setup-state.json')) {
    $p = Join-Path $dir $name
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force -ErrorAction SilentlyContinue }
}
$scriptSelf = Join-Path $dir 'Uninstall.ps1'
Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -WindowStyle Hidden `
    -ArgumentList ('/c ping 127.0.0.1 -n 3 >nul & del /f /q "' + $scriptSelf + '" & rd "' + $dir + '" 2>nul')
""";
}

/// <summary>用 WScript.Shell 创建 .lnk，避免额外的 COM 互操作依赖。</summary>
internal static class Shortcut
{
    public static void Create(string linkPath, string target, string workingDir, string description)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("系统缺少 WScript.Shell，无法创建快捷方式。");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(linkPath);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = workingDir;
            lnk.IconLocation = target + ",0";
            lnk.Description = description;
            lnk.WindowStyle = 1;
            lnk.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}