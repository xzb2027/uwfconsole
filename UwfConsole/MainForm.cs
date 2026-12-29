using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Principal;
using System.Text;
using UwfConsole.Services;
using UwfConsole.UI;

namespace UwfConsole;

internal enum ViewMode { Main, Settings }

internal enum SetTab { Exclusions, Advanced, Autostart, Log }

internal sealed class ConfirmDialog
{
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public List<string> CommandLines { get; set; } = new();
    public string? Note { get; set; }
    public string OkText { get; set; } = "确认";
    public string CancelText { get; set; } = "取消";
    public bool ShowCancel { get; set; } = true;
    public Color Accent { get; set; } = Pal.Red;
    public Func<Task>? OnConfirm { get; set; }
}

internal sealed partial class MainForm : Form
{
    // ---------------- 基础常量（逻辑像素，96 DPI 基准） ----------------
    private const float PanelW = 500f;
    private const float SettingsH = 660f;
    private const float TelemetryH = 224f;
    private const int CpuSegCount = 48;

    private readonly UwfService _service = new();
    private readonly bool _startHidden;
    private readonly bool _uiTest;
    private readonly string? _uiTestDir;
    private readonly HashSet<string> _seenWarnings = new();

    private float _scale = 1f;
    private bool _initDone;
    private bool _allowVisible;
    private bool _allowExit;
    private bool _isAdmin;

    private UwfSnapshot? _snap;
    private bool _snapLoading;
    private bool _busy;
    private string _busyText = "正在执行…";
    private DateTime _lastRefresh = DateTime.MinValue;

    // 硬件监控
    private System.Windows.Forms.Timer _tick = null!;
    private System.Windows.Forms.Timer _countdown = null!;
    private double _cpuPct = -1;
    private HardwareMonitor.MemoryInfo _mem;
    private string _cpuName = "";
    private bool _telemetryBusy;

    // 托盘
    private NotifyIcon? _tray;
    private ContextMenuStrip? _menu;
    private ToolStripMenuItem? _miAutostart;
    private System.Windows.Forms.Timer _trayFix = null!;
    private HashSet<string> _trayKeysBefore = new();
    private bool _trayPromoted;
    private int _trayFixTries;
    private Icon? _iconGreen;
    private Icon? _iconRed;
    private Icon? _iconGray;
    private bool _autostartEnabled;
    private bool _autostartBusy;

    // 关机倒计时
    private DateTime _shutdownDeadline = DateTime.MinValue;
    private bool _shutdownBusy;

    // 临时提示
    private string _notice = "";
    private DateTime _noticeUntil = DateTime.MinValue;

    // 视图状态
    private ViewMode _view = ViewMode.Main;
    private SetTab _tab = SetTab.Exclusions;
    private ConfirmDialog? _dialog;
    private bool _dialogBusy;
    private string? _hover;

    // 自测用：点击审计模式（只记录命中的控件 id，不真的执行动作）
    private bool _auditMode;
    private string? _auditLast;

    // 设置页局部状态
    private string _exclMsg = "";
    private bool _exclMsgErr;
    private float _exclScroll;
    private string _autoMsg = "";
    private bool _autoMsgErr;

    // 子控件（输入框）
    private TextBox _txtExcl = null!;
    private TextBox _txtMax = null!;
    private TextBox _txtWarn = null!;
    private TextBox _txtCrit = null!;
    private LogTextBox _txtLog = null!;

    // 字体
    private Font _fBrand = null!, _fBrandSub = null!, _fStatusLabel = null!, _fStatusMain = null!, _fStatusSub = null!;
    private Font _fRoKey = null!, _fRoVal = null!, _fPill = null!, _fGear = null!;
    private Font _fTeleTitle = null!, _fTeleLive = null!, _fTeleName = null!, _fTeleSmall = null!, _fTeleReadout = null!, _fTeleScale = null!, _fTeleSub = null!;
    private Font _fButton = null!, _fHint = null!, _fFooter = null!;
    private Font _fPendingTitle = null!, _fPendingItem = null!, _fBannerBtn = null!;
    private Font _fSettingTitle = null!, _fBack = null!, _fTab = null!, _fCardTitle = null!, _fBody = null!, _fBodySmall = null!, _fMono = null!, _fMonoSmall = null!, _fMonoInput = null!, _fBadge = null!, _fLinkBtn = null!, _fLog = null!;
    private Font _fDlgTitle = null!, _fDlgMsg = null!, _fDlgBtn = null!, _fDlgCmd = null!, _fDlgNote = null!;

    // ---------------- 布局矩形（物理像素） ----------------
    private float _panelLogicalH = 640f;
    private RectangleF _gearRect;
    private RectangleF _adminBadgeRect;
    private RectangleF _statusRect;
    private RectangleF _shutdownRect;
    private RectangleF _shutdownCancelRect;
    private RectangleF _pendingRect;
    private RectangleF _pendingItemsRect;
    private RectangleF _pendingUndoRect;
    private RectangleF _pendingRebootRect;
    private string _pendingItemsText = "";
    private RectangleF _telemetryRect;
    private RectangleF _toggleRect;
    private RectangleF _footerAutoRect;

    private RectangleF _backRect;
    private readonly RectangleF[] _tabRects = new RectangleF[4];
    private RectangleF _exclIntroRect;
    private readonly RectangleF[] _quickRects = new RectangleF[3];
    private RectangleF _exclInputRect;
    private RectangleF _exclAddRect;
    private RectangleF _exclMsgRect;
    private RectangleF _exclListRect;
    private readonly List<(RectangleF Rect, int Index)> _exclButtons = new();
    private RectangleF _ovCardRect;
    private RectangleF _typeRamRect, _typeDiskRect;
    private RectangleF _numMaxBox, _numWarnBox, _numCritBox;
    private RectangleF _applyOverlayRect;
    private RectangleF _servCardRect, _servicingBtnRect;
    private RectangleF _resetCardRect, _resetBtnRect;
    private RectangleF _autoCardRect, _autoBtnRect, _autoInfoCardRect;
    private RectangleF _logFrameRect, _openLogRect, _refreshLogRect;

    // 对话框布局
    private RectangleF _dlgRect, _dlgOkRect, _dlgCancelRect, _dlgTitleRect, _dlgMsgRect, _dlgCmdRect, _dlgNoteRect;
    private string _dlgCmdText = "";

    public MainForm(bool startHidden, bool uiTest, string? uiTestDir)
    {
        _startHidden = startHidden;
        _uiTest = uiTest;
        _uiTestDir = uiTestDir;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Pal.WindowBg;
        Text = NativeMethods.WindowTitle;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _cpuName = HardwareMonitor.GetCpuName();
        _mem = HardwareMonitor.GetMemory();
        _isAdmin = AutostartManager.IsElevated();
    }

    // ===================================================================== 初始化

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowVisible)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!_initDone)
        {
            InitializeUi();
            _initDone = true;
            BeginInvoke(new Action(async () => await StartupAsync()));
        }
    }

    private void InitializeUi()
    {
        _scale = DeviceDpi / 96f;
        if (_scale <= 0.1f) _scale = 1f;
        InitFonts();
        InitChildControls();
        InitTimers();
        InitTray();
        MeasureLayout();
    }

    private float S(float logical) => logical * _scale;

    private RectangleF L(float x, float y, float w, float h) => new(S(x), S(y), S(w), S(h));

    private Font Px(string family, float px, FontStyle style = FontStyle.Regular) =>
        new(family, px * _scale, style, GraphicsUnit.Pixel);

    private void InitFonts()
    {
        const string Yahei = "Microsoft YaHei UI";
        const string Consolas = "Consolas";

        _fBrand = Px(Yahei, 15f, FontStyle.Bold);
        _fBrandSub = Px(Yahei, 10f);
        _fStatusLabel = Px(Yahei, 10f);
        _fStatusMain = Px(Yahei, 30f, FontStyle.Bold);
        _fStatusSub = Px(Yahei, 12f);
        _fRoKey = Px(Yahei, 9.5f);
        _fRoVal = Px(Consolas, 12f);
        _fPill = Px(Yahei, 9.5f);
        _fGear = Px(Yahei, 14f, FontStyle.Bold);

        _fTeleTitle = Px(Yahei, 11f);
        _fTeleLive = Px(Yahei, 9.5f);
        _fTeleName = Px(Yahei, 10.5f);
        _fTeleSmall = Px(Yahei, 9.5f);
        _fTeleReadout = Px(Consolas, 15f, FontStyle.Bold);
        _fTeleScale = Px(Consolas, 8.5f);
        _fTeleSub = Px(Consolas, 9.5f);

        _fButton = Px(Yahei, 16f, FontStyle.Bold);
        _fHint = Px(Yahei, 10.5f);
        _fFooter = Px(Yahei, 9.5f);

        _fPendingTitle = Px(Yahei, 12f, FontStyle.Bold);
        _fPendingItem = Px(Yahei, 11f);
        _fBannerBtn = Px(Yahei, 11f, FontStyle.Bold);

        _fSettingTitle = Px(Yahei, 15f, FontStyle.Bold);
        _fBack = Px(Yahei, 11f);
        _fTab = Px(Yahei, 11.5f);
        _fCardTitle = Px(Yahei, 13f, FontStyle.Bold);
        _fBody = Px(Yahei, 12f);
        _fBodySmall = Px(Yahei, 10.5f);
        _fMono = Px(Consolas, 11f);
        _fMonoSmall = Px(Consolas, 10f);
        _fMonoInput = Px(Consolas, 12f);
        _fBadge = Px(Yahei, 10f, FontStyle.Bold);
        _fLinkBtn = Px(Yahei, 11f, FontStyle.Bold);
        _fLog = Px(Consolas, 10f);

        _fDlgTitle = Px(Yahei, 18f, FontStyle.Bold);
        _fDlgMsg = Px(Yahei, 12.5f);
        _fDlgBtn = Px(Yahei, 12.5f, FontStyle.Bold);
        _fDlgCmd = Px(Consolas, 11f);
        _fDlgNote = Px(Yahei, 10.5f);
    }

    private void InitChildControls()
    {
        TextBox MakeInput(string placeholder)
        {
            return new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Pal.WellBg,
                ForeColor = Pal.Text,
                Font = _fMonoInput,
                PlaceholderText = placeholder,
                Visible = false,
                AutoSize = false,
            };
        }

        _txtExcl = MakeInput("输入完整路径，如 C:\\Users\\Public\\MyFolder");
        _txtExcl.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (_dialog == null && !_busy) OpenAddExclusionDialog(_txtExcl.Text);
            }
        };

        _txtMax = MakeInput("");
        _txtWarn = MakeInput("");
        _txtCrit = MakeInput("");
        foreach (var tb in new[] { _txtMax, _txtWarn, _txtCrit })
        {
            tb.TextAlign = HorizontalAlignment.Right;
            tb.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    if (_dialog == null && !_busy) ApplyOverlayFromInputs();
                }
            };
        }

        _txtLog = new LogTextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Pal.WellBg,
            ForeColor = Pal.SubText,
            Font = _fLog,
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.None,
            Visible = false,
            TabStop = false,
        };

        Controls.AddRange(new Control[] { _txtExcl, _txtMax, _txtWarn, _txtCrit, _txtLog });
    }

    private void InitTimers()
    {
        _tick = new System.Windows.Forms.Timer { Interval = 5000 };
        _tick.Tick += async (_, _) => await OnTickAsync();

        _countdown = new System.Windows.Forms.Timer { Interval = 200 };
        _countdown.Tick += (_, _) => OnCountdownTick();
    }

    private void InitTray()
    {
        _iconGreen = IconFactory.CreateLampIcon(Pal.Green, Pal.GreenLight, Pal.GreenDark);
        _iconRed = IconFactory.CreateLampIcon(Pal.Red, Pal.RedLight, Pal.RedDark);
        _iconGray = IconFactory.CreateLampIcon(Pal.GrayLight, Pal.Hex("#c4c9ce"), Pal.GrayDark);

        // 图标出现后系统才写托盘偏好记录，先记下现有键名，稍后认领新出现的那一条
        _trayKeysBefore = TrayPromoter.SnapshotKeys();

        _menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Font("Microsoft YaHei UI", 9.5f),
            BackColor = Pal.Hex("#16191c"),
            ForeColor = Pal.Text,
            Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) { RoundedEdges = false },
        };

        var miOpen = new ToolStripMenuItem("打开控制台") { Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold), ForeColor = Pal.Text };
        miOpen.Click += (_, _) => ShowPanel();

        var miRefresh = new ToolStripMenuItem("刷新状态") { ForeColor = Pal.Text };
        miRefresh.Click += async (_, _) =>
        {
            await RefreshSnapshotAsync();
            if (Visible) await RefreshTelemetryAsync(true);
        };

        _miAutostart = new ToolStripMenuItem("开启开机自启") { ForeColor = Pal.Text };
        _miAutostart.Click += async (_, _) => await SetAutostartAsync(!_autostartEnabled, fromTray: true);

        var miExit = new ToolStripMenuItem("退出") { ForeColor = Pal.Text };
        miExit.Click += (_, _) => ExitApp();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            miOpen,
            miRefresh,
            new ToolStripSeparator(),
            _miAutostart,
            new ToolStripSeparator(),
            miExit,
        });
        _menu.Opening += (_, _) =>
        {
            UpdateMenuText();
            _ = RefreshAutostartStateAsync();
            if (!_trayPromoted) TryFixTrayPromotion();
        };

        _tray = new NotifyIcon
        {
            Icon = _iconGray,
            Text = "UWF 控制台 — 读取中",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                if (Visible) HidePanel();
                else ShowPanel();
            }
        };

        // 常显修复：图标刚创建时系统记录可能还没落盘，隔一会儿重试几次
        _trayFix = new System.Windows.Forms.Timer { Interval = 1500 };
        _trayFix.Tick += (_, _) => TryFixTrayPromotion();
        _trayFix.Start();
        TryFixTrayPromotion();
    }

    /// <summary>让托盘图标待在任务栏常显区，而不是隐藏图标折叠区。</summary>
    private void TryFixTrayPromotion()
    {
        if (_trayPromoted) return;
        _trayFixTries++;
        var icons = new List<Icon>();
        if (_iconGray != null) icons.Add(_iconGray);
        if (_iconRed != null) icons.Add(_iconRed);
        if (_iconGreen != null) icons.Add(_iconGreen);
        var result = TrayPromoter.Ensure(AutostartManager.CurrentExePath, icons, _trayKeysBefore,
            "UWF 系统保护控制台", AppLogger.Log);
        if (result != null)
        {
            _trayPromoted = true;
            _trayFix.Stop();
            AppLogger.Log("托盘图标已设为常显：" + result);
            return;
        }
        if (_trayFixTries >= 12)
        {
            _trayFix.Stop();
            AppLogger.Log("托盘图标常显：系统未生成图标记录，稍后可重试");
        }
    }

    private sealed class DarkMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Pal.Hex("#16191c");
        public override Color ImageMarginGradientBegin => Pal.Hex("#16191c");
        public override Color ImageMarginGradientMiddle => Pal.Hex("#16191c");
        public override Color ImageMarginGradientEnd => Pal.Hex("#16191c");
        public override Color MenuBorder => Pal.PanelBorder;
        public override Color MenuItemBorder => Pal.Hex("#3d444b");
        public override Color MenuItemSelected => Pal.Hex("#2b3136");
        public override Color MenuItemSelectedGradientBegin => Pal.Hex("#2b3136");
        public override Color MenuItemSelectedGradientEnd => Pal.Hex("#2b3136");
        public override Color SeparatorDark => Pal.Hex("#2a3036");
        public override Color SeparatorLight => Pal.Hex("#16191c");
    }

    private void UpdateMenuText()
    {
        if (_miAutostart != null)
        {
            _miAutostart.Text = _autostartEnabled ? "关闭开机自启" : "开启开机自启";
        }
    }

    // ===================================================================== 启动 / 状态刷新

    private async Task StartupAsync()
    {
        AppLogger.Log($"控制台启动：exe={AutostartManager.CurrentExePath} elevated={_isAdmin} startHidden={_startHidden}");
        await RefreshSnapshotAsync();
        await RefreshAutostartStateAsync();
        if (_uiTest)
        {
            await RunUiTestAsync();
            return;
        }
        if (!_startHidden)
        {
            ShowPanel();
        }
    }

    private async Task RefreshAutostartStateAsync()
    {
        try
        {
            var exists = await Task.Run(AutostartManager.TaskExists);
            if (exists != _autostartEnabled)
            {
                _autostartEnabled = exists;
                UpdateMenuText();
                if (Visible) Invalidate();
            }
        }
        catch
        {
            // 忽略
        }
    }

    private async Task RefreshSnapshotAsync()
    {
        if (_snapLoading) return;
        _snapLoading = true;
        try
        {
            var snap = await _service.GetSnapshotAsync();
            _snap = snap;
            _lastRefresh = DateTime.Now;
            foreach (var w in snap.LoadWarnings)
            {
                if (_seenWarnings.Add(w)) AppLogger.Log("WARN " + w);
            }
            UpdateTray();
        }
        catch (Exception ex)
        {
            AppLogger.Log("读取 UWF 状态异常：" + ex.Message);
        }
        finally
        {
            _snapLoading = false;
        }

        if (Visible || _uiTest)
        {
            Relayout();
            Invalidate();
        }
    }

    private async Task RefreshTelemetryAsync(bool sampleCpu)
    {
        _mem = HardwareMonitor.GetMemory();
        if (Visible) Invalidate();
        if (sampleCpu)
        {
            var p = await HardwareMonitor.SampleCpuPercentAsync(500);
            if (p >= 0) _cpuPct = p;
        }
        _lastRefresh = DateTime.Now;
        if (Visible) Invalidate();
    }

    private async Task OnTickAsync()
    {
        if (!Visible || _telemetryBusy) return;
        _telemetryBusy = true;
        try
        {
            await RefreshSnapshotAsync();
            if (Visible) await RefreshTelemetryAsync(true);
        }
        finally
        {
            _telemetryBusy = false;
        }
    }

    private void UpdateTray()
    {
        if (_tray == null) return;
        var state = GetLampState();
        _tray.Icon = state switch
        {
            "green" => _iconGreen,
            "red" => _iconRed,
            _ => _iconGray,
        };
        var status = state == "green" ? "保护中" : state == "red" ? "未保护" : "读取中";
        var pending = _snap != null && _snap.PendingChanges.Count > 0 ? "（有待重启更改）" : "";
        var text = $"UWF 控制台 — {status}{pending}";
        if (text.Length > 63) text = text[..63];
        _tray.Text = text;
    }

    /// <summary>灯只反映“当前会话”实际是否处于写保护中。</summary>
    private string GetLampState()
    {
        if (_snap == null) return "gray";
        return UwfActions.IsProtectedNow(_snap) ? "green" : "red";
    }

    private void SetNotice(string text)
    {
        _notice = text;
        _noticeUntil = DateTime.Now.AddSeconds(6);
    }

    private string CurrentHintText()
    {
        if (_busy) return _busyText;
        if (_notice.Length > 0 && DateTime.Now < _noticeUntil) return _notice;
        if (_snap == null) return "正在读取状态…";
        bool nowProtected = UwfActions.IsProtectedNow(_snap);
        var (_, cmds) = GetTogglePlan();
        if (cmds.Count == 0)
            return _snap.PendingChanges.Count > 0 ? "更改已写入下次会话 · 重启后生效" : "当前设置已生效";
        return nowProtected ? "点击将切换为『未保护』，需重启" : "点击将切换为『保护中』，需重启";
    }

    // ===================================================================== 显示 / 隐藏 / 面板定位

    private void ShowPanel()
    {
        if (!_initDone || IsDisposed) return;
        if (!Visible)
        {
            _view = ViewMode.Main;
            _dialog = null;
            _hover = null;
            _allowVisible = true;
            MeasureLayout();
            ApplyPanelBounds();
            SyncChildControls();
            Show();
        }
        else
        {
            MeasureLayout();
            ApplyPanelBounds();
        }
        Activate();
        BringToFront();
        Focus();
        _tick.Start();
        Invalidate();
        _ = RefreshSnapshotAsync();
        _ = RefreshTelemetryAsync(true);
    }

    private void HidePanel()
    {
        if (!Visible) return;
        _tick.Stop();
        if (!_dialogBusy) _dialog = null;
        Hide();
    }

    private void ApplyPanelBounds()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        int w = (int)Math.Round(S(PanelW));
        int h = (int)Math.Round(S(_panelLogicalH));
        int mx = (int)Math.Round(S(12));
        int my = (int)Math.Round(S(10));
        int x = wa.Right - w - mx;
        int y = wa.Bottom - h - my;
        if (x < wa.Left) x = wa.Left;
        if (y < wa.Top) y = wa.Top;

        var target = new Rectangle(x, y, w, h);
        if (Bounds != target) Bounds = target;

        using var path = Draw.RoundRect(new RectangleF(0, 0, w, h), S(16));
        var region = new Region(path);
        var old = Region;
        Region = region;
        old?.Dispose();
    }

    private void Relayout()
    {
        if (!_initDone) return;
        float oldH = _panelLogicalH;
        MeasureLayout();
        if (Visible && Math.Abs(oldH - _panelLogicalH) > 0.01f)
        {
            ApplyPanelBounds();
        }
        PositionChildControls();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!_initDone || _uiTest || !Visible) return;
        if (_dialogBusy || _busy) return;
        _dialog = null;
        HidePanel();
    }

    protected override void WndProc(ref Message m)
    {
        if (_initDone && m.Msg == NativeMethods.ShowPanelMessage)
        {
            AppLogger.Log("收到弹出面板消息");
            BeginInvoke(new Action(ShowPanel));
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HidePanel();
            return;
        }
        _tick?.Stop();
        _countdown?.Stop();
        _trayFix?.Stop();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
        base.OnFormClosing(e);
    }

    private void ExitApp()
    {
        AppLogger.Log("用户退出控制台");
        _allowExit = true;
        _allowVisible = true;
        Close();
    }

    // ===================================================================== 键盘 / 鼠标

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            if (_dialog != null)
            {
                if (!_dialogBusy)
                {
                    _dialog = null;
                    SyncChildControls();
                    Invalidate();
                }
            }
            else if (_view == ViewMode.Settings)
            {
                GoMain();
            }
            else
            {
                HidePanel();
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var id = HitTest(e.Location);
        if (id != _hover)
        {
            _hover = id;
            Cursor = id != null ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != null)
        {
            _hover = null;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var id = HitTest(e.Location);
        if (_auditMode) { _auditLast = id ?? "null"; return; }
        if (id == null) return;
        HandleClick(id);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_dialog != null || _view != ViewMode.Settings || _tab != SetTab.Exclusions) return;
        // _exclScroll 在绘制与命中里都当“逻辑像素”用（外面会乘 _scale），
        // 所以滚轮这里也只能加逻辑值，乘了 _scale 会变成一格滚两倍。
        _exclScroll -= Math.Sign(e.Delta) * 50f;
        MeasureLayout();
        Invalidate();
    }

    private bool In(RectangleF r, Point p) => r.Width > 0 && r.Height > 0 && r.Contains(p);

    private string? HitTest(Point p)
    {
        if (_dialog != null)
        {
            if (_dialogBusy) return null;
            if (In(_dlgOkRect, p)) return "dlgOk";
            if (_dialog.ShowCancel && In(_dlgCancelRect, p)) return "dlgCancel";
            return null;
        }

        if (_view == ViewMode.Main)
        {
            if (In(_gearRect, p)) return "gear";
            if (In(_shutdownCancelRect, p) && RemainingShutdownSeconds > 0 && !_shutdownBusy) return "cancelshutdown";
            if (In(_pendingUndoRect, p)) return "undo";
            if (In(_pendingRebootRect, p)) return "reboot";
            if (In(_toggleRect, p) && ToggleEnabled()) return "toggle";
            if (In(_footerAutoRect, p)) return "footerAuto";
            return null;
        }

        if (In(_backRect, p)) return "back";
        for (int i = 0; i < 4; i++)
        {
            if (In(_tabRects[i], p)) return "tab" + i;
        }

        switch (_tab)
        {
            case SetTab.Exclusions:
                if (In(_exclInputRect, p)) return "exclInputBox";
                if (In(_exclAddRect, p)) return "addExcl";
                for (int i = 0; i < 3; i++)
                {
                    if (In(_quickRects[i], p) && !IsQuickAdded(i)) return "quick" + i;
                }
                if (_exclListRect.Contains(p))
                {
                    foreach (var (rect, idx) in _exclButtons)
                    {
                        if (In(rect, p)) return "exclRemove:" + idx;
                    }
                }
                break;
            case SetTab.Advanced:
                if (In(_typeRamRect, p)) return "typeRam";
                if (In(_typeDiskRect, p)) return "typeDisk";
                if (In(_numMaxBox, p)) return "numMaxBox";
                if (In(_numWarnBox, p)) return "numWarnBox";
                if (In(_numCritBox, p)) return "numCritBox";
                if (In(_applyOverlayRect, p)) return "applyOverlay";
                if (In(_servicingBtnRect, p)) return "servicing";
                if (In(_resetBtnRect, p)) return "reset";
                break;
            case SetTab.Autostart:
                if (In(_autoBtnRect, p) && !_autostartBusy) return "autoToggle";
                break;
            case SetTab.Log:
                if (In(_openLogRect, p)) return "openLog";
                if (In(_refreshLogRect, p)) return "refreshLog";
                break;
        }
        return null;
    }

    private bool ToggleEnabled()
    {
        if (_snap == null || _busy) return false;
        var (_, cmds) = GetTogglePlan();
        return cmds.Count > 0;
    }

    private void HandleClick(string id)
    {
        if (_busy || _dialogBusy) return;
        switch (id)
        {
            case "dlgCancel":
                _dialog = null;
                SyncChildControls();
                Invalidate();
                return;
            case "dlgOk":
                _ = ConfirmDialogAsync();
                return;
            case "gear":
                GoSettings(SetTab.Exclusions);
                return;
            case "back":
                GoMain();
                return;
            case "toggle":
                OpenToggleDialog();
                return;
            case "undo":
                OpenUndoDialog();
                return;
            case "reboot":
                OpenRebootDialog();
                return;
            case "cancelshutdown":
                _ = CancelShutdownAsync();
                return;
            case "footerAuto":
                GoSettings(SetTab.Autostart);
                return;
        }

        if (id.StartsWith("tab", StringComparison.Ordinal) && id.Length == 4 && int.TryParse(id[3..], out var ti) && ti is >= 0 and < 4)
        {
            OpenTab((SetTab)ti);
            return;
        }

        switch (_tab)
        {
            case SetTab.Exclusions:
                if (id == "exclInputBox") _txtExcl.Focus();
                else if (id == "addExcl") OpenAddExclusionDialog(_txtExcl.Text);
                else if (id.StartsWith("quick", StringComparison.Ordinal) && int.TryParse(id[5..], out var qi) && qi is >= 0 and < 3)
                {
                    OpenAddExclusionDialog(QuickPath(qi));
                }
                else if (id.StartsWith("exclRemove:", StringComparison.Ordinal) && int.TryParse(id[11..], out var idx))
                {
                    var list = _snap?.FileExclusions;
                    if (list != null && idx >= 0 && idx < list.Count) OpenRemoveExclusionDialog(list[idx]);
                }
                break;
            case SetTab.Advanced:
                if (id == "typeRam") RequestOverlayType(0);
                else if (id == "typeDisk") RequestOverlayType(1);
                else if (id == "numMaxBox") _txtMax.Focus();
                else if (id == "numWarnBox") _txtWarn.Focus();
                else if (id == "numCritBox") _txtCrit.Focus();
                else if (id == "applyOverlay") ApplyOverlayFromInputs();
                else if (id == "servicing") OpenServicingDialog();
                else if (id == "reset") OpenResetDialog();
                break;
            case SetTab.Autostart:
                if (id == "autoToggle") _ = SetAutostartAsync(!_autostartEnabled, fromTray: false);
                break;
            case SetTab.Log:
                if (id == "openLog") OpenLogFile();
                else if (id == "refreshLog") RefreshLogText();
                break;
        }
    }

    // ===================================================================== 视图切换 & 子控件

    private void GoMain()
    {
        _view = ViewMode.Main;
        _dialog = null;
        _hover = null;
        SyncChildControls();
        Relayout();
        Invalidate();
    }

    private void GoSettings(SetTab tab)
    {
        _view = ViewMode.Settings;
        _tab = tab;
        _dialog = null;
        _hover = null;
        _exclMsg = "";
        _autoMsg = "";
        _exclScroll = 0;
        PrepareTabData();
        SyncChildControls();
        Relayout();
        if (tab == SetTab.Log) _txtLog.Focus();
        Invalidate();
    }

    private void OpenTab(SetTab tab)
    {
        _tab = tab;
        _hover = null;
        _dialog = null;
        if (tab == SetTab.Exclusions) _exclMsg = "";
        if (tab == SetTab.Autostart) { _autoMsg = ""; _ = RefreshAutostartStateAsync(); }
        PrepareTabData();
        SyncChildControls();
        Relayout();
        if (tab == SetTab.Log) _txtLog.Focus();
        Invalidate();
    }

    private void PrepareTabData()
    {
        if (_tab == SetTab.Advanced) FillAdvancedInputs();
        if (_tab == SetTab.Log) RefreshLogText();
    }

    private void FillAdvancedInputs()
    {
        if (_snap == null)
        {
            _txtMax.Text = "";
            _txtWarn.Text = "";
            _txtCrit.Text = "";
            return;
        }
        _txtMax.Text = _snap.OverlayMaxNext.ToString();
        _txtWarn.Text = _snap.OverlayWarnThreshold.ToString();
        _txtCrit.Text = _snap.OverlayCritThreshold.ToString();
    }

    private void RefreshLogText()
    {
        _txtLog.Text = AppLogger.GetDisplayText();
        _txtLog.SelectionStart = _txtLog.TextLength;
        _txtLog.ScrollToCaret();
    }

    private void SyncChildControls()
    {
        bool settings = _view == ViewMode.Settings && _dialog == null;
        _txtExcl.Visible = settings && _tab == SetTab.Exclusions;
        bool adv = settings && _tab == SetTab.Advanced;
        _txtMax.Visible = _txtWarn.Visible = _txtCrit.Visible = adv;
        _txtLog.Visible = settings && _tab == SetTab.Log;
        PositionChildControls();
    }

    private void PositionChildControls()
    {
        if (!_initDone) return;

        void PlaceSingle(TextBox tb, RectangleF box)
        {
            if (box.Width <= 0 || box.Height <= 0) return;
            int pad = (int)Math.Round(S(11));
            int h = tb.PreferredHeight;
            if (h <= 0) h = (int)Math.Round(S(22));
            int x = (int)Math.Round(box.X) + pad;
            int y = (int)Math.Round(box.Y + (box.Height - h) / 2f);
            int w = Math.Max(10, (int)Math.Round(box.Width) - pad * 2);
            tb.Bounds = new Rectangle(x, y, w, h);
        }

        if (_view == ViewMode.Settings)
        {
            switch (_tab)
            {
                case SetTab.Exclusions:
                    PlaceSingle(_txtExcl, _exclInputRect);
                    break;
                case SetTab.Advanced:
                    PlaceSingle(_txtMax, _numMaxBox);
                    PlaceSingle(_txtWarn, _numWarnBox);
                    PlaceSingle(_txtCrit, _numCritBox);
                    break;
                case SetTab.Log:
                    int padL = (int)Math.Round(S(10));
                    int padT = (int)Math.Round(S(9));
                    _txtLog.Bounds = new Rectangle(
                        (int)Math.Round(_logFrameRect.X) + padL,
                        (int)Math.Round(_logFrameRect.Y) + padT,
                        Math.Max(20, (int)Math.Round(_logFrameRect.Width) - padL * 2),
                        Math.Max(20, (int)Math.Round(_logFrameRect.Height) - padT * 2));
                    break;
            }
        }
    }

    // ===================================================================== 布局测量

    private void MeasureLayout()
    {
        if (!_initDone) return;

        // 清理可点击区域，避免旧视图的残留
        _gearRect = _adminBadgeRect = _statusRect = RectangleF.Empty;
        _shutdownRect = _shutdownCancelRect = RectangleF.Empty;
        _pendingRect = _pendingItemsRect = _pendingUndoRect = _pendingRebootRect = RectangleF.Empty;
        _telemetryRect = _toggleRect = _footerAutoRect = RectangleF.Empty;
        _backRect = RectangleF.Empty;
        Array.Clear(_tabRects);
        _exclIntroRect = _exclInputRect = _exclAddRect = _exclMsgRect = _exclListRect = RectangleF.Empty;
        Array.Clear(_quickRects);
        _exclButtons.Clear();
        _ovCardRect = _numMaxBox = _numWarnBox = _numCritBox = _applyOverlayRect = RectangleF.Empty;
        _typeRamRect = _typeDiskRect = RectangleF.Empty;
        _servCardRect = _servicingBtnRect = _resetCardRect = _resetBtnRect = RectangleF.Empty;
        _autoCardRect = _autoBtnRect = _autoInfoCardRect = RectangleF.Empty;
        _logFrameRect = _openLogRect = _refreshLogRect = RectangleF.Empty;
        _dlgRect = _dlgOkRect = _dlgCancelRect = _dlgTitleRect = _dlgMsgRect = _dlgCmdRect = _dlgNoteRect = RectangleF.Empty;
        _pendingItemsText = "";

        if (_view == ViewMode.Main) MeasureMain();
        else MeasureSettings();

        if (_dialog != null) LayoutDialog(_dialog);
    }

    private void MeasureMain()
    {
        const float padX = 32f;
        const float contentW = 436f;

        _gearRect = L(434f, 24f, 34f, 34f);
        _adminBadgeRect = L(434f - 8f - 58f, 31f, 58f, 20f);

        float y = 78f;
        const float statusH = 166f;
        _statusRect = L(padX, y, contentW, statusH);
        float yNext = y + statusH;

        // 关机倒计时横幅
        if (_shutdownDeadline != DateTime.MinValue)
        {
            const float sh = 50f;
            _shutdownRect = L(padX, yNext + 12f, contentW, sh);
            _shutdownCancelRect = L(padX + contentW - 12f - 88f, yNext + 12f + (sh - 28f) / 2f, 88f, 28f);
            yNext += 12f + sh;
        }

        // 待重启横幅
        var pending = _snap?.PendingChanges;
        if (pending != null && pending.Count > 0)
        {
            var items = string.Join("\n", pending.Select(p => "· " + p));
            _pendingItemsText = items;
            var measured = Draw.MeasureWrapped(items, _fPendingItem, (int)Math.Round(S(contentW - 28f)));
            float itemsH = Math.Max(S(17f), measured.Height) / _scale + 1f;
            float bannerH = 10f + 18f + 4f + itemsH + 10f + 28f + 12f;
            _pendingRect = L(padX, yNext + 12f, contentW, bannerH);
            _pendingItemsRect = L(padX + 14f, yNext + 12f + 10f + 18f + 4f, contentW - 28f, itemsH);
            float btnY = yNext + 12f + bannerH - 12f - 28f;
            _pendingRebootRect = L(padX + contentW - 12f - 86f, btnY, 86f, 28f);
            _pendingUndoRect = L(padX + contentW - 12f - 86f - 8f - 100f, btnY, 100f, 28f);
            yNext += 12f + bannerH;
        }

        float teleY = yNext + 14f;
        _telemetryRect = L(padX, teleY, contentW, TelemetryH);

        float toggleY = teleY + TelemetryH + 22f;
        _toggleRect = L((PanelW - 290f) / 2f, toggleY, 290f, 60f);
        float hintY = toggleY + 60f + 10f;
        float footerY = hintY + 16f + 6f;
        _footerAutoRect = L(PanelW - padX - 150f, footerY - 3f, 150f, 20f);
        _panelLogicalH = footerY + 14f + 28f;
    }

    private void MeasureSettings()
    {
        _panelLogicalH = SettingsH;
        _backRect = L(376f, 26f, 92f, 30f);

        const float tabY = 72f, tabH = 34f, gap = 4f;
        float tabW = (436f - gap * 3f) / 4f;
        for (int i = 0; i < 4; i++)
        {
            _tabRects[i] = L(32f + i * (tabW + gap), tabY, tabW, tabH);
        }

        switch (_tab)
        {
            case SetTab.Exclusions:
                {
                    _exclIntroRect = L(32f, 116f, 436f, 56f);
                    float quickY = 182f;
                    for (int i = 0; i < 3; i++)
                    {
                        _quickRects[i] = L(32f + 62f + i * 58f, quickY, 52f, 24f);
                    }
                    _exclInputRect = L(32f, 214f, 330f, 34f);
                    _exclAddRect = L(370f, 214f, 98f, 34f);
                    _exclMsgRect = L(32f, 254f, 436f, 16f);
                    _exclListRect = L(32f, 276f, 436f, 336f);

                    int n = _snap?.FileExclusions.Count ?? 0;
                    const float rowH = 44f, rowGap = 6f;
                    float totalH = n > 0 ? n * rowH + (n - 1) * rowGap : 0f;
                    float visibleH = 336f;
                    float maxScroll = Math.Max(0f, totalH - visibleH);
                    if (_exclScroll > maxScroll) _exclScroll = maxScroll;
                    if (_exclScroll < 0) _exclScroll = 0f;

                    for (int i = 0; i < n; i++)
                    {
                        float rowY = 276f + i * (rowH + rowGap) - _exclScroll;
                        if (rowY + rowH < 276f || rowY > 276f + 336f) continue;
                        _exclButtons.Add((L(32f + 436f - 12f - 48f, rowY + (rowH - 24f) / 2f, 48f, 24f), i));
                    }
                    break;
                }
            case SetTab.Advanced:
                {
                    float cy = 116f;
                    _ovCardRect = L(32f, cy, 436f, 300f);
                    _typeRamRect = L(32f + 238f, cy + 10f, 88f, 28f);
                    _typeDiskRect = L(32f + 334f, cy + 10f, 88f, 28f);
                    _numMaxBox = L(32f + 150f, cy + 102f, 84f, 30f);
                    _numWarnBox = L(32f + 150f, cy + 140f, 84f, 30f);
                    _numCritBox = L(32f + 150f, cy + 178f, 84f, 30f);
                    _applyOverlayRect = L(32f + 14f, cy + 254f, 156f, 30f);

                    float sy = cy + 300f + 12f;
                    _servCardRect = L(32f, sy, 436f, 100f);
                    _servicingBtnRect = L(32f + 436f - 14f - 132f, sy + 42f, 132f, 32f);

                    float ry = sy + 100f + 12f;
                    _resetCardRect = L(32f, ry, 436f, 100f);
                    _resetBtnRect = L(32f + 436f - 14f - 132f, ry + 42f, 132f, 32f);
                    break;
                }
            case SetTab.Autostart:
                {
                    _autoCardRect = L(32f, 116f, 436f, 260f);
                    _autoBtnRect = L(32f + 16f, 116f + 260f - 16f - 36f, 172f, 36f);
                    _autoInfoCardRect = L(32f, 116f + 260f + 12f, 436f, 152f);
                    break;
                }
            case SetTab.Log:
                {
                    _logFrameRect = L(32f, 116f, 436f, 478f);
                    _openLogRect = L(32f, 606f, 118f, 30f);
                    _refreshLogRect = L(32f + 118f + 8f, 606f, 88f, 30f);
                    break;
                }
        }
    }

    private void LayoutDialog(ConfirmDialog d)
    {
        const float dw = 400f, pad = 24f;
        float contentW = dw - pad * 2f;

        var msgSize = Draw.MeasureWrapped(string.IsNullOrWhiteSpace(d.Message) ? " " : d.Message, _fDlgMsg, (int)Math.Round(S(contentW)));
        float msgH = Math.Max(S(20f), msgSize.Height) / _scale + 2f;

        _dlgCmdText = "";
        float cmdH = 0f;
        if (d.CommandLines.Count > 0)
        {
            _dlgCmdText = string.Join("\n", d.CommandLines);
            var cs = Draw.MeasureWrapped(_dlgCmdText, _fDlgCmd, (int)Math.Round(S(contentW - 24f)));
            cmdH = Math.Max(S(18f), cs.Height) / _scale + 20f;
        }

        float noteH = 0f;
        if (!string.IsNullOrWhiteSpace(d.Note))
        {
            var ns = Draw.MeasureWrapped(d.Note!, _fDlgNote, (int)Math.Round(S(contentW)));
            noteH = Math.Max(S(16f), ns.Height) / _scale + 2f;
        }

        float h = pad + 26f + 10f + msgH + (cmdH > 0 ? 10f + cmdH : 0f) + (noteH > 0 ? 8f + noteH : 0f) + 20f + 34f + pad;
        float top = Math.Max(12f, (_panelLogicalH - h) / 2f);
        const float dx = (PanelW - dw) / 2f;
        _dlgRect = L(dx, top, dw, h);

        float ix = dx + pad;
        float iy = top + pad;
        _dlgTitleRect = L(ix, iy, contentW, 26f);
        iy += 26f + 10f;
        _dlgMsgRect = L(ix, iy, contentW, msgH);
        iy += msgH;
        if (cmdH > 0)
        {
            iy += 10f;
            _dlgCmdRect = L(ix, iy, contentW, cmdH);
            iy += cmdH;
        }
        if (noteH > 0)
        {
            iy += 8f;
            _dlgNoteRect = L(ix, iy, contentW, noteH);
            iy += noteH;
        }

        float btnY = top + h - pad - 34f;
        float okW = Math.Max(96f, Draw.MeasureTracked(d.OkText, _fDlgBtn, S(0.6f)) / _scale + 36f);
        float okX = dx + dw - pad - okW;
        _dlgOkRect = L(okX, btnY, okW, 34f);
        if (d.ShowCancel)
        {
            const float cancelW = 76f;
            _dlgCancelRect = L(okX - 10f - cancelW, btnY, cancelW, 34f);
        }
    }

    // ===================================================================== 对话框 & 操作

    private void ShowDialog(ConfirmDialog d)
    {
        _dialog = d;
        _hover = null;
        MeasureLayout();
        SyncChildControls();
        Invalidate();
    }

    private static ConfirmDialog ErrorDialog(string title, string message) => new()
    {
        Title = title,
        Message = message,
        OkText = "知道了",
        Accent = Pal.Red,
        ShowCancel = false,
        OnConfirm = null,
    };

    private async Task ConfirmDialogAsync()
    {
        var d = _dialog;
        if (d == null || _dialogBusy) return;
        if (d.OnConfirm == null)
        {
            _dialog = null;
            SyncChildControls();
            Invalidate();
            return;
        }

        _dialogBusy = true;
        _hover = null;
        MeasureLayout();
        SyncChildControls();
        Invalidate();

        try
        {
            await d.OnConfirm();
        }
        catch (Exception ex)
        {
            AppLogger.Log("操作异常：" + ex);
            _dialog = ErrorDialog("操作异常", ex.Message);
        }
        finally
        {
            _dialogBusy = false;
            if (ReferenceEquals(_dialog, d)) _dialog = null;
            SyncChildControls();
            Relayout();
            Invalidate();
        }
    }

    private (bool TargetOn, List<string[]> Cmds) GetTogglePlan()
    {
        if (_snap == null) return (false, new List<string[]>());
        bool nowProtected = UwfActions.IsProtectedNow(_snap);
        if (nowProtected)
        {
            return (false, UwfActions.BuildToggleOff(_snap));
        }
        return (true, UwfActions.BuildToggleOn(_snap));
    }

    private void OpenToggleDialog()
    {
        if (_snap == null || _busy) return;
        var (targetOn, cmds) = GetTogglePlan();
        if (cmds.Count == 0) return;
        string volName = _snap.Volumes.FirstOrDefault()?.DisplayName ?? "C:";

        var d = new ConfirmDialog
        {
            Title = targetOn ? "确认开启保护？" : "确认关闭保护？",
            Message = targetOn
                ? $"将为「下次会话」开启统一写入筛选器并保护 {volName} 卷。\n重启后，对受保护卷的改动会被丢弃，系统回到冻结基线。\n\n保存设置后不会自动重启，需要你重启电脑才会生效。"
                : "将为「下次会话」关闭统一写入筛选器。\n关闭并重启后，对系统盘的改动将永久写入磁盘，不再自动还原。\n\n保存设置后不会自动重启，需要你重启电脑才会生效。",
            CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
            OkText = targetOn ? "确认开启" : "确认关闭",
            Accent = targetOn ? Pal.Blue : Pal.Red,
            OnConfirm = async () =>
            {
                await ExecuteCommandsAsync(targetOn ? "开启保护" : "关闭保护", cmds,
                    targetOn ? "已写入下次会话：重启后开启保护" : "已写入下次会话：重启后关闭保护");
            },
        };
        ShowDialog(d);
    }

    private void OpenUndoDialog()
    {
        if (_snap == null || _busy) return;
        var cmds = UwfActions.BuildUndoPending(_snap);
        if (cmds.Count == 0) return;
        ShowDialog(new ConfirmDialog
        {
            Title = "撤销待生效更改？",
            Message = "将把「下次会话」的设置恢复成当前会话的状态，撤销所有排队中的更改。\n不会重启电脑。",
            CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
            OkText = "确认撤销",
            Accent = Pal.Amber,
            OnConfirm = async () =>
            {
                await ExecuteCommandsAsync("撤销待生效更改", cmds, "已撤销待生效更改，无需重启");
            },
        });
    }

    private void OpenRebootDialog()
    {
        if (_busy) return;
        ShowDialog(new ConfirmDialog
        {
            Title = "立即重启电脑？",
            Message = "系统将在 10 秒后重启，以应用待生效的更改。\n请先保存其它程序中未保存的工作；重启前可以在控制台里点「取消重启」。",
            CommandLines = new List<string> { "shutdown /r /t 10" },
            OkText = "立即重启",
            Accent = Pal.Red,
            OnConfirm = IssueRebootAsync,
        });
    }

    private async Task<bool> ExecuteCommandsAsync(string actionName, List<string[]> cmds, string? successNotice = null)
    {
        bool allOk = true;
        UwfResult? failed = null;
        string[]? failedCmd = null;
        _busy = true;
        _busyText = "正在执行…";
        Invalidate();
        try
        {
            foreach (var c in cmds)
            {
                AppLogger.Log("▶ " + UwfCli.Describe(c));
                var r = await UwfCli.RunAsync(c);
                AppLogger.Log(string.IsNullOrWhiteSpace(r.Output) ? "(无输出)" : r.Output);
                AppLogger.Log(r.Success
                    ? $"✔ 命令执行成功（退出码 {r.ExitCode}）"
                    : $"✘ 命令执行失败（退出码 {r.ExitCode}，{r.ExitCodeText}）");
                if (!r.Success)
                {
                    allOk = false;
                    failed = r;
                    failedCmd = c;
                    break;
                }
            }
        }
        finally
        {
            _busy = false;
        }

        if (!allOk && failed != null)
        {
            _dialog = ErrorDialog("命令执行失败",
                $"操作：{actionName}\n命令：{UwfCli.Describe(failedCmd!)}\n退出码：{failed.ExitCode}（{failed.ExitCodeText}）\n\n{FailureSummary(failed, 520)}");
        }
        else
        {
            if (successNotice != null) SetNotice(successNotice);
            AppLogger.Log($"✔ 已完成：{actionName}");
        }

        await RefreshSnapshotAsync();
        return allOk;
    }

    private static string Shorten(string s, int max)
    {
        s = (s ?? "").Trim();
        return s.Length <= max ? s : s[..max] + "…";
    }

    /// <summary>从 uwfmgr 的完整输出里挑出最有用的一行错误提示（完整输出已写入运行日志）。</summary>
    private static string FailureSummary(UwfResult r, int max)
    {
        var lines = (r.Output ?? "").Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var err = lines.LastOrDefault(l => l.Contains("错误") || l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.Contains("失败"));
        if (err != null) return Shorten(err, max);
        var tail = lines.Length > 0 ? string.Join("\n", lines.TakeLast(3)) : $"退出码 {r.ExitCode}（{r.ExitCodeText}），命令没有返回说明。";
        return Shorten(tail, max);
    }

    // ---------------- 重启 / 取消重启

    private int RemainingShutdownSeconds =>
        _shutdownDeadline == DateTime.MinValue ? 0 : Math.Max(0, (int)Math.Ceiling((_shutdownDeadline - DateTime.Now).TotalSeconds));

    private async Task<(bool Ok, string Output)> RunShutdownAsync(params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = new Process { StartInfo = psi };
            if (!p.Start()) return (false, "无法启动 shutdown.exe");
            var stdout = await p.StandardOutput.ReadToEndAsync();
            var stderr = await p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(true); } catch { }
                return (false, "shutdown.exe 执行超时");
            }
            var output = (stdout + "\n" + stderr).Trim();
            var cmd = "shutdown " + string.Join(' ', args.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a));
            AppLogger.Log((p.ExitCode == 0 ? "▶ " : "✘ ") + cmd + $"\n{(output.Length > 0 ? output : "(无输出)")}\n退出码 {p.ExitCode}");
            return (p.ExitCode == 0, output.Length > 0 ? output : $"退出码 {p.ExitCode}");
        }
        catch (Exception ex)
        {
            AppLogger.Log("shutdown 调用异常：" + ex.Message);
            return (false, ex.Message);
        }
    }

    private async Task IssueRebootAsync()
    {
        var (ok, output) = await RunShutdownAsync("/r", "/t", "10", "/c", "UWF 控制台：正在重启以应用更改");
        if (ok)
        {
            _shutdownDeadline = DateTime.Now.AddSeconds(10);
            _countdown.Start();
            SetNotice("已计划重启：10 秒后执行，可随时取消");
            AppLogger.Log("已计划重启：10 秒后执行");
        }
        else
        {
            _dialog = ErrorDialog("无法发起重启", output);
        }
        Relayout();
        Invalidate();
    }

    private async Task CancelShutdownAsync()
    {
        if (_shutdownBusy) return;
        _shutdownBusy = true;
        try
        {
            var (ok, output) = await RunShutdownAsync("/a");
            if (ok)
            {
                _shutdownDeadline = DateTime.MinValue;
                _countdown.Stop();
                SetNotice("已取消重启");
                AppLogger.Log("已取消重启计划");
            }
            else
            {
                _dialog = ErrorDialog("取消重启失败", output);
            }
            Relayout();
            Invalidate();
        }
        finally
        {
            _shutdownBusy = false;
        }
    }

    private void OnCountdownTick()
    {
        if (_shutdownDeadline == DateTime.MinValue)
        {
            _countdown.Stop();
            return;
        }
        if (DateTime.Now >= _shutdownDeadline)
        {
            // 10 秒已到：系统本应重启；若还活着说明重启被取消/拦住了，复位横幅，避免一直显示“正在重启…”
            _shutdownDeadline = DateTime.MinValue;
            _countdown.Stop();
            Relayout();
        }
        if (Visible) Invalidate();
    }

    // ---------------- 排除项

    private static readonly string[] QuickLabels = { "桌面", "下载", "文档" };

    private static string QuickPath(int index)
    {
        try
        {
            return index switch
            {
                0 => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                1 => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                _ => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
        }
        catch
        {
            return "";
        }
    }

    private bool IsQuickAdded(int index)
    {
        var p = NormalizeExclPath(QuickPath(index));
        if (p.Length == 0 || _snap == null) return false;
        return _snap.FileExclusions.Any(e => e.InNext && e.Path.Equals(p, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeExclPath(string? raw)
    {
        var p = (raw ?? "").Trim().Trim('"');
        if (p.Length == 0) return "";
        p = p.Replace('/', '\\');
        if (p.Length > 3 && p[1] == ':') p = p.TrimEnd('\\');
        return p;
    }

    private void SetExclMsg(string text, bool isError)
    {
        _exclMsg = text;
        _exclMsgErr = isError;
        Invalidate();
    }

    private void OpenAddExclusionDialog(string? rawPath)
    {
        if (_busy) return;
        var path = NormalizeExclPath(rawPath);
        if (path.Length == 0)
        {
            SetExclMsg("请输入路径", true);
            return;
        }
        bool isC = path.Length >= 3 && (path[0] == 'C' || path[0] == 'c') && path[1] == ':' && path[2] == '\\';
        bool isVolGuid = path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase);
        if (!isC && !isVolGuid)
        {
            SetExclMsg("请输入 C 盘下的完整路径，例如 C:\\Users\\Public\\MyFolder", true);
            return;
        }
        if (path.Equals(@"C:\", StringComparison.OrdinalIgnoreCase) || path.Equals("C:", StringComparison.OrdinalIgnoreCase))
        {
            SetExclMsg("不能排除整个 C 盘根目录", true);
            return;
        }
        if (_snap == null)
        {
            SetExclMsg("状态尚未读取完成，请稍候再试", true);
            return;
        }
        if (_snap.FileExclusions.Any(e => e.InNext && e.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            SetExclMsg("该路径已在清单中", false);
            return;
        }

        var cmds = new List<string[]> { new[] { "file", "add-exclusion", path } };
        ShowDialog(new ConfirmDialog
        {
            Title = "添加排除项？",
            Message = "排除后，该路径在写保护下依然可以写入，重启后也不会丢失。\n\n添加会在下一次重启后生效。",
            CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
            OkText = "确认添加",
            Accent = Pal.Blue,
            OnConfirm = async () =>
            {
                var ok = await ExecuteCommandsAsync("添加排除项", cmds, null);
                if (ok)
                {
                    _txtExcl.Text = "";
                    SetExclMsg("已添加，下次重启后生效", false);
                    SetNotice("已添加排除项，重启后生效");
                }
            },
        });
    }

    private void OpenRemoveExclusionDialog(ExclusionInfo e)
    {
        if (_busy) return;

        if (e.InCurrent && e.InNext)
        {
            // 生效中 → 排队移除
            var cmds = new List<string[]> { new[] { "file", "remove-exclusion", e.Path } };
            ShowDialog(new ConfirmDialog
            {
                Title = "移除排除项？",
                Message = "将该路径从下次会话中移除。\n重启后，该路径会重新受写保护，写入的改动会被丢弃。",
                CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
                OkText = "确认移除",
                Accent = Pal.Red,
                OnConfirm = async () =>
                {
                    var ok = await ExecuteCommandsAsync("移除排除项", cmds, null);
                    if (ok)
                    {
                        SetExclMsg("已提交移除，下次重启后生效", false);
                        SetNotice("已排队移除排除项，重启后生效");
                    }
                },
            });
        }
        else if (!e.InCurrent && e.InNext)
        {
            // 待生效的新增 → 撤销新增（无需重启）
            var cmds = new List<string[]> { new[] { "file", "remove-exclusion", e.Path } };
            ShowDialog(new ConfirmDialog
            {
                Title = "撤销添加？",
                Message = "该排除项尚未生效，撤销后无需重启。",
                CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
                OkText = "确认撤销",
                Accent = Pal.Amber,
                OnConfirm = async () =>
                {
                    var ok = await ExecuteCommandsAsync("撤销添加排除项", cmds, null);
                    if (ok)
                    {
                        SetExclMsg("已撤销添加，无需重启", false);
                        SetNotice("已撤销添加");
                    }
                },
            });
        }
        else if (e.InCurrent && !e.InNext)
        {
            // 待移除 → 撤销移除（无需重启）
            var cmds = new List<string[]> { new[] { "file", "add-exclusion", e.Path } };
            ShowDialog(new ConfirmDialog
            {
                Title = "撤销移除？",
                Message = "将该路径重新加回下次会话，恢复为生效状态，无需重启。",
                CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
                OkText = "确认撤销",
                Accent = Pal.Amber,
                OnConfirm = async () =>
                {
                    var ok = await ExecuteCommandsAsync("撤销移除排除项", cmds, null);
                    if (ok)
                    {
                        SetExclMsg("已撤销移除，无需重启", false);
                        SetNotice("已撤销移除，排除项恢复生效");
                    }
                },
            });
        }
    }

    // ---------------- 高级设置

    private bool ValidateOverlayInputs(out int max, out int warn, out int crit)
    {
        max = warn = crit = 0;
        if (!int.TryParse(_txtMax.Text.Trim(), out max) ||
            !int.TryParse(_txtWarn.Text.Trim(), out warn) ||
            !int.TryParse(_txtCrit.Text.Trim(), out crit))
        {
            ShowDialog(ErrorDialog("设置有误", "最大大小、警告阈值、严重阈值都必须是整数（单位 MB）。"));
            return false;
        }
        if (max < 1024 || max > 262144)
        {
            ShowDialog(ErrorDialog("设置有误", "覆盖层最大大小必须在 1024 ～ 262144 MB 之间。"));
            return false;
        }
        if (warn < 1 || crit < 1)
        {
            ShowDialog(ErrorDialog("设置有误", "警告阈值和严重阈值必须大于 0。"));
            return false;
        }
        if (warn >= crit)
        {
            ShowDialog(ErrorDialog("设置有误", "警告阈值必须小于严重阈值。"));
            return false;
        }
        if (crit > max)
        {
            ShowDialog(ErrorDialog("设置有误", "严重阈值不能大于最大大小。"));
            return false;
        }
        return true;
    }

    private void ApplyOverlayFromInputs()
    {
        if (_busy) return;
        if (_snap == null)
        {
            ShowDialog(ErrorDialog("尚未读取状态", "UWF 状态尚未读取完成，请稍候再试。"));
            return;
        }
        if (!ValidateOverlayInputs(out var max, out var warn, out var crit)) return;
        ApplyOverlayCore(_snap.OverlayTypeNext, max, warn, crit);
    }

    /// <summary>点击“内存 RAM / 磁盘 Disk”：只改覆盖层类型，上限与阈值沿用输入框当前值。</summary>
    private void RequestOverlayType(int targetType)
    {
        if (_busy) return;
        if (_snap == null)
        {
            ShowDialog(ErrorDialog("尚未读取状态", "UWF 状态尚未读取完成，请稍候再试。"));
            return;
        }
        if (_snap.OverlayTypeNext == targetType)
        {
            ShowDialog(new ConfirmDialog
            {
                Title = "无需切换",
                Message = $"覆盖层类型已经是 {UwfSnapshot.OverlayTypeText(targetType)}。",
                OkText = "知道了",
                Accent = Pal.Blue,
                ShowCancel = false,
            });
            return;
        }
        if (!ValidateOverlayInputs(out var max, out var warn, out var crit)) return;
        ApplyOverlayCore(targetType, max, warn, crit);
    }

    private void ApplyOverlayCore(int typeNext, int max, int warn, int crit)
    {
        if (_snap == null) return;
        bool typeChanged = typeNext != _snap.OverlayTypeNext;

        // 微软文档：overlay set-type 要求当前会话 UWF 未启用；在受保护会话里写入会随重启丢失。
        if (typeChanged && _snap.FilterCurrent)
        {
            ShowDialog(ErrorDialog("需要先关闭保护",
                "切换覆盖层类型（内存 RAM ↔ 磁盘 Disk）要求当前会话未开启 UWF。\n请先回到主面板关闭保护，重启进入未保护会话后再切换。"));
            return;
        }

        string root = "C:\\";
        int freeMb = 0;
        if (typeChanged && typeNext == 1)
        {
            try
            {
                root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                freeMb = (int)Math.Min(int.MaxValue, new DriveInfo(root).AvailableFreeSpace / (1024L * 1024L));
            }
            catch { freeMb = 0; }
            if (freeMb > 0 && freeMb <= max)
            {
                ShowDialog(ErrorDialog("C 盘空间不足",
                    $"磁盘覆盖层会在系统盘（{root}）创建与最大大小等大的覆盖层文件。\n当前可用空间约 {freeMb} MB，不大于覆盖层上限 {max} MB；请先调小上限或清理磁盘。"));
                return;
            }
        }

        var cmds = UwfActions.BuildOverlayCommands(_snap, typeNext, max, warn, crit);
        if (cmds.Count == 0)
        {
            ShowDialog(new ConfirmDialog { Title = "没有变化", Message = "覆盖层设置与当前一致，无需应用。", OkText = "知道了", Accent = Pal.Blue, ShowCancel = false });
            return;
        }

        string title, message, okText;
        if (typeChanged && typeNext == 1)
        {
            title = "切换为磁盘覆盖层？";
            message = $"切换后会在系统盘 {root} 创建约 {max} MB 的覆盖层文件（当前可用约 {freeMb} MB）。\n" +
                      "磁盘型占用硬盘空间；内存型读写更快、重启清零。\n切换将在下次重启后生效。";
            okText = "确认切换";
        }
        else if (typeChanged)
        {
            title = "切换为内存覆盖层？";
            message = "切换后覆盖层改回占用内存（不再使用系统盘上的覆盖层文件）。\n切换将在下次重启后生效。";
            okText = "确认切换";
        }
        else
        {
            title = "应用覆盖层设置？";
            message = "最大大小在下次重启后生效；警告/严重阈值立即生效。\n请确保：警告阈值 < 严重阈值 ≤ 最大大小。";
            okText = "确认应用";
        }
        if (typeChanged && !UwfActions.WillBeProtected(_snap))
        {
            message += "\n当前未开启保护：切换后请回到主面板开启保护并重启。";
        }

        ShowDialog(new ConfirmDialog
        {
            Title = title,
            Message = message,
            CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
            OkText = okText,
            Accent = Pal.Blue,
            OnConfirm = async () =>
            {
                var ok = await ExecuteCommandsAsync(typeChanged ? "切换覆盖层类型" : "应用覆盖层设置", cmds,
                    typeChanged ? "覆盖层类型已写入下次会话，重启后生效" : "覆盖层设置已提交");
                if (ok)
                {
                    FillAdvancedInputs();
                }
            },
        });
    }

    private void OpenServicingDialog()
    {
        if (_snap == null || _busy) return;
        bool enable = !_snap.ServicingNext;
        if (!enable && _snap.ServicingNext == _snap.ServicingCurrent && _snap.ServicingCurrent == false)
        {
            ShowDialog(new ConfirmDialog { Title = "提示", Message = "服务模式当前已关闭。", OkText = "知道了", Accent = Pal.Blue, ShowCancel = false });
            return;
        }
        var cmds = UwfActions.BuildSetServicing(enable);
        var d = new ConfirmDialog
        {
            Title = enable ? "启用服务模式？" : "关闭服务模式？",
            Message = enable
                ? "服务模式用于在保持筛选器的同时安装系统更新，将在下一次重启后生效。\n启用期间系统改动会进入覆盖层，更新完成后请记得关闭服务模式并再次重启。"
                : "将在下一次重启后关闭服务模式。",
            CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
            OkText = enable ? "确认启用" : "确认关闭",
            Accent = enable ? Pal.Blue : Pal.Amber,
            OnConfirm = async () =>
            {
                await ExecuteCommandsAsync(enable ? "启用服务模式" : "关闭服务模式", cmds,
                    enable ? "服务模式已写入下次会话，重启后生效" : "已关闭服务模式（下次会话）");
            },
        };
        ShowDialog(d);
    }

    private void OpenResetDialog()
    {
        if (_snap == null || _busy) return;
        var cmds = new List<string[]> { new[] { "filter", "reset-settings" } };
        ShowDialog(new ConfirmDialog
        {
            Title = "重置所有 UWF 设置？",
            Message = "将把 UWF 的所有设置恢复为 Windows 出厂值（筛选器、卷保护、排除项、覆盖层 1024 / 512 / 1024 等），重启后生效。\n\n此操作会清空当前全部 UWF 配置，请谨慎确认。",
            CommandLines = cmds.Select(c => UwfCli.Describe(c)).ToList(),
            OkText = "确认重置",
            Accent = Pal.Red,
            OnConfirm = async () =>
            {
                await ExecuteCommandsAsync("重置所有 UWF 设置", cmds, "已重置所有 UWF 设置，重启后生效");
            },
        });
    }

    // ---------------- 开机自启

    private async Task SetAutostartAsync(bool enable, bool fromTray)
    {
        if (_autostartBusy) return;
        _autostartBusy = true;
        _autoMsg = enable ? "正在登记开机自启…" : "正在关闭开机自启…";
        _autoMsgErr = false;
        Invalidate();
        try
        {
            var (ok, output) = await Task.Run(() => enable ? AutostartManager.Enable() : AutostartManager.Disable());
            _autostartEnabled = await Task.Run(AutostartManager.TaskExists);
            if (ok)
            {
                _autoMsg = enable ? "已启用：登录 Windows 后将自动在托盘启动" : "已关闭开机自启";
                _autoMsgErr = false;
                SetNotice(_autoMsg);
            }
            else
            {
                _autoMsg = "操作失败：" + Shorten(output, 140);
                _autoMsgErr = true;
                if (fromTray && !Visible)
                {
                    MessageBox.Show(_autoMsg, "UWF 控制台", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else if (fromTray && Visible)
                {
                    ShowDialog(ErrorDialog("开机自启设置失败", output));
                }
            }
            UpdateMenuText();
        }
        catch (Exception ex)
        {
            _autoMsg = "操作异常：" + ex.Message;
            _autoMsgErr = true;
        }
        finally
        {
            _autostartBusy = false;
            Invalidate();
        }
    }

    // ---------------- 日志

    private void OpenLogFile()
    {
        try
        {
            AppLogger.Log("打开日志文件"); // 确保文件存在
            Process.Start(new ProcessStartInfo(AppLogger.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowDialog(ErrorDialog("无法打开日志文件", ex.Message + "\n\n日志路径：" + AppLogger.FilePath));
        }
    }

    // ===================================================================== 界面自测（截图 + 真实读写验证）

    private void CaptureScreen(string dir, string fileName)
    {
        try
        {
            var path = Path.Combine(dir, fileName);
            using var bmp = new Bitmap(Width, Height);
            // 用 DrawToBitmap 而不是 CopyFromScreen：面板是 TopMost 且失焦会自动收起，
            // 一旦有别的窗口抢焦点，抓屏就抓到别人了；自绘窗口直接渲染最稳。
            DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
            bmp.Save(path, ImageFormat.Png);
        }
        catch (Exception ex)
        {
            AppLogger.Log("截图失败 " + fileName + "：" + ex.Message);
        }
    }

    // 点击审计：把鼠标消息按“客户区坐标”投回本窗口，走的是 OnMouseDown → HitTest
    // 的真实链路。只记录命中的控件 id，不执行任何动作，所以不会改 UWF 状态。
    // 它专门用来兜住“按钮画在这儿、点击区在那儿”这类缩放/偏移错位。
    private async Task RunClickAuditAsync(Action<string> T)
    {
        int ok = 0, fail = 0, skip = 0;
        _auditMode = true;
        try
        {
            async Task Probe(string label, RectangleF r, string expect)
            {
                if (r.Width <= 0 || r.Height <= 0)
                {
                    skip++;
                    T($"click:{label} SKIP（当前不可用/区域为空）");
                    return;
                }
                int x = (int)Math.Round(r.X + r.Width / 2f);
                int y = (int)Math.Round(r.Y + r.Height / 2f);
                var lp = (IntPtr)((y << 16) | (x & 0xFFFF));
                _auditLast = null;
                NativeMethods.PostMessage(Handle, 0x0200, IntPtr.Zero, lp);
                NativeMethods.PostMessage(Handle, 0x0201, (IntPtr)1, lp);
                NativeMethods.PostMessage(Handle, 0x0202, IntPtr.Zero, lp);
                await Task.Delay(40);
                var got = _auditLast ?? "null";
                bool good = got == expect;
                if (good) ok++; else fail++;
                T($"click:{label} at({x},{y}) expect={expect} got={got} {(good ? "OK" : "FAIL")}");
            }

            GoMain();
            await Task.Delay(150);
            await Probe("主面板/设置齿轮", _gearRect, "gear");
            await Probe("主面板/页脚自启", _footerAutoRect, "footerAuto");
            if (ToggleEnabled()) await Probe("主面板/开关保护", _toggleRect, "toggle");
            else { skip++; T("click:主面板/开关保护 SKIP（当前没有可执行的开关计划）"); }

            var tabs = new (SetTab Tab, string Name)[]
            {
                (SetTab.Exclusions, "排除清单"), (SetTab.Advanced, "高级"),
                (SetTab.Autostart, "开机自启"), (SetTab.Log, "运行日志"),
            };
            foreach (var (tab, name) in tabs)
            {
                GoSettings(tab);
                await Task.Delay(220);
                await Probe(name + "/返回", _backRect, "back");
                for (int i = 0; i < 4; i++) await Probe($"{name}/页签{i}", _tabRects[i], "tab" + i);

                switch (tab)
                {
                    case SetTab.Exclusions:
                        await Probe(name + "/输入框", _exclInputRect, "exclInputBox");
                        await Probe(name + "/添加", _exclAddRect, "addExcl");
                        for (int i = 0; i < 3; i++)
                        {
                            if (IsQuickAdded(i)) { skip++; T($"click:{name}/快捷{i} SKIP（已添加）"); continue; }
                            await Probe($"{name}/快捷{i}", _quickRects[i], "quick" + i);
                        }
                        if (_exclButtons.Count == 0) { skip++; T("click:" + name + "/行内删除 SKIP（清单为空）"); }
                        foreach (var (rect, idx) in _exclButtons.Take(3))
                            await Probe($"{name}/删除{idx}", rect, "exclRemove:" + idx);
                        break;
                    case SetTab.Advanced:
                        await Probe(name + "/类型内存", _typeRamRect, "typeRam");
                        await Probe(name + "/类型磁盘", _typeDiskRect, "typeDisk");
                        await Probe(name + "/上限框", _numMaxBox, "numMaxBox");
                        await Probe(name + "/警告框", _numWarnBox, "numWarnBox");
                        await Probe(name + "/严重框", _numCritBox, "numCritBox");
                        await Probe(name + "/应用覆盖层", _applyOverlayRect, "applyOverlay");
                        await Probe(name + "/维护模式", _servicingBtnRect, "servicing");
                        await Probe(name + "/重置设置", _resetBtnRect, "reset");
                        break;
                    case SetTab.Autostart:
                        await Probe(name + "/自启开关", _autoBtnRect, "autoToggle");
                        break;
                    case SetTab.Log:
                        await Probe(name + "/打开日志", _openLogRect, "openLog");
                        await Probe(name + "/刷新日志", _refreshLogRect, "refreshLog");
                        break;
                }
            }

            // 确认对话框的两个按钮
            GoMain();
            await Task.Delay(150);
            OpenToggleDialog();
            await Task.Delay(300);
            if (_dialog != null)
            {
                await Probe("对话框/确认", _dlgOkRect, "dlgOk");
                await Probe("对话框/取消", _dlgCancelRect, "dlgCancel");
                _dialog = null;
                SyncChildControls();
                Invalidate();
            }
            else { skip += 2; T("click:对话框 SKIP（没有可确认的开关计划）"); }

            await Task.Delay(100);
            T($"CLICKAUDIT ok={ok} fail={fail} skip={skip} {(fail == 0 ? "PASS" : "FAIL")}");
        }
        finally
        {
            _auditMode = false;
            _auditLast = null;
        }
    }

    private async Task RunUiTestAsync()
    {
        var dir = string.IsNullOrWhiteSpace(_uiTestDir) ? Path.Combine(Path.GetTempPath(), "uwfconsole_uitest") : _uiTestDir!;
        var resultPath = Path.Combine(dir, "uitest_result.txt");
        var sb = new StringBuilder();
        void T(string s)
        {
            sb.AppendLine(s);
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(resultPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { /* 忽略 */ }
        }

        try
        {
            Directory.CreateDirectory(dir);
            T("uitest start " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            T("scale=" + _scale + " dpi=" + DeviceDpi + " work=" + (Screen.PrimaryScreen?.WorkingArea.ToString() ?? "?"));

            ShowPanel();
            await Task.Delay(900);
            await RefreshTelemetryAsync(true);
            await Task.Delay(200);
            T("bounds=" + Bounds + " lamp=" + GetLampState());
            CaptureScreen(dir, "01-主面板-未保护.png");
            T("captured 01");

            OpenToggleDialog();
            await Task.Delay(300);
            CaptureScreen(dir, "02-确认开启保护.png");
            T("captured 02");
            _dialog = null;
            SyncChildControls();
            Invalidate();

            GoSettings(SetTab.Exclusions);
            await Task.Delay(400);
            CaptureScreen(dir, "03-设置-排除清单.png");
            T("captured 03");

            GoSettings(SetTab.Advanced);
            await Task.Delay(300);
            CaptureScreen(dir, "04-设置-高级.png");
            T("captured 04");

            GoSettings(SetTab.Autostart);
            await Task.Delay(300);
            CaptureScreen(dir, "05-设置-开机自启.png");
            T("captured 05");

            GoSettings(SetTab.Log);
            await Task.Delay(300);
            CaptureScreen(dir, "06-设置-运行日志.png");
            T("captured 06");

            GoMain();
            await Task.Delay(200);

            // 真实写入：开启保护（只写下次会话）→ 截图 → 撤销待生效 → 恢复原状
            if (_snap != null && !_snap.FilterCurrent)
            {
                var (_, cmds) = GetTogglePlan();
                T("toggle-on cmds=" + string.Join(" ; ", cmds.Select(c => UwfCli.Describe(c))));
                var ok = await ExecuteCommandsAsync("测试开启保护", cmds, "已写入下次会话：重启后开启保护");
                await Task.Delay(450);
                var volC = _snap?.Volumes.FirstOrDefault(v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase));
                T($"toggle-on ok={ok} pending={_snap?.PendingChanges.Count ?? -1} lampNow={UwfActions.IsProtectedNow(_snap!)} willBe={UwfActions.WillBeProtected(_snap!)} Ccur={volC?.CurrentProtected} Cnext={volC?.NextProtected}");
                CaptureScreen(dir, "07-主面板-待重启.png");
                T("captured 07");

                if (ok && _snap != null)
                {
                    var undo = UwfActions.BuildUndoPending(_snap);
                    T("undo cmds=" + string.Join(" ; ", undo.Select(c => UwfCli.Describe(c))));
                    var uok = await ExecuteCommandsAsync("测试撤销待生效", undo, "已撤销待生效更改，无需重启");
                    await Task.Delay(450);
                    var v2 = _snap?.Volumes.FirstOrDefault(v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase));
                    T($"undo ok={uok} pending={_snap?.PendingChanges.Count ?? -1} filterCurrent={_snap?.FilterCurrent} filterNext={_snap?.FilterNext} Ccur={v2?.CurrentProtected} Cnext={v2?.NextProtected}");
                }
            }

            GoMain();
            await Task.Delay(300);
            CaptureScreen(dir, "08-主面板-已恢复.png");
            T("captured 08");

            // 退出前确认自启状态未改动
            T("autostart=" + AutostartManager.TaskExists());

            // 全控件点击命中审计（不执行动作）
            GoMain();
            await Task.Delay(200);
            await RunClickAuditAsync(T);

            HidePanel();
            T("UITEST_OK");
        }
        catch (Exception ex)
        {
            T("UITEST_EXCEPTION " + ex);
            AppLogger.Log("uitest 异常：" + ex);
        }
        finally
        {
            _allowVisible = true;
            _allowExit = true;
            Close();
            Application.Exit();
        }
    }
}