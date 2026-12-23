// SPDX-License-Identifier: AGPL-3.0-only
using System.Drawing;
using Endfield.CardGame.Core;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using static Windows.Win32.PInvoke;
using static Windows.Win32.UI.WindowsAndMessaging.SYSTEM_METRICS_INDEX;
using static Windows.Win32.UI.Input.KeyboardAndMouse.MOUSE_EVENT_FLAGS;

namespace Endfield.CardGame.Vision;

// No focus changes or background input. Allow a rendered frame for pointer
// movement, then recheck ownership before pressing. Always release a held button.
public sealed class MouseOutput(GameWindow window, WindowGeometry expected)
{
    private Point? _lastPoint;
    private bool Moved()
    {
        if (_lastPoint == null) return false;
        return !GetCursorPos(out var actual) || Math.Abs(actual.X - _lastPoint.Value.X) > 3 ||
            Math.Abs(actual.Y - _lastPoint.Value.Y) > 3;
    }

    public unsafe string? Click(ClickIntent intent, Func<bool> stillAuthorized)
    {
        using var dpi = new PixelContext();
        if (intent.Point is not { X: > 0 and < 1, Y: > 0 and < 1 }) return "目标不在牌桌内";
        if (!expected.IsValid || window.Geometry() != expected || !window.Active)
            return "窗口失焦或位置已变化";
        var p = new Point(expected.Client.X + (int)Math.Round(intent.Point.X * expected.Client.Width),
                          expected.Client.Y + (int)Math.Round(intent.Point.Y * expected.Client.Height));
        if (!window.Owns(p)) return "点击位置已被遮挡";
        if (Moved() || GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0)
            return "检测到鼠标操作，已交还控制";
        int left = GetSystemMetrics(SM_XVIRTUALSCREEN), top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int w = GetSystemMetrics(SM_CXVIRTUALSCREEN), h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (!new Rectangle(left, top, w, h).Contains(p)) return "目标超出屏幕";
        Span<INPUT> inputs = stackalloc INPUT[3];
        inputs.Clear();
        inputs[0].Anonymous.mi = new MOUSEINPUT
        {
            dx = (int)((p.X - left + .5) * 65536 / w),
            dy = (int)((p.Y - top + .5) * 65536 / h),
            dwFlags = MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_MOVE | MOUSEEVENTF_VIRTUALDESK
        };
        inputs[1].Anonymous.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;
        inputs[2].Anonymous.mi.dwFlags = MOUSEEVENTF_LEFTUP;
        bool Valid() => window.Active && window.Owns(p) && window.Geometry() == expected && stillAuthorized();
        if (!Valid()) return "当前操作已过期";
        if (SendInput(inputs[..1], sizeof(INPUT)) != 1) return "系统未接受鼠标移动";
        _lastPoint = p;
        Thread.Sleep(20);
        if (!Valid() || Moved() || GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0)
            return "光标已移动或窗口发生变化，未点击";
        if (SendInput(inputs[1..2], sizeof(INPUT)) != 1) return "系统未接受本次点击";
        uint released;
        try { Thread.Sleep(34); }
        finally { released = SendInput(inputs[2..], sizeof(INPUT)); }
        return released == 1 ? null : "未能释放鼠标，请手动接管";
    }
}
