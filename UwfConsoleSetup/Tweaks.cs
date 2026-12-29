using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace UwfConsoleSetup;

/// <summary>一条可回滚的原始状态记录，由卸载脚本按种类还原。</summary>
internal sealed class RevertEntry
{
    public string Kind { get; set; } = "";   // svc | task | regdword | cmd
    public string Name { get; set; } = "";   // 服务名 / 注册表值名
    public string Path { get; set; } = "";   // 计划任务路径 / 注册表 PS 路径
    public string Value { get; set; } = "";  // cmd 还原命令行
    public int Number { get; set; }          // 服务启动类型 / DWORD 原值
    public bool Exists { get; set; }         // 注册表值原本是否存在
    public bool WasRunning { get; set; }     // 服务原本是否在运行
}

internal sealed class TweakDef
{
    public string Id = "";
    public string Group = "";      // 推荐 / 按需
    public string Title = "";
    public string Detail = "";
    public string Tag = "";
    public bool DefaultOn;
    public Action<TweakContext> Apply = _ => { };
}

internal sealed class TweakContext
{
    public List<RevertEntry> Reverts { get; } = new();
    public Action<string> Log { get; init; } = _ => { };
}

/// <summary>
/// “减少写入”优化集合。每一项只做两件事：记录原始值、写入新值；
/// 原始值写进 setup-state.json，由卸载脚本统一还原。
/// 刻意不碰：Windows 事件日志服务本身、Defender、防火墙、网络与音频相关服务。
/// </summary>
internal static class Tweaks
{
    public static readonly List<TweakDef> All = Build();

    private static List<TweakDef> Build() => new()
    {
        new TweakDef
        {
            Id = "telemetry", Group = "推荐", DefaultOn = true, Tag = "立即生效",
            Title = "遥测与诊断服务",
            Detail = "停止并禁用 DiagTrack、dmwappushservice、DPS、WdiServiceHost、WdiSystemHost。不再上传诊断数据、不跑诊断策略。",
            Apply = ctx =>
            {
                foreach (var s in new[] { "DiagTrack", "dmwappushservice", "DPS", "WdiServiceHost", "WdiSystemHost" })
                    DisableService(ctx, s);
            }
        },
        new TweakDef
        {
            Id = "errors", Group = "推荐", DefaultOn = true, Tag = "立即生效",
            Title = "错误报告与兼容性助手",
            Detail = "停止并禁用 WerSvc（Windows 错误报告）、PcaSvc（程序兼容性助手）。崩溃时不再生成报告与转储。",
            Apply = ctx =>
            {
                DisableService(ctx, "WerSvc");
                DisableService(ctx, "PcaSvc");
            }
        },
        new TweakDef
        {
            Id = "search", Group = "推荐", DefaultOn = true, Tag = "立即生效",
            Title = "Windows 搜索索引",
            Detail = "停止并禁用 WSearch。不再为文件建立索引；开始菜单里的应用搜索仍可用，按文件名找文件会变慢。",
            Apply = ctx => DisableService(ctx, "WSearch")
        },
        new TweakDef
        {
            Id = "tasks", Group = "推荐", DefaultOn = true, Tag = "立即生效",
            Title = "计划任务里的数据采集",
            Detail = "禁用客户体验改善计划、兼容性数据收集、错误报告队列、磁盘诊断、WinSAT 等后台任务。",
            Apply = ctx =>
            {
                foreach (var t in new[]
                {
                    @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
                    @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
                    @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
                    @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
                    @"\Microsoft\Windows\Windows Error Reporting\QueueReporting",
                    @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
                    @"\Microsoft\Windows\Maintenance\WinSAT",
                })
                    DisableTask(ctx, t);
            }
        },
        new TweakDef
        {
            Id = "eventlog", Group = "推荐", DefaultOn = true, Tag = "重启后生效",
            Title = "收紧事件日志上限",
            Detail = "应用程序 / 系统日志上限改为 4 MB，安全日志 8 MB（默认 20 MB），日志回卷写入明显减少。不关闭日志服务。",
            Apply = ctx =>
            {
                CapEventLog(ctx, "Application", 4 * 1024 * 1024);
                CapEventLog(ctx, "System", 4 * 1024 * 1024);
                CapEventLog(ctx, "Security", 8 * 1024 * 1024);
            }
        },
        new TweakDef
        {
            Id = "ntfs", Group = "推荐", DefaultOn = true, Tag = "立即生效",
            Title = "NTFS 最后访问时间",
            Detail = "设置 disablelastaccess=1：读取文件时不再回写访问时间戳，减少元数据写入。",
            Apply = ctx => DisableLastAccess(ctx)
        },
        new TweakDef
        {
            Id = "sysmain", Group = "按需", DefaultOn = false, Tag = "立即生效",
            Title = "SysMain 预读取",
            Detail = "停止并禁用 SysMain（原 Superfetch）。减少预读取跟踪写入；常用程序首次启动可能略慢。",
            Apply = ctx => DisableService(ctx, "SysMain")
        },
        new TweakDef
        {
            Id = "wupdate", Group = "按需", DefaultOn = false, Tag = "重启后生效",
            Title = "暂停自动更新",
            Detail = "写入策略 NoAutoUpdate=1，系统不再自动下载安装更新（仍可手动检查）。补丁需要自己安排；开启 UWF 后更新本来也无法持久化。",
            Apply = ctx => DisableAutoUpdate(ctx)
        },
        new TweakDef
        {
            Id = "hibernate", Group = "按需", DefaultOn = false, Tag = "立即生效",
            Title = "关闭休眠",
            Detail = "执行 powercfg /h off，删除 hiberfil.sys（约等于内存大小），减少休眠写入；快速启动一并失效。",
            Apply = ctx => HibernateOff(ctx)
        },
    };

    public static TweakDef? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>依次应用选中的项，返回记录下来的原始状态条目。</summary>
    public static List<(string Id, string Title, List<RevertEntry> Reverts)> Apply(
        IEnumerable<string> ids, Action<string> log)
    {
        var selected = new HashSet<string>(ids, StringComparer.Ordinal);
        var result = new List<(string, string, List<RevertEntry>)>();
        foreach (var def in All)
        {
            if (!selected.Contains(def.Id)) continue;
            log("优化：" + def.Title);
            var ctx = new TweakContext { Log = log };
            try { def.Apply(ctx); }
            catch (Exception ex) { log("  · 未完成：" + ex.Message); }
            result.Add((def.Id, def.Title, ctx.Reverts));
            log($"  · 记录 {ctx.Reverts.Count} 条可还原项");
        }
        return result;
    }

    // ---------------------------------------------------------------- 具体动作

    private static void DisableService(TweakContext ctx, string name)
    {
        try
        {
            // 有些服务（DPS、WdiServiceHost、WdiSystemHost）的注册表键只允许 SYSTEM 写，
            // 直接改 Start 会 Access denied，所以统一走 sc.exe config。
            int start = ReadStartType(name);
            if (start < 0)
            {
                ctx.Log($"  · {name}：本机不存在，跳过");
                return;
            }
            bool running = IsServiceRunning(name);
            if (start == 4 && !running)
            {
                ctx.Log($"  · {name}：已是禁用状态，跳过");
                return;
            }
            if (start != 4)
            {
                var (code, output) = Run("sc.exe", $"config \"{name}\" start= disabled", 12000);
                if (code != 0)
                {
                    ctx.Log($"  · {name}：禁用失败（{Shorten(output)}）");
                    return;
                }
            }
            if (running) Run("sc.exe", $"stop \"{name}\"", 15000);
            ctx.Reverts.Add(new RevertEntry { Kind = "svc", Name = name, Number = start, WasRunning = running });
            ctx.Log($"  · {name}：已禁用（原启动类型 {StartTypeName(start)}）");
        }
        catch (Exception ex)
        {
            ctx.Log($"  · {name}：失败（{ex.Message}）");
        }
    }

    /// <summary>读服务的启动类型；注册表不可读时退回 sc qc。服务不存在返回 -1。</summary>
    private static int ReadStartType(string name)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{name}");
            if (key?.GetValue("Start") is int v) return v;
        }
        catch { }
        var (code, output) = Run("sc.exe", $"qc \"{name}\"", 8000);
        if (code != 0) return -1;
        var m = Regex.Match(output, @"START_TYPE\s*:\s*(\d)");
        return m.Success ? int.Parse(m.Groups[1].Value) : 3;
    }

    private static string Shorten(string text)
    {
        var line = text.Split('\n').Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0) ?? "";
        return line.Length > 90 ? line[..90] : line;
    }

    private static bool IsServiceRunning(string name)
    {
        var (code, output) = Run("sc.exe", $"query \"{name}\"", 8000);
        return code == 0 && output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
    }

    private static string StartTypeName(int start) => start switch
    {
        0 => "引导", 1 => "系统", 2 => "自动", 3 => "手动", 4 => "已禁用", _ => start.ToString()
    };

    private static void DisableTask(TweakContext ctx, string path)
    {
        var (code, _) = Run("schtasks.exe", $"/Query /TN \"{path}\"", 8000);
        if (code != 0)
        {
            ctx.Log($"  · 任务不存在：{path}");
            return;
        }
        if (IsTaskDisabled(path))
        {
            ctx.Log($"  · 任务已是禁用状态，跳过：{path}");
            return;
        }
        if (Run("schtasks.exe", $"/Change /TN \"{path}\" /DISABLE", 10000).Code != 0)
        {
            ctx.Log($"  · 任务禁用失败：{path}");
            return;
        }
        ctx.Reverts.Add(new RevertEntry { Kind = "task", Path = path });
        ctx.Log($"  · 已禁用任务：{path}");
    }

    /// <summary>任务 XML 里禁用状态会显式写 &lt;Enabled&gt;false&lt;/Enabled&gt;，启用时没有该节点。</summary>
    private static bool IsTaskDisabled(string path)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
                $"/Query /TN \"{path}\" /XML")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(8000))
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            if (p.ExitCode != 0) return false;
            _ = stderr.GetAwaiter().GetResult();
            return stdout.GetAwaiter().GetResult().Contains("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void CapEventLog(TweakContext ctx, string logName, int bytes)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\EventLog\{logName}", writable: true);
            if (key == null)
            {
                ctx.Log($"  · 日志 {logName}：不存在，跳过");
                return;
            }
            int current = key.GetValue("MaxSize") is int v ? v : 0;
            if (current > 0 && current <= bytes)
            {
                ctx.Log($"  · 日志 {logName}：上限已不大于 {bytes / 1024 / 1024} MB，跳过");
                return;
            }
            key.SetValue("MaxSize", bytes, RegistryValueKind.DWord);
            ctx.Reverts.Add(new RevertEntry
            {
                Kind = "regdword",
                Path = $@"HKLM:\SYSTEM\CurrentControlSet\Services\EventLog\{logName}",
                Name = "MaxSize",
                Number = current,
                Exists = current > 0
            });
            ctx.Log($"  · 日志 {logName}：上限改为 {bytes / 1024 / 1024} MB（原 {(current > 0 ? current / 1024 / 1024 + " MB" : "未设置")}）");
        }
        catch (Exception ex)
        {
            ctx.Log($"  · 日志 {logName}：失败（{ex.Message}）");
        }
    }

    private static void DisableLastAccess(TweakContext ctx)
    {
        var (code, output) = Run("fsutil.exe", "behavior query disablelastaccess", 8000);
        if (code != 0)
        {
            ctx.Log("  · fsutil 查询失败，跳过");
            return;
        }
        var m = Regex.Match(output, @"DisableLastAccess\s*=\s*(\d)");
        int original = m.Success ? int.Parse(m.Groups[1].Value) : 2;
        if (original == 1)
        {
            ctx.Log("  · 已经是关闭状态，跳过");
            return;
        }
        if (Run("fsutil.exe", "behavior set disablelastaccess 1", 8000).Code != 0)
        {
            ctx.Log("  · fsutil 设置失败");
            return;
        }
        ctx.Reverts.Add(new RevertEntry { Kind = "cmd", Value = $"fsutil behavior set disablelastaccess {original}" });
        ctx.Log($"  · disablelastaccess：1（原 {original}）");
    }

    private static void DisableAutoUpdate(TweakContext ctx)
    {
        try
        {
            const string sub = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
            using var key = Registry.LocalMachine.CreateSubKey(sub, writable: true);
            if (key == null)
            {
                ctx.Log("  · 无法写入更新策略，跳过");
                return;
            }
            object? old = key.GetValue("NoAutoUpdate");
            bool exists = old is int;
            int number = old is int n ? n : 0;
            if (exists && number == 1)
            {
                ctx.Log("  · NoAutoUpdate 已经是 1，跳过");
                return;
            }
            key.SetValue("NoAutoUpdate", 1, RegistryValueKind.DWord);
            ctx.Reverts.Add(new RevertEntry
            {
                Kind = "regdword",
                Path = "HKLM:\\" + sub,
                Name = "NoAutoUpdate",
                Number = number,
                Exists = exists
            });
            ctx.Log("  · 已写入 NoAutoUpdate=1");
        }
        catch (Exception ex)
        {
            ctx.Log("  · 写入更新策略失败（" + ex.Message + "）");
        }
    }

    private static void HibernateOff(TweakContext ctx)
    {
        int enabled;
        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power"))
        {
            enabled = key?.GetValue("HibernateEnabled") is int v ? v : 0;
        }
        if (enabled == 0)
        {
            ctx.Log("  · 休眠本来就没开启，跳过");
            return;
        }
        if (Run("powercfg.exe", "/h off", 15000).Code != 0)
        {
            ctx.Log("  · powercfg /h off 失败");
            return;
        }
        ctx.Reverts.Add(new RevertEntry { Kind = "cmd", Value = "powercfg /h on" });
        ctx.Log("  · 已关闭休眠并删除 hiberfil.sys");
    }

    // ---------------------------------------------------------------- 进程调用

    internal static (int Code, string Output) Run(string exe, string args, int timeoutMs = 20000)
    {
        var path = exe.Contains('\\') ? exe : Path.Combine(Environment.SystemDirectory, exe);
        try
        {
            var psi = new ProcessStartInfo(path, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = new Process { StartInfo = psi };
            if (!p.Start()) return (-1, "无法启动 " + exe);
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                return (-1, "超时");
            }
            return (p.ExitCode, (stdout.Result + "\n" + stderr.Result).Trim());
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}