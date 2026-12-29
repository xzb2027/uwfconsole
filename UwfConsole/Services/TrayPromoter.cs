using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace UwfConsole.Services;

/// <summary>
/// 把本程序的托盘图标设为“常显”，避免被塞进任务栏的隐藏图标折叠区。
///
/// Windows 11 把每个托盘图标的显示偏好记录在
/// HKCU\Control Panel\NotifyIconSettings\&lt;哈希&gt; 下（ExecutablePath / IsPromoted）。
/// 新图标第一次出现时系统可能只写图标快照 IconSnapshot，不含路径，于是
/// “设置 → 任务栏 → 其他系统托盘图标”里看不到它，只能点折叠菜单。
/// 这里按图标快照认出属于本程序的记录，补写路径并把 IsPromoted 置 1。
/// </summary>
internal static class TrayPromoter
{
    private const string Root = @"Control Panel\NotifyIconSettings";
    private const string AppKey = @"Software\UwfConsole";
    private const string PromotedOnceValue = "TrayPromotedOnce";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    /// <summary>记录当前已有的键名（备用：用于认出本次启动刚出现的记录）。</summary>
    public static HashSet<string> SnapshotKeys()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Root);
            if (root != null)
                foreach (var name in root.GetSubKeyNames()) set.Add(name);
        }
        catch { }
        return set;
    }

    /// <summary>
    /// 确保本程序图标常显。返回处理说明；返回 null 表示系统还没建立记录（需稍后重试）。
    /// </summary>
    public static string? Ensure(string exePath, IReadOnlyList<Icon> icons, HashSet<string> before,
        string tooltip, Action<string>? log = null)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Root, writable: true);
            if (root == null) return null;

            var names = root.GetSubKeyNames();
            bool promotedOnce = WasPromotedOnce();

            // 1) 已有指向本程序的记录：首次自动设为常显；之后尊重用户在任务栏设置里手动关掉的选择
            foreach (var name in names)
            {
                using var sk = root.OpenSubKey(name, writable: true);
                if (sk == null) continue;
                if (!SameExe(sk.GetValue("ExecutablePath") as string, exePath)) continue;
                if (promotedOnce && sk.GetValue("IsPromoted") is int pv && pv == 0)
                    return $"{name}（已有本程序记录，保留用户关闭常显的设置）";
                SetPromoted(sk);
                MarkPromotedOnce();
                return $"{name}（已有本程序记录，已设为常显）";
            }

            // 2) 按图标快照认领属于本程序的记录（系统常只写快照、不写路径）
            var claimed = new List<string>();
            foreach (var name in names)
            {
                using var sk = root.OpenSubKey(name, writable: true);
                if (sk == null) continue;

                var recorded = sk.GetValue("ExecutablePath") as string;
                if (!string.IsNullOrWhiteSpace(recorded))
                {
                    // 指向别处、且该程序还在 → 不是我们的
                    var resolved = Resolve(recorded);
                    bool ours = SameExe(recorded, exePath);
                    if (!ours && SafeExists(resolved)) continue;
                    if (!ours && !before.Contains(name)) continue;
                }

                if (!SnapshotMatches(sk, icons)) continue;

                sk.SetValue("ExecutablePath", exePath, RegistryValueKind.String);
                if (sk.GetValue("InitialTooltip") is not string tip || tip.Length == 0)
                    sk.SetValue("InitialTooltip", tooltip, RegistryValueKind.String);
                SetPromoted(sk);
                claimed.Add(name);
            }

            if (claimed.Count > 0)
            {
                MarkPromotedOnce();
                return string.Join("、", claimed) + "（按图标快照认领并设为常显）";
            }
            return null;
        }
        catch (Exception ex)
        {
            log?.Invoke("托盘图标常显设置失败：" + ex.Message);
            return null;
        }
    }

    private static bool SafeExists(string path)
    {
        try { return File.Exists(path); } catch { return false; }
    }

    private static void SetPromoted(RegistryKey sk)
    {
        if (sk.GetValue("IsPromoted") is not int v || v != 1)
            sk.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
        if (sk.GetValue("UID") == null)
            sk.SetValue("UID", 0, RegistryValueKind.DWord);
    }

    private static bool WasPromotedOnce()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AppKey);
            return key?.GetValue(PromotedOnceValue) is int v && v == 1;
        }
        catch { return false; }
    }

    private static void MarkPromotedOnce()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AppKey);
            key?.SetValue(PromotedOnceValue, 1, RegistryValueKind.DWord);
        }
        catch { }
    }

    /// <summary>把记录里的 PNG 快照与本程序的几个图标逐一比对。</summary>
    private static bool SnapshotMatches(RegistryKey sk, IReadOnlyList<Icon> icons)
    {
        if (sk.GetValue("IconSnapshot") is not byte[] png || png.Length < 64) return false;
        Bitmap? snap = null;
        try
        {
            using var ms = new MemoryStream(png);
            using var img = Image.FromStream(ms);
            snap = new Bitmap(img);
        }
        catch { return false; }

        try
        {
            foreach (var icon in icons)
            {
                Bitmap? refBmp = null;
                try
                {
                    using var src = icon.ToBitmap();
                    refBmp = new Bitmap(src, snap.Width, snap.Height);
                    if (Similar(snap, refBmp)) return true;
                }
                catch { }
                finally { refBmp?.Dispose(); }
            }
            return false;
        }
        finally { snap.Dispose(); }
    }

    /// <summary>逐像素比较（容差 28），相同比例 ≥ 80% 视为同一个图标。</summary>
    private static bool Similar(Bitmap a, Bitmap b)
    {
        int w = Math.Min(a.Width, b.Width), h = Math.Min(a.Height, b.Height);
        if (w < 8 || h < 8) return false;
        int same = 0, total = w * h;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                if (p.A < 16 && q.A < 16) { same++; continue; }
                if (Math.Abs(p.R - q.R) <= 28 && Math.Abs(p.G - q.G) <= 28 && Math.Abs(p.B - q.B) <= 28)
                    same++;
            }
        }
        return same >= total * 0.8;
    }

    /// <summary>比较记录里的路径与本程序路径；记录可能使用 {已知文件夹 GUID}\ 前缀。</summary>
    private static bool SameExe(string? recorded, string exePath)
    {
        if (string.IsNullOrWhiteSpace(recorded)) return false;
        var resolved = Resolve(recorded);
        try
        {
            if (string.Equals(Path.GetFullPath(resolved), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch { }

        // 兜底：末两段路径相同也算（应对盘符 / 短路径差异）
        static string Tail(string p)
        {
            var parts = p.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? parts[^2] + "\\" + parts[^1] : p;
        }
        return string.Equals(Tail(resolved), Tail(exePath), StringComparison.OrdinalIgnoreCase);
    }

    private static string Resolve(string recorded)
    {
        if (recorded.Length < 3 || recorded[0] != '{') return recorded;
        int end = recorded.IndexOf('}');
        if (end < 0) return recorded;
        if (!Guid.TryParse(recorded.Substring(1, end - 1), out var guid)) return recorded;
        try
        {
            if (SHGetKnownFolderPath(guid, 0, IntPtr.Zero, out var ptr) != 0 || ptr == IntPtr.Zero) return recorded;
            try
            {
                var baseDir = Marshal.PtrToStringUni(ptr) ?? "";
                return baseDir + recorded.Substring(end + 1);
            }
            finally { Marshal.FreeCoTaskMem(ptr); }
        }
        catch { return recorded; }
    }
}
