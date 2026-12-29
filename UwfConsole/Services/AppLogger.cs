using System.Text;

namespace UwfConsole.Services;

/// <summary>轻量运行日志：写入 %LOCALAPPDATA%\UwfConsole\console.log，同时保留最近 400 行供界面查看。</summary>
public static class AppLogger
{
    private static readonly object Gate = new();
    private static readonly List<string> Lines = new();
    private const int MaxMemoryLines = 400;
    private const long MaxFileBytes = 512 * 1024;

    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UwfConsole");

    public static string FilePath { get; } = Path.Combine(Dir, "console.log");

    static AppLogger()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (File.Exists(FilePath))
            {
                var info = new FileInfo(FilePath);
                if (info.Length > MaxFileBytes)
                {
                    var keep = File.ReadAllLines(FilePath).TakeLast(1500).ToArray();
                    File.WriteAllLines(FilePath, keep, new UTF8Encoding(false));
                }
            }
        }
        catch
        {
            // 日志初始化失败不应影响主程序
        }
    }

    public static void Log(string message)
    {
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var raw = (message ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        var parts = raw.Split('\n');
        var sb = new StringBuilder();
        for (int i = 0; i < parts.Length; i++)
        {
            var line = parts[i].TrimEnd();
            if (line.Length == 0 && parts.Length > 1) continue;
            sb.Append('[').Append(stamp).Append("] ");
            if (i > 0) sb.Append("    ");
            sb.AppendLine(line);
        }
        var text = sb.ToString();
        if (text.Length == 0) return;

        lock (Gate)
        {
            foreach (var l in text.TrimEnd('\r', '\n').Split('\n'))
            {
                Lines.Add(l);
            }
            while (Lines.Count > MaxMemoryLines) Lines.RemoveAt(0);
            try
            {
                File.AppendAllText(FilePath, text, new UTF8Encoding(false));
            }
            catch
            {
                // 忽略磁盘写入异常
            }
        }
    }

    public static string GetDisplayText()
    {
        lock (Gate)
        {
            return Lines.Count == 0 ? "（暂无日志）" : string.Join("\r\n", Lines);
        }
    }
}