using System.Text;

namespace UwfConsole.Services;

/// <summary>
/// 无人值守自检（命令行 --selftest 输出文件）。默认为只读检查；加 --write-test 时验证：
/// 1) 开机自启计划任务的创建/查询/删除；2) 文件排除项添加 → 撤销待生效（无残留）；
/// 3) 开启保护命令 → 待重启状态（当前会话不变）→ 撤销待生效（恢复原状态）。
/// 所有写入均为“下次会话”配置，不重启、不实际启用筛选器；结束时（含异常）会尽力还原并在报告中记录。
/// </summary>
public static class SelfTest
{
    private const string TestFile = @"C:\__UwfConsoleSelfTest__\data";

    public static void Run(string outFile, bool writeTest)
    {
        var sb = new StringBuilder();
        void W(string line = "")
        {
            sb.AppendLine(line);
            try { File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(false)); } catch { /* 忽略 */ }
        }

        int pass = 0, fail = 0;
        void Check(bool cond, string name, string? detail = null)
        {
            if (cond) { pass++; W("PASS " + name + (detail != null ? " | " + detail : string.Empty)); }
            else { fail++; W("FAIL " + name + (detail != null ? " | " + detail : string.Empty)); }
        }

        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var isAdmin = new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

            W("uwfconsole selftest start " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            W("exe=" + AutostartManager.CurrentExePath);
            W("elevated=" + isAdmin);
            Check(isAdmin, "running as administrator");

            var cli = UwfCli.RunAsync("/?").GetAwaiter().GetResult();
            W($"cli exit={cli.ExitCode} firstLine={cli.Output.Split('\n').FirstOrDefault()?.Trim()}");
            Check(cli.Output.Length > 0, "uwfmgr help readable", $"len={cli.Output.Length}");

            var service = new UwfService();
            var snap0 = service.GetSnapshotAsync().GetAwaiter().GetResult();
            Dump(snap0, W, "initial");

            // 覆盖层类型切换（内存 RAM ↔ 磁盘 Disk）：只验证命令拼装，不实际执行
            // （真实切换要求当前会话未开启 UWF，并需重启后生效）。
            var flipType = snap0.OverlayTypeNext == 1 ? 0 : 1;
            var typeCmds = UwfActions.BuildOverlayCommands(snap0, flipType,
                snap0.OverlayMaxNext, snap0.OverlayWarnThreshold, snap0.OverlayCritThreshold);
            var expectTypeCmd = new[] { "overlay", "set-type", flipType == 1 ? "Disk" : "RAM" };
            bool typeCmdOk = typeCmds.Count > 0 && typeCmds[0].SequenceEqual(expectTypeCmd, StringComparer.OrdinalIgnoreCase);
            Check(typeCmdOk, "overlay type switch command built", UwfCli.Describe(expectTypeCmd));

            if (!writeTest)
            {
                W("write test skipped (no --write-test)");
            }
            else
            {
                // ---------- 1. 开机自启任务 ----------
                W("--- write test: autostart scheduled task ---");
                var baselineAutostart = AutostartManager.TaskExists();
                W("autostart baseline exists=" + baselineAutostart);
                try
                {
                    var en = AutostartManager.Enable();
                    W($"autostart enable ok={en.Ok} output={OneLine(en.Output)}");
                    Check(en.Ok, "autostart task created");
                    var existsAfterCreate = AutostartManager.TaskExists();
                    Check(existsAfterCreate, "autostart task query returns exists");
                    var cmd = AutostartManager.GetRegisteredCommand();
                    W("autostart registered command=" + (cmd ?? "<null>"));
                    Check(cmd != null && cmd.Contains("UwfConsole", StringComparison.OrdinalIgnoreCase), "autostart task points to UwfConsole exe");

                    var dis = AutostartManager.Disable();
                    W($"autostart disable ok={dis.Ok} output={OneLine(dis.Output)}");
                    Check(dis.Ok && !AutostartManager.TaskExists(), "autostart task removed");
                }
                finally
                {
                    if (!baselineAutostart && AutostartManager.TaskExists())
                    {
                        AutostartManager.Disable();
                    }
                }

                // ---------- 2. 文件排除项 + 撤销待生效 ----------
                W("--- write test: file exclusion add + undo pending ---");
                try
                {
                    var add = UwfCli.RunAsync("file", "add-exclusion", TestFile).GetAwaiter().GetResult();
                    W($"add exit={add.ExitCode} ({add.ExitCodeText}) output={OneLine(add.Output)}");
                    Check(add.Success, "file add-exclusion exit 0");

                    var snapAdd = service.GetSnapshotAsync().GetAwaiter().GetResult();
                    var added = snapAdd.FileExclusions.FirstOrDefault(e => e.Path.Equals(TestFile, StringComparison.OrdinalIgnoreCase));
                    Check(added != null && !added.InCurrent && added.InNext, "test exclusion visible as pending (next only)");
                    Check(snapAdd.PendingChanges.Count > 0, "pending changes reported after add", $"count={snapAdd.PendingChanges.Count}");

                    var undo1 = UwfActions.BuildUndoPending(snapAdd);
                    W("undo commands: " + UwfActions.DescribeAll(undo1).Replace("\n", " ; "));
                    bool undoOk = true;
                    foreach (var c in undo1)
                    {
                        var r = UwfCli.RunAsync(c).GetAwaiter().GetResult();
                        W($"undo cmd {UwfCli.Describe(c)} exit={r.ExitCode} output={OneLine(r.Output)}");
                        undoOk &= r.Success;
                    }
                    Check(undoOk, "undo commands exit 0");

                    var snapUndo1 = service.GetSnapshotAsync().GetAwaiter().GetResult();
                    var stillThere = snapUndo1.FileExclusions.Any(e => e.Path.Equals(TestFile, StringComparison.OrdinalIgnoreCase));
                    Check(!stillThere, "test exclusion gone after undo");
                    Check(snapUndo1.PendingChanges.Count == 0, "no pending changes after undo", $"count={snapUndo1.PendingChanges.Count}");
                }
                finally
                {
                    try { UwfCli.RunAsync("file", "remove-exclusion", TestFile).GetAwaiter().GetResult(); } catch { }
                }

                // ---------- 3. 开启保护（写入下次会话）→ 灯语义 → 撤销待生效 ----------
                W("--- write test: toggle protection (pending only) + lamp semantics + undo ---");
                try
                {
                    var baseSnap = service.GetSnapshotAsync().GetAwaiter().GetResult();
                    Check(!baseSnap.FilterCurrent, "baseline filter is currently off");
                    var volC = baseSnap.Volumes.FirstOrDefault(v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase));
                    Check(volC != null, "C: volume visible to WMI");

                    var cmds = UwfActions.BuildToggleOn(baseSnap);
                    W("toggle-on commands: " + UwfActions.DescribeAll(cmds).Replace("\n", " ; "));
                    Check(cmds.Count > 0, "toggle-on produces commands");

                    bool cmdsOk = true;
                    foreach (var c in cmds)
                    {
                        var r = UwfCli.RunAsync(c).GetAwaiter().GetResult();
                        W($"$ {UwfCli.Describe(c)} -> exit={r.ExitCode} ({r.ExitCodeText}) output={OneLine(r.Output)}");
                        cmdsOk &= r.Success;
                    }
                    Check(cmdsOk, "toggle-on commands exit 0");

                    var snapPending = service.GetSnapshotAsync().GetAwaiter().GetResult();
                    Dump(snapPending, W, "after-toggle-on");
                    Check(snapPending.FilterCurrent == false && snapPending.FilterNext == true, "filter: current=false next=true (pending)");
                    var volCPending = snapPending.Volumes.FirstOrDefault(v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase));
                    Check(volCPending != null && !volCPending.CurrentProtected && volCPending.NextProtected, "C: current=false next=true (pending)");
                    Check(!UwfActions.IsProtectedNow(snapPending), "lamp semantics: IsProtectedNow=false while pending (lamp stays red)");
                    Check(UwfActions.WillBeProtected(snapPending), "lamp semantics: WillBeProtected=true for next session");
                    Check(snapPending.PendingChanges.Count >= 2, "pending changes list populated", $"count={snapPending.PendingChanges.Count}");

                    var undo2 = UwfActions.BuildUndoPending(snapPending);
                    W("undo commands: " + UwfActions.DescribeAll(undo2).Replace("\n", " ; "));
                    bool undoOk = true;
                    foreach (var c in undo2)
                    {
                        var r = UwfCli.RunAsync(c).GetAwaiter().GetResult();
                        W($"$ {UwfCli.Describe(c)} -> exit={r.ExitCode} ({r.ExitCodeText}) output={OneLine(r.Output)}");
                        undoOk &= r.Success;
                    }
                    Check(undoOk, "undo-pending commands exit 0");

                    var snapRestored = service.GetSnapshotAsync().GetAwaiter().GetResult();
                    Dump(snapRestored, W, "after-undo");
                    Check(snapRestored.PendingChanges.Count == 0, "no pending changes after undo", $"count={snapRestored.PendingChanges.Count}");
                    Check(snapRestored.FilterCurrent == baseSnap.FilterCurrent && snapRestored.FilterNext == baseSnap.FilterNext, "filter state restored to baseline");
                    var volCRestored = snapRestored.Volumes.FirstOrDefault(v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase));
                    Check(volCRestored != null && volCRestored.CurrentProtected == false && volCRestored.NextProtected == false, "C: back to unprotected/unprotected");
                    Check(snapRestored.FileExclusions.Count == baseSnap.FileExclusions.Count, "exclusion count restored");
                }
                finally
                {
                    // 兜底：若还有待生效更改，尝试撤销；并移除测试排除项
                    try
                    {
                        var s = service.GetSnapshotAsync().GetAwaiter().GetResult();
                        var undo = UwfActions.BuildUndoPending(s);
                        foreach (var c in undo) UwfCli.RunAsync(c).GetAwaiter().GetResult();
                        UwfCli.RunAsync("file", "remove-exclusion", TestFile).GetAwaiter().GetResult();
                    }
                    catch (Exception ex)
                    {
                        W("cleanup exception: " + ex.Message);
                    }
                }

                var final = service.GetSnapshotAsync().GetAwaiter().GetResult();
                Dump(final, W, "final");
                Check(final.PendingChanges.Count == 0, "final: no pending changes");
                Check(final.FileExclusions.All(e => !e.Path.Contains("UwfConsoleSelfTest", StringComparison.OrdinalIgnoreCase)), "final: no test exclusions left");
                Check(!AutostartManager.TaskExists(), "final: no autostart task left");
            }

            W($"selftest summary: pass={pass} fail={fail}");
            W("selftest done");
        }
        catch (Exception ex)
        {
            W("SELFTEST EXCEPTION: " + ex);
            W($"selftest summary: pass={pass} fail={fail}");
        }
    }

    private static string OneLine(string s) => s.Replace("\r", " ").Replace("\n", " | ");

    private static void Dump(UwfSnapshot s, Action<string> w, string tag)
    {
        w($"=== snapshot [{tag}] ===");
        w($"Filter: current={s.FilterCurrent} next={s.FilterNext}");
        w($"Servicing: current={s.ServicingCurrent} next={s.ServicingNext}");
        w($"OverlayConfig: curType={s.OverlayTypeCurrent} curMax={s.OverlayMaxCurrent} nextType={s.OverlayTypeNext} nextMax={s.OverlayMaxNext}");
        w($"OverlayUsage: consumption={s.OverlayConsumption} available={s.OverlayAvailableSpace} warn={s.OverlayWarnThreshold} crit={s.OverlayCritThreshold}");
        foreach (var v in s.Volumes)
            w($"Volume: drive='{v.DriveLetter}' name='{v.VolumeName}' cli='{v.CliName}' current={v.CurrentProtected} next={v.NextProtected}");
        foreach (var e in s.FileExclusions)
            w($"FileExclusion: '{e.Path}' current={e.InCurrent} next={e.InNext}");
        foreach (var e in s.RegistryExclusions)
            w($"RegExclusion: '{e.Path}' current={e.InCurrent} next={e.InNext}");
        foreach (var warning in s.LoadWarnings)
            w("WARN: " + warning);
        w($"Pending({s.PendingChanges.Count}): " + string.Join(" || ", s.PendingChanges));
    }
}