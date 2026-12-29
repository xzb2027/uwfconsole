using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace UwfConsole.Services;

/// <summary>
/// 通过 Windows 计划任务管理“登录时以最高权限启动托盘程序”（登录触发，不弹 UAC）。
/// 任务名固定为 <see cref="TaskName"/>，由应用内开关创建或删除，卸载/退出时不会残留后台服务。
/// </summary>
public static class AutostartManager
{
    public const string TaskName = UwfActions.TaskName;

    private static string SchtasksPath => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    public static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(params string[] args)
    {
        var psi = new ProcessStartInfo(SchtasksPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        try
        {
            if (!p.Start()) return (-1, "无法启动 schtasks.exe");
        }
        catch (Exception ex)
        {
            return (-1, "无法启动 schtasks.exe：" + ex.Message);
        }

        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(20000))
        {
            try { p.Kill(true); } catch { }
            return (-1, "schtasks 执行超时");
        }
        var text = (stdout + "\n" + stderr).Trim();
        return (p.ExitCode, text);
    }

    public static bool TaskExists()
    {
        var r = RunSchtasks("/Query", "/TN", TaskName);
        return r.ExitCode == 0;
    }

    public static string? GetRegisteredCommand()
    {
        try
        {
            var r = RunSchtasks("/Query", "/TN", TaskName, "/XML");
            if (r.ExitCode != 0 || r.Output.Length == 0) return null;
            var start = r.Output.IndexOf('<');
            if (start < 0) return null;
            var xml = r.Output[start..];
            var doc = XDocument.Parse(xml);
            return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value;
        }
        catch
        {
            return null;
        }
    }

    private static string Escape(string s) => SecurityElement.Escape(s) ?? s;

    private static string BuildXml(string exePath, string user)
    {
        var now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Date>{now}</Date>
    <Author>{Escape(user)}</Author>
    <Description>UWF 系统保护控制台 - 登录后自动在托盘启动（不弹 UAC）</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{Escape(user)}</UserId>
      <Delay>PT3S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{Escape(user)}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>false</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{Escape(exePath)}</Command>
      <Arguments>--autostart</Arguments>
    </Exec>
  </Actions>
</Task>
""";
    }

    public static string CurrentExePath => Environment.ProcessPath ?? Application.ExecutablePath;

    /// <summary>创建或覆盖登录自启计划任务。返回 (是否成功, 输出说明)。</summary>
    public static (bool Ok, string Output) Enable()
    {
        if (!IsElevated())
        {
            return (false, "创建开机自启需要管理员权限，请以管理员身份运行本程序。");
        }

        var exe = CurrentExePath;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            return (false, "找不到当前程序路径，无法登记开机自启。");
        }

        string user;
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            user = id.Name;
        }
        catch
        {
            user = Environment.UserDomainName + "\\" + Environment.UserName;
        }

        var xmlPath = Path.Combine(Path.GetTempPath(), "uwfconsole_task_" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            File.WriteAllText(xmlPath, BuildXml(exe, user), new UnicodeEncoding(false, true));
            var r = RunSchtasks("/Create", "/TN", TaskName, "/XML", xmlPath, "/F");
            var ok = r.ExitCode == 0;
            AppLogger.Log((ok ? "✔ 已创建开机自启计划任务：" : "✘ 创建开机自启计划任务失败：") + $"{TaskName}（exit={r.ExitCode}）\n{r.Output}");
            return (ok, r.Output);
        }
        catch (Exception ex)
        {
            AppLogger.Log("✘ 创建开机自启计划任务异常：" + ex.Message);
            return (false, ex.Message);
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    public static (bool Ok, string Output) Disable()
    {
        if (!IsElevated())
        {
            return (false, "删除开机自启需要管理员权限。");
        }

        if (!TaskExists())
        {
            return (true, "开机自启任务本来就不存在。");
        }

        var r = RunSchtasks("/Delete", "/TN", TaskName, "/F");
        var ok = r.ExitCode == 0 || TaskExists() == false;
        AppLogger.Log((ok ? "✔ 已删除开机自启计划任务：" : "✘ 删除开机自启计划任务失败：") + $"{TaskName}（exit={r.ExitCode}）\n{r.Output}");
        return (ok, r.Output);
    }
}