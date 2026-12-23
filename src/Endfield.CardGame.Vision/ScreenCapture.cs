// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using OpenCvSharp;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using static Windows.Win32.PInvoke;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Vision;

// Optional fallback for systems where per-window capture is unavailable.
public sealed class ScreenCapture(GameWindow window) : IWindowCapture
{
    public string Name => "可见区域";
    public unsafe Task<Captured?> ReadAsync()
    {
        using var dpi = new PixelContext();
        var geometry = window.Geometry();
        if (!geometry.IsValid || !window.Active) return Task.FromResult<Captured?>(null);
        var area = geometry.Client;
        var stamp = Stopwatch.GetElapsedTime(0);
        var source = GetDC(default);
        var dc = CreateCompatibleDC(source);
        BITMAPINFO info = new()
        {
            bmiHeader = new()
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER), biPlanes = 1, biBitCount = 32,
                biWidth = area.Width, biHeight = -area.Height
            }
        };
        void* pixels = null;
        var bmp = CreateDIBSection(source, &info, DIB_USAGE.DIB_RGB_COLORS, &pixels, default, 0);
        var old = SelectObject(dc, bmp);
        try
        {
            if (pixels == null || !BitBlt(dc, 0, 0, area.Width, area.Height, source, area.X, area.Y, ROP_CODE.SRCCOPY))
                throw new InvalidOperationException(Tr("屏幕截图失败", "Screenshot failed"));
            using var buffer = Mat.FromPixelData(area.Height, area.Width, MatType.CV_8UC4, (nint)pixels);
            if (!window.Active || geometry != window.Geometry()) return Task.FromResult<Captured?>(null);
            return Task.FromResult<Captured?>(new(buffer.CvtColor(ColorConversionCodes.BGRA2BGR), geometry, stamp));
        }
        finally
        {
            SelectObject(dc, old);
            DeleteObject(bmp);
            DeleteDC(dc);
            ReleaseDC(default, source);
        }
    }

    public void Dispose() { }
}
