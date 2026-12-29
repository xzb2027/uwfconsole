using System.Runtime.InteropServices;

namespace UwfConsole.UI;

/// <summary>
/// 深色日志框：隐藏系统浅色滚动条（用 ScrollBars.None），自己处理滚轮滚动，
/// 避免默认滚动条在深色面板里突兀。
/// </summary>
internal sealed class LogTextBox : TextBox
{
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int EM_LINESCROLL = 0x00B6;

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEWHEEL)
        {
            int delta = (short)((long)m.WParam >> 16);
            int notches = delta == 0 ? 0 : (delta > 0 ? 1 : -1) * Math.Max(1, Math.Abs(delta) / 120);
            int lines = -notches * 3;
            if (lines != 0)
            {
                SendMessage(Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(lines));
            }
            return;
        }
        base.WndProc(ref m);
    }
}