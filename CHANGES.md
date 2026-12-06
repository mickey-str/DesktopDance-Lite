# 文件删除及修改清单

上游：<https://github.com/mickey-str/DesktopDance>（commit 17c63b3，v1.0.0）。改造原则：删除前先检查引用关系；只保留 Windows 版核心链路（读桌面 → 舞台 → 动作回放 → 节拍检测 → 恢复），绝不破坏原作者许可证与署名（LICENSE、版权声明原样保留）。

## 一、新增文件

| 文件 | 说明 |
| --- | --- |
| `DesktopDanceLite.csproj` | 由 `windows/DesktopDance.csproj` 改名并精简：AssemblyName 改为 DesktopDanceLite；依赖从 NAudio.Wasapi 2.2.1 改为 **NAudio 2.2.1 + NAudio.Wasapi 2.2.1**（播放需要 Mp3FileReader/WaveOutEvent）；新增单文件自包含发布参数；新增嵌入 `Assets\ji-ni-tai-mei.mp3` |
| `src/SongPlayer.cs` | 新增：内置单曲播放器。MP3 从 exe 内嵌资源解码，循环播放，音量 0.7；播放采样同时喂给 BeatAnalyzer（与播放同一时钟，鼓点与听到的声音对齐）；停止时释放 WaveOut 与解码流 |
| `src/CheckTest.cs` | 新增：实跑核对（替代上游 LiveTest.cs，约 250 行），验证自动开始、音乐播放、节拍锁定、Esc 恢复链、强制结束后的桌面完好 |
| `Assets/ji-ni-tai-mei.mp3` | 内置歌曲（用户提供），构建时以 `song.mp3` 逻辑名嵌入 exe |
| `Assets/basketball-motion.json` | 由 `motion/basketball-motion.json` 移入（与上游同一份数据，Windows 构建继续嵌入） |
| `TESTING.md`、`CHANGES.md` | 测试说明与实测结果、本清单 |
| `README.md`、`PRIVACY.md`、`THIRD-PARTY-NOTICES.md` | 重写为 Lite 版内容（保留 NAudio MIT 全文；许可与署名不变） |

## 二、修改（保留原有机制，只做精简）

| 文件 | 改动 |
| --- | --- |
| `src/Program.cs` | 删除设置/语言/面板/实跑测试挂载；启动即自动开始跳舞；Esc → 恢复桌面 → 退出；保留单实例、全局异常处理、3 秒无响应强杀兜底、显示器变更保护 |
| `src/Controller.cs` | 删除控制面板联动、四种模式切换、自动切换、暂停、数量/幅度/速度设置、重排（reload）、图标目录（catalog）等；固定 48 图标 + 打篮球模式 + 幅度 1 + 速度 1；音频从「WASAPI 回环采集」换成内置歌曲播放；**桌面读取、舞台搭建、每帧驱动、Esc 恢复、退出后位置复核等核心机制原样保留** |
| `src/Choreo.cs` | 删除 Snake/Groove/Free 三种模式和模式枚举；**「打篮球」（动作数据回放 + 手写动作兜底 + 圈形兜底）算法逐行保留** |
| `src/Audio.cs` | **BeatAnalyzer、BeatClock 逐行保留**；删除 SystemAudioCapture（WASAPI 回环采集），改由 SongPlayer 喂采样 |
| `src/Util.cs` | 删除多语言（Lang/L/Msg）、设置（Settings）；保留 Vec/RectD/M/Pose/Clock/Log；AppPaths 目录改为 `%LocalAppData%\DesktopDanceLite`，增加 `DDL_APPDATA_DIR` 环境变量覆盖（便携/沙箱调试用） |
| `src/SelfTest.cs` | 删除控制面板排版探测与多语言检查；**新增内置 MP3 → BeatAnalyzer 离线联动检查**；保留动作数据、队形数学、合成节拍、机器探测、离屏渲染 |
| `src/Stage.cs` | 标题改 `DesktopDanceLite Stage`；LayerProblem 从双语 Msg 改为中文 string；其余原样 |
| `src/Desktop.cs` | CurtainProblem 从双语 Msg 改为中文 string；其余原样 |
| `src/Native.cs` | 删除面板专用的 SetWindowDisplayAffinity；新增 keybd_event（仅测试模式用） |
| `src/HotKeys.cs` | 新增 SelfTestFireEscape（仅测试模式用）；其余原样 |
| `src/MotionClip.cs` | 未改动 |
| `app.manifest` | 仅改程序名 |
| `.gitignore` | 合并 windows/.gitignore，补充 checktest-out 等 |

## 三、删除文件（均已确认无引用）

| 类别 | 文件 |
| --- | --- |
| macOS 版全部 | `Sources/*.swift`（13 个）、`Localization/`、`lyrics/`、`build.sh`、`release.sh`、`Info.plist`、`AppIcon.icns` |
| macOS 图标工具 | `tools/`（check-readme-en.py、make-icon.sh、make-icon.swift、icon-preview.png） |
| CI 工作流 | `.github/`（docs-check.yml、macos-test.yml、windows-build.yml） |
| 演示素材 | `docs/`（demo.gif、下载徽章、10 张说明截图） |
| 旧文档 | `README.md`、`README.zh-CN.md`（重写）、`windows/README.md`、`windows/TESTING.md`（由新 TESTING.md 替代） |
| 控制面板 | `windows/src/Panel.cs`（原为 windows/ 下） |
| 旧实跑测试 | `windows/src/LiveTest.cs`（由 src/CheckTest.cs 替代） |
| 移动后清空 | `windows/`、`motion/`（内容移到根目录 / Assets） |

## 四、依赖变化

- NAudio.Wasapi 2.2.1（上游，听系统声音用）→ NAudio 2.2.1 + NAudio.Wasapi 2.2.1（Lite，播放内置 MP3 用）。
- 其余依赖不变（.NET 8、WPF，均为上游已有）。

## 六、v1.1.0 改造（常驻壁纸 / 点篮球关闭）

需求：一直跳、像壁纸一样；跳舞时能正常点击应用；关闭键是它的篮球，点到了才能关闭。

| 文件 | 改动 |
| --- | --- |
| `src/Stage.cs` | 舞台窗口增加鼠标穿透：`WM_NCHITTEST` 返回 `HTTRANSPARENT`，点击全部落到底下的桌面/应用；删除「点一下桌面就停止」的 MouseDown 处理 |
| `src/HotKeys.cs` | 热键线程新增全局底层鼠标钩子（`WH_MOUSE_LL`）：只在点中篮球时吞掉这次点击并触发关闭，其他点击原样放行；退出时卸载钩子 |
| `src/Native.cs` | 新增鼠标钩子 / 光标 / 模拟输入相关 API（SetWindowsHookEx、MSLLHOOKSTRUCT、WindowFromPoint、SetCursorPos、mouse_event） |
| `src/Controller.cs` | 每帧记录篮球在屏幕上的圆形区域，提供 `HitBall` / `TryGetBallScreen`；删除「点击桌面停止」事件；舞台撤掉时篮球自动失效 |
| `src/Choreo.cs` | 篮球图标常显（动作数据里球被挡住/出画的时段原来透明，会有好几秒点不到关闭键） |
| `src/Program.cs` | 接线：鼠标钩子 → 点中篮球 → 图标飞回原位后关闭；Esc 保留为紧急退出；单实例提示文字更新 |
| `src/CheckTest.cs` | 新增核对：舞台命中测试（鼠标穿透）、点别处不关闭、篮球坐标上报、点篮球关闭链路；先点篮球关闭再重新跳一轮测 Esc |
| `DesktopDanceLite.csproj` | 版本 1.0.0 → 1.1.0 |

行为变化总结：程序现在**常驻跳舞**（直到点篮球或按 Esc）；舞台**鼠标穿透**，跳舞时桌面/任务栏/其他应用正常点击；**关闭 = 点中篮球**；Esc 为兜底紧急退出。

## 七、v1.2.0 修复（真正的跨进程鼠标穿透）

问题：v1.1.0 只让 `WM_NCHITTEST` 返回 `HTTRANSPARENT`，对**别的进程**的窗口（explorer 的桌面图标）不生效——跳舞时点不到桌面图标。

| 文件 | 改动 |
| --- | --- |
| `src/Stage.cs` | 舞台窗口改为**分层窗口**：`WS_EX_LAYERED \| WS_EX_TRANSPARENT` + `SetLayeredWindowAttributes(alpha=255)`，跨进程鼠标穿透（点击真正落到桌面图标/应用上），窗口本身照常显示 |
| `src/Native.cs` | 新增 `WS_EX_LAYERED` / `WS_EX_TRANSPARENT` / `LWA_ALPHA` 与 `SetLayeredWindowAttributes` |
| `DesktopDanceLite.csproj` | 版本 1.1.0 → 1.2.0 |

## 八、v1.3.0（去掉全局鼠标钩子，降低杀软误报）

问题：v1.2.0 被 Windows Defender 当可疑程序隔离删除（点「运行」没反应、文件消失）——全局鼠标钩子 `WH_MOUSE_LL` 是杀软重点关注的行为。

| 文件 | 改动 |
| --- | --- |
| `src/HotKeys.cs` | 删除全局鼠标钩子，只保留 Esc 热键 |
| `src/Controller.cs` | 改为界面线程每帧轮询鼠标左键（`GetAsyncKeyState`）：按下那一刻看光标是否落在篮球上，是就触发关闭 |
| `src/Native.cs` | 删除钩子相关 API（SetWindowsHookEx 等），新增 `GetAsyncKeyState` |
| `src/Program.cs` | 接线改为 `BallClicked` 事件 → 图标飞回原位后关闭 |
| `DesktopDanceLite.csproj` | 版本 1.2.0 → 1.3.0 |

## 五、保留不变的

- `LICENSE`（PolyForm Noncommercial 1.0.0，作者 Jennifer Fang 署名与版权声明原样保留）。
- 桌面图标读取/绘制机制（Desktop.cs、Stage.cs）、动作数据管线（MotionClip.cs）、节拍检测（BeatAnalyzer/BeatClock）、热键线程（HotKeys.cs）、舞台窗口层级与桌面恢复机制。
- `app.ico` 程序图标。
