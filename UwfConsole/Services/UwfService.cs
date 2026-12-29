using System.Management;

namespace UwfConsole.Services;

/// <summary>
/// UWF 状态读取层：通过 WMI 提供程序（root\standardcimv2\embedded）读取结构化状态，
/// 不解析 uwfmgr 的本地化文本，避免中英文系统输出差异导致解析失败。
/// 所有修改操作由界面通过 <see cref="UwfCli"/> 调用 uwfmgr.exe 执行。
/// </summary>
public sealed class UwfService
{
    private const string UwfNamespace = @"root\standardcimv2\embedded";

    public Task<UwfSnapshot> GetSnapshotAsync() => Task.Run(LoadSnapshot);

    private static UwfSnapshot LoadSnapshot()
    {
        var s = new UwfSnapshot();
        ManagementScope scope;
        try
        {
            var options = new ConnectionOptions { EnablePrivileges = true };
            scope = new ManagementScope($@"\\.\{UwfNamespace}", options);
            scope.Connect();
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("连接 UWF WMI 提供程序失败：" + ex.Message);
            return s;
        }

        LoadFilter(scope, s);
        LoadServicing(scope, s);
        LoadOverlay(scope, s);
        LoadVolumes(scope, s);
        LoadRegistryExclusions(scope, s);
        return s;
    }

    // ---------------------------------------------------------------- 筛选器 / 服务模式

    private static void LoadFilter(ManagementScope scope, UwfSnapshot s)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT CurrentEnabled, NextEnabled FROM UWF_Filter"));
            foreach (ManagementObject mo in searcher.Get())
            {
                s.FilterCurrent = ToBool(mo["CurrentEnabled"]);
                s.FilterNext = ToBool(mo["NextEnabled"]);
                break;
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取筛选器状态失败：" + ex.Message);
        }
    }

    private static void LoadServicing(ManagementScope scope, UwfSnapshot s)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT CurrentSession, ServicingEnabled FROM UWF_Servicing"));
            foreach (ManagementObject mo in searcher.Get())
            {
                if (ToBool(mo["CurrentSession"])) s.ServicingCurrent = ToBool(mo["ServicingEnabled"]);
                else s.ServicingNext = ToBool(mo["ServicingEnabled"]);
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取服务模式状态失败：" + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 覆盖层

    private static void LoadOverlay(ManagementScope scope, UwfSnapshot s)
    {
        try
        {
            bool hasNext = false;
            using (var searcher = new ManagementObjectSearcher(scope,
                       new ObjectQuery("SELECT CurrentSession, Type, MaximumSize FROM UWF_OverlayConfig")))
            {
                foreach (ManagementObject mo in searcher.Get())
                {
                    if (ToBool(mo["CurrentSession"]))
                    {
                        s.OverlayTypeCurrent = ToInt(mo["Type"]);
                        s.OverlayMaxCurrent = ToInt(mo["MaximumSize"]);
                    }
                    else
                    {
                        hasNext = true;
                        s.OverlayTypeNext = ToInt(mo["Type"]);
                        s.OverlayMaxNext = ToInt(mo["MaximumSize"]);
                    }
                }
            }

            if (!hasNext)
            {
                s.OverlayTypeNext = s.OverlayTypeCurrent;
                s.OverlayMaxNext = s.OverlayMaxCurrent;
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取覆盖层配置失败：" + ex.Message);
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT AvailableSpace, CriticalOverlayThreshold, OverlayConsumption, WarningOverlayThreshold FROM UWF_Overlay"));
            foreach (ManagementObject mo in searcher.Get())
            {
                s.OverlayAvailableSpace = ToLong(mo["AvailableSpace"]);
                s.OverlayConsumption = ToLong(mo["OverlayConsumption"]);
                s.OverlayWarnThreshold = ToInt(mo["WarningOverlayThreshold"]);
                s.OverlayCritThreshold = ToInt(mo["CriticalOverlayThreshold"]);
                break;
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取覆盖层用量失败：" + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 卷与文件排除

    private sealed class Win32VolumeMeta
    {
        public string DriveLetter = string.Empty;
        public string Label = string.Empty;
        public string FileSystem = string.Empty;
        public long Capacity;
    }

    /// <summary>把各种卷 ID 写法统一成 \\?\Volume{guid}\ 形式，便于和 UWF_Volume.VolumeName 匹配。</summary>
    private static string NormalizeVolumeDeviceId(string id)
    {
        var s = id.Trim();
        if (s.StartsWith("Volume{", StringComparison.OrdinalIgnoreCase)) s = @"\\?\" + s;
        if (s.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) && !s.EndsWith('\\')) s += "\\";
        return s;
    }

    /// <summary>读取 Win32_Volume 的卷标、文件系统、容量，用来过滤掉 EFI/恢复分区等不可保护卷并补全显示信息。</summary>
    private static Dictionary<string, Win32VolumeMeta> LoadWin32Volumes()
    {
        var dict = new Dictionary<string, Win32VolumeMeta>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var wmiScope = new ManagementScope(@"\\.\root\cimv2");
            using var searcher = new ManagementObjectSearcher(
                wmiScope,
                new ObjectQuery("SELECT DeviceID, DriveLetter, Label, FileSystem, Capacity FROM Win32_Volume"));
            foreach (ManagementObject mo in searcher.Get())
            {
                try
                {
                    var id = (mo["DeviceID"]?.ToString() ?? string.Empty).Trim();
                    if (id.Length == 0) continue;
                    var meta = new Win32VolumeMeta
                    {
                        DriveLetter = (mo["DriveLetter"]?.ToString() ?? string.Empty).Trim().TrimEnd('\\'),
                        Label = (mo["Label"]?.ToString() ?? string.Empty).Trim(),
                        FileSystem = (mo["FileSystem"]?.ToString() ?? string.Empty).Trim(),
                        Capacity = mo["Capacity"] == null ? 0L : Convert.ToInt64(mo["Capacity"])
                    };
                    dict[NormalizeVolumeDeviceId(id)] = meta;
                }
                catch
                {
                    // 单个卷读取失败不影响其它卷
                }
            }
        }
        catch
        {
            // Win32_Volume 不可用时退化为不过滤，仍按 UWF_Volume 原样显示
        }
        return dict;
    }

    private static bool IsProtectableFileSystem(string fs) =>
        fs.Equals("NTFS", StringComparison.OrdinalIgnoreCase) || fs.Equals("ReFS", StringComparison.OrdinalIgnoreCase);

    private static void LoadVolumes(ManagementScope scope, UwfSnapshot s)
    {
        var map = new Dictionary<string, VolumeInfo>(StringComparer.OrdinalIgnoreCase);
        var fileExcl = new List<(VolumeInfo Volume, bool InCurrent, List<string> Names)>();
        var win32 = LoadWin32Volumes();

        try
        {
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM UWF_Volume"));
            foreach (ManagementObject mo in searcher.Get())
            {
                try
                {
                    var volName = (mo["VolumeName"]?.ToString() ?? string.Empty).Trim();
                    var drive = (mo["DriveLetter"]?.ToString() ?? string.Empty).Trim();
                    var key = volName.Length > 0 ? volName : drive;
                    if (key.Length == 0) continue;

                    // 过滤掉 EFI 系统分区、恢复分区等不可用于 UWF 保护的卷（它们没有盘符且不是 NTFS/ReFS，
                    // 出现在列表里容易被误操作；uwfmgr 自己的 get-config 也不会列出它们）
                    Win32VolumeMeta? meta = null;
                    bool hasMeta = volName.Length > 0 && win32.TryGetValue(NormalizeVolumeDeviceId(volName), out meta) && meta != null;
                    if (hasMeta)
                    {
                        if (!IsProtectableFileSystem(meta!.FileSystem)) continue;
                        if (drive.Length == 0) drive = meta.DriveLetter;
                    }
                    else if (win32.Count > 0 && drive.Length == 0 && volName.Length > 0)
                    {
                        // Win32_Volume 可用却找不到这个卷：无法确认文件系统，不展示以免误操作
                        continue;
                    }

                    if (!map.TryGetValue(key, out var vi))
                    {
                        vi = new VolumeInfo
                        {
                            VolumeName = volName,
                            Label = meta?.Label ?? string.Empty,
                            FileSystem = meta?.FileSystem ?? string.Empty,
                            CapacityBytes = meta?.Capacity ?? 0
                        };
                        map[key] = vi;
                    }
                    if (vi.DriveLetter.Length == 0 && drive.Length > 0) vi.DriveLetter = drive;

                    var isCurrent = ToBool(mo["CurrentSession"]);
                    var isProtected = ToBool(mo["Protected"]);
                    if (isCurrent) vi.CurrentProtected = isProtected;
                    else vi.NextProtected = isProtected;

                    var names = ReadVolumeExclusions(mo, vi, s);
                    fileExcl.Add((vi, isCurrent, names));
                }
                catch (Exception ex)
                {
                    s.LoadWarnings.Add("读取卷信息失败：" + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取卷保护状态失败：" + ex.Message + "（该操作需要以管理员身份运行）");
        }

        s.Volumes = map.Values
            .OrderBy(v => v.DriveLetter, StringComparer.OrdinalIgnoreCase)
            .ThenBy(v => v.VolumeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 把当前会话、下次会话的文件排除项合并为“路径 + 两个会话标记”的列表
        var merged = new Dictionary<string, ExclusionInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (vol, isCurrent, names) in fileExcl)
        {
            foreach (var raw in names)
            {
                var full = ToFullPath(vol, raw);
                if (full.Length == 0) continue;
                if (!merged.TryGetValue(full, out var ei))
                {
                    ei = new ExclusionInfo { Path = full };
                    merged[full] = ei;
                }
                if (isCurrent) ei.InCurrent = true;
                else ei.InNext = true;
            }
        }

        s.FileExclusions = merged.Values
            .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> ReadVolumeExclusions(ManagementObject volume, VolumeInfo vi, UwfSnapshot s)
    {
        var list = new List<string>();
        try
        {
            using var outParams = volume.InvokeMethod("GetExclusions", null, null);
            if (outParams == null) return list;

            var rc = Convert.ToUInt32(outParams["ReturnValue"] ?? 0u);
            if (rc != 0)
            {
                s.LoadWarnings.Add($"读取卷 {vi.DisplayName} 的文件排除项失败（返回码 {rc}）");
                return list;
            }

            if (outParams["ExcludedFiles"] is Array arr)
            {
                foreach (var item in arr)
                {
                    string? name = item switch
                    {
                        ManagementBaseObject mbo => mbo["FileName"]?.ToString(),
                        string str => str,
                        _ => item?.ToString()
                    };
                    if (!string.IsNullOrWhiteSpace(name)) list.Add(name.Trim());
                }
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add($"读取卷 {vi.DisplayName} 的文件排除项失败：{ex.Message}");
        }
        return list;
    }

    /// <summary>把 WMI 返回的“相对卷路径”补成带卷名的完整路径。</summary>
    private static string ToFullPath(VolumeInfo vol, string raw)
    {
        var p = raw.Trim();
        if (p.Length == 0) return string.Empty;
        if (p.StartsWith(@"\\", StringComparison.Ordinal)) return p; // 已经是卷 GUID 路径或 UNC
        if (p.Length >= 2 && p[1] == ':') return p;                 // 已经带盘符

        var root = vol.DriveLetter.Length > 0 ? vol.DriveLetter : vol.CliName;
        if (root.Length == 0) return p;
        root = root.TrimEnd('\\');
        return root + "\\" + p.TrimStart('\\');
    }

    // ---------------------------------------------------------------- 注册表排除

    private static void LoadRegistryExclusions(ManagementScope scope, UwfSnapshot s)
    {
        try
        {
            var current = new List<string>();
            var next = new List<string>();

            using var searcher = new ManagementObjectSearcher(scope,
                new ObjectQuery("SELECT CurrentSession FROM UWF_RegistryFilter"));
            foreach (ManagementObject mo in searcher.Get())
            {
                var isCurrent = ToBool(mo["CurrentSession"]);
                var keys = ReadRegistryExclusions(mo, s);
                if (isCurrent) current.AddRange(keys);
                else next.AddRange(keys);
            }

            var merged = new Dictionary<string, ExclusionInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in current)
            {
                var norm = (NormalizeRegistryKeyForCli(k) ?? k.Trim()).TrimEnd('\\');
                if (norm.Length == 0) continue;
                if (!merged.TryGetValue(norm, out var ei)) { ei = new ExclusionInfo { Path = norm }; merged[norm] = ei; }
                ei.InCurrent = true;
            }
            foreach (var k in next)
            {
                var norm = (NormalizeRegistryKeyForCli(k) ?? k.Trim()).TrimEnd('\\');
                if (norm.Length == 0) continue;
                if (!merged.TryGetValue(norm, out var ei)) { ei = new ExclusionInfo { Path = norm }; merged[norm] = ei; }
                ei.InNext = true;
            }

            s.RegistryExclusions = merged.Values
                .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取注册表排除项失败：" + ex.Message);
        }
    }

    private static List<string> ReadRegistryExclusions(ManagementObject registryFilter, UwfSnapshot s)
    {
        var list = new List<string>();
        try
        {
            using var outParams = registryFilter.InvokeMethod("GetExclusions", null, null);
            if (outParams == null) return list;

            var rc = Convert.ToUInt32(outParams["ReturnValue"] ?? 0u);
            if (rc != 0)
            {
                s.LoadWarnings.Add($"读取注册表排除项失败（返回码 {rc}）");
                return list;
            }

            if (outParams["ExcludedKeys"] is Array arr)
            {
                foreach (var item in arr)
                {
                    string? key = item switch
                    {
                        ManagementBaseObject mbo => mbo["RegistryKey"]?.ToString(),
                        string str => str,
                        _ => item?.ToString()
                    };
                    if (!string.IsNullOrWhiteSpace(key)) list.Add(key.Trim());
                }
            }
        }
        catch (Exception ex)
        {
            s.LoadWarnings.Add("读取注册表排除项失败：" + ex.Message);
        }
        return list;
    }

    /// <summary>
    /// 把用户输入或 WMI 返回的注册表路径整理成 uwfmgr 接受的短格式（HKLM\... / HKCU\... 等）。
    /// 无法识别时返回 null。
    /// </summary>
    public static string? NormalizeRegistryKeyForCli(string raw)
    {
        var s = (raw ?? string.Empty).Trim().Trim('"').TrimEnd('\\');
        if (s.Length == 0) return null;

        // 可能出现的注册表内部路径形式
        if (s.StartsWith(@"\REGISTRY\MACHINE\", StringComparison.OrdinalIgnoreCase))
            s = "HKLM\\" + s[@"\REGISTRY\MACHINE\".Length..];
        else if (s.StartsWith(@"\REGISTRY\USER\", StringComparison.OrdinalIgnoreCase))
            s = "HKU\\" + s[@"\REGISTRY\USER\".Length..];
        else if (s.StartsWith(@"\REGISTRY\CLASSES_ROOT\", StringComparison.OrdinalIgnoreCase))
            s = "HKCR\\" + s[@"\REGISTRY\CLASSES_ROOT\".Length..];

        var map = new (string Long, string Short)[]
        {
            ("HKEY_LOCAL_MACHINE", "HKLM"),
            ("HKEY_CURRENT_USER", "HKCU"),
            ("HKEY_CLASSES_ROOT", "HKCR"),
            ("HKEY_USERS", "HKU"),
            ("HKEY_CURRENT_CONFIG", "HKCC"),
        };

        foreach (var (longName, shortName) in map)
        {
            if (s.StartsWith(longName + "\\", StringComparison.OrdinalIgnoreCase))
                return shortName + s[longName.Length..];
            if (s.StartsWith(shortName + "\\", StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }

    // ---------------------------------------------------------------- 类型转换

    private static bool ToBool(object? v) => v is bool b && b;

    private static int ToInt(object? v)
    {
        try { return v == null ? 0 : Convert.ToInt32(v); }
        catch { return 0; }
    }

    private static long ToLong(object? v)
    {
        try { return v == null ? 0 : Convert.ToInt64(v); }
        catch { return 0; }
    }
}