using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DesktopDance
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // 自检（离线：动作数据、编舞数学、内置歌曲 + 节拍检测、机器探测）：
            //   DesktopDanceLite.exe --selftest <输出文件夹>
            if (args.Length >= 1 && args[0] == "--selftest")
                return SelfTest.Run(args.Length >= 2 ? args[1] : "selftest-out");

            // 实跑核对（见 CheckTest.cs）：
            //   --checktest / --checktest-hold 和平时一样把程序开起来，再由脚本代替人去按 Esc；
            //   --checktest-after 是上一个进程被强制结束之后做复核，不开窗口。
            string checkDir = args.Length >= 2 ? args[1] : "checktest-out";
            if (args.Length >= 1 && args[0] == "--checktest-after") return CheckTest.AfterKill(checkDir);
            bool hold = args.Length >= 1 && args[0] == "--checktest-hold";
            bool check = hold || (args.Length >= 1 && args[0] == "--checktest");

            using var mutex = new Mutex(true, "Local\\DesktopDanceLite-single-instance-7d0c1b0e", out bool first);
            if (!first)
            {
                if (check) return 4;          // 测试时不弹窗（没人去点「确定」）
                MessageBox.Show("DesktopDance Lite 已经在运行了。点中跳舞的篮球（或按 Esc）即可关闭。",
                                "DesktopDance Lite", MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }

            string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";
            Log.StartSession("DesktopDance Lite " + version + " · " + Environment.OSVersion.VersionString + " · " + RuntimeInformation.FrameworkDescription);

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var controller = new DanceController(app.Dispatcher);

            // 舞台撤掉（点篮球 / Esc / 出错）后，正常模式下退出程序；测试模式由测试脚本自己收尾。
            CheckTest? test = null;
            if (check) test = CheckTest.Attach(app, controller, checkDir, hold);
            else controller.Finished += () => app.Shutdown();

            // 界面线程上任何没接住的错误：先把舞台撤掉，再说别的。
            app.DispatcherUnhandledException += (s, e) =>
            {
                Log.Write("界面线程出错：" + e.Exception);
                try { controller.EmergencyRestore("程序出了点错，已停止并恢复桌面（详情见日志）"); } catch { }
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("未处理的错误：" + e.ExceptionObject);

            // 关闭键 = 篮球：底层鼠标钩子（在热键线程上）判断这一下有没有点中篮球。
            // 点中了：吞掉这次点击（不落到桌面/应用上），图标飞回原位后关闭舞台、退出程序。
            // 没点中：原样放行，跳舞时点桌面、任务栏、别的应用都完全正常。
            controller.HotKeys.MouseDown = (x, y) =>
            {
                if (!controller.HitBall(x, y)) return false;
                Log.Write("点中篮球：关闭");
                app.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => controller.Stop(true)));
                return true;
            };

            // 热键在自己的线程上。Esc = 紧急退出：停止音乐 → 关闭舞台 → 恢复桌面 → 退出程序。
            // 界面线程 3 秒没反应（卡死）而舞台还盖着桌面：直接结束进程——窗口属于本进程，进程没了它就没了。
            controller.HotKeys.Pressed = id =>
            {
                Log.Write("热键触发：Esc，停止并退出");
                DispatcherOperation op = app.Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => controller.EmergencyRestore()));
                DispatcherOperationStatus st = op.Wait(TimeSpan.FromSeconds(3));
                if (st != DispatcherOperationStatus.Completed && controller.StageUp)
                {
                    Log.Write("界面 3 秒没有响应，直接结束进程（舞台窗口随进程消失，桌面不受影响）");
                    Process.GetCurrentProcess().Kill();
                }
            };
            controller.HotKeys.Start();

            // 分辨率 / 缩放 / 显示器变了：舞台大小就不对了，直接恢复并退出。
            SystemEvents.DisplaySettingsChanged += (s, e) => app.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (controller.State != DanceState.Idle)
                {
                    Log.Write("屏幕设置变了，恢复桌面并退出");
                    controller.EmergencyRestore("屏幕设置变了，已停止并恢复桌面");
                }
            }));

            // 启动 → 读桌面 → 自动播放内置歌曲 → 桌面图标开始跳舞（全自动，无需任何操作）
            controller.Start();
            int code = app.Run();
            controller.HotKeys.Stop();
            Log.Write("退出");
            return test != null ? test.ExitCode : code;
        }
    }
}
