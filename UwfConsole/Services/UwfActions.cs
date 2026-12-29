using UwfConsole.Services;

namespace UwfConsole.Services;

/// <summary>
/// 把“界面上的动作”翻译成一组 uwfmgr 命令。所有命令生成逻辑集中在这里，
/// 主界面、撤销待生效、自检脚本共用同一套实现，避免两处逻辑不一致。
/// </summary>
public static class UwfActions
{
    public const string TaskName = "UWF Console Autostart";

    // 覆盖层默认值（系统出厂是 1024 / 512 / 1024，按内存吃紧的机器容易写满）
    public const int DefaultOverlayMaxMb = 2048;
    public const int DefaultOverlayWarnMb = 1536;   // 75%
    public const int DefaultOverlayCritMb = 1900;   // ≈93%
    private const int FactoryOverlayMaxMb = 1024;
    private const int FactoryOverlayWarnMb = 512;

    private static VolumeInfo? PrimaryVolume(UwfSnapshot s) =>
        s.Volumes.FirstOrDefault(v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase))
        ?? s.Volumes.FirstOrDefault();

    public static bool IsProtectedNow(UwfSnapshot s) =>
        s.FilterCurrent && s.Volumes.Any(v => v.CurrentProtected);

    public static bool WillBeProtected(UwfSnapshot s) =>
        s.FilterNext && s.Volumes.Any(v => v.NextProtected);

    /// <summary>开启保护：保护 C 盘（若尚未排队）并启用筛选器。</summary>
    public static List<string[]> BuildToggleOn(UwfSnapshot s)
    {
        var cmds = new List<string[]>();

        // 启用保护时顺带把“出厂配置”的覆盖层换成更稳妥的默认值：
        // 系统原厂是 1024 MB / 警告 512 / 严重 1024，内存稍紧就会写满并触发严重告警。
        // 只在用户没动过（上限仍是出厂 1024 及以下）时改，已经自定义过的一律不碰。
        if (s.OverlayMaxNext <= FactoryOverlayMaxMb)
        {
            bool critIsFactory = s.OverlayCritThreshold <= FactoryOverlayMaxMb;
            int warn = s.OverlayWarnThreshold <= FactoryOverlayWarnMb && critIsFactory
                ? DefaultOverlayWarnMb
                : s.OverlayWarnThreshold;
            int crit = critIsFactory ? DefaultOverlayCritMb : s.OverlayCritThreshold;
            if (warn >= crit) warn = s.OverlayWarnThreshold;
            AppendOverlay(cmds, s, DefaultOverlayMaxMb, warn, crit);
        }

        var vol = PrimaryVolume(s);
        if (vol != null && !vol.NextProtected)
        {
            cmds.Add(new[] { "volume", "protect", vol.CliName });
        }
        if (!s.FilterNext)
        {
            cmds.Add(new[] { "filter", "enable" });
        }
        return cmds;
    }

    /// <summary>关闭保护：关闭筛选器（下次会话），重启后写入直达磁盘。</summary>
    public static List<string[]> BuildToggleOff(UwfSnapshot s)
    {
        var cmds = new List<string[]>();
        if (s.FilterNext)
        {
            cmds.Add(new[] { "filter", "disable" });
        }
        return cmds;
    }

    /// <summary>
    /// 撤销所有待生效更改：把“下次会话”设置恢复成当前会话的状态。
    /// </summary>
    public static List<string[]> BuildUndoPending(UwfSnapshot s)
    {
        var cmds = new List<string[]>();

        foreach (var v in s.Volumes)
        {
            if (v.NextProtected != v.CurrentProtected)
            {
                cmds.Add(v.CurrentProtected
                    ? new[] { "volume", "protect", v.CliName }
                    : new[] { "volume", "unprotect", v.CliName });
            }
        }

        if (s.FilterNext != s.FilterCurrent)
        {
            cmds.Add(s.FilterCurrent ? new[] { "filter", "enable" } : new[] { "filter", "disable" });
        }

        if (s.ServicingNext != s.ServicingCurrent)
        {
            cmds.Add(s.ServicingCurrent ? new[] { "servicing", "enable" } : new[] { "servicing", "disable" });
        }

        if (s.OverlayTypeNext != s.OverlayTypeCurrent)
        {
            cmds.Add(new[] { "overlay", "set-type", s.OverlayTypeCurrent == 1 ? "Disk" : "RAM" });
        }

        // 阈值是“立即生效”的，没有历史记录可还原；只有当它仍是我们设的默认值时才一起退回出厂值，
        // 用户自己改过的阈值一律不动。
        bool oursToFactory = s.OverlayWarnThreshold == DefaultOverlayWarnMb && s.OverlayCritThreshold == DefaultOverlayCritMb;
        int undoWarn = oursToFactory && s.OverlayMaxCurrent <= FactoryOverlayMaxMb ? FactoryOverlayWarnMb : s.OverlayWarnThreshold;
        int undoCrit = oursToFactory && s.OverlayMaxCurrent <= FactoryOverlayMaxMb ? FactoryOverlayMaxMb : s.OverlayCritThreshold;

        AppendOverlay(cmds, s, s.OverlayMaxCurrent, undoWarn, undoCrit);

        foreach (var e in s.FileExclusions)
        {
            if (e.InCurrent != e.InNext)
            {
                cmds.Add(e.InCurrent
                    ? new[] { "file", "add-exclusion", e.Path }
                    : new[] { "file", "remove-exclusion", e.Path });
            }
        }

        foreach (var e in s.RegistryExclusions)
        {
            if (e.InCurrent != e.InNext)
            {
                cmds.Add(e.InCurrent
                    ? new[] { "registry", "add-exclusion", e.Path }
                    : new[] { "registry", "remove-exclusion", e.Path });
            }
        }

        return cmds;
    }

    public static List<string[]> BuildOverlayCommands(UwfSnapshot s, int typeNext, int max, int warn, int crit)
    {
        var cmds = new List<string[]>();
        if (typeNext != s.OverlayTypeNext) cmds.Add(new[] { "overlay", "set-type", typeNext == 1 ? "Disk" : "RAM" });
        AppendOverlay(cmds, s, max, warn, crit);
        return cmds;
    }

    /// <summary>
    /// 写入覆盖层上限与阈值。uwfmgr 每写一条都会校验，所以顺序有讲究：
    /// 任何时候都得满足「警告 &lt; 严重 ≤ 最大大小」，否则那条会直接被拒绝。
    /// </summary>
    private static void AppendOverlay(List<string[]> cmds, UwfSnapshot s, int max, int warn, int crit)
    {
        bool changeMax = max != s.OverlayMaxNext;
        bool changeWarn = warn != s.OverlayWarnThreshold;
        bool changeCrit = crit != s.OverlayCritThreshold;
        if (!changeMax && !changeWarn && !changeCrit) return;

        void AddSize() => cmds.Add(new[] { "overlay", "set-size", max.ToString() });

        void AddThresholds()
        {
            if (!changeWarn && !changeCrit) return;
            // 警告阈值要跨过“当前的严重阈值”时，得先把严重阈值抬上去
            if (changeWarn && changeCrit && warn >= s.OverlayCritThreshold)
            {
                cmds.Add(new[] { "overlay", "set-criticalthreshold", crit.ToString() });
                cmds.Add(new[] { "overlay", "set-warningthreshold", warn.ToString() });
            }
            else
            {
                if (changeWarn) cmds.Add(new[] { "overlay", "set-warningthreshold", warn.ToString() });
                if (changeCrit) cmds.Add(new[] { "overlay", "set-criticalthreshold", crit.ToString() });
            }
        }

        // 上限要降到当前严重阈值之下时，必须先降阈值，否则会被判“严重阈值大于最大大小”
        if (changeMax && max < s.OverlayCritThreshold)
        {
            AddThresholds();
            AddSize();
        }
        else
        {
            if (changeMax) AddSize();
            AddThresholds();
        }
    }

    public static List<string[]> BuildSetServicing(bool enable) =>
        new() { enable ? new[] { "servicing", "enable" } : new[] { "servicing", "disable" } };

    public static string DescribeAll(IEnumerable<string[]> cmds) =>
        string.Join("\n", cmds.Select(c => UwfCli.Describe(c)));
}