using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace UwfConsoleSetup;

internal sealed class SetupForm : Form
{
    private const float W = 880f;
    private const float H = 660f;

    private float _scale = 1f;
    private int _page;

    private readonly InstallOptions _opt = new();
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private readonly List<string> _log = new();

    private bool _busy, _done, _failed;
    private int _progress;
    private string _status = "准备安装…";
    private string _error = "";
    private string _pathError = "";
    private string _installedVersion = "";
    private string? _uwfWarning;
    private string? _hot;
    private float _scroll, _scrollMax;

    private RectangleF _rClose, _rNext, _rBack, _rBrowse, _rPath, _rView, _rAll, _rNone, _rOpen, _rLogBtn;
    private readonly List<(string Id, RectangleF Rect)> _checkRects = new();
    private readonly List<(int Index, RectangleF Rect)> _stepRects = new();

    private Font _fApp = null!, _fTitle = null!, _fH2 = null!, _fBody = null!, _fSmall = null!, _fTiny = null!, _fMono = null!, _fBtn = null!;
    private TextBox _txtDir = null!;
    private Bitmap? _appIcon;

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 2;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_MOUSEWHEEL = 0x020A;

    // 自动测试用：按客户区坐标向自己投递一次左键按下/抬起
    private void InjectClick(Point client)
    {
        var lp = (IntPtr)((client.Y << 16) | (client.X & 0xFFFF));
        SendMessage(Handle, WM_LBUTTONDOWN, (IntPtr)1, lp);
        SendMessage(Handle, WM_LBUTTONUP, IntPtr.Zero, lp);
    }

    public SetupForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Pal.WindowBg;
        Text = "UWF 系统保护控制台 安装程序";
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        foreach (var def in Tweaks.All)
            if (def.DefaultOn) _selected.Add(def.Id);

        _installedVersion = Installer.InstalledVersion() ?? "";

        Load += (_, _) =>
        {
            _scale = DeviceDpi / 96f;
            if (_scale <= 0.1f) _scale = 1f;
            InitFonts();
            InitTextBox();
            ClientSize = new Size((int)Math.Round(W * _scale), (int)Math.Round(H * _scale));
            ApplyRegion();
            Measure();

            var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
            Location = new Point(
                wa.Left + Math.Max(0, (wa.Width - Width) / 2),
                wa.Top + Math.Max(0, (wa.Height - Height) / 2));
        };

        Shown += async (_, _) =>
        {
            _uwfWarning = await Task.Run(() =>
            {
                var enabled = Installer.IsUwfEnabledNow();
                return enabled == true ? "当前会话已开启 UWF 写保护" : null;
            });
            Invalidate();
        };
    }

    // ---------------------------------------------------------------- 初始化

    private void InitFonts()
    {
        _fApp = Px("Microsoft YaHei UI", 15.5f, FontStyle.Bold);
        _fTitle = Px("Microsoft YaHei UI", 21f, FontStyle.Bold);
        _fH2 = Px("Microsoft YaHei UI", 13.5f, FontStyle.Bold);
        _fBody = Px("Microsoft YaHei UI", 12.5f);
        _fSmall = Px("Microsoft YaHei UI", 11.5f);
        _fTiny = Px("Microsoft YaHei UI", 10.5f);
        _fMono = Px("Consolas", 10.5f);
        _fBtn = Px("Microsoft YaHei UI", 12.5f, FontStyle.Bold);

        try
        {
            using var ico = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            _appIcon = ico?.ToBitmap();
        }
        catch { }
    }

    private void InitTextBox()
    {
        _txtDir = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = Pal.WellBg,
            ForeColor = Pal.Text,
            Font = Px("Consolas", 12f),
            Text = _opt.TargetDir,
            Visible = false,
            AutoSize = false,
        };
        _txtDir.TextChanged += (_, _) =>
        {
            _pathError = "";
            Invalidate();
        };
        _txtDir.SelectionLength = 0;
        Controls.Add(_txtDir);
    }

    private Font Px(string family, float px, FontStyle style = FontStyle.Regular)
        => new(family, px * _scale, style, GraphicsUnit.Pixel);

    private float S(float logical) => logical * _scale;
    private RectangleF L(float x, float y, float w, float h) => new(S(x), S(y), S(w), S(h));

    private void ApplyRegion()
    {
        using var path = Draw.RoundRect(new RectangleF(0, 0, Width, Height), S(12));
        var region = new Region(path);
        var old = Region;
        Region = region;
        old?.Dispose();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _scale = DeviceDpi / 96f;
        if (_scale <= 0.1f) _scale = 1f;
        Measure();
    }

    // ---------------------------------------------------------------- 布局

    private void Measure()
    {
        if (_txtDir == null || _fTitle == null) return;

        _rClose = L(W - 50, 14, 34, 34);
        _rNext = L(W - 32 - 168, H - 58, 168, 40);
        _rBack = L(W - 32 - 168 - 12 - 108, H - 58, 108, 40);
        _rOpen = L(W - 32 - 168, H - 58, 168, 40);
        _rLogBtn = L(W - 32 - 168 - 12 - 108, H - 58, 108, 40);

        _rPath = L(264, 176, 584, 50);
        _rBrowse = L(264 + 584 - 128, 180, 128, 42);
        _rAll = L(264, 184, 104, 30);
        _rNone = L(264 + 112, 184, 104, 30);
        _rView = L(264, 224, 584, 328);

        _stepRects.Clear();
        for (int i = 0; i < 4; i++)
            _stepRects.Add((i, L(26, 106 + i * 64, 190, 44)));

        _checkRects.Clear();
        if (_page == 1)
        {
            float y = 170;
            foreach (var id in new[] { "autostart", "desktop", "startmenu", "launch" })
            {
                _checkRects.Add((id, L(264, y, 584, 70)));
                y += 74;
            }
        }
        else if (_page == 2)
        {
            ComputeTweakLayout();
        }

        _txtDir.Visible = _page == 0;
        if (_page == 0)
        {
            _txtDir.SetBounds(
                (int)Math.Round(S(280)), (int)Math.Round(S(190)),
                (int)Math.Round(S(_rBrowse.Left / _scale - 280 - 16)), (int)Math.Round(S(24)));
        }
    }

    // 明细文字统一用 520 逻辑像素排版，测量与绘制必须共用同一个宽度，
    // 否则会出现“测出来两行、画出来三行”的截断。
    private const float DetailWidth = 520f;

    // GDI 的 WordBreak 只在空格和汉字处断行，中文顿号后面的拉丁词会被从中间劈开，
    // 这里先补一个空格，让断行落在可读的位置。
    private static string DetailText(TweakDef def) =>
        System.Text.RegularExpressions.Regex.Replace(def.Detail, @"(?<=[、，；：])(?=[A-Za-z])", " ");

    private void ComputeTweakLayout()
    {
        _checkRects.Clear();
        float y = 0;
        string? lastGroup = null;
        foreach (var def in Tweaks.All)
        {
            if (def.Group != lastGroup)
            {
                lastGroup = def.Group;
                y += 26;
            }
            float detailH = TextRenderer.MeasureText(DetailText(def), _fSmall,
                new Size((int)S(DetailWidth), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height / _scale;
            float rowH = 12 + 20 + 4 + detailH + 12;
            _checkRects.Add((def.Id, L(264, y, 584, rowH)));
            y += rowH + 8;
        }
        _scrollMax = Math.Max(0, y - (_rView.Height / _scale));
    }

    // ---------------------------------------------------------------- 绘制

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (var bg = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), Pal.Hex("#121619"), Pal.Hex("#090b0d"), 90f))
        {
            g.FillRectangle(bg, ClientRectangle);
        }

        DrawTopBar(g);
        DrawSidebar(g);
        DrawContent(g);
        DrawBottomBar(g);

        using var border = new Pen(Pal.Hex("#2a2f34"), Math.Max(1f, S(1)));
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
    }

    private void DrawTopBar(Graphics g)
    {
        if (_appIcon != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_appIcon, L(30, 17, 32, 32));
        }
        TextRenderer.DrawText(g, "UWF 系统保护控制台", _fApp, Point.Round(new PointF(S(74), S(16))), Pal.Text,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, $"安装程序 · v{Installer.Version}", _fTiny,
            Point.Round(new PointF(S(74), S(40))), Pal.TextMuted,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        bool hot = _hot == "close";
        if (hot) Draw.FillRound(g, _rClose, S(6), Pal.Alpha(Pal.Red, 46));
        using var pen = new Pen(hot ? Pal.RedLight : Pal.TextMuted, Math.Max(1.4f, S(1.4f)));
        float cx = _rClose.Left + _rClose.Width / 2f, cy = _rClose.Top + _rClose.Height / 2f;
        float d = S(5);
        g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
        g.DrawLine(pen, cx - d, cy + d, cx + d, cy - d);

        using var line = new Pen(Pal.Line, Math.Max(1f, S(1)));
        g.DrawLine(line, 0, S(66), Width, S(66));
    }

    private void DrawSidebar(Graphics g)
    {
        using var line = new Pen(Pal.Line, Math.Max(1f, S(1)));
        g.DrawLine(line, S(232), S(66), S(232), S(H - 76));

        string[] titles = { "安装位置", "组件与启动", "减少写入", "完成" };
        for (int i = 0; i < 4; i++)
        {
            var r = _stepRects[i].Rect;
            bool active = i == _page;
            bool done = i < _page;
            float cx = r.Left + S(12), cy = r.Top + r.Height / 2f;
            float radius = S(13);

            if (active)
            {
                Draw.FillCircle(g, cx, cy, radius, Pal.Blue);
            }
            else if (done)
            {
                using var p = new Pen(Pal.Green, Math.Max(1.2f, S(1.2f)));
                g.DrawEllipse(p, cx - radius, cy - radius, radius * 2, radius * 2);
            }
            else
            {
                using var p = new Pen(Pal.LineStrong, Math.Max(1.2f, S(1.2f)));
                g.DrawEllipse(p, cx - radius, cy - radius, radius * 2, radius * 2);
            }

            if (done)
            {
                using var pen = new Pen(Pal.Green, Math.Max(1.6f, S(1.6f)));
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - S(4), cy),
                    new PointF(cx - S(1), cy + S(3.4f)),
                    new PointF(cx + S(4.4f), cy - S(3.4f)),
                });
            }
            else
            {
                var numFont = Px("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
                var text = (i + 1).ToString();
                var size = TextRenderer.MeasureText(g, text, numFont, new Size(0, 0), TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, text, numFont,
                    new Point((int)Math.Round(cx - size.Width / 2f), (int)Math.Round(cy - size.Height / 2f)),
                    active ? Color.White : Pal.TextDim, TextFormatFlags.NoPadding);
                numFont.Dispose();
            }

            TextRenderer.DrawText(g, titles[i], active ? _fH2 : _fBody,
                Point.Round(new PointF(r.Left + S(36), cy - S(10))),
                active ? Pal.Text : done ? Pal.TextMuted : Pal.TextDim,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    private void DrawContent(Graphics g)
    {
        TextRenderer.DrawText(g, _page switch
        {
            0 => "安装位置",
            1 => "组件与启动方式",
            2 => "减少系统写入（可选）",
            _ => _failed ? "安装未完成" : _done ? "安装完成" : "正在安装",
        }, _fTitle, Point.Round(new PointF(S(264), S(92))), Pal.Text, TextFormatFlags.NoPadding);

        switch (_page)
        {
            case 0: DrawPagePath(g); break;
            case 1: DrawPageComponents(g); break;
            case 2: DrawPageTweaks(g); break;
            default: DrawPageInstall(g); break;
        }
    }

    private void DrawPagePath(Graphics g)
    {
        TextRenderer.DrawText(g, "控制台会安装到这里，并在桌面与开始菜单留下入口。", _fBody,
            Point.Round(new PointF(S(264), S(130))), Pal.TextMuted, TextFormatFlags.NoPadding);

        Draw.FillRound(g, _rPath, S(8), Pal.WellBg);
        Draw.StrokeRound(g, _rPath, S(8), _pathError.Length > 0 ? Pal.Red : Pal.LineStrong, Math.Max(1f, S(1)));
        DrawButton(g, _rBrowse, "浏览…", BtnKind.Normal, _hot == "browse");

        string hint = "约 49 MB · 单文件自带运行时，不需要另装 .NET";
        TextRenderer.DrawText(g, hint, _fSmall, Point.Round(new PointF(S(264), S(234))), Pal.TextDim,
            TextFormatFlags.NoPadding);

        if (_pathError.Length > 0)
        {
            TextRenderer.DrawText(g, _pathError, _fSmall, Point.Round(new PointF(S(264), S(254))), Pal.RedLight,
                TextFormatFlags.NoPadding);
        }

        var card = L(264, 276, 584, 148);
        Draw.FillRound(g, card, S(10), Pal.CardBg);
        Draw.StrokeRound(g, card, S(10), Pal.Line, Math.Max(1f, S(1)));

        TextRenderer.DrawText(g, "安装内容", _fH2, Point.Round(new PointF(S(284), S(290))), Pal.TextSoft,
            TextFormatFlags.NoPadding);
        string[] items =
        {
            "托盘控制台 UwfConsole.exe（管理员权限运行，单文件）",
            $"卸载程序 Uninstall.ps1 与设置备份 setup-state.json",
            "使用说明（Markdown）",
            "自动启用 UWF 系统组件（若系统尚未启用）",
        };
        float y = 322;
        foreach (var item in items)
        {
            Draw.FillCircle(g, S(290), S(y + 7), S(2), Pal.Blue);
            TextRenderer.DrawText(g, item, _fSmall, Point.Round(new PointF(S(302), S(y))), Pal.SubText,
                TextFormatFlags.NoPadding);
            y += 26;
        }

        if (_uwfWarning != null)
        {
            var warn = L(264, 440, 584, 104);
            Draw.FillRound(g, warn, S(10), Pal.Alpha(Pal.Amber, 20));
            Draw.StrokeRound(g, warn, S(10), Pal.Alpha(Pal.Amber, 120), Math.Max(1f, S(1)));
            using var bar = new SolidBrush(Pal.Amber);
            g.FillRectangle(bar, S(264), S(448), S(3), S(88));

            TextRenderer.DrawText(g, "先关掉 UWF 再安装", _fH2, Point.Round(new PointF(S(284), S(450))), Pal.AmberLight,
                TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g,
                "检测到当前会话已开启写保护：安装进去的文件和系统优化会在重启后被丢弃。\n建议先在控制台关闭保护并重启，或先安装、重启一次后再开启保护。",
                _fSmall, new Rectangle((int)S(284), (int)S(472), (int)S(544), (int)S(64)),
                Pal.SubText, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        }

        if (_installedVersion.Length > 0)
        {
            TextRenderer.DrawText(g, $"检测到已安装 v{_installedVersion}，继续安装将覆盖程序文件，并保留原有的优化还原记录。",
                _fSmall, Point.Round(new PointF(S(264), S(558))), Pal.TextDim, TextFormatFlags.NoPadding);
        }
    }

    private void DrawPageComponents(Graphics g)
    {
        TextRenderer.DrawText(g, "选择要创建的入口；安装后都可以在控制台里改。", _fBody,
            Point.Round(new PointF(S(264), S(130))), Pal.TextMuted, TextFormatFlags.NoPadding);

        string[] ids = { "autostart", "desktop", "startmenu", "launch" };
        string[] titles = { "开机自启（推荐）", "桌面快捷方式", "开始菜单快捷方式", "安装完成后立即启动" };
        string[] details =
        {
            "登录 Windows 后在托盘启动，不弹 UAC。用计划任务实现，可在设置或托盘右键里随时关闭。",
            "在公共桌面创建“UWF 系统保护控制台”。",
            "在开始菜单创建入口；卸载统一在“设置 → 应用 → 已安装的应用”里。",
            "安装结束时自动打开控制台面板，方便马上开启保护。",
        };
        bool[] values = { _opt.Autostart, _opt.DesktopShortcut, _opt.StartMenuShortcut, _opt.LaunchAfter };

        for (int i = 0; i < 4; i++)
        {
            var row = _checkRects[i].Rect;
            bool hot = _hot == "check:" + ids[i];
            if (hot) Draw.FillRound(g, row, S(8), Pal.Alpha(Pal.Blue, 12));

            DrawCheckbox(g, S(264), row.Top + S(7), values[i], hot);
            TextRenderer.DrawText(g, titles[i], _fH2, Point.Round(new PointF(S(296), row.Top + S(2))), Pal.Text,
                TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, details[i], _fSmall,
                new Rectangle((int)S(296), (int)(row.Top + S(28)), (int)S(536), (int)S(42)),
                Pal.TextMuted, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);

            if (i < 3)
            {
                using var line = new Pen(Pal.Line, Math.Max(1f, S(1)));
                g.DrawLine(line, S(264), row.Bottom + S(2), S(848), row.Bottom + S(2));
            }
        }

        var note = L(264, 480, 584, 88);
        Draw.FillRound(g, note, S(10), Pal.Alpha(Pal.Blue, 14));
        TextRenderer.DrawText(g, "关于权限", _fH2, Point.Round(new PointF(S(284), S(494))), Pal.BlueLight,
            TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g,
            "安装器与控制台都以管理员身份运行：UWF 的开关、排除项、覆盖层设置都需要管理员。\n开机自启用计划任务以最高权限启动，所以开机时不会再弹 UAC。",
            _fSmall, new Rectangle((int)S(284), (int)S(516), (int)S(544), (int)S(44)),
            Pal.SubText, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
    }

    private void DrawPageTweaks(Graphics g)
    {
        TextRenderer.DrawText(g, "关闭诊断/日志类后台服务、收紧日志上限，减少 C 盘写入与覆盖层消耗。", _fBody,
            Point.Round(new PointF(S(264), S(128))), Pal.TextMuted, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "卸载时会按安装时记录的原始值逐项恢复，不依赖系统还原点。", _fSmall,
            Point.Round(new PointF(S(264), S(152))), Pal.TextDim, TextFormatFlags.NoPadding);

        DrawButton(g, _rAll, "全选推荐", BtnKind.Ghost, _hot == "all");
        DrawButton(g, _rNone, "全部取消", BtnKind.Ghost, _hot == "none");
        string count = $"已选 {_selected.Count} / {Tweaks.All.Count} 项";
        var size = TextRenderer.MeasureText(g, count, _fSmall, new Size(0, 0), TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, count, _fSmall, Point.Round(new PointF(S(848) - size.Width, S(192))), Pal.TextMuted,
            TextFormatFlags.NoPadding);

        _rView = L(264, 224, 584, 328);

        // 列表画进与视图等大的位图：GDI 文字会重置 Graphics 裁剪区，
        // 用位图边界做裁剪最稳，也不会在边缘露出半行像素。
        int vw = Math.Max(1, (int)Math.Round(_rView.Width));
        int vh = Math.Max(1, (int)Math.Round(_rView.Height));
        using (var bmp = new Bitmap(vw, vh))
        {
            using (var lg = Graphics.FromImage(bmp))
            {
                lg.SmoothingMode = SmoothingMode.AntiAlias;
                lg.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                using (var bg = new LinearGradientBrush(
                           new RectangleF(-_rView.X, -_rView.Y, Width, Height), Pal.Hex("#121619"), Pal.Hex("#090b0d"), 90f))
                {
                    lg.FillRectangle(bg, 0, 0, vw, vh);
                }
                // TextRenderer 走 GDI，不认 Graphics 的平移变换，所以这里全部用位图内的相对坐标。
                float contentRight = S(584) - (_scrollMax > 0.5f ? S(16) : 0);
                float offset = -S(_scroll);
                string? lastGroup = null;
                foreach (var def in Tweaks.All)
                {
                    if (def.Group != lastGroup)
                    {
                        lastGroup = def.Group;
                        offset += S(26);
                        TextRenderer.DrawText(lg, def.Group == "推荐" ? "推荐 · 安全，随时可撤销" : "按需 · 可能影响使用体验",
                            _fTiny, Point.Round(new PointF(0, offset - S(20))),
                            def.Group == "推荐" ? Pal.TextMuted : Pal.Amber, TextFormatFlags.NoPadding);
                    }

                    var row = _checkRects.FirstOrDefault(r => r.Id == def.Id).Rect;
                    float top = offset;
                    offset += row.Height + S(8);
                    if (top + row.Height < 0 || top > vh + S(2)) continue;

                    bool hot = _hot == "check:" + def.Id;
                    if (hot)
                        Draw.FillRound(lg, new RectangleF(0, top, contentRight, row.Height), S(8),
                            Pal.Alpha(Pal.Blue, 10));

                    DrawCheckbox(lg, S(4), top + S(6), _selected.Contains(def.Id), hot);
                    TextRenderer.DrawText(lg, def.Title, _fH2, Point.Round(new PointF(S(34), top + S(2))), Pal.Text,
                        TextFormatFlags.NoPadding);

                    var tagSize = TextRenderer.MeasureText(lg, def.Tag, _fTiny, new Size(0, 0), TextFormatFlags.NoPadding);
                    TextRenderer.DrawText(lg, def.Tag, _fTiny,
                        Point.Round(new PointF(contentRight - tagSize.Width - S(4), top + S(6))), Pal.TextDim,
                        TextFormatFlags.NoPadding);

                    TextRenderer.DrawText(lg, DetailText(def), _fSmall,
                        new Rectangle((int)S(34), (int)(top + S(26)), (int)S(DetailWidth),
                            (int)(row.Height - S(30))),
                        Pal.TextMuted, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                }
            }
            g.DrawImage(bmp, _rView.X, _rView.Y);
        }

        if (_scrollMax > 0.5f)
        {
            float trackTop = _rView.Top + S(2);
            float trackH = _rView.Height - S(4);
            float viewLogical = _rView.Height / _scale;
            float thumbH = Math.Max(S(36), trackH * (viewLogical / (_scrollMax + viewLogical)));
            float t = _scroll / _scrollMax;
            float thumbTop = trackTop + (trackH - thumbH) * Math.Clamp(t, 0f, 1f);
            Draw.FillRound(g, new RectangleF(S(838), trackTop, S(3), trackH), S(1.5f), Pal.Line);
            Draw.FillRound(g, new RectangleF(S(838), thumbTop, S(3), thumbH), S(1.5f), Pal.LineStrong);
        }

        TextRenderer.DrawText(g, "不会关闭 Windows 事件日志服务本身，也不会动 Defender——这两项会直接影响排障与安全。",
            _fTiny, Point.Round(new PointF(S(264), S(562))), Pal.TextDim, TextFormatFlags.NoPadding);
    }

    private void DrawPageInstall(Graphics g)
    {
        if (!_done && !_failed)
        {
            var bar = L(264, 150, 584, 8);
            Draw.FillRound(g, bar, S(4), Pal.Hex("#1b1f23"));
            float pct = Math.Clamp(_progress / 100f, 0f, 1f);
            if (pct > 0.01f)
            {
                Draw.FillRoundGradient(g, new RectangleF(bar.X, bar.Y, bar.Width * pct, bar.Height), S(4),
                    Pal.Blue, Pal.BlueLight, 0f);
            }
            TextRenderer.DrawText(g, $"{_progress}%", _fSmall,
                Point.Round(new PointF(S(848) - TextRenderer.MeasureText(g, "100%", _fSmall).Width, S(166))),
                Pal.TextMuted, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, _status, _fBody, Point.Round(new PointF(S(264), S(176))), Pal.TextSoft,
                TextFormatFlags.NoPadding);

            var box = L(264, 210, 584, 340);
            Draw.FillRound(g, box, S(10), Pal.Hex("#0b0d0f"));
            Draw.StrokeRound(g, box, S(10), Pal.Line, Math.Max(1f, S(1)));

            int start = Math.Max(0, _log.Count - 18);
            float y = 224;
            for (int i = start; i < _log.Count; i++)
            {
                var color = _log[i].TrimStart().StartsWith("✘", StringComparison.Ordinal) ? Pal.RedLight : Pal.TextMuted;
                TextRenderer.DrawText(g, _log[i], _fMono,
                    new Rectangle((int)S(278), (int)S(y), (int)S(556), (int)S(16)), color,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                y += 17;
            }
            return;
        }

        if (_done)
        {
            Draw.FillCircle(g, S(298), S(196), S(24), Pal.Alpha(Pal.Green, 26));
            using (var pen = new Pen(Pal.Green, Math.Max(2f, S(2f))))
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(S(288), S(196)),
                    new PointF(S(295), S(203)),
                    new PointF(S(309), S(187)),
                });
            }
            TextRenderer.DrawText(g, "已安装到本机", _fTitle, Point.Round(new PointF(S(336), S(174))), Pal.Text,
                TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, "桌面与开始菜单的入口已经就绪，托盘会在下次登录时自动启动。", _fBody,
                Point.Round(new PointF(S(336), S(208))), Pal.TextMuted, TextFormatFlags.NoPadding);

            var card = L(264, 262, 584, 214);
            Draw.FillRound(g, card, S(10), Pal.CardBg);
            Draw.StrokeRound(g, card, S(10), Pal.Line, Math.Max(1f, S(1)));

            var feature = Installer.LastFeatureOutcome;
            string featureText = feature switch
            {
                Installer.UwfFeatureOutcome.AlreadyEnabled => "系统已启用",
                Installer.UwfFeatureOutcome.EnabledNeedsRestart => "已自动启用，需重启后生效",
                Installer.UwfFeatureOutcome.Unavailable => "当前系统不含此组件，安装继续",
                Installer.UwfFeatureOutcome.Failed => "自动启用失败，详见安装日志",
                _ => "安装时自动启用",
            };
            string nextText = feature switch
            {
                Installer.UwfFeatureOutcome.EnabledNeedsRestart => "先重启 Windows，再打开控制台开启保护",
                Installer.UwfFeatureOutcome.Failed => "可手动用 dism 启用组件，详见安装日志",
                Installer.UwfFeatureOutcome.Unavailable => "当前 Windows 版本可能不支持 UWF",
                _ => "双击托盘图标打开面板，开启保护后记得重启才生效",
            };

            string autostartText = !_opt.Autostart
                ? "未创建，可在控制台里开启"
                : Installer.LastAutostartOk
                    ? "已创建计划任务「UWF Console Autostart」"
                    : "创建失败，可在控制台设置里手动开启";
            var lines = new List<(string, string)>
            {
                ("安装位置", _opt.TargetDir),
                ("UWF 组件", featureText),
                ("开机自启", autostartText),
                ("减少写入", _selected.Count == 0 ? "未启用任何优化" : $"已应用 {_selected.Count} 项，卸载时自动还原"),
                ("下一步", nextText),
            };
            float y = 280;
            foreach (var (k, v) in lines)
            {
                TextRenderer.DrawText(g, k, _fSmall, Point.Round(new PointF(S(284), S(y))), Pal.TextDim,
                    TextFormatFlags.NoPadding);
                var valueColor = Pal.TextSoft;
                if (k == "UWF 组件")
                {
                    if (feature is Installer.UwfFeatureOutcome.Failed or Installer.UwfFeatureOutcome.Unavailable)
                        valueColor = Pal.RedLight;
                    else if (feature == Installer.UwfFeatureOutcome.EnabledNeedsRestart)
                        valueColor = Pal.AmberLight;
                }
                else if (k == "开机自启" && _opt.Autostart && !Installer.LastAutostartOk)
                {
                    valueColor = Pal.RedLight;
                }
                TextRenderer.DrawText(g, v, _fSmall,
                    new Rectangle((int)S(364), (int)S(y), (int)S(464), (int)S(20)), valueColor,
                    TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
                y += 36;
            }
            return;
        }

        Draw.FillCircle(g, S(298), S(196), S(24), Pal.Alpha(Pal.Red, 26));
        using (var pen = new Pen(Pal.Red, Math.Max(2f, S(2f))))
        {
            g.DrawLine(pen, S(290), S(188), S(306), S(204));
            g.DrawLine(pen, S(306), S(188), S(290), S(204));
        }
        TextRenderer.DrawText(g, "安装没有完成", _fTitle, Point.Round(new PointF(S(336), S(174))), Pal.RedLight,
            TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, string.IsNullOrEmpty(_error) ? "未知错误，请查看安装日志。" : _error, _fBody,
            new Rectangle((int)S(264), (int)S(228), (int)S(584), (int)S(120)), Pal.SubText,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "安装日志：%ProgramData%\\UwfConsole\\setup.log", _fSmall,
            Point.Round(new PointF(S(264), S(372))), Pal.TextDim, TextFormatFlags.NoPadding);
        DrawButton(g, _rLogBtn, "打开日志", BtnKind.Normal, _hot == "log");
    }

    private void DrawCheckbox(Graphics g, float x, float y, bool value, bool hot)
    {
        var box = new RectangleF(x, y, S(17), S(17));
        if (value)
        {
            Draw.FillRoundGradient(g, box, S(4), Pal.Blue, Pal.BlueLight, 45f);
            using var pen = new Pen(Color.White, Math.Max(1.6f, S(1.6f)));
            g.DrawLines(pen, new[]
            {
                new PointF(x + S(4), y + S(8.5f)),
                new PointF(x + S(7.2f), y + S(11.8f)),
                new PointF(x + S(13), y + S(5.2f)),
            });
        }
        else
        {
            Draw.FillRound(g, box, S(4), Pal.WellBg);
            Draw.StrokeRound(g, box, S(4), hot ? Pal.Blue : Pal.LineStrong, Math.Max(1f, S(1)));
        }
    }

    private enum BtnKind { Primary, Normal, Ghost }

    private void DrawButton(Graphics g, RectangleF r, string text, BtnKind kind, bool hot)
    {
        switch (kind)
        {
            case BtnKind.Primary:
                Draw.FillRoundGradient(g, r, S(8), hot ? Pal.Hex("#4b9ae2") : Pal.Blue,
                    hot ? Pal.Blue : Pal.Hex("#3373b0"), 90f);
                Draw.StrokeRound(g, r, S(8), Pal.Alpha(Pal.BlueLight, hot ? 140 : 70), Math.Max(1f, S(1)));
                break;
            case BtnKind.Normal:
                Draw.FillRound(g, r, S(8), hot ? Pal.Hex("#2a3036") : Pal.Hex("#202428"));
                Draw.StrokeRound(g, r, S(8), hot ? Pal.LineStrong : Pal.Line, Math.Max(1f, S(1)));
                break;
            default:
                Draw.FillRound(g, r, S(8), hot ? Pal.Alpha(Pal.Blue, 22) : Pal.Hex("#171b1e"));
                Draw.StrokeRound(g, r, S(8), hot ? Pal.Alpha(Pal.Blue, 90) : Pal.Line, Math.Max(1f, S(1)));
                break;
        }

        var font = kind == BtnKind.Primary ? _fBtn : _fBody;
        var color = kind == BtnKind.Primary ? Color.White : Pal.TextSoft;
        var size = TextRenderer.MeasureText(g, text, font, new Size(0, 0), TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, text, font,
            new Point((int)Math.Round(r.Left + (r.Width - size.Width) / 2f), (int)Math.Round(r.Top + (r.Height - size.Height) / 2f)),
            color, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }

    private void DrawBottomBar(Graphics g)
    {
        using var line = new Pen(Pal.Line, Math.Max(1f, S(1)));
        g.DrawLine(line, 0, S(H - 76), Width, S(H - 76));

        if (_page < 3)
        {
            TextRenderer.DrawText(g, "所有操作都需要管理员权限", _fTiny,
                Point.Round(new PointF(S(264), S(H - 44))), Pal.TextDim, TextFormatFlags.NoPadding);
            DrawButton(g, _rNext, _page == 2 ? "开始安装" : "下一步", BtnKind.Primary, _hot == "next");
            if (_page > 0) DrawButton(g, _rBack, "上一步", BtnKind.Normal, _hot == "back");
            return;
        }

        if (_busy)
        {
            TextRenderer.DrawText(g, "安装过程中请不要关闭窗口", _fTiny,
                Point.Round(new PointF(S(264), S(H - 44))), Pal.TextDim, TextFormatFlags.NoPadding);
            return;
        }

        if (_done)
        {
            DrawButton(g, _rOpen, "打开控制台", BtnKind.Primary, _hot == "open");
            DrawButton(g, _rBack, "关闭", BtnKind.Normal, _hot == "back");
            return;
        }

        DrawButton(g, _rBack, "关闭", BtnKind.Normal, _hot == "back");
    }

    // ---------------------------------------------------------------- 交互

    // 鼠标坐标与所有布局矩形同属“设备像素”空间（本窗体 AutoScaleMode=None，
    // ClientSize/L 均按 _scale 放大），因此这里绝不能再除以 _scale，否则命中区
    // 会缩到左上角 1/4，表现为“窗口能看、点不动”。
    private bool In(PointF p, RectangleF r) => r.Contains(p);

    private string? HitTest(PointF p)
    {
        if (In(p, _rClose)) return "close";
        if (_page == 0)
        {
            if (In(p, _rBrowse)) return "browse";
            if (In(p, _rPath)) return "path";
        }
        if (_page == 1)
        {
            foreach (var (id, rect) in _checkRects)
                if (In(p, rect)) return "check:" + id;
        }
        if (_page == 2)
        {
            if (In(p, _rAll)) return "all";
            if (In(p, _rNone)) return "none";
            if (In(p, _rView))
            {
                foreach (var (id, rect) in _checkRects)
                {
                    // 列表是画在“视图内部”的位图里（0 起点），所以命中时要补上
                    // _rView.Top 这个偏移，否则整体错位 224 逻辑像素，点谁都不应。
                    var shifted = new RectangleF(rect.X, _rView.Top + rect.Y - S(_scroll),
                        rect.Width, rect.Height);
                    if (In(p, shifted)) return "check:" + id;
                }
            }
        }
        if (_page < 3)
        {
            if (In(p, _rNext)) return "next";
            if (_page > 0 && In(p, _rBack)) return "back";
        }
        else if (!_busy)
        {
            if (_done)
            {
                if (In(p, _rOpen)) return "open";
                if (In(p, _rBack)) return "back";
            }
            else if (In(p, _rLogBtn)) return "log";
        }
        foreach (var (index, rect) in _stepRects)
            if (index < _page && _page < 3 && In(p, rect)) return "step:" + index;
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = (PointF)e.Location;
        var hot = HitTest(p);
        if (hot != _hot)
        {
            _hot = hot;
            Cursor = hot == null ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hot != null)
        {
            _hot = null;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var p = (PointF)e.Location;
        var id = HitTest(p);

        // 右上角关闭按钮在标题栏拖拽区内，必须先判控件，否则会被当成“拖动窗口”
        // 而永远关不掉（表现为点 X 没反应、只是窗口跟着鼠标跑）。
        if (id == "close") { Close(); return; }

        if (id == null)
        {
            if (In(p, new RectangleF(0, 0, S(W), S(66))))
            {
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, IntPtr.Zero);
            }
            return;
        }

        if (_busy) return;

        switch (id)
        {
            case "browse": BrowseFolder(); break;
            case "path": _txtDir.Focus(); _txtDir.SelectionStart = _txtDir.TextLength; break;
            case "next": GoNext(); break;
            case "back":
                if (_page == 3) { Close(); break; }
                _page--;
                if (_page < 0) _page = 0;
                Measure();
                Invalidate();
                break;
            case "open": OpenConsole(); break;
            case "log": OpenLog(); break;
            case "all":
                foreach (var def in Tweaks.All) if (def.DefaultOn) _selected.Add(def.Id);
                Invalidate();
                break;
            case "none":
                _selected.Clear();
                Invalidate();
                break;
            default:
                if (id.StartsWith("check:", StringComparison.Ordinal))
                {
                    var key = id[6..];
                    if (_page == 1) ToggleComponent(key);
                    else if (!_selected.Remove(key)) _selected.Add(key);
                    Invalidate();
                }
                else if (id.StartsWith("step:", StringComparison.Ordinal))
                {
                    _page = int.Parse(id[5..]);
                    Measure();
                    Invalidate();
                }
                break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_page != 2) return;
        _scroll -= e.Delta / 120f * 58f;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _scrollMax));
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape && !_busy) Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy && e.CloseReason != CloseReason.WindowsShutDown)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }

    private void ToggleComponent(string key)
    {
        switch (key)
        {
            case "autostart": _opt.Autostart = !_opt.Autostart; break;
            case "desktop": _opt.DesktopShortcut = !_opt.DesktopShortcut; break;
            case "startmenu": _opt.StartMenuShortcut = !_opt.StartMenuShortcut; break;
            case "launch": _opt.LaunchAfter = !_opt.LaunchAfter; break;
        }
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择安装位置",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_txtDir.Text) ? _txtDir.Text : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            ShowNewFolderButton = true,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _txtDir.Text = Path.Combine(dialog.SelectedPath, "UwfConsole");
            _pathError = "";
            Invalidate();
        }
    }

    private void GoNext()
    {
        if (_page == 0)
        {
            if (!Installer.TryNormalizeTargetDir(_txtDir.Text, out var dir, out var pathError))
            {
                _pathError = pathError;
                Invalidate();
                return;
            }
            _opt.TargetDir = dir;
            _pathError = "";
            _page = 1;
            Measure();
            Invalidate();
            return;
        }

        if (_page == 1)
        {
            _page = 2;
            _scroll = 0;
            Measure();
            Invalidate();
            return;
        }

        if (_page == 2)
        {
            _opt.TweakIds = Tweaks.All.Where(t => _selected.Contains(t.Id)).Select(t => t.Id).ToList();
            _ = StartInstallAsync();
        }
    }

    private async Task StartInstallAsync()
    {
        _page = 3;
        _busy = true;
        _done = false;
        _failed = false;
        _progress = 0;
        _status = "准备安装…";
        _log.Clear();
        Measure();
        Invalidate();

        var progress = new Progress<(int Pct, string Text)>(p =>
        {
            _progress = p.Pct;
            _status = p.Text;
            _log.Add($"[{p.Pct,3}%] {p.Text}");
            Invalidate();
        });
        var log = new Progress<string>(line =>
        {
            if (line.Trim().Length == 0) return;
            _log.Add("       " + line);
            Invalidate();
        });
        IProgress<(int Pct, string Text)> progressSink = progress;
        IProgress<string> logSink = log;

        string error = "";
        bool ok = await Task.Run(() =>
            Installer.Install(_opt, (pct, text) => progressSink.Report((pct, text)), out error,
                line => logSink.Report(line)));

        _busy = false;
        _done = ok;
        _failed = !ok;
        _error = error;
        if (ok) _progress = 100;
        _log.Add(ok ? "✔ 安装完成" : "✘ 安装失败：" + error);
        Measure();
        Invalidate();
    }

    private void OpenConsole()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(_opt.TargetDir, Installer.ExeName)) { UseShellExecute = true });
        }
        catch { }
    }

    private void OpenLog()
    {
        try
        {
            if (!File.Exists(Installer.LogPath))
                File.AppendAllText(Installer.LogPath, "");
            Process.Start(new ProcessStartInfo(Installer.LogPath) { UseShellExecute = true });
        }
        catch { }
    }

    // ---------------------------------------------------------------- 自动截图（开发用）

    internal async Task RunUiTestAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(1000);

        // 坐标空间自检：绘制矩形与鼠标命中测试必须处在同一空间（设备像素）。
        // 这里用矩形中心直接喂给 HitTest，能抓住“能看不能点”这类缩放错位 bug。
        var probe = new System.Text.StringBuilder();
        void Probe(string label, RectangleF r, string expected)
        {
            var pt = new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            var got = HitTest(pt);
            probe.AppendLine($"hit:{label} at=({pt.X:0},{pt.Y:0}) expect={expected} got={got ?? "null"} " +
                             $"{(got == expected ? "OK" : "FAIL")}");
        }
        Probe("next", _rNext, "next");
        Probe("close", _rClose, "close");
        Probe("path", _rPath, "path");
        Probe("browse", _rBrowse, "browse");

        // 真点击通路测试：把鼠标消息按客户区坐标投进本窗口，走的就是用户点下去
        // 时完全相同的 WndProc → e.Location → HitTest 链路（截图式测试覆盖不到）。
        int pageBefore = _page;
        InjectClick(Point.Round(new PointF(_rNext.X + _rNext.Width / 2f, _rNext.Y + _rNext.Height / 2f)));
        await Task.Delay(200);
        probe.AppendLine($"click:next page={pageBefore}->{_page} {(_page == pageBefore + 1 ? "OK" : "FAIL")}");
        _page = pageBefore;
        Measure();
        Invalidate();
        await Task.Delay(200);

        File.WriteAllText(Path.Combine(dir, "hitcheck.txt"), probe.ToString());

        CaptureTo(dir, "01-安装位置");

        _page = 1;
        Measure();
        Invalidate();
        await Task.Delay(400);
        CaptureTo(dir, "02-组件与启动");

        _page = 2;
        Measure();
        Invalidate();
        await Task.Delay(400);
        CaptureTo(dir, "03-减少写入");

        // 第三页逐行真点击：位置在可视区内的每一行都必须能切换勾选状态。
        // 分“顶部/滚到底”两轮，把首屏和折叠在下面的行都覆盖到。
        int okRows = 0, badRows = 0;
        void SweepRows()
        {
            foreach (var (id, rect) in _checkRects)
            {
                float vy = _rView.Top + rect.Y - S(_scroll) + rect.Height / 2f;
                if (vy <= _rView.Top + 2 || vy >= _rView.Bottom - 2) continue;
                bool before = _selected.Contains(id);
                InjectClick(Point.Round(new PointF(rect.X + rect.Width / 2f, vy)));
                System.Threading.Thread.Sleep(60);
                if (_selected.Contains(id) != before) okRows++; else badRows++;
            }
        }
        _scroll = 0;
        Invalidate();
        await Task.Delay(150);
        SweepRows();
        _scroll = _scrollMax;
        Invalidate();
        await Task.Delay(150);
        SweepRows();
        probe.AppendLine($"click:page3rows toggled={okRows} missed={badRows} " +
                         $"{(badRows == 0 && okRows > 0 ? "OK" : "FAIL")}");
        // 还原默认勾选，保持后续截图与默认一致
        _selected.Clear();
        foreach (var d in Tweaks.All) if (d.DefaultOn) _selected.Add(d.Id);

        _scroll = _scrollMax;
        Invalidate();
        await Task.Delay(350);
        CaptureTo(dir, "04-减少写入-底部");

        // ===== 其余控件同样走真点击 =====
        Point C(RectangleF r) => Point.Round(new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f));

        Probe("all", _rAll, "all");
        Probe("none", _rNone, "none");
        Probe("back", _rBack, "back");

        InjectClick(C(_rNone));
        await Task.Delay(120);
        probe.AppendLine($"click:none selected={_selected.Count} {(_selected.Count == 0 ? "OK" : "FAIL")}");
        InjectClick(C(_rAll));
        await Task.Delay(120);
        probe.AppendLine($"click:all selected={_selected.Count} {(_selected.Count > 0 ? "OK" : "FAIL")}");
        _selected.Clear();
        foreach (var d in Tweaks.All) if (d.DefaultOn) _selected.Add(d.Id);

        // 上一步
        InjectClick(C(_rBack));
        await Task.Delay(150);
        probe.AppendLine($"click:back page=2->{_page} {(_page == 1 ? "OK" : "FAIL")}");

        // 第二页四个组件行（逐个点，四个都得翻）
        bool f0 = _opt.Autostart, f1 = _opt.DesktopShortcut, f2 = _opt.StartMenuShortcut, f3 = _opt.LaunchAfter;
        for (int i = 0; i < _checkRects.Count && i < 4; i++)
            InjectClick(C(_checkRects[i].Rect));
        await Task.Delay(200);
        int flipped = (f0 != _opt.Autostart ? 1 : 0) + (f1 != _opt.DesktopShortcut ? 1 : 0) +
                      (f2 != _opt.StartMenuShortcut ? 1 : 0) + (f3 != _opt.LaunchAfter ? 1 : 0);
        probe.AppendLine($"click:page1rows flipped={flipped}/4 {(flipped == 4 ? "OK" : "FAIL")}");
        _opt.Autostart = true; _opt.DesktopShortcut = true; _opt.StartMenuShortcut = true; _opt.LaunchAfter = false;

        // 左侧步骤跳转
        _page = 1; Measure(); Invalidate(); await Task.Delay(120);
        InjectClick(C(_stepRects[0].Rect));
        await Task.Delay(120);
        probe.AppendLine($"click:step0 page=1->{_page} {(_page == 0 ? "OK" : "FAIL")}");
        _page = 2; Measure(); Invalidate(); await Task.Delay(120);
        InjectClick(C(_stepRects[1].Rect));
        await Task.Delay(120);
        probe.AppendLine($"click:step1 page=2->{_page} {(_page == 1 ? "OK" : "FAIL")}");

        // 滚轮（用真实鼠标输入：先把光标放到列表上、窗口置前，再滚一格）
        _page = 2; Measure(); _scroll = 0; Invalidate(); await Task.Delay(150);
        SetForegroundWindow(Handle);
        var listPt = PointToScreen(C(_rView));
        SetCursorPos(listPt.X, listPt.Y);
        await Task.Delay(120);
        mouse_event(0x0800, 0, 0, unchecked((uint)-120), IntPtr.Zero);   // MOUSEEVENTF_WHEEL，向下滚
        await Task.Delay(250);
        probe.AppendLine($"wheel scroll={_scroll:0} {(_scroll > 0.5f ? "OK" : "FAIL")}");
        _scroll = 0;
        Invalidate();

        _page = 3;
        _done = true;
        _failed = false;
        _progress = 100;
        _opt.TargetDir = @"C:\Program Files\UwfConsole";
        Installer.LastFeatureOutcome = Installer.UwfFeatureOutcome.EnabledNeedsRestart; // 模拟全新机器刚启用组件的完成页
        Installer.LastAutostartOk = true; // 模拟自启任务创建成功
        Measure();
        Invalidate();
        await Task.Delay(400);
        CaptureTo(dir, "05-安装完成");

        // 完成页两个按钮：只做命中校验（点下去会真的拉起程序/资源管理器）
        Probe("open", _rOpen, "open");
        // 失败态才有“打开日志”，这里改成把状态临时切成失败再校验
        _done = false; _failed = true; Measure(); Invalidate(); await Task.Delay(120);
        Probe("log(失败态)", _rLogBtn, "log");
        _done = true; _failed = false; Measure(); Invalidate(); await Task.Delay(120);

        // 最后一步：真点右上角关闭按钮，验证它不会被标题栏拖拽逻辑吃掉
        var path = Path.Combine(dir, "hitcheck.txt");
        bool armed = true;
        FormClosing += (_, _) =>
        {
            if (!armed) return;
            armed = false;
            try { File.AppendAllText(path, "click:close result=OK（窗口真的关了）" + Environment.NewLine); } catch { }
        };
        probe.AppendLine("click:close injected");
        File.WriteAllText(path, probe.ToString());
        InjectClick(Point.Round(new PointF(_rClose.X + _rClose.Width / 2f, _rClose.Y + _rClose.Height / 2f)));
        await Task.Delay(500);
        if (!IsDisposed)
        {
            armed = false;
            try { File.AppendAllText(path, "click:close result=FAIL（窗口还开着）" + Environment.NewLine); } catch { }
            Close();
        }
    }

    private void CaptureTo(string dir, string name)
    {
        using var bmp = new Bitmap(Width, Height);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        bmp.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
        try
        {
            File.AppendAllText(Path.Combine(dir, "uitest_info.txt"),
                $"dpi={DeviceDpi} scale={_scale:0.##} bounds={Bounds} client={ClientSize} " +
                $"screen={Screen.PrimaryScreen?.Bounds} bmp={bmp.Width}x{bmp.Height}{Environment.NewLine}");
        }
        catch { }
    }
}