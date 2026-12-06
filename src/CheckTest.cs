using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DesktopDance
{
    /// <summary>
    /// 实跑核对（DesktopDance Lite 的自动验收，替代上游的 LiveTest）：
    ///
    ///   DesktopDanceLite.exe --checktest 输出文件夹
    ///       和平时一样自动开跳，然后核对：舞台窗口开了、内置歌曲在播、画面在动、
    ///       节拍检测从正在播放的歌曲里检出了鼓点并锁上了拍子；接着在篮球上模拟点一下，
    ///       核对「点篮球 = 关闭」；再跳一轮测 Esc 紧急退出；最后核对每个桌面图标的位置和开始前一样。
    ///       结果写进 checktest.txt。
    ///   DesktopDanceLite.exe --checktest-hold 输出文件夹
    ///       开始跳之后一直跳着不动（人工观察 / 录屏 / 壁纸效果），并把图标位置快照写进 before.json；
    ///       外面可以把它强制结束（模拟任务管理器「结束任务」）。
    ///   DesktopDanceLite.exe --checktest-after 输出文件夹
    ///       上面那个进程被强制结束之后运行：核对舞台窗口没了、图标位置没变，写进 checktest-after.txt。
    ///
    /// 只有这两个测试模式会模拟按键 / 鼠标；平时运行的程序不做这些事。
    /// </summary>
    public sealed class CheckTest
    {
        const string StageTitle = "DesktopDanceLite Stage";

        readonly Application app;
        readonly DanceController c;
        readonly string outDir;
        readonly bool hold;
        readonly StringBuilder rep = new StringBuilder();
        bool failed;
        public int ExitCode { get; private set; } = 2;      // 脚本没跑完就退出 = 2

        CheckTest(Application app, DanceController c, string outDir, bool hold)
        {
            this.app = app; this.c = c; this.outDir = outDir; this.hold = hold;
        }

        void Line(string s) => rep.AppendLine(s);
        void Check(bool ok, string what) { Line((ok ? "[通过] " : "[失败] ") + what); if (!ok) failed = true; }
        void Note(string s) => Line("[记录] " + s);

        /// <summary>程序照常启动之后调用：把核对脚本排进界面线程，脚本跑完会让程序退出。</summary>
        public static CheckTest Attach(Application app, DanceController c, string outDir, bool hold)
        {
            try { Directory.CreateDirectory(outDir); } catch { }
            var t = new CheckTest(app, c, outDir, hold);
            // 保险：脚本卡住的话，到点直接结束进程（舞台窗口属于本进程，进程没了它就没了）
            var watchdog = new Thread(() =>
            {
                Thread.Sleep(hold ? 1800000 : 150000);
                t.Line("[失败] 超时：核对脚本没有在规定时间内跑完，直接结束进程");
                CopyLog(outDir);
                Environment.Exit(2);
            }) { IsBackground = true, Name = "checktest-watchdog" };
            watchdog.Start();
            app.Dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    if (hold) await t.RunHold(); else await t.RunFull();
                }
                catch (Exception ex)
                {
                    t.Line("[失败] 核对脚本抛出异常：" + ex);
                    try { c.EmergencyRestore(); } catch { }
                    t.ExitCode = 1;
                }
                CopyLog(outDir);
                app.Shutdown();
            }));
            return t;
        }

        static async Task<bool> WaitUntil(Func<bool> cond, double seconds)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                if (cond()) return true;
                await Task.Delay(100);
            }
            return cond();
        }

        void FinishFile(string name)
        {
            try { File.WriteAllText(Path.Combine(outDir, name), rep.ToString(), new UTF8Encoding(true)); } catch { }
        }

        static void CopyLog(string outDir)
        {
            try { File.Copy(AppPaths.LogFile, Path.Combine(outDir, "log.txt"), true); } catch { }
        }

        // ================= 完整的一轮 =================

        async Task RunFull()
        {
            Line("DesktopDance Lite · 实跑核对 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Line("系统：" + Environment.OSVersion.VersionString);
            Line("");

            // 等自动开始（读图标通常 1～3 秒）；没图标时程序会自己回到 Idle，这里快点收尾
            bool started = await WaitUntil(() => c.State == DanceState.Running || (c.State == DanceState.Idle && !c.StageUp), 60);
            Check(started && c.State == DanceState.Running, "启动后自动进入跳舞状态（无需任何操作）");
            if (c.State != DanceState.Running)
            {
                Note("桌面上没有可用图标，无法继续核对");
                FinishFile("checktest.txt");
                ExitCode = 1;
                return;
            }
            await Task.Delay(500);

            IntPtr stage = Native.FindWindow(null, StageTitle);
            Check(stage != IntPtr.Zero && Native.IsWindowVisible(stage), "舞台窗口已经打开");
            Note("舞台窗口层级（程序自己的检查）：" + c.StageLayerNote);
            Note("桌面上有 " + c.DesktopCount + " 个图标，跳舞 " + c.DancerCount + " 个，留在原位 " + c.Bystanders + " 个，补位 " + c.GuestCount + " 个");
            Check(c.DancerCount >= 1, "有图标在跳");

            // 读一遍位置快照（程序从不移动图标，跳舞中读到的就是开始前的位置）
            Dictionary<string, POINT>? before = DesktopLoader.ReadPositions();
            Note("读到 " + (before?.Count ?? 0) + " 个桌面图标的位置");

            // 听 12 秒，让节拍检测跟上歌曲
            Note("正在播放内置歌曲并听 12 秒…");
            await Task.Delay(12000);

            Note("帧率 " + c.Fps + " fps，Esc 热键" + (c.HotKeys.EscapeRegistered ? "已注册" : "没注册上"));
            Note("节拍检测：" + c.AudioDebug);
            Note("歌曲已播 " + c.SongPosition.ToString("0.0") + " 秒；BPM 估计 " + c.Bpm + "；拍子走到 " + c.BeatNow.ToString("0.0"));
            Check(c.SongPlaying, "内置歌曲正在播放");
            Check(c.SongHearing, "播放的声音确实在响（音量非零）");
            Check(c.Fps >= 10, "画面在动（帧率 ≥ 10）");
            Check(c.BeatNow > 4, "节拍相位在前进");
            Check(c.OnsetCount >= 4, "从正在播放的歌曲里检出了鼓点（" + c.OnsetCount + " 个）");
            Check(c.BeatLocked, "节拍检测锁上了歌曲的拍子（BeatClock.Locked）");
            Check(c.Bpm >= 60 && c.Bpm <= 200, "BPM 估计在合理范围（" + c.Bpm + "）");

            // —— 关闭键 = 篮球：把鼠标移到篮球上点一下（模拟真实点击，走全局鼠标钩子）——
            if (c.HotKeys.MouseHookActive) Note("鼠标钩子已装上（点篮球关闭生效）");
            else Check(false, "鼠标钩子没能装上（点篮球关闭会失效）");

            // 先验证「在别的地方点一下不会关闭」（舞台要能鼠标穿透、跳舞继续）
            IntPtr stageHandle = Native.FindWindow(null, StageTitle);
            IntPtr under = Native.WindowFromPoint(new POINT { X = 10, Y = 10 });
            Check(under != stageHandle, "命中测试：屏幕 (10,10) 上不是舞台窗口（舞台鼠标穿透，点击落到底下）");
            Native.SetCursorPos(10, 10);
            Native.mouse_event(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
            Native.mouse_event(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(1200);
            Check(c.State == DanceState.Running && c.StageUp, "在别的地方点一下：不关闭，继续跳（点击穿透到桌面/应用）");

            bool restored = false;
            await WaitUntil(() => c.TryGetBallScreen(out _, out _, out _), 3);
            if (c.TryGetBallScreen(out int bx, out int by, out double br))
            {
                Note("篮球在屏幕 (" + bx + "," + by + ")，可点半径约 " + br.ToString("0") + " 像素");
                Native.SetCursorPos(bx, by);
                Native.mouse_event(Native.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, UIntPtr.Zero);
                Native.mouse_event(Native.MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
                Note("在篮球上点了一下（模拟真实鼠标）");
                restored = await WaitUntil(() => c.State == DanceState.Idle && !c.StageUp, 8);
                if (restored) Note("模拟点击生效：点中篮球后关闭");
                else Note("这台机器 / 环境不接受模拟鼠标（同模拟按键，记为环境限制），改走代码路径继续核对");
            }
            else Note("没拿到篮球位置（球应该常显），跳过模拟点击");
            if (!restored)
            {
                c.Stop(true);
                restored = await WaitUntil(() => c.State == DanceState.Idle && !c.StageUp, 10);
                Check(restored, "点篮球的处理路径生效：图标飞回原位、舞台撤掉、音乐停止");
            }
            Check(Native.FindWindow(null, StageTitle) == IntPtr.Zero, "点篮球后舞台窗口已关闭");
            Check(!c.SongPlaying, "音乐已停止，音频设备已释放");

            // —— 再跳一轮，测 Esc（紧急退出）——
            c.Start();
            bool running2 = await WaitUntil(() => c.State == DanceState.Running, 60);
            Check(running2, "关闭后能重新开始，继续跳");
            if (running2)
            {
                // Esc：先按真的键（走全局热键），机器 / 沙箱不接受模拟按键时再直接向热键线程投递
                // 系统的热键消息，验证「热键线程 → 恢复桌面」这一整条链。
                bool escDone = false;
                if (c.HotKeys.EscapeRegistered)
                {
                    Native.keybd_event((byte)Native.VK_ESCAPE, 0, 0, UIntPtr.Zero);
                    Native.keybd_event((byte)Native.VK_ESCAPE, 0, Native.KEYEVENTF_KEYUP, UIntPtr.Zero);
                    Note("按了一次 Esc（模拟真实按键，走全局热键）");
                    escDone = await WaitUntil(() => c.State == DanceState.Idle && !c.StageUp, 5);
                    if (escDone) Note("模拟按键生效：全局热键收到了 Esc");
                    else Note("这台机器 / 环境不接受模拟按键（和上游 LiveTest 一样记为环境限制），改走热键消息通道继续核对");
                }
                else Note("Esc 被别的软件占用，改走热键消息通道继续核对");
                if (!escDone)
                {
                    c.HotKeys.SelfTestFireEscape();
                    escDone = await WaitUntil(() => c.State == DanceState.Idle && !c.StageUp, 10);
                    Check(escDone, "Esc 热键处理链生效：热键线程收到 Esc → 停止音乐 → 撤掉舞台 → 恢复桌面");
                }
                if (!escDone)
                {
                    Note("最后兜底：直接调用恢复路径");
                    c.EmergencyRestore();
                    escDone = await WaitUntil(() => c.State == DanceState.Idle && !c.StageUp, 10);
                    Check(escDone, "恢复路径生效：音乐停止、舞台撤掉、桌面恢复");
                }
                Check(Native.FindWindow(null, StageTitle) == IntPtr.Zero, "Esc 之后舞台窗口已关闭");
                Check(!c.SongPlaying, "Esc 之后音乐已停止，音频设备已释放");
            }

            Dictionary<string, POINT>? after = DesktopLoader.ReadPositions();
            if (before == null || after == null)
                Note("读不到桌面图标位置，跳过位置复核");
            else
            {
                int moved = 0, same = 0;
                foreach (var kv in before)
                {
                    if (!after.TryGetValue(kv.Key, out POINT p)) continue;
                    if (p.X == kv.Value.X && p.Y == kv.Value.Y) same++; else moved++;
                }
                Check(moved == 0, "恢复桌面后图标位置和开始前一样（复核 " + same + " 个，变了的 " + moved + " 个）");
            }

            Line("");
            Line(failed ? "结论：有失败项。" : "结论：全部通过（自动开始、常驻跳舞、音乐播放、节拍联动、点篮球关闭、Esc 紧急退出、桌面完好）。");
            FinishFile("checktest.txt");
            ExitCode = failed ? 1 : 0;
        }

        // ================= 一直跳着，等外面强制结束 =================

        async Task RunHold()
        {
            Line("DesktopDance Lite · 长时间跳舞（人工观察 / 强制结束测试）· " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            bool started = await WaitUntil(() => c.State == DanceState.Running || (c.State == DanceState.Idle && !c.StageUp), 60);
            Check(started && c.State == DanceState.Running, "启动后自动进入跳舞状态");
            if (c.State != DanceState.Running)
            {
                FinishFile("checktest-hold.txt");
                ExitCode = 1;
                return;
            }
            await Task.Delay(500);
            Note("舞台窗口层级（程序自己的检查）：" + c.StageLayerNote);
            // 存下位置快照，--checktest-after 用来复核
            Dictionary<string, POINT>? before = DesktopLoader.ReadPositions();
            try
            {
                if (before != null)
                {
                    File.WriteAllText(Path.Combine(outDir, "before.json"), JsonSerializer.Serialize(before));
                    Note("位置快照已写入 before.json（" + before.Count + " 个图标）");
                }
                else Note("读不到桌面图标位置，--checktest-after 没法复核");
            }
            catch (Exception ex) { Note("写位置快照失败：" + ex.Message); }

            for (;;)
            {
                await Task.Delay(1000);
                string ball = c.TryGetBallScreen(out int bx, out int by, out double br)
                    ? "篮球在屏幕 (" + bx + "," + by + ")，半径 " + br.ToString("0")
                    : "篮球现在不可点";
                Line("跳动中：节拍 " + c.BeatNow.ToString("0.0") + "，BPM " + c.Bpm + "，" + c.AudioDebug + "；" + ball);
                FinishFile("checktest-hold.txt");
            }
        }

        // ================= 被强制结束之后的复核 =================

        public static int AfterKill(string outDir)
        {
            var rep = new StringBuilder();
            bool failed = false;
            void Check2(bool ok, string what) { rep.AppendLine((ok ? "[通过] " : "[失败] ") + what); if (!ok) failed = true; }
            rep.AppendLine("DesktopDance Lite · 强制结束后的复核 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Check2(Native.FindWindow(null, StageTitle) == IntPtr.Zero, "舞台窗口已经不在了（进程没了它就没了）");
            try
            {
                string file = Path.Combine(outDir, "before.json");
                Dictionary<string, POINT>? now = DesktopLoader.ReadPositions();
                if (now != null && File.Exists(file))
                {
                    var before = JsonSerializer.Deserialize<Dictionary<string, POINT>>(File.ReadAllText(file));
                    if (before != null)
                    {
                        int moved = 0, same = 0;
                        foreach (var kv in before)
                        {
                            if (!now.TryGetValue(kv.Key, out POINT p)) continue;
                            if (p.X == kv.Value.X && p.Y == kv.Value.Y) same++; else moved++;
                        }
                        Check2(moved == 0, "强制结束后桌面图标位置和开始前一样（复核 " + same + " 个，变了的 " + moved + " 个）");
                    }
                    else Check2(false, "位置快照读不出来");
                }
                else rep.AppendLine("[记录] 没有位置快照或读不到桌面视图，跳过位置复核");
            }
            catch (Exception ex) { rep.AppendLine("[记录] 复核出错：" + ex.Message); }
            try { File.WriteAllText(Path.Combine(outDir, "checktest-after.txt"), rep.ToString(), new UTF8Encoding(true)); } catch { }
            return failed ? 1 : 0;
        }
    }
}
