// SPDX-License-Identifier: AGPL-3.0-only
using System.Runtime.InteropServices;
using OpenCvSharp;
using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using static Windows.Win32.PInvoke;

namespace Endfield.CardGame.Vision;

// Local H.264/HEVC where supported by Windows. Never starts a media player or reads audio.
public sealed unsafe class VideoReader : IDisposable
{
    private const uint Video = unchecked((uint)MF_SOURCE_READER_CONSTANTS.MF_SOURCE_READER_FIRST_VIDEO_STREAM);
    private const uint All = unchecked((uint)MF_SOURCE_READER_CONSTANTS.MF_SOURCE_READER_ALL_STREAMS);
    private IMFSourceReader? _reader;
    private readonly bool _nv12;
    private int _stride;
    public int Width { get; private set; }
    public int Height { get; private set; }
    public TimeSpan Duration { get; }
    public TimeSpan Time { get; private set; }

    public VideoReader(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("找不到录像。", path);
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
            Width = (int)(size >> 32);
            Height = (int)(size & uint.MaxValue);
            try
            {
                media.GetUINT32(MF_MT_DEFAULT_STRIDE, out uint stride);
                _stride = (int)stride;
            }
            catch (COMException) { _stride = _nv12 ? Width : -4 * Width; }
        }
        finally { Marshal.ReleaseComObject(media); }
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
                    throw new InvalidDataException("录像解码中断。");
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
        int rows = _nv12 ? Height + Height / 2 : Height;
        int stride = Math.Abs(_stride);
        int rowBytes = _nv12 ? Width : Width * 4;
        if (rows <= 0 || Width <= 0 || stride < rowBytes || (long)rows * stride > length)
            throw new InvalidDataException("不支持此录像的像素布局。");
        if (_nv12 && (Width % 2 != 0 || Height % 2 != 0))
            throw new InvalidDataException("NV12 录像宽高需要为偶数。");
        using var raw = Mat.FromPixelData(rows, Width, _nv12 ? MatType.CV_8UC1 : MatType.CV_8UC4, (nint)data, stride);
        var result = raw.CvtColor(_nv12 ? ColorConversionCodes.YUV2BGR_NV12 : ColorConversionCodes.BGRA2BGR);
        if (_stride < 0) Cv2.Flip(result, result, FlipMode.X);
        return result;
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
