using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace SimpleZip
{
    /// <summary>把窗口强制带到前台并激活（含 Shell 扩展启动的进程与无 owner 对话框）。</summary>
    public static class WindowActivation
    {
        private const int ASFW_ANY = -1;
        private const int SW_SHOW = 5;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private static readonly IntPtr HWND_TOP = IntPtr.Zero;

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        /// <summary>进程启动时允许自身把窗口置于前台。</summary>
        public static void PrepareProcess()
        {
            try { AllowSetForegroundWindow(ASFW_ANY); } catch { }
        }

        /// <summary>基准/自检模式禁止抢占前台焦点。</summary>
        internal static bool SuppressActivation;

        /// <summary>在窗口加载完成后只执行一次前台激活。</summary>
        public static void Attach(Window window)
        {
            if (window == null || SuppressActivation) return;
            // 已有 Owner 的模态子窗（设置/压缩/解压等）由 WPF/Win32 自动管理前台归属，不再抢占焦点；
            // 离屏预热窗口（ShowActivated=false）也不应激活。
            if (window.Owner != null || !window.ShowActivated) return;
            window.Dispatcher.BeginInvoke(new Action(() => ActivateOnce(window)), DispatcherPriority.Loaded);
        }

        /// <summary>
        /// 提示框（消息/确认/关于）在 Loaded 及首帧延迟阶段调用：只做 Activate + SetWindowPos(SWP_SHOWWINDOW)，
        /// 不执行 AttachThreadInput/SwitchToThisWindow 等前台抢占，避免嵌套模态（压缩框上再弹消息框）停在未激活状态。
        /// </summary>
        public static void AttachPrompt(Window window)
        {
            if (window == null || SuppressActivation) return;
            window.Dispatcher.BeginInvoke(new Action(() => EnsurePromptVisible(window)), DispatcherPriority.Loaded);
        }

        internal static void EnsurePromptVisible(Window window)
        {
            if (window == null || SuppressActivation) return;
            try
            {
                if (!window.IsVisible) return;
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                window.Activate();
                SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                if (!window.IsActive) window.Activate();
            }
            catch { }
        }

        public static void ActivateOnce(Window window)
        {
            if (window == null) return;
            try
            {
                if (!window.IsVisible) return;
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd == hwnd) return;

                AllowSetForegroundWindow(ASFW_ANY);
                uint fgTid = 0;
                if (fgHwnd != IntPtr.Zero)
                {
                    uint pid;
                    fgTid = GetWindowThreadProcessId(fgHwnd, out pid);
                }
                uint curTid = GetCurrentThreadId();
                bool attached = false;
                if (fgTid != 0 && fgTid != curTid)
                    attached = AttachThreadInput(fgTid, curTid, true);
                try
                {
                    ShowWindow(hwnd, SW_SHOW);
                    SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                    BringWindowToTop(hwnd);
                    SetForegroundWindow(hwnd);
                    if (GetForegroundWindow() != hwnd)
                    {
                        SwitchToThisWindow(hwnd, true);
                        SetForegroundWindow(hwnd);
                    }
                }
                finally
                {
                    if (attached) AttachThreadInput(fgTid, curTid, false);
                }

                if (GetForegroundWindow() != hwnd)
                {
                    // 前台锁仍拒绝时，单次临时置顶再取消置顶
                    window.Topmost = true;
                    window.Topmost = false;
                    window.Activate();
                    SetForegroundWindow(hwnd);
                }
                else
                {
                    window.Activate();
                }
            }
            catch { }
        }
    }
}