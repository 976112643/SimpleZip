using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Diagnostics;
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
    /// 窗口玻璃材质与原生窗口框架（参考 FluentWPF 的 WindowChrome + AccentState 实现）：
    /// - 所有窗口均为非分层窗口（AllowsTransparency=False），保留 WindowStyle=SingleBorderWindow；
    ///   通过 WindowChrome 自绘客户区，Win10 使用 GlassFrameThickness=1 保留 DWM 原生阴影与边框，
    ///   Win11 22H2+ 使用 GlassFrameThickness=-1 配合系统 Mica/Acrylic backdrop 与系统圆角。
    /// - Windows 11 22H2+：DWMWA_SYSTEMBACKDROP_TYPE（主窗口 Mica、对话框 Acrylic）+ DwmExtendFrameIntoClientArea(-1)。
    /// - Windows 10 19045：SetWindowCompositionAttribute + ACCENT_ENABLE_ACRYLICBLURBEHIND；
    ///   在 WM_ENTERSIZEMOVE / WM_EXITSIZEMOVE 各一次地从 Acrylic(4) 切到 BLURBEHIND(3) 再恢复，
    ///   保持同一 GradientColor/透明度，仅降低移动/缩放期间的背景模糊开销，不再切成不透明纯色。
    /// </summary>
    public static class WindowGlass
    {
        private const uint WmEnterSizeMove = 0x0231;
        private const uint WmExitSizeMove = 0x0232;
        private const uint WmDwmCompositionChanged = 0x031E;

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
        private const int AccentEnableBlurBehind = 3;
        private const int AccentEnableAcrylicBlurBehind = 4;
        private const int AccentFlagsWindow = 2;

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

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hwnd, IntPtr updateRect, IntPtr updateRgn, uint flags);

        private const uint RdwInvalidate = 0x0001;
        private const uint RdwAllChildren = 0x0080;
        private const uint RdwUpdateNow = 0x0100;
        private const uint RdwFrame = 0x0400;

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

        /// <summary>为窗口挂载 WindowChrome 与玻璃材质（每个窗口只需调用一次）。外框圆角由 DWM 管理。</summary>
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

        private sealed class Attachment
        {
            private readonly Window _window;
            private HwndSource _source;
            private bool _closed;
            private bool _hookAdded;
            private bool _systemBackdropApplied;
            private bool _accentApplied;
            private bool _sizeMoveBlurFallback;
            private readonly bool _isPromptWindow;
            private readonly Stopwatch _openWatch = Stopwatch.StartNew();
            private DispatcherTimer _promptTimer;
            private int _promptTimerTicks;

            public Border RootBorder { get; set; }

            public Attachment(Window window, Border rootBorder)
            {
                _window = window;
                RootBorder = rootBorder;
                _isPromptWindow = window is MessageDialog || window is ConfirmDialog || window is AboutDialog;
                try
                {
                    // 外框圆角交给 DWM（Win11 系统圆角 / Win10 原生直角），不裁剪客户区避免黑角与阴影缺失
                    RootBorder.CornerRadius = new CornerRadius(0);
                }
                catch { }
                InstallWindowChrome();
                window.SourceInitialized += Window_SourceInitialized;
                window.Loaded += Window_Loaded;
                window.ContentRendered += Window_ContentRendered;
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

            /// <summary>
            /// WindowChrome 配置参考 FluentWPF：Win10 使用 GlassFrameThickness=1（不是 0 或 -1）保留原生 DWM 阴影，
            /// Win11 22H2+ 使用 -1 满足系统 Mica/Acrylic backdrop 条件。WindowChrome 只安装一次，不重复设置。
            /// </summary>
            private void InstallWindowChrome()
            {
                try
                {
                    if (WindowChrome.GetWindowChrome(_window) != null) return;
                    var chrome = new WindowChrome
                    {
                        CaptionHeight = 0,
                        ResizeBorderThickness = IsResizable ? SystemParameters.WindowResizeBorderThickness : new Thickness(0),
                        GlassFrameThickness = IsWindows11BackdropAvailable() ? new Thickness(-1) : new Thickness(1),
                        CornerRadius = new CornerRadius(0),
                        UseAeroCaptionButtons = false
                    };
                    WindowChrome.SetWindowChrome(_window, chrome);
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
                    if (_source != null)
                    {
                        try { _source.CompositionTarget.BackgroundColor = Colors.Transparent; } catch { }
                        if (!_hookAdded)
                        {
                            _source.AddHook(WndProc);
                            _hookAdded = true;
                        }
                    }
                    ApplyDwmAttributes(hwnd, ThemeManager.IsDark);
                    // 首帧先铺设不透明主题底色，Loaded 后再应用玻璃材质并强制重绘，
                    // 避免 Win10 Acrylic 在窗口尚未显示时设置导致首帧未提交（需拖动才出现内容）。
                    if (RootBorder != null)
                        RootBorder.SetResourceReference(Border.BackgroundProperty, "AppBgBrush");
                }
                catch { }
            }

            private void Window_Loaded(object sender, EventArgs e)
            {
                if (_closed) return;
                var sw = Stopwatch.StartNew();
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd != IntPtr.Zero)
                    {
                        ApplyDwmAttributes(hwnd, ThemeManager.IsDark);
                        long tDwm = sw.ElapsedMilliseconds;
                        ApplyMaterial(hwnd, ThemeManager.IsDark);
                        long tMat = sw.ElapsedMilliseconds;
                        if (_window is SettingsWindow)
                        {
                            Logger.Info(string.Format("设置计时: WindowGlass.LoadedApply dwm={0}ms material={1}ms",
                                tDwm, tMat - tDwm));
                        }
                    }
                }
                catch { }
                try { _window.UpdateLayout(); } catch { }
                ForceRepaint();
                if (_isPromptWindow)
                {
                    try
                    {
                        IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                        Logger.Info(string.Format("提示框计时: Loaded +{0:F1}ms visible={1} active={2} owner={3} hwnd=0x{4:X}",
                            _openWatch.Elapsed.TotalMilliseconds, _window.IsVisible, _window.IsActive,
                            _window.Owner == null ? "none" : _window.Owner.GetType().Name,
                            hwnd.ToInt64()));
                    }
                    catch { }
                }
                SchedulePromptFirstFrame("Loaded");
                try
                {
                    _window.Dispatcher.BeginInvoke(new Action(ForceRepaint), DispatcherPriority.ApplicationIdle);
                }
                catch { }
            }

            private void Window_ContentRendered(object sender, EventArgs e)
            {
                if (_closed) return;
                ForceRepaint();
                if (_isPromptWindow)
                {
                    try
                    {
                        Logger.Info(string.Format("提示框计时: ContentRendered +{0:F1}ms visible={1} active={2}",
                            _openWatch.Elapsed.TotalMilliseconds, _window.IsVisible, _window.IsActive));
                    }
                    catch { }
                    SchedulePromptFirstFrame("ContentRendered");
                }
            }

            private void SchedulePromptFirstFrame(string stage)
            {
                if (_closed || !_isPromptWindow) return;
                try
                {
                    _window.Dispatcher.BeginInvoke(new Action(() => CommitPromptFirstFrame("Render:" + stage)), DispatcherPriority.Render);
                }
                catch { }
                try
                {
                    if (_promptTimer == null)
                    {
                        _promptTimer = new DispatcherTimer(DispatcherPriority.Background, _window.Dispatcher);
                        _promptTimer.Tick += PromptTimer_Tick;
                    }
                    if (!_promptTimer.IsEnabled)
                    {
                        _promptTimerTicks = 0;
                        _promptTimer.Interval = TimeSpan.FromMilliseconds(70);
                        _promptTimer.Start();
                    }
                }
                catch { }
            }

            private void PromptTimer_Tick(object sender, EventArgs e)
            {
                _promptTimerTicks++;
                if (_closed)
                {
                    try { _promptTimer.Stop(); } catch { }
                    return;
                }
                CommitPromptFirstFrame("Timer" + (_promptTimerTicks * 70) + "ms");
                if (_promptTimerTicks >= 2 && _promptTimer != null)
                {
                    try { _promptTimer.Stop(); } catch { }
                }
            }

            /// <summary>
            /// 提示框专用首帧提交：嵌套模态（压缩框上弹消息框）在 Win10 Acrylic 下即使同步 RedrawWindow 也可能尚未合成。
            /// 在 Render/ApplicationIdle 与 70/140ms 时重新 Activate + SetWindowPos(SWP_SHOWWINDOW)，
            /// 强制重绘并调用 DwmFlush 等待 DWM 提交当前帧；只异步执行，不阻塞窗口打开。
            /// </summary>
            private void CommitPromptFirstFrame(string stage)
            {
                if (_closed || !_isPromptWindow) return;
                try
                {
                    if (!_window.IsVisible) return;
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    WindowActivation.EnsurePromptVisible(_window);
                    try { _window.UpdateLayout(); } catch { }
                    ForceRepaint();
                    int flush = 0;
                    try { flush = DwmFlush(); } catch { }
                    Logger.Info(string.Format("提示框计时: ForceRepaint {0} +{1:F1}ms visible={2} active={3} flush=0x{4:X} hwnd=0x{5:X}",
                        stage, _openWatch.Elapsed.TotalMilliseconds, _window.IsVisible, _window.IsActive,
                        flush, hwnd.ToInt64()));
                }
                catch { }
            }

            /// <summary>强制窗口及其子 HWND 立即重绘，确保模态子窗口首帧不依赖鼠标拖动或焦点激活。</summary>
            private void ForceRepaint()
            {
                if (_closed) return;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    try { if (RootBorder != null) RootBorder.InvalidateVisual(); } catch { }
                    InvalidateRect(hwnd, IntPtr.Zero, false);
                    RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero,
                        RdwInvalidate | RdwUpdateNow | RdwAllChildren | RdwFrame);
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
                try
                {
                    if (_promptTimer != null)
                    {
                        _promptTimer.Stop();
                        _promptTimer.Tick -= PromptTimer_Tick;
                        _promptTimer = null;
                    }
                }
                catch { }
                ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
                _window.SourceInitialized -= Window_SourceInitialized;
                _window.Loaded -= Window_Loaded;
                _window.ContentRendered -= Window_ContentRendered;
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
                    ForceRepaint();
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
                if (TryApplyAccent(hwnd, dark, AccentEnableAcrylicBlurBehind))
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

            private bool TryApplyAccent(IntPtr hwnd, bool dark, int accentState)
            {
                try
                {
                    // FluentWPF 窗口样式：AccentFlags=2；Acrylic(4) 与移动期间的 BlurBehind(3) 保持同一 GradientColor/透明度
                    int tint = dark ? unchecked((int)0x992B221A) : unchecked((int)0x99FBF8F4);
                    var policy = new AccentPolicy
                    {
                        AccentState = accentState,
                        AccentFlags = AccentFlagsWindow,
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
                // Win10 不动 frame 扩展；仅 Win11 从系统背景切回时复位
                if (IsWindows11()) SetFrameExtension(hwnd, 0);
            }

            /// <summary>
            /// Win10 Acrylic 在窗口拖动/缩放时每帧重算模糊会导致窗口追不上鼠标。
            /// 按 FluentWPF 0.10.0 方案：仅在进入/退出 size-move 时各调用一次，
            /// 从 Acrylic(4) 切到更轻量的 BlurBehind(3)，保持同一 tint/alpha，结束后恢复 Acrylic(4)。
            /// </summary>
            private bool EnterSizeMoveBlurFallback()
            {
                if (_closed || _sizeMoveBlurFallback || _systemBackdropApplied || !_accentApplied || !ShouldUseGlass())
                    return false;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return false;
                    if (!TryApplyAccent(hwnd, ThemeManager.IsDark, AccentEnableBlurBehind)) return false;
                    _sizeMoveBlurFallback = true;
                    InvalidateRect(hwnd, IntPtr.Zero, true);
                    return true;
                }
                catch { return false; }
            }

            private void ExitSizeMoveRestoreAcrylic()
            {
                if (!_sizeMoveBlurFallback) return;
                _sizeMoveBlurFallback = false;
                if (_closed) return;
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(_window).Handle;
                    if (hwnd == IntPtr.Zero) return;
                    if (ShouldUseGlass() && !_systemBackdropApplied)
                    {
                        TryApplyAccent(hwnd, ThemeManager.IsDark, AccentEnableAcrylicBlurBehind);
                        InvalidateRect(hwnd, IntPtr.Zero, true);
                    }
                }
                catch { }
            }

            private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                if (msg == (int)WmEnterSizeMove)
                {
                    EnterSizeMoveBlurFallback();
                }
                else if (msg == (int)WmExitSizeMove)
                {
                    ExitSizeMoveRestoreAcrylic();
                }
                else if (msg == (int)WmDwmCompositionChanged)
                {
                    try
                    {
                        _window.Dispatcher.BeginInvoke(new Action(Refresh), DispatcherPriority.Background);
                    }
                    catch { }
                }
                return IntPtr.Zero;
            }
        }
    }
}