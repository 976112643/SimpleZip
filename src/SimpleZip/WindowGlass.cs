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
    /// 窗口玻璃材质与原生窗口框架（参考 WindowChromeKit.Wpf 的原生 frame 模型与 FluentWpfCore 的材质实现）：
    /// - 保留标准顶级 HWND 的 WS_CAPTION | WS_THICKFRAME，由 DWM 绘制原生阴影、可见边框与不可见缩放带；
    ///   不使用 WindowStyle=None、不使用 WindowChrome、不裁剪窗口外框圆角，也不使用 WPF 自绘阴影。
    /// - 通过 WM_NCCALCSIZE 将客户区从窗口矩形内缩出左右下 frame（普通态顶部不内缩），
    ///   WM_NCHITTEST 负责缩放命中；非分层窗口（AllowsTransparency=False）保持 WPF 硬件加速渲染。
    /// - Windows 11 22H2+：DwmExtendFrameIntoClientArea(-1) + DWMWA_SYSTEMBACKDROP_TYPE 系统 Mica/Acrylic，
    ///   同时启用 DWMWA_WINDOW_CORNER_PREFERENCE 系统圆角与阴影。
    /// - Windows 10 19045：不扩展 frame，使用 SetWindowCompositionAttribute + ACCENT_ENABLE_ACRYLICBLURBEHIND，
    ///   原生 frame 与 DWM 阴影保持不变。
    /// - 拖动/缩放期间不切换材质、不重复调用玻璃 API，让 DWM 直接合成移动窗口表面。
    /// </summary>
    public static class WindowGlass
    {
        private const int GwlStyle = -16;
        private const long WsCaption = 0x00C00000L;
        private const long WsThickFrame = 0x00040000L;

        private const uint WmSize = 0x0005;
        private const uint WmNcCalcSize = 0x0083;
        private const uint WmNcHitTest = 0x0084;
        private const uint WmDwmCompositionChanged = 0x031E;
        private const uint SwpFrameChanged = 0x0020;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpNoOwnerZOrder = 0x0200;

        private const int SmCxFrame = 32;
        private const int SmCyFrame = 33;
        private const int SmCxPaddedBorder = 92;

        private const int DwmwaNcRenderingPolicy = 2;
        private const int DwmwaUseImmersiveDarkModeOld = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwaSystemBackdropType = 38;
        private const int DwmNcRenderingEnabled = 2;
        private const int DwmwcpRound = 2;
        private const int DwmsbtDisabled = 1;
        private const int DwmsbtMainWindow = 2;      // Mica
        private const int DwmsbtTransientWindow = 3; // Acrylic

        private const int AccentDisabled = 0;
        private const int AccentEnableAcrylicBlurBehind = 4;

        private const int HtNowhere = 0;
        private const int HtClient = 1;
        private const int HtCaption = 2;
        private const int HtLeft = 10;
        private const int HtRight = 11;
        private const int HtTop = 12;
        private const int HtTopLeft = 13;
        private const int HtTopRight = 14;
        private const int HtBottom = 15;
        private const int HtBottomLeft = 16;
        private const int HtBottomRight = 17;

        private const int TopResizeBandDip = 6;
        private const int CaptionButtonsZoneDip = 150;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NcCalcSizeParams
        {
            public NativeRect Proposed;
            public NativeRect PreviousWindow;
            public NativeRect PreviousClient;
            public IntPtr WindowPosition;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Margins
        {
            public int LeftWidth;
            public int RightWidth;
            public int TopHeight;
            public int BottomHeight;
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

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hwnd, int index, int value);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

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

        private static bool IsWindows11()
        {
            try
            {
                Version v = Environment.OSVersion.Version;
                return v.Major > 10 || (v.Major == 10 && v.Build >= 22000);
            }
            catch { return false; }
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

        /// <summary>为窗口挂载原生 frame 与玻璃材质（每个窗口只需调用一次）。cornerRadius 保留仅为兼容既有调用，外框圆角由 DWM 管理。</summary>
        public static void Attach(Window window, Border rootBorder, double cornerRadius = 10)
        {
            if (window == null || rootBorder == null) return;
            Attachment existing;
            if (Attachments.TryGetValue(window, out existing))
            {
                existing.RootBorder = rootBorder;
                existing.Refresh();
                return;
            }
            Attachments.Add(window, new Attachment(window, rootBorder));
        }

        public static void Refresh(Window window)
        {
            Attachment att;
            if (window != null && Attachments.TryGetValue(window, out att)) att.Refresh();
        }

        private static IntPtr GetWindowLongPtr(IntPtr hwnd, int index)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, index) : new IntPtr(GetWindowLong32(hwnd, index));
        }

        private static IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value)
        {
            return IntPtr.Size == 8
                ? SetWindowLongPtr64(hwnd, index, value)
                : new IntPtr(SetWindowLong32(hwnd, index, value.ToInt32()));
        }

        private sealed class Attachment
        {
            private readonly Window _window;
            private HwndSource _source;
            private bool _closed;
            private bool _hookAdded;
            private bool _systemBackdropApplied;
            private bool _accentApplied;

            public Border RootBorder { get; set; }

            public Attachment(Window window, Border rootBorder)
            {
                _window = window;
                RootBorder = rootBorder;
                try
                {
                    // 外框圆角完全交给 DWM（Win11 系统圆角 / Win10 原生直角），不裁剪客户区避免黑角与阴影缺失
                    RootBorder.CornerRadius = new CornerRadius(0);
                }
                catch { }
                window.SourceInitialized += Window_SourceInitialized;
                window.StateChanged += Window_StateChanged;
                window.Closed += Window_Closed;
                ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            }

            private bool IsResizable
            {
                get
                {
                    return _window.ResizeMode == ResizeMode.CanResize || _window.ResizeMode == ResizeMode.CanResizeWithGrip;
                }
            }

            private void Window_SourceInitialized(object sender, EventArgs e)
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    _source = HwndSource.FromHwnd(hwnd);
                    if (_source != null)
                    {
                        try { _source.CompositionTarget.BackgroundColor = Colors.Transparent; } catch { }
                        if (!_hookAdded)
                        {
                            _source.AddHook(WndProc);
                            _hookAdded = true;
                        }
                    }
                    EnsureNativeFrame(hwnd);
                    ApplyDwmAttributes(hwnd, ThemeManager.IsDark);
                    ApplyMaterial(hwnd, ThemeManager.IsDark);
                    RefreshNativeFrame(hwnd, true);
                }
                catch { }
            }

            private void Window_StateChanged(object sender, EventArgs e)
            {
                if (_closed) return;
                try
                {
                    _window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_closed) return;
                        try
                        {
                            IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                            if (hwnd == IntPtr.Zero) return;
                            RefreshNativeFrame(hwnd, false);
                            _window.InvalidateMeasure();
                            _window.InvalidateArrange();
                            _window.UpdateLayout();
                        }
                        catch { }
                    }), DispatcherPriority.Background);
                }
                catch { }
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
                    ApplyDwmAttributes(hwnd, ThemeManager.IsDark);
                    ApplyMaterial(hwnd, ThemeManager.IsDark);
                }
                catch
                {
                    try { RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush"); } catch { }
                }
            }

            /// <summary>
            /// 保留原生 WS_CAPTION | WS_THICKFRAME，不设置 WindowStyle=None 或 WindowChrome；
            /// 这样 DWM 会正常绘制窗口阴影、可见边框和阴影里的不可见缩放带。
            /// </summary>
            private void EnsureNativeFrame(IntPtr hwnd)
            {
                try
                {
                    long style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
                    style |= WsCaption | WsThickFrame;
                    SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style));
                }
                catch { }
            }

            private void RefreshNativeFrame(IntPtr hwnd, bool notifyClientSize)
            {
                try
                {
                    SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                        SwpFrameChanged | SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder | SwpNoSize | SwpNoMove);
                    NativeRect client;
                    if (notifyClientSize && GetClientRect(hwnd, out client))
                    {
                        // SWP_FRAMECHANGED 不会补发 WM_SIZE；初始化时补一次，避免 WPF 继续按旧客户区布局
                        SendMessage(hwnd, WmSize, IntPtr.Zero,
                            new IntPtr(unchecked((client.Bottom - client.Top) << 16 | ((client.Right - client.Left) & 0xFFFF))));
                    }
                }
                catch { }
            }

            private void ApplyDwmAttributes(IntPtr hwnd, bool dark)
            {
                try
                {
                    int policy = DwmNcRenderingEnabled;
                    DwmSetWindowAttribute(hwnd, DwmwaNcRenderingPolicy, ref policy, sizeof(int));
                    int d = dark ? 1 : 0;
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref d, sizeof(int));
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeOld, ref d, sizeof(int));
                    if (IsWindows11())
                    {
                        int corner = DwmwcpRound;
                        DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
                    }
                }
                catch { }
            }

            private void ApplyMaterial(IntPtr hwnd, bool dark)
            {
                if (!ShouldUseGlass())
                {
                    DisableBackdrop(hwnd);
                    if (RootBorder != null)
                        RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
                    return;
                }

                // Win11 22H2+ 使用系统 Mica/Acrylic 背景（主窗口 Mica，浮窗 Acrylic）
                if (IsWindows11BackdropAvailable() && TryApplySystemBackdrop(hwnd))
                {
                    if (RootBorder != null)
                        RootBorder.SetResourceReference(Border.BackgroundProperty, "WindowBgBrush");
                    return;
                }

                // Win10 或 Win11 回退：非分层窗口 + SetWindowCompositionAttribute
                if (TryApplyAccent(hwnd, dark))
                {
                    if (RootBorder != null)
                        RootBorder.SetResourceReference(Border.BackgroundProperty, "WindowBgBrush");
                    return;
                }

                DisableBackdrop(hwnd);
                if (RootBorder != null)
                    RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
            }

            private bool TryApplySystemBackdrop(IntPtr hwnd)
            {
                try
                {
                    // Win11 系统背景要求把 frame 延伸到整个客户区（FluentWpfCore / SlimeNull 条件）
                    SetFrameExtension(hwnd, -1);
                    int type = _window is MainWindow ? DwmsbtMainWindow : DwmsbtTransientWindow;
                    int hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref type, sizeof(int));
                    if (hr == 0)
                    {
                        if (_accentApplied) DisableAccent(hwnd);
                        _systemBackdropApplied = true;
                        return true;
                    }
                }
                catch { }
                ResetWin11FrameExtension(hwnd);
                return false;
            }

            private bool TryApplyAccent(IntPtr hwnd, bool dark)
            {
                if (IsWindows11BackdropAvailable())
                    DisableSystemBackdrop(hwnd);
                try
                {
                    // SetWindowCompositionAttribute 亚克力要求 frame 不向客户区扩展；
                    // Win10 保持原生 frame 默认状态（不调用 DwmExtendFrameIntoClientArea），从而保留 DWM 阴影。
                    int tint = dark ? unchecked((int)0x992B221A) : unchecked((int)0x99FBF8F4);
                    var policy = new AccentPolicy
                    {
                        AccentState = AccentEnableAcrylicBlurBehind,
                        AccentFlags = 0,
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
                        _accentApplied = res != 0;
                        return _accentApplied;
                    }
                    finally { Marshal.FreeHGlobal(ptr); }
                }
                catch { _accentApplied = false; return false; }
            }

            private void DisableAccent(IntPtr hwnd)
            {
                if (!_accentApplied) return;
                _accentApplied = false;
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

            private void DisableBackdrop(IntPtr hwnd)
            {
                DisableSystemBackdrop(hwnd);
                DisableAccent(hwnd);
            }

            private void DisableSystemBackdrop(IntPtr hwnd)
            {
                if (_systemBackdropApplied)
                {
                    try
                    {
                        int disabled = DwmsbtDisabled;
                        DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref disabled, sizeof(int));
                    }
                    catch { }
                    _systemBackdropApplied = false;
                }
                ResetWin11FrameExtension(hwnd);
            }

            private static void SetFrameExtension(IntPtr hwnd, int margin)
            {
                try
                {
                    var margins = new Margins
                    {
                        LeftWidth = margin,
                        RightWidth = margin,
                        TopHeight = margin,
                        BottomHeight = margin
                    };
                    DwmExtendFrameIntoClientArea(hwnd, ref margins);
                }
                catch { }
            }

            private static void ResetWin11FrameExtension(IntPtr hwnd)
            {
                // Win10 不动 frame 扩展，避免原生阴影被关闭；仅 Win11 从系统背景切回时复位
                if (IsWindows11()) SetFrameExtension(hwnd, 0);
            }

            private static uint GetDpi(IntPtr hwnd)
            {
                try
                {
                    uint dpi = GetDpiForWindow(hwnd);
                    if (dpi != 0) return dpi;
                }
                catch { }
                return 96;
            }

            private static int MetricForDpi(IntPtr hwnd, int index, uint dpi)
            {
                try
                {
                    int v = GetSystemMetricsForDpi(index, dpi);
                    if (v > 0) return v;
                }
                catch { }
                return GetSystemMetrics(index);
            }

            private static void GetFrameThickness(IntPtr hwnd, out int frameX, out int frameY)
            {
                uint dpi = GetDpi(hwnd);
                int padded = MetricForDpi(hwnd, SmCxPaddedBorder, dpi);
                frameX = Math.Max(1, MetricForDpi(hwnd, SmCxFrame, dpi) + padded);
                frameY = Math.Max(1, MetricForDpi(hwnd, SmCyFrame, dpi) + padded);
            }

            private static NativeRect InsetToClient(NativeRect window, int frameX, int frameY, bool maximized)
            {
                NativeRect r;
                r.Left = window.Left + frameX;
                r.Top = window.Top + (maximized ? frameY : 0);
                r.Right = window.Right - frameX;
                r.Bottom = window.Bottom - frameY;
                return r;
            }

            private void HandleNcCalcSize(IntPtr hwnd, IntPtr wParam, IntPtr lParam)
            {
                if (lParam == IntPtr.Zero) return;
                int frameX, frameY;
                GetFrameThickness(hwnd, out frameX, out frameY);
                bool maximized = IsZoomed(hwnd);
                if (wParam != IntPtr.Zero)
                {
                    var parameters = (NcCalcSizeParams)Marshal.PtrToStructure(lParam, typeof(NcCalcSizeParams));
                    parameters.Proposed = InsetToClient(parameters.Proposed, frameX, frameY, maximized);
                    Marshal.StructureToPtr(parameters, lParam, false);
                }
                else
                {
                    var proposed = (NativeRect)Marshal.PtrToStructure(lParam, typeof(NativeRect));
                    Marshal.StructureToPtr(InsetToClient(proposed, frameX, frameY, maximized), lParam, false);
                }
            }

            private int HitTest(IntPtr hwnd, IntPtr lParam)
            {
                NativeRect window;
                if (!GetWindowRect(hwnd, out window)) return HtClient;

                long packed = lParam.ToInt64();
                int x = unchecked((short)(packed & 0xFFFF));
                int y = unchecked((short)((packed >> 16) & 0xFFFF));
                if (x < window.Left || x >= window.Right || y < window.Top || y >= window.Bottom)
                    return HtNowhere;

                bool resizable = IsResizable;
                if (!resizable)
                    return HtClient;

                int frameX, frameY;
                GetFrameThickness(hwnd, out frameX, out frameY);
                uint dpi = GetDpi(hwnd);
                double scale = dpi / 96.0;
                bool maximized = IsZoomed(hwnd);
                NativeRect client = InsetToClient(window, frameX, frameY, maximized);
                bool inClient = x >= client.Left && x < client.Right && y >= client.Top && y < client.Bottom;

                if (!inClient)
                {
                    // 阴影里那圈不可见缩放带（窗口矩形内、客户区外）
                    if (maximized)
                        return HtCaption;
                    return EvaluateResizeHit(x, y, window, client, frameX, frameY);
                }

                if (maximized)
                    return HtClient;

                // 普通态顶部缩放带收在客户区最上方 6dip，避开右侧标题栏按钮区
                int topBand = Math.Max(1, (int)Math.Round(TopResizeBandDip * scale));
                int buttonsZone = (int)Math.Ceiling(CaptionButtonsZoneDip * scale);
                if (y < window.Top + topBand && x < window.Right - frameX - buttonsZone)
                    return HtTop;
                return HtClient;
            }

            private static int EvaluateResizeHit(int x, int y, NativeRect window, NativeRect client, int frameX, int frameY)
            {
                bool left = x < client.Left;
                bool right = x >= client.Right;
                bool bottom = y >= client.Bottom;
                bool nearTop = y < window.Top + frameY;
                if (left && nearTop) return HtTopLeft;
                if (right && nearTop) return HtTopRight;
                if (left && bottom) return HtBottomLeft;
                if (right && bottom) return HtBottomRight;
                if (left) return HtLeft;
                if (right) return HtRight;
                if (bottom) return HtBottom;
                return HtClient;
            }

            private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                if (msg == (int)WmNcCalcSize)
                {
                    HandleNcCalcSize(hwnd, wParam, lParam);
                    handled = true;
                    return IntPtr.Zero;
                }
                if (msg == (int)WmNcHitTest)
                {
                    handled = true;
                    return new IntPtr(HitTest(hwnd, lParam));
                }
                if (msg == (int)WmDwmCompositionChanged)
                {
                    try
                    {
                        _window.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (_closed) return;
                            Refresh();
                            IntPtr handle = new WindowInteropHelper(_window).Handle;
                            if (handle != IntPtr.Zero) RefreshNativeFrame(handle, false);
                        }), DispatcherPriority.Background);
                    }
                    catch { }
                }
                return IntPtr.Zero;
            }
        }
    }
}