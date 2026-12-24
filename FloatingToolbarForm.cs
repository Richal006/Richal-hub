using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace LiteRec
{
    internal sealed class FloatingToolbarForm : Form
    {
        private const int HOTKEY_PAUSE = 1001;
        private const int HOTKEY_STOP = 1002;
        private const int HOTKEY_SELECT = 1003;
        private const int HOTKEY_SCREENSHOT = 1004;

        private readonly AppConfig _config;
        private ScreenRecorderEngine _engine;
        private RecordingBorderForm _borderForm;
        private string _lastSavedFile;

        private readonly Panel _idlePanel;
        private readonly Panel _recPanel;
        private readonly Panel _settingsPanel;

        private readonly Label _lblStatusDot;
        private readonly Label _lblTimer;
        private readonly Button _btnPause;

        private readonly ComboBox _cmbFps;
        private readonly ComboBox _cmbQuality;
        private readonly ComboBox _cmbAudio;
        private readonly CheckBox _chkCursor;
        private readonly TextBox _txtOutDir;

        private readonly Timer _uiTimer;
        private readonly NotifyIcon _trayIcon;
        private bool _settingsOpen;
        private bool _blinkState;

        public FloatingToolbarForm()
        {
            _config = AppConfig.Load();

            Text = "LiteRec 轻录";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = true;
            BackColor = Color.FromArgb(24, 24, 30);
            ForeColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9f);
            Size = new Size(368, 48);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + 28);

            // Allow dragging by empty bar area
            MouseDown += DragWindow_MouseDown;

            // --- Idle Toolbar Panel ---
            _idlePanel = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.Transparent };
            _idlePanel.MouseDown += DragWindow_MouseDown;

            var lblBrand = new Label
            {
                Text = "● 轻录",
                ForeColor = Color.FromArgb(56, 189, 248),
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(12, 15)
            };
            lblBrand.MouseDown += DragWindow_MouseDown;

            var btnRegion = CreateFlatButton("窗选/区域", new Point(74, 9), new Size(88, 30), Color.FromArgb(220, 38, 38));
            btnRegion.Click += (s, e) => StartRegionSelection(SelectionAction.RecordVideo);

            var btnFull = CreateFlatButton("全屏", new Point(168, 9), new Size(54, 30), Color.FromArgb(55, 65, 81));
            btnFull.Click += (s, e) => StartRecording(Screen.FromControl(this).Bounds);

            var btnSettings = CreateFlatButton("设置", new Point(228, 9), new Size(52, 30), Color.FromArgb(55, 65, 81));
            btnSettings.Click += (s, e) => ToggleSettingsPanel();

            var btnMin = CreateFlatButton("—", new Point(286, 9), new Size(34, 30), Color.FromArgb(39, 39, 48));
            btnMin.Click += (s, e) => HideToTray();

            var btnClose = CreateFlatButton("✕", new Point(324, 9), new Size(34, 30), Color.FromArgb(39, 39, 48));
            btnClose.Click += (s, e) => Close();

            _idlePanel.Controls.AddRange(new Control[] { lblBrand, btnRegion, btnFull, btnSettings, btnMin, btnClose });

            // --- Recording Toolbar Panel ---
            _recPanel = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.Transparent, Visible = false };
            _recPanel.MouseDown += DragWindow_MouseDown;

            _lblStatusDot = new Label
            {
                Text = "●",
                ForeColor = Color.FromArgb(239, 68, 68),
                Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(12, 11)
            };
            _lblStatusDot.MouseDown += DragWindow_MouseDown;

            _lblTimer = new Label
            {
                Text = "00:00:00",
                ForeColor = Color.White,
                Font = new Font("Consolas", 12f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(36, 14)
            };
            _lblTimer.MouseDown += DragWindow_MouseDown;

            _btnPause = CreateFlatButton("暂停 (F9)", new Point(146, 9), new Size(92, 30), Color.FromArgb(217, 119, 6));
            _btnPause.Click += (s, e) => TogglePause();

            var btnStop = CreateFlatButton("■ 停止 (F10)", new Point(244, 9), new Size(112, 30), Color.FromArgb(220, 38, 38));
            btnStop.Click += (s, e) => StopRecording();

            _recPanel.Controls.AddRange(new Control[] { _lblStatusDot, _lblTimer, _btnPause, btnStop });

            // --- Collapsible Settings Panel ---
            _settingsPanel = new Panel
            {
                Location = new Point(0, 48),
                Size = new Size(368, 178),
                BackColor = Color.FromArgb(32, 33, 42),
                Visible = false
            };

            AddSettingLabel("帧率：", 14, 14);
            _cmbFps = CreateComboBox(new Point(74, 10), 96, new[] { "15 FPS", "30 FPS", "60 FPS" });
            _cmbFps.SelectedIndex = _config.Fps == 15 ? 0 : (_config.Fps == 60 ? 2 : 1);
            _cmbFps.SelectedIndexChanged += (s, e) => { _config.Fps = _cmbFps.SelectedIndex == 0 ? 15 : (_cmbFps.SelectedIndex == 2 ? 60 : 30); _config.Save(); };

            AddSettingLabel("画质：", 188, 14);
            _cmbQuality = CreateComboBox(new Point(244, 10), 108, new[] { "标清", "高清", "原画" });
            _cmbQuality.SelectedIndex = (int)_config.Quality;
            _cmbQuality.SelectedIndexChanged += (s, e) => { _config.Quality = (QualityPreset)_cmbQuality.SelectedIndex; _config.Save(); };

            AddSettingLabel("音频：", 14, 52);
            _cmbAudio = CreateComboBox(new Point(74, 48), 152, new[] { "无声", "系统声音", "麦克风", "系统+麦克风" });
            _cmbAudio.SelectedIndex = (int)_config.AudioMode;
            _cmbAudio.SelectedIndexChanged += (s, e) => { _config.AudioMode = (AudioSourceMode)_cmbAudio.SelectedIndex; _config.Save(); };

            _chkCursor = new CheckBox
            {
                Text = "录制光标",
                Checked = _config.CaptureCursor,
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(244, 51)
            };
            _chkCursor.CheckedChanged += (s, e) => { _config.CaptureCursor = _chkCursor.Checked; _config.Save(); };

            AddSettingLabel("默认目录：", 14, 92);
            _txtOutDir = new TextBox
            {
                Text = _config.GetEffectiveOutputDirectory(),
                ReadOnly = true,
                BackColor = Color.FromArgb(46, 48, 60),
                ForeColor = Color.LightGray,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(82, 89),
                Width = 206
            };
            var btnBrowse = CreateFlatButton("浏览", new Point(294, 88), new Size(58, 25), Color.FromArgb(55, 65, 81));
            btnBrowse.Click += (s, e) => ChooseOutputDirectory();

            var btnOpenDir = CreateFlatButton("打开默认文件夹", new Point(14, 130), new Size(124, 30), Color.FromArgb(55, 65, 81));
            btnOpenDir.Click += (s, e) => OpenOutputDirectory();

            var lblHint = new Label
            {
                Text = "Ctrl+Shift+R/A 窗选 | F9 暂停 | F10 停止",
                ForeColor = Color.FromArgb(156, 163, 175),
                Font = new Font("Microsoft YaHei UI", 7.6f),
                AutoSize = true,
                Location = new Point(144, 138)
            };

            _settingsPanel.Controls.AddRange(new Control[]
            {
                _cmbFps, _cmbQuality, _cmbAudio, _chkCursor,
                _txtOutDir, btnBrowse, btnOpenDir, lblHint
            });

            Controls.Add(_settingsPanel);
            Controls.Add(_recPanel);
            Controls.Add(_idlePanel);

            // --- Timer ---
            _uiTimer = new Timer { Interval = 250 };
            _uiTimer.Tick += UiTimer_Tick;

            // --- System Tray ---
            _trayIcon = new NotifyIcon
            {
                Icon = CreateAppIcon(),
                Text = "LiteRec 轻录（绿色录屏）",
                Visible = true
            };
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("窗选/区域（截屏或录屏） (Ctrl+Shift+R)", null, (s, e) => StartRegionSelection(SelectionAction.RecordVideo));
            trayMenu.Items.Add("全屏录屏", null, (s, e) => StartRecording(Screen.PrimaryScreen.Bounds));
            trayMenu.Items.Add("-");
            trayMenu.Items.Add("显示主悬浮条", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add("打开录像文件夹", null, (s, e) => OpenOutputDirectory());
            trayMenu.Items.Add("-");
            trayMenu.Items.Add("退出", null, (s, e) => Close());
            _trayIcon.ContextMenuStrip = trayMenu;
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
            _trayIcon.BalloonTipClicked += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastSavedFile) && File.Exists(_lastSavedFile))
                {
                    try { Process.Start("explorer.exe", "/select,\"" + _lastSavedFile + "\""); } catch { }
                }
            };

            Icon = _trayIcon.Icon;
        }

        private void AddSettingLabel(string text, int x, int y)
        {
            _settingsPanel.Controls.Add(new Label
            {
                Text = text,
                ForeColor = Color.FromArgb(209, 213, 219),
                AutoSize = true,
                Location = new Point(x, y)
            });
        }

        private static ComboBox CreateComboBox(Point loc, int width, string[] items)
        {
            var cmb = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 48, 60),
                ForeColor = Color.White,
                Location = loc,
                Width = width
            };
            cmb.Items.AddRange(items);
            return cmb;
        }

        private static Button CreateFlatButton(string text, Point loc, Size size, Color bg)
        {
            var btn = new Button
            {
                Text = text,
                Location = loc,
                Size = size,
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = ControlPaint.Light(bg, 0.15f);
            return btn;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.ExcludeWindowFromCapture(Handle);
            NativeMethods.RegisterHotKey(Handle, HOTKEY_PAUSE, NativeMethods.MOD_NONE, (uint)Keys.F9);
            NativeMethods.RegisterHotKey(Handle, HOTKEY_STOP, NativeMethods.MOD_NONE, (uint)Keys.F10);
            NativeMethods.RegisterHotKey(Handle, HOTKEY_SELECT, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, (uint)Keys.R);
            NativeMethods.RegisterHotKey(Handle, HOTKEY_SCREENSHOT, NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, (uint)Keys.A);
            ApplyRoundedRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyRoundedRegion();
        }

        private void ApplyRoundedRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (var path = new GraphicsPath())
            {
                int r = 10;
                path.AddArc(0, 0, r, r, 180, 90);
                path.AddArc(Width - r, 0, r, r, 270, 90);
                path.AddArc(Width - r, Height - r, r, r, 0, 90);
                path.AddArc(0, Height - r, r, r, 90, 90);
                path.CloseFigure();
                Region = new Region(path);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_PAUSE && _engine != null && _engine.IsRecording)
                    TogglePause();
                else if (id == HOTKEY_STOP && _engine != null && _engine.IsRecording)
                    StopRecording();
                else if (id == HOTKEY_SELECT && (_engine == null || !_engine.IsRecording))
                    StartRegionSelection(SelectionAction.RecordVideo);
                else if (id == HOTKEY_SCREENSHOT && (_engine == null || !_engine.IsRecording))
                    StartRegionSelection(SelectionAction.SaveScreenshot);
            }
            base.WndProc(ref m);
        }

        private void DragWindow_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, NativeMethods.HT_CAPTION, IntPtr.Zero);
            }
        }

        private void ToggleSettingsPanel()
        {
            _settingsOpen = !_settingsOpen;
            _settingsPanel.Visible = _settingsOpen;
            Height = _settingsOpen ? 48 + _settingsPanel.Height : 48;
        }

        private void StartRegionSelection(SelectionAction defaultAction)
        {
            if (_engine != null && _engine.IsRecording) return;

            bool wasVisible = Visible;
            Hide();
            Application.DoEvents();
            System.Threading.Thread.Sleep(60); // let toolbar disappear cleanly before snapshot

            Rectangle chosen = Rectangle.Empty;
            SelectionAction action = SelectionAction.None;
            Bitmap shotBmp = null;

            using (var overlay = new SelectionOverlayForm(Handle, defaultAction))
            {
                if (overlay.ShowDialog() == DialogResult.OK)
                {
                    chosen = overlay.SelectedScreenRect;
                    action = overlay.ChosenAction;
                    shotBmp = overlay.CapturedBitmap;
                }
            }

            if (wasVisible || action == SelectionAction.RecordVideo)
            {
                Show();
                Activate();
            }

            if (action == SelectionAction.RecordVideo && !chosen.IsEmpty)
            {
                StartRecording(chosen);
            }
            else if (action == SelectionAction.SaveScreenshot && shotBmp != null)
            {
                using (shotBmp)
                {
                    PromptSaveScreenshot(shotBmp, chosen);
                }
            }
            else if (action == SelectionAction.CopyScreenshot && shotBmp != null)
            {
                using (shotBmp)
                {
                    try
                    {
                        Clipboard.SetImage(shotBmp);
                        _trayIcon.BalloonTipTitle = "截屏已复制到剪贴板";
                        _trayIcon.BalloonTipText = string.Format("尺寸: {0} × {1}（可直接 Ctrl+V 粘贴）", shotBmp.Width, shotBmp.Height);
                        _trayIcon.ShowBalloonTip(2500);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("复制到剪贴板失败：\n" + ex.Message, "LiteRec 轻录", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void PromptSaveScreenshot(Bitmap bitmap, Rectangle sourceRect)
        {
            string defaultDir = _config.GetEffectiveOutputDirectory();
            string ext = string.IsNullOrWhiteSpace(_config.LastImageFormat) ? "png" : _config.LastImageFormat;
            string defaultName = "Shot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "." + ext;

            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "保存截屏图片（自动保留色彩配置）";
                dlg.Filter = ImageExportHelper.SaveFilter;
                dlg.FilterIndex = ImageExportHelper.FilterIndexFromExt(ext);
                dlg.DefaultExt = ext;
                dlg.AddExtension = true;
                dlg.InitialDirectory = defaultDir;
                dlg.FileName = defaultName;
                dlg.OverwritePrompt = true;

                bool prevTopMost = TopMost;
                TopMost = false;
                DialogResult dr;
                try
                {
                    dr = dlg.ShowDialog(this);
                }
                finally
                {
                    TopMost = prevTopMost;
                }

                if (dr == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                {
                    try
                    {
                        string dest = dlg.FileName;
                        string destDir = Path.GetDirectoryName(dest);
                        if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                            Directory.CreateDirectory(destDir);

                        ImageExportHelper.SaveWithColorFidelity(bitmap, dest, sourceRect);

                        string chosenExt = (Path.GetExtension(dest) ?? "").TrimStart('.').ToLowerInvariant();
                        if (string.IsNullOrEmpty(chosenExt))
                            chosenExt = ImageExportHelper.ExtFromFilterIndex(dlg.FilterIndex);
                        _config.LastImageFormat = chosenExt;
                        _config.Save();

                        _lastSavedFile = dest;
                        var fi = new FileInfo(dest);
                        double kb = fi.Length / 1024.0;
                        _trayIcon.BalloonTipTitle = "截屏已保存（点击定位文件）";
                        _trayIcon.BalloonTipText = string.Format("{0}\n尺寸: {1} × {2} | 大小: {3:0.0} KB", fi.Name, bitmap.Width, bitmap.Height, kb);
                        _trayIcon.ShowBalloonTip(3500);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("保存截屏失败：\n" + ex.Message, "LiteRec 轻录", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void StartRecording(Rectangle captureRect)
        {
            if (_engine != null && _engine.IsRecording) return;

            try
            {
                if (_settingsOpen) ToggleSettingsPanel();

                string tempFile = Path.Combine(Path.GetTempPath(), "LiteRec_tmp_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".mp4");

                _engine = new ScreenRecorderEngine(captureRect, _config, tempFile);
                _engine.Start();

                _borderForm = new RecordingBorderForm(captureRect);
                _borderForm.Show();

                _idlePanel.Visible = false;
                _recPanel.Visible = true;
                _btnPause.Text = "暂停 (F9)";
                _lblTimer.Text = "00:00:00";
                Show();
                _uiTimer.Start();
            }
            catch (Exception ex)
            {
                CleanupRecordingUi();
                MessageBox.Show("启动录制失败：\n" + ex.Message, "LiteRec 轻录", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void TogglePause()
        {
            if (_engine == null || !_engine.IsRecording) return;
            _engine.TogglePause();
            bool paused = _engine.IsPaused;
            _btnPause.Text = paused ? "继续 (F9)" : "暂停 (F9)";
            _lblStatusDot.ForeColor = paused ? Color.FromArgb(245, 158, 11) : Color.FromArgb(239, 68, 68);
            if (_borderForm != null) _borderForm.SetPaused(paused);
        }

        private void StopRecording()
        {
            if (_engine == null) return;
            _uiTimer.Stop();

            string tempPath = _engine.OutputPath;
            long frames = 0;
            string err = null;
            try
            {
                _engine.Stop();
                frames = _engine.FrameCount;
                err = _engine.LastError;
            }
            finally
            {
                _engine.Dispose();
                _engine = null;
                CleanupRecordingUi();
            }

            if (!string.IsNullOrEmpty(err))
            {
                MessageBox.Show("录制过程中出现提示：\n" + err, "LiteRec 轻录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            if (File.Exists(tempPath))
            {
                PromptSaveRecording(tempPath, frames);
            }
        }

        private void PromptSaveRecording(string tempPath, long frames)
        {
            string defaultDir = _config.GetEffectiveOutputDirectory();
            string defaultName = "Rec_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".mp4";

            while (true)
            {
                using (var dlg = new SaveFileDialog())
                {
                    dlg.Title = "保存录屏文件";
                    dlg.Filter = "MP4 视频文件 (*.mp4)|*.mp4";
                    dlg.DefaultExt = "mp4";
                    dlg.AddExtension = true;
                    dlg.InitialDirectory = defaultDir;
                    dlg.FileName = defaultName;
                    dlg.OverwritePrompt = true;

                    bool prevTopMost = TopMost;
                    TopMost = false;
                    DialogResult dr;
                    try
                    {
                        dr = dlg.ShowDialog(this);
                    }
                    finally
                    {
                        TopMost = prevTopMost;
                    }

                    if (dr == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.FileName))
                    {
                        try
                        {
                            string dest = dlg.FileName;
                            string destDir = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                                Directory.CreateDirectory(destDir);
                            if (File.Exists(dest))
                                File.Delete(dest);

                            try
                            {
                                File.Move(tempPath, dest);
                            }
                            catch
                            {
                                File.Copy(tempPath, dest, true);
                                try { File.Delete(tempPath); } catch { }
                            }

                            _lastSavedFile = dest;
                            var fi = new FileInfo(dest);
                            double mb = fi.Length / (1024.0 * 1024.0);
                            _trayIcon.BalloonTipTitle = "录制已保存（点击定位文件）";
                            _trayIcon.BalloonTipText = string.Format("{0}\n大小: {1:0.00} MB | 共 {2} 帧", fi.Name, mb, frames);
                            _trayIcon.ShowBalloonTip(4000);
                            return;
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show("保存文件失败，请换一个路径重试：\n" + ex.Message, "LiteRec 轻录", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            continue;
                        }
                    }
                    else
                    {
                        DialogResult discard = MessageBox.Show(
                            "确定放弃保存本次录屏吗？\n选择「否」将重新打开保存窗口。",
                            "LiteRec 轻录",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question);
                        if (discard == DialogResult.Yes)
                        {
                            try { File.Delete(tempPath); } catch { }
                            return;
                        }
                    }
                }
            }
        }

        private void CleanupRecordingUi()
        {
            if (_borderForm != null)
            {
                _borderForm.Close();
                _borderForm.Dispose();
                _borderForm = null;
            }
            _recPanel.Visible = false;
            _idlePanel.Visible = true;
        }

        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_engine == null || !_engine.IsRecording) return;
            TimeSpan ts = _engine.Elapsed;
            _lblTimer.Text = string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);

            if (!_engine.IsPaused)
            {
                _blinkState = !_blinkState;
                _lblStatusDot.ForeColor = _blinkState ? Color.FromArgb(239, 68, 68) : Color.FromArgb(127, 29, 29);
            }
        }

        private void ChooseOutputDirectory()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择录屏文件保存目录";
                dlg.SelectedPath = _config.GetEffectiveOutputDirectory();
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _config.OutputDirectory = dlg.SelectedPath;
                    _config.Save();
                    _txtOutDir.Text = _config.GetEffectiveOutputDirectory();
                }
            }
        }

        private void OpenOutputDirectory()
        {
            try
            {
                Process.Start("explorer.exe", _config.GetEffectiveOutputDirectory());
            }
            catch { }
        }

        private void HideToTray()
        {
            Hide();
            _trayIcon.BalloonTipTitle = "LiteRec 轻录已在托盘运行";
            _trayIcon.BalloonTipText = "按 Ctrl+Shift+R 可随时框选录屏，双击托盘图标恢复悬浮条。";
            _trayIcon.ShowBalloonTip(2500);
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private static Icon CreateAppIcon()
        {
            try
            {
                Icon associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (associated != null) return associated;
            }
            catch { }

            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var bg = new SolidBrush(Color.FromArgb(24, 24, 30)))
                    g.FillEllipse(bg, 1, 1, 30, 30);
                using (var ring = new Pen(Color.FromArgb(56, 189, 248), 2.5f))
                    g.DrawEllipse(ring, 3, 3, 26, 26);
                using (var dot = new SolidBrush(Color.FromArgb(239, 68, 68)))
                    g.FillEllipse(dot, 9, 9, 14, 14);
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_engine != null && _engine.IsRecording)
            {
                StopRecording();
            }
            NativeMethods.UnregisterHotKey(Handle, HOTKEY_PAUSE);
            NativeMethods.UnregisterHotKey(Handle, HOTKEY_STOP);
            NativeMethods.UnregisterHotKey(Handle, HOTKEY_SELECT);
            NativeMethods.UnregisterHotKey(Handle, HOTKEY_SCREENSHOT);
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            base.OnFormClosing(e);
        }
    }
}
