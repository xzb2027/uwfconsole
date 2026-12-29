using System.Diagnostics;
using System.Text;

namespace UwfConsole.Services;

/// <summary>一次 uwfmgr 命令的执行结果。</summary>
public sealed record UwfResult(int ExitCode, string Output)
{
    public bool Success => ExitCode == 0;

    /// <summary>退出码的十六进制形式（uwfmgr 失败时通常返回 HRESULT）。</summary>
    public string ExitCodeText => ExitCode == 0 ? "0" : $"0x{unchecked((uint)ExitCode):X8}";
}

/// <summary>uwfmgr.exe 的唯一调用入口。</summary>
public static class UwfCli
{
    private static readonly string UwfPath = Path.Combine(Environment.SystemDirectory, "uwfmgr.exe");

    public static string Describe(IEnumerable<string> args) =>
        "uwfmgr " + string.Join(' ', args.Select(QuoteIfNeeded));

    private static string QuoteIfNeeded(string arg) =>
        arg.Length > 0 && (arg.Contains(' ') || arg.Contains('\t')) ? "\"" + arg + "\"" : arg;

    /// <summary>
    /// 执行 uwfmgr.exe。注意：uwfmgr 在输出被重定向时写的是 UTF-16LE（无 BOM），
    /// 所以必须把 StandardOutputEncoding 设为 Encoding.Unicode，否则会读到乱码。
    /// </summary>
    public static async Task<UwfResult> RunAsync(params string[] args)
    {
        var psi = new ProcessStartInfo(UwfPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.Unicode,
            StandardErrorEncoding = Encoding.Unicode,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                return new UwfResult(-1, "无法启动 uwfmgr.exe。");
            }
        }
        catch (Exception ex)
        {
            return new UwfResult(-1, "无法启动 uwfmgr.exe：" + ex.Message);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* 忽略 */ }
            return new UwfResult(-1, "命令执行超时（超过 90 秒）。");
        }

        var text = ((await stdoutTask.ConfigureAwait(false)) + (await stderrTask.ConfigureAwait(false)))
            .Replace("\0", string.Empty)
            .Trim();
        return new UwfResult(process.ExitCode, text);
    }
}