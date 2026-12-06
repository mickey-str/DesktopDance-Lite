using System;
using System.IO;
using System.Reflection;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DesktopDance
{
    /// <summary>
    /// 内置单曲播放器（DesktopDance Lite 的音频核心）。
    /// 把嵌在 exe 里的 MP3 解码成单声道采样，一边送去扬声器循环播放，
    /// 一边原样喂给 BeatAnalyzer 做节拍检测——播放和分析用同一份采样、同一个时钟，
    /// 所以鼓点时刻和听到的声音是对得上的。
    /// 播放跑在 WaveOut 的回调线程上；开始 / 停止由界面线程调用。
    /// </summary>
    public sealed class SongPlayer : IDisposable
    {
        /// <summary>音量（0..1）。0.7 是「适中」，想改大改小只改这里。</summary>
        public const float Volume = 0.7f;

        readonly BeatAnalyzer analyzer;
        readonly object gate = new object();
        WaveOutEvent? output;
        LoopingSongProvider? chain;
        volatile bool wanted;
        double position;
        long lastSound = -100000;
        bool warned;
        float[] mono = new float[8192];

        public SongPlayer(BeatAnalyzer analyzer) { this.analyzer = analyzer; }

        /// <summary>现在是不是在播。</summary>
        public bool Playing
        {
            get
            {
                lock (gate)
                {
                    if (!wanted || output == null) return false;
                    return output.PlaybackState == PlaybackState.Playing;
                }
            }
        }

        /// <summary>最近 4 秒内有没有听到声音。</summary>
        public bool Hearing => (long)(Clock.Now * 1000) - Interlocked.Read(ref lastSound) < 4000;

        /// <summary>开始播放以来一共播了多少秒（用来确认在走）。</summary>
        public double Position { get { lock (gate) return position; } }

        /// <summary>从 exe 里取出内置 MP3。整首歌读进内存，不依赖任何文件路径。</summary>
        static byte[] LoadEmbeddedSong()
        {
            using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream("song.mp3");
            if (s == null) throw new InvalidOperationException("exe 里没有找到内置歌曲（song.mp3）");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        /// <summary>打开解码器：首选 Windows 自带的 ACM MP3 解码，打不开时用 Media Foundation（只支持按路径打开，先写到自己的数据目录）。</summary>
        internal static WaveStream OpenSong(byte[] bytes)
        {
            try
            {
                return new Mp3FileReader(new MemoryStream(bytes, false));
            }
            catch (Exception ex)
            {
                Log.Write("ACM MP3 解码打不开（" + ex.Message + "），改用 Media Foundation");
                try
                {
                    string cache = Path.Combine(AppPaths.Dir, "song-cache.mp3");
                    File.WriteAllBytes(cache, bytes);
                    return new MediaFoundationReader(cache);
                }
                catch (Exception ex2)
                {
                    throw new InvalidOperationException("MP3 解码失败：ACM：" + ex.Message + "；Media Foundation：" + ex2.Message, ex2);
                }
            }
        }

        /// <summary>开始播放（循环）。重复调用没效果；失败只记日志，跳舞照常（用内置 120 拍）。</summary>
        public void Start()
        {
            lock (gate)
            {
                if (wanted || output != null) return;
                try
                {
                    byte[] bytes = LoadEmbeddedSong();
                    chain = new LoopingSongProvider(() => OpenSong(bytes));
                    // 采样点：顺手做音量 + 单声道平均，喂给节拍检测；播放出去的仍是原样多声道
                    var tap = new BeatTapProvider(chain, this);
                    var dev = new WaveOutEvent { DesiredLatency = 150 };
                    dev.Init(tap);
                    dev.PlaybackStopped += OnStopped;
                    dev.Play();
                    output = dev;
                    wanted = true;
                    Log.Write("开始播放内置歌曲，音量 " + Volume.ToString("0.00") + "，缓冲 " + dev.DesiredLatency + " 毫秒");
                }
                catch (Exception ex)
                {
                    Log.Write("播放内置歌曲失败（" + ex.GetType().Name + "：" + ex.Message + "），改用内置节拍继续跳舞");
                    output = null;
                }
            }
        }

        /// <summary>停止播放并释放音频资源。退出前必须调用；可以重复调用。</summary>
        public void Stop()
        {
            WaveOutEvent? dev;
            LoopingSongProvider? provider;
            lock (gate)
            {
                wanted = false;
                dev = output;
                provider = chain;
                output = null;
                chain = null;
            }
            if (dev == null) return;
            try { dev.PlaybackStopped -= OnStopped; } catch { }
            try { dev.Stop(); } catch { }
            try { dev.Dispose(); } catch { }
            try { provider?.Dispose(); } catch { }
            Log.Write("已停止播放并释放音频资源");
        }

        public void Dispose() => Stop();

        void OnStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception != null) Log.Write("声音输出中断：" + e.Exception.Message);
            else if (wanted) Log.Write("声音输出停了（输出设备被拔掉或切换？），图标继续按内置节拍跳");
        }

        /// <summary>播放回调：每个音频缓冲在这里转手给节拍检测（音量已乘上，这里做多声道平均）。</summary>
        void Feed(float[] samples, int offset, int count, int channels, int sampleRate)
        {
            try
            {
                int frames = count / channels;
                if (frames <= 0) return;
                if (mono.Length < frames) mono = new float[frames * 2];
                double now = Clock.Now;
                float inv = 1f / channels;
                float peak = 0;
                for (int j = 0; j < frames; j++)
                {
                    float v = 0;
                    int o = offset + j * channels;
                    for (int c = 0; c < channels; c++) v += samples[o + c];
                    v *= inv;
                    if (float.IsNaN(v) || float.IsInfinity(v)) v = 0;
                    mono[j] = v;
                    float a = Math.Abs(v);
                    if (a > peak) peak = a;
                }
                if (peak > 0.0005f) Interlocked.Exchange(ref lastSound, (long)(now * 1000));
                // startTime 用「这段声音响起的时刻」，和原来听系统声音时一样
                analyzer.Process(mono, frames, sampleRate, now - frames / (double)sampleRate);
                lock (gate) position += frames / (double)sampleRate;
            }
            catch (Exception ex)
            {
                if (!warned) { warned = true; Log.Write("节拍采样点出错：" + ex.Message); }
            }
        }

        /// <summary>把要播的采样顺手喂给节拍检测（顺带乘上音量）。</summary>
        sealed class BeatTapProvider : ISampleProvider
        {
            readonly ISampleProvider source;
            readonly SongPlayer owner;
            public BeatTapProvider(ISampleProvider source, SongPlayer owner) { this.source = source; this.owner = owner; }
            public WaveFormat WaveFormat => source.WaveFormat;

            public int Read(float[] buffer, int offset, int count)
            {
                int got = source.Read(buffer, offset, count);
                if (got > 0)
                {
                    for (int i = 0; i < got; i++) buffer[offset + i] *= Volume;
                    owner.Feed(buffer, offset, got, source.WaveFormat.Channels, source.WaveFormat.SampleRate);
                }
                return got;
            }
        }

        /// <summary>循环播放：一首歌放完，重新开一个解码流从头再来。</summary>
        sealed class LoopingSongProvider : ISampleProvider, IDisposable
        {
            readonly Func<WaveStream> opener;
            WaveStream? stream;
            ISampleProvider? inner;

            public LoopingSongProvider(Func<WaveStream> opener)
            {
                this.opener = opener;
                stream = opener();
                inner = stream.ToSampleProvider();
            }

            public WaveFormat WaveFormat => inner!.WaveFormat;

            public int Read(float[] buffer, int offset, int count)
            {
                int total = 0;
                for (int guard = 0; total < count && guard < 8; guard++)
                {
                    int got = inner!.Read(buffer, offset + total, count - total);
                    if (got > 0) { total += got; continue; }
                    // 放完了：换一个新流，从头再播（循环播放）
                    stream?.Dispose();
                    stream = opener();
                    inner = stream.ToSampleProvider();
                }
                return total;
            }

            public void Dispose()
            {
                try { stream?.Dispose(); } catch { }
                stream = null;
                inner = null;
            }
        }
    }
}
