# LiteRec (轻录)

<p align="center">
  <strong>Ultra-lightweight, zero-dependency portable Windows screen recorder with smart window &amp; region selection</strong><br/>
  Single executable (&lt; 100 KB) · No installation · No registry entries · Native H.264 + WASAPI<br/>
  <sub>极简、轻巧、纯绿色单文件 Windows 窗选区域录屏工具 · 零外部依赖 · 双击即用</sub>
</p>

---

## Key Features | 核心特性

- **True Single-File Portable App (真正单文件绿色便携)**
  - Built purely on native Windows APIs (.NET Framework 4.8 + GDI + Media Foundation + WASAPI) — **no FFmpeg or external runtimes required**.
  - Compiles to a single `LiteRec.exe` (~**97 KB**). Settings are stored in `config.ini` next to the executable with zero registry footprint; delete the folder to uninstall.
- **Smart Window & Custom Region Selection (窗选与自由区域录屏)**
  - **Window Auto-Snapping**: Hover over any visible window to highlight it with its title and pixel dimensions, then single-click to lock on.
  - **Freehand Region Drag**: Click and drag any custom rectangle, with **8-direction resize handles** and drag-to-reposition before recording.
  - **Multi-Monitor & High-DPI Ready**: Per-Monitor V2 DPI awareness for crisp pixel-accurate capture across scaled displays (125% / 150% / 200%).
- **Smooth, Frame-Drop-Free Architecture (丝滑不掉帧架构)**
  - **Decoupled Capture & Encoding**: 4-slot unmanaged zero-GC ring-buffer pipeline keeps frame rates steady even during UI animations or button interactions.
  - **Native H.264 / AAC MP4 Encoding**: Powered by Windows Media Foundation with hardware transform support, low-latency mode, and disabled throttling.
  - **Capture Exclusion (防自拍)**: Both the floating control bar and recording border use `WDA_EXCLUDEFROMCAPTURE` so they never appear in the recorded video.
- **Flexible Audio Capture (灵活音频采集)**
  - Native Windows WASAPI supporting **Mute / System Audio (Loopback) / Microphone / System + Mic mixing**, with continuous silence padding to maintain strict A/V synchronization.
- **Streamlined Workflow (便捷交互与保存)**
  - **Save File Dialog on Stop**: Automatically prompts for save path and filename when recording ends, with discard confirmation if canceled.
  - **Customizable Default Folder**: Configure your preferred default output folder in Settings (`config.ini`).
  - **Global Hotkeys & System Tray**: Minimize to tray and control recording from anywhere.

---

## Quick Start | 快速使用

### 1. Download & Run
Download `LiteRec.exe` from [Releases](https://github.com/Richal006/Richal-hub/releases) (or build from source) and double-click to launch.  
前往 [Releases](https://github.com/Richal006/Richal-hub/releases) 下载 `LiteRec.exe` 双击即可运行。

### 2. How to Record
1. Click **窗选/区域** on the floating toolbar (or press `Ctrl + Shift + R` globally):
   - **Select a window**: Hover over a window until highlighted, then **single-click** it.
   - **Select a region**: Click and **drag** any area; adjust edges/corners if needed.
   - Click **● 开始录制** or press `Enter` to start (`Esc` or right-click to cancel).
2. Use the floating toolbar or global hotkeys to pause/resume (`F9`) or stop (`F10`).
3. Click **设置 (Settings)** to configure:
   - **FPS**: `15 / 30 / 60 FPS`
   - **Quality**: Standard / High / Ultra (`标清 / 高清 / 原画`)
   - **Audio**: Mute / System Audio / Microphone / System + Mic
   - **Cursor**: Toggle mouse cursor capture
   - **Default Folder**: Set the default directory for the Save dialog

### 3. Global Hotkeys | 全局快捷键

| Shortcut | Action | 说明 |
| :--- | :--- | :--- |
| `Ctrl + Shift + R` | Enter window/region selection | 进入窗选 / 区域框选模式 |
| `F9` | Pause / Resume recording | 暂停 / 继续录制 |
| `F10` | Stop recording & open Save dialog | 停止录制并弹出保存对话框 |
| `Enter` | Confirm selection & start recording | 选区模式下确认并开始录制 |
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
├── Program.cs                  # Entry point, DPI awareness, single-instance mutex & self-test
├── NativeMethods.cs            # Win32 / GDI / DWM / Hotkey / Capture-exclusion P/Invoke
├── AppConfig.cs                # Portable INI config loader/saver (config.ini)
├── MediaFoundationEncoder.cs   # Native Media Foundation H.264 + AAC MP4 encoder
├── WasapiAudioCapture.cs       # Native WASAPI loopback / microphone / mixer capture
├── ScreenRecorderEngine.cs     # Zero-GC dual-thread capture & encoding ring pipeline
├── SelectionOverlayForm.cs     # Full-screen selection overlay (window snap + drag + resize)
├── RecordingBorderForm.cs      # Click-through recording border overlay
├── FloatingToolbarForm.cs      # Floating control bar, settings panel, tray icon & Save dialog
├── LiteRec.ico                 # Multi-resolution application icon
└── build.ps1                   # Zero-dependency PowerShell build script
```

---

## License

Released under the [MIT License](LICENSE).
