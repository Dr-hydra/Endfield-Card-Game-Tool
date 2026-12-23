// SPDX-License-Identifier: AGPL-3.0-only
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using OpenCvSharp;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Vision;

public sealed record Captured(Mat Image, WindowGeometry Geometry, TimeSpan Timestamp) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

public interface IWindowCapture : IDisposable
{
    string Name { get; }
    Task<Captured?> ReadAsync();
}

// Windows.Graphics.Capture only. Unlike screen grabs the overlay isn't in this surface.
public sealed class WindowCapture : IWindowCapture
{
    private readonly GameWindow _window;
    private readonly IDirect3DDevice _device;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly GraphicsCaptureItem _item;
    private readonly object _gate = new();
    private Direct3D11CaptureFrame? _latest;
    private bool _closed;
    private Windows.Graphics.SizeInt32 _size;
    private byte[] _pixels = [];
    public string Name => "窗口采集";

    public WindowCapture(GameWindow window)
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException(Tr("此系统无法采集窗口。", "Window capture unavailable on this system."));
        _window = window;
        _item = CreateItem(window.Handle);
        _size = _item.Size;
        _device = CreateDevice();
        try
        {
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, _size);
            _pool.FrameArrived += Received;
            _session = _pool.CreateCaptureSession(_item);
            _session.IsCursorCaptureEnabled = false;
            _session.StartCapture();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Received(Direct3D11CaptureFramePool sender, object args)
    {
        lock (_gate)
        {
            if (_closed) return;
            try
            {
                if (sender.TryGetNextFrame() is not { } frame) return;
                _latest?.Dispose();
                _latest = frame;
            }
            catch (Exception e) when (e is COMException or ObjectDisposedException) { }
        }
    }

    public async Task<Captured?> ReadAsync()
    {
        Direct3D11CaptureFrame? current;
        lock (_gate) { current = _latest; _latest = null; }
        using var frame = current;
        if (frame == null) return null;
        var size = frame.ContentSize;
        if (size.Width < 1 || size.Height < 1) return null;
        if (size.Width != _size.Width || size.Height != _size.Height)
        {
            _size = size;
            _pool.Recreate(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 3, _size);
            return null;
        }
        var geometry = _window.Geometry();
        if (!geometry.IsValid) return null;
        using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore);
        int bytes = checked(size.Width * size.Height * 4);
        if (_pixels.Length != bytes) _pixels = new byte[bytes];
        if (bitmap.PixelWidth != size.Width || bitmap.PixelHeight != size.Height) return null;
        bitmap.CopyToBuffer(_pixels.AsBuffer());
        using var full = Mat.FromPixelData(size.Height, size.Width, MatType.CV_8UC4, _pixels);
        var client = geometry.Client;
        var source = new[] { geometry.Frame, geometry.Bounds, client }
            .MinBy(r => Math.Abs(r.Width - size.Width) + Math.Abs(r.Height - size.Height));
        var region = new Rect(client.X - source.X, client.Y - source.Y, client.Width, client.Height);
        if (region.X < 0 || region.Y < 0 || region.Right > size.Width || region.Bottom > size.Height ||
            geometry != _window.Geometry()) return null;
        using var crop = full[region];
        return new(crop.CvtColor(ColorConversionCodes.BGRA2BGR), geometry, frame.SystemRelativeTime);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            _latest?.Dispose();
            _latest = null;
        }
        if (_pool != null) _pool.FrameArrived -= Received;
        _session?.Dispose();
        _pool?.Dispose();
        _device.Dispose();
    }

    // Use ABI pointers only at the Win32/WinRT boundary.
    private static unsafe GraphicsCaptureItem CreateItem(nint hwnd)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Guid interop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
        Guid itemId = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out var str));
        nint factory = 0, item = 0;
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(str, ref interop, out factory));
            var create = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory)[3];
            Marshal.ThrowExceptionForHR(create(factory, hwnd, &itemId, &item));
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(item);
        }
        finally
        {
            if (item != 0) Marshal.Release(item);
            if (factory != 0) Marshal.Release(factory);
            WindowsDeleteString(str);
        }
    }

    private static IDirect3DDevice CreateDevice()
    {
        var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        nint dxgi = 0, device = 0;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out var d3d, 0, 0));
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out device));
            return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(device);
        }
        finally
        {
            if (device != 0) Marshal.Release(device);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(d3d);
        }
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsCreateString(string name, int length, out nint result);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint name);
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, ref Guid id, out nint result);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int type, nint software,
        uint flags, nint levels, uint count, uint version, out nint device, nint features, nint context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint result);
}
