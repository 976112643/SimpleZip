using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SimpleZip
{
    /// <summary>浅色 / 深色 / 跟随系统主题切换：替换动态配色资源并同步 DWM 窗口主题。</summary>
    public static class ThemeManager
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private static bool _hasApplied;
        private static string _appliedEffective;

        public static bool IsDark { get; private set; }
        public static event Action ThemeChanged;

        static ThemeManager()
        {
            try
            {
                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    try
                    {
                        if (!string.Equals(Settings.Theme, "system", StringComparison.OrdinalIgnoreCase)) return;
                        var app = Application.Current;
                        if (app == null) return;
                        app.Dispatcher.BeginInvoke(new Action(() => Apply("system")));
                    }
                    catch { }
                };
            }
            catch { }
        }

        public static string Normalize(string theme)
        {
            string v = (theme ?? "").Trim().ToLowerInvariant();
            if (v == "dark" || v == "system") return v;
            return "light";
        }

        public static string ResolveEffective(string theme)
        {
            string v = Normalize(theme);
            if (v == "system")
                return IsSystemDark() ? "dark" : "light";
            return v;
        }

        public static bool IsSystemDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k?.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v == 0;
                }
            }
            catch { }
            return false;
        }

        public static void Apply(string theme, bool force = false)
        {
            string effective = ResolveEffective(theme);
            if (_hasApplied && !force && string.Equals(_appliedEffective, effective, StringComparison.Ordinal))
                return;

            bool dark = effective == "dark";
            bool glass = WindowGlass.ShouldUseGlass();
            IsDark = dark;
            _hasApplied = true;
            _appliedEffective = effective;

            if (!dark)
            {
                SetBrush("AppBgBrush", "#F3F3F3");
                if (glass)
                {
                    // 浅色云母玻璃：半透明底层 + 提亮面板，确保文字对比度
                    SetBrush("WindowBgBrush", "#80F4F8FB");
                    SetBrush("PanelBrush", "#66FFFFFF");
                    SetBrush("PanelAltBrush", "#66F9FAFB");
                    SetBrush("BorderBrushLight", "#4D7C8B99");
                    SetBrush("WindowBorderBrush", "#CCFFFFFF");
                    SetBrush("InputBorderBrush", "#668A9AA8");
                    SetBrush("InputBgBrush", "#CCFFFFFF");
                    SetBrush("DropdownBgBrush", "#F7FFFFFF");
                    SetBrush("TextBrush", "#1F1F1F");
                    SetBrush("TextSecondaryBrush", "#4B5867");
                    SetBrush("TextTertiaryBrush", "#6F7C8A");
                    SetBrush("AccentBrush", "#0891B2");
                    SetBrush("AccentHiBrush", "#0EA5E9");
                    SetBrush("AccentPressedBrush", "#0E7490");
                    SetBrush("AccentSoftBrush", "#99E0F2FE");
                    SetBrush("AccentTextBrush", "#075985");
                    SetBrush("AccentOnBrush", "#FFFFFF");
                    SetBrush("HoverBrush", "#66E8F4F8");
                    SetBrush("HoverSoftBrush", "#66F0F7FA");
                    SetBrush("ToolbarHoverBrush", "#66E0F5FB");
                    SetBrush("ToolbarPressedBrush", "#80D5EFFA");
                    SetBrush("BadgeBgBrush", "#99EAF7FB");
                    SetBrush("BadgeNeutralBgBrush", "#80F3F4F6");
                    SetBrush("SelectionBrush", "#99BAE6FD");
                    SetBrush("SelectedTextBrush", "#075985");
                    SetBrush("CheckBoxBgBrush", "#E6FFFFFF");
                    SetBrush("CheckBoxBorderBrush", "#7A8A9AA8");
                    SetBrush("ScrollThumbBrush", "#99A8B4C0");
                    SetBrush("DangerBrush", "#C42B1C");
                    SetBrush("DangerBgBrush", "#CCFEF2F2");
                    SetBrush("DangerBorderBrush", "#CCFECACA");
                    SetBrush("DangerTextBrush", "#991B1B");
                    SetBrush("WarningBgBrush", "#CCFFF2D5");
                    SetBrush("WarningTextBrush", "#B45309");
                    SetBrush("WindowBtnHoverBrush", "#4DE9E9E9");
                }
                else
                {
                    SetBrush("WindowBgBrush", "#F3F3F3");
                    SetBrush("PanelBrush", "#FFFFFF");
                    SetBrush("PanelAltBrush", "#F9FAFB");
                    SetBrush("BorderBrushLight", "#E5E5E5");
                    SetBrush("WindowBorderBrush", "#D2D2D2");
                    SetBrush("InputBorderBrush", "#D1D5DB");
                    SetBrush("InputBgBrush", "#FFFFFF");
                    SetBrush("DropdownBgBrush", "#FFFFFF");
                    SetBrush("TextBrush", "#1F1F1F");
                    SetBrush("TextSecondaryBrush", "#5F6B7A");
                    SetBrush("TextTertiaryBrush", "#8A94A0");
                    SetBrush("AccentBrush", "#0891B2");
                    SetBrush("AccentHiBrush", "#0EA5E9");
                    SetBrush("AccentPressedBrush", "#0E7490");
                    SetBrush("AccentSoftBrush", "#E0F2FE");
                    SetBrush("AccentTextBrush", "#075985");
                    SetBrush("AccentOnBrush", "#FFFFFF");
                    SetBrush("HoverBrush", "#F2F8FA");
                    SetBrush("HoverSoftBrush", "#F5F8FA");
                    SetBrush("ToolbarHoverBrush", "#E8F7FB");
                    SetBrush("ToolbarPressedBrush", "#D5EFFA");
                    SetBrush("BadgeBgBrush", "#EAF7FB");
                    SetBrush("BadgeNeutralBgBrush", "#F3F4F6");
                    SetBrush("SelectionBrush", "#BAE6FD");
                    SetBrush("SelectedTextBrush", "#075985");
                    SetBrush("CheckBoxBgBrush", "#FFFFFF");
                    SetBrush("CheckBoxBorderBrush", "#9CA3AF");
                    SetBrush("ScrollThumbBrush", "#C5C5C5");
                    SetBrush("DangerBrush", "#C42B1C");
                    SetBrush("DangerBgBrush", "#FEF2F2");
                    SetBrush("DangerBorderBrush", "#FECACA");
                    SetBrush("DangerTextBrush", "#991B1B");
                    SetBrush("WarningBgBrush", "#FFF4E5");
                    SetBrush("WarningTextBrush", "#B45309");
                    SetBrush("WindowBtnHoverBrush", "#E9E9E9");
                }
            }
            else
            {
                // 深色石墨层级 + 冷青强调，保证文字/边框/图标对比度
                SetBrush("AppBgBrush", "#202020");
                if (glass)
                {
                    SetBrush("WindowBgBrush", "#8C1A222B");
                    SetBrush("PanelBrush", "#592A343F");
                    SetBrush("PanelAltBrush", "#4D303A45");
                    SetBrush("BorderBrushLight", "#3DFFFFFF");
                    SetBrush("WindowBorderBrush", "#33FFFFFF");
                    SetBrush("InputBorderBrush", "#4DFFFFFF");
                    SetBrush("InputBgBrush", "#99141B22");
                    SetBrush("DropdownBgBrush", "#F22B2B2B");
                    SetBrush("TextBrush", "#F3F3F3");
                    SetBrush("TextSecondaryBrush", "#CDD5DF");
                    SetBrush("TextTertiaryBrush", "#9CA8B5");
                    SetBrush("AccentBrush", "#0EA5E9");
                    SetBrush("AccentHiBrush", "#38BDF8");
                    SetBrush("AccentPressedBrush", "#0284C7");
                    SetBrush("AccentSoftBrush", "#4D0E3A47");
                    SetBrush("AccentTextBrush", "#7DD3FC");
                    SetBrush("AccentOnBrush", "#06212A");
                    SetBrush("HoverBrush", "#403A4653");
                    SetBrush("HoverSoftBrush", "#38343F4A");
                    SetBrush("ToolbarHoverBrush", "#40334B57");
                    SetBrush("ToolbarPressedBrush", "#4D3E5664");
                    SetBrush("BadgeBgBrush", "#4D0E3A47");
                    SetBrush("BadgeNeutralBgBrush", "#4D3A3A3A");
                    SetBrush("SelectionBrush", "#80155E75");
                    SetBrush("SelectedTextBrush", "#F3F3F3");
                    SetBrush("CheckBoxBgBrush", "#991F1F1F");
                    SetBrush("CheckBoxBorderBrush", "#7A8A8A8A");
                    SetBrush("ScrollThumbBrush", "#806A6A6A");
                    SetBrush("DangerBrush", "#F87171");
                    SetBrush("DangerBgBrush", "#993A2020");
                    SetBrush("DangerBorderBrush", "#996B2E2E");
                    SetBrush("DangerTextBrush", "#FCA5A5");
                    SetBrush("WarningBgBrush", "#4DFFB74D");
                    SetBrush("WarningTextBrush", "#FBBF24");
                    SetBrush("WindowBtnHoverBrush", "#33FFFFFF");
                }
                else
                {
                    SetBrush("WindowBgBrush", "#202020");
                    SetBrush("PanelBrush", "#2B2B2B");
                    SetBrush("PanelAltBrush", "#333333");
                    SetBrush("BorderBrushLight", "#3F3F3F");
                    SetBrush("WindowBorderBrush", "#3F3F3F");
                    SetBrush("InputBorderBrush", "#4A4A4A");
                    SetBrush("InputBgBrush", "#1F1F1F");
                    SetBrush("DropdownBgBrush", "#2B2B2B");
                    SetBrush("TextBrush", "#F3F3F3");
                    SetBrush("TextSecondaryBrush", "#C5C5C5");
                    SetBrush("TextTertiaryBrush", "#9A9A9A");
                    SetBrush("AccentBrush", "#0EA5E9");
                    SetBrush("AccentHiBrush", "#38BDF8");
                    SetBrush("AccentPressedBrush", "#0284C7");
                    SetBrush("AccentSoftBrush", "#0E3A47");
                    SetBrush("AccentTextBrush", "#7DD3FC");
                    SetBrush("AccentOnBrush", "#06212A");
                    SetBrush("HoverBrush", "#3A3A3A");
                    SetBrush("HoverSoftBrush", "#333333");
                    SetBrush("ToolbarHoverBrush", "#333333");
                    SetBrush("ToolbarPressedBrush", "#404040");
                    SetBrush("BadgeBgBrush", "#0E3A47");
                    SetBrush("BadgeNeutralBgBrush", "#333333");
                    SetBrush("SelectionBrush", "#155E75");
                    SetBrush("SelectedTextBrush", "#F3F3F3");
                    SetBrush("CheckBoxBgBrush", "#1F1F1F");
                    SetBrush("CheckBoxBorderBrush", "#6F6F6F");
                    SetBrush("ScrollThumbBrush", "#5C5C5C");
                    SetBrush("DangerBrush", "#F87171");
                    SetBrush("DangerBgBrush", "#3A2020");
                    SetBrush("DangerBorderBrush", "#6B2E2E");
                    SetBrush("DangerTextBrush", "#FCA5A5");
                    SetBrush("WarningBgBrush", "#4D3A2A10");
                    SetBrush("WarningTextBrush", "#FBBF24");
                    SetBrush("WindowBtnHoverBrush", "#333333");
                }
            }

            UpdateWindowChrome();
            try { ThemeChanged?.Invoke(); } catch { }
        }

        private static void SetBrush(string key, string hex)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;
                var color = (Color)ColorConverter.ConvertFromString(hex);
                app.Resources[key] = new SolidColorBrush(color);
            }
            catch { }
        }

        public static void ApplyDwmTheme(Window window)
        {
            if (window == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = IsDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            }
            catch { }
        }

        private static void UpdateWindowChrome()
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;
                foreach (Window w in app.Windows)
                    ApplyDwmTheme(w);
            }
            catch { }
        }
    }
}