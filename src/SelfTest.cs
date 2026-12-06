using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DesktopDance
{
    /// <summary>
    /// 自检：DesktopDanceLite.exe --selftest &lt;输出文件夹&gt;
    /// 第一部分是纯计算（动作数据、打篮球队形、节拍检测、内置歌曲 → 节拍联动的离线验证），有一项不对就返回 1。
    /// 第二部分是探测这台机器（读桌面、取图标、铺壁纸、离屏画一张图），只记录，不影响结果。
    /// 不开窗口、不注册热键、不接声卡——那些由 --checktest 在真机上核对。
    /// </summary>
    public static class SelfTest
    {
        static readonly StringBuilder report = new StringBuilder();
        static bool failed;

        static void Line(string s) { report.AppendLine(s); }
        static void Check(bool ok, string what) { Line((ok ? "[通过] " : "[失败] ") + what); if (!ok) failed = true; }

        public static int Run(string outDir)
        {
            try { Directory.CreateDirectory(outDir); } catch { }
            Line("DesktopDance Lite · 自检 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Line("系统：" + Environment.OSVersion.VersionString);
            Line("");
            Line("== 一、计算部分 ==");
            MotionClip? clip = null;
            try { clip = Logic(); }
            catch (Exception ex) { failed = true; Line("[失败] 计算部分抛出异常：" + ex); }

            Line("");
            Line("== 二、探测这台机器（只记录，不算通过或失败）==");
            LoadResult? res = null;
            try { res = Probe(); }
            catch (Exception ex) { Line("探测抛出异常：" + ex); }
            try { Render(outDir, res, clip); }
            catch (Exception ex) { Line("离屏渲染抛出异常：" + ex); }

            Line("");
            Line(failed ? "结论：计算部分有失败项。" : "结论：计算部分全部通过。窗口层级、热键、实际出声没有在这里测（见 --checktest）。");
            try { File.WriteAllText(Path.Combine(outDir, "selftest.txt"), report.ToString(), new UTF8Encoding(true)); } catch { }
            return failed ? 1 : 0;
        }

        static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        static Pose[] GridHomes(int n, double w, double h)
        {
            var p = new Pose[n];
            int rows = Math.Max(1, (int)((h - 60) / 100));
            for (int i = 0; i < n; i++)
                p[i] = new Pose(new Vec(40 + (i / rows) * 76, h - 60 - (i % rows) * 100), 0, 1, 1, 1, i);
            return p;
        }

        static MotionClip? Logic()
        {
            // 1. 动作数据
            MotionClip? clip = MotionClip.LoadEmbedded();
            Check(clip != null, "exe 里带着动作数据，并且能读出来");
            if (clip != null)
            {
                Line("    帧数 " + clip.FrameCount + "，时长 " + clip.Duration.ToString("0.00") + " 秒，最高点 " + clip.MaxY.ToString("0.000") +
                     "，横向 " + clip.MaxAbsX.ToString("0.000") + "，肢体 " + clip.MaxLocalX.ToString("0.000") + "，走位 " + clip.MaxRootX.ToString("0.000"));
                Check(clip.Duration > 5 && clip.Duration < 120, "动作时长合理");
                Check(clip.MaxY > 1.0 && clip.MaxY < 2.5, "小人高度合理（最高点在 1～2.5 个身高之间）");
                bool ok = true;
                double headMin = 9, headMax = -9;
                for (int i = 0; i < 400; i++)
                {
                    MotionClip.Sample s = clip.SampleAt(clip.Duration * 1.5 * i / 400);
                    foreach (Vec j in s.Joints) if (!Finite(j.X) || !Finite(j.Y)) ok = false;
                    if (!Finite(s.Ball.X) || !Finite(s.Ball.Y) || !Finite(s.BallAlpha)) ok = false;
                    double hy = s.Joints[(int)Joint.Nose].Y;
                    headMin = Math.Min(headMin, hy); headMax = Math.Max(headMax, hy);
                }
                Check(ok, "动作数据取样 400 次，全部是正常数字");
                Line("    鼻子高度范围 " + headMin.ToString("0.00") + " ～ " + headMax.ToString("0.00") + "（单位：身高）");
                Check(headMin > 0.2 && headMax < 2.0, "头的位置合理");
            }

            // 2. 打篮球队形 × 全屏 / 竖屏 × 不同数量：25 秒，所有数字正常、范围合理
            var stages = new (string name, RectD r)[]
            {
                ("全屏", new RectD(56, 40, 1920 - 112, 1040 - 70)),
                ("竖屏", new RectD(697, 40, 525, 1040 - 70)),
            };
            foreach (int n in new[] { 5, 12, 48, 96 })
            {
                foreach (var (sname, rect) in stages)
                {
                    var ch = new Choreographer { Stage = rect, IconSize = 48, Clip = clip, BallIndex = 0 };
                    Pose[] home = GridHomes(n, 1920, 1080);
                    var homes = new Vec[n];
                    for (int i = 0; i < n; i++) homes[i] = home[i].P;
                    ch.Homes = homes;
                    ch.Reset();
                    var clock = new BeatClock();
                    var silent = new BeatAnalyzer.Features();
                    bool ok = true;
                    double minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
                    double t = 0;
                    for (int f = 0; f < 1500; f++)
                    {
                        double dt = 1.0 / 60;
                        t += dt;
                        double d = clock.Update(dt, t, silent, 1);
                        Pose[] poses = ch.Poses(n, new Tempo { Beat = clock.Beat, DBeat = d, Dt = dt, Energy = clock.Energy, Pulse = clock.Pulse });
                        if (poses.Length != n) ok = false;
                        foreach (Pose p in poses)
                        {
                            if (!Finite(p.P.X) || !Finite(p.P.Y) || !Finite(p.Rot) || !Finite(p.Sx) || !Finite(p.Sy) || !Finite(p.Alpha)) ok = false;
                            if (p.Sx <= 0 || p.Sy <= 0 || p.Sx > 4 || p.Sy > 4) ok = false;
                            minX = Math.Min(minX, p.P.X); maxX = Math.Max(maxX, p.P.X);
                            minY = Math.Min(minY, p.P.Y); maxY = Math.Max(maxY, p.P.Y);
                        }
                    }
                    // 允许略微出界（外层会夹回安全范围），但不能飞到几个屏幕外
                    bool inRange = minX > -1500 && maxX < 3500 && minY > -1500 && maxY < 2600;
                    Check(ok && inRange, "打篮球 · " + sname + " · " + n + " 个图标：25 秒，数字正常，范围 x " +
                          minX.ToString("0") + "～" + maxX.ToString("0") + "，y " + minY.ToString("0") + "～" + maxY.ToString("0"));
                }
            }

            // 2b. 打篮球：幅度拉到最小 / 最大、鼓点脉冲拉满时，小人不出舞台，而且完全不受鼓点影响
            if (clip != null)
            {
                foreach (var (sname, rect) in stages)
                {
                    foreach (double amp in new[] { 0.3, 1.0, 2.0 })
                    {
                        var a = new Choreographer { Stage = rect, IconSize = 48, Clip = clip, Amp = amp };
                        var b = new Choreographer { Stage = rect, IconSize = 48, Clip = clip, Amp = amp };
                        Pose[] home = GridHomes(48, 1920, 1080);
                        a.Reset();
                        b.Reset();
                        bool same = true;
                        double worst = 0;
                        for (int f = 0; f < 1200; f++)
                        {
                            double dt = 1.0 / 60;
                            Pose[] pa = a.Poses(48, new Tempo { Beat = f / 30.0, DBeat = 1 / 30.0, Dt = dt, Energy = 0.55, Pulse = 0 });
                            Pose[] pb = b.Poses(48, new Tempo { Beat = f / 30.0, DBeat = 1 / 30.0, Dt = dt, Energy = 1, Pulse = 1 });
                            for (int i = 0; i < 48; i++)
                            {
                                if (pa[i].P.X != pb[i].P.X || pa[i].P.Y != pb[i].P.Y || pa[i].Sx != pb[i].Sx || pa[i].Rot != pb[i].Rot) same = false;
                                if (i == 0) continue;                 // 0 号是球，抛出去时允许飞出舞台（外层会夹回屏幕内）
                                double over = Math.Max(Math.Max(rect.MinX - pa[i].P.X, pa[i].P.X - rect.MaxX), Math.Max(rect.MinY - pa[i].P.Y, pa[i].P.Y - rect.MaxY));
                                worst = Math.Max(worst, over);
                            }
                        }
                        Check(same, "打篮球 · " + sname + " · 幅度 " + amp.ToString("0.0") + "：有没有鼓点，画面完全一样（不跟拍）");
                        Check(worst < 400, "打篮球 · " + sname + " · 幅度 " + amp.ToString("0.0") + "：小人基本待在舞台里（身体最多超出舞台 " + worst.ToString("0") + " 点）");
                    }
                }
            }

            // 3. 节拍检测：合成一段 128 BPM 的底鼓，看能不能跟上
            {
                const double sr = 48000, bpm = 128;
                var an = new BeatAnalyzer();
                var clock = new BeatClock();
                int chunk = 480;
                var buf = new float[chunk];
                var rnd = new Random(7);
                double period = 60 / bpm;
                long total = (long)(sr * 14);
                for (long pos = 0; pos < total; pos += chunk)
                {
                    for (int i = 0; i < chunk; i++)
                    {
                        double ts = (pos + i) / sr;
                        double since = ts % period;
                        double kick = 0.6 * Math.Exp(-since / 0.09) * Math.Sin(2 * Math.PI * 100 * since);
                        buf[i] = (float)(kick + (rnd.NextDouble() - 0.5) * 0.01);
                    }
                    double start = pos / sr, now = (pos + chunk) / sr;
                    an.Process(buf, chunk, sr, start);
                    clock.Update(chunk / sr, now, an.Drain(now), 1);
                }
                Line("    合成 128 BPM 底鼓 14 秒 → 检出 " + clock.Bpm.ToString("0.0") + " BPM，" + an.DebugSummary());
                Check(Math.Abs(clock.Bpm - bpm) < 6, "节拍检测能跟上 128 BPM");
                Check(clock.Locked, "有声音时处于「跟随」状态");
                var quiet = new BeatClock();
                var none = new BeatAnalyzer.Features();
                for (int i = 0; i < 600; i++) quiet.Update(1.0 / 60, i / 60.0, none, 1);
                Check(Math.Abs(quiet.Beat - 20) < 0.01 && Math.Abs(quiet.Bpm - 120) < 0.01, "没声音时是 120 BPM 的内置节拍（10 秒走 20 拍）");
            }

            // 4. 内置歌曲 → 节拍检测的离线联动：把 exe 里的 MP3 解码出来喂给 BeatAnalyzer，必须检出鼓点。
            //    这就是实际运行时 SongPlayer 正在做的事，只是不接声卡。
            {
                using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream("song.mp3");
                Check(s != null, "exe 里带着内置歌曲（song.mp3）");
                if (s != null)
                {
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    byte[] bytes = ms.ToArray();
                    WaveStream? wav = null;
                    try
                    {
                        wav = SongPlayer.OpenSong(bytes);
                        Line("    MP3 解码成功（" + wav.GetType().Name + "）");
                    }
                    catch (Exception ex)
                    {
                        Check(false, "MP3 解码失败：" + ex.Message);
                    }
                    if (wav != null)
                    {
                        using (wav)
                        {
                            var smp = wav.ToSampleProvider();
                            int ch = Math.Max(1, smp.WaveFormat.Channels);
                            var an = new BeatAnalyzer();
                            float[] buf = new float[8192 * ch];
                            var mono = new float[8192];
                            double t = 0;
                            int got, rounds = 0;
                            while ((got = smp.Read(buf, 0, buf.Length)) > 0 && t < 90)
                            {
                                int frames = got / ch;
                                if (mono.Length < frames) mono = new float[frames * 2];
                                float inv = 1f / ch;
                                for (int j = 0; j < frames; j++)
                                {
                                    float v = 0;
                                    int o = j * ch;
                                    for (int c = 0; c < ch; c++) v += buf[o + c];
                                    mono[j] = v * inv;
                                }
                                an.Process(mono, frames, smp.WaveFormat.SampleRate, t);
                                t += frames / (double)smp.WaveFormat.SampleRate;
                                rounds++;
                            }
                            var f = an.Drain(t);
                            Line("    歌曲长度约 " + t.ToString("0.0") + " 秒（采样率 " + smp.WaveFormat.SampleRate + "），" + an.DebugSummary());
                            Check(f.Onsets.Count >= 3, "内置歌曲喂给 BeatAnalyzer 检出了 " + f.Onsets.Count + " 个鼓点（节拍联动可用）");
                            Check(rounds > 20, "解码正常出数据（" + rounds + " 段）");
                        }
                    }
                }
            }
            return clip;
        }

        static LoadResult? Probe()
        {
            LoadResult? res = null;
            Exception? err = null;
            var th = new Thread(() =>
            {
                try { res = DesktopLoader.Load(48, ""); }
                catch (Exception ex) { err = ex; }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            if (!th.Join(TimeSpan.FromSeconds(90))) { Line("读桌面 90 秒没返回，放弃"); return null; }
            if (err != null) { Line("读桌面抛出异常：" + err); return null; }
            if (res == null) return null;
            foreach (string d in res.Diag) Line("  " + d);
            int withIcon = res.Items.FindAll(it => it.Icon != null).Count;
            Line("  共 " + res.Items.Count + " 个图标（桌面 " + res.DesktopCount + "，借用 " + (res.Items.Count - res.DesktopCount) + "），取到图片 " + withIcon + " 个");
            Line("  图标位置：" + (res.PositionsFromShell ? "从资源管理器读到了" : "没读到"));
            Line("  " + (res.CurtainNote.Length > 0 ? res.CurtainNote : "遮罩：无"));
            for (int i = 0; i < res.Items.Count && i < 8; i++)
            {
                DancerItem it = res.Items[i];
                Line("    " + (it.IsGuest ? "借用 " : "桌面 ") + it.Name + (it.HasPos ? "  中心 (" + it.PxX.ToString("0") + "," + it.PxY.ToString("0") + ")" : "") +
                     (it.Icon != null ? "  图片 " + it.Icon.PixelWidth + "x" + it.Icon.PixelHeight + " " + it.Icon.Format : "  没有图片"));
            }
            return res;
        }

        /// <summary>离屏画出原位和打篮球的一帧，存成图片，人可以看一眼对不对。</summary>
        static void Render(string outDir, LoadResult? res, MotionClip? clip)
        {
            double scale = res != null ? res.Screen.Scale : 1;
            double w = res != null ? res.Screen.MonW / scale : 1920, h = res != null ? res.Screen.MonH / scale : 1080;
            double iconDip = res != null ? res.IconDip : 48;
            var items = new List<DancerItem>();
            if (res != null) items.AddRange(res.Items);
            for (int i = items.Count; i < 48; i++) items.Add(new DancerItem { Name = "图标 " + (i + 1), IsGuest = true });
            Pose[] home = GridHomes(items.Count, w, h);
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].HasPos) home[i].P = items[i].Home;
            }
            var homes = new Vec[items.Count];
            for (int i = 0; i < items.Count; i++) homes[i] = home[i].P;

            var host = new StageHost(w, h, iconDip, (res != null ? res.CellW : 76) - 6, 1.0, items);
            host.SetCurtain(res?.Curtain, res != null ? res.CurtainColor : Color.FromRgb(32, 36, 48));
            host.SetLabelsVisible(true, -1);
            host.Apply(home);
            Save(host, Path.Combine(outDir, "0-home.jpg"));

            var rect = new RectD(56, 40 + 48, w - 112, h - 48 - 70);
            var ch = new Choreographer { Stage = rect, IconSize = iconDip, Clip = clip, Homes = homes };
            ch.Reset();
            var clock = new BeatClock();
            var silent = new BeatAnalyzer.Features();
            Pose[] poses = home;
            double t = 0;
            for (int f = 0; f < 60 * 14; f++)
            {
                double dt = 1.0 / 60;
                t += dt;
                double d = clock.Update(dt, t, silent, 1);
                poses = ch.Poses(items.Count, new Tempo { Beat = clock.Beat, DBeat = d, Dt = dt, Energy = clock.Energy, Pulse = clock.Pulse });
            }
            host.SetLabelsVisible(false, -1);
            host.Apply(poses);
            Save(host, Path.Combine(outDir, "1-figure.jpg"));
            Line("  离屏渲染：已画出原位和打篮球的一帧（" + (int)w + "x" + (int)h + "），图片在输出文件夹里");
        }

        static void Save(StageHost host, string path)
        {
            RenderTargetBitmap bmp = host.RenderToBitmap();
            var enc = new JpegBitmapEncoder { QualityLevel = 85 };
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
    }
}
