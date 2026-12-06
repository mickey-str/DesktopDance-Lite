using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopDance
{
    public enum DanceState { Idle, Preparing, Running, Stopping }

    /// <summary>在一个单独的 STA 线程上跑一段活（读桌面要用 COM，不能卡住界面）。</summary>
    public static class StaWorker
    {
        public static void Run(Action work)
        {
            var th = new Thread(() =>
            {
                try { work(); }
                catch (Exception ex) { Log.Write("后台任务出错：" + ex); }
                finally
                {
                    try { Dispatcher.CurrentDispatcher.InvokeShutdown(); } catch { }
                }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Name = "shell-worker";
            th.Start();
        }
    }

    /// <summary>
    /// 总控（DesktopDance Lite）：启动即开始，一直跳下去，像壁纸一样常驻。
    /// 上游 DesktopDance DanceController 的精简版 + 「常驻壁纸」改造：
    /// 舞台窗口鼠标穿透，跳舞时桌面图标、任务栏、别的应用都能正常点。
    /// 退出：点中篮球（关闭键），或按 Esc（紧急退出）。
    /// 安全模型不变：真实桌面图标从头到尾不被移动、不被隐藏、不被改名；
    /// 我们只是在它们上方盖一个属于本进程的窗口。窗口没了，桌面就是原样。
    /// </summary>
    public sealed class DanceController
    {
        /// <summary>多少图标上场跳舞（桌面图标不够时借已安装应用的图标补位，只显示不建文件）。</summary>
        public const int TargetCount = 48;

        readonly Dispatcher dispatcher;
        public DanceState State { get; private set; } = DanceState.Idle;
        /// <summary>舞台撤掉、桌面已恢复时触发（在界面线程上）。正常模式下 Program 用它退出程序。</summary>
        public event Action? Finished;
        /// <summary>鼠标点中了「篮球」（关闭键）。在界面线程上触发。</summary>
        public event Action? BallClicked;
        public readonly HotKeys HotKeys = new HotKeys();

        StageWindow? stage;
        List<DancerItem> items = new List<DancerItem>();
        LoadResult? load;
        int dancerCount;                 // items 里前这么多个在跳舞；后面的桌面图标留在原位不动
        int bystanders;                  // 留在原位不动的桌面图标有几个
        readonly Choreographer choreo = new Choreographer();
        readonly BeatAnalyzer analyzer = new BeatAnalyzer();
        readonly BeatClock clock = new BeatClock();
        readonly SongPlayer songPlayer;
        int prepareToken;
        bool ticking;
        volatile bool stageUp;

        RectD visibleLocal;
        double stageW, stageH;
        double lastTick;
        double tempoRate = 1;            // 「打篮球」随音乐快慢的播放倍率（平滑后的）
        Pose[] lastPoses = Array.Empty<Pose>();
        Pose[]? transFrom;
        double transStart, transDur = 0.6, transStagger;
        int frames;
        double fpsStamp;
        bool lmbDown;                    // 上一帧鼠标左键是不是按下的（轮询检测「点中篮球」）

        // 篮球在屏幕上的圆形区域：每一帧更新，鼠标钩子线程点击时用它判断有没有点中篮球（= 关闭键）
        readonly object ballGate = new object();
        int ballCx, ballCy;
        double ballR;
        bool ballVisible;
        int monX, monY, monH;
        double screenScale = 1, iconDip = 48;

        public DanceController(Dispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            songPlayer = new SongPlayer(analyzer);
        }

        public bool IsActive => State == DanceState.Running;
        /// <summary>舞台窗口现在是不是盖在桌面上（热键线程会读）。</summary>
        public bool StageUp => stageUp;
        public int Bpm => (int)M.Round(clock.Bpm);
        public int Fps { get; private set; }
        public int DesktopCount { get; private set; }
        public int GuestCount => Math.Max(0, items.Count - DesktopCount);
        public int DancerCount => dancerCount;
        public int Bystanders => bystanders;
        public double BeatNow => clock.Beat;
        public bool BeatLocked => clock.Locked;
        public int OnsetCount => analyzer.DetectedOnsets;
        public bool SongPlaying => songPlayer.Playing;
        public bool SongHearing => songPlayer.Hearing;
        public double SongPosition => songPlayer.Position;
        /// <summary>舞台窗口开出来后自己检查到的层级情况（写日志和测试报告用）。</summary>
        public string StageLayerNote => stage?.LayerNote ?? "";
        public string AudioDebug => analyzer.DebugSummary() + "，" + (clock.Locked ? "已跟上声音" : "没有声音");

        /// <summary>点（屏幕坐标）是否落在篮球上。鼠标钩子线程调用；点中了就是「按关闭键」。</summary>
        public bool HitBall(int x, int y)
        {
            lock (ballGate)
            {
                if (!ballVisible) return false;
                double dx = x - ballCx, dy = y - ballCy;
                return dx * dx + dy * dy <= ballR * ballR;
            }
        }

        /// <summary>篮球现在在屏幕上的圆形区域（给核对测试和自己检查用）。</summary>
        public bool TryGetBallScreen(out int x, out int y, out double r)
        {
            lock (ballGate) { x = ballCx; y = ballCy; r = ballR; return ballVisible; }
        }

        void SetState(DanceState s) => State = s;

        // ================= 开始 =================

        /// <summary>启动即调用：读桌面图标，搭舞台，开音乐，开始跳舞。</summary>
        public void Start()
        {
            if (State != DanceState.Idle) return;
            SetState(DanceState.Preparing);
            int token = ++prepareToken;
            Log.Write("开始准备：目标 " + TargetCount + " 个图标，篮球用第一个图标");
            LoadAsync(TargetCount, "", token);
        }

        void LoadAsync(int target, string ball, int token)
        {
            StaWorker.Run(() =>
            {
                LoadResult res;
                try { res = DesktopLoader.Load(target, ball); }
                catch (Exception ex)
                {
                    Log.Write("读取桌面出错：" + ex);
                    res = new LoadResult();
                    res.Diag.Add("读取桌面出错：" + ex.Message);
                }
                dispatcher.BeginInvoke(new Action(() => OnLoaded(res, token)));
            });
        }

        void OnLoaded(LoadResult res, int token)
        {
            if (token != prepareToken) return;
            if (State != DanceState.Preparing) return;
            foreach (string d in res.Diag) Log.Write("  " + d);
            if (res.Items.Count == 0)
            {
                Log.Write("没有可用的桌面图标，退出");
                SetState(DanceState.Idle);
                Finished?.Invoke();
                return;
            }
            load = res;
            items = res.Items;
            DesktopCount = res.DesktopCount;
            // 「数量」是多少，就有多少个图标跳舞。桌面图标比它多时，排在前面的跳，其余的留在原位不动。
            dancerCount = Math.Min(items.Count, Math.Max(1, TargetCount));
            bystanders = 0;
            for (int i = dancerCount; i < items.Count; i++) if (!items[i].IsGuest) bystanders++;
            ScreenInfo sc = res.Screen;
            double k = sc.Scale;
            stageW = sc.MonW / k;
            stageH = sc.MonH / k;
            monX = sc.MonX; monY = sc.MonY; monH = sc.MonH;
            screenScale = k;
            iconDip = res.IconDip;
            visibleLocal = new RectD((sc.WorkX - sc.MonX) / k, (sc.MonY + sc.MonH - sc.WorkY - sc.WorkH) / k, sc.WorkW / k, sc.WorkH / k);
            AssignHomes(res);

            try
            {
                var host = new StageHost(stageW, stageH, res.IconDip, res.CellW - 6, k, items);
                host.SetCurtain(res.Curtain, res.CurtainColor);
                var wnd = new StageWindow(sc, host);
                Begin(wnd, res);
            }
            catch (Exception ex)
            {
                Log.Write("搭舞台出错：" + ex);
                Teardown("搭舞台出错：" + ex.Message);
            }
        }

        /// <summary>原位：真实图标用资源管理器里的位置；拿不到位置的和补位图标排进默认网格里还空着的格子。</summary>
        void AssignHomes(LoadResult res)
        {
            var taken = new List<Vec>();
            foreach (var it in items) if (it.HasPos) taken.Add(it.Home);
            int slot = 0;
            foreach (var it in items)
            {
                if (it.HasPos) continue;
                Vec p = GridHome(slot, res);
                int guard = 0;
                while (guard < 600 && taken.Exists(t => Math.Abs(t.X - p.X) < res.CellW * 0.9 && Math.Abs(t.Y - p.Y) < res.CellH * 0.9))
                {
                    slot++; guard++;
                    p = GridHome(slot, res);
                }
                it.Home = p;
                taken.Add(p);
                slot++;
            }
        }

        /// <summary>仿 Windows 桌面的默认排列：从左上角开始，一列一列往右排。</summary>
        Vec GridHome(int slot, LoadResult res)
        {
            RectD v = visibleLocal;
            int rows = Math.Max(1, (int)((v.H - 10) / res.CellH));
            int col = slot / rows, row = slot % rows;
            return new Vec(v.MinX + res.CellW / 2 + col * res.CellW, v.MaxY - 6 - res.IconDip / 2 - row * res.CellH);
        }

        void Begin(StageWindow wnd, LoadResult res)
        {
            stage = wnd;
            var homes = new Vec[items.Count];
            for (int i = 0; i < items.Count; i++) homes[i] = items[i].Home;
            choreo.Homes = homes;
            choreo.Amp = 1;
            choreo.IconSize = res.IconDip;
            choreo.Clip = MotionClip.LoadDefault();
            choreo.BallIndex = 0;
            LayoutStage();
            clock.Reset();
            analyzer.Reset();
            tempoRate = 1;
            Pose[] home = HomePoses(0);
            choreo.Reset();
            wnd.Host.Apply(home);
            lastPoses = home;
            wnd.Open();
            stageUp = true;
            BeginTransition(home, 1.1, 0.5);
            HotKeys.SetEscape(true);

            frames = 0;
            lastTick = Clock.Now;
            fpsStamp = lastTick;
            if (!ticking) { CompositionTarget.Rendering += OnRendering; ticking = true; }
            SetState(DanceState.Running);
            StartAudio();
            Log.Write("打篮球动作：" + (choreo.Clip == null ? "手写动作（没有动作数据）" : "动作数据 " + choreo.Clip.Duration.ToString("0.0") + " 秒"));
            Log.Write("开始：跳舞 " + dancerCount + " 个，留在原位 " + bystanders + " 个；桌面图标 " + DesktopCount + " 个，补位 " + GuestCount + " 个；" +
                      res.CurtainNote + "；图标位置" + (res.PositionsFromShell ? "来自资源管理器" : "未知（从默认网格出发）"));
        }

        // ================= 停止 / 紧急恢复 =================

        /// <summary>正常停止：图标飞回原位后撤掉舞台。animated=false 时立刻撤。</summary>
        public void Stop(bool animated)
        {
            if (State == DanceState.Idle) return;
            if (State == DanceState.Running && animated)
            {
                StopAudio();
                State = DanceState.Stopping;
                BeginTransition(lastPoses, 0.45, 0.1);
            }
            else Teardown();
        }

        /// <summary>紧急恢复（Esc / 出错 / 屏幕设置变了）：不做动画，立刻撤掉舞台。</summary>
        public void EmergencyRestore(string? why = null)
        {
            if (State == DanceState.Idle && stage == null) return;
            Teardown(why);
        }

        /// <summary>problem：出了问题才传（写日志用）；正常恢复不用说什么。撤舞台后触发 Finished。</summary>
        void Teardown(string? problem = null)
        {
            prepareToken++;
            if (ticking) { CompositionTarget.Rendering -= OnRendering; ticking = false; }
            StopAudio();
            StageWindow? w = stage;
            stage = null;
            if (w != null)
            {
                try { w.Close(); } catch (Exception ex) { Log.Write("关舞台窗口出错：" + ex.Message); }
            }
            stageUp = false;
            HotKeys.SetEscape(false);
            lmbDown = false;
            lock (ballGate) ballVisible = false;                    // 舞台没了，篮球也就不再可点
            Dictionary<string, POINT>? before = load != null && load.PositionsFromShell ? load.Snapshot : null;
            load = null;
            items = new List<DancerItem>();
            lastPoses = Array.Empty<Pose>();
            transFrom = null;
            Fps = 0;
            SetState(DanceState.Idle);
            Log.Write("已恢复桌面" + (problem != null ? "（" + problem + "）" : ""));
            if (before != null && before.Count > 0) VerifyPositions(before);
            Finished?.Invoke();
        }

        /// <summary>
        /// 结束后只读复核：再问一遍每个图标的位置，和开始前比。
        /// 本程序从不移动图标，所以正常应该一个都没变；这里只报告，不写回任何东西。
        /// </summary>
        void VerifyPositions(Dictionary<string, POINT> before)
        {
            StaWorker.Run(() =>
            {
                Dictionary<string, POINT>? now = DesktopLoader.ReadPositions();
                if (now == null) { Log.Write("复核图标位置：问不到桌面视图，跳过"); return; }
                int moved = 0, same = 0;
                foreach (var kv in before)
                {
                    if (!now.TryGetValue(kv.Key, out POINT p)) continue;
                    if (p.X == kv.Value.X && p.Y == kv.Value.Y) same++; else moved++;
                }
                Log.Write(moved == 0
                    ? "已复核：" + same + " 个桌面图标的位置和开始前一样"
                    : "注意：有 " + moved + " 个桌面图标的位置和开始前不一样（本程序不会移动图标，可能是系统或你自己动的）");
            });
        }

        // ================= 音频 =================

        /// <summary>开始播放内置歌曲（循环），并把它的采样喂给节拍检测。</summary>
        void StartAudio()
        {
            analyzer.Reset();
            songPlayer.Start();
        }

        /// <summary>停止音乐并释放音频资源。</summary>
        void StopAudio()
        {
            try { songPlayer.Stop(); } catch (Exception ex) { Log.Write("停止声音出错：" + ex.Message); }
        }

        // ================= 布局与过渡 =================

        Pose[] HomePoses(double guestAlpha)
        {
            var p = new Pose[items.Count];
            for (int i = 0; i < items.Count; i++)
                p[i] = new Pose(items[i].Home, 0, 1, 1, items[i].IsGuest ? guestAlpha : 1, i);
            return p;
        }

        /// <summary>只取跳舞的那一批（items 里排在前面的 dancerCount 个）。</summary>
        Pose[] Dancing(Pose[] all)
        {
            if (all.Length <= dancerCount) return all;
            var d = new Pose[dancerCount];
            Array.Copy(all, d, dancerCount);
            return d;
        }

        /// <summary>跳舞的那一批后面接上不跳的：桌面图标留在原位不动；没上场的借用图标不显示。</summary>
        Pose[] WithBystanders(Pose[] dancing)
        {
            if (dancing.Length >= items.Count) return dancing;
            var all = new Pose[items.Count];
            Array.Copy(dancing, all, dancing.Length);
            for (int i = dancing.Length; i < all.Length; i++)
                all[i] = new Pose(items[i].Home, 0, 1, 1, items[i].IsGuest ? 0 : 1, i - 10000);     // z 很小：跳舞的图标从它们上面经过
            return all;
        }

        void BeginTransition(Pose[] startPoses, double dur, double stagger)
        {
            transFrom = startPoses;
            transStart = Clock.Now;
            transDur = dur;
            transStagger = stagger;
        }

        /// <summary>舞台范围：全屏 = 任务栏以外的工作区。</summary>
        void LayoutStage()
        {
            StageWindow? wnd = stage;
            if (wnd == null) return;
            RectD dance = visibleLocal.Inset(56, 0);
            dance.Y += 40;
            dance.H -= 40 + 30;
            choreo.Stage = dance;
        }

        // ================= 每一帧 =================

        void OnRendering(object? sender, EventArgs e)
        {
            double now = Clock.Now;
            double dt = Math.Min(Math.Max(now - lastTick, 0), 0.05);
            if (dt <= 0) return;                                  // 同一帧里被叫了两次
            lastTick = now;
            StageWindow? wnd = stage;
            if ((State != DanceState.Running && State != DanceState.Stopping) || wnd == null) return;

            frames++;
            if (now - fpsStamp >= 1)
            {
                Fps = (int)M.Round(frames / (now - fpsStamp));
                frames = 0;
                fpsStamp = now;
            }

            Pose[] poses;
            if (State == DanceState.Stopping)
            {
                poses = HomePoses(0);
            }
            else
            {
                BeatAnalyzer.Features feat = analyzer.Drain(now);
                double dBeat = clock.Update(dt, now, feat, 1);
                // 「打篮球」跟音乐的方式：歌快动作就快、歌慢动作就慢（100 拍 = 原速，范围 0.75–1.4 倍）。
                // 速度是慢慢滑过去的（约 2 秒），不在鼓点上做任何瞬间变化，所以不会抖。
                // 音乐没在播或没跟上节拍时回到原速。
                bool following = songPlayer.Playing && songPlayer.Hearing && clock.Locked;
                double tempoTarget = following ? Math.Min(Math.Max(clock.Bpm / 100, 0.75), 1.4) : 1;
                tempoRate += (tempoTarget - tempoRate) * Math.Min(1, dt / 2.0);
                choreo.ClipRate = tempoRate;
                poses = WithBystanders(choreo.Poses(dancerCount, new Tempo { Beat = clock.Beat, DBeat = dBeat, Dt = dt, Energy = clock.Energy, Pulse = clock.Pulse }));
            }

            Pose[]? startPoses = transFrom;
            if (startPoses != null && startPoses.Length == poses.Length)
            {
                double el = now - transStart;
                int n = Math.Max(poses.Length, 1);
                for (int i = 0; i < poses.Length && i < dancerCount; i++)
                {
                    double ti = (el - transStagger * i / n) / transDur;
                    poses[i] = Pose.Mix(startPoses[i], poses[i], M.Smooth(ti));
                }
                if (el >= transDur + transStagger)
                {
                    transFrom = null;
                    if (State == DanceState.Stopping) { Teardown(); return; }
                }
            }
            else if (State == DanceState.Stopping)
            {
                Teardown();
                return;
            }

            // 不让任何跳舞的图标跑到任务栏下面或屏幕外面（留在原位的不用管）
            RectD safe = visibleLocal.Inset(22, 22);
            for (int i = 0; i < poses.Length && i < dancerCount; i++)
            {
                Vec p = poses[i].P;
                poses[i].P = new Vec(M.Clamp(p.X, safe.MinX, safe.MaxX), M.Clamp(p.Y, safe.MinY, safe.MaxY));
            }
            UpdateBallScreen(poses);
            PollBallClick();
            wnd.Host.Apply(poses);
            lastPoses = poses;
        }

        /// <summary>
        /// 关闭键 = 篮球：每帧轮询鼠标左键，按下那一刻看光标是不是落在篮球上。
        /// 不用全局鼠标钩子（杀软对 WH_MOUSE_LL 很敏感，容易误报），成本也更低。
        /// </summary>
        void PollBallClick()
        {
            if (State != DanceState.Running) { lmbDown = false; return; }
            bool down = (Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) != 0;
            bool was = lmbDown;
            lmbDown = down;
            if (down && !was && Native.GetCursorPos(out POINT pt) && HitBall(pt.X, pt.Y))
                BallClicked?.Invoke();
        }

        /// <summary>
        /// 记下这一帧篮球在屏幕上的圆形区域（点中了就是「按关闭键」）。
        /// 舞台坐标：原点左下、y 向上、单位 DIP；屏幕坐标：物理像素、原点左上。
        /// </summary>
        void UpdateBallScreen(Pose[] poses)
        {
            int bi = choreo.BallIndex;
            bool on = State == DanceState.Running && bi >= 0 && bi < poses.Length && bi < dancerCount;
            if (on)
            {
                Pose b = poses[bi];
                if (b.Alpha > 0.25)
                {
                    double sx = M.Clamp(Math.Abs(b.Sx), 0.05, 3);
                    double radius = Math.Max(16, iconDip * 0.5 * sx * screenScale + 8);       // 稍放宽，好点中
                    int cx = monX + (int)Math.Round(b.P.X * screenScale);
                    int cy = monY + monH - (int)Math.Round(b.P.Y * screenScale);
                    lock (ballGate) { ballCx = cx; ballCy = cy; ballR = radius; ballVisible = true; }
                    return;
                }
            }
            lock (ballGate) ballVisible = false;
        }
    }
}
