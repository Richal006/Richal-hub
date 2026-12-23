# LiteRec 轻录

<p align="center">
  <strong>极简 · 轻巧 · 纯绿色单文件 Windows 窗选区域录屏工具</strong><br/>
  零外部依赖 · 不写注册表 · 双击即用 · 单文件体积 &lt; 100 KB
</p>

---

## 核心特性

- **真正单文件绿色便携**
  - 基于 Windows 原生 API（.NET Framework 4.8 + GDI + Media Foundation + WASAPI）开发，**无需安装 FFmpeg 或任何第三方运行时**。
  - 编译产物仅为单个 `LiteRec.exe`（约 **97 KB**），配置保存在同目录 `config.ini`，不写入系统注册表，删除即卸载。
- **窗选与自由区域录屏**
  - **智能窗口吸附**：进入选区模式后，鼠标悬停在任意可见窗口上自动高亮该窗口（显示窗口标题与像素尺寸），**单击**即可锁定窗口区域。
  - **自由拖拽框选**：按住左键拖拽任意矩形区域，松开后支持 **8 方向边角微调** 与 **整体拖动定位**。
  - **多屏与高 DPI 适配**：启用 `PerMonitorV2` DPI 感知，支持多显示器及 125% / 150% / 200% 缩放屏像素级精准捕获。
- **丝滑流畅、不掉帧架构**
  - **抓屏与编码解耦**：采用 4 槽零 GC 非托管环形缓冲双线程流水线，画面突变或操作按钮时不拖慢帧率。
  - **原生硬件/软件 H.264 编码**：通过 Windows Media Foundation 输出标准 MP4（H.264 + AAC），开启低延迟与无节流模式。
  - **防自拍机制**：悬浮控制条与红色录制边框均启用 `WDA_EXCLUDEFROMCAPTURE`，绝不会被录进最终视频中。
- **灵活音频采集**
  - 基于 Windows 原生 WASAPI，支持 **无声 / 系统声音内录 / 麦克风 / 系统+麦克风混音**，静音自动补零保证音画严格同步。
- **便捷交互与保存体验**
  - **录完弹窗保存**：停止录屏后自动弹出「另存为」对话框，支持自定义保存路径与文件名，取消时二次确认防误丢。
  - **自定义默认目录**：可在设置面板指定默认保存目录，自动持久化到 `config.ini`。
  - **全局快捷键 & 系统托盘**：最小化到托盘常驻，不占任务栏空间。

---

## 快速使用

### 1. 直接运行
前往 [Releases](https://github.com/Richal006/Richal-hub/releases) 下载 `LiteRec.exe`（或自行编译），双击即可运行。

### 2. 操作指南
1. 点击悬浮条上的 **「窗选/区域」**（或在任意界面按下 `Ctrl + Shift + R`）：
   - **选中窗口**：鼠标悬停在目标窗口上出现蓝色边框后，**单击**锁定；
   - **自定义区域**：按住鼠标左键**拖拽**框选，松开后可微调边角；
   - 点击 **「● 开始录制」** 或按 `Enter` 开始录制（`Esc` 或右键取消）。
2. 录制过程中可随时点击悬浮条按钮或使用全局快捷键控制暂停与停止。
3. 点击 **「设置」** 可调整：
   - **帧率**：`15 / 30 / 60 FPS`
   - **画质**：`标清 / 高清 / 原画`
   - **音频**：`无声 / 系统声音 / 麦克风 / 系统+麦克风`
   - **光标**：开启/关闭录制鼠标指针
   - **默认目录**：设置录完弹窗时的默认保存位置

### 3. 全局快捷键

| 快捷键 | 功能 |
| :--- | :--- |
| `Ctrl + Shift + R` | 进入窗选 / 区域框选模式 |
| `F9` | 暂停 / 继续录制 |
| `F10` | 停止录制并弹出保存对话框 |
| `Enter` | 选区模式下确认并开始录制 |
| `Esc` / 鼠标右键 | 取消选区 |

---

## 从源码一键编译

**环境要求**：Windows 10 / 11（系统自带 .NET Framework 4.x 编译器 `csc.exe`，无需安装 Visual Studio 或额外 SDK）。

在项目目录打开 PowerShell 运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

编译完成后将在当前目录生成独立的 `LiteRec.exe`。

---

## 项目结构

```text
LiteRec/
├── Program.cs                  # 程序入口、DPI 感知初始化、单实例互斥与自检模式
├── NativeMethods.cs            # Win32 / GDI / DWM / 快捷键 / 防自拍 P/Invoke 封装
├── AppConfig.cs                # 绿色 INI 配置读写（同目录 config.ini）
├── MediaFoundationEncoder.cs   # Windows 原生 Media Foundation H.264 + AAC MP4 编码器
├── WasapiAudioCapture.cs       # Windows 原生 WASAPI 系统内录 / 麦克风 / 混音采集
├── ScreenRecorderEngine.cs     # 零 GC 双线程抓屏与编码流水线引擎
├── SelectionOverlayForm.cs     # 全屏半透明选区遮罩（窗口吸附 + 拖拽框选 + 微调）
├── RecordingBorderForm.cs      # 鼠标穿透录制高亮边框
├── FloatingToolbarForm.cs      # 迷你悬浮控制条、设置面板、托盘图标与保存对话框
├── LiteRec.ico                 # 多分辨率应用图标
└── build.ps1                   # 零依赖一键编译脚本
```

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源，欢迎 Star、Fork 与提交 Issue / PR！
