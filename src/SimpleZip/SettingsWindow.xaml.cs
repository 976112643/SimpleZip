using SimpleZip.Services;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleZip
{
    public partial class SettingsWindow : Window
    {
        private bool _loading = true;

        public SettingsWindow()
        {
            InitializeComponent();
            SelectThemeRadio(Settings.Theme);
            SelectMaterialRadio(Settings.WindowMaterial);
            SelectByTag(FormatCombo, Settings.DefaultFormat, 0);
            SelectByTag(LevelCombo, Settings.DefaultLevel.ToString(), 3);
            SelectByTag(OverwriteCombo, Settings.ExtractOverwrite, 0);
            SelectByTag(FolderModeCombo, Settings.ExtractFolderMode, 0);
            NavList.SelectedIndex = 0;
            try
            {
                LogPathText.Text = "日志目录：" + Logger.LogDirectory + "\n日志文件：" + Logger.LogPath + "（单文件上限 2 MB，保留当前 + 2 份历史）";
            }
            catch { LogPathText.Text = "日志路径不可用"; }
            WindowGlass.Attach(this, RootBorder, 10);
            _loading = false;
        }

        private void OpenLogButton_Click(object sender, RoutedEventArgs e)
        {
            try { Logger.OpenLogFolder(); }
            catch (Exception ex)
            {
                Logger.Error("打开日志目录失败", ex);
                UiDialogs.Show(this, "无法打开日志目录：" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SelectThemeRadio(string theme)
        {
            string v = ThemeManager.Normalize(theme);
            ThemeLightRadio.IsChecked = v == "light";
            ThemeDarkRadio.IsChecked = v == "dark";
            ThemeSystemRadio.IsChecked = v == "system";
        }

        private void SelectMaterialRadio(string material)
        {
            bool solid = string.Equals(material, "solid", StringComparison.OrdinalIgnoreCase);
            MaterialSolidRadio.IsChecked = solid;
            MaterialGlassRadio.IsChecked = !solid;
        }

        private static void SelectByTag(ComboBox combo, string tag, int fallbackIndex)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (string.Equals((combo.Items[i] as ComboBoxItem)?.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            combo.SelectedIndex = fallbackIndex;
        }

        private static new string Tag(ComboBox combo)
        {
            return (combo.SelectedItem as ComboBoxItem)?.Tag as string;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateAssocStatus();
            WindowActivation.Attach(this);
        }

        private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PageAppearance == null) return;
            int index = Math.Max(0, NavList.SelectedIndex);
            PageAppearance.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageCompress.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            PageExtract.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            PageAssoc.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
            if (index == 3) UpdateAssocStatus();
        }

        private void NotifyOwner()
        {
            try
            {
                var mw = Owner as MainWindow;
                if (mw != null) mw.RefreshFromSettings();
            }
            catch { }
        }

        private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            string theme = (sender as RadioButton)?.Tag as string ?? "light";
            if (string.Equals(Settings.Theme, theme, StringComparison.OrdinalIgnoreCase)) return;
            Settings.Theme = theme;
            ThemeManager.Apply(Settings.Theme);
            NotifyOwner();
        }

        private void MaterialRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            string material = (sender as RadioButton)?.Tag as string ?? "glass";
            if (string.Equals(Settings.WindowMaterial, material, StringComparison.OrdinalIgnoreCase)) return;
            Settings.WindowMaterial = material;
            WindowGlass.ResetSupportCache();
            ThemeManager.Apply(Settings.Theme, true);
            WindowGlass.Refresh(this);
            if (Owner != null) WindowGlass.Refresh(Owner);
            NotifyOwner();
        }

        private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            Settings.DefaultFormat = Tag(FormatCombo) ?? "zip";
        }

        private void LevelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            int level;
            if (int.TryParse(Tag(LevelCombo), out level)) Settings.DefaultLevel = level;
        }

        private void OverwriteCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            Settings.ExtractOverwrite = Tag(OverwriteCombo) ?? "ask";
        }

        private void FolderModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            Settings.ExtractFolderMode = Tag(FolderModeCombo) ?? "subfolder";
        }

        private void UpdateAssocStatus()
        {
            try
            {
                int n = AssocManager.CountAssociations();
                bool shell = AssocManager.ShellExtensionRegistered();
                AssocStatusText.Text = string.Format(
                    "压缩包文件关联：已生效 {0}/24\n资源管理器右键菜单（7-zip.dll）：{1}",
                    n, shell ? "已注册" : "未注册");
            }
            catch (Exception ex)
            {
                AssocStatusText.Text = "无法读取关联状态：" + ex.Message;
            }
        }

        private void RepairButton_Click(object sender, RoutedEventArgs e)
        {
            RepairButton.IsEnabled = false;
            try
            {
                int code = 0;
                string err = null;
                if (!AssocManager.IsAdministrator)
                {
                    if (!AssocManager.TryRunElevated("--register-assoc --no-restart", out code, out err))
                    {
                        MessageBox.Show(this,
                            "修复压缩包关联与右键菜单需要管理员权限，未能获得提升权限：\n" + err +
                            "\n\n请在 UAC 提示中选择“是”，或以管理员身份运行本程序后重试。",
                            "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                else
                {
                    code = AssocManager.RegisterAll();
                }
                if (code != 0)
                {
                    MessageBox.Show(this,
                        "修复失败（退出码 " + code + "）。请关闭正在占用 7-zip.dll 的资源管理器窗口或压缩软件后重试。",
                        "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                try { AssocManager.RestartExplorer(); } catch { }
                UpdateAssocStatus();
                int n = AssocManager.CountAssociations();
                MessageBox.Show(this,
                    string.Format("已修复文件关联与资源管理器右键菜单。\n当前已生效压缩包关联：{0}/24。", n),
                    "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "修复失败：" + ex.Message, "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                RepairButton.IsEnabled = true;
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }
    }
}