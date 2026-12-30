using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SimpleZip
{
    public partial class CompressDialog : Window
    {
        private readonly List<string> _inputs;
        private readonly ObservableCollection<ExcludeRule> _excludeRules = new ObservableCollection<ExcludeRule>();
        private bool _excludeEnabled = true;
        private bool _init;
        private bool _syncPwd;
        public CompressOptions ResultOptions { get; private set; }

        public CompressDialog(IEnumerable<string> inputs, string archivePath = null, string format = null)
        {
            InitializeComponent();
            ExcludeList.ItemsSource = _excludeRules;
            WindowGlass.Attach(this, RootBorder, 10);
            _inputs = (inputs ?? Enumerable.Empty<string>()).Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            _init = true;
            int cpus = Environment.ProcessorCount;
            ThreadBox.Text = cpus.ToString();
            CpuHintText.Text = "/ " + cpus + " 个逻辑处理器";
            DictionaryCombo.SelectedIndex = 4; // 32 MB
            WordCombo.SelectedIndex = 1;       // 32
            SelectLevel(Settings.DefaultLevel);
            UpdateCombo.SelectedIndex = 0;
            PathModeCombo.SelectedIndex = 0;
            FormatCombo.SelectedIndex = 1;

            string fmt = (format ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(archivePath))
            {
                if (string.IsNullOrEmpty(fmt)) fmt = Settings.DefaultFormat;
                archivePath = SuggestArchivePath(_inputs, fmt);
            }
            if (string.IsNullOrEmpty(fmt))
            {
                string ext = Path.GetExtension(archivePath ?? "").ToLowerInvariant();
                if (ext == ".7z") fmt = "7z";
                else if (ext == ".zip") fmt = "zip";
                else if (ext == ".tar") fmt = "tar";
                else if (ext == ".xz") fmt = "xz";
                else if (ext == ".bz2") fmt = "bz2";
                else if ((archivePath ?? "").ToLowerInvariant().EndsWith(".tar.gz") || (archivePath ?? "").ToLowerInvariant().EndsWith(".tgz")) fmt = "tar.gz";
                else fmt = Settings.DefaultFormat;
            }
            SelectFormat(fmt);
            ArchivePathBox.Text = archivePath;
            _init = false;
            UpdateFormatUI();
            if (CurrentFormat != "7z")
            {
                DictionaryCombo.SelectedIndex = 0;
                WordCombo.SelectedIndex = 0;
            }
            RefreshExcludeUI();
            _init = true;
        }

        public static string SuggestArchivePath(List<string> inputs, string format = "zip")
        {
            string ext = SevenZip.FormatExt(string.IsNullOrEmpty(format) ? "zip" : format);
            if (inputs == null || inputs.Count == 0)
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "新建压缩包" + ext);
            string first = inputs[0];
            string dir;
            string baseName;
            if (inputs.Count == 1)
            {
                if (Directory.Exists(first)) { dir = Path.GetDirectoryName(first.TrimEnd('\\')); baseName = Path.GetFileName(first.TrimEnd('\\')); }
                else { dir = Path.GetDirectoryName(first); baseName = Path.GetFileNameWithoutExtension(first); }
            }
            else
            {
                var dirs = inputs.Select(p =>
                {
                    if (Directory.Exists(p)) return Path.GetDirectoryName(p.TrimEnd('\\'));
                    return Path.GetDirectoryName(p);
                }).Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (dirs.Count == 1) { dir = dirs[0]; baseName = Path.GetFileName(dir.TrimEnd('\\')); }
                else { dir = dirs.FirstOrDefault() ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); baseName = "压缩包"; }
            }
            if (string.IsNullOrEmpty(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(dir, baseName + ext);
        }

        private void SelectFormat(string fmt)
        {
            for (int i = 0; i < FormatCombo.Items.Count; i++)
            {
                if (string.Equals((FormatCombo.Items[i] as ComboBoxItem)?.Tag as string, fmt, StringComparison.OrdinalIgnoreCase))
                {
                    FormatCombo.SelectedIndex = i;
                    return;
                }
            }
            FormatCombo.SelectedIndex = 1;
        }

        private void SelectLevel(int level)
        {
            string want = level.ToString();
            for (int i = 0; i < LevelCombo.Items.Count; i++)
            {
                if (string.Equals((LevelCombo.Items[i] as ComboBoxItem)?.Tag as string, want, StringComparison.Ordinal))
                {
                    LevelCombo.SelectedIndex = i;
                    return;
                }
            }
            LevelCombo.SelectedIndex = 3;
        }

        private string CurrentFormat
        {
            get { return ((FormatCombo.SelectedItem as ComboBoxItem)?.Tag as string) ?? "zip"; }
        }

        private static string Tag(ComboBox cb)
        {
            return (cb.SelectedItem as ComboBoxItem)?.Tag as string;
        }

        private void UpdateFormatUI()
        {
            string fmt = CurrentFormat;
            string method, desc;
            switch (fmt)
            {
                case "7z": method = "LZMA2"; desc = "LZMA2"; break;
                case "zip": method = "Deflate"; desc = "Deflate"; break;
                case "tar": method = "仅打包"; desc = "TAR"; break;
                case "tar.gz": method = "GZip"; desc = "GZip"; break;
                case "xz": method = "XZ"; desc = "XZ"; break;
                case "bz2": method = "BZip2"; desc = "BZip2"; break;
                default: method = "Deflate"; desc = "Deflate"; break;
            }
            MethodItem.Content = method;
            FormatBadgeText.Text = SevenZip.FormatDisplay(fmt) + " · " + desc;
            bool canDict = fmt == "7z";
            DictionaryCombo.IsEnabled = canDict;
            WordCombo.IsEnabled = canDict;
            if (!canDict && _init)
            {
                DictionaryCombo.SelectedIndex = 0;
                WordCombo.SelectedIndex = 0;
            }
            LevelCombo.IsEnabled = fmt != "tar";
            if (!string.IsNullOrWhiteSpace(ResultOptions?.Password) || PasswordBox.Password.Length > 0)
            {
                // 密码保持可用；TAR 不支持加密，由运行前校验处理
            }
        }

        private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_init) return;
            UpdateFormatUI();
            if (_init) SyncExtension();
        }

        private static readonly string[] KnownExts = { ".tar.gz", ".tgz", ".tar.bz2", ".tbz2", ".tbz", ".tar.xz", ".txz", ".tar", ".7z", ".zip", ".xz", ".bz2", ".gz" };

        private string StripKnownExt(string path)
        {
            string lower = path.ToLowerInvariant();
            foreach (string ext in KnownExts)
                if (lower.EndsWith(ext)) return path.Substring(0, path.Length - ext.Length);
            return path;
        }

        private void SyncExtension()
        {
            string p = ArchivePathBox.Text.Trim();
            if (string.IsNullOrEmpty(p)) return;
            string lower = p.ToLowerInvariant();
            bool hasKnown = KnownExts.Any(ext => lower.EndsWith(ext));
            if (!hasKnown)
            {
                // 用户输入的是普通文件名（如 .txt 或没有扩展名）时不强制追加
                string ext = Path.GetExtension(p);
                if (!string.IsNullOrEmpty(ext)) return;
            }
            string newPath = StripKnownExt(p) + SevenZip.FormatExt(CurrentFormat);
            if (!string.Equals(newPath, p, StringComparison.OrdinalIgnoreCase))
                ArchivePathBox.Text = newPath;
        }

        private void ArchivePathBox_LostFocus(object sender, RoutedEventArgs e)
        {
            string p = ArchivePathBox.Text.Trim();
            if (string.IsNullOrEmpty(p)) return;
            string lower = p.ToLowerInvariant();
            string fmt = null;
            if (lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz")) fmt = "tar.gz";
            else if (lower.EndsWith(".7z")) fmt = "7z";
            else if (lower.EndsWith(".zip")) fmt = "zip";
            else if (lower.EndsWith(".tar")) fmt = "tar";
            else if (lower.EndsWith(".xz") || lower.EndsWith(".txz")) fmt = "xz";
            else if (lower.EndsWith(".bz2") || lower.EndsWith(".tbz") || lower.EndsWith(".tbz2")) fmt = "bz2";
            if (fmt != null && fmt != CurrentFormat)
            {
                _init = false;
                SelectFormat(fmt);
                UpdateFormatUI();
                _init = true;
            }
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "选择压缩文件名",
                FileName = Path.GetFileName(ArchivePathBox.Text),
                InitialDirectory = SafeDir(ArchivePathBox.Text),
                Filter = "ZIP 压缩文件 (*.zip)|*.zip|7Z 压缩文件 (*.7z)|*.7z|TAR.GZ 压缩文件 (*.tar.gz)|*.tar.gz|TAR 归档 (*.tar)|*.tar|XZ 压缩文件 (*.xz)|*.xz|BZ2 压缩文件 (*.bz2)|*.bz2|所有文件 (*.*)|*.*",
                OverwritePrompt = false
            };
            if (dlg.ShowDialog(this) == true)
            {
                ArchivePathBox.Text = dlg.FileName;
                ArchivePathBox_LostFocus(null, null);
            }
        }

        private static string SafeDir(string path)
        {
            try
            {
                string d = Path.GetDirectoryName(path);
                return (!string.IsNullOrEmpty(d) && Directory.Exists(d)) ? d : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            catch { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); }
        }

        // ---- 密码同步 ----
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
        private void Password2Box_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_syncPwd) return;
            _syncPwd = true;
            Password2VisibleBox.Text = Password2Box.Password;
            _syncPwd = false;
        }
        private void Password2VisibleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncPwd) return;
            _syncPwd = true;
            Password2Box.Password = Password2VisibleBox.Text;
            _syncPwd = false;
        }
        private void ShowPasswordCheck_Click(object sender, RoutedEventArgs e)
        {
            bool show = ShowPasswordCheck.IsChecked == true;
            PasswordBox.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            PasswordVisibleBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            Password2Box.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            Password2VisibleBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            string path = ArchivePathBox.Text.Trim().Trim('"');
            if (string.IsNullOrEmpty(path))
            {
                MessageBox.Show(this, "请输入压缩文件名。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
                ArchivePathBox.Focus();
                return;
            }
            path = Environment.ExpandEnvironmentVariables(path);
            if (!Path.IsPathRooted(path))
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), path);
            string lower = path.ToLowerInvariant();
            if (!KnownExts.Any(ext => lower.EndsWith(ext)))
                path += SevenZip.FormatExt(CurrentFormat);
            string dir = null;
            try { dir = Path.GetDirectoryName(path); } catch { }
            if (string.IsNullOrEmpty(dir))
            {
                MessageBox.Show(this, "压缩文件路径无效。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法创建目标文件夹：\n" + ex.Message, "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string pwd = ShowPasswordCheck.IsChecked == true ? PasswordVisibleBox.Text : PasswordBox.Password;
            string pwd2 = ShowPasswordCheck.IsChecked == true ? Password2VisibleBox.Text : Password2Box.Password;
            if (!string.IsNullOrEmpty(pwd) && pwd != pwd2)
            {
                MessageBox.Show(this, "两次输入的密码不一致，请重新输入。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string fmt = CurrentFormat;
            if (!string.IsNullOrEmpty(pwd) && (fmt == "tar" || fmt == "tar.gz" || fmt == "xz" || fmt == "bz2"))
            {
                MessageBox.Show(this, "TAR / TAR.GZ / XZ / BZ2 格式不支持加密。请选择 7Z 或 ZIP 格式。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if ((fmt == "tar" || fmt == "tar.gz" || fmt == "xz" || fmt == "bz2") && UpdateCombo.SelectedIndex > 0)
            {
                UpdateCombo.SelectedIndex = 0;
            }
            if (File.Exists(path))
            {
                var r = MessageBox.Show(this, "文件已存在：\n" + path + "\n\n是否更新/覆盖该压缩文件？", "添加到压缩文件", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }
            if (_inputs.Count == 0)
            {
                MessageBox.Show(this, "没有可压缩的文件或文件夹。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DeleteSourceCheck.IsChecked == true)
            {
                var r = MessageBox.Show(this, "压缩完成后将删除源文件/文件夹，是否继续？", "添加到压缩文件", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }
            int level = 5;
            if (!int.TryParse(Tag(LevelCombo), out level)) level = 5;
            string dict = Tag(DictionaryCombo);
            string word = Tag(WordCombo);
            string threads = ThreadBox.Text.Trim();
            int th;
            if (!int.TryParse(threads, out th) || th < 1)
                threads = Environment.ProcessorCount.ToString();
            List<string> excludeItems = _excludeEnabled
                ? ExcludeRule.BuildSevenZipPatterns(_excludeRules)
                : new List<string>();
            ResultOptions = new CompressOptions
            {
                ArchivePath = path,
                Format = fmt,
                Level = level,
                UpdateMode = Tag(UpdateCombo) ?? "add",
                Password = string.IsNullOrEmpty(pwd) ? null : pwd,
                ExcludePatterns = null,
                ExcludeItems = excludeItems,
                ThreadCount = threads,
                DictionarySize = fmt == "7z" ? dict : null,
                WordSize = fmt == "7z" ? word : null,
                DeleteSource = DeleteSourceCheck.IsChecked == true,
                Inputs = _inputs,
                WorkingDirectory = null
            };
            DialogResult = true;
            Close();
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(this,
                "选择压缩格式、等级和更新方式后点击“确定”。\n\n" +
                "· 7Z 支持 LZMA2 与 AES-256 加密\n" +
                "· ZIP 支持 Deflate 与 AES-256 加密\n" +
                "· TAR、TAR.GZ、XZ、BZ2 为归档/单流压缩格式，不支持加密\n" +
                "· 在“排除”页可以按文件名、通配符、相对路径或文件夹添加排除规则；文件夹规则会排除其全部内容",
                "添加到压缩文件 - 帮助", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OptionsButton_Click(object sender, RoutedEventArgs e)
        {
            SelectLevel(Settings.DefaultLevel);
            SelectFormat(Settings.DefaultFormat);
            UpdateCombo.SelectedIndex = 0;
            DictionaryCombo.SelectedIndex = 4;
            WordCombo.SelectedIndex = 1;
            ThreadBox.Text = Environment.ProcessorCount.ToString();
            _excludeRules.Clear();
            _excludeEnabled = true;
            if (ExcludeEnabledToggle != null) ExcludeEnabledToggle.IsChecked = true;
            if (ExcludeInputBox != null) ExcludeInputBox.Text = "";
            DeleteSourceCheck.IsChecked = false;
            UpdateFormatUI();
            RefreshExcludeUI();
        }

        // ================= 排除规则 =================
        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (PageGeneral == null || PageExclude == null) return;
            bool exclude = ReferenceEquals(sender, TabExclude);
            PageGeneral.Visibility = exclude ? Visibility.Collapsed : Visibility.Visible;
            PageExclude.Visibility = exclude ? Visibility.Visible : Visibility.Collapsed;
            if (TabHintText != null)
                TabHintText.Text = exclude ? "排除规则仅作用于当前压缩任务" : "选择压缩格式、等级、更新方式与密码";
        }

        private void OpenExcludeTab_Click(object sender, RoutedEventArgs e)
        {
            if (TabExclude != null) TabExclude.IsChecked = true;
            if (ExcludeInputBox != null) ExcludeInputBox.Focus();
        }

        private void ExcludeEnabledToggle_Click(object sender, RoutedEventArgs e)
        {
            _excludeEnabled = ExcludeEnabledToggle.IsChecked == true;
            RefreshExcludeUI();
        }

        private void ExcludeInputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ExcludePlaceholder != null)
                ExcludePlaceholder.Visibility = string.IsNullOrEmpty(ExcludeInputBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ExcludeInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (AddRuleFromInput(ExcludeInputBox.Text, false))
                {
                    ExcludeInputBox.Text = "";
                }
                e.Handled = true;
            }
        }

        private void AddRuleButton_Click(object sender, RoutedEventArgs e)
        {
            if (AddRuleFromInput(ExcludeInputBox.Text, false))
                ExcludeInputBox.Text = "";
            ExcludeInputBox.Focus();
        }

        private void QuickRule_Click(object sender, RoutedEventArgs e)
        {
            string text = (sender as Button)?.Tag as string;
            bool folder = string.Equals(text, "node_modules", StringComparison.OrdinalIgnoreCase) ||
                          (!string.IsNullOrEmpty(text) && text.EndsWith("\\", StringComparison.Ordinal));
            AddRuleFromInput(text, folder);
        }

        private bool AddRuleFromInput(string raw, bool forceFolder)
        {
            bool added = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            foreach (string part in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                ExcludeRule rule = ExcludeRule.ParseInput(part, forceFolder);
                if (rule != null && AddRule(rule)) added = true;
            }
            if (added) RefreshExcludeUI();
            return added;
        }

        private bool AddRule(ExcludeRule rule)
        {
            if (rule == null || string.IsNullOrEmpty(rule.Pattern)) return false;
            string key = rule.Kind + "|" + rule.Pattern;
            if (_excludeRules.Any(r => string.Equals(r.Kind + "|" + r.Pattern, key, StringComparison.OrdinalIgnoreCase)))
                return false;
            _excludeRules.Add(rule);
            return true;
        }

        private void RemoveRule_Click(object sender, RoutedEventArgs e)
        {
            var rule = (sender as Button)?.Tag as ExcludeRule;
            if (rule != null) _excludeRules.Remove(rule);
            RefreshExcludeUI();
        }

        private void ClearRules_Click(object sender, RoutedEventArgs e)
        {
            _excludeRules.Clear();
            RefreshExcludeUI();
        }

        private string CompressionRoot
        {
            get { return SevenZip.GetCompressionRoot(_inputs); }
        }

        private string RelativePatternForPath(string path)
        {
            try
            {
                string full = Path.GetFullPath(path.Trim().Trim('"'));
                string root = CompressionRoot;
                if (!string.IsNullOrEmpty(root))
                {
                    string rootTrim = root.TrimEnd('\\');
                    string prefix = rootTrim + "\\";
                    if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return full.Substring(prefix.Length);
                    if (string.Equals(full.TrimEnd('\\'), rootTrim, StringComparison.OrdinalIgnoreCase))
                        return Path.GetFileName(rootTrim);
                }
                string name = Path.GetFileName(full.TrimEnd('\\'));
                return string.IsNullOrEmpty(name) ? "" : name;
            }
            catch { return ""; }
        }

        private void AddPathRule(string path, bool folder)
        {
            string rel = RelativePatternForPath(path);
            if (string.IsNullOrEmpty(rel)) return;
            ExcludeRule rule = ExcludeRule.ParseInput(rel, folder);
            if (rule != null) AddRule(rule);
        }

        private string BrowseStartDirectory()
        {
            try
            {
                string root = CompressionRoot;
                if (!string.IsNullOrEmpty(root) && Directory.Exists(root)) return root;
                if (_inputs.Count > 0)
                {
                    string first = _inputs[0];
                    string dir = Directory.Exists(first) ? first : Path.GetDirectoryName(first);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                }
            }
            catch { }
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        private void BrowseExcludeFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择要排除的文件",
                Multiselect = true,
                InitialDirectory = BrowseStartDirectory(),
                Filter = "所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                bool changed = false;
                foreach (string f in dlg.FileNames)
                {
                    string rel = RelativePatternForPath(f);
                    if (string.IsNullOrEmpty(rel)) continue;
                    ExcludeRule rule = ExcludeRule.ParseInput(rel, false);
                    if (rule != null && AddRule(rule)) changed = true;
                }
                if (changed) RefreshExcludeUI();
            }
        }

        private void BrowseExcludeFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择要排除的文件夹";
                dlg.ShowNewFolderButton = false;
                dlg.SelectedPath = BrowseStartDirectory();
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    AddPathRule(dlg.SelectedPath, true);
                    RefreshExcludeUI();
                }
            }
        }

        private void ExcludeCard_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void ExcludeCard_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null) return;
            foreach (string p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) AddPathRule(p, true);
                    else if (File.Exists(p)) AddPathRule(p, false);
                }
                catch { }
            }
            RefreshExcludeUI();
            e.Handled = true;
        }

        private void RefreshExcludeUI()
        {
            if (ExcludeList == null) return;
            int n = _excludeRules.Count;
            int folders = _excludeRules.Count(r => r.Kind == ExcludeRuleKind.Folder);
            ExcludeTabCountText.Text = n.ToString();
            ExcludeCountText.Text = n + " 条规则";
            ExcludeEmptyHint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
            ExcludeStatusChipText.Text = _excludeEnabled ? "已启用" : "已关闭";
            ExcludeAddPanel.IsEnabled = _excludeEnabled;
            ExcludeAddPanel.Opacity = _excludeEnabled ? 1.0 : 0.55;
            ExcludeMainPanel.Opacity = _excludeEnabled ? 1.0 : 0.62;
            ExcludeSummaryText.Text = "共 " + n + " 条规则" + (_excludeEnabled ? "" : "（已关闭，不生效）");
            ExcludeGeometrySummaryText.Text = n == 0 ? "" : (folders + " 个文件夹 · " + (n - folders) + " 个文件/通配符");
            if (GeneralExcludeText != null)
            {
                if (n == 0)
                {
                    GeneralExcludeText.Text = "未设置";
                    GeneralExcludeText.ToolTip = null;
                }
                else
                {
                    GeneralExcludeText.Text = _excludeEnabled ? ("已启用 " + n + " 条规则") : ("已关闭 " + n + " 条规则");
                    List<string> args = ExcludeRule.BuildSevenZipPatterns(_excludeRules);
                    GeneralExcludeText.ToolTip = string.Join("  ", args.Select(a => "-x!" + a));
                }
            }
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

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _init = true;
            ArchivePathBox.LostFocus += ArchivePathBox_LostFocus;
            ArchivePathBox.Focus();
            ArchivePathBox.SelectAll();
            WindowActivation.Attach(this);
        }
    }
}