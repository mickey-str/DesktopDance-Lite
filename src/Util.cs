using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace DesktopDance
{
    /// <summary>二维点 / 向量。舞台坐标：原点在左下角，y 向上（和上游 DesktopDance 一致，画的时候再翻转）。</summary>
    public readonly struct Vec
    {
        public readonly double X, Y;
        public Vec(double x, double y) { X = x; Y = y; }
        public static readonly Vec Zero = new Vec(0, 0);
        public static Vec operator +(Vec a, Vec b) => new Vec(a.X + b.X, a.Y + b.Y);
        public static Vec operator -(Vec a, Vec b) => new Vec(a.X - b.X, a.Y - b.Y);
        public static Vec operator *(Vec a, double k) => new Vec(a.X * k, a.Y * k);
    }

    public struct RectD
    {
        public double X, Y, W, H;
        public RectD(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
        public double MinX => X;
        public double MaxX => X + W;
        public double MidX => X + W / 2;
        public double MinY => Y;
        public double MaxY => Y + H;
        public double MidY => Y + H / 2;
        public RectD Inset(double dx, double dy) => new RectD(X + dx, Y + dy, W - 2 * dx, H - 2 * dy);
    }

    public static class M
    {
        public static double Lerp(double a, double b, double t) => a + (b - a) * t;
        public static Vec Lerp(Vec a, Vec b, double t) => new Vec(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        public static double Clamp(double v, double lo, double hi) => Math.Min(Math.Max(v, lo), hi);
        public static double Smooth(double t) { double x = Clamp(t, 0, 1); return x * x * (3 - 2 * x); }
        public static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);
        public static double Round(double v) => Math.Round(v, MidpointRounding.AwayFromZero);

        /// <summary>稳定的伪随机数（0..1），同样的输入永远得到同样的结果。</summary>
        public static double Hash01(int a, int b)
        {
            unchecked
            {
                ulong x = (ulong)(long)a * 0x9E3779B97F4A7C15UL + (ulong)(long)b * 0xBF58476D1CE4E5B9UL;
                x ^= x >> 30; x *= 0xBF58476D1CE4E5B9UL;
                x ^= x >> 27; x *= 0x94D049BB133111EBUL;
                x ^= x >> 31;
                return (double)(x >> 11) / (double)(1UL << 53);
            }
        }
    }

    /// <summary>一个图标在某一帧的姿态。</summary>
    public struct Pose
    {
        public Vec P;
        public double Rot, Sx, Sy, Alpha, Z;

        public Pose(Vec p, double rot = 0, double sx = 1, double sy = 1, double alpha = 1, double z = 0)
        {
            P = p; Rot = rot; Sx = sx; Sy = sy; Alpha = alpha; Z = z;
        }

        public static Pose Mix(Pose a, Pose b, double t) =>
            new Pose(M.Lerp(a.P, b.P, t), M.Lerp(a.Rot, b.Rot, t), M.Lerp(a.Sx, b.Sx, t),
                     M.Lerp(a.Sy, b.Sy, t), M.Lerp(a.Alpha, b.Alpha, t), t < 0.5 ? a.Z : b.Z);
    }

    /// <summary>全程序共用的时钟（秒）。音频线程和画面线程用同一个，鼓点时刻才对得上。</summary>
    public static class Clock
    {
        static readonly Stopwatch sw = Stopwatch.StartNew();
        public static double Now => sw.Elapsed.TotalSeconds;
    }

    public static class AppPaths
    {
        static string? dir;

        /// <summary>%LocalAppData%\DesktopDanceLite —— 只放日志，不放别的。
        /// 环境变量 DDL_APPDATA_DIR 可以换地方（沙箱 / 便携运行用）。</summary>
        public static string Dir
        {
            get
            {
                if (dir == null)
                {
                    string? env = Environment.GetEnvironmentVariable("DDL_APPDATA_DIR");
                    string d = !string.IsNullOrWhiteSpace(env)
                        ? env
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopDanceLite");
                    try { Directory.CreateDirectory(d); } catch { }
                    dir = d;
                }
                return dir;
            }
        }

        public static string LogFile => Path.Combine(Dir, "desktop-dance-lite.log");
        public static string MotionOverride => Path.Combine(Dir, "basketball-motion.json");
    }

    public static class Log
    {
        static readonly object gate = new object();

        public static void StartSession(string header)
        {
            try
            {
                var fi = new FileInfo(AppPaths.LogFile);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    string old = AppPaths.LogFile + ".old";
                    File.Copy(AppPaths.LogFile, old, true);
                    File.WriteAllText(AppPaths.LogFile, "", Encoding.UTF8);
                }
            }
            catch { }
            Write("======== " + header + " ========");
        }

        public static void Write(string s)
        {
            string line = "[" + DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + "] " + s + Environment.NewLine;
            Debug.Write(line);
            try { lock (gate) File.AppendAllText(AppPaths.LogFile, line, Encoding.UTF8); } catch { }
        }
    }
}
