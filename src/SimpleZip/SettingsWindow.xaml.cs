using SimpleZip.Services;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SimpleZip
{
    public partial class SettingsWindow : Window
    {
        private bool _loading = true;
        private readonly Stopwatch _openWatch;
        private readonly long _ctorTicks;

        public SettingsWindow()
        {
            _openWatch = Stopwatch.StartNew();
            _ctorTicks = Stopwatch.GetTimestamp();
            long s0 = _ctorTicks;
            InitializeComponent();
            long tInit = Stopwatch.GetTimestamp();
            SelectThemeRadio(Settings.Theme);
            SelectMaterialRadio(Settings.WindowMaterial);
            SelectByTag(FormatCombo, Settings.DefaultFormat, 0);
            SelectByTag(LevelCombo, Settings.DefaultLevel.ToString(), 3);
            SelectByTag(OverwriteCombo, Settings.ExtractOverwrite, 0);
            SelectByTag(FolderModeCombo, Settings.ExtractFolderMode, 0);
            long tSelect = Stopwatch.GetTimestamp();
            NavList.SelectedIndex = 0;
            long tNav = Stopwatch.GetTimestamp();
            WindowGlass.Attach(this, RootBorder, 10);
            long tAttach = Stopwatch.GetTimestamp();
            _loading = false;
            Logger.Info(string.Format("设置计时: 构造 InitializeComponent={0:F1}ms Select={1:F1}ms Nav={2:F1}ms WindowGlass.Attach={3:F1}ms 合计={4:F1}ms",
                Ms(s0, tInit), Ms(tInit, tSelect), Ms(tSelect, tNav), Ms(tNav, tAttach), Ms(s0, tAttach)));
        }

        private static double Ms(long from, long to)
        {
            return (to - from) * 1000.0 / Stopwatch.Frequency;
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

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            Logger.Info(string.Format("设置计时: SourceInitialized +{0:F1}ms", _openWatch.Elapsed.TotalMilliseconds));
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            Logger.Info(string.Format("设置计时: Loaded开始 +{0:F1}ms", _openWatch.Elapsed.TotalMilliseconds));
            // 先让窗口立即显示，关联状态在后台线程查询后再回填，避免注册表/文件检查阻塞首帧
            Dispatcher.BeginInvoke(new Action(UpdateAssocStatusAsync), DispatcherPriority.Background);
            WindowActivation.Attach(this);
        }

        private void Window_ContentRendered(object sender, EventArgs e)
        {
            Logger.Info(string.Format("设置计时: ContentRendered +{0:F1}ms", _openWatch.Elapsed.TotalMilliseconds));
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
            if (index == 3) UpdateAssocStatusAsync();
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

        private int _assocQueryVersion;

        private static string ReadAssocStatusText()
        {
            try
            {
                int n = AssocManager.CountAssociations();
                bool shell = AssocManager.ShellExtensionRegistered();
                return string.Format(
                    "压缩包文件关联：已生效 {0}/24\n资源管理器右键菜单（7-zip.dll）：{1}",
                    n, shell ? "已注册" : "未注册");
            }
            catch (Exception ex)
            {
                return "无法读取关联状态：" + ex.Message;
            }
        }

        private void UpdateAssocStatusAsync()
        {
            int version = ++_assocQueryVersion;
            var sw = Stopwatch.StartNew();
            Task.Run(() =>
            {
                string text = ReadAssocStatusText();
                long ms = sw.ElapsedMilliseconds;
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (version != _assocQueryVersion) return;
                        AssocStatusText.Text = text;
                        Logger.Info(string.Format("设置计时: UpdateAssocStatus(后台)={0}ms 总耗时=+{1:F1}ms", ms, _openWatch.Elapsed.TotalMilliseconds));
                    }), DispatcherPriority.Background);
                }
                catch { }
            });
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
                        UiDialogs.Show(this,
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
                    UiDialogs.Show(this,
                        "修复失败（退出码 " + code + "）。请关闭正在占用 7-zip.dll 的资源管理器窗口或压缩软件后重试。",
                        "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                try { AssocManager.RestartExplorer(); } catch { }
                UpdateAssocStatusAsync();
                int n = AssocManager.CountAssociations();
                UiDialogs.Show(this,
                    string.Format("已修复文件关联与资源管理器右键菜单。\n当前已生效压缩包关联：{0}/24。", n),
                    "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                UiDialogs.Show(this, "修复失败：" + ex.Message, "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                RepairButton.IsEnabled = true;
            }
        }

        private void RemoveAssocButton_Click(object sender, RoutedEventArgs e)
        {
            var r = UiDialogs.Show(this,
                "确定要移除压缩包文件关联与资源管理器右键菜单吗？\n用户偏好设置会保留。",
                "文件关联与右键菜单", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            RemoveAssocButton.IsEnabled = false;
            try
            {
                if (!AssocManager.IsAdministrator)
                {
                    int code;
                    string err;
                    if (!AssocManager.TryRunElevated("--unregister-assoc", out code, out err))
                    {
                        UiDialogs.Show(this, "无法获得管理员权限：" + err + "\n\n请在 UAC 提示中选择“是”，或以管理员身份运行本程序后重试。",
                            "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (code != 0)
                    {
                        UiDialogs.Show(this, "移除失败（退出码 " + code + "）。请关闭占用 7-zip.dll 的程序后重试。",
                            "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                else
                {
                    AssocManager.UnregisterAll();
                    try { AssocManager.RestartExplorer(); } catch { }
                }
                UpdateAssocStatusAsync();
                UiDialogs.Show(this, "已移除压缩包关联与右键菜单。", "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                UiDialogs.Show(this, "移除失败：" + ex.Message, "文件关联与右键菜单", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                RemoveAssocButton.IsEnabled = true;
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