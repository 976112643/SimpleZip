using System;
using System.Windows;

namespace SimpleZip.Services
{
    /// <summary>
    /// 统一消息框入口：Shell 扩展/命令行没有主窗口时不能用 null 作为 MessageBox 的 owner，
    /// 否则 WPF 会抛出 ArgumentNullException("window")；这里在无 owner 时改用无 owner 重载。
    /// </summary>
    public static class UiDialogs
    {
        public static MessageBoxResult Show(Window owner, string message, string caption,
            MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.Information)
        {
            Window w = owner;
            if (w == null)
            {
                try
                {
                    var app = Application.Current;
                    if (app != null) w = app.MainWindow;
                }
                catch { w = null; }
            }
            if (w != null)
            {
                try
                {
                    if (w.IsLoaded && w.IsVisible)
                        return MessageBox.Show(w, message, caption, buttons, image);
                }
                catch (Exception ex)
                {
                    Logger.Error("显示消息框失败（使用 owner）: " + caption, ex);
                }
            }
            try
            {
                return MessageBox.Show(message, caption, buttons, image);
            }
            catch (Exception ex)
            {
                Logger.Error("显示消息框失败（无 owner）: " + caption + " message=" + message, ex);
                return MessageBoxResult.None;
            }
        }
    }
}
