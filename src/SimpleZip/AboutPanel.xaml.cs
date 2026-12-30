using SimpleZip.Services;
using System;
using System.Windows;
using System.Windows.Controls;

namespace SimpleZip
{
    /// <summary>“关于”内容：设置 → 关于 与 帮助 → 关于 共用同一控件，保证文案与日志入口完全一致。</summary>
    public partial class AboutPanel : UserControl
    {
        public AboutPanel()
        {
            InitializeComponent();
        }

        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                LogPathText.Text = "日志目录：" + Logger.LogDirectory + "\n日志文件：" + Logger.LogPath + "（单文件上限 2 MB，保留当前 + 2 份历史）";
            }
            catch { LogPathText.Text = "日志路径不可用"; }
        }

        private void OpenLogButton_Click(object sender, RoutedEventArgs e)
        {
            try { Logger.OpenLogFolder(); }
            catch (Exception ex)
            {
                Logger.Error("打开日志目录失败", ex);
                UiDialogs.Show(Window.GetWindow(this), "无法打开日志目录：" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}