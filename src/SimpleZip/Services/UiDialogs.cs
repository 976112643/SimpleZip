using System;
using System.Windows;
using System.Windows.Threading;

namespace SimpleZip.Services
{
    /// <summary>
    /// 统一主题消息框入口：无 owner（Shell 扩展/命令行/主窗口未就绪）时使用无 owner 的主题对话框，
    /// 不再调用原生 MessageBox，所有窗口样式与主题保持一致。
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
                    if (app != null && app.MainWindow != null && app.MainWindow.IsLoaded && app.MainWindow.IsVisible)
                        w = app.MainWindow;
                }
                catch { w = null; }
            }
            if (w != null)
            {
                try
                {
                    if (!w.IsLoaded || !w.IsVisible) w = null;
                }
                catch { w = null; }
            }

            Func<MessageBoxResult> show = () =>
            {
                try
                {
                    var dlg = new MessageDialog(caption, message, buttons, image);
                    if (w != null)
                    {
                        dlg.Owner = w;
                        dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                        dlg.ShowInTaskbar = false;
                    }
                    else
                    {
                        dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                        dlg.ShowInTaskbar = true;
                    }
                    dlg.ShowDialog();
                    return dlg.Result;
                }
                catch (Exception ex)
                {
                    Logger.Error("显示主题消息框失败: " + caption + " message=" + message, ex);
                    return MessageBoxResult.None;
                }
            };

            try
            {
                var app = Application.Current;
                if (app != null && app.Dispatcher != null && !app.Dispatcher.CheckAccess())
                    return (MessageBoxResult)app.Dispatcher.Invoke(show);
                return show();
            }
            catch (Exception ex)
            {
                Logger.Error("显示主题消息框调度失败: " + caption, ex);
                return MessageBoxResult.None;
            }
        }
    }
}