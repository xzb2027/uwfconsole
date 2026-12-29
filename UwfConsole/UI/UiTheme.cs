using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace UwfConsole.UI;

/// <summary>视觉主题：颜色与 HTML 原型保持一致（深色金属工业风）。</summary>
internal static class Pal
{
    public static readonly Color WindowBg = Hex("#0a0c0e");
    public static readonly Color PanelTop = Hex("#24282c");
    public static readonly Color PanelMid = Hex("#14171a");
    public static readonly Color PanelBottom = Hex("#0d0f11");
    public static readonly Color PanelBorder = Hex("#3a4046");
    public static readonly Color PanelBorderLight = Hex("#4a5158");

    public static readonly Color Green = Hex("#2ecc71");
    public static readonly Color GreenLight = Hex("#bfffd0");
    public static readonly Color GreenDark = Hex("#176b3c");
    public static readonly Color Red = Hex("#e74c3c");
    public static readonly Color RedLight = Hex("#ffc2bb");
    public static readonly Color RedDark = Hex("#8e2b22");
    public static readonly Color Gray = Hex("#6b7280");
    public static readonly Color GrayLight = Hex("#9aa1a8");
    public static readonly Color GrayDark = Hex("#262a2e");
    public static readonly Color Amber = Hex("#e0a83c");
    public static readonly Color AmberLight = Hex("#f0c46a");
    public static readonly Color Blue = Hex("#3d8bd4");
    public static readonly Color BlueLight = Hex("#7cb8ec");
    public static readonly Color BlueDark = Hex("#2c6cab");

    public static readonly Color Text = Hex("#e8eaed");
    public static readonly Color TextSoft = Hex("#d5d9dd");
    public static readonly Color TextMuted = Hex("#8b9299");
    public static readonly Color TextDim = Hex("#6f767d");
    public static readonly Color TextFaint = Hex("#5f666d");
    public static readonly Color SubText = Hex("#aeb5bc");
    public static readonly Color CardBg = Hex("#121517");
    public static readonly Color WellBg = Hex("#0c0f11");
    public static readonly Color Line = Hex("#262b30");
    public static readonly Color LineStrong = Hex("#333940");

    public static Color Hex(string hex)
    {
        hex = hex.TrimStart('#');
        return Color.FromArgb(
            Convert.ToInt32(hex.Substring(0, 2), 16),
            Convert.ToInt32(hex.Substring(2, 2), 16),
            Convert.ToInt32(hex.Substring(4, 2), 16));
    }

    public static Color Alpha(Color c, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    public static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }
}

internal static class Draw
{
    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (radius <= 0.01f || r.Width <= 0 || r.Height <= 0)
        {
            p.AddRectangle(r);
            return p;
        }
        float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
    {
        using var path = RoundRect(r, radius);
        using var b = new SolidBrush(color);
        g.FillPath(b, path);
    }

    public static void FillRoundGradient(Graphics g, RectangleF r, float radius, Color c1, Color c2, float angle = 90f)
    {
        using var path = RoundRect(r, radius);
        if (r.Width <= 0 || r.Height <= 0) return;
        using var b = new LinearGradientBrush(r, c1, c2, angle);
        g.FillPath(b, path);
    }

    public static void FillRoundGradient(Graphics g, RectangleF r, float radius, ColorBlend blend, float angle = 90f)
    {
        using var path = RoundRect(r, radius);
        if (r.Width <= 0 || r.Height <= 0) return;
        using var b = new LinearGradientBrush(r, blend.Colors[0], blend.Colors[^1], angle) { InterpolationColors = blend };
        g.FillPath(b, path);
    }

    public static void StrokeRound(Graphics g, RectangleF r, float radius, Color color, float width)
    {
        using var path = RoundRect(r, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    public static void FillCircle(Graphics g, float cx, float cy, float radius, Color color)
    {
        using var b = new SolidBrush(color);
        g.FillEllipse(b, cx - radius, cy - radius, radius * 2, radius * 2);
    }

    /// <summary>带字距的单行文字（用于标题/小标签的 letter-spacing 效果）。</summary>
    public static void TrackedText(Graphics g, string text, Font font, Color color, float x, float y, float tracking)
    {
        float cx = x;
        foreach (var ch in text)
        {
            var s = ch.ToString();
            var sz = TextRenderer.MeasureText(g, s, font, new Size(0, 0), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, s, font, new Point((int)Math.Round(cx), (int)Math.Round(y)), color,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            cx += sz.Width + tracking;
        }
    }

    public static float MeasureTracked(string text, Font font, float tracking)
    {
        float w = 0;
        foreach (var ch in text)
        {
            w += TextRenderer.MeasureText(ch.ToString(), font, new Size(0, 0), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + tracking;
        }
        return Math.Max(0, w - tracking);
    }

    public static Size MeasureWrapped(string text, Font font, int maxWidth)
    {
        if (string.IsNullOrEmpty(text)) return new Size(maxWidth, 0);
        return TextRenderer.MeasureText(text, font, new Size(maxWidth, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
    }
}

/// <summary>生成托盘图标（运行时绘制，不依赖外部 .ico 文件）。</summary>
internal static class IconFactory
{
    public static Icon CreateLampIcon(Color main, Color light, Color dark)
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var path = Draw.RoundRect(new RectangleF(1, 1, 30, 30), 8f))
            using (var b = new SolidBrush(Color.FromArgb(255, 0x18, 0x1c, 0x20)))
            {
                g.FillPath(b, path);
            }
            using (var pen = new Pen(Color.FromArgb(255, 0x3a, 0x40, 0x46), 1.6f))
            using (var path = Draw.RoundRect(new RectangleF(1.6f, 1.6f, 28.8f, 28.8f), 7.5f))
            {
                g.DrawPath(pen, path);
            }

            var lampRect = new RectangleF(6, 6, 20, 20);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(lampRect);
                using var pg = new PathGradientBrush(path)
                {
                    CenterPoint = new PointF(6 + 20 * 0.38f + 3f, 6 + 20 * 0.30f + 3f),
                    CenterColor = light,
                };
                pg.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { light, main, dark },
                    Positions = new[] { 0f, 0.55f, 1f }
                };
                g.FillEllipse(pg, lampRect);
            }
            using (var hl = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
            {
                g.FillEllipse(hl, 11f, 9.5f, 7f, 4.5f);
            }
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }
}