using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SimpleZip
{
    /// <summary>
    /// 窗口玻璃/亚克力材质：
    /// - Windows 10 1809+：SetWindowCompositionAttribute + ACCENT_ENABLE_ACRYLICBLURBEHIND
    /// - Windows 11：同一 Acrylic 路径（圆角由 WPF 裁剪 + DWM 圆角偏好共同保证）
    /// - 不支持/关闭系统透明效果/用户选择纯色：自动降级为实色主题背景
    /// - 无边框窗口的缩放命中测试、最大化工作区约束、圆角裁剪统一在这里处理
    /// </summary>
    public static class WindowGlass
    {
        private const int WmGetMinMaxInfo = 0x0024;
        private const int WmNcHitTest = 0x0084;
        private const int AccentEnableAcrylicBlurBehind = 4;
        private const int AccentDisabled = 0;
        private const int DwmwaUseImmersiveDarkModeOld = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaWindowCornerPreference = 33;

        private const int HtClient = 1;
        private const int HtLeft = 10;
        private const int HtRight = 11;
        private const int HtTop = 12;
        private const int HtTopLeft = 13;
        private const int HtTopRight = 14;
        private const int HtBottom = 15;
        private const int HtBottomLeft = 16;
        private const int HtBottomRight = 17;

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public Point Reserved;
            public Point MaxSize;
            public Point MaxPosition;
            public Point MinTrackSize;
            public Point MaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor;
            public Rect Work;
            public int Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private static readonly ConditionalWeakTable<Window, Attachment> Attachments = new ConditionalWeakTable<Window, Attachment>();
        private static bool? _supported;

        public static bool IsSupported()
        {
            if (_supported.HasValue) return _supported.Value;
            bool ok = false;
            try
            {
                if (!SystemParameters.HighContrast)
                {
                    Version v = Environment.OSVersion.Version;
                    if (v.Major > 10 || (v.Major == 10 && v.Build >= 17763)) ok = true;
                    if (ok && !IsSystemTransparencyEnabled()) ok = false;
                }
            }
            catch { ok = false; }
            _supported = ok;
            return ok;
        }

        public static void ResetSupportCache()
        {
            _supported = null;
        }

        private static bool IsSystemTransparencyEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = key?.GetValue("EnableTransparency");
                    if (v is int) return (int)v != 0;
                }
            }
            catch { }
            return true;
        }

        public static bool ShouldUseGlass()
        {
            return IsSupported() && !string.Equals(Settings.WindowMaterial, "solid", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>为窗口挂载玻璃材质与无边框缩放/最大化处理（每个窗口只需调用一次）。</summary>
        public static void Attach(Window window, Border rootBorder, double cornerRadius = 10)
        {
            if (window == null || rootBorder == null) return;
            Attachment existing;
            if (Attachments.TryGetValue(window, out existing))
            {
                existing.RootBorder = rootBorder;
                existing.CornerRadius = cornerRadius;
                existing.Refresh();
                return;
            }
            Attachments.Add(window, new Attachment(window, rootBorder, cornerRadius));
        }

        public static void Refresh(Window window)
        {
            Attachment att;
            if (window != null && Attachments.TryGetValue(window, out att)) att.Refresh();
        }

        private sealed class Attachment
        {
            private readonly Window _window;
            private HwndSource _source;
            private bool _closed;

            public Border RootBorder { get; set; }
            public double CornerRadius { get; set; }

            public Attachment(Window window, Border rootBorder, double cornerRadius)
            {
                _window = window;
                RootBorder = rootBorder;
                CornerRadius = cornerRadius;
                window.SourceInitialized += Window_SourceInitialized;
                window.Loaded += Window_Loaded;
                window.SizeChanged += Window_SizeChanged;
                window.StateChanged += Window_StateChanged;
                window.Closed += Window_Closed;
                ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            }

            private void Window_SourceInitialized(object sender, EventArgs e)
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    _source = HwndSource.FromHwnd(hwnd);
                    if (_source != null) _source.AddHook(WndProc);
                }
                catch { }
            }

            private void Window_Loaded(object sender, RoutedEventArgs e)
            {
                // 首帧完成后再应用材质，避免冷启动阶段 DWM 合成阻塞
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Refresh();
                    UpdateClip();
                }), DispatcherPriority.Loaded);
            }

            private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
            {
                UpdateClip();
            }

            private void Window_StateChanged(object sender, EventArgs e)
            {
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Refresh();
                    UpdateClip();
                }), DispatcherPriority.Background);
            }

            private void ThemeManager_ThemeChanged()
            {
                if (_closed) return;
                try
                {
                    _window.Dispatcher.BeginInvoke(new Action(Refresh), DispatcherPriority.Background);
                }
                catch { }
            }

            private void Window_Closed(object sender, EventArgs e)
            {
                _closed = true;
                ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
                _window.SourceInitialized -= Window_SourceInitialized;
                _window.Loaded -= Window_Loaded;
                _window.SizeChanged -= Window_SizeChanged;
                _window.StateChanged -= Window_StateChanged;
                _window.Closed -= Window_Closed;
                try { if (_source != null) _source.RemoveHook(WndProc); } catch { }
                _source = null;
            }

            public void Refresh()
            {
                if (_closed || RootBorder == null) return;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    bool dark = ThemeManager.IsDark;
                    if (ShouldUseGlass())
                    {
                        bool ok = ApplyAccent(hwnd, dark);
                        if (ok)
                        {
                            RootBorder.SetResourceReference(Border.BackgroundProperty, "WindowBgBrush");
                            ApplyDwmAttributes(hwnd, dark);
                            UpdateClip();
                            return;
                        }
                        DisableAccent(hwnd);
                    }
                    else
                    {
                        DisableAccent(hwnd);
                    }
                    RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
                    ApplyDwmAttributes(hwnd, dark);
                    UpdateClip();
                }
                catch
                {
                    try { RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush"); } catch { }
                }
            }

            private void ApplyDwmAttributes(IntPtr hwnd, bool dark)
            {
                try
                {
                    int d = dark ? 1 : 0;
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref d, sizeof(int));
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeOld, ref d, sizeof(int));
                    Version v = Environment.OSVersion.Version;
                    if (v.Major > 10 || (v.Major == 10 && v.Build >= 22000))
                    {
                        int corner = 2; // DWMWCP_ROUND
                        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
                    }
                }
                catch { }
            }

            private void UpdateClip()
            {
                if (_closed || RootBorder == null) return;
                try
                {
                    double w = RootBorder.ActualWidth;
                    double h = RootBorder.ActualHeight;
                    if (w <= 0 || h <= 0) return;
                    double radius = _window.WindowState == WindowState.Maximized ? 0 : Math.Max(0, CornerRadius);
                    RootBorder.CornerRadius = new CornerRadius(radius);
                    RootBorder.Clip = radius <= 0 ? null : new RectangleGeometry(new System.Windows.Rect(0, 0, w, h), radius, radius);
                }
                catch { }
            }

            private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                if (msg == WmNcHitTest)
                {
                    try
                    {
                        if (_window.WindowState == WindowState.Normal && _window.ResizeMode == ResizeMode.CanResize)
                        {
                            int hit = HitTestNc(hwnd, lParam);
                            if (hit != 0)
                            {
                                handled = true;
                                return new IntPtr(hit);
                            }
                        }
                    }
                    catch { }
                }
                else if (msg == WmGetMinMaxInfo)
                {
                    try
                    {
                        if (_window.ResizeMode == ResizeMode.CanResize)
                        {
                            ConstrainMaximized(hwnd, lParam);
                            handled = true;
                            return IntPtr.Zero;
                        }
                    }
                    catch { }
                }
                return IntPtr.Zero;
            }

            private int HitTestNc(IntPtr hwnd, IntPtr lParam)
            {
                Rect r;
                if (!GetWindowRect(hwnd, out r)) return 0;
                long lp = lParam.ToInt64();
                int x = (short)(lp & 0xFFFF);
                int y = (short)((lp >> 16) & 0xFFFF);
                if (x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) return 0;
                int dpi = 96;
                try { uint d = GetDpiForWindow(hwnd); if (d > 0) dpi = (int)d; } catch { }
                int border = Math.Max(4, (int)Math.Round(6.0 * dpi / 96.0));
                bool left = x < r.Left + border;
                bool right = x >= r.Right - border;
                bool top = y < r.Top + border;
                bool bottom = y >= r.Bottom - border;
                if (top && left) return HtTopLeft;
                if (top && right) return HtTopRight;
                if (bottom && left) return HtBottomLeft;
                if (bottom && right) return HtBottomRight;
                if (left) return HtLeft;
                if (right) return HtRight;
                if (top) return HtTop;
                if (bottom) return HtBottom;
                return 0;
            }

            private void ConstrainMaximized(IntPtr hwnd, IntPtr lParam)
            {
                MinMaxInfo mmi = (MinMaxInfo)Marshal.PtrToStructure(lParam, typeof(MinMaxInfo));
                IntPtr monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
                if (monitor != IntPtr.Zero)
                {
                    var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        Rect work = info.Work;
                        Rect mon = info.Monitor;
                        mmi.MaxPosition.X = Math.Abs(work.Left - mon.Left);
                        mmi.MaxPosition.Y = Math.Abs(work.Top - mon.Top);
                        mmi.MaxSize.X = work.Right - work.Left;
                        mmi.MaxSize.Y = work.Bottom - work.Top;
                    }
                }
                int dpi = 96;
                try { uint d = GetDpiForWindow(hwnd); if (d > 0) dpi = (int)d; } catch { }
                double scale = dpi / 96.0;
                if (!double.IsNaN(_window.MinWidth) && _window.MinWidth > 0)
                    mmi.MinTrackSize.X = (int)Math.Round(_window.MinWidth * scale);
                if (!double.IsNaN(_window.MinHeight) && _window.MinHeight > 0)
                    mmi.MinTrackSize.Y = (int)Math.Round(_window.MinHeight * scale);
                Marshal.StructureToPtr(mmi, lParam, true);
            }
        }

        private static bool ApplyAccent(IntPtr hwnd, bool dark)
        {
            try
            {
                // GradientColor 采用 ABGR 排列（AABBGGRR）
                int tint = dark ? unchecked((int)0x992B221A) : unchecked((int)0x88FBF8F4);
                var policy = new AccentPolicy
                {
                    AccentState = AccentEnableAcrylicBlurBehind,
                    AccentFlags = 2,
                    GradientColor = tint,
                    AnimationId = 0
                };
                int size = Marshal.SizeOf(typeof(AccentPolicy));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(policy, ptr, false);
                    var data = new WindowCompositionAttributeData
                    {
                        Attribute = 19, // WCA_ACCENT_POLICY
                        Data = ptr,
                        SizeOfData = size
                    };
                    int res = SetWindowCompositionAttribute(hwnd, ref data);
                    return res != 0;
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            catch { return false; }
        }

        private static void DisableAccent(IntPtr hwnd)
        {
            try
            {
                var policy = new AccentPolicy { AccentState = AccentDisabled, AccentFlags = 0, GradientColor = 0, AnimationId = 0 };
                int size = Marshal.SizeOf(typeof(AccentPolicy));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(policy, ptr, false);
                    var data = new WindowCompositionAttributeData { Attribute = 19, Data = ptr, SizeOfData = size };
                    SetWindowCompositionAttribute(hwnd, ref data);
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            catch { }
        }
    }
}