using System.Drawing.Drawing2D;
using System.Drawing.Text;
using UwfConsole.Services;
using UwfConsole.UI;

namespace UwfConsole;

internal sealed partial class MainForm
{
    // ===================================================================== 背景与通用装饰

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.None;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var full = new RectangleF(0, 0, Width, Height);
        DrawPanelBackground(g, full);
        DrawScrews(g);

        if (_view == ViewMode.Main) DrawMain(g);
        else DrawSettings(g);

        if (_dialog != null) DrawDialog(g, _dialog);
    }

    private void DrawPanelBackground(Graphics g, RectangleF rect)
    {
        using (var path = Draw.RoundRect(rect, S(16)))
        {
            var blend = new ColorBlend
            {
                Colors = new[] { Pal.PanelTop, Pal.Hex("#14171a"), Pal.PanelBottom },
                Positions = new[] { 0f, 0.55f, 1f },
            };
            using var b = new LinearGradientBrush(rect, Pal.PanelTop, Pal.PanelBottom, 68f) { InterpolationColors = blend };
            g.FillPath(b, path);

            // 细密竖向拉丝纹理
            var state = g.Save();
            g.SetClip(path);
            using (var pen = new Pen(Color.FromArgb(6, 255, 255, 255), Math.Max(1f, S(1f))))
            {
                float step = S(3f);
                for (float x = rect.X; x < rect.Right; x += step)
                {
                    g.DrawLine(pen, x, rect.Y, x, rect.Bottom);
                }
            }
            g.Restore(state);
        }

        // 外边框 + 顶部内高光
        var borderRect = new RectangleF(S(0.75f), S(0.75f), Width - S(1.5f), Height - S(1.5f));
        Draw.StrokeRound(g, borderRect, S(16), Pal.PanelBorder, S(1.2f));
        Draw.StrokeRound(g, new RectangleF(S(1.8f), S(1.8f), Width - S(3.6f), Height - S(3.6f)), S(15), Color.FromArgb(16, 255, 255, 255), S(1f));
    }

    private void DrawScrews(Graphics g)
    {
        const float off = 20.5f;
        float cxL = S(off), cxR = S(PanelW - off);
        float cyT = S(off), cyB = S(_panelLogicalH - off);
        float r = S(6.5f);
        DrawScrew(g, cxL, cyT, r);
        DrawScrew(g, cxR, cyT, r);
        DrawScrew(g, cxL, cyB, r);
        DrawScrew(g, cxR, cyB, r);
    }

    private void DrawScrew(Graphics g, float cx, float cy, float r)
    {
        var rect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(rect);
            using var pg = new PathGradientBrush(path)
            {
                CenterPoint = new PointF(cx - r * 0.30f, cy - r * 0.36f),
                CenterColor = Pal.Hex("#72787e"),
                SurroundColors = new[] { Pal.Hex("#24282c") },
            };
            g.FillPath(pg, path);
        }
        // 一字槽
        var state = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(38f);
        using (var pen = new Pen(Color.FromArgb(175, 0, 0, 0), Math.Max(1.2f, S(1.5f))) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(pen, -r * 0.68f, 0, r * 0.68f, 0);
        }
        g.Restore(state);

        using var ring = new Pen(Color.FromArgb(70, 0, 0, 0), Math.Max(1f, S(0.8f)));
        g.DrawEllipse(ring, rect);
    }

    private void DrawGearButton(Graphics g)
    {
        var r = _gearRect;
        bool hover = _hover == "gear";
        Draw.FillRoundGradient(g, r, S(8), hover ? Pal.Hex("#353b41") : Pal.Hex("#2b3035"), hover ? Pal.Hex("#22272b") : Pal.Hex("#1a1e21"));
        Draw.StrokeRound(g, r, S(8), hover ? Pal.Hex("#5a626a") : Pal.Hex("#3d434a"), S(1f));

        var color = hover ? Color.White : Pal.Hex("#aeb5bc");
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        float rOuter = S(6.0f);
        using (var brush = new SolidBrush(color))
        {
            var state = g.Save();
            g.TranslateTransform(cx, cy);
            using (var tooth = Draw.RoundRect(new RectangleF(-S(7.8f), -S(1.8f), S(15.6f), S(3.6f)), S(1.3f)))
            {
                for (int i = 0; i < 4; i++)
                {
                    g.FillPath(brush, tooth);
                    g.RotateTransform(45f);
                }
            }
            g.Restore(state);
            Draw.FillCircle(g, cx, cy, rOuter, color);
        }
        Draw.FillCircle(g, cx, cy, S(2.8f), Pal.Hex("#1e2327"));
    }

    // ===================================================================== 指示灯

    private void DrawLamp(Graphics g, float cx, float cy, string state)
    {
        float r = S(37f);
        Color main, light, dark;
        if (state == "green") { main = Pal.Green; light = Pal.GreenLight; dark = Pal.GreenDark; }
        else if (state == "red") { main = Pal.Red; light = Pal.RedLight; dark = Pal.RedDark; }
        else { main = Pal.Hex("#4b5157"); light = Pal.GrayLight; dark = Pal.GrayDark; }

        if (state != "gray")
        {
            float gr = r + S(34f);
            using var gp = new GraphicsPath();
            gp.AddEllipse(cx - gr, cy - gr, gr * 2, gr * 2);
            using var glow = new PathGradientBrush(gp)
            {
                CenterPoint = new PointF(cx, cy),
                CenterColor = Color.FromArgb(105, main),
                SurroundColors = new[] { Color.FromArgb(0, main) },
            };
            g.FillPath(glow, gp);
        }

        Draw.FillCircle(g, cx, cy, r + S(9f), Pal.Hex("#3a4046"));
        Draw.FillCircle(g, cx, cy, r + S(7f), Pal.Hex("#191d20"));

        var lampRect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
        using (var path = new GraphicsPath())
        {
            path.AddEllipse(lampRect);
            using var pg = new PathGradientBrush(path)
            {
                CenterPoint = new PointF(cx - r + r * 2f * 0.38f, cy - r + r * 2f * 0.30f),
                CenterColor = light,
                SurroundColors = new[] { dark },
            };
            pg.InterpolationColors = new ColorBlend
            {
                Colors = new[] { light, main, dark },
                Positions = new[] { 0f, 0.5f, 1f },
            };
            g.FillPath(pg, path);
        }

        using (var hl = new SolidBrush(Color.FromArgb(state == "gray" ? 55 : 95, 255, 255, 255)))
        {
            g.FillEllipse(hl, cx - r * 0.50f, cy - r * 0.62f, r * 0.64f, r * 0.34f);
        }
        using (var shade = new Pen(Color.FromArgb(55, 0, 0, 0), S(3f)))
        {
            g.DrawArc(shade, cx - r + S(3f), cy - r + S(3f), r * 2 - S(6f), r * 2 - S(6f), 20, 140);
        }
    }

    // ===================================================================== 主面板绘制

    private void DrawMain(Graphics g)
    {
        // 品牌标题
        Draw.TrackedText(g, "UWF · 系统保护控制台", _fBrand, Pal.Hex("#cfd4d9"), S(32), S(23), S(1.2f));
        Draw.TrackedText(g, "统一写入筛选器 · 系统写保护", _fBrandSub, Pal.TextMuted, S(32), S(45), S(1.0f));

        // 管理员徽章
        var br = _adminBadgeRect;
        Draw.FillRound(g, br, br.Height / 2f, Pal.Hex("#0e1113"));
        Draw.StrokeRound(g, br, br.Height / 2f, Pal.Line, Math.Max(1f, S(1f)));
        var pillColor = _isAdmin ? Pal.Hex("#6fbf8f") : Pal.Amber;
        Draw.FillCircle(g, br.X + S(12f), br.Y + br.Height / 2f, S(2.6f), pillColor);
        TextRenderer.DrawText(g, _isAdmin ? "管理员" : "只读模式", _fPill,
            Rectangle.Round(new RectangleF(br.X + S(17f), br.Y, br.Width - S(19f), br.Height)), pillColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

        DrawGearButton(g);
        DrawStatusBox(g);

        if (_shutdownRect.Height > 0) DrawShutdownBanner(g);
        if (_pendingRect.Height > 0) DrawPendingBanner(g);

        DrawTelemetryBox(g);
        DrawToggleArea(g);

        // 底部信息
        float footerY = S(_panelLogicalH - 42f);
        string refreshText = "上次刷新 " + (_lastRefresh == DateTime.MinValue ? "—" : _lastRefresh.ToString("HH:mm:ss")) + " · 每 5 秒刷新";
        Draw.TrackedText(g, refreshText, _fFooter, Pal.Hex("#5f666d"), S(32), footerY, S(0.4f));

        bool autoHover = _hover == "footerAuto";
        string autoText = _autostartEnabled ? "开机自启：已开启" : "开机自启：未开启";
        var autoColor = autoHover ? Color.White : (_autostartEnabled ? Pal.Hex("#6fbf8f") : Pal.Hex("#6f767d"));
        var autoRect = _footerAutoRect;
        TextRenderer.DrawText(g, autoText, _fFooter, Rectangle.Round(autoRect), autoColor,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if (autoHover)
        {
            float tw = TextRenderer.MeasureText(g, autoText, _fFooter, new Size(0, 0), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            using var pen = new Pen(Pal.Alpha(autoColor, 140), Math.Max(1f, S(1f)));
            float uy = autoRect.Y + autoRect.Height / 2f + S(8.5f);
            g.DrawLine(pen, autoRect.Right - tw, uy, autoRect.Right, uy);
        }
    }

    private void DrawStatusBox(Graphics g)
    {
        var r = _statusRect;
        Draw.FillRoundGradient(g, r, S(12), Pal.Hex("#0e1113"), Pal.Hex("#121619"));
        Draw.StrokeRound(g, r, S(12), Pal.Line, S(1f));

        var state = GetLampState();
        float cx = r.X + S(18f + 48f);
        float cy = r.Y + r.Height / 2f;
        DrawLamp(g, cx, cy, state);

        float tx = r.X + S(18f + 96f + 20f);
        float tw = r.Width - S(18f + 96f + 20f + 18f);

        Color mainColor;
        string mainText, subText;
        if (_snap == null)
        {
            mainColor = Pal.GrayLight;
            mainText = "读取中…";
            subText = "正在连接系统筛选器…";
        }
        else if (state == "green")
        {
            mainColor = Pal.Green;
            mainText = "保护中";
            subText = "写保护中 · 重启后改动自动丢弃";
        }
        else
        {
            mainColor = Pal.Red;
            mainText = "未保护";
            bool filterOnNoVolume = _snap.FilterCurrent && !_snap.Volumes.Any(v => v.CurrentProtected);
            subText = filterOnNoVolume ? "筛选器已启用，但没有卷受保护" : "未保护 · 所有改动将永久写入磁盘";
        }

        // 状态小标签
        Draw.TrackedText(g, "筛选器状态", _fStatusLabel, Pal.TextMuted, tx, r.Y + S(18f), S(2f));

        // 主状态文字 + 光晕
        float mainY = r.Y + S(33f);
        if (state != "gray")
        {
            using var glow = new SolidBrush(Pal.Alpha(mainColor, 34));
            using var sf = new StringFormat { FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(mainText, _fStatusMain, glow, tx + S(1f), mainY + S(1f), sf);
            g.DrawString(mainText, _fStatusMain, glow, tx - S(1f), mainY - S(1f), sf);
        }
        TextRenderer.DrawText(g, mainText, _fStatusMain, new Point((int)Math.Round(tx), (int)Math.Round(mainY)), mainColor,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        TextRenderer.DrawText(g, subText, _fStatusSub,
            Rectangle.Round(new RectangleF(tx, r.Y + S(74f), tw, S(18f))), Pal.SubText,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

        // 三个读数格
        float colGap = S(8f);
        float colW = (tw - colGap * 2f) / 3f;
        float roY = r.Y + S(96f);
        float roH = S(46f);

        string volText = "无";
        string overlayText = "—";
        string bootText = "—";
        Color bootColor = Pal.TextSoft;
        if (_snap != null)
        {
            var prot = _snap.Volumes.Where(v => v.CurrentProtected).ToList();
            volText = prot.Count == 0 ? "无" : string.Join(" ", prot.Select(v => v.DisplayName.TrimEnd(':') + " 盘"));
            overlayText = _snap.OverlayMaxCurrent > 0 ? $"{_snap.OverlayConsumption}/{_snap.OverlayMaxCurrent} MB" : "—";
            // 上限要重启才生效，待生效时把“→ 下次值”一起显示，免得以为没改成功
            if (_snap.OverlayMaxNext > 0 && _snap.OverlayMaxNext != _snap.OverlayMaxCurrent)
            {
                overlayText = $"{_snap.OverlayConsumption}/{_snap.OverlayMaxCurrent}→{_snap.OverlayMaxNext}";
            }
            bool nowP = UwfActions.IsProtectedNow(_snap);
            bool nextP = UwfActions.WillBeProtected(_snap);
            if (nextP) bootText = nowP ? "保护中" : "将保护";
            else bootText = nowP ? "将关闭" : "不保护";
            if (nowP != nextP) bootColor = Pal.Amber;
        }

        string[] keys = { "保护卷", "覆盖层", "下次启动" };
        string[] vals = { volText, overlayText, bootText };
        for (int i = 0; i < 3; i++)
        {
            var cell = new RectangleF(tx + i * (colW + colGap), roY, colW, roH);
            Draw.FillRound(g, cell, S(7f), Pal.WellBg);
            Draw.StrokeRound(g, cell, S(7f), Pal.Hex("#23282d"), S(1f));
            Draw.TrackedText(g, keys[i], _fRoKey, Pal.TextDim, cell.X + S(8f), cell.Y + S(7f), S(0.7f));
            var vc = (i == 2) ? bootColor : Pal.TextSoft;
            TextRenderer.DrawText(g, vals[i], _fRoVal,
                Rectangle.Round(new RectangleF(cell.X + S(8f), cell.Y + S(23f), cell.Width - S(14f), S(18f))), vc,
                TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    private void DrawPendingBanner(Graphics g)
    {
        var r = _pendingRect;
        Draw.FillRoundGradient(g, r, S(9f), Pal.Hex("#201b0f"), Pal.Hex("#15120b"));
        Draw.StrokeRound(g, r, S(9f), Pal.Hex("#5c4a22"), S(1f));
        Draw.FillRound(g, new RectangleF(r.X + S(0.8f), r.Y + S(6f), S(3f), r.Height - S(12f)), S(1.5f), Pal.Amber);

        Draw.TrackedText(g, "待重启生效 · 当前会话尚未改变", _fPendingTitle, Pal.AmberLight, r.X + S(14f), r.Y + S(10f), S(0.4f));

        if (_pendingItemsText.Length > 0)
        {
            var ir = _pendingItemsRect;
            TextRenderer.DrawText(g, _pendingItemsText, _fPendingItem, Rectangle.Round(ir), Pal.Hex("#d8c9a6"),
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        }

        DrawButton(g, _pendingUndoRect, "撤销待生效", _fBannerBtn, "undo", "amberOutline", true, tracking: S(0.3f));
        DrawButton(g, _pendingRebootRect, "立即重启", _fBannerBtn, "reboot", "red", true, tracking: S(0.3f));
    }

    private void DrawShutdownBanner(Graphics g)
    {
        var r = _shutdownRect;
        Draw.FillRoundGradient(g, r, S(9f), Pal.Hex("#2c1513"), Pal.Hex("#1c0f0e"));
        Draw.StrokeRound(g, r, S(9f), Pal.Hex("#6b2b26"), S(1f));
        Draw.FillRound(g, new RectangleF(r.X + S(0.8f), r.Y + S(6f), S(3f), r.Height - S(12f)), S(1.5f), Pal.Red);

        int remain = RemainingShutdownSeconds;
        string text = remain > 0 ? $"系统将在 {remain} 秒后重启 · 可在此取消" : "正在重启…";
        TextRenderer.DrawText(g, text, _fPendingTitle,
            Rectangle.Round(new RectangleF(r.X + S(14f), r.Y, r.Width - S(14f) - S(110f), r.Height)), Pal.Hex("#ff9a8f"),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

        if (remain > 0)
        {
            DrawButton(g, _shutdownCancelRect, "取消重启", _fBannerBtn, "cancelshutdown", "redOutline", !_shutdownBusy, tracking: S(0.3f));
        }
    }

    // ===================================================================== 负载监控

    private static string FormatGb(ulong bytes) => (bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.0");

    private void DrawTelemetryBox(Graphics g)
    {
        var r = _telemetryRect;
        using (var path = Draw.RoundRect(r, S(8f)))
        {
            var state = g.Save();
            g.SetClip(path);
            using (var bg = new LinearGradientBrush(r, Pal.Hex("#0e1113"), Pal.Hex("#121619"), 90f))
            {
                g.FillRectangle(bg, r);
            }
            using (var scan = new Pen(Color.FromArgb(5, 255, 255, 255), Math.Max(1f, S(1f))))
            {
                for (float y = r.Y; y < r.Bottom; y += S(4f))
                {
                    g.DrawLine(scan, r.X, y, r.Right, y);
                }
            }
            g.Restore(state);
        }
        Draw.StrokeRound(g, r, S(8f), Pal.Hex("#2a3036"), S(1f));

        float tx = r.X + S(16f);
        float ty = r.Y + S(14f);
        float tw = r.Width - S(32f);

        Draw.TrackedText(g, "负载监控", _fTeleTitle, Pal.Hex("#9aa1a8"), tx, ty, S(2f));
        const string live = "每 5 秒刷新";
        float liveW = Draw.MeasureTracked(live, _fTeleLive, S(0.8f));
        float liveX = tx + tw - liveW;
        TextRenderer.DrawText(g, live, _fTeleLive, new Point((int)Math.Round(liveX), (int)Math.Round(ty + S(1f))), Pal.BlueLight,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        Draw.FillCircle(g, liveX - S(8f), ty + S(8f), S(2.8f), Pal.BlueLight);

        float dividerY = ty + S(18f + 8f);
        using (var pen = new Pen(Pal.Hex("#24292e"), Math.Max(1f, S(1f))))
        {
            g.DrawLine(pen, tx, dividerY, tx + tw, dividerY);
        }

        float cpuTop = dividerY + S(1f + 11f);
        float rowStep = S(72f + 14f);

        // CPU
        double totalGb = _mem.TotalBytes / (1024.0 * 1024.0 * 1024.0);
        string usedGb = FormatGb(_mem.UsedBytes);
        string totalGbText = FormatGb(_mem.TotalBytes);
        string availGb = FormatGb(_mem.AvailableBytes);

        string cpuSub = Environment.ProcessorCount + " 线程" + (_cpuName.Length > 0 ? " · " + _cpuName : "");
        DrawTelemetryRow(g, tx, cpuTop, tw, "CPU", "处理器",
            _cpuPct < 0 ? "—" : $"{Math.Round(_cpuPct)}%",
            _cpuPct < 0 ? null : _cpuPct / 100.0,
            new[] { "0", "25", "50", "75", "100%" },
            cpuSub);

        // MEM
        string[] memLabels;
        if (totalGb > 0.05)
        {
            memLabels = new[]
            {
                "0",
                Math.Round(totalGb / 4.0).ToString("0"),
                Math.Round(totalGb / 2.0).ToString("0"),
                Math.Round(totalGb * 3.0 / 4.0).ToString("0"),
                totalGb.ToString("0.#") + "G",
            };
        }
        else
        {
            memLabels = new[] { "0", "25", "50", "75", "100%" };
        }
        string memSub = _mem.TotalBytes == 0
            ? "正在读取内存信息…"
            : $"已用 {usedGb} GB / 共 {totalGbText} GB · 可用 {availGb} GB";
        // 读数框给百分比（和 CPU 行对称，一眼看出“快满了没”），GB 明细放在下面一行
        string memPct = _mem.TotalBytes == 0
            ? "—"
            : Math.Round(100.0 * _mem.UsedBytes / _mem.TotalBytes) + "%";
        DrawTelemetryRow(g, tx, cpuTop + rowStep, tw, "MEM", "内存",
            memPct,
            _mem.TotalBytes == 0 ? null : (double)_mem.UsedBytes / _mem.TotalBytes,
            memLabels,
            memSub);
    }

    private void DrawTelemetryRow(Graphics g, float x, float y, float w, string name, string smallName,
        string readout, double? pct, string[] scaleLabels, string subText)
    {
        const float ReadoutW = 68f, ReadoutH = 24f;

        // 右上角读数框
        var ro = new RectangleF(x + w - S(ReadoutW), y, S(ReadoutW), S(ReadoutH));
        Draw.FillRound(g, ro, S(3f), Pal.Hex("#080a0c"));
        Draw.StrokeRound(g, ro, S(3f), Pal.Hex("#2a3036"), S(1f));
        TextRenderer.DrawText(g, readout, _fTeleReadout,
            Rectangle.Round(new RectangleF(ro.X + S(4f), ro.Y, ro.Width - S(10f), ro.Height)), Pal.Hex("#e6e8ea"),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

        // 名称
        float nameW = Draw.MeasureTracked(name, _fTeleName, S(1.6f));
        Draw.TrackedText(g, name, _fTeleName, Pal.SubText, x, y + S(5f), S(1.6f));
        TextRenderer.DrawText(g, smallName, _fTeleSmall, new Point((int)Math.Round(x + nameW + S(7f)), (int)Math.Round(y + S(5f))),
            Pal.Hex("#666d74"), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        // 刻度
        float scaleY = y + S(24f + 8f);
        int nScale = scaleLabels.Length;
        for (int i = 0; i < nScale; i++)
        {
            float frac = nScale > 1 ? i / (float)(nScale - 1) : 0f;
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.Top;
            RectangleF sr;
            if (i == 0)
            {
                flags |= TextFormatFlags.Left;
                sr = new RectangleF(x, scaleY, w * 0.25f, S(11f));
            }
            else if (i == nScale - 1)
            {
                flags |= TextFormatFlags.Right;
                sr = new RectangleF(x + w * 0.75f, scaleY, w * 0.25f, S(11f));
            }
            else
            {
                flags |= TextFormatFlags.HorizontalCenter;
                sr = new RectangleF(x + w * frac - w * 0.12f, scaleY, w * 0.24f, S(11f));
            }
            TextRenderer.DrawText(g, scaleLabels[i], _fTeleScale, Rectangle.Round(sr), Pal.Hex("#4d545b"), flags);
        }

        // 分段电平条（更密的分段）
        float segY = scaleY + S(11f + 3f);
        float segH = S(12f);
        float gap = S(2f);
        float segW = (w - gap * (CpuSegCount - 1)) / CpuSegCount;
        int lit = pct.HasValue ? (int)Math.Round(Math.Clamp(pct.Value, 0, 1) * CpuSegCount) : 0;
        lit = Math.Clamp(lit, 0, CpuSegCount);

        for (int i = 0; i < CpuSegCount; i++)
        {
            var seg = new RectangleF(x + i * (segW + gap), segY, segW, segH);
            if (i < lit)
            {
                double frac = (i + 1) / (double)CpuSegCount;
                var c = frac >= 0.85 ? Pal.Red : frac >= 0.60 ? Pal.Amber : Pal.Green;
                Draw.FillRound(g, seg, S(1.2f), c);
            }
            else
            {
                Draw.FillRound(g, seg, S(1.2f), Pal.Hex("#191d20"));
                Draw.StrokeRound(g, seg, S(1.2f), Pal.Hex("#23282d"), Math.Max(1f, S(1f)));
            }
        }

        // 底部说明
        float subY = segY + segH + S(5f);
        TextRenderer.DrawText(g, subText, _fTeleSub,
            Rectangle.Round(new RectangleF(x, subY, w, S(13f))), Pal.TextDim,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    // ===================================================================== 主按钮

    private void DrawToggleArea(Graphics g)
    {
        var r = _toggleRect;
        bool enabled = ToggleEnabled();
        bool hover = enabled && _hover == "toggle";

        bool nowProtected = _snap != null && UwfActions.IsProtectedNow(_snap);
        var (_, cmds) = GetTogglePlan();
        int pendingCount = _snap?.PendingChanges.Count ?? 0;
        string label;
        if (_snap == null) label = "读取中…";
        else if (_busy) label = "执行中…";
        else if (cmds.Count > 0) label = nowProtected ? "关闭保护" : "开启保护";
        else label = pendingCount > 0 ? "已设置 · 待重启" : "无需更改";

        // 外圈嵌槽
        Draw.FillRound(g, new RectangleF(r.X - S(4f), r.Y - S(4f), r.Width + S(8f), r.Height + S(8f)), S(10f), Pal.Hex("#2a3036"));
        Draw.FillRound(g, new RectangleF(r.X - S(3f), r.Y - S(3f), r.Width + S(6f), r.Height + S(6f)), S(9f), Pal.Hex("#121518"));

        Color[] stops;
        Color borderColor, textColor;
        if (!enabled)
        {
            stops = new[] { Pal.Hex("#16191c"), Pal.Hex("#0d0f11"), Pal.Hex("#08090a"), Pal.Hex("#101214") };
            borderColor = Pal.Hex("#2c3237");
            textColor = Pal.Hex("#5f666d");
        }
        else if (hover)
        {
            stops = new[] { Pal.Hex("#30363b"), Pal.Hex("#16191c"), Pal.Hex("#090b0d"), Pal.Hex("#1c2125") };
            borderColor = Pal.Hex("#5a626a");
            textColor = Color.White;
        }
        else
        {
            stops = new[] { Pal.Hex("#1b1e21"), Pal.Hex("#0b0d0f"), Pal.Hex("#030405"), Pal.Hex("#0f1214") };
            borderColor = Pal.Hex("#3a4046");
            textColor = Pal.Hex("#d9dee2");
        }

        using (var path = Draw.RoundRect(r, S(6f)))
        {
            var blend = new ColorBlend
            {
                Colors = stops,
                Positions = new[] { 0f, 0.46f, 0.54f, 1f },
            };
            using (var b = new LinearGradientBrush(r, stops[0], stops[^1], 90f) { InterpolationColors = blend })
            {
                g.FillPath(b, path);
            }
            var state = g.Save();
            g.SetClip(path);
            using (var stripe = new Pen(Color.FromArgb(enabled ? 8 : 3, 255, 255, 255), Math.Max(1f, S(1f))))
            {
                for (float yy = r.Y; yy < r.Bottom; yy += S(3f))
                {
                    g.DrawLine(stripe, r.X, yy, r.Right, yy);
                }
            }
            // 顶部内高光
            using (var hl = new Pen(Color.FromArgb(enabled ? 42 : 14, 255, 255, 255), Math.Max(1f, S(1.2f))))
            {
                g.DrawLine(hl, r.X + S(8f), r.Y + S(1.6f), r.Right - S(8f), r.Y + S(1.6f));
            }
            g.Restore(state);
        }
        Draw.StrokeRound(g, r, S(6f), borderColor, S(1.1f));

        // 文字阴影 + 正文（字距 3）
        float tracking = S(3f);
        float textW = Draw.MeasureTracked(label, _fButton, tracking);
        float tx = r.X + (r.Width - textW) / 2f;
        float ty = r.Y + (r.Height - _fButton.GetHeight(g)) / 2f;
        if (enabled)
        {
            Draw.TrackedText(g, label, _fButton, Color.FromArgb(220, 0, 0, 0), tx, ty + S(1.4f), tracking);
        }
        Draw.TrackedText(g, label, _fButton, textColor, tx, ty, tracking);

        // 提示文字
        string hint = CurrentHintText();
        bool notice = _notice.Length > 0 && DateTime.Now < _noticeUntil;
        var hintColor = (_busy || notice) ? Pal.BlueLight : Pal.Hex("#666d74");
        var hintFont = _fHint;
        float hw = Draw.MeasureTracked(hint, hintFont, S(1.2f));
        if (hw > Width - S(64f))
        {
            // 过长时退化为普通绘制 + 省略号
            TextRenderer.DrawText(g, hint, hintFont,
                Rectangle.Round(new RectangleF(S(32f), _toggleRect.Bottom + S(10f), S(436f), S(18f))), hintColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
        else
        {
            Draw.TrackedText(g, hint, hintFont, hintColor, (Width - hw) / 2f, _toggleRect.Bottom + S(11f), S(1.2f));
        }
    }

    // ===================================================================== 设置页

    private void DrawSettings(Graphics g)
    {
        // 标题区
        Draw.TrackedText(g, "设置 · 控制中心", _fSettingTitle, Pal.Hex("#dfe3e6"), S(32f), S(22f), S(1.2f));
        Draw.TrackedText(g, "UWF 系统保护控制台", _fBrandSub, Pal.TextDim, S(32f), S(45f), S(0.8f));
        DrawButton(g, _backRect, "← 返回面板", _fBack, "back", "normal", true, tracking: S(0.2f));

        // 标签栏
        const float tabLineY = 106f;
        using (var pen = new Pen(Pal.Hex("#2b3036"), Math.Max(1f, S(1f))))
        {
            g.DrawLine(pen, S(32f), S(tabLineY), S(PanelW - 32f), S(tabLineY));
        }
        string[] tabs = { "排除清单", "高级设置", "开机自启", "运行日志" };
        for (int i = 0; i < 4; i++)
        {
            var tr = _tabRects[i];
            bool active = i == (int)_tab;
            bool hover = _hover == "tab" + i;
            var tc = active ? Pal.BlueLight : hover ? Pal.Hex("#dfe3e6") : Pal.TextMuted;
            var tf = active ? _fLinkBtn : _fTab;
            TextRenderer.DrawText(g, tabs[i], tf, Rectangle.Round(tr), tc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            if (active)
            {
                Draw.FillRound(g, new RectangleF(tr.X + S(10f), tr.Bottom - S(2f), tr.Width - S(20f), S(2.5f)), S(1.2f), Pal.Blue);
            }
        }

        switch (_tab)
        {
            case SetTab.Exclusions: DrawExclusionsTab(g); break;
            case SetTab.Advanced: DrawAdvancedTab(g); break;
            case SetTab.Autostart: DrawAutostartTab(g); break;
            case SetTab.Log: DrawLogTab(g); break;
        }
    }

    private void DrawCard(Graphics g, RectangleF rect)
    {
        Draw.FillRoundGradient(g, rect, S(9f), Pal.Hex("#131619"), Pal.Hex("#0f1214"));
        Draw.StrokeRound(g, rect, S(9f), Pal.Line, S(1f));
    }

    private void DrawInputBoxBackground(Graphics g, RectangleF box)
    {
        Draw.FillRound(g, box, S(7f), Pal.WellBg);
        Draw.StrokeRound(g, box, S(7f), Pal.Hex("#333940"), S(1f));
    }

    private void DrawExclusionsTab(Graphics g)
    {
        // 说明卡片
        var intro = _exclIntroRect;
        DrawCard(g, intro);
        float ix = intro.X + S(12f), iy = intro.Y + S(10f);
        Draw.TrackedText(g, "排除清单里的路径，在写保护下依然能写入、重启不丢。", _fBodySmall, Pal.Hex("#b9c0c7"), ix, iy, S(0.1f));
        Draw.TrackedText(g, "受保护的 C 盘中想永久保留的文件夹（如桌面、下载）放这里。", _fBodySmall, Pal.Hex("#9aa1a8"), ix, iy + S(20f), S(0.1f));

        // 快捷添加
        float qy = S(182f);
        TextRenderer.DrawText(g, "快捷添加：", _fBodySmall, new Point((int)Math.Round(S(32f)), (int)Math.Round(qy + S(4f))), Pal.TextDim,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        for (int i = 0; i < 3; i++)
        {
            bool added = IsQuickAdded(i);
            DrawButton(g, _quickRects[i], QuickLabels[i], _fBodySmall, "quick" + i, added ? "disabled" : "normal", !added, tracking: S(0.2f));
        }

        // 输入行
        DrawInputBoxBackground(g, _exclInputRect);
        DrawButton(g, _exclAddRect, "添加", _fLinkBtn, "addExcl", "blue", _snap != null, tracking: S(0.5f));

        // 提示信息
        if (_exclMsg.Length > 0)
        {
            TextRenderer.DrawText(g, _exclMsg, _fBodySmall,
                Rectangle.Round(_exclMsgRect), _exclMsgErr ? Pal.Hex("#ff8b7d") : Pal.BlueLight,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        // 排除项列表
        var list = _snap?.FileExclusions ?? new List<ExclusionInfo>();
        var listRect = _exclListRect;
        if (list.Count == 0)
        {
            TextRenderer.DrawText(g, "暂无排除项 · 在上方输入路径添加", _fBody,
                Rectangle.Round(listRect), Pal.TextFaint,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
        else
        {
            var clipState = g.Save();
            g.SetClip(listRect);
            const float rowH = 44f, rowGap = 6f;
            for (int i = 0; i < list.Count; i++)
            {
                float rowY = S(276f + i * (rowH + rowGap) - _exclScroll);
                var row = new RectangleF(S(32f), rowY, S(436f), S(rowH));
                if (row.Bottom < listRect.Top - 1 || row.Top > listRect.Bottom + 1) continue;

                var e = list[i];
                Draw.FillRound(g, row, S(7f), Pal.Hex("#121517"));
                Draw.StrokeRound(g, row, S(7f), Pal.Line, S(1f));
                Draw.FillRound(g, new RectangleF(row.X, row.Y + S(6f), S(3f), row.Height - S(12f)), S(1.5f), Pal.Blue);

                // 文件夹图标
                float fx = row.X + S(12f), fy = row.Y + (row.Height - S(11f)) / 2f;
                Draw.FillRound(g, new RectangleF(fx, fy - S(2.5f), S(6f), S(4f)), S(1f), Pal.Hex("#5a9fd4"));
                Draw.FillRoundGradient(g, new RectangleF(fx, fy, S(14f), S(11f)), S(1.6f), Pal.Hex("#5a9fd4"), Pal.Hex("#3d7cb0"));

                string badge;
                Color badgeColor;
                string btnText;
                string btnKind;
                if (e.InCurrent && e.InNext) { badge = "生效中"; badgeColor = Pal.Hex("#6fbf8f"); btnText = "移除"; btnKind = "redOutline"; }
                else if (!e.InCurrent && e.InNext) { badge = "待重启生效"; badgeColor = Pal.AmberLight; btnText = "撤销"; btnKind = "amberOutline"; }
                else if (e.InCurrent && !e.InNext) { badge = "待重启移除"; badgeColor = Pal.AmberLight; btnText = "撤销"; btnKind = "amberOutline"; }
                else { badge = "—"; badgeColor = Pal.TextDim; btnText = "移除"; btnKind = "redOutline"; }

                var btnRect = new RectangleF(S(32f + 436f - 12f - 48f), row.Y + (row.Height - S(24f)) / 2f, S(48f), S(24f));
                var badgeSize = TextRenderer.MeasureText(g, badge, _fBadge, new Size(0, 0), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                float badgeX = btnRect.X - S(10f) - badgeSize.Width;
                TextRenderer.DrawText(g, badge, _fBadge, new Point((int)Math.Round(badgeX), (int)Math.Round(row.Y + (row.Height - badgeSize.Height) / 2f)), badgeColor,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

                float pathX = row.X + S(36f);
                float pathW = Math.Max(S(40f), badgeX - S(8f) - pathX);
                TextRenderer.DrawText(g, e.Path, _fMono,
                    Rectangle.Round(new RectangleF(pathX, row.Y, pathW, row.Height)), Pal.Hex("#dfe3e6"),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

                DrawButton(g, btnRect, btnText, _fLinkBtn, "exclRemove:" + i, btnKind, true, tracking: 0f);
            }
            g.Restore(clipState);

            // 滚动条
            float totalH = list.Count * rowH + (list.Count - 1) * rowGap;
            float visibleH = 336f;
            if (totalH > visibleH)
            {
                float trackX = listRect.Right - S(3f);
                float trackY = listRect.Top;
                float trackH = listRect.Height;
                Draw.FillRound(g, new RectangleF(trackX, trackY, S(3f), trackH), S(1.5f), Pal.Hex("#1c2024"));
                float thumbH = Math.Max(S(24f), trackH * (visibleH / totalH));
                float maxScroll = Math.Max(1f, totalH - visibleH);
                float thumbY = trackY + (trackH - thumbH) * Math.Clamp(_exclScroll / maxScroll, 0f, 1f);
                Draw.FillRound(g, new RectangleF(trackX, thumbY, S(3f), thumbH), S(1.5f), Pal.Hex("#3a4249"));
            }
        }

        string footer = $"添加 / 移除在下一次重启后生效 · 共 {list.Count} 项";
        if (list.Count > 7) footer += " · 滚轮查看更多";
        TextRenderer.DrawText(g, footer, _fBodySmall,
            Rectangle.Round(new RectangleF(S(32f), S(614f), S(436f), S(18f))), Pal.TextDim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    private void DrawAdvancedTab(Graphics g)
    {
        var s = _snap;

        // ---------- 覆盖层设置 ----------
        var ov = _ovCardRect;
        DrawCard(g, ov);
        float ox = ov.X + S(14f), oy = ov.Y;
        Draw.TrackedText(g, "覆盖层设置", _fCardTitle, Pal.Hex("#dfe3e6"), ox, oy + S(12f), S(0.6f));

        // 覆盖层类型切换（内存 RAM ↔ 磁盘 Disk），与“覆盖层设置”标题同一行、靠右
        int typeNext = s?.OverlayTypeNext ?? 0;
        DrawButton(g, _typeRamRect, "内存 RAM", _fLinkBtn, "typeRam", typeNext == 0 ? "blue" : "normal", s != null, tracking: S(0.2f));
        DrawButton(g, _typeDiskRect, "磁盘 Disk", _fLinkBtn, "typeDisk", typeNext == 1 ? "blue" : "normal", s != null, tracking: S(0.2f));

        string typeStatus = s == null
            ? "覆盖层类型：当前 —  ·  下次 —"
            : $"覆盖层类型：当前 {UwfSnapshot.OverlayTypeText(s.OverlayTypeCurrent)}  ·  下次 {UwfSnapshot.OverlayTypeText(s.OverlayTypeNext)}";
        TextRenderer.DrawText(g, typeStatus, _fBody, Point.Round(new PointF(ox, oy + S(46f))), Pal.Hex("#c4c9ce"),
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        Draw.TrackedText(g, "内存型读写快、重启清零；磁盘型会在 C: 建立与上限等大的覆盖层文件。", _fBodySmall, Pal.TextMuted, ox, oy + S(68f), S(0.1f));
        Draw.TrackedText(g, "切换需当前会话未开保护；磁盘型需 C 盘可用空间大于上限。", _fBodySmall, Pal.TextMuted, ox, oy + S(86f), S(0.1f));

        void RowLabel(string text, RectangleF box)
        {
            TextRenderer.DrawText(g, text, _fBody,
                Rectangle.Round(new RectangleF(ox, box.Y, box.X - ox - S(8f), box.Height)), Pal.Hex("#c4c9ce"),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        RowLabel("覆盖层最大大小（MB）", _numMaxBox);
        RowLabel("警告阈值（MB）", _numWarnBox);
        RowLabel("严重阈值（MB）", _numCritBox);

        DrawInputBoxBackground(g, _numMaxBox);
        DrawInputBoxBackground(g, _numWarnBox);
        DrawInputBoxBackground(g, _numCritBox);

        void BoxHint(RectangleF box, string text)
        {
            TextRenderer.DrawText(g, text, _fBodySmall,
                Rectangle.Round(new RectangleF(box.Right + S(10f), box.Y, ov.Right - S(14f) - (box.Right + S(10f)), box.Height)), Pal.TextDim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
        BoxHint(_numMaxBox, s == null ? "—" : $"当前 {s.OverlayMaxCurrent} · 下次 {s.OverlayMaxNext}");
        BoxHint(_numWarnBox, s == null ? "—" : $"当前 {s.OverlayWarnThreshold}");
        BoxHint(_numCritBox, s == null ? "—" : $"当前 {s.OverlayCritThreshold}");

        Draw.TrackedText(g, "默认 2048 / 警告 1536 / 严重 1900；大小重启后生效，阈值立即生效。", _fBodySmall, Pal.TextMuted, ox, oy + S(216f), S(0.1f));
        Draw.TrackedText(g, "需满足：警告阈值 < 严重阈值 ≤ 最大大小。", _fBodySmall, Pal.TextMuted, ox, oy + S(234f), S(0.1f));

        DrawButton(g, _applyOverlayRect, "应用覆盖层设置", _fLinkBtn, "applyOverlay", "blue", s != null, tracking: S(0.4f));

        // ---------- 服务模式 ----------
        var sv = _servCardRect;
        DrawCard(g, sv);
        float sx = sv.X + S(14f);
        Draw.TrackedText(g, "服务模式（Servicing）", _fCardTitle, Pal.Hex("#dfe3e6"), sx, sv.Y + S(12f), S(0.6f));

        string OnOff(bool b) => b ? "已启用" : "已关闭";
        string servStatus = s == null ? "当前：— · 下次：—" : $"当前：{OnOff(s.ServicingCurrent)}  ·  下次：{OnOff(s.ServicingNext)}";
        var servColor = s != null && (s.ServicingCurrent || s.ServicingNext) ? Pal.AmberLight : Pal.Hex("#c4c9ce");
        TextRenderer.DrawText(g, servStatus, _fBody,
            new Point((int)Math.Round(sx), (int)Math.Round(sv.Y + S(42f))), servColor,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, "系统更新期间临时放宽写保护，重启后生效。", _fBodySmall,
            Rectangle.Round(new RectangleF(sx, sv.Y + S(66f), _servicingBtnRect.X - sx - S(10f), S(16f))), Pal.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

        bool servNext = s?.ServicingNext ?? false;
        DrawButton(g, _servicingBtnRect, servNext ? "关闭服务模式" : "启用服务模式", _fLinkBtn, "servicing", "normal", s != null, tracking: S(0.3f));

        // ---------- 重置 ----------
        var rs = _resetCardRect;
        DrawCard(g, rs);
        Draw.TrackedText(g, "重置所有 UWF 设置", _fCardTitle, Pal.Hex("#ffb3aa"), sx, rs.Y + S(12f), S(0.6f));
        TextRenderer.DrawText(g, "恢复筛选器、卷保护、排除项、覆盖层等全部默认设置。", _fBodySmall,
            new Point((int)Math.Round(sx), (int)Math.Round(rs.Y + S(42f))), Pal.TextMuted, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, "会清空当前所有 UWF 配置，重启后生效。", _fBodySmall,
            new Point((int)Math.Round(sx), (int)Math.Round(rs.Y + S(62f))), Pal.TextMuted, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        DrawButton(g, _resetBtnRect, "重置所有设置", _fLinkBtn, "reset", "redOutline", s != null, tracking: S(0.3f));
    }

    private void DrawAutostartTab(Graphics g)
    {
        var card = _autoCardRect;
        DrawCard(g, card);
        float x = card.X + S(16f);
        Draw.TrackedText(g, "开机自启", _fCardTitle, Pal.Hex("#dfe3e6"), x, card.Y + S(14f), S(0.6f));

        string status = _autostartEnabled ? "已开启" : "未开启";
        var sc = _autostartEnabled ? Pal.Hex("#6fbf8f") : Pal.Hex("#8b9299");
        TextRenderer.DrawText(g, status, _fStatusMain, new Point((int)Math.Round(x), (int)Math.Round(card.Y + S(44f))), sc,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        Draw.TrackedText(g, "登录 Windows 后在任务栏托盘自动启动，以最高权限运行、不弹 UAC。", _fBody, Pal.Hex("#b9c0c7"), x, card.Y + S(94f), S(0.1f));
        Draw.TrackedText(g, "实现方式：Windows 计划任务「UWF Console Autostart」（登录触发）。", _fBody, Pal.Hex("#b9c0c7"), x, card.Y + S(116f), S(0.1f));

        Draw.TrackedText(g, "计划任务指向：", _fBodySmall, Pal.TextMuted, x, card.Y + S(144f), S(0.1f));
        var exeRect = new RectangleF(x, card.Y + S(161f), card.Width - S(32f), S(34f));
        TextRenderer.DrawText(g, AutostartManager.CurrentExePath, _fMonoSmall, Rectangle.Round(exeRect), Pal.BlueLight,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);

        string btnText = _autostartBusy ? "处理中…" : (_autostartEnabled ? "关闭开机自启" : "启用开机自启");
        DrawButton(g, _autoBtnRect, btnText, _fLinkBtn, "autoToggle", _autostartEnabled ? "normal" : "blue", !_autostartBusy, tracking: S(0.4f));

        if (_autoMsg.Length > 0)
        {
            var msgRect = new RectangleF(_autoBtnRect.Right + S(12f), _autoBtnRect.Y, card.Right - S(14f) - (_autoBtnRect.Right + S(12f)), _autoBtnRect.Height);
            TextRenderer.DrawText(g, _autoMsg, _fBodySmall, Rectangle.Round(msgRect), _autoMsgErr ? Pal.Hex("#ff8b7d") : Pal.BlueLight,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        // 使用说明
        var info = _autoInfoCardRect;
        DrawCard(g, info);
        float ix = info.X + S(14f);
        Draw.TrackedText(g, "使用说明", _fCardTitle, Pal.Hex("#dfe3e6"), ix, info.Y + S(12f), S(0.6f));
        string[] lines =
        {
            "· 左键点击任务栏托盘图标：弹出 / 收起本控制台",
            "· 右键点击托盘图标：刷新状态、开关开机自启、退出",
            "· 程序移动位置后，请先关闭自启，再在新位置重新启用",
            "· 退出控制台不会改动 UWF 当前的保护设置",
        };
        for (int i = 0; i < lines.Length; i++)
        {
            Draw.TrackedText(g, lines[i], _fBodySmall, Pal.Hex("#9aa1a8"), ix, info.Y + S(42f + i * 22f), S(0.1f));
        }
    }

    private void DrawLogTab(Graphics g)
    {
        var frame = _logFrameRect;
        Draw.FillRound(g, frame, S(8f), Pal.WellBg);
        Draw.StrokeRound(g, frame, S(8f), Pal.Line, S(1f));

        DrawButton(g, _openLogRect, "打开日志文件", _fLinkBtn, "openLog", "normal", true, tracking: S(0.3f));
        DrawButton(g, _refreshLogRect, "刷新日志", _fLinkBtn, "refreshLog", "normal", true, tracking: S(0.3f));

        TextRenderer.DrawText(g, "记录每次 uwfmgr 命令与结果", _fBodySmall,
            Rectangle.Round(new RectangleF(_refreshLogRect.Right + S(10f), _openLogRect.Y, S(468f) - (_refreshLogRect.Right + S(10f)), _openLogRect.Height)), Pal.TextDim,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }

    // ===================================================================== 按钮绘制

    private static Color Lighten(Color c, float amount)
    {
        int r = (int)Math.Round(c.R + (255 - c.R) * amount);
        int gg = (int)Math.Round(c.G + (255 - c.G) * amount);
        int b = (int)Math.Round(c.B + (255 - c.B) * amount);
        return Color.FromArgb(c.A, Math.Clamp(r, 0, 255), Math.Clamp(gg, 0, 255), Math.Clamp(b, 0, 255));
    }

    private void DrawButton(Graphics g, RectangleF r, string text, Font font, string? hoverId, string kind, bool enabled = true, float tracking = 0f)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        bool hover = enabled && hoverId != null && _hover == hoverId;

        Color top, bottom, border, fg;
        switch (kind)
        {
            case "blue":
                top = Pal.Hex("#3d8bd4"); bottom = Pal.Hex("#2c6cab"); border = Pal.Hex("#245888"); fg = Color.White;
                if (hover) { top = Lighten(top, 0.12f); bottom = Lighten(bottom, 0.10f); }
                break;
            case "red":
                top = Pal.Hex("#e75c4c"); bottom = Pal.Hex("#c0392b"); border = Pal.Hex("#8e2b22"); fg = Color.White;
                if (hover) { top = Lighten(top, 0.10f); bottom = Lighten(bottom, 0.08f); }
                break;
            case "amberOutline":
                top = hover ? Pal.Hex("#3a4148") : Pal.Hex("#2b3136"); bottom = top; border = hover ? Pal.Hex("#9b7a36") : Pal.Hex("#7a5f2a"); fg = hover ? Pal.Hex("#ffe0a0") : Pal.AmberLight;
                break;
            case "redOutline":
                top = hover ? Pal.Hex("#3a2320") : Pal.Hex("#2a1b19"); bottom = top; border = hover ? Pal.Hex("#c0392b") : Pal.Hex("#8e2b22"); fg = hover ? Pal.Hex("#ffc2bb") : Pal.Hex("#ff9a8f");
                break;
            default:
                top = hover ? Pal.Hex("#2c3237") : Pal.Hex("#23282c"); bottom = top; border = hover ? Pal.Hex("#5a626a") : Pal.Hex("#3d444b"); fg = hover ? Color.White : Pal.Hex("#c4c9ce");
                break;
        }
        if (!enabled)
        {
            top = Pal.Hex("#1a1e21"); bottom = Pal.Hex("#16191c"); border = Pal.Hex("#2a3036"); fg = Pal.Hex("#5f666d");
        }

        float radius = S(6f);
        Draw.FillRoundGradient(g, r, radius, top, bottom, 90f);
        Draw.StrokeRound(g, r, radius, border, Math.Max(1f, S(1f)));

        if (tracking > 0.01f)
        {
            float tw = Draw.MeasureTracked(text, font, tracking);
            float tx = r.X + (r.Width - tw) / 2f;
            float ty = r.Y + (r.Height - font.GetHeight(g)) / 2f;
            Draw.TrackedText(g, text, font, fg, tx, ty, tracking);
        }
        else
        {
            TextRenderer.DrawText(g, text, font, Rectangle.Round(r), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }
    }

    // ===================================================================== 确认对话框

    private void DrawDialog(Graphics g, ConfirmDialog d)
    {
        // 半透明遮罩
        using (var dim = new SolidBrush(Color.FromArgb(188, 0, 0, 0)))
        {
            g.FillRectangle(dim, 0, 0, Width, Height);
        }

        var r = _dlgRect;
        using (var path = Draw.RoundRect(r, S(12f)))
        {
            var blend = new ColorBlend
            {
                Colors = new[] { Pal.Hex("#1d2125"), Pal.Hex("#121517") },
                Positions = new[] { 0f, 1f },
            };
            using var bg = new LinearGradientBrush(r, Pal.Hex("#1d2125"), Pal.Hex("#121517"), 70f) { InterpolationColors = blend };
            g.FillPath(bg, path);

            // 顶部彩色条
            var state = g.Save();
            g.SetClip(path);
            using (var strip = new SolidBrush(d.Accent))
            {
                g.FillRectangle(strip, r.X, r.Y, r.Width, S(3.2f));
            }
            g.Restore(state);
        }
        Draw.StrokeRound(g, r, S(12f), Pal.Hex("#4a5158"), S(1.1f));

        // 标题
        Color titleColor = d.Accent.ToArgb() == Pal.Red.ToArgb() ? Pal.Hex("#f0d5d2")
            : d.Accent.ToArgb() == Pal.Blue.ToArgb() ? Pal.Hex("#d6e7f7")
            : d.Accent.ToArgb() == Pal.Amber.ToArgb() ? Pal.Hex("#f0dcc0")
            : Pal.Hex("#dfe3e6");
        TextRenderer.DrawText(g, d.Title, _fDlgTitle, Rectangle.Round(_dlgTitleRect), titleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

        // 正文
        if (_dlgMsgRect.Height > 0)
        {
            TextRenderer.DrawText(g, d.Message, _fDlgMsg, Rectangle.Round(_dlgMsgRect), Pal.Hex("#b9c0c7"),
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        }

        // 命令块
        if (_dlgCmdRect.Height > 0 && _dlgCmdText.Length > 0)
        {
            var cr = _dlgCmdRect;
            Draw.FillRound(g, cr, S(6f), Pal.Hex("#0a0c0e"));
            Draw.StrokeRound(g, cr, S(6f), Pal.Hex("#2a3036"), S(1f));
            var inner = new RectangleF(cr.X + S(10f), cr.Y + S(8f), cr.Width - S(20f), cr.Height - S(16f));
            TextRenderer.DrawText(g, _dlgCmdText, _fDlgCmd, Rectangle.Round(inner), Pal.Hex("#c8d6e2"),
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        }

        // 备注
        if (_dlgNoteRect.Height > 0 && !string.IsNullOrWhiteSpace(d.Note))
        {
            TextRenderer.DrawText(g, d.Note!, _fDlgNote, Rectangle.Round(_dlgNoteRect), Pal.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
        }

        // 按钮
        if (d.ShowCancel)
        {
            DrawButton(g, _dlgCancelRect, d.CancelText, _fDlgBtn, "dlgCancel", "normal", !_dialogBusy, tracking: S(0.5f));
        }
        string okKind = d.Accent.ToArgb() == Pal.Blue.ToArgb() ? "blue"
            : d.Accent.ToArgb() == Pal.Amber.ToArgb() ? "amberOutline"
            : "red";
        string okText = _dialogBusy ? "执行中…" : d.OkText;
        DrawButton(g, _dlgOkRect, okText, _fDlgBtn, "dlgOk", okKind, !_dialogBusy, tracking: S(0.5f));
    }
}