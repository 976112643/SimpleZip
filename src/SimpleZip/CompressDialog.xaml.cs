using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SimpleZip
{
    public partial class CompressDialog : Window
    {
        private readonly List<string> _inputs;
        private readonly ObservableCollection<ExcludeRule> _excludeRules = new ObservableCollection<ExcludeRule>();
        private List<ExcludeNode> _pickerRoots = new List<ExcludeNode>();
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
            if (AddExcludeButton != null)
            {
                AddExcludeButton.IsEnabled = _inputs.Count > 0;
                AddExcludeButton.ToolTip = _inputs.Count > 0 ? "从本次待压缩的文件和文件夹中选择排除项" : "没有可压缩的文件或文件夹";
            }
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
                UiDialogs.Show(this, "请输入压缩文件名。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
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
                UiDialogs.Show(this, "压缩文件路径无效。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                UiDialogs.Show(this, "无法创建目标文件夹：\n" + ex.Message, "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string pwd = ShowPasswordCheck.IsChecked == true ? PasswordVisibleBox.Text : PasswordBox.Password;
            string pwd2 = ShowPasswordCheck.IsChecked == true ? Password2VisibleBox.Text : Password2Box.Password;
            if (!string.IsNullOrEmpty(pwd) && pwd != pwd2)
            {
                UiDialogs.Show(this, "两次输入的密码不一致，请重新输入。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string fmt = CurrentFormat;
            if (!string.IsNullOrEmpty(pwd) && (fmt == "tar" || fmt == "tar.gz" || fmt == "xz" || fmt == "bz2"))
            {
                UiDialogs.Show(this, "TAR / TAR.GZ / XZ / BZ2 格式不支持加密。请选择 7Z 或 ZIP 格式。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if ((fmt == "tar" || fmt == "tar.gz" || fmt == "xz" || fmt == "bz2") && UpdateCombo.SelectedIndex > 0)
            {
                UpdateCombo.SelectedIndex = 0;
            }
            if (File.Exists(path))
            {
                var r = UiDialogs.Show(this, "文件已存在：\n" + path + "\n\n是否更新/覆盖该压缩文件？", "添加到压缩文件", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }
            if (_inputs.Count == 0)
            {
                UiDialogs.Show(this, "没有可压缩的文件或文件夹。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DeleteSourceCheck.IsChecked == true)
            {
                var r = UiDialogs.Show(this, "压缩完成后将删除源文件/文件夹，是否继续？", "添加到压缩文件", MessageBoxButton.YesNo, MessageBoxImage.Warning);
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

        // ================= 排除规则 =================
        private void AddManualRule_Click(object sender, RoutedEventArgs e)
        {
            string raw = ManualExcludeBox.Text;
            ExcludeRule rule = ExcludeRule.ParseInput(raw);
            if (rule == null)
            {
                UiDialogs.Show(this,
                    "请输入有效的匹配规则，例如：\n*.tmp、*.log、cache\\*、node_modules\\",
                    "添加排除规则", MessageBoxButton.OK, MessageBoxImage.Information);
                ManualExcludeBox.Focus();
                return;
            }
            bool added = AddRule(rule);
            ManualExcludeBox.Clear();
            RefreshExcludeUI();
            if (!added)
            {
                ExcludeSummaryText.Text = "规则已存在，已保留并重新启用：" + rule.ToSevenZipPattern();
            }
            ManualExcludeBox.Focus();
        }

        private void ManualExcludeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                AddManualRule_Click(sender, e);
            }
        }

        private void ExportExclude_Click(object sender, RoutedEventArgs e)
        {
            if (_excludeRules.Count == 0)
            {
                UiDialogs.Show(this, "当前没有可导出的排除规则。", "导出排除规则", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new SaveFileDialog
            {
                Title = "导出排除规则",
                FileName = "exclude-rules" + ExcludeRuleFileIO.DefaultExtension,
                Filter = "SimpleZip 排除规则 (*.szex)|*.szex|JSON 文件 (*.json)|*.json",
                DefaultExt = ExcludeRuleFileIO.DefaultExtension,
                AddExtension = true,
                OverwritePrompt = true
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                string json = ExcludeRuleFileIO.ToJson(_excludeRules, _excludeEnabled);
                File.WriteAllText(dlg.FileName, json, new UTF8Encoding(false));
                UiDialogs.Show(this,
                    string.Format("已导出 {0} 条排除规则（含启用状态与总开关）。\n文件：{1}", _excludeRules.Count, dlg.FileName),
                    "导出排除规则", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("导出排除规则失败: " + dlg.FileName, ex);
                UiDialogs.Show(this, "导出失败：" + ex.Message, "导出排除规则", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ImportExclude_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "导入排除规则",
                Filter = "SimpleZip 排除规则 (*.szex;*.json)|*.szex;*.json|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                var info = new FileInfo(dlg.FileName);
                if (info.Length > 2 * 1024 * 1024)
                    throw new InvalidDataException("文件过大（超过 2 MB），不是有效的排除规则文件。");
                string json = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                ExcludeRuleFile file = ExcludeRuleFileIO.FromJson(json);
                int added = 0, duplicate = 0, invalid = 0;
                foreach (ExcludeRuleFileItem item in file.Rules)
                {
                    ExcludeRule rule = ExcludeRuleFileIO.ToRule(item);
                    if (rule == null) { invalid++; continue; }
                    string key = rule.ToSevenZipPattern();
                    ExcludeRule existing = _excludeRules.FirstOrDefault(r =>
                        string.Equals(r.ToSevenZipPattern(), key, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        existing.IsEnabled = rule.IsEnabled;
                        duplicate++;
                    }
                    else
                    {
                        _excludeRules.Add(rule);
                        added++;
                    }
                }
                if (file.ExcludeEnabled.HasValue)
                {
                    _excludeEnabled = file.ExcludeEnabled.Value;
                    if (ExcludeEnabledToggle != null) ExcludeEnabledToggle.IsChecked = _excludeEnabled;
                }
                RefreshExcludeUI();
                string summary = string.Format("导入完成：新增 {0} 条，更新/去重 {1} 条。", added, duplicate);
                if (invalid > 0) summary += "\n已跳过 " + invalid + " 条无效规则（空规则或含非法字符）。";
                if (added == 0 && duplicate == 0)
                    summary = "文件中没有可导入的有效规则。" + (invalid > 0 ? ("\n已跳过 " + invalid + " 条无效规则。") : "");
                UiDialogs.Show(this, summary, "导入排除规则", MessageBoxButton.OK,
                    invalid > 0 && added == 0 && duplicate == 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("导入排除规则失败: " + dlg.FileName, ex);
                UiDialogs.Show(this, "导入失败：" + ex.Message, "导入排除规则", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (PageGeneral == null || PageExclude == null) return;
            bool exclude = ReferenceEquals(sender, TabExclude);
            PageGeneral.Visibility = exclude ? Visibility.Collapsed : Visibility.Visible;
            PageExclude.Visibility = exclude ? Visibility.Visible : Visibility.Collapsed;
            if (!exclude) HideExcludePicker();
            if (TabHintText != null)
                TabHintText.Text = exclude ? "排除规则仅作用于当前压缩任务" : "选择压缩格式、等级、更新方式与密码";
        }

        private void OpenExcludeTab_Click(object sender, RoutedEventArgs e)
        {
            if (TabExclude != null) TabExclude.IsChecked = true;
        }

        private void ExcludeEnabledToggle_Click(object sender, RoutedEventArgs e)
        {
            _excludeEnabled = ExcludeEnabledToggle.IsChecked == true;
            RefreshExcludeUI();
        }

        private void OpenExcludePicker_Click(object sender, RoutedEventArgs e)
        {
            if (_inputs.Count == 0)
            {
                UiDialogs.Show(this, "没有可压缩的文件或文件夹，无法选择排除项。", "添加到压缩文件", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (TabExclude != null) TabExclude.IsChecked = true;
            _pickerRoots = ExcludeTree.BuildRoots(_inputs);
            ExcludeTreeView.ItemsSource = _pickerRoots;
            ExcludeTreeEmptyHint.Visibility = _pickerRoots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ExcludePickerOverlay.Visibility = Visibility.Visible;
            if (_pickerRoots.Count == 1 && _pickerRoots[0].IsDirectory)
                _pickerRoots[0].IsExpanded = true;
            UpdatePickerSummary();
        }

        private void ExcludeNodeCheck_Click(object sender, RoutedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(UpdatePickerSummary), DispatcherPriority.Background);
        }

        private void UpdatePickerSummary()
        {
            if (PickerSummaryText == null) return;
            List<ExcludeRule> selected = ExcludeTree.CollectSelectedRules(_pickerRoots);
            if (selected.Count == 0)
                PickerSummaryText.Text = "尚未选择排除项";
            else
                PickerSummaryText.Text = "将添加 " + selected.Count + " 条排除规则（勾选父级整项排除，展开后可选择下级）";
            if (ConfirmExcludePickerButton != null) ConfirmExcludePickerButton.IsEnabled = selected.Count > 0;
        }

        private void ConfirmExcludePicker_Click(object sender, RoutedEventArgs e)
        {
            List<ExcludeRule> selected = ExcludeTree.CollectSelectedRules(_pickerRoots);
            foreach (ExcludeRule rule in selected) AddRule(rule);
            HideExcludePicker();
            RefreshExcludeUI();
        }

        private void CancelExcludePicker_Click(object sender, RoutedEventArgs e)
        {
            HideExcludePicker();
        }

        private void HideExcludePicker()
        {
            if (ExcludePickerOverlay != null) ExcludePickerOverlay.Visibility = Visibility.Collapsed;
            if (ExcludeTreeView != null) ExcludeTreeView.ItemsSource = null;
            _pickerRoots = new List<ExcludeNode>();
        }

        private bool AddRule(ExcludeRule rule)
        {
            if (rule == null || string.IsNullOrEmpty(rule.Pattern)) return false;
            string key = rule.ToSevenZipPattern();
            ExcludeRule existing = _excludeRules.FirstOrDefault(r => string.Equals(r.ToSevenZipPattern(), key, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (!existing.IsEnabled) existing.IsEnabled = true;
                return false;
            }
            _excludeRules.Add(rule);
            return true;
        }

        private void RuleEnabledToggle_Click(object sender, RoutedEventArgs e)
        {
            // 等待 ToggleButton 的双向绑定写回 IsEnabled 后再刷新汇总
            Dispatcher.BeginInvoke(new Action(RefreshExcludeUI), DispatcherPriority.Background);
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

        private void RefreshExcludeUI()
        {
            if (ExcludeList == null) return;
            int n = _excludeRules.Count;
            int enabled = _excludeRules.Count(r => r.IsEnabled);
            int folders = _excludeRules.Count(r => r.Kind == ExcludeRuleKind.Folder);
            int files = _excludeRules.Count(r => r.Kind == ExcludeRuleKind.File);
            int wildcards = _excludeRules.Count(r => r.Kind == ExcludeRuleKind.Wildcard);
            ExcludeTabCountText.Text = n.ToString();
            ExcludeCountText.Text = n == 0 ? "0 条规则" : (n + " 条规则" + (enabled < n ? " · " + enabled + " 条启用" : ""));
            ExcludeEmptyHint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
            ExcludeStatusChipText.Text = _excludeEnabled ? "已启用" : "已关闭";
            ExcludeAddPanel.IsEnabled = _excludeEnabled;
            ExcludeAddPanel.Opacity = _excludeEnabled ? 1.0 : 0.55;
            ExcludeMainPanel.Opacity = _excludeEnabled ? 1.0 : 0.62;
            ExcludeSummaryText.Text = "共 " + n + " 条规则" + (_excludeEnabled ? "" : "（已关闭，不生效）");
            ExcludeGeometrySummaryText.Text = n == 0 ? "" :
                (folders + " 个文件夹 · " + files + " 个文件" + (wildcards > 0 ? " · " + wildcards + " 条通配规则" : ""));
            if (AddExcludeButton != null)
                AddExcludeButton.IsEnabled = _excludeEnabled && _inputs.Count > 0;

            List<string> args = _excludeEnabled ? ExcludeRule.BuildSevenZipPatterns(_excludeRules) : new List<string>();
            if (ExcludePreviewText != null)
            {
                if (n == 0)
                    ExcludePreviewText.Text = "暂未设置排除项";
                else if (!_excludeEnabled)
                    ExcludePreviewText.Text = "排除功能已关闭，当前规则不会传给 7-Zip。";
                else if (args.Count == 0)
                    ExcludePreviewText.Text = "所有规则均已禁用，不会传给 7-Zip。";
                else
                    ExcludePreviewText.Text = "将向 7-Zip 传递 " + args.Count + " 条排除规则：";
            }
            if (ExcludeArgsText != null)
            {
                if (args.Count == 0)
                    ExcludeArgsText.Text = "";
                else
                {
                    string preview = string.Join("\n", args.Take(4).Select(a => "-x!" + a));
                    if (args.Count > 4) preview += "\n…";
                    ExcludeArgsText.Text = preview;
                }
            }

            if (GeneralExcludeText != null)
            {
                if (n == 0)
                {
                    GeneralExcludeText.Text = "未设置";
                    GeneralExcludeText.ToolTip = null;
                }
                else
                {
                    GeneralExcludeText.Text = !_excludeEnabled
                        ? ("已关闭 " + n + " 条规则")
                        : (enabled == 0 ? ("已禁用 " + n + " 条规则") : ("已启用 " + enabled + " 条规则"));
                    GeneralExcludeText.ToolTip = args.Count > 0 ? string.Join("  ", args.Select(a => "-x!" + a)) : null;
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