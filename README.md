# LiteRec (轻录) v2.0.0

<p align="center">
  <strong>Ultra-lightweight, zero-dependency portable Windows screen recorder &amp; color-accurate screenshot tool</strong><br/>
  Single executable (~106 KB) · No installation · No registry entries · Native H.264 + WASAPI + ICC Color Management<br/>
  <sub>极简、轻巧、纯绿色单文件 Windows 窗选录屏与高色准截屏工具 · 零外部依赖 · 双击即用</sub><br/><br/>
  <a href="https://richal006.github.io/Richal-hub/"><strong>🌐 Official Landing Page (产品推广页)</strong></a> ·
  <a href="https://github.com/Richal006/Richal-hub/releases/latest"><strong>⬇ Download v2.0.0</strong></a>
</p>

---

## Key Features | 核心特性

- **True Single-File Portable App (真正单文件绿色便携)**
  - Built purely on native Windows APIs (.NET Framework 4.8 + GDI + Media Foundation + WASAPI) — **no FFmpeg or external runtimes required**.
  - Compiles to a single `LiteRec.exe` (~**106 KB**). Settings are stored in `config.ini` next to the executable with zero registry footprint; delete the folder to uninstall.
- **Unified Smart Window & Region Selection (统一窗选与区域框选)**
  - **Window Auto-Snapping**: Hover over any visible window to highlight it with its title and pixel dimensions, then single-click to lock on.
  - **Freehand Region Drag**: Click and drag any custom rectangle, with **8-direction resize handles** and drag-to-reposition.
  - **One Selection, Record or Screenshot**: After selecting a window/region, choose **`Save Screenshot (保存截屏)`**, **`Copy (复制)`**, or **`● Record (录屏)`** right from the floating action bar.
  - **Multi-Monitor & High-DPI Ready**: Per-Monitor V2 DPI awareness for crisp pixel-accurate capture across scaled displays (125% / 150% / 200%).
- **Color-Accurate Multi-Format Screenshots (高色准多格式截屏 — v2.0.0 New)**
  - **Automatic ICC Color Profile Embedding**: Reads the target monitor's ICC profile via Win32 `GetICMProfileW` and embeds it into PNG (`iCCP` / `sRGB` chunk) and JPEG (`APP2 ICC_PROFILE` segment), preventing washed-out colors when capturing videos on wide-gamut or calibrated displays.
  - **Multiple Formats**: Supports **PNG (lossless, default)**, **JPEG (98% high quality)**, **BMP (lossless)**, **TIFF (lossless)**, and **GIF**, automatically remembering your last-used format.
  - **Instant Frame Freeze & Clipboard**: Crops pixel-exact 32-bit frames from the pre-overlay snapshot, with one-click copy (`Ctrl+C`) or Save dialog (`Ctrl+S`).
- **Smooth, Frame-Drop-Free Recording Pipeline (丝滑不掉帧录屏架构)**
  - **Decoupled Capture & Encoding**: 4-slot unmanaged zero-GC ring-buffer pipeline keeps frame rates steady even during UI animations or button interactions.
  - **Native H.264 / AAC MP4 Encoding**: Powered by Windows Media Foundation with hardware transform support, low-latency mode, and disabled throttling.
  - **Capture Exclusion (防自拍)**: Both the floating control bar and recording border use `WDA_EXCLUDEFROMCAPTURE` so they never appear in the recorded video.
- **Flexible Audio Capture (灵活音频采集)**
  - Native Windows WASAPI supporting **Mute / System Audio (Loopback) / Microphone / System + Mic mixing**, with continuous silence padding to maintain strict A/V synchronization.
- **Streamlined Save Workflow (便捷保存体验)**
  - **Save File Dialog on Stop**: Automatically prompts for save path and filename when recording ends, with discard confirmation if canceled.
  - **Customizable Default Folder**: Configure your preferred default output folder in Settings (`config.ini`).

---

## Quick Start | 快速使用

### 1. Download & Run
Download `LiteRec.exe` from [Releases](https://github.com/Richal006/Richal-hub/releases/latest) (or build from source) and double-click to launch.  
前往 [Releases](https://github.com/Richal006/Richal-hub/releases/latest) 下载 `LiteRec.exe` 双击即可运行。

### 2. How to Use
1. Click **窗选/区域** on the floating toolbar (or press `Ctrl + Shift + R` / `Ctrl + Shift + A` globally):
   - **Select a window**: Hover over a window until highlighted, then **single-click** it.
   - **Select a region**: Click and **drag** any area; adjust edges/corners if needed.
   - Choose **`保存截屏`** (`Ctrl+S`), **`复制`** (`Ctrl+C`), or **`● 录屏`** (`Enter`) from the bottom action bar (`Esc` or right-click to cancel).
2. During recording, use the floating toolbar or global hotkeys to pause/resume (`F9`) or stop (`F10`).
3. Click **设置 (Settings)** to configure FPS (`15 / 30 / 60`), Quality (`标清 / 高清 / 原画`), Audio source, Cursor visibility, and Default output folder.

### 3. Global Hotkeys | 全局快捷键

| Shortcut | Action | 说明 |
| :--- | :--- | :--- |
| `Ctrl + Shift + R` / `Ctrl + Shift + A` | Enter window/region selection | 进入窗选 / 区域框选模式 |
| `Ctrl + S` (in selection) | Save screenshot | 选区后保存截屏（多格式） |
| `Ctrl + C` (in selection) | Copy screenshot to clipboard | 选区后复制截屏到剪贴板 |
| `Enter` (in selection) | Confirm default action | 确认当前默认操作 |
| `F9` | Pause / Resume recording | 暂停 / 继续录制 |
| `F10` | Stop recording & open Save dialog | 停止录制并弹出保存对话框 |
| `Esc` / Right-click | Cancel selection | 取消选区 |

---

## Build from Source | 从源码编译

**Requirements**: Windows 10 / 11 (uses the built-in .NET Framework 4.x compiler `csc.exe` — no Visual Studio or extra SDK needed).

Run in PowerShell from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This produces a standalone `LiteRec.exe` in the same directory.

---

## Project Structure | 项目结构

```text
LiteRec/
├── Program.cs                  # Entry point, version metadata, DPI awareness & self-tests
├── NativeMethods.cs            # Win32 / GDI / DWM / ICC Profile / Hotkey P/Invoke
├── AppConfig.cs                # Portable INI config loader/saver (config.ini)
├── ImageExportHelper.cs        # Color-managed PNG/JPG/BMP/TIFF/GIF exporter (ICC / sRGB)
├── MediaFoundationEncoder.cs   # Native Media Foundation H.264 + AAC MP4 encoder
├── WasapiAudioCapture.cs       # Native WASAPI loopback / microphone / mixer capture
├── ScreenRecorderEngine.cs     # Zero-GC dual-thread capture & encoding ring pipeline
├── SelectionOverlayForm.cs     # Unified window/region selection overlay (record & screenshot)
├── RecordingBorderForm.cs      # Click-through recording border overlay
├── FloatingToolbarForm.cs      # Floating control bar, settings panel, tray icon & Save dialogs
├── LiteRec.ico                 # Multi-resolution application icon
└── build.ps1                   # Zero-dependency PowerShell build script
```

---

## License

Released under the [MIT License](LICENSE).
