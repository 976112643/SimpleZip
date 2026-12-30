using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SimpleZip
{
    /// <summary>
    /// 窗口玻璃/亚克力材质与原生窗口框架：
    /// - 所有窗口均为非分层窗口（AllowsTransparency=False），由 WindowChrome 提供可缩放边框与 DWM 原生阴影，
    ///   避免分层窗口导致 WPF 退化为软件渲染。
    /// - Windows 11 22H2+：DWMWA_SYSTEMBACKDROP_TYPE 系统亚克力/Mica + DWMWA_WINDOW_CORNER_PREFERENCE 圆角。
    /// - Windows 10 19045：SetWindowCompositionAttribute + ACCENT_ENABLE_ACRYLICBLURBEHIND。
    /// - 拖动/缩放期间（WM_ENTERSIZEMOVE/WM_EXITSIZEMOVE）临时切为不透明纯色并关闭模糊，结束后恢复玻璃，
    ///   避免 DWM 每帧重算模糊造成拖动卡顿。
    /// - 不支持透明效果/高对比度/用户选择纯色时，保持同一窗口框架并降级为纯色背景。
    /// </summary>
    public static class WindowGlass
    {
        private const int WmEnterSizeMove = 0x0231;
        private const int WmExitSizeMove = 0x0232;
        private const int AccentEnableAcrylicBlurBehind = 4;
        private const int AccentDisabled = 0;
        private const int DwmwaUseImmersiveDarkModeOld = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwaSystemBackdropType = 38;
        private const int DwmsbtDisabled = 1;
        private const int DwmsbtMainWindow = 2;      // Mica
        private const int DwmsbtTransientWindow = 3; // Acrylic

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

        private static bool IsWindows11BackdropAvailable()
        {
            try
            {
                Version v = Environment.OSVersion.Version;
                return v.Major > 10 || (v.Major == 10 && v.Build >= 22621);
            }
            catch { return false; }
        }

        private static bool IsWindows11()
        {
            try
            {
                Version v = Environment.OSVersion.Version;
                return v.Major > 10 || (v.Major == 10 && v.Build >= 22000);
            }
            catch { return false; }
        }

        /// <summary>为窗口挂载玻璃材质与原生窗口框架（每个窗口只需调用一次）。</summary>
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
            private WindowChrome _chrome;
            private bool _closed;
            private bool _suspended;
            private bool _useSystemBackdrop;
            private bool _hookAdded;

            public Border RootBorder { get; set; }
            public double CornerRadius { get; set; }

            public Attachment(Window window, Border rootBorder, double cornerRadius)
            {
                _window = window;
                RootBorder = rootBorder;
                CornerRadius = cornerRadius;
                EnsureWindowChrome();
                window.SourceInitialized += Window_SourceInitialized;
                window.Loaded += Window_Loaded;
                window.StateChanged += Window_StateChanged;
                window.Closed += Window_Closed;
                ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            }

            /// <summary>非分层窗口 + WindowChrome：保留 DWM 原生阴影、系统缩放与最大化工作区。</summary>
            private void EnsureWindowChrome()
            {
                try
                {
                    if (WindowChrome.GetWindowChrome(_window) != null) return;
                    bool resizable = _window.ResizeMode == ResizeMode.CanResize || _window.ResizeMode == ResizeMode.CanResizeWithGrip;
                    if (!resizable && !double.IsNaN(_window.Width) && _window.Width > 0 &&
                        !double.IsNaN(_window.Height) && _window.Height > 0)
                    {
                        // 固定尺寸对话框保留 1px 原生厚边框以获得 DWM 系统阴影，同时锁死尺寸避免边缘拖动改变布局
                        _window.MinWidth = _window.Width;
                        _window.MaxWidth = _window.Width;
                        _window.MinHeight = _window.Height;
                        _window.MaxHeight = _window.Height;
                    }
                    _chrome = new WindowChrome
                    {
                        CaptionHeight = 0,
                        ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(1),
                        // Win10 的 SetWindowCompositionAttribute 亚克力在 WindowChrome 下要求 0；
                        // Win11 系统背景要求 -1，首次创建窗口时按当前系统与材质设置好，后续刷新仅在回退时切换。
                        GlassFrameThickness = (IsWindows11BackdropAvailable() && ShouldUseGlass()) ? new Thickness(-1) : new Thickness(0),
                        CornerRadius = new CornerRadius(0),
                        UseAeroCaptionButtons = false
                    };
                    WindowChrome.SetWindowChrome(_window, _chrome);
                }
                catch { }
            }

            private void Window_SourceInitialized(object sender, EventArgs e)
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    _source = HwndSource.FromHwnd(hwnd);
                    if (_source != null && !_hookAdded)
                    {
                        _source.AddHook(WndProc);
                        _hookAdded = true;
                    }
                    // Win11 系统背景要求 HwndSource 合成背景透明；非分层窗口本身硬件加速渲染
                    if (_source != null && _source.CompositionTarget != null)
                    {
                        try { _source.CompositionTarget.BackgroundColor = Colors.Transparent; } catch { }
                    }
                    ApplyDwmAttributes(hwnd, ThemeManager.IsDark);
                }
                catch { }
            }

            private void Window_Loaded(object sender, RoutedEventArgs e)
            {
                // 首帧完成后再应用玻璃材质，避免冷启动阶段 DWM 合成阻塞
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Refresh();
                    UpdateCornerRadius();
                }), DispatcherPriority.Loaded);
            }

            private void Window_StateChanged(object sender, EventArgs e)
            {
                _window.Dispatcher.BeginInvoke(new Action(() =>
                {
                    Refresh();
                    UpdateCornerRadius();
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
                _window.StateChanged -= Window_StateChanged;
                _window.Closed -= Window_Closed;
                try { if (_source != null && _hookAdded) _source.RemoveHook(WndProc); } catch { }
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
                    ApplyDwmAttributes(hwnd, dark);

                    if (_suspended)
                    {
                        // 拖动/缩放期间使用完全不透明背景，避免模糊每帧重算
                        _window.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!_closed && RootBorder != null)
                                RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
                        }), DispatcherPriority.Render);
                        return;
                    }

                    if (ShouldUseGlass())
                    {
                        bool ok = TryApplyBackdrop(hwnd, dark);
                        if (ok)
                        {
                            _useSystemBackdrop = IsWindows11BackdropAvailable();
                            RootBorder.SetResourceReference(Border.BackgroundProperty, "WindowBgBrush");
                            UpdateCornerRadius();
                            return;
                        }
                        DisableBackdrop(hwnd);
                    }
                    else
                    {
                        DisableBackdrop(hwnd);
                    }

                    RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
                    UpdateCornerRadius();
                }
                catch
                {
                    try { RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush"); } catch { }
                }
            }

            private void UpdateCornerRadius()
            {
                if (_closed || RootBorder == null) return;
                // 非分层窗口由 DWM 绘制 Win11 系统圆角与阴影；内部根边框不再做像素裁剪，避免额外合成开销
                try
                {
                    RootBorder.CornerRadius = new CornerRadius(IsWindows11() ? 0 : Math.Max(0, CornerRadius));
                }
                catch { }
            }

            private void SetChromeGlassFrame(bool extend)
            {
                if (_chrome != null)
                {
                    try { _chrome.GlassFrameThickness = extend ? new Thickness(-1) : new Thickness(0); } catch { }
                }
            }

            private bool TryApplyBackdrop(IntPtr hwnd, bool dark)
            {
                if (IsWindows11BackdropAvailable())
                {
                    try
                    {
                        // Win11 系统 Mica/Acrylic 背景需要 GlassFrameThickness=-1 才能覆盖整个客户区
                        SetChromeGlassFrame(true);
                        int backdrop = _window is MainWindow ? DwmsbtMainWindow : DwmsbtTransientWindow;
                        int hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
                        if (hr == 0)
                        {
                            _useSystemBackdrop = true;
                            return true;
                        }
                    }
                    catch { }
                }
                // Win10 或 Win11 系统背景不可用：回退 SetWindowCompositionAttribute 亚克力，要求 GlassFrameThickness=0
                _useSystemBackdrop = false;
                SetChromeGlassFrame(false);
                return ApplyAccent(hwnd, dark);
            }

            private void DisableBackdrop(IntPtr hwnd)
            {
                if (_useSystemBackdrop || IsWindows11BackdropAvailable())
                {
                    try
                    {
                        int disabled = DwmsbtDisabled;
                        DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref disabled, sizeof(int));
                    }
                    catch { }
                }
                _useSystemBackdrop = false;
                SetChromeGlassFrame(false);
                DisableAccent(hwnd);
            }

            private void SuspendForSizeMove()
            {
                if (_suspended) return;
                _suspended = true;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd != IntPtr.Zero) DisableBackdrop(hwnd);
                    if (RootBorder != null)
                        RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
                }
                catch { }
            }

            private void ResumeAfterSizeMove()
            {
                if (!_suspended) return;
                _suspended = false;
                try
                {
                    _window.Dispatcher.BeginInvoke(new Action(Refresh), DispatcherPriority.Render);
                }
                catch { }
            }

            private void ApplyDwmAttributes(IntPtr hwnd, bool dark)
            {
                try
                {
                    int d = dark ? 1 : 0;
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref d, sizeof(int));
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeOld, ref d, sizeof(int));
                    if (IsWindows11())
                    {
                        int corner = 2; // DWMWCP_ROUND
                        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
                    }
                }
                catch { }
            }

            private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                if (msg == WmEnterSizeMove)
                {
                    SuspendForSizeMove();
                }
                else if (msg == WmExitSizeMove)
                {
                    ResumeAfterSizeMove();
                }
                return IntPtr.Zero;
            }
        }

        private static bool ApplyAccent(IntPtr hwnd, bool dark)
        {
            try
            {
                // GradientColor 采用 ABGR 排列（AABBGGRR）
                int tint = dark ? unchecked((int)0x992B221A) : unchecked((int)0x99FBF8F4);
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