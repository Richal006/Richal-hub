using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace LiteRec
{
    internal sealed class ScreenRecorderEngine : IDisposable
    {
        private struct QueuedFrame
        {
            public IntPtr Buffer;
            public uint ByteLength;
            public long Timestamp100ns;
            public long Duration100ns;
        }

        private const int PoolSize = 4;

        private readonly Rectangle _captureRect;
        private readonly AppConfig _config;
        private readonly string _outputPath;

        private MediaFoundationEncoder _encoder;
        private WasapiAudioCapture _audioCapture;
        private Thread _captureThread;
        private Thread _encodeThread;
        private Stopwatch _stopwatch;

        private readonly object _queueLock = new object();
        private readonly Queue<IntPtr> _freeBuffers = new Queue<IntPtr>();
        private readonly Queue<QueuedFrame> _pendingFrames = new Queue<QueuedFrame>();
        private readonly List<IntPtr> _allBuffers = new List<IntPtr>();
        private AutoResetEvent _frameReadyEvent;

        private volatile bool _isRecording;
        private volatile bool _isPaused;
        private volatile bool _captureDone;
        private long _pausedAccumulatedTicks;
        private long _pauseStartTick;
        private long _frameCount;
        private string _lastError;

        public bool IsRecording { get { return _isRecording; } }
        public bool IsPaused { get { return _isPaused; } }
        public string OutputPath { get { return _outputPath; } }
        public long FrameCount { get { return Interlocked.Read(ref _frameCount); } }
        public string LastError { get { return _lastError; } }

        public TimeSpan Elapsed
        {
            get
            {
                if (_stopwatch == null) return TimeSpan.Zero;
                long activeTicks = GetActiveTicks();
                return TimeSpan.FromSeconds((double)activeTicks / Stopwatch.Frequency);
            }
        }

        public ScreenRecorderEngine(Rectangle captureRect, AppConfig config, string outputPath)
        {
            int w = (captureRect.Width / 2) * 2;
            int h = (captureRect.Height / 2) * 2;
            if (w < 16) w = 16;
            if (h < 16) h = 16;
            _captureRect = new Rectangle(captureRect.X, captureRect.Y, w, h);
            _config = config;
            _outputPath = outputPath;
        }

        public void Start()
        {
            if (_isRecording) return;

            int bitrate = _config.GetBitrateForResolution(_captureRect.Width, _captureRect.Height);
            bool wantAudio = _config.AudioMode != AudioSourceMode.None;

            // Create Media Foundation IMFSinkWriter on an MTA thread so both video & audio MTA threads share the same apartment
            Exception initEx = null;
            var initThread = new Thread(() =>
            {
                try
                {
                    _encoder = new MediaFoundationEncoder(
                        _outputPath,
                        _captureRect.Width,
                        _captureRect.Height,
                        _config.Fps,
                        bitrate,
                        wantAudio);
                }
                catch (Exception ex)
                {
                    initEx = ex;
                }
            });
            initThread.SetApartmentState(ApartmentState.MTA);
            initThread.Start();
            initThread.Join();
            if (initEx != null) throw initEx;

            // Pre-allocate unmanaged zero-GC frame ring pool
            int byteLength = _captureRect.Width * _captureRect.Height * 4;
            lock (_queueLock)
            {
                _freeBuffers.Clear();
                _pendingFrames.Clear();
                _allBuffers.Clear();
                for (int i = 0; i < PoolSize; i++)
                {
                    IntPtr ptr = Marshal.AllocHGlobal(byteLength);
                    _allBuffers.Add(ptr);
                    _freeBuffers.Enqueue(ptr);
                }
            }
            _frameReadyEvent = new AutoResetEvent(false);

            _stopwatch = Stopwatch.StartNew();
            _pausedAccumulatedTicks = 0;
            _isPaused = false;
            _captureDone = false;
            _isRecording = true;

            NativeMethods.timeBeginPeriod(1);

            if (wantAudio && _encoder.HasAudio)
            {
                _audioCapture = new WasapiAudioCapture(
                    _config.AudioMode,
                    (buf, len, ts, dur) => _encoder.WriteAudioSamples(buf, len, ts, dur),
                    GetActiveTimestamp100ns,
                    () => _isPaused);
                _audioCapture.Start();
            }

            _encodeThread = new Thread(VideoEncodeLoop)
            {
                IsBackground = true,
                Name = "LiteRec-Encode",
                Priority = ThreadPriority.AboveNormal
            };
            _encodeThread.SetApartmentState(ApartmentState.MTA);
            _encodeThread.Start();

            _captureThread = new Thread(VideoCaptureLoop)
            {
                IsBackground = true,
                Name = "LiteRec-Capture",
                Priority = ThreadPriority.AboveNormal
            };
            _captureThread.SetApartmentState(ApartmentState.MTA);
            _captureThread.Start();
        }

        public void TogglePause()
        {
            if (!_isRecording) return;
            if (!_isPaused)
            {
                _pauseStartTick = _stopwatch.ElapsedTicks;
                _isPaused = true;
            }
            else
            {
                _pausedAccumulatedTicks += (_stopwatch.ElapsedTicks - _pauseStartTick);
                _isPaused = false;
            }
        }

        public void Stop()
        {
            if (!_isRecording) return;
            _isRecording = false;
            _isPaused = false;

            if (_captureThread != null && _captureThread.IsAlive)
            {
                _captureThread.Join(3000);
            }
            _captureThread = null;
            _captureDone = true;

            if (_frameReadyEvent != null)
            {
                _frameReadyEvent.Set();
            }

            if (_encodeThread != null && _encodeThread.IsAlive)
            {
                _encodeThread.Join(5000);
            }
            _encodeThread = null;

            if (_audioCapture != null)
            {
                _audioCapture.Dispose();
                _audioCapture = null;
            }

            if (_encoder != null)
            {
                var enc = _encoder;
                _encoder = null;
                var finThread = new Thread(() =>
                {
                    try { enc.FinalizeRecording(); } catch { }
                    try { enc.Dispose(); } catch { }
                });
                finThread.SetApartmentState(ApartmentState.MTA);
                finThread.Start();
                finThread.Join(5000);
            }

            if (_frameReadyEvent != null)
            {
                _frameReadyEvent.Dispose();
                _frameReadyEvent = null;
            }

            lock (_queueLock)
            {
                _freeBuffers.Clear();
                _pendingFrames.Clear();
                foreach (IntPtr ptr in _allBuffers)
                {
                    if (ptr != IntPtr.Zero) Marshal.FreeHGlobal(ptr);
                }
                _allBuffers.Clear();
            }

            NativeMethods.timeEndPeriod(1);
        }

        public void Dispose()
        {
            Stop();
        }

        private long GetActiveTicks()
        {
            if (_stopwatch == null) return 0;
            long now = _isPaused ? _pauseStartTick : _stopwatch.ElapsedTicks;
            long active = now - _pausedAccumulatedTicks;
            return active < 0 ? 0 : active;
        }

        private long GetActiveTimestamp100ns()
        {
            long ticks = GetActiveTicks();
            return (long)((double)ticks * 10000000.0 / Stopwatch.Frequency);
        }

        private void VideoCaptureLoop()
        {
            IntPtr desktopDc = IntPtr.Zero;
            IntPtr memDc = IntPtr.Zero;
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldObj = IntPtr.Zero;
            IntPtr dibBits = IntPtr.Zero;

            int width = _captureRect.Width;
            int height = _captureRect.Height;
            uint byteLength = (uint)(width * height * 4);
            long frameDuration100ns = 10000000L / Math.Max(1, _config.Fps);
            double ticksPerFrame = (double)Stopwatch.Frequency / Math.Max(1, _config.Fps);

            try
            {
                desktopDc = NativeMethods.GetDC(IntPtr.Zero);
                memDc = NativeMethods.CreateCompatibleDC(desktopDc);

                var bmi = new NativeMethods.BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(NativeMethods.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = width;
                bmi.bmiHeader.biHeight = -height; // negative = top-down DIB, matches positive MF_MT_DEFAULT_STRIDE
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB
                bmi.bmiColors = new uint[1];

                hBitmap = NativeMethods.CreateDIBSection(memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out dibBits, IntPtr.Zero, 0);
                if (hBitmap == IntPtr.Zero || dibBits == IntPtr.Zero)
                {
                    _lastError = "CreateDIBSection failed.";
                    return;
                }

                oldObj = NativeMethods.SelectObject(memDc, hBitmap);
                long lastTimestamp = -1;
                double nextTargetActiveTick = 0;

                while (_isRecording)
                {
                    if (_isPaused)
                    {
                        Thread.Sleep(15);
                        nextTargetActiveTick = GetActiveTicks();
                        continue;
                    }

                    long currentActiveTick = GetActiveTicks();
                    if (currentActiveTick < nextTargetActiveTick)
                    {
                        double waitMs = (nextTargetActiveTick - currentActiveTick) * 1000.0 / Stopwatch.Frequency;
                        if (waitMs > 1.5)
                        {
                            Thread.Sleep((int)waitMs);
                        }
                        else
                        {
                            Thread.SpinWait(200);
                        }
                        continue;
                    }

                    // Advance target deadline cleanly; snap forward if severely delayed
                    nextTargetActiveTick += ticksPerFrame;
                    if (currentActiveTick - nextTargetActiveTick > ticksPerFrame * 2)
                    {
                        nextTargetActiveTick = currentActiveTick + ticksPerFrame;
                    }

                    long ts100ns = GetActiveTimestamp100ns();
                    if (ts100ns <= lastTimestamp)
                    {
                        ts100ns = lastTimestamp + 1000;
                    }
                    lastTimestamp = ts100ns;

                    // Pure SRCCOPY (without legacy CAPTUREBLT) avoids DWM layered-window stalls on Win10/11
                    NativeMethods.BitBlt(
                        memDc, 0, 0, width, height,
                        desktopDc, _captureRect.X, _captureRect.Y,
                        NativeMethods.SRCCOPY);

                    if (_config.CaptureCursor)
                    {
                        DrawCursorOnDc(memDc, _captureRect.X, _captureRect.Y);
                    }

                    IntPtr targetBuf = IntPtr.Zero;
                    lock (_queueLock)
                    {
                        if (_freeBuffers.Count > 0)
                        {
                            targetBuf = _freeBuffers.Dequeue();
                        }
                        else if (_pendingFrames.Count > 0)
                        {
                            // Recycle oldest unencoded frame so capture never stalls
                            targetBuf = _pendingFrames.Dequeue().Buffer;
                        }
                    }

                    if (targetBuf != IntPtr.Zero)
                    {
                        NativeMethods.CopyMemory(targetBuf, dibBits, byteLength);
                        lock (_queueLock)
                        {
                            _pendingFrames.Enqueue(new QueuedFrame
                            {
                                Buffer = targetBuf,
                                ByteLength = byteLength,
                                Timestamp100ns = ts100ns,
                                Duration100ns = frameDuration100ns
                            });
                        }
                        _frameReadyEvent.Set();
                    }
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
            }
            finally
            {
                _captureDone = true;
                if (_frameReadyEvent != null) _frameReadyEvent.Set();

                if (memDc != IntPtr.Zero && oldObj != IntPtr.Zero)
                    NativeMethods.SelectObject(memDc, oldObj);
                if (hBitmap != IntPtr.Zero)
                    NativeMethods.DeleteObject(hBitmap);
                if (memDc != IntPtr.Zero)
                    NativeMethods.DeleteDC(memDc);
                if (desktopDc != IntPtr.Zero)
                    NativeMethods.ReleaseDC(IntPtr.Zero, desktopDc);
            }
        }

        private void VideoEncodeLoop()
        {
            try
            {
                while (true)
                {
                    QueuedFrame frame = default(QueuedFrame);
                    bool hasFrame = false;

                    lock (_queueLock)
                    {
                        if (_pendingFrames.Count > 0)
                        {
                            frame = _pendingFrames.Dequeue();
                            hasFrame = true;
                        }
                    }

                    if (!hasFrame)
                    {
                        if (_captureDone) break;
                        _frameReadyEvent.WaitOne(20);
                        continue;
                    }

                    try
                    {
                        _encoder.WriteVideoFrame(frame.Buffer, frame.ByteLength, frame.Timestamp100ns, frame.Duration100ns);
                        Interlocked.Increment(ref _frameCount);
                    }
                    finally
                    {
                        lock (_queueLock)
                        {
                            _freeBuffers.Enqueue(frame.Buffer);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
            }
        }

        private static void DrawCursorOnDc(IntPtr memDc, int offsetX, int offsetY)
        {
            var ci = new NativeMethods.CURSORINFO();
            ci.cbSize = Marshal.SizeOf(typeof(NativeMethods.CURSORINFO));
            if (!NativeMethods.GetCursorInfo(ref ci)) return;
            if ((ci.flags & NativeMethods.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return;

            IntPtr hIcon = NativeMethods.CopyIcon(ci.hCursor);
            if (hIcon == IntPtr.Zero) return;
            try
            {
                NativeMethods.ICONINFO iconInfo;
                if (NativeMethods.GetIconInfo(hIcon, out iconInfo))
                {
                    int x = ci.ptScreenPos.X - iconInfo.xHotspot - offsetX;
                    int y = ci.ptScreenPos.Y - iconInfo.yHotspot - offsetY;
                    NativeMethods.DrawIconEx(memDc, x, y, hIcon, 0, 0, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
                    if (iconInfo.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(iconInfo.hbmColor);
                    if (iconInfo.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(iconInfo.hbmMask);
                }
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
    }
}
