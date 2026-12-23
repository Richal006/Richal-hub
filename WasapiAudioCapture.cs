using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace LiteRec
{
    internal sealed class WasapiAudioCapture : IDisposable
    {
        private const int eRender = 0;
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
        private const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
        private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
        private const uint CLSCTX_ALL = 23;

        private static readonly Guid CLSID_MMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

        private const int SampleRate = 48000;
        private const int Channels = 2;
        private const int BitsPerSample = 16;
        private const int BytesPerFrame = Channels * (BitsPerSample / 8); // 4

        private sealed class SingleStream : IDisposable
        {
            public IAudioClient Client;
            public IAudioCaptureClient Capture;
            public readonly Queue<byte> Buffer = new Queue<byte>();

            public void ReadAvailable()
            {
                if (Capture == null) return;
                uint packetFrames;
                while (Capture.GetNextPacketSize(out packetFrames) == 0 && packetFrames > 0)
                {
                    IntPtr dataPtr;
                    uint framesRead;
                    uint flags;
                    ulong devPos, qpcPos;
                    if (Capture.GetBuffer(out dataPtr, out framesRead, out flags, out devPos, out qpcPos) != 0)
                        break;

                    try
                    {
                        int byteCount = (int)framesRead * BytesPerFrame;
                        if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero)
                        {
                            for (int i = 0; i < byteCount; i++) Buffer.Enqueue(0);
                        }
                        else
                        {
                            byte[] temp = new byte[byteCount];
                            Marshal.Copy(dataPtr, temp, 0, byteCount);
                            for (int i = 0; i < byteCount; i++) Buffer.Enqueue(temp[i]);
                        }
                    }
                    finally
                    {
                        Capture.ReleaseBuffer(framesRead);
                    }
                }
            }

            public void Dispose()
            {
                try { if (Client != null) Client.Stop(); } catch { }
                if (Capture != null) { Marshal.ReleaseComObject(Capture); Capture = null; }
                if (Client != null) { Marshal.ReleaseComObject(Client); Client = null; }
            }
        }

        private readonly AudioSourceMode _mode;
        private readonly Action<byte[], int, long, long> _onSamples;
        private readonly Func<long> _getTimestamp100ns;
        private readonly Func<bool> _isPaused;
        private Thread _thread;
        private volatile bool _running;

        public WasapiAudioCapture(
            AudioSourceMode mode,
            Action<byte[], int, long, long> onSamples,
            Func<long> getTimestamp100ns,
            Func<bool> isPaused)
        {
            _mode = mode;
            _onSamples = onSamples;
            _getTimestamp100ns = getTimestamp100ns;
            _isPaused = isPaused;
        }

        public void Start()
        {
            if (_mode == AudioSourceMode.None) return;
            _running = true;
            _thread = new Thread(CaptureLoop)
            {
                IsBackground = true,
                Name = "LiteRec-Audio",
                Priority = ThreadPriority.AboveNormal
            };
            _thread.SetApartmentState(ApartmentState.MTA);
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(1500);
            }
            _thread = null;
        }

        public void Dispose()
        {
            Stop();
        }

        private void CaptureLoop()
        {
            SingleStream sysStream = null;
            SingleStream micStream = null;
            try
            {
                if (_mode == AudioSourceMode.SystemAudio || _mode == AudioSourceMode.Both)
                {
                    sysStream = TryOpenStream(true);
                }
                if (_mode == AudioSourceMode.Microphone || _mode == AudioSourceMode.Both)
                {
                    micStream = TryOpenStream(false);
                }

                if (sysStream == null && micStream == null) return;

                // 20ms chunks at 48kHz stereo 16-bit = 960 frames = 3840 bytes
                const int chunkFrames = 960;
                const int chunkBytes = chunkFrames * BytesPerFrame;
                const long chunkDuration100ns = 200000; // 20ms
                byte[] outBuf = new byte[chunkBytes];
                long nextAudioTs100ns = 0;

                while (_running)
                {
                    if (sysStream != null) sysStream.ReadAvailable();
                    if (micStream != null) micStream.ReadAvailable();

                    if (_isPaused())
                    {
                        if (sysStream != null) sysStream.Buffer.Clear();
                        if (micStream != null) micStream.Buffer.Clear();
                        Thread.Sleep(15);
                        continue;
                    }

                    long nowTs100ns = _getTimestamp100ns();
                    // Emit continuous, strictly monotonic 20ms chunks synced to the active recording clock.
                    // When WASAPI loopback is silent (no active playback), zero-fill so the MP4 muxer never stalls waiting for audio!
                    int emittedThisCycle = 0;
                    while (_running && !_isPaused() && nextAudioTs100ns + chunkDuration100ns <= nowTs100ns && emittedThisCycle < 5)
                    {
                        bool hasSys = sysStream != null && sysStream.Buffer.Count >= chunkBytes;
                        bool hasMic = micStream != null && micStream.Buffer.Count >= chunkBytes;

                        if (hasSys && hasMic)
                        {
                            for (int i = 0; i < chunkBytes; i += 2)
                            {
                                int s1 = (short)(sysStream.Buffer.Dequeue() | (sysStream.Buffer.Dequeue() << 8));
                                int s2 = (short)(micStream.Buffer.Dequeue() | (micStream.Buffer.Dequeue() << 8));
                                int mixed = s1 + s2;
                                if (mixed > 32767) mixed = 32767;
                                else if (mixed < -32768) mixed = -32768;
                                outBuf[i] = (byte)(mixed & 0xFF);
                                outBuf[i + 1] = (byte)((mixed >> 8) & 0xFF);
                            }
                        }
                        else if (hasSys)
                        {
                            for (int i = 0; i < chunkBytes; i++) outBuf[i] = sysStream.Buffer.Dequeue();
                        }
                        else if (hasMic)
                        {
                            for (int i = 0; i < chunkBytes; i++) outBuf[i] = micStream.Buffer.Dequeue();
                        }
                        else
                        {
                            Array.Clear(outBuf, 0, chunkBytes);
                        }

                        _onSamples(outBuf, chunkBytes, nextAudioTs100ns, chunkDuration100ns);
                        nextAudioTs100ns += chunkDuration100ns;
                        emittedThisCycle++;
                    }

                    // Prevent unbounded queue backlog if a device bursts slightly faster than wall clock
                    int maxQueuedBytes = chunkBytes * 6;
                    if (sysStream != null)
                    {
                        while (sysStream.Buffer.Count > maxQueuedBytes) sysStream.Buffer.Dequeue();
                    }
                    if (micStream != null)
                    {
                        while (micStream.Buffer.Count > maxQueuedBytes) micStream.Buffer.Dequeue();
                    }

                    Thread.Sleep(8);
                }
            }
            catch
            {
                // Graceful fallback: video recording continues without audio
            }
            finally
            {
                if (sysStream != null) sysStream.Dispose();
                if (micStream != null) micStream.Dispose();
            }
        }

        private static SingleStream TryOpenStream(bool loopback)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            IntPtr wfxPtr = IntPtr.Zero;

            try
            {
                Type enumType = Type.GetTypeFromCLSID(CLSID_MMDeviceEnumerator);
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(enumType);

                int flow = loopback ? eRender : eCapture;
                if (enumerator.GetDefaultAudioEndpoint(flow, eConsole, out device) != 0 || device == null)
                    return null;

                Guid iidClient = IID_IAudioClient;
                object clientObj;
                if (device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out clientObj) != 0)
                    return null;
                client = (IAudioClient)clientObj;

                var wfx = new WAVEFORMATEX
                {
                    wFormatTag = 1, // WAVE_FORMAT_PCM
                    nChannels = (ushort)Channels,
                    nSamplesPerSec = (uint)SampleRate,
                    wBitsPerSample = (ushort)BitsPerSample,
                    nBlockAlign = (ushort)BytesPerFrame,
                    nAvgBytesPerSec = (uint)(SampleRate * BytesPerFrame),
                    cbSize = 0
                };

                wfxPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WAVEFORMATEX)));
                Marshal.StructureToPtr(wfx, wfxPtr, false);

                uint flags = AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
                if (loopback) flags |= AUDCLNT_STREAMFLAGS_LOOPBACK;

                long bufferDuration = 10000000; // 1 second
                int hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, bufferDuration, 0, wfxPtr, IntPtr.Zero);
                if (hr < 0) return null;

                Guid iidCap = IID_IAudioCaptureClient;
                object capObj;
                if (client.GetService(ref iidCap, out capObj) != 0) return null;
                capture = (IAudioCaptureClient)capObj;

                if (client.Start() < 0) return null;

                var result = new SingleStream { Client = client, Capture = capture };
                client = null;
                capture = null;
                return result;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (wfxPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(wfxPtr);
                if (capture != null) Marshal.ReleaseComObject(capture);
                if (client != null) Marshal.ReleaseComObject(client);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate([In] ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IntPtr ppProperties);
            [PreserveSig] int GetId(out IntPtr ppstrId);
            [PreserveSig] int GetState(out uint pdwState);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
            [PreserveSig] int GetStreamLatency(out long phnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService([In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            [PreserveSig] int ReleaseBuffer(uint numFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }
    }
}
