using System;
using System.IO;

namespace LiteRec
{
    internal enum AudioSourceMode
    {
        None = 0,
        SystemAudio = 1,
        Microphone = 2,
        Both = 3
    }

    internal enum QualityPreset
    {
        Standard = 0,
        High = 1,
        Ultra = 2
    }

    internal class AppConfig
    {
        public int Fps { get; set; }
        public QualityPreset Quality { get; set; }
        public AudioSourceMode AudioMode { get; set; }
        public bool CaptureCursor { get; set; }
        public string OutputDirectory { get; set; }
        public string LastImageFormat { get; set; }

        public AppConfig()
        {
            Fps = 30;
            Quality = QualityPreset.High;
            AudioMode = AudioSourceMode.SystemAudio;
            CaptureCursor = true;
            OutputDirectory = "";
            LastImageFormat = "png";
        }

        private static string ConfigPath
        {
            get
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(exeDir, "config.ini");
            }
        }

        public string GetEffectiveOutputDirectory()
        {
            string dir = OutputDirectory;
            if (string.IsNullOrWhiteSpace(dir))
            {
                dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Recordings");
            }
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        public int GetBitrateForResolution(int width, int height)
        {
            double pixels = (double)width * height;
            double scale = Math.Max(0.35, pixels / (1920.0 * 1080.0));
            double fpsFactor = Fps >= 50 ? 1.45 : (Fps <= 20 ? 0.7 : 1.0);
            double baseBps;
            switch (Quality)
            {
                case QualityPreset.Standard: baseBps = 2800000; break;
                case QualityPreset.Ultra: baseBps = 10000000; break;
                default: baseBps = 5500000; break;
            }
            int result = (int)(baseBps * scale * fpsFactor);
            return Math.Max(800000, Math.Min(25000000, result));
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (!File.Exists(ConfigPath)) return cfg;
                foreach (string rawLine in File.ReadAllLines(ConfigPath))
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith(";"))
                        continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    int iv;
                    bool bv;
                    switch (key)
                    {
                        case "Fps":
                            if (int.TryParse(val, out iv) && (iv == 15 || iv == 30 || iv == 60))
                                cfg.Fps = iv;
                            break;
                        case "Quality":
                            if (int.TryParse(val, out iv) && iv >= 0 && iv <= 2)
                                cfg.Quality = (QualityPreset)iv;
                            break;
                        case "AudioMode":
                            if (int.TryParse(val, out iv) && iv >= 0 && iv <= 3)
                                cfg.AudioMode = (AudioSourceMode)iv;
                            break;
                        case "CaptureCursor":
                            if (bool.TryParse(val, out bv))
                                cfg.CaptureCursor = bv;
                            break;
                        case "OutputDirectory":
                            cfg.OutputDirectory = val;
                            break;
                        case "LastImageFormat":
                            if (!string.IsNullOrEmpty(val))
                                cfg.LastImageFormat = val.ToLowerInvariant();
                            break;
                    }
                }
            }
            catch { }
            return cfg;
        }

        public void Save()
        {
            try
            {
                string[] lines = new string[]
                {
                    "# LiteRec 绿色配置文件（删除即恢复默认，不写入注册表）",
                    "Fps=" + Fps,
                    "Quality=" + (int)Quality,
                    "AudioMode=" + (int)AudioMode,
                    "CaptureCursor=" + CaptureCursor,
                    "OutputDirectory=" + (OutputDirectory ?? ""),
                    "LastImageFormat=" + (LastImageFormat ?? "png")
                };
                File.WriteAllLines(ConfigPath, lines);
            }
            catch { }
        }
    }
}
