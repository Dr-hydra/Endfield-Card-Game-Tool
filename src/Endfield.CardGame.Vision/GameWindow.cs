// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;
using System.Drawing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;
using static Windows.Win32.PInvoke;

namespace Endfield.CardGame.Vision;

public readonly record struct WindowGeometry(Rectangle Client, Rectangle Bounds, Rectangle Frame, int Dpi)
{
    public bool IsValid => Client.Width > 0 && Client.Height > 0;
}

public sealed record GameWindow(nint Handle, uint Pid, string Title, string ProcessName)
{
    private HWND Hwnd => (HWND)Handle;
    public override string ToString() => $"{Title}  /  {ProcessName}  [{Pid}]";
    public static bool Exists(nint handle) => IsWindow((HWND)handle);
    public bool Preferred => ProcessName.Equals("Endfield", StringComparison.OrdinalIgnoreCase);
    public bool? IsElevated => Elevated(Pid);
    public static bool? AssistantElevated => Elevated((uint)Environment.ProcessId);
    public bool InputPrivilegeMismatch => IsElevated is true && AssistantElevated is false;

    private static bool? Elevated(uint pid)
    {
        // Query elevation only, never open the game for VM access or modification.
        using var process = OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsInvalid || !OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, out var token)) return null;
        using (token)
        {
            Span<byte> value = stackalloc byte[4];
            return GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevation, value, out _)
                ? BitConverter.ToInt32(value) != 0 : null;
        }
    }

    public bool Active => GetForegroundWindow() == Hwnd && Available;
    public bool Available => IsWindow(Hwnd) && IsWindowVisible(Hwnd) && !IsIconic(Hwnd) &&
                             GetWindowThreadProcessId(Hwnd, out var pid) != 0 && pid == Pid;

    public static IReadOnlyList<GameWindow> Enumerate()
    {
        List<GameWindow> windows = [];
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == Environment.ProcessId) return true;
            Span<char> title = stackalloc char[512];
            var length = GetWindowText(hwnd, title);
            if (length == 0) return true;
            try
            {
                using var process = Process.GetProcessById((int)pid);
                windows.Add(new(hwnd, pid, new(title[..length]), process.ProcessName));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return true;
        }, default);
        return windows.OrderByDescending(w => w.Preferred).ThenBy(w => w.Title).ToArray();
    }

    public unsafe WindowGeometry Geometry()
    {
        using var dpi = new PixelContext();
        Point origin = default;
        if (!Available || !GetClientRect(Hwnd, out var rect) || !ClientToScreen(Hwnd, ref origin) ||
            !GetWindowRect(Hwnd, out var bounds)) return default;
        RECT frame = default;
        if (DwmGetWindowAttribute(Hwnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &frame, (uint)sizeof(RECT)).Failed)
            frame = bounds;
        return new(new Rectangle(origin.X, origin.Y, rect.right, rect.bottom), bounds, frame, (int)GetDpiForWindow(Hwnd));
    }

    public bool Owns(Point screen) =>
        GetAncestor(WindowFromPoint(screen), GET_ANCESTOR_FLAGS.GA_ROOT) == Hwnd;

    public static bool ExcludeOverlay(nint handle) =>
        SetWindowDisplayAffinity((HWND)handle, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
}

internal readonly struct PixelContext : IDisposable
{
    private readonly Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT _prior;
    public PixelContext() => _prior = SetThreadDpiAwarenessContext(Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    public void Dispose() => SetThreadDpiAwarenessContext(_prior);
}
