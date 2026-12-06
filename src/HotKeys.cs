using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace DesktopDance
{
    /// <summary>
    /// 全局热键 + 底层鼠标钩子，都跑在自己的线程上，不依赖界面线程：
    /// - Esc：紧急退出（只在跳舞期间占用，停下来就还给别的程序）；
    /// - 鼠标钩子：只用来判断有没有点中「篮球」——点中了就吞掉这次点击并关闭程序，
    ///   其他任何点击原样放行，所以在跳舞时点桌面图标、点任务栏、点别的应用都完全正常。
    /// 万一界面卡死而舞台还盖着桌面：界面 3 秒没响应就直接结束进程，窗口随进程消失（见 Program）。
    /// </summary>
    public sealed class HotKeys
    {
        public const int IdEscape = 2;
        const uint MsgEscOn = Native.WM_APP + 1, MsgEscOff = Native.WM_APP + 2, MsgQuit = Native.WM_APP + 3;

        readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
        readonly Native.LowLevelMouseProc hookProc;      // 保持委托存活，别被 GC 回收
        Thread? thread;
        uint threadId;
        volatile bool escOk;
        IntPtr hook;

        public HotKeys() { hookProc = HookProc; }

        /// <summary>热键按下时调用（在热键线程上）。参数是 IdEscape。</summary>
        public Action<int>? Pressed;

        /// <summary>鼠标左键按下时调用（在钩子线程上）：参数是屏幕坐标；返回 true = 吞掉这次点击。</summary>
        public Func<int, int, bool>? MouseDown;

        public bool EscapeRegistered => escOk;
        public bool MouseHookActive => hook != IntPtr.Zero;

        public void Start()
        {
            if (thread != null) return;
            thread = new Thread(Loop) { IsBackground = true, Name = "hotkeys" };
            thread.Start();
            ready.Wait(3000);
        }

        void Loop()
        {
            try
            {
                threadId = Native.GetCurrentThreadId();
                Native.PeekMessage(out MSG _, IntPtr.Zero, 0, 0, 0);          // 让系统给这个线程建好消息队列
            }
            finally { ready.Set(); }

            // 底层鼠标钩子：只判断有没有点中篮球；点中了就吞掉，避免这一下同时点到桌面/应用
            try
            {
                hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, hookProc, IntPtr.Zero, 0);
                if (hook == IntPtr.Zero) Log.Write("鼠标钩子没装上（Win32 错误 " + Marshal.GetLastWin32Error() + "），点篮球关闭可能不生效");
            }
            catch (Exception ex) { Log.Write("装鼠标钩子出错：" + ex.Message); }

            while (Native.GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.message == Native.WM_HOTKEY)
                {
                    int id = (int)msg.wParam.ToInt64();
                    Log.Write("热键触发：Esc");
                    try { Pressed?.Invoke(id); } catch (Exception ex) { Log.Write("热键处理出错：" + ex.Message); }
                }
                else if (msg.message == MsgEscOn)
                {
                    if (!escOk)
                    {
                        escOk = Native.RegisterHotKey(IntPtr.Zero, IdEscape, Native.MOD_NOREPEAT, Native.VK_ESCAPE);
                        if (!escOk) Log.Write("热键 Esc 注册失败（可能被别的软件占用），请点篮球关闭");
                    }
                }
                else if (msg.message == MsgEscOff)
                {
                    if (escOk) { Native.UnregisterHotKey(IntPtr.Zero, IdEscape); escOk = false; }
                }
                else if (msg.message == MsgQuit)
                {
                    break;
                }
            }
            if (escOk) Native.UnregisterHotKey(IntPtr.Zero, IdEscape);
            if (hook != IntPtr.Zero)
            {
                try { Native.UnhookWindowsHookEx(hook); } catch { }
                hook = IntPtr.Zero;
            }
        }

        IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && wParam.ToInt64() == Native.WM_LBUTTONDOWN)
                {
                    var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                    var fn = MouseDown;
                    if (fn != null && fn(info.pt.X, info.pt.Y)) return new IntPtr(1);     // 吞掉：点中的是篮球
                }
            }
            catch (Exception ex) { Log.Write("鼠标钩子处理出错：" + ex.Message); }
            return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        /// <summary>跳舞期间占用 Esc；停下来就还给别的程序。</summary>
        public void SetEscape(bool on)
        {
            if (threadId != 0) Native.PostThreadMessage(threadId, on ? MsgEscOn : MsgEscOff, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>只给核对测试用：像系统投递热键消息一样，把「Esc 被按下」发给热键线程（省掉 OS 级的模拟按键，
        /// 有些机器 / 沙箱不接受模拟按键）。平时运行的程序不会走到这里。</summary>
        public void SelfTestFireEscape()
        {
            if (threadId != 0 && escOk) Native.PostThreadMessage(threadId, Native.WM_HOTKEY, new IntPtr(IdEscape), IntPtr.Zero);
        }

        public void Stop()
        {
            if (threadId != 0) Native.PostThreadMessage(threadId, MsgQuit, IntPtr.Zero, IntPtr.Zero);
        }
    }
}
