using Microsoft.Win32;

namespace UwfConsole.Services;

/// <summary>真实的 CPU / 内存读数（不依赖性能计数器，避免首次采样为 0 或需要额外权限）。</summary>
public static class HardwareMonitor
{
    public readonly record struct MemoryInfo(ulong TotalBytes, ulong UsedBytes, ulong AvailableBytes);

    private static ulong ToU64(NativeMethods.FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    /// <summary>在 intervalMs 窗口内采样系统总 CPU 使用率（0-100）。</summary>
    public static async Task<double> SampleCpuPercentAsync(int intervalMs = 500)
    {
        try
        {
            if (!NativeMethods.GetSystemTimes(out var idle0, out var kernel0, out var user0)) return -1;
            await Task.Delay(intervalMs).ConfigureAwait(false);
            if (!NativeMethods.GetSystemTimes(out var idle1, out var kernel1, out var user1)) return -1;

            var idle = ToU64(idle1) - ToU64(idle0);
            var kernel = ToU64(kernel1) - ToU64(kernel0);
            var user = ToU64(user1) - ToU64(user0);
            var total = kernel + user;
            if (total == 0) return 0;
            var busy = total > idle ? total - idle : 0;
            return Math.Clamp(100.0 * busy / total, 0.0, 100.0);
        }
        catch
        {
            return -1;
        }
    }

    public static MemoryInfo GetMemory()
    {
        try
        {
            var st = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
            if (NativeMethods.GlobalMemoryStatusEx(ref st))
            {
                return new MemoryInfo(st.ullTotalPhys, st.ullTotalPhys - st.ullAvailPhys, st.ullAvailPhys);
            }
        }
        catch
        {
            // 忽略
        }
        return new MemoryInfo(0, 0, 0);
    }

    public static string GetCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = key?.GetValue("ProcessorNameString") as string ?? string.Empty;
            name = name.Trim();
            foreach (var cut in new[] { " w/ ", " with ", " 8-Core", " 6-Core", " 4-Core" })
            {
                var idx = name.IndexOf(cut, StringComparison.OrdinalIgnoreCase);
                if (idx > 0 && cut.StartsWith(" ", StringComparison.Ordinal)) name = name[..idx].Trim();
            }
            return name;
        }
        catch
        {
            return string.Empty;
        }
    }
}