using System;
using System.Windows;
using System.Windows.Media;

namespace SimpleZip
{
    /// <summary>浅色 / 深色主题切换：更新自定义配色资源并同步 WPF-UI 主题。</summary>
    public static class ThemeManager
    {
        public static void Apply(string theme, bool updateWpfUi = true)
        {
            bool dark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase);
            if (updateWpfUi)
            {
                try
                {
                    Wpf.Ui.Appearance.ApplicationThemeManager.Apply(dark
                        ? Wpf.Ui.Appearance.ApplicationTheme.Dark
                        : Wpf.Ui.Appearance.ApplicationTheme.Light);
                }
                catch { }
            }
            SetBrush("AppBgBrush", dark ? "#1B1B1B" : "#F3F3F3");
            SetBrush("PanelBrush", dark ? "#252526" : "#FFFFFF");
            SetBrush("BorderBrushLight", dark ? "#3A3A3A" : "#E5E5E5");
            SetBrush("InputBorderBrush", dark ? "#4B5563" : "#D1D5DB");
            SetBrush("TextBrush", dark ? "#F3F4F6" : "#1F1F1F");
            SetBrush("TextSecondaryBrush", dark ? "#B8C0CC" : "#5F6B7A");
            SetBrush("TextTertiaryBrush", dark ? "#8B949E" : "#8A94A0");
            SetBrush("AccentBrush", dark ? "#0EA5E9" : "#0891B2");
            SetBrush("AccentHiBrush", dark ? "#38BDF8" : "#0EA5E9");
            SetBrush("AccentSoftBrush", dark ? "#0C3B4A" : "#E0F2FE");
            SetBrush("AccentTextBrush", dark ? "#7DD3FC" : "#075985");
            SetBrush("HoverBrush", dark ? "#2D353B" : "#F2F8FA");
            SetBrush("HoverSoftBrush", dark ? "#2A2A2C" : "#F5F8FA");
        }

        private static void SetBrush(string key, string hex)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;
                var color = (Color)ColorConverter.ConvertFromString(hex);
                if (app.Resources[key] is SolidColorBrush sb)
                {
                    if (!sb.IsFrozen)
                    {
                        sb.Color = color;
                        return;
                    }
                }
                app.Resources[key] = new SolidColorBrush(color);
            }
            catch { }
        }
    }
}