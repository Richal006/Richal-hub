using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("LiteRec 轻录")]
[assembly: AssemblyDescription("Ultra-lightweight portable Windows screen recorder & color-accurate screenshot tool")]
[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyFileVersion("2.0.0.0")]

namespace LiteRec
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            NativeMethods.EnableDpiAwareness();

            // Built-in headless self-test mode: LiteRec.exe --selftest <seconds> <output.mp4>
            if (args != null && args.Length >= 3 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                int sec;
                if (!int.TryParse(args[1], out sec) || sec < 1) sec = 2;
                string outFile = args[2];
                var cfg = new AppConfig { Fps = 30, Quality = QualityPreset.High, AudioMode = AudioSourceMode.None, CaptureCursor = true };
                Rectangle rect = new Rectangle(0, 0, 640, 360);
                using (var engine = new ScreenRecorderEngine(rect, cfg, outFile))
                {
                    engine.Start();
                    Thread.Sleep(sec * 1000);
                    engine.Stop();
                    if (!string.IsNullOrEmpty(engine.LastError))
                    {
                        Console.Error.WriteLine("SELFTEST_ERROR: " + engine.LastError);
                        return 2;
                    }
                    Console.WriteLine("SELFTEST_OK frames=" + engine.FrameCount + " file=" + outFile);
                    return engine.FrameCount > 0 ? 0 : 3;
                }
            }

            // Built-in screenshot color-fidelity self-test: LiteRec.exe --shot-selftest <out.png> <out.jpg>
            if (args != null && args.Length >= 3 && string.Equals(args[0], "--shot-selftest", StringComparison.OrdinalIgnoreCase))
            {
                Rectangle r = new Rectangle(0, 0, 320, 180);
                using (var bmp = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
                    ImageExportHelper.SaveWithColorFidelity(bmp, args[1], r);
                    ImageExportHelper.SaveWithColorFidelity(bmp, args[2], r);
                }
                return 0;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "LiteRec_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("LiteRec 轻录已经在运行中，请查看桌面悬浮条或右下角系统托盘。", "LiteRec 轻录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new FloatingToolbarForm());
                return 0;
            }
        }
    }
}
