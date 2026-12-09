# VB-CABLE 安装与使用说明

SoundClip 的"虚拟麦克风"功能依赖 **VB-CABLE Virtual Audio Device**。它是 VB-Audio 提供的免费
（donationware）虚拟声卡驱动。

> SoundClip 不会自动安装、静默安装或重新分发 VB-CABLE。本说明只引导你从官方渠道安装。

## 1. 官方下载

- 官方页面：<https://vb-audio.com/Cable/>
- 下载文件：`VBCABLE_Driver_Pack*.zip`（页面中的 Download 按钮）
- 不要从第三方下载站获取修改版驱动。

## 2. 安装步骤

1. 解压下载的 ZIP 到任意文件夹（例如桌面）。
2. 右键 `VBCABLE_Setup_x64.exe` → **以管理员身份运行**。
   - 64 位系统使用 `_x64` 版本；32 位系统使用 `VBCABLE_Setup.exe`。
3. 点击 **Install Driver**，等待完成。
   - 安装过程中安装器可能短暂显示"未响应"，属正常现象。
   - 如果 Windows 弹出驱动签名/安全提示，请确认发布者为 **VB-Audio** 后再继续。
4. 按安装程序提示**重启电脑**（部分系统不重启也能识别，但建议重启以确保驱动生效）。
5. 重启后打开 SoundClip，点击"输出设置"中的"重新检测"（或顶部"安装说明"→"重新检测"）。
6. 状态变为绿色"虚拟麦克风已就绪"即安装成功。

## 3. 设备对应关系（不要选反）

| 位置 | 应选择的设备 |
| --- | --- |
| SoundClip → 输出设置 → 虚拟麦克风设备 | `CABLE Input (VB-Audio Virtual Cable)` |
| Discord / QQ / 微信 / OBS / Zoom / Teams → 麦克风 | `CABLE Output (VB-Audio Virtual Cable)` |
| Windows 声音设置 → 输入 → 麦克风测试 | `CABLE Output (VB-Audio Virtual Cable)` |

原理：写到 **CABLE Input**（播放端）的声音，会从 **CABLE Output**（录音端）输出。

## 4. 验证是否成功

1. 在 SoundClip 中把输出模式选为"双路同时播放"或"仅虚拟麦克风"。
2. 播放任意一条录音。
3. 打开 Windows「设置 → 系统 → 声音 → 输入」，选择 `CABLE Output`，
   对着"测试麦克风"观察音量条；或打开 OBS，添加"音频输入采集"，设备选 `CABLE Output`，观察音量表。
4. 能看到 SoundClip 播放的波形/音量，说明虚拟麦克风链路成功。

## 5. 安装后电脑没有声音怎么办

VB-CABLE 安装程序可能把 Windows 默认播放设备切换为 `CABLE Input`，导致系统声音"消失"。
解决：Windows「设置 → 系统 → 声音」→ 输出 → 改回你的耳机/扬声器。

SoundClip 内部选择的"本地监听设备"独立于系统默认设备；录音也使用该本地设备，不会录到虚拟声卡自身。

## 6. 卸载

1. 以管理员身份再次运行 `VBCABLE_Setup_x64.exe`。
2. 点击 **Remove Driver**。
3. 重启电脑。

## 7. 常见问题

- **安装后看不到 CABLE Input/CABLE Output**：重启电脑；在设备管理器 → 声音、视频和游戏控制器中查看是否有
  VB-Audio Virtual Cable；被禁用时右键启用。
- **SoundClip 显示"未完整安装"**：只检测到一端，通常是驱动未重启生效或端点被禁用。
- **其他软件采集到的是静音**：检查麦克风是否选成 CABLE Input（错误方向），以及 SoundClip 是否正在播放、
  是否静音、虚拟麦克风音量是否为 0。
- **听到回声/自激**：不要把 CABLE Output 再送回 CABLE Input；不要在 SoundClip 中把 CABLE Input 选为本地监听设备。

## 8. 许可提示

VB-CABLE 是 VB-Audio 的 donationware 软件，其安装包与驱动受 VB-Audio 许可协议保护。
本项目仅在界面中提供官方下载链接，不将安装包打包进 SoundClip，也不代替用户执行安装。
如需在商业场景分发，请先阅读并遵守 VB-Audio 的授权条款。
