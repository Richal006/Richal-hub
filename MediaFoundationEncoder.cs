using System;
using System.Runtime.InteropServices;

namespace LiteRec
{
    internal sealed class MediaFoundationEncoder : IDisposable
    {
        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_NOSOCKET = 0x1;

        // Major & Subtypes
        private static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_H264 = new Guid("34363248-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFAudioFormat_AAC = new Guid("00001610-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");

        // Attributes
        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        private static readonly Guid MF_MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        private static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        private static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");

        private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        private static readonly Guid MF_MT_AAC_PAYLOAD_TYPE = new Guid("bfbabe79-7434-4d1c-94f0-72a3b9e17188");
        private static readonly Guid MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION = new Guid("7632f0e6-9538-4d61-acda-ea29c8c14456");

        private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");
        private static readonly Guid MF_SINK_WRITER_DISABLE_THROTTLING = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
        private static readonly Guid MF_LOW_LATENCY = new Guid("9c27891a-ed7a-40e1-88e8-b22727a024ee");

        private readonly object _syncLock = new object();
        private IMFSinkWriter _sinkWriter;
        private uint _videoStreamIndex;
        private uint _audioStreamIndex;
        private bool _hasAudio;
        private bool _mfStarted;
        private bool _finalized;
        private bool _disposed;

        public bool HasAudio { get { return _hasAudio; } }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Fps { get; private set; }

        public MediaFoundationEncoder(string outputPath, int width, int height, int fps, int bitrate, bool enableAudio)
        {
            // H.264 requires even dimensions
            Width = (width / 2) * 2;
            Height = (height / 2) * 2;
            if (Width < 2) Width = 2;
            if (Height < 2) Height = 2;
            Fps = Math.Max(1, fps);

            CheckHr(MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET), "MFStartup");
            _mfStarted = true;

            IMFAttributes attrs = null;
            try
            {
                CheckHr(MFCreateAttributes(out attrs, 4), "MFCreateAttributes");
                attrs.SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1);
                attrs.SetUINT32(MF_SINK_WRITER_DISABLE_THROTTLING, 1);
                attrs.SetUINT32(MF_LOW_LATENCY, 1);

                CheckHr(MFCreateSinkWriterFromURL(outputPath, IntPtr.Zero, attrs, out _sinkWriter), "MFCreateSinkWriterFromURL");
            }
            finally
            {
                if (attrs != null) Marshal.ReleaseComObject(attrs);
            }

            ConfigureVideoStream(Width, Height, Fps, bitrate);

            if (enableAudio)
            {
                try
                {
                    ConfigureAudioStream();
                    _hasAudio = true;
                }
                catch
                {
                    _hasAudio = false;
                }
            }

            CheckHr(_sinkWriter.BeginWriting(), "IMFSinkWriter.BeginWriting");
        }

        private void ConfigureVideoStream(int width, int height, int fps, int bitrate)
        {
            IMFMediaType outType = null;
            IMFMediaType inType = null;
            try
            {
                CheckHr(MFCreateMediaType(out outType), "MFCreateMediaType(video out)");
                CheckHr(outType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video), "SetGUID video major");
                CheckHr(outType.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_H264), "SetGUID H264");
                CheckHr(outType.SetUINT32(MF_MT_AVG_BITRATE, (uint)bitrate), "SetUINT32 bitrate");
                CheckHr(outType.SetUINT32(MF_MT_INTERLACE_MODE, 2), "SetUINT32 progressive");
                CheckHr(outType.SetUINT64(MF_MT_FRAME_SIZE, PackUInt64((uint)width, (uint)height)), "SetUINT64 frame size");
                CheckHr(outType.SetUINT64(MF_MT_FRAME_RATE, PackUInt64((uint)fps, 1)), "SetUINT64 frame rate");
                CheckHr(outType.SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, PackUInt64(1, 1)), "SetUINT64 aspect ratio");

                CheckHr(_sinkWriter.AddStream(outType, out _videoStreamIndex), "AddStream(video)");

                CheckHr(MFCreateMediaType(out inType), "MFCreateMediaType(video in)");
                CheckHr(inType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video), "SetGUID video in major");
                CheckHr(inType.SetGUID(MF_MT_SUBTYPE, MFVideoFormat_RGB32), "SetGUID RGB32");
                CheckHr(inType.SetUINT32(MF_MT_INTERLACE_MODE, 2), "SetUINT32 in progressive");
                CheckHr(inType.SetUINT64(MF_MT_FRAME_SIZE, PackUInt64((uint)width, (uint)height)), "SetUINT64 in size");
                CheckHr(inType.SetUINT64(MF_MT_FRAME_RATE, PackUInt64((uint)fps, 1)), "SetUINT64 in fps");
                CheckHr(inType.SetUINT64(MF_MT_PIXEL_ASPECT_RATIO, PackUInt64(1, 1)), "SetUINT64 in aspect");
                CheckHr(inType.SetUINT32(MF_MT_DEFAULT_STRIDE, (uint)(width * 4)), "SetUINT32 stride");

                CheckHr(_sinkWriter.SetInputMediaType(_videoStreamIndex, inType, null), "SetInputMediaType(video)");
            }
            finally
            {
                if (outType != null) Marshal.ReleaseComObject(outType);
                if (inType != null) Marshal.ReleaseComObject(inType);
            }
        }

        private void ConfigureAudioStream()
        {
            IMFMediaType outType = null;
            IMFMediaType inType = null;
            try
            {
                const uint sampleRate = 48000;
                const uint channels = 2;
                const uint bitsPerSample = 16;
                const uint blockAlign = channels * (bitsPerSample / 8);
                const uint avgBytesPerSecPcm = sampleRate * blockAlign;

                CheckHr(MFCreateMediaType(out outType), "MFCreateMediaType(audio out)");
                CheckHr(outType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio), "SetGUID audio major");
                CheckHr(outType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_AAC), "SetGUID AAC");
                CheckHr(outType.SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, bitsPerSample), "AAC bits");
                CheckHr(outType.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, sampleRate), "AAC rate");
                CheckHr(outType.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, channels), "AAC channels");
                CheckHr(outType.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 16000), "AAC bitrate 128kbps");
                CheckHr(outType.SetUINT32(MF_MT_AAC_PAYLOAD_TYPE, 0), "AAC payload type");
                CheckHr(outType.SetUINT32(MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION, 0x29), "AAC profile");

                CheckHr(_sinkWriter.AddStream(outType, out _audioStreamIndex), "AddStream(audio)");

                CheckHr(MFCreateMediaType(out inType), "MFCreateMediaType(audio in)");
                CheckHr(inType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio), "PCM major");
                CheckHr(inType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM), "PCM subtype");
                CheckHr(inType.SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, bitsPerSample), "PCM bits");
                CheckHr(inType.SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, sampleRate), "PCM rate");
                CheckHr(inType.SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, channels), "PCM channels");
                CheckHr(inType.SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, blockAlign), "PCM blockAlign");
                CheckHr(inType.SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, avgBytesPerSecPcm), "PCM avgBytes");

                CheckHr(_sinkWriter.SetInputMediaType(_audioStreamIndex, inType, null), "SetInputMediaType(audio)");
            }
            finally
            {
                if (outType != null) Marshal.ReleaseComObject(outType);
                if (inType != null) Marshal.ReleaseComObject(inType);
            }
        }

        public void WriteVideoFrame(IntPtr rgb32Ptr, uint byteLength, long timestamp100ns, long duration100ns)
        {
            lock (_syncLock)
            {
                if (_disposed || _finalized || _sinkWriter == null) return;

                IMFMediaBuffer buffer = null;
                IMFSample sample = null;
                try
                {
                    CheckHr(MFCreateMemoryBuffer(byteLength, out buffer), "MFCreateMemoryBuffer(video)");
                    IntPtr destPtr;
                    uint maxLen, curLen;
                    CheckHr(buffer.Lock(out destPtr, out maxLen, out curLen), "Buffer.Lock");
                    try
                    {
                        NativeMethods.CopyMemory(destPtr, rgb32Ptr, byteLength);
                    }
                    finally
                    {
                        buffer.Unlock();
                    }
                    CheckHr(buffer.SetCurrentLength(byteLength), "Buffer.SetCurrentLength");

                    CheckHr(MFCreateSample(out sample), "MFCreateSample(video)");
                    CheckHr(sample.AddBuffer(buffer), "Sample.AddBuffer");
                    CheckHr(sample.SetSampleTime(timestamp100ns), "Sample.SetSampleTime");
                    CheckHr(sample.SetSampleDuration(duration100ns), "Sample.SetSampleDuration");

                    CheckHr(_sinkWriter.WriteSample(_videoStreamIndex, sample), "WriteSample(video)");
                }
                finally
                {
                    if (sample != null) Marshal.ReleaseComObject(sample);
                    if (buffer != null) Marshal.ReleaseComObject(buffer);
                }
            }
        }

        public void WriteAudioSamples(byte[] pcmData, int length, long timestamp100ns, long duration100ns)
        {
            if (!_hasAudio || pcmData == null || length <= 0) return;

            lock (_syncLock)
            {
                if (_disposed || _finalized || _sinkWriter == null) return;

                IMFMediaBuffer buffer = null;
                IMFSample sample = null;
                try
                {
                    CheckHr(MFCreateMemoryBuffer((uint)length, out buffer), "MFCreateMemoryBuffer(audio)");
                    IntPtr destPtr;
                    uint maxLen, curLen;
                    CheckHr(buffer.Lock(out destPtr, out maxLen, out curLen), "AudioBuffer.Lock");
                    try
                    {
                        Marshal.Copy(pcmData, 0, destPtr, length);
                    }
                    finally
                    {
                        buffer.Unlock();
                    }
                    CheckHr(buffer.SetCurrentLength((uint)length), "AudioBuffer.SetCurrentLength");

                    CheckHr(MFCreateSample(out sample), "MFCreateSample(audio)");
                    CheckHr(sample.AddBuffer(buffer), "AudioSample.AddBuffer");
                    CheckHr(sample.SetSampleTime(timestamp100ns), "AudioSample.SetSampleTime");
                    CheckHr(sample.SetSampleDuration(duration100ns), "AudioSample.SetSampleDuration");

                    _sinkWriter.WriteSample(_audioStreamIndex, sample);
                }
                finally
                {
                    if (sample != null) Marshal.ReleaseComObject(sample);
                    if (buffer != null) Marshal.ReleaseComObject(buffer);
                }
            }
        }

        public void FinalizeRecording()
        {
            lock (_syncLock)
            {
                if (_finalized || _sinkWriter == null) return;
                _finalized = true;
                try
                {
                    _sinkWriter.Finalize();
                }
                catch { }
            }
        }

        public void Dispose()
        {
            lock (_syncLock)
            {
                if (_disposed) return;
                if (!_finalized && _sinkWriter != null)
                {
                    _finalized = true;
                    try { _sinkWriter.Finalize(); } catch { }
                }
                _disposed = true;
                if (_sinkWriter != null)
                {
                    Marshal.ReleaseComObject(_sinkWriter);
                    _sinkWriter = null;
                }
                if (_mfStarted)
                {
                    _mfStarted = false;
                    try { MFShutdown(); } catch { }
                }
            }
        }

        private static ulong PackUInt64(uint high, uint low)
        {
            return ((ulong)high << 32) | low;
        }

        private static void CheckHr(int hr, string context)
        {
            if (hr < 0)
            {
                throw new COMException(string.Format("Media Foundation error in {0}: 0x{1:X8}", context, hr), hr);
            }
        }

        // --- P/Invoke ---
        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint dwFlags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IMFMediaBuffer ppBuffer);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateSample(out IMFSample ppIMFSample);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSinkWriterFromURL(
            [MarshalAs(UnmanagedType.LPWStr)] string pwszOutputURL,
            IntPtr pByteStream,
            IMFAttributes pAttributes,
            out IMFSinkWriter ppSinkWriter);

        // --- COM Interfaces ---
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFAttributes
        {
            [PreserveSig] int GetItem([In] ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType([In] ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem([In] ref Guid guidKey, IntPtr value, out bool pbResult);
            [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble([In] ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem([In] ref Guid guidKey, IntPtr value);
            [PreserveSig] int DeleteItem([In] ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble([In] ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
            [PreserveSig] int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IMFAttributes pDest);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            // IMFAttributes (30 slots)
            [PreserveSig] int GetItem([In] ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType([In] ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem([In] ref Guid guidKey, IntPtr value, out bool pbResult);
            [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble([In] ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem([In] ref Guid guidKey, IntPtr value);
            [PreserveSig] int DeleteItem([In] ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble([In] ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
            [PreserveSig] int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IMFAttributes pDest);

            // IMFMediaType
            [PreserveSig] int GetMajorType(out Guid pguidMajorType);
            [PreserveSig] int IsCompressedFormat(out bool pfCompressed);
            [PreserveSig] int IsEqual(IMFMediaType pIMediaType, out uint pdwFlags);
            [PreserveSig] int GetRepresentation(Guid guidRepresentation, out IntPtr ppvRepresentation);
            [PreserveSig] int FreeRepresentation(Guid guidRepresentation, IntPtr pvRepresentation);
        }

        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
            [PreserveSig] int Unlock();
            [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
            [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
            [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            // IMFAttributes (30 slots)
            [PreserveSig] int GetItem([In] ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType([In] ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem([In] ref Guid guidKey, IntPtr value, out bool pbResult);
            [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
            [PreserveSig] int GetUINT32([In] ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64([In] ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble([In] ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID([In] ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength([In] ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString([In] ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] int GetAllocatedString([In] ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize([In] ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob([In] ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown([In] ref Guid guidKey, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem([In] ref Guid guidKey, IntPtr value);
            [PreserveSig] int DeleteItem([In] ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32([In] ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64([In] ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble([In] ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID([In] ref Guid guidKey, [In] ref Guid guidValue);
            [PreserveSig] int SetString([In] ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob([In] ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown([In] ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IMFAttributes pDest);

            // IMFSample
            [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
            [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
            [PreserveSig] int GetSampleTime(out long phnsSampleTime);
            [PreserveSig] int SetSampleTime(long hnsSampleTime);
            [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
            [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
            [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
            [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
            [PreserveSig] int AddBuffer(IMFMediaBuffer pBuffer);
            [PreserveSig] int RemoveBufferByIndex(uint dwIndex);
            [PreserveSig] int RemoveAllBuffers();
            [PreserveSig] int GetTotalLength(out uint pcbTotalLength);
            [PreserveSig] int CopyToBuffer(IMFMediaBuffer pBuffer);
        }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSinkWriter
        {
            [PreserveSig] int AddStream(IMFMediaType pTargetMediaType, out uint pdwStreamIndex);
            [PreserveSig] int SetInputMediaType(uint dwStreamIndex, IMFMediaType pInputMediaType, IMFAttributes pEncodingParameters);
            [PreserveSig] int BeginWriting();
            [PreserveSig] int WriteSample(uint dwStreamIndex, IMFSample pSample);
            [PreserveSig] int SendStreamTick(uint dwStreamIndex, long llTimestamp);
            [PreserveSig] int PlaceMarker(uint dwStreamIndex, IntPtr pvContext);
            [PreserveSig] int NotifyEndOfSegment(uint dwStreamIndex);
            [PreserveSig] int Flush(uint dwStreamIndex);
            [PreserveSig] int Finalize();
            [PreserveSig] int GetServiceForStream(uint dwStreamIndex, [In] ref Guid guidService, [In] ref Guid riid, out IntPtr ppvObject);
            [PreserveSig] int GetStatistics(uint dwStreamIndex, IntPtr pStats);
        }
    }
}
