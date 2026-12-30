using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace SimpleZip
{
    public partial class ExtractDialog : Window
    {
        private readonly List<string> _archives;
        private bool _syncPwd;
        private bool _init;
        private ArchiveListing _listing;
        public ExtractOptions ResultOptions { get; private set; }

        public ExtractDialog(IEnumerable<string> archives, string outputFolder = null)
        {
            InitializeComponent();
            _archives = (archives ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            _init = true;
            SelectByTag(OverwriteCombo, Settings.ExtractOverwrite, 0);
            PathModeCombo.SelectedIndex = 0;  // 保留完整路径
            string first = _archives.FirstOrDefault() ?? "";
            string name = Path.GetFileName(first);
            ArchiveNameText.Text = _archives.Count > 1 ? (name + " 等 " + _archives.Count + " 个压缩包") : (string.IsNullOrEmpty(name) ? "压缩包" : name);
            FormatBadgeText.Text = FormatBadge(first);
            if (string.IsNullOrEmpty(outputFolder))
            {
                string dir = string.IsNullOrEmpty(first) ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : (Path.GetDirectoryName(first) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                if (Settings.ExtractFolderMode == "current")
                {
                    outputFolder = dir;
                }
                else
                {
                    string baseName = StripExt(name);
                    if (string.IsNullOrEmpty(baseName)) baseName = "解压文件";
                    outputFolder = Path.Combine(dir, baseName);
                }
            }
            TargetBox.Text = outputFolder.TrimEnd('\\') + "\\";
            WindowGlass.Attach(this, RootBorder, 10);
            _init = false;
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

        private static string FormatBadge(string path)
        {
            string l = (path ?? "").ToLowerInvariant();
            if (l.EndsWith(".tar.gz") || l.EndsWith(".tgz")) return "TAR.GZ";
            if (l.EndsWith(".tar.bz2") || l.EndsWith(".tbz") || l.EndsWith(".tbz2")) return "TAR.BZ2";
            if (l.EndsWith(".tar.xz") || l.EndsWith(".txz")) return "TAR.XZ";
            return Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        }

        private static readonly string[] KnownExts = { ".tar.gz", ".tgz", ".tar.bz2", ".tbz2", ".tbz", ".tar.xz", ".txz", ".7z", ".zip", ".rar", ".tar", ".gz", ".bz2", ".xz", ".cab", ".iso", ".wim", ".001" };

        private static string StripExt(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string lower = name.ToLowerInvariant();
            foreach (string ext in KnownExts)
                if (lower.EndsWith(ext)) return name.Substring(0, name.Length - ext.Length);
            return Path.GetFileNameWithoutExtension(name);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            WindowActivation.Attach(this);
            TargetBox.Focus();
            TargetBox.CaretIndex = TargetBox.Text.Length;
            if (_archives.Count == 0) return;
            try
            {
                string first = _archives[0];
                var listing = await Task.Run(() => SevenZip.ListArchive(first));
                _listing = listing;
                if (_archives.Count == 1)
                {
                    string info = string.Format("{0} 个文件，{1} 个文件夹 · {2} · {3}",
                        listing.FileCount, listing.FolderCount,
                        ProgressWindow.FormatBytes(listing.TotalSize > 0 ? listing.TotalSize : listing.PhysicalSize),
                        File.Exists(first) ? File.GetLastWriteTime(first).ToString("yyyy/MM/dd HH:mm") : "");
                    ArchiveDetailText.Text = info.TrimEnd(' ', '·');
                }
                else
                {
                    long total = 0;
                    int files = 0;
                    foreach (var a in _archives)
                    {
                        try { var l = SevenZip.ListArchive(a); total += l.TotalSize; files += l.FileCount; } catch { }
                    }
                    ArchiveDetailText.Text = string.Format("{0} 个压缩包 · 共 {1} 个文件 · {2}", _archives.Count, files, ProgressWindow.FormatBytes(total));
                }
            }
            catch
            {
                ArchiveDetailText.Text = _archives.Count == 1
                    ? (File.Exists(_archives[0]) ? ProgressWindow.FormatBytes(new FileInfo(_archives[0]).Length) : "")
                    : _archives.Count + " 个压缩包";
            }
        }

        private void PathModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PathBadgeText == null) return;
            string tag = (PathModeCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            PathBadgeText.Text = tag == "flat" ? "无路径展开" : "保留文件夹结构";
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择解压目标文件夹";
                dlg.ShowNewFolderButton = true;
                string cur = TargetBox.Text.Trim().TrimEnd('\\');
                if (Directory.Exists(cur)) dlg.SelectedPath = cur;
                var helper = new WindowInteropHelper(this);
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    TargetBox.Text = dlg.SelectedPath.TrimEnd('\\') + "\\";
                }
            }
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_syncPwd) return;
            _syncPwd = true;
            PasswordVisibleBox.Text = PasswordBox.Password;
            _syncPwd = false;
        }
        private void PasswordVisibleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncPwd) return;
            _syncPwd = true;
            PasswordBox.Password = PasswordVisibleBox.Text;
            _syncPwd = false;
        }
        private void ShowPasswordCheck_Click(object sender, RoutedEventArgs e)
        {
            bool show = ShowPasswordCheck.IsChecked == true;
            PasswordBox.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            PasswordVisibleBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (_archives.Count == 0)
            {
                MessageBox.Show(this, "没有可解压的压缩包。", "解压到指定文件夹", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string target = TargetBox.Text.Trim().Trim('"');
            if (string.IsNullOrEmpty(target))
            {
                MessageBox.Show(this, "请输入解压目标文件夹。", "解压到指定文件夹", MessageBoxButton.OK, MessageBoxImage.Information);
                TargetBox.Focus();
                return;
            }
            target = Environment.ExpandEnvironmentVariables(target);
            if (!Path.IsPathRooted(target))
                target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), target);
            try
            {
                if (!Directory.Exists(target)) Directory.CreateDirectory(target);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法创建目标文件夹：\n" + ex.Message, "解压到指定文件夹", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string pwd = ShowPasswordCheck.IsChecked == true ? PasswordVisibleBox.Text : PasswordBox.Password;
            string owTag = (OverwriteCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "ask";
            OverwritePolicy ow = OverwritePolicy.Ask;
            if (owTag == "overwrite") ow = OverwritePolicy.OverwriteAll;
            else if (owTag == "skip") ow = OverwritePolicy.SkipExisting;
            else if (owTag == "rename") ow = OverwritePolicy.AutoRename;
            bool keep = ((PathModeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "keep") == "keep";
            ResultOptions = new ExtractOptions
            {
                Archives = _archives,
                OutputFolder = target,
                Overwrite = ow,
                KeepPaths = keep,
                Password = string.IsNullOrEmpty(pwd) ? null : pwd,
                OpenFolderAfter = OpenAfterCheck.IsChecked == true
            };
            DialogResult = true;
            Close();
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(this,
                "选择目标文件夹与覆盖策略后点击“确定”。\n\n" +
                "· 覆盖前询问：仅在目标位置已有同名文件时询问\n" +
                "· 自动重命名：保留现有文件，为冲突文件追加序号\n" +
                "· 无路径：把所有文件直接解压到目标文件夹（不创建子目录）\n" +
                "· 若压缩包已加密，请在“解压密码”中输入密码",
                "解压到指定文件夹 - 帮助", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove();
        }
    }
}