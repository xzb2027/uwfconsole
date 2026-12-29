using System.Text.RegularExpressions;

namespace UwfConsole.Services;

/// <summary>一个由 UWF 管理的卷，同时保存“当前会话”和“下次会话”的保护状态。</summary>
public sealed class VolumeInfo
{
    /// <summary>驱动器号，例如 "C:"；没有盘符时为空。</summary>
    public string DriveLetter { get; set; } = string.Empty;

    /// <summary>卷的唯一标识（类似 \\?\Volume{guid}\）。</summary>
    public string VolumeName { get; set; } = string.Empty;

    /// <summary>卷标（来自 Win32_Volume，可能为空）。</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>文件系统，例如 NTFS；仅 NTFS/ReFS 卷可被 UWF 保护。</summary>
    public string FileSystem { get; set; } = string.Empty;

    /// <summary>卷容量（字节，0 表示未知）。</summary>
    public long CapacityBytes { get; set; }

    public bool CurrentProtected { get; set; }
    public bool NextProtected { get; set; }

    /// <summary>界面上显示的卷名称：优先用盘符，没有盘符时用卷 GUID 名称。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(DriveLetter) ? VolumeName : DriveLetter;

    /// <summary>
    /// 传给 uwfmgr 的卷名。但 WMI 返回的 VolumeName 形如 "Volume{guid}"，
    /// 而 uwfmgr 需要 "\\?\Volume{guid}\" 形式。
    /// </summary>
    public string CliName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DriveLetter)) return DriveLetter;
            var name = VolumeName.Trim();
            if (name.StartsWith(@"\\?\Volume", StringComparison.OrdinalIgnoreCase))
            {
                return name.EndsWith('\\') ? name : name + "\\";
            }
            if (name.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase))
            {
                return @"\\?\" + name + "\\";
            }
            return name;
        }
    }

    public string VolumeId
    {
        get
        {
            var m = Regex.Match(VolumeName, @"\{([0-9a-fA-F\-]{36})\}");
            if (m.Success) return m.Groups[1].Value;
            return VolumeName.Length > 0 ? VolumeName : "—";
        }
    }
}

/// <summary>一条排除项（文件/目录或注册表项），同时记录它在当前会话、下次会话中是否生效。</summary>
public sealed class ExclusionInfo
{
    public string Path { get; set; } = string.Empty;
    public bool InCurrent { get; set; }
    public bool InNext { get; set; }
}

/// <summary>界面显示所需的全部 UWF 状态快照。</summary>
public sealed class UwfSnapshot
{
    public bool FilterCurrent { get; set; }
    public bool FilterNext { get; set; }

    public bool ServicingCurrent { get; set; }
    public bool ServicingNext { get; set; }

    // 覆盖层类型：0 = RAM（内存），1 = 磁盘（Disk）
    public int OverlayTypeCurrent { get; set; }
    public int OverlayTypeNext { get; set; }
    public int OverlayMaxCurrent { get; set; }
    public int OverlayMaxNext { get; set; }

    public int OverlayWarnThreshold { get; set; }
    public int OverlayCritThreshold { get; set; }
    public long OverlayConsumption { get; set; }
    public long OverlayAvailableSpace { get; set; }

    public List<VolumeInfo> Volumes { get; set; } = new();
    public List<ExclusionInfo> FileExclusions { get; set; } = new();
    public List<ExclusionInfo> RegistryExclusions { get; set; } = new();

    /// <summary>读取某些部分失败时的提示（不阻断其它信息的显示）。</summary>
    public List<string> LoadWarnings { get; set; } = new();

    public static string OverlayTypeText(int type) => type == 1 ? "磁盘（Disk）" : "RAM（内存）";

    /// <summary>当前会话与下次会话不一致的项，也就是需要重启才能生效的更改。</summary>
    public IReadOnlyList<string> PendingChanges
    {
        get
        {
            var list = new List<string>();

            if (FilterCurrent != FilterNext)
                list.Add(FilterNext ? "筛选器：等待重启后启用" : "筛选器：等待重启后关闭");

            if (ServicingCurrent != ServicingNext)
                list.Add(ServicingNext ? "服务模式：等待重启后启用" : "服务模式：等待重启后关闭");

            if (OverlayTypeCurrent != OverlayTypeNext)
                list.Add($"覆盖层类型：等待重启后改为 {OverlayTypeText(OverlayTypeNext)}");

            if (OverlayMaxCurrent != OverlayMaxNext)
                list.Add($"覆盖层最大大小：等待重启后改为 {OverlayMaxNext} MB");

            foreach (var v in Volumes)
            {
                if (v.CurrentProtected != v.NextProtected)
                    list.Add($"{v.DisplayName} 卷：等待重启后{(v.NextProtected ? "设为受保护" : "取消保护")}");
            }

            foreach (var e in FileExclusions)
            {
                if (e.InCurrent != e.InNext)
                    list.Add($"文件排除 {e.Path}：等待重启后{(e.InNext ? "生效" : "移除")}");
            }

            foreach (var e in RegistryExclusions)
            {
                if (e.InCurrent != e.InNext)
                    list.Add($"注册表排除 {e.Path}：等待重启后{(e.InNext ? "生效" : "移除")}");
            }

            return list;
        }
    }
}