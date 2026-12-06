using System;
using System.Collections.Generic;

namespace DesktopDance
{
    /// <summary>简单的能量 / 鼓点检测。音频线程喂样本，画面线程每帧取结果。上游 DesktopDance BeatAnalyzer 的原样保留。</summary>
    public sealed class BeatAnalyzer
    {
        public struct Onset { public double Time; public float Strength; }

        public sealed class Features
        {
            public List<Onset> Onsets = new List<Onset>();
            public float Level;
            public bool Active;
        }

        readonly object gate = new object();
        readonly List<Onset> pending = new List<Onset>();
        float levelOut;
        double lastLoud = -100;
        int dbgCalls, dbgOnsets;
        float dbgMaxFull;

        // 以下只在音频线程里用
        const int Hop = 512;
        float lp, accLow, accFull;
        int accCount;
        float prevLow, prevFull;
        readonly float[] fluxHist = new float[64];
        int fluxIdx;
        float peak = 1e-4f;
        float smoothed;
        double lastOnset = -100;
        readonly List<Onset> found = new List<Onset>();

        /// <summary>这次启动以来一共检出多少个鼓点（测试和日志用）。</summary>
        public int DetectedOnsets { get { lock (gate) return dbgOnsets; } }

        public string DebugSummary()
        {
            lock (gate) return "收到音频 " + dbgCalls + " 段，检出鼓点 " + dbgOnsets + " 个，最大音量 " + dbgMaxFull.ToString("0.0000");
        }

        public void Reset()
        {
            lock (gate) { pending.Clear(); levelOut = 0; lastLoud = -100; }
        }

        /// <summary>samples：单声道 float。startTime：这段声音响起的时刻（Clock.Now 的时钟）。</summary>
        public void Process(float[] samples, int count, double sampleRate, double startTime)
        {
            if (count <= 0 || sampleRate <= 0) return;
            float a = (float)Math.Exp(-2 * Math.PI * 160 / sampleRate);       // 160Hz 低通，抓底鼓
            found.Clear();
            double loudAt = -1;
            for (int i = 0; i < count; i++)
            {
                float x = samples[i];
                lp = a * lp + (1 - a) * x;
                accLow += lp * lp;
                accFull += x * x;
                accCount++;
                if (accCount >= Hop)
                {
                    float low = (float)Math.Sqrt(accLow / Hop);
                    float full = (float)Math.Sqrt(accFull / Hop);
                    accLow = 0; accFull = 0; accCount = 0;
                    double t = startTime + i / sampleRate;
                    float flux = Math.Max(0, low - prevLow) + 0.4f * Math.Max(0, full - prevFull);
                    prevLow = low; prevFull = full;
                    float mean = 0;
                    for (int k = 0; k < fluxHist.Length; k++) mean += fluxHist[k];
                    mean /= fluxHist.Length;
                    float varSum = 0;
                    for (int k = 0; k < fluxHist.Length; k++) varSum += (fluxHist[k] - mean) * (fluxHist[k] - mean);
                    float std = (float)Math.Sqrt(varSum / fluxHist.Length);
                    fluxHist[fluxIdx] = flux;
                    fluxIdx = (fluxIdx + 1) % fluxHist.Length;
                    if (flux > mean * 1.5f + std * 1.4f + 0.004f && t - lastOnset > 0.24)
                    {
                        lastOnset = t;
                        found.Add(new Onset { Time = t, Strength = Math.Min(1f, flux / (mean + std * 3 + 0.02f)) });
                    }
                    peak = Math.Max(full, peak * 0.9997f);
                    float lv = Math.Min(1f, full / (peak + 1e-5f));
                    smoothed += (lv - smoothed) * (lv > smoothed ? 0.5f : 0.08f);
                    if (full > 0.003f) loudAt = t;
                }
            }
            lock (gate)
            {
                dbgCalls++; dbgOnsets += found.Count; dbgMaxFull = Math.Max(dbgMaxFull, peak);
                pending.AddRange(found);
                if (pending.Count > 64) pending.RemoveRange(0, pending.Count - 64);
                levelOut = smoothed;
                if (loudAt > 0) lastLoud = loudAt;
            }
        }

        /// <summary>取出「到现在为止已经响过」的鼓点。</summary>
        public Features Drain(double now)
        {
            var f = new Features();
            lock (gate)
            {
                for (int i = 0; i < pending.Count;)
                {
                    if (pending[i].Time <= now) { f.Onsets.Add(pending[i]); pending.RemoveAt(i); }
                    else i++;
                }
                f.Level = levelOut;
                f.Active = now - lastLoud < 1.2;
            }
            return f;
        }
    }

    /// <summary>把鼓点变成连续的拍子相位。没有声音时就是一个 120 BPM 的节拍器。上游 DesktopDance BeatClock 的原样保留。</summary>
    public sealed class BeatClock
    {
        public double Bpm { get; private set; } = 120;
        public double Beat { get; private set; }
        public double Energy { get; private set; } = 0.55;
        public double Pulse { get; private set; }
        public bool Locked { get; private set; }

        double lastOnset = -100;
        readonly List<double> iois = new List<double>();
        double strength = 0.6;

        public void Reset()
        {
            Beat = 0; Pulse = 0; Energy = 0.55; iois.Clear(); lastOnset = -100; Locked = false; strength = 0.6;
        }

        /// <summary>返回这一帧前进了多少拍。</summary>
        public double Update(double dt, double now, BeatAnalyzer.Features f, double speed)
        {
            Locked = f.Active;
            if (f.Active)
            {
                Energy += (f.Level - Energy) * Math.Min(1, dt * 8);
                foreach (var o in f.Onsets)
                {
                    // 用鼓点真实响起的时刻（音频是一批一批送来的，会晚一点）
                    strength += (o.Strength - strength) * 0.3;
                    if (iois.Count < 4) Pulse = Math.Max(Pulse, 0.55 + 0.45 * o.Strength);    // 还没摸清速度时，先跟着鼓点闪
                    double ioi = o.Time - lastOnset;
                    lastOnset = o.Time;
                    if (ioi > 0.2 && ioi < 2.0)
                    {
                        double x = ioi;
                        while (x < 0.4) x *= 2;             // 折到 75~150 BPM
                        while (x >= 0.8) x /= 2;
                        iois.Add(x);
                        if (iois.Count > 16) iois.RemoveAt(0);
                        if (iois.Count >= 4)
                        {
                            var sorted = new List<double>(iois);
                            sorted.Sort();
                            double med = sorted[sorted.Count / 2];
                            Bpm += (60 / med - Bpm) * 0.2;
                        }
                    }
                    if (Math.Abs(speed - 1) < 0.06)
                    {
                        // 速度为 1 时把相位往鼓点上靠：鼓点那一刻应该正好是整数拍
                        double atOnset = Beat - (now - o.Time) * Bpm / 60 * speed;
                        double err = atOnset - M.Round(atOnset);
                        if (Math.Abs(err) < 0.3) Beat -= err * 0.25;
                    }
                }
            }
            else
            {
                Energy += (0.55 - Energy) * Math.Min(1, dt * 2);
            }
            double prev = Beat;
            double d = dt * Bpm / 60 * speed;
            Beat += d;
            if (Math.Floor(Beat) > Math.Floor(prev))
                Pulse = Math.Max(Pulse, f.Active ? (iois.Count >= 4 ? 0.5 + 0.5 * strength : 0.3) : 0.9);
            Pulse *= Math.Exp(-dt * 7);
            return d;
        }
    }
}
