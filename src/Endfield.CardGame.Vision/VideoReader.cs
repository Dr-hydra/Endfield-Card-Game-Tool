// SPDX-License-Identifier: AGPL-3.0-only
using System.Runtime.InteropServices;
using OpenCvSharp;
using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using static Windows.Win32.PInvoke;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Vision;

// Local H.264/HEVC where supported by Windows. Never starts a media player or reads audio.
public sealed unsafe class VideoReader : IDisposable
{
    private const uint Video = unchecked((uint)MF_SOURCE_READER_CONSTANTS.MF_SOURCE_READER_FIRST_VIDEO_STREAM);
    private const uint All = unchecked((uint)MF_SOURCE_READER_CONSTANTS.MF_SOURCE_READER_ALL_STREAMS);
    private IMFSourceReader? _reader;
    private readonly bool _nv12;
    private int _stride, _codedWidth, _codedHeight;
    private Rect _visible;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public TimeSpan Duration { get; }
    public TimeSpan Time { get; private set; }

    public VideoReader(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException(Tr("找不到录像。", "Replay file not found."), path);
        MFStartup(MF_VERSION, 1).ThrowOnFailure();
        IMFAttributes? attributes = null;
        IMFMediaType? target = null;
        try
        {
            MFCreateAttributes(out attributes, 1).ThrowOnFailure();
            attributes.SetUINT32(MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING, 1);
            MFCreateSourceReaderFromURL(Path.GetFullPath(path), attributes, out _reader).ThrowOnFailure();
            _reader.SetStreamSelection(All, false);
            _reader.SetStreamSelection(Video, true);
            MFCreateMediaType(out target).ThrowOnFailure();
            target.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video);
            target.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12);
            try
            {
                _reader.SetCurrentMediaType(Video, null, target);
                _nv12 = true;
            }
            catch (COMException)
            {
                target.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32);
                _reader.SetCurrentMediaType(Video, null, target);
            }
            ReadSize();
            try
            {
                _reader.GetPresentationAttribute(uint.MaxValue, MF_PD_DURATION, out var duration);
                Duration = TimeSpan.FromTicks((long)duration.Anonymous.Anonymous.Anonymous.uhVal);
            }
            catch (COMException) { Duration = TimeSpan.Zero; }
        }
        catch
        {
            Release();
            throw;
        }
        finally
        {
            if (target != null) Marshal.ReleaseComObject(target);
            if (attributes != null) Marshal.ReleaseComObject(attributes);
        }
    }

    private void ReadSize()
    {
        _reader!.GetCurrentMediaType(Video, out var media);
        try
        {
            media.GetUINT64(MF_MT_FRAME_SIZE, out ulong size);
            _codedWidth = (int)(size >> 32);
            _codedHeight = (int)(size & uint.MaxValue);
            _visible = VisibleArea(media, _codedWidth, _codedHeight);
            Width = _visible.Width;
            Height = _visible.Height;
            try
            {
                media.GetUINT32(MF_MT_DEFAULT_STRIDE, out uint stride);
                _stride = (int)stride;
            }
            catch (COMException) { _stride = _nv12 ? _codedWidth : -4 * _codedWidth; }
        }
        finally { Marshal.ReleaseComObject(media); }
    }

    // Hardware decoders can pad 1080 lines to 1088. Keep the coded size
    // for the NV12 chroma offset, then crop before normalizing the table.
    private static Rect VisibleArea(IMFMediaType media, int width, int height)
    {
        var bytes = new byte[sizeof(MFVideoArea)];
        foreach (var key in new[] { MF_MT_MINIMUM_DISPLAY_APERTURE, MF_MT_GEOMETRIC_APERTURE })
        {
            uint size = 0;
            try { media.GetBlob(key, bytes, ref size); }
            catch (COMException) { continue; }
            if (size != bytes.Length) continue;
            var area = MemoryMarshal.Read<MFVideoArea>(bytes);
            int x = area.OffsetX.value, y = area.OffsetY.value;
            int w = area.Area.cx, h = area.Area.cy;
            if (x >= 0 && y >= 0 && w > 0 && h > 0 && w <= width - x && h <= height - y)
                return new(x, y, w, h);
        }
        return new(0, 0, width, height);
    }

    public void Seek(TimeSpan time)
    {
        PROPVARIANT position = default;
        position.Anonymous.Anonymous.vt = VARENUM.VT_I8;
        position.Anonymous.Anonymous.Anonymous.hVal = time.Ticks;
        _reader!.SetCurrentPosition(Guid.Empty, position);
        Time = time;
    }

    public Mat? Read(TimeSpan atLeast, CancellationToken cancel = default)
    {
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            uint flags;
            long t;
            IMFSample_unmanaged* sample = null;
            _reader!.ReadSample(Video, 0, null, &flags, &t, &sample);
            try
            {
                var state = (MF_SOURCE_READER_FLAG)flags;
                if (state.HasFlag(MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ENDOFSTREAM)) return null;
                if (state.HasFlag(MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ERROR))
                    throw new InvalidDataException(Tr("录像解码中断。", "Video decoding interrupted."));
                if (state.HasFlag(MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED)) ReadSize();
                if (sample == null || t < atLeast.Ticks) continue;
                Time = TimeSpan.FromTicks(t);
                sample->ConvertToContiguousBuffer(out var buffer);
                try
                {
                    byte* data;
                    uint length;
                    buffer->Lock(&data, null, &length);
                    try { return ConvertFrame(data, length); }
                    finally { buffer->Unlock(); }
                }
                finally { buffer->Release(); }
            }
            finally { if (sample != null) sample->Release(); }
        }
    }

    private Mat ConvertFrame(byte* data, uint length)
    {
        int rows = _nv12 ? _codedHeight + _codedHeight / 2 : _codedHeight;
        int stride = Math.Abs(_stride);
        int rowBytes = _nv12 ? _codedWidth : _codedWidth * 4;
        if (rows <= 0 || Width <= 0 || stride < rowBytes || (long)rows * stride > length)
            throw new InvalidDataException(Tr("不支持此录像的像素布局。", "Unsupported video pixel layout."));
        if (_nv12 && (_codedWidth % 2 != 0 || _codedHeight % 2 != 0))
            throw new InvalidDataException(Tr("NV12 录像宽高需要为偶数。", "NV12 requires even frame dimensions."));
        using var raw = Mat.FromPixelData(rows, _codedWidth, _nv12 ? MatType.CV_8UC1 : MatType.CV_8UC4, (nint)data, stride);
        var result = raw.CvtColor(_nv12 ? ColorConversionCodes.YUV2BGR_NV12 : ColorConversionCodes.BGRA2BGR);
        if (_stride < 0) Cv2.Flip(result, result, FlipMode.X);
        if (_visible.Width == _codedWidth && _visible.Height == _codedHeight) return result;
        using (result) return result[_visible];
    }

    private void Release()
    {
        if (_reader != null) Marshal.ReleaseComObject(_reader);
        _reader = null;
        MFShutdown();
    }

    public void Dispose()
    {
        if (_reader != null) Release();
    }
}
