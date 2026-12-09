# SoundClip

SoundClip 是一款 Windows 11 桌面工具：**录制电脑正在播放的声音**，把任意历史录音**重新播放**，并通过 **VB-CABLE 虚拟声卡**把声音送进 Discord、QQ、微信、OBS、Zoom、Teams、游戏语音等软件的**麦克风输入**。

> 核心不是"用扬声器播放"，而是真正把音频写进虚拟声卡的播放端（CABLE Input），让其他软件从录音端（CABLE Output）把它当成麦克风收到。

![主界面](docs/screenshots/main-window.png)

当前版本：**1.0.0**（2026-12-09）

## 下载即用

- 发布页：<https://github.com/JJiuChen/SoundClip/releases/latest>
- 直接下载：<https://github.com/JJiuChen/SoundClip/releases/download/v1.0.0/SoundClip.exe>
- 单文件约 69 MB，**不需要安装 .NET 运行时**；下载后双击即可运行。
- 首次运行若被 Windows SmartScreen 拦截，点“更多信息”→“仍要运行”。
- 校验值：SHA-256 见 [RELEASE_NOTES.md](RELEASE_NOTES.md) 与 [docs/测试报告.md](docs/测试报告.md)。

## 功能一览

| 能力 | 说明 |
| --- | --- |
| 系统声音录制 | WASAPI Loopback Capture，不依赖麦克风 |
| 独立文件保存 | 每次录音生成新的 `Recording_NNN.wav`，绝不覆盖历史文件 |
| 大量文件管理 | 已验证 100 条录音；最新在最上面，支持改名、删除、查看时长/大小/日期 |
| 任意播放 | 每条录音独立播放按钮，无需按录制顺序；暂停/继续/停止/循环；显示进度 |
| 虚拟麦克风 | 输出到 VB-CABLE 的 CABLE Input，其他软件选择 CABLE Output 作为麦克风 |
| 三种输出模式 | 仅本地 / 仅虚拟麦克风 / 双路同时（默认双路） |
| 音频控制 | 虚拟麦克风音量、本地监听音量、静音、实时电平、播放状态 |
| 设备检测 | 启动即检测 VB-CABLE；支持手动选择输出设备与重新检测；安装引导 |
| 异常处理 | 无设备、无虚拟声卡、设备拔出、文件损坏、磁盘不足、录音中关闭软件等 |

## 系统要求

- Windows 10 21H2 及以上 / Windows 11，64 位
- 发布版为**自包含单文件 EXE**，不需要预装 .NET 运行时；磁盘占用约 69 MB
- 虚拟麦克风功能需要安装 **VB-CABLE Virtual Audio Device**（免费 donationware，由 VB-Audio 提供）
- 安装 VB-CABLE 需要管理员权限；部分系统需要重启一次

## 快速开始

1. 运行 `SoundClip.exe`。
2. 查看右上角"虚拟麦克风"状态：
   - 绿色"虚拟麦克风已就绪"→ 跳到第 4 步。
   - 黄色/灰色 → 点击"安装说明"，按窗口中的步骤安装 VB-CABLE（官方下载页：<https://vb-audio.com/Cable/>）。
3. 安装完成后重启电脑，回到 SoundClip，在"输出设置"中点击"重新检测"。
4. 在"输出设置"中：
   - **本地监听设备**：选择你实际使用的耳机或扬声器。
   - **虚拟麦克风设备**：选择 `CABLE Input (VB-Audio Virtual Cable)`。
   - **输出模式**：保持默认的"双路同时播放"（本地与虚拟麦克风同时出声）。
5. 点击"开始录音"，录制电脑正在播放的声音；再次点击"停止录音"保存。
6. 在录音库中点击任意一条录音的播放按钮。播放期间可以暂停、继续、停止、循环。
7. 在其他软件中把**麦克风**设为 `CABLE Output (VB-Audio Virtual Cable)`：
   - Discord：用户设置 → 语音和视频 → 输入设备
   - OBS：音频设置 → 麦克风/辅助音频 → 设备
   - QQ / 微信 / Zoom / Teams：设置 → 音频 → 麦克风
8. 如需静音，勾选播放卡中的"静音"，虚拟麦克风与本地会同时停止发送。

## 界面说明

### 顶部
- 软件名称与说明。
- 虚拟麦克风状态胶囊（绿色=就绪、黄色=不完整、灰色=未安装）。
- "安装说明"按钮：打开 VB-CABLE 安装引导。

### 录音库（左侧）
- 名称、录制时间、时长、大小。
- 每行按钮：播放、重命名、删除。
- 双击行也可以播放。
- 刷新按钮重新扫描录音文件夹；文件夹按钮直接打开资源管理器。
- 最新录音显示在最上面。

### 录音卡（右侧）
- 右侧内容区支持平滑滚轮滚动：连续缓动、到顶/到底不回弹，步长与系统原生滚动一致。
- 大按钮"开始录音/停止录音"。
- 实时录音计时器（精确到 0.1 秒）、当前文件名、录音电平。

### 播放卡
- 当前播放文件、进度条、当前时间/总时长。
- 暂停/继续（同一个按钮，文字随状态变化）、停止、循环。
- 静音（同时作用于本地与虚拟麦克风）。

### 输出设置
- 三种输出模式（见下表）。
- 本地监听设备与虚拟麦克风设备选择。
- 虚拟麦克风音量、本地监听音量（互不影响），实时电平。
- 当前虚拟声卡对应关系说明；若 Windows 默认播放设备被改成 CABLE Input，还会显示橙色提醒。

## 三种输出模式

| 模式 | 本地耳机/扬声器 | 虚拟麦克风（CABLE Input） | 典型用途 |
| --- | --- | --- | --- |
| 仅电脑本地播放 | ✅ | ❌ | 自己听历史录音 |
| 仅虚拟麦克风 | ❌ | ✅ | 只让 Discord/OBS 听到，本机保持安静 |
| 双路同时播放（默认） | ✅ | ✅ | 自己监听的同时让对方听到 |

两路音频由同一个播放请求同时建立，各自使用设备原生格式并独立调节音量，启动时间相差在毫秒级，不会出现明显不同步。

## 录音文件保存在哪里

默认目录：

```
%USERPROFILE%\Documents\SoundClip\Recordings
```

- 每次录音自动命名为 `Recording_001.wav`、`Recording_002.wav`…… 自动跳过已存在的编号，不会覆盖。
- 录音库索引保存在同目录的 `soundclip-library.json`（显示名称、录制时间、时长）。
- 即使索引文件损坏或丢失，SoundClip 也会在启动时扫描文件夹里的 WAV 并重新导入。
- 重命名会同步修改磁盘上的 WAV 文件名；重名时自动追加 `(2)`，不会覆盖别的录音。
- 删除只删除选中的那一个文件。
- 录音格式默认使用当前播放设备的共享混音格式（常见为 48 kHz / 32-bit float / 2 声道）。
  如果播放设备是 7.1/8 声道耳机，录音会自动折叠为立体声，避免生成过大的多声道文件。
- 状态栏右侧始终显示"打开录音文件夹"。

## 虚拟麦克风的工作原理

```
SoundClip 播放解码
        │  WASAPI 共享模式输出
        ▼
CABLE Input（VB-CABLE 的播放端）
        │  驱动内部回环
        ▼
CABLE Output（VB-CABLE 的录音端）
        │
        ├── Discord / QQ / 微信 / OBS / Zoom / Teams / 游戏语音
        └── Windows 麦克风测试
```

- SoundClip 只向已经安装的虚拟声卡发送音频数据，不伪造扬声器播放。
- SoundClip **不捆绑、不静默安装**任何第三方驱动；安装引导只打开 VB-Audio 官方下载页。
- 虚拟麦克风与本地监听是两条独立的 WASAPI 输出流，因此可以分别调音量、单独静音。

## 常见问题

**1. Discord/OBS 里没有声音**
- 确认其他软件的麦克风是 `CABLE Output (VB-Audio Virtual Cable)`，不是 CABLE Input。
- 确认 SoundClip 顶部状态是绿色"虚拟麦克风已就绪"。
- 确认播放卡正在播放（有进度），且没有勾选"静音"。
- 确认输出模式是"仅虚拟麦克风"或"双路同时播放"。
- 对方软件的输入音量/自动增益不要拉到 0。

**2. 安装 VB-CABLE 后电脑突然没有声音**
VB-CABLE 安装程序可能把 Windows 默认播放设备改成了 CABLE Input。请在
Windows「设置 → 系统 → 声音」里把输出设备改回耳机/扬声器。
SoundClip 的"本地监听设备"是独立选择的，不受系统默认设备影响；录音也总是从你选择的本地监听设备采集，不会录到虚拟声卡自身。

**3. 选了 CABLE Input 当本地监听设备**
SoundClip 会拒绝并提示。本地监听必须选择耳机/扬声器，否则会形成回环并把声音放大。

**4. 录音没有声音**
- 播放器本身静音、音量 0 或没有正在播放的内容时，录到的就是静音。
- SoundClip 录制的是所选"本地监听设备"的 Loopback；如果声音实际从别的设备播放，请在输出设置中改选那个设备。
- 某些使用 WASAPI 独占模式或受 DRM 保护的内容不会进入系统混音，因而无法录制，这是 Windows 的限制。

**5. 录音时长比实际长/短**
WASAPI Loopback 在系统完全安静时可能不发送数据包。SoundClip 会在停止录音时用静音补齐到真实录制时长，保证列表显示的时长与录音时间一致。

**6. 播放时出现爆音或卡顿**
- 把本地监听设备改回普通耳机/扬声器，避免同时经过多层音效驱动。
- 关闭其他软件对同一设备的独占。
- SoundClip 默认使用 60 ms 共享模式缓冲并做自动重采样；设备被占用过久时 Windows 会混音失败，重新选择设备即可。

**7. 虚拟麦克风被禁用/拔出**
状态胶囊会变为黄色/灰色，提示"未完整安装"。在 Windows 声音设置中启用 CABLE Input/CABLE Output，或重新安装驱动后重启，再点"重新检测"。

**8. 磁盘空间不足**
开始录音前会检查至少 200 MB 空闲空间；录制过程中若低于 80 MB 会自动停止并保存已录内容。

**9. 录音中关闭软件**
关闭窗口时 SoundClip 会先停止录音、写完 WAV 头并保存，然后退出；不会留下无法播放的半截文件。

**10. 文件损坏或被删除**
播放会给出明确提示；录音库刷新时损坏文件不会导致整个库加载失败。索引损坏也会自动按文件夹重建。

## 构建与开发

环境：.NET 8 SDK（本项目在 .NET SDK 8.0.428 下构建通过）。

```powershell
# 还原 + 构建
dotnet build src/SoundClip.App/SoundClip.App.csproj -c Release

# 运行
src/SoundClip.App/bin/Release/net8.0-windows/SoundClip.exe

# 单元测试
dotnet build tests/SoundClip.Tests/SoundClip.Tests.csproj
tests/SoundClip.Tests/bin/Debug/net8.0-windows/SoundClip.Tests.exe unit

# 真实音频端到端测试（需要声卡与 VB-CABLE）
tests/SoundClip.Tests/bin/Debug/net8.0-windows/SoundClip.Tests.exe audio

# 生成自包含单文件 EXE
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1
```

发布脚本会生成两份可用的单文件 EXE：

- `dist/SoundClip.exe`：直接用于 GitHub Release 上传的独立文件；
- `dist/SoundClip-win-x64/SoundClip.exe`：同时附带 `README.md`、`LICENSE`、`RELEASE_NOTES.md` 与 `docs/`，便于本地分发和核对。

### 发布到 GitHub Release

1. 确认 `src/SoundClip.App/SoundClip.App.csproj` 中的 `Version` 与 `FileVersion` 一致（当前 1.0.0）。
2. 生成发布物：

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1
   ```

   脚本内部使用 `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`，
   并开启单文件压缩与原生库自解压。
3. 计算校验值，填入 `RELEASE_NOTES.md` 和 `docs/测试报告.md`：

   ```powershell
   Get-FileHash dist/SoundClip.exe -Algorithm SHA256
   ```
4. 在 GitHub 仓库创建标签 `v1.0.0`，新建 Release，上传 `dist/SoundClip.exe`，
   正文直接使用 `RELEASE_NOTES.md` 的内容。
5. 确认 README 中的下载链接已指向本仓库；发布完成后访问一次，确认链接可下载。
6. 可选：同时上传 `dist/SoundClip-win-x64/` 打包的 zip，方便需要文档的用户一次性下载。

> 发布物已在无 `DOTNET_ROOT`、仅有系统目录的干净进程环境中启动验证；单文件 EXE 自带 .NET 8 运行时与 WPF 依赖。

## 项目结构

```
SoundClip/
├─ src/
│  ├─ SoundClip.Core/          # 音频引擎、设备、录音、播放、存储（无 UI 依赖）
│  │  ├─ Audio/                # WASAPI 录音/播放、声道矩阵、电平、虚拟声卡检测
│  │  ├─ Storage/              # 录音库、WAV 信息、设置持久化
│  │  └─ Infrastructure/       # 路径、日志
│  └─ SoundClip.App/           # WPF 界面（MVVM、主题、对话框）
├─ tests/SoundClip.Tests/      # 单元测试 + 真实音频测试（控制台测试运行器）
├─ docs/                       # 使用说明、安装说明、架构、测试报告、截图
└─ scripts/build-release.ps1   # 自包含单文件发布脚本
```

## 自动化测试

仓库内附带一个不依赖测试框架的控制台测试运行器，覆盖：

- 录音库 100 条文件、唯一命名、重启持久化、重命名、删除隔离、损坏索引恢复；
- 声道矩阵、WAV 时长读取、虚拟声卡名称识别、设置持久化；
- 真实音频：录制 20 段带声音的文件、播放第 3/15/20 条、双路输出、
  仅虚拟麦克风、静音、独立音量、暂停/继续、停止、快速切换、60 秒长录音；
- 通过 **捕获 CABLE Output** 验证"其他软件麦克风真的收到声音"（与 Discord/OBS/Windows 麦克风测试的原理一致）。

详细结果与原始数据见 [docs/测试报告.md](docs/测试报告.md)。

## 第三方组件与许可

- 本项目源代码采用 MIT 许可证，见 [LICENSE](LICENSE)。
- [NAudio](https://github.com/naudio/NAudio)（MIT）：WASAPI 采集/播放、重采样、WAV 读写。
- VB-CABLE 由 VB-Audio 提供，本项目**不包含也不分发**其安装包，只提供官方下载链接；
  安装和使用须遵守 VB-Audio 的许可协议。详见 [docs/VB-CABLE安装说明.md](docs/VB-CABLE安装说明.md)。
- 开发前研究了 SoundDeck（MIT）、sound2mic（仓库未提供 LICENSE，仅参考思路，未复制代码）、
  windows-audio-recorder（MIT）与 NAudio 的架构；SoundClip 的音频引擎、UI、存储与测试代码均为本项目独立实现。

## 已知限制

- 第一版不自行开发 Windows 内核音频驱动，虚拟麦克风依赖 VB-CABLE 等兼容虚拟声卡。
- 不支持播放进度拖动（仅显示进度）。
- 录音来源是所选本地监听设备的系统混音；不录制麦克风。
- WASAPI 独占模式/受保护内容无法进入系统混音，因而无法录制。
- 同一时间只允许一条录音播放（切换时自动停止上一条）。
