# DesktopDance Lite

一个极简的 Windows 11 桌面音乐跳舞程序：双击启动，内置歌曲自动循环播放，桌面图标拼成小人跟着节拍跳「打篮球」，按 Esc 一键恢复桌面并退出。

上游项目 [DesktopDance](https://github.com/mickey-str/DesktopDance)（作者 Jennifer Fang）的精简版：只保留 Windows 版里「桌面图标读取 → 舞台 → 动作数据回放 → 节拍检测」这条核心链路，删掉控制面板、随机播放、多语言、CI、macOS 版等其余部分。舞蹈引擎（Choreographer）、动作数据（basketball-motion.json）、节拍检测（BeatAnalyzer / BeatClock）与桌面恢复机制均为上游代码的原样保留或精简，没有重写。

## 功能

- **双击即用**：启动 → 读桌面图标和壁纸 → 自动播放内置歌曲（循环）→ 图标开始跳舞，全程无需任何操作。
- **像壁纸一样常驻**：舞台窗口永远垫在所有窗口最底下、鼠标穿透——跳舞时桌面、任务栏、浏览器、游戏都能正常点，只有「篮球」会接收你的点击。
- **关闭键 = 篮球**：点中跳舞小人手里的篮球，图标飞回原位、舞台撤掉、音乐停止、程序退出。点别的地方不会关闭。
- **单曲内置**：歌曲嵌在 EXE 里，随程序发布，不依赖任何文件路径；音量适中（0.7）。
- **节拍联动**：播放的采样同时喂给 BeatAnalyzer / BeatClock，鼓点检出、BPM 估计、拍子锁定；「打篮球」动作随歌曲快慢调整速度（100 拍 = 原速，0.75–1.4 倍）。
- **桌面安全**：真实桌面图标从头到尾不被移动、改名或删除——程序只是在桌面上盖了一层属于本进程的窗口；窗口没了，桌面就是原样。退出后还会只读复核每个图标的位置。
- **Esc 兜底**：篮球在画面外时可以用 Esc 紧急退出（全局热键，只在跳舞期间占用）。

没有控制面板、没有播放列表、没有随机播放、没有网络、没有开机自启。

## 运行

- 系统：Windows 11 x64（Windows 10 2004 及以上也可以）。
- 发布版是**自包含单文件**：双击 `DesktopDanceLite.exe` 即可，不需要安装 .NET。第一次运行 Windows 可能弹 SmartScreen（未签名），点「更多信息 → 仍要运行」。
- 关闭：**点中篮球**（屏幕上的跳舞小人手里的球），或按 **Esc**。
- 同一时间只运行一个实例。

## 构建与发布

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（本仓库已验证 8.0.428）：

```powershell
# 开发构建（输出到 bin\Release\net8.0-windows\win-x64\）
dotnet build DesktopDanceLite.csproj -c Release

# 发布 Windows 11 x64 单文件、自包含 EXE
dotnet publish DesktopDanceLite.csproj -c Release
# 产物：bin\Release\net8.0-windows\win-x64\publish\DesktopDanceLite.exe（单个文件）
```

发布参数（`RuntimeIdentifier=win-x64`、`SelfContained`、`PublishSingleFile`、压缩）已经写在 `DesktopDanceLite.csproj` 里，普通 `dotnet publish -c Release` 即可，无需额外命令行参数。

## 音乐资源的放置与替换

| 内容 | 位置 | 说明 |
| --- | --- | --- |
| 内置歌曲 | `Assets\ji-ni-tai-mei.mp3` | 构建时以 `song.mp3` 的名字嵌进 EXE |
| 动作数据 | `Assets\basketball-motion.json` | 构建时嵌入；与上游 DesktopDance 同一份数据 |
| 图标 / 图标图片 | 运行时从系统只读获取 | 不打包、不修改 |

**替换歌曲的方法**：

1. 把你的 MP3 放到 `Assets\` 下（例如 `Assets\my-song.mp3`）；
2. 改 `DesktopDanceLite.csproj` 里的一行：

   ```xml
   <EmbeddedResource Include="Assets\my-song.mp3" LogicalName="song.mp3" />
   ```

3. 重新 `dotnet publish -c Release`。

**调整音量**：改 `src\SongPlayer.cs` 顶部的 `Volume` 常量（0.7 = 适中），重新构建。

换动作：和上游一样，把新的 `basketball-motion.json` 放到 `%LocalAppData%\DesktopDanceLite\` 即可，无需重新构建。

## 测试

四个自带的验收模式（详见 [TESTING.md](TESTING.md)）：

```powershell
DesktopDanceLite.exe --selftest <输出文件夹>       # 离线自检：动作数据、编舞、节拍检测、MP3→节拍联动
DesktopDanceLite.exe --checktest <输出文件夹>     # 实跑核对：自动开始、常驻跳舞、点篮球关闭、Esc 兜底
DesktopDanceLite.exe --checktest-hold <输出文件夹>  # 一直跳（人工观察 / 录屏 / 强制结束测试）
DesktopDanceLite.exe --checktest-after <输出文件夹> # 被强制结束之后复核桌面完好
```

## 本地数据

`%LocalAppData%\DesktopDanceLite\` 下只有：运行日志 `desktop-dance-lite.log`、可选的动作数据覆盖 `basketball-motion.json`（以及个别机器上 Media Foundation 解码用到的 `song-cache.mp3`）。删除该文件夹即可清除。详见 [PRIVACY.md](PRIVACY.md)。

## 许可与致谢

- 本软件基于 [DesktopDance](https://github.com/mickey-str/DesktopDance)（Copyright (c) 2026 Jennifer Fang）修改而来，保留原作者的许可证与署名：见 [LICENSE](LICENSE)（PolyForm Noncommercial License 1.0.0，禁止商用）。
- 音频库 NAudio 及其依赖：MIT 许可，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- 内置歌曲《鸡你太美》版权归原权利人所有，请仅用于个人非商业用途；如需其他歌曲请按上文方法替换。
