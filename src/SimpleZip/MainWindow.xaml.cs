using Microsoft.Win32;
using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SimpleZip
{
    public class FileRow
    {
        public string Name { get; set; }
        public string SizeText { get; set; }
        public string PackedText { get; set; }
        public string TypeText { get; set; }
        public string DateText { get; set; }
        public ImageSource Icon { get; set; }
        public string FullPath { get; set; }
        public bool IsParent { get; set; }
        public bool IsDirectory { get; set; }
        public bool IsArchive { get; set; }
        public long Size { get; set; }
        public DateTime? Modified { get; set; }
        public ArchiveEntry Entry { get; set; }
    }

    public class BrowserLocation
    {
        public string Folder { get; set; }
        public string Archive { get; set; }
        public string Inner { get; set; }
        public bool IsArchive { get { return !string.IsNullOrEmpty(Archive); } }
    }

    public partial class MainWindow : Window
    {
        private readonly List<BrowserLocation> _history = new List<BrowserLocation>();
        private int _historyIndex = -1;
        private BrowserLocation _loc = new BrowserLocation { Folder = "" };
        private ArchiveListing _listing;
        private List<FileRow> _rows = new List<FileRow>();
        private bool _suppressAddress;
        private int _loadVersion;
        private string _pendingSelectPath;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public MainWindow(string initialTarget = null)
        {
            InitializeComponent();
            _initialTarget = initialTarget;
            SourceInitialized += (s, e) => ApplyWindowChrome();
        }

        private readonly string _initialTarget;

        private void ApplyWindowChrome()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                // Win11：圆角；Win10 自动忽略
                var os = Environment.OSVersion.Version;
                if (os.Major >= 10 && os.Build >= 22000)
                {
                    int corner = 2; // DWMWCP_ROUND
                    DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
                }
                int dark = ThemeManager.IsDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            }
            catch { }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateMenuChecks();
            UpdateMaximizeIcon();
            // 先让窗口完成首帧绘制，再异步读取目录与图标，避免冷启动阻塞在磁盘/Shell 调用上
            Dispatcher.BeginInvoke(new Action(LoadInitialLocation), DispatcherPriority.Background);
        }

        private void LoadInitialLocation()
        {
            string start = _initialTarget;
            if (string.IsNullOrEmpty(start))
            {
                start = Settings.LastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            NavigateInitial(start);
        }

        private void NavigateInitial(string start)
        {
            try
            {
                if (File.Exists(start))
                {
                    if (ArchiveTypes.IsArchive(start)) OpenArchive(start, "", true);
                    else
                    {
                        string dir = Path.GetDirectoryName(start);
                        NavigateFolder(dir, true);
                        SelectRowByPath(start);
                    }
                    return;
                }
                if (Directory.Exists(start)) { NavigateFolder(start, true); return; }
                if (ArchiveTypes.IsArchive(start)) { OpenArchive(start, "", true); return; }
            }
            catch { }
            NavigateFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), true);
        }

        // ================= 导航 =================
        private void NavigateFolder(string folder, bool record)
        {
            if (string.IsNullOrEmpty(folder)) return;
            folder = Path.GetFullPath(folder);
            if (!Directory.Exists(folder))
            {
                MessageBox.Show(this, "找不到文件夹：\n" + folder, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _loc = new BrowserLocation { Folder = folder };
            _listing = null;
            _pendingSelectPath = null;
            if (record) PushHistory(_loc);
            try { Settings.LastFolder = folder; } catch { }
            RefreshList();
        }

        private void OpenArchive(string archivePath, string inner, bool record)
        {
            if (string.IsNullOrEmpty(archivePath)) return;
            ArchiveListing listing;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                listing = SevenZip.ListArchive(archivePath);
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, "无法打开压缩包：\n" + archivePath + "\n\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally { Mouse.OverrideCursor = null; }
            if (string.IsNullOrEmpty(listing.Format) && listing.Entries.Count == 0)
            {
                MessageBox.Show(this, "无法打开压缩包或格式不受支持：\n" + archivePath, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _listing = listing;
            _loc = new BrowserLocation { Archive = Path.GetFullPath(archivePath), Inner = (inner ?? "").Trim('/') };
            _pendingSelectPath = null;
            if (record) PushHistory(_loc);
            RefreshList();
        }

        private void PushHistory(BrowserLocation loc)
        {
            if (_historyIndex >= 0 && _historyIndex < _history.Count - 1)
                _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            _history.Add(CloneLoc(loc));
            _historyIndex = _history.Count - 1;
        }

        private static BrowserLocation CloneLoc(BrowserLocation l)
        {
            return new BrowserLocation { Folder = l.Folder, Archive = l.Archive, Inner = l.Inner };
        }

        private void NavigateTo(BrowserLocation loc)
        {
            if (loc.IsArchive) OpenArchive(loc.Archive, loc.Inner, false);
            else NavigateFolder(loc.Folder, false);
        }

        private bool GoBack()
        {
            if (_historyIndex <= 0) return false;
            _historyIndex--;
            NavigateTo(_history[_historyIndex]);
            return true;
        }

        private bool GoForward()
        {
            if (_historyIndex < 0 || _historyIndex >= _history.Count - 1) return false;
            _historyIndex++;
            NavigateTo(_history[_historyIndex]);
            return true;
        }

        private bool GoUp()
        {
            if (_loc.IsArchive)
            {
                if (!string.IsNullOrEmpty(_loc.Inner))
                {
                    string inner = _loc.Inner;
                    int slash = inner.LastIndexOf('/');
                    inner = slash >= 0 ? inner.Substring(0, slash) : "";
                    OpenArchive(_loc.Archive, inner, true);
                    return true;
                }
                string dir = Path.GetDirectoryName(_loc.Archive);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) { NavigateFolder(dir, true); return true; }
                return false;
            }
            string parent = Path.GetDirectoryName(_loc.Folder.TrimEnd('\\'));
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return false;
            NavigateFolder(parent, true);
            return true;
        }

        // ================= 列表刷新 =================
        private void RefreshList()
        {
            var loc = CloneLoc(_loc);
            int version = ++_loadVersion;
            _rows = new List<FileRow>();
            _suppressAddress = true;
            FileListView.ItemsSource = null;
            _suppressAddress = false;
            ApplyLocationToUi();

            if (loc.IsArchive)
            {
                if (_listing == null) { UpdateStatus(); UpdateCommandStates(); return; }
                var rows = BuildArchiveRows(loc);
                if (version == _loadVersion) ApplyRows(rows, null);
                return;
            }

            StatusLeftText.Text = "正在加载...";
            StatusRightText.Text = "";
            StatusSelectedText.Text = "";
            EmptyHint.Visibility = Visibility.Collapsed;
            UpdateCommandStates();

            string folder = loc.Folder;
            Task.Run(() =>
            {
                string error;
                var rows = BuildFolderRows(folder, out error);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != _loadVersion) return;
                    if (_loc.IsArchive || !string.Equals(_loc.Folder, folder, StringComparison.OrdinalIgnoreCase)) return;
                    ApplyRows(rows, error);
                }));
            });
        }

        private List<FileRow> BuildArchiveRows(BrowserLocation loc)
        {
            var rows = new List<FileRow>();
            if (!string.IsNullOrEmpty(loc.Inner))
            {
                rows.Add(new FileRow { Name = "..", IsParent = true, IsDirectory = true, TypeText = "文件夹", Icon = ShellIcons.FolderIcon });
            }
            var children = _listing.GetChildren(loc.Inner);
            foreach (var e in children.OrderByDescending(x => x.IsDirectory).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                bool isArchiveChild = !e.IsDirectory && ArchiveTypes.IsArchive(e.Name);
                rows.Add(new FileRow
                {
                    Name = e.Name,
                    FullPath = e.FullPath,
                    IsDirectory = e.IsDirectory,
                    IsArchive = isArchiveChild,
                    Size = e.Size,
                    Modified = e.Modified,
                    SizeText = e.IsDirectory ? "" : ProgressWindow.FormatBytes(e.Size),
                    PackedText = e.IsDirectory ? "" : ProgressWindow.FormatBytes(e.PackedSize),
                    TypeText = e.IsDirectory ? "文件夹" : (isArchiveChild ? ArchiveTypes.DisplayName(Path.GetExtension(e.Name)) : ShellIcons.TypeName(e.Name, false, Path.GetExtension(e.Name))),
                    DateText = e.Modified.HasValue ? e.Modified.Value.ToString("yyyy/MM/dd HH:mm") : "",
                    Icon = e.IsDirectory ? ShellIcons.FolderIcon : (isArchiveChild ? ShellIcons.ArchiveIcon : ShellIcons.ForFile(e.Name, false, Path.GetExtension(e.Name))),
                    Entry = e
                });
            }
            return rows;
        }

        private static List<FileRow> BuildFolderRows(string folder, out string error)
        {
            error = null;
            var rows = new List<FileRow>();
            try
            {
                string parent = Path.GetDirectoryName(folder.TrimEnd('\\'));
                if (!string.IsNullOrEmpty(parent))
                    rows.Add(new FileRow { Name = "..", IsParent = true, IsDirectory = true, TypeText = "文件夹", Icon = ShellIcons.FolderIcon });

                var entries = new List<string>();
                try { entries.AddRange(Directory.EnumerateFileSystemEntries(folder)); }
                catch (UnauthorizedAccessException) { error = "没有权限访问该文件夹。"; }
                catch (Exception ex) { error = "读取目录失败：\n" + ex.Message; }

                foreach (string path in entries)
                {
                    try
                    {
                        bool isDir = Directory.Exists(path);
                        string name = Path.GetFileName(path);
                        DateTime mod;
                        long size = 0;
                        if (isDir)
                        {
                            mod = Directory.GetLastWriteTime(path);
                        }
                        else
                        {
                            var fi = new FileInfo(path);
                            size = fi.Length;
                            mod = fi.LastWriteTime;
                        }
                        bool isArc = !isDir && ArchiveTypes.IsArchive(path);
                        string typeText;
                        if (isDir) typeText = "文件夹";
                        else if (isArc) typeText = ArchiveTypes.DisplayName(Path.GetExtension(path));
                        else typeText = ShellIcons.TypeName(path, false);
                        rows.Add(new FileRow
                        {
                            Name = name,
                            FullPath = path,
                            IsDirectory = isDir,
                            IsArchive = isArc,
                            Size = size,
                            Modified = mod,
                            SizeText = isDir ? "" : ProgressWindow.FormatBytes(size),
                            PackedText = "",
                            TypeText = typeText,
                            DateText = mod.ToString("yyyy/MM/dd HH:mm"),
                            Icon = isDir ? ShellIcons.FolderIcon : (isArc ? ShellIcons.ArchiveIcon : ShellIcons.ForFile(path, false))
                        });
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                if (string.IsNullOrEmpty(error)) error = "读取目录失败：\n" + ex.Message;
            }
            // 文件夹在前，其余按名称排序；.. 始终置顶
            return rows.Where(r => r.IsParent)
                .Concat(rows.Where(r => !r.IsParent && r.IsDirectory).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
                .Concat(rows.Where(r => !r.IsParent && !r.IsDirectory).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
                .ToList();
        }

        private void ApplyRows(List<FileRow> rows, string error)
        {
            _rows = rows ?? new List<FileRow>();
            if (!string.IsNullOrEmpty(error))
                MessageBox.Show(this, error, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
            _suppressAddress = true;
            FileListView.ItemsSource = null;
            FileListView.ItemsSource = _rows;
            _suppressAddress = false;
            ApplyLocationToUi();
            UpdateStatus();
            UpdateCommandStates();
            string pending = _pendingSelectPath;
            if (!string.IsNullOrEmpty(pending))
            {
                _pendingSelectPath = null;
                SelectRowByPath(pending);
            }
        }

        private void ApplyLocationToUi()
        {
            _suppressAddress = true;
            if (_loc.IsArchive)
            {
                string arcName = Path.GetFileName(_loc.Archive);
                string crumb = arcName;
                if (!string.IsNullOrEmpty(_loc.Inner))
                    crumb += "  >  " + string.Join("  >  ", _loc.Inner.Split('/'));
                AddressBox.Text = crumb;
                AddressBox.IsReadOnly = true;
                AddressIcon.Source = ShellIcons.ArchiveIcon;
                TitleText.Text = "简单压缩 - " + _loc.Archive + (string.IsNullOrEmpty(_loc.Inner) ? "" : "\\" + _loc.Inner.Replace('/', '\\'));
            }
            else
            {
                AddressBox.Text = _loc.Folder;
                AddressBox.IsReadOnly = false;
                AddressIcon.Source = ShellIcons.FolderIcon;
                TitleText.Text = "简单压缩 - " + _loc.Folder;
            }
            _suppressAddress = false;
            BackButton.IsEnabled = _historyIndex > 0;
            ForwardButton.IsEnabled = _historyIndex >= 0 && _historyIndex < _history.Count - 1;
            UpButton.IsEnabled = _loc.IsArchive ? true : !string.IsNullOrEmpty(Path.GetDirectoryName(_loc.Folder.TrimEnd('\\')));
        }

        private List<FileRow> SelectedRows()
        {
            return FileListView.SelectedItems.Cast<FileRow>().Where(r => !r.IsParent).ToList();
        }

        private void UpdateStatus()
        {
            var selected = SelectedRows();
            int count = _rows.Count(r => !r.IsParent);
            if (_loc.IsArchive && _listing != null)
            {
                StatusLeftText.Text = string.Format("压缩包: {0} · {1} 个文件，{2} 个文件夹", Path.GetFileName(_loc.Archive), _listing.FileCount, _listing.FolderCount);
                string free = "";
                try
                {
                    string root = Path.GetPathRoot(_loc.Archive);
                    if (!string.IsNullOrEmpty(root)) free = " · 可用空间 " + ProgressWindow.FormatBytes(new DriveInfo(root).AvailableFreeSpace);
                }
                catch { }
                StatusRightText.Text = "压缩包 " + ProgressWindow.FormatBytes(_listing.PhysicalSize) + free;
            }
            else
            {
                StatusLeftText.Text = count + " 个对象";
                string free = "";
                try
                {
                    string root = Path.GetPathRoot(_loc.Folder);
                    if (!string.IsNullOrEmpty(root)) free = "可用空间 " + ProgressWindow.FormatBytes(new DriveInfo(root).AvailableFreeSpace);
                }
                catch { }
                StatusRightText.Text = free;
            }
            if (selected.Count > 0)
            {
                long size = selected.Where(r => !r.IsDirectory).Sum(r => r.Size);
                StatusSelectedText.Text = string.Format("已选择 {0} 个对象 ({1})", selected.Count, ProgressWindow.FormatBytes(size));
            }
            else StatusSelectedText.Text = "未选择对象";

            EmptyHint.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateCommandStates()
        {
            bool inArchive = _loc.IsArchive;
            var selected = SelectedRows();
            AddButton.IsEnabled = !inArchive;
            CopyButton.IsEnabled = !inArchive && selected.Count > 0;
            MoveButton.IsEnabled = !inArchive && selected.Count > 0;
            DeleteButton.IsEnabled = !inArchive && selected.Count > 0;
            bool archiveContext = inArchive || selected.Any(r => r.IsArchive);
            ExtractButton.IsEnabled = archiveContext;
            TestButton.IsEnabled = archiveContext;
            InfoButton.IsEnabled = true;
        }

        private void FileListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateStatus();
            UpdateCommandStates();
        }

        private void SelectRowByPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var row = _rows.FirstOrDefault(r => !r.IsParent && string.Equals(r.FullPath, path, StringComparison.OrdinalIgnoreCase));
            if (row != null)
            {
                _pendingSelectPath = null;
                FileListView.SelectedItem = row;
                FileListView.ScrollIntoView(row);
            }
            else
            {
                // 目录仍在后台加载时暂存，加载完成后再选中
                _pendingSelectPath = path;
            }
        }

        private void SelectRowByName(string name)
        {
            var row = _rows.FirstOrDefault(r => !r.IsParent && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            if (row != null)
            {
                FileListView.SelectedItem = row;
                FileListView.ScrollIntoView(row);
            }
        }

        // ================= 列表交互 =================
        private void FileListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var row = FileListView.SelectedItem as FileRow;
            if (row == null) return;
            OpenRow(row);
        }

        private void OpenRow(FileRow row)
        {
            if (row.IsParent) { GoUp(); return; }
            if (_loc.IsArchive)
            {
                if (row.IsDirectory) OpenArchive(_loc.Archive, row.FullPath, true);
                else OpenArchiveEntry(row);
                return;
            }
            if (row.IsDirectory) { NavigateFolder(row.FullPath, true); return; }
            if (row.IsArchive) { OpenArchive(row.FullPath, "", true); return; }
            try
            {
                Process.Start(new ProcessStartInfo(row.FullPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开文件：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OpenArchiveEntry(FileRow row)
        {
            if (row.Entry == null) return;
            try
            {
                // 单文件浏览缓存：放到用户临时目录，仅用于外部程序打开
                string cacheDir = Path.Combine(Path.GetTempPath(), "SimpleZip", "Open");
                Directory.CreateDirectory(cacheDir);
                string ext = Path.GetExtension(row.Entry.Name);
                string outName = Guid.NewGuid().ToString("N").Substring(0, 8) + "_" + row.Entry.Name;
                string tmpDir = Path.Combine(cacheDir, Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(tmpDir);
                var args = new List<string> { "-sccUTF-8", "e", "-y", "-o" + tmpDir, "--", _loc.Archive, row.Entry.FullPath };
                Mouse.OverrideCursor = Cursors.Wait;
                string output = SevenZip.RunCapture(args, 120000);
                Mouse.OverrideCursor = null;
                string extracted = Path.Combine(tmpDir, row.Entry.Name);
                if (!File.Exists(extracted))
                {
                    // 有时 7z 输出的是经过重命名的文件，取第一个
                    var f = Directory.EnumerateFiles(tmpDir, "*", SearchOption.AllDirectories).FirstOrDefault();
                    if (f != null) extracted = f;
                }
                if (!File.Exists(extracted))
                {
                    MessageBox.Show(this, "无法打开压缩包内文件：\n" + output.Trim(), "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                Process.Start(new ProcessStartInfo(extracted) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, "无法打开压缩包内文件：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void FileListView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                var row = FileListView.SelectedItem as FileRow;
                if (row != null) OpenRow(row);
                e.Handled = true;
            }
            else if (e.Key == Key.Back)
            {
                GoUp();
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                DeleteSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.F5)
            {
                RefreshList();
                e.Handled = true;
            }
        }

        // ================= 工具栏 =================
        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            if (_loc.IsArchive) return;
            var selected = SelectedRows();
            List<string> inputs;
            if (selected.Count > 0) inputs = selected.Select(r => r.FullPath).ToList();
            else inputs = _rows.Where(r => !r.IsParent).Select(r => r.FullPath).ToList();
            if (inputs.Count == 0)
            {
                MessageBox.Show(this, "当前文件夹为空，没有可压缩的内容。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new CompressDialog(inputs, null, null) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.ResultOptions != null)
            {
                var res = JobRunner.RunCompress(this, dlg.ResultOptions);
                string created = dlg.ResultOptions.ArchivePath;
                string dir = Path.GetDirectoryName(created);
                if (res != null && res.Success && !string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    if (!string.Equals(dir.TrimEnd('\\'), _loc.Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        NavigateFolder(dir, true);
                    else RefreshList();
                    SelectRowByPath(created);
                    Logger.Info("主窗口压缩完成选中: archive=[" + created + "]");
                }
                else if (res != null && res.Success) RefreshList();
            }
        }

        private List<string> ArchiveTargets()
        {
            if (_loc.IsArchive) return new List<string> { _loc.Archive };
            var selected = SelectedRows().Where(r => r.IsArchive && File.Exists(r.FullPath)).Select(r => r.FullPath).ToList();
            return selected;
        }

        private void ExtractButton_Click(object sender, RoutedEventArgs e)
        {
            var targets = ArchiveTargets();
            if (targets.Count == 0)
            {
                MessageBox.Show(this, "请先选择一个压缩包。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new ExtractDialog(targets) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.ResultOptions != null)
            {
                var opt = dlg.ResultOptions;
                var res = JobRunner.RunExtract(this, opt);
                if (res != null && res.Success)
                {
                    try { SelectAfterExtractInMain(opt); }
                    catch (Exception ex) { Logger.Error("主窗口解压完成后定位目标失败", ex); }
                }
                else if (!_loc.IsArchive) RefreshList();
            }
        }

        /// <summary>主窗口内解压完成后刷新列表并选中目标：目标目录/新生成的单个根文件夹或首个新增条目。</summary>
        private void SelectAfterExtractInMain(ExtractOptions opt)
        {
            string target = opt == null ? null : opt.OutputFolder;
            if (string.IsNullOrEmpty(target))
            {
                if (!_loc.IsArchive) RefreshList();
                return;
            }
            string fullTarget;
            try { fullTarget = Path.GetFullPath(target).TrimEnd('\\'); }
            catch { fullTarget = target.TrimEnd('\\'); }
            if (!Directory.Exists(fullTarget))
            {
                if (!_loc.IsArchive) RefreshList();
                return;
            }
            if (!_loc.IsArchive)
            {
                string current = (_loc.Folder ?? "").TrimEnd('\\');
                if (string.Equals(current, fullTarget, StringComparison.OrdinalIgnoreCase))
                {
                    // 解压到当前文件夹：刷新后选中单一根文件夹/文件，或首个新增根条目
                    RefreshList();
                    string sel = ShellCli.ResolveExtractSelection(opt.Archives, fullTarget, true);
                    if (!string.IsNullOrEmpty(sel) && !string.Equals(sel.TrimEnd('\\'), fullTarget, StringComparison.OrdinalIgnoreCase))
                        SelectRowByPath(sel);
                    Logger.Info("主窗口解压完成选中: current=[" + fullTarget + "] selection=[" + (sel ?? "") + "]");
                    return;
                }
                string parent = null;
                try { parent = Path.GetDirectoryName(fullTarget); } catch { }
                if (!string.IsNullOrEmpty(parent) && string.Equals(parent.TrimEnd('\\'), current, StringComparison.OrdinalIgnoreCase))
                {
                    // 解压到当前目录下的专用目标文件夹：选中该文件夹
                    RefreshList();
                    SelectRowByPath(fullTarget);
                    Logger.Info("主窗口解压完成选中: targetFolder=[" + fullTarget + "]");
                    return;
                }
            }
            // 目标目录在其他位置（或当前正在浏览压缩包内部）：切换到目标目录并选中其中目标
            NavigateFolder(fullTarget, true);
            string innerSel = ShellCli.ResolveExtractSelection(opt.Archives, fullTarget, true);
            if (!string.IsNullOrEmpty(innerSel) && !string.Equals(innerSel.TrimEnd('\\'), fullTarget, StringComparison.OrdinalIgnoreCase))
                SelectRowByPath(innerSel);
            Logger.Info("主窗口解压完成定位: folder=[" + fullTarget + "] selection=[" + (innerSel ?? "") + "]");
        }

        private void TestButton_Click(object sender, RoutedEventArgs e)
        {
            var targets = ArchiveTargets();
            if (targets.Count == 0)
            {
                MessageBox.Show(this, "请先选择一个压缩包。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            JobRunner.RunTest(this, targets);
        }

        private void CopyButton_Click(object sender, RoutedEventArgs e) { CopyOrMoveSelected(false); }
        private void MoveButton_Click(object sender, RoutedEventArgs e) { CopyOrMoveSelected(true); }

        private void CopyOrMoveSelected(bool move)
        {
            if (_loc.IsArchive) return;
            var selected = SelectedRows();
            if (selected.Count == 0) return;
            string dest = PickFolder(move ? "选择移动目标文件夹" : "选择复制目标文件夹", _loc.Folder);
            if (string.IsNullOrEmpty(dest)) return;
            dest = Path.GetFullPath(dest);
            if (string.Equals(dest.TrimEnd('\\'), _loc.Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "目标文件夹与当前文件夹相同。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            int errors = 0;
            string lastError = null;
            try { Mouse.OverrideCursor = Cursors.Wait; } catch { }
            foreach (var row in selected)
            {
                try
                {
                    string target = Path.Combine(dest, row.Name);
                    if (row.IsDirectory)
                    {
                        if (Directory.Exists(target))
                        {
                            var r = MessageBox.Show(this, "目标位置已存在文件夹：" + row.Name + "\n是否合并/覆盖？", "简单压缩", MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (r != MessageBoxResult.Yes) continue;
                        }
                        CopyDirectory(row.FullPath, target);
                        if (move) Directory.Delete(row.FullPath, true);
                    }
                    else
                    {
                        if (File.Exists(target))
                        {
                            var r = MessageBox.Show(this, "目标位置已存在文件：" + row.Name + "\n是否覆盖？", "简单压缩", MessageBoxButton.YesNo, MessageBoxImage.Question);
                            if (r != MessageBoxResult.Yes) continue;
                        }
                        File.Copy(row.FullPath, target, true);
                        if (move) File.Delete(row.FullPath);
                    }
                }
                catch (Exception ex) { errors++; lastError = ex.Message; }
            }
            Mouse.OverrideCursor = null;
            RefreshList();
            if (errors > 0) MessageBox.Show(this, "部分项目处理失败（" + errors + " 项）：\n" + lastError, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private static void CopyDirectory(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            }
            foreach (string dir in Directory.GetDirectories(source))
            {
                CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
            }
        }

        private string PickFolder(string description, string initial)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = description;
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial)) dlg.SelectedPath = initial;
                return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
            }
        }

        private void DeleteButton_Click(object sender, RoutedEventArgs e) { DeleteSelected(); }

        private void DeleteSelected()
        {
            if (_loc.IsArchive)
            {
                MessageBox.Show(this, "压缩包内部暂不支持直接删除条目，请先解压后重新压缩。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var selected = SelectedRows();
            if (selected.Count == 0) return;
            var r = MessageBox.Show(this, string.Format("确定要删除选中的 {0} 项吗？\n此操作无法撤销。", selected.Count), "删除", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
            int errors = 0;
            string lastError = null;
            foreach (var row in selected)
            {
                try
                {
                    if (row.IsDirectory) Directory.Delete(row.FullPath, true);
                    else File.Delete(row.FullPath);
                }
                catch (Exception ex) { errors++; lastError = ex.Message; }
            }
            RefreshList();
            if (errors > 0) MessageBox.Show(this, "部分项目删除失败（" + errors + " 项）：\n" + lastError, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void InfoButton_Click(object sender, RoutedEventArgs e)
        {
            if (_loc.IsArchive && _listing != null)
            {
                var sb = new StringBuilder();
                sb.AppendLine("压缩包：" + _loc.Archive);
                sb.AppendLine("格式：" + (_listing.Format ?? "未知"));
                if (!string.IsNullOrEmpty(_listing.Method)) sb.AppendLine("压缩方法：" + _listing.Method);
                sb.AppendLine("文件数：" + _listing.FileCount + "  文件夹数：" + _listing.FolderCount);
                sb.AppendLine("解压后大小：" + ProgressWindow.FormatBytes(_listing.TotalSize));
                sb.AppendLine("压缩后大小：" + ProgressWindow.FormatBytes(_listing.PhysicalSize));
                sb.AppendLine("加密：" + (_listing.Encrypted ? "是" : "否"));
                if (File.Exists(_loc.Archive)) sb.AppendLine("修改日期：" + File.GetLastWriteTime(_loc.Archive).ToString("yyyy/MM/dd HH:mm"));
                MessageBox.Show(this, sb.ToString().TrimEnd(), "压缩包信息", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                int count = _rows.Count(r => !r.IsParent);
                long size = _rows.Where(r => !r.IsParent && !r.IsDirectory).Sum(r => r.Size);
                string free = "";
                try { free = ProgressWindow.FormatBytes(new DriveInfo(Path.GetPathRoot(_loc.Folder)).AvailableFreeSpace); } catch { }
                string info = "文件夹：" + _loc.Folder + "\n对象数量：" + count + "\n文件总大小：" + ProgressWindow.FormatBytes(size) + "\n可用空间：" + free;
                MessageBox.Show(this, info, "文件夹信息", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        // ================= 导航栏事件 =================
        private void BackButton_Click(object sender, RoutedEventArgs e) { GoBack(); }
        private void ForwardButton_Click(object sender, RoutedEventArgs e) { GoForward(); }
        private void UpButton_Click(object sender, RoutedEventArgs e) { GoUp(); }

        private void AddressBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !_loc.IsArchive)
            {
                string input = AddressBox.Text.Trim().Trim('"');
                if (string.IsNullOrEmpty(input)) return;
                input = Environment.ExpandEnvironmentVariables(input);
                try
                {
                    if (File.Exists(input) && ArchiveTypes.IsArchive(input)) { OpenArchive(input, "", true); return; }
                    if (Directory.Exists(input)) { NavigateFolder(input, true); return; }
                    MessageBox.Show(this, "找不到路径：\n" + input, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                    AddressBox.Text = _loc.Folder;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "路径无效：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else if (e.Key == Key.Escape && !_loc.IsArchive)
            {
                AddressBox.Text = _loc.Folder;
                FileListView.Focus();
            }
        }

        private void AddressBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!_suppressAddress && !_loc.IsArchive) AddressBox.Text = _loc.Folder;
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e) { RefreshList(); }

        // ================= 菜单 =================
        private void MenuOpenArchive_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "打开压缩包",
                Filter = "所有压缩包 (*.7z;*.zip;*.rar;*.tar;*.gz;*.tgz;*.bz2;*.tbz;*.xz;*.txz;*.cab;*.iso;*.wim)|*.7z;*.zip;*.rar;*.tar;*.gz;*.tgz;*.bz2;*.tbz;*.tbz2;*.xz;*.txz;*.cab;*.iso;*.wim;*.lzh;*.arj;*.cpio;*.deb;*.rpm;*.vhd;*.vhdx;*.dmg;*.msi;*.001|所有文件 (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true) OpenArchive(dlg.FileName, "", true);
        }

        private void MenuOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            string dir = PickFolder("选择文件夹", _loc.IsArchive ? Path.GetDirectoryName(_loc.Archive) : _loc.Folder);
            if (!string.IsNullOrEmpty(dir)) NavigateFolder(dir, true);
        }

        private void MenuExit_Click(object sender, RoutedEventArgs e) { Close(); }
        private void MenuSelectAll_Click(object sender, RoutedEventArgs e) { FileListView.SelectAll(); }
        private void MenuGoDesktop_Click(object sender, RoutedEventArgs e) { NavigateFolder(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), true); }
        private void MenuGoDocuments_Click(object sender, RoutedEventArgs e) { NavigateFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), true); }
        private void MenuGoDownloads_Click(object sender, RoutedEventArgs e)
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(p)) NavigateFolder(p, true);
        }
        private void MenuGoComputer_Click(object sender, RoutedEventArgs e) { NavigateFolder(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", true); }

        private void MenuRepairAssoc_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int n;
                if (!AssocManager.IsAdministrator)
                {
                    var r = MessageBox.Show(this, "修复压缩包关联与右键菜单需要管理员权限，是否立即请求提升权限？", "简单压缩", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (r != MessageBoxResult.Yes) return;
                    if (!AssocManager.TryRunElevated("--register-assoc --no-restart", out int code, out string err))
                    {
                        MessageBox.Show(this, "无法获得管理员权限：" + err + "\n\n请右键单击 SimpleZip.exe 选择“以管理员身份运行”，或重新运行安装器勾选“修复关联与右键菜单”。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (code != 0)
                    {
                        MessageBox.Show(this, "修复失败（退出码 " + code + "）。请关闭正在占用 7-zip.dll 的资源管理器窗口或压缩软件后重试，或重新运行安装器。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    AssocManager.RestartExplorer();
                    n = AssocManager.CountAssociations();
                }
                else
                {
                    n = AssocManager.RegisterAll();
                    AssocManager.RestartExplorer();
                }
                MessageBox.Show(this, string.Format("已修复文件关联与资源管理器右键菜单。\n当前已生效压缩包关联：{0}/24。", n), "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "修复失败：" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MenuRemoveAssoc_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show(this, "确定要移除压缩包文件关联与资源管理器右键菜单吗？\n用户偏好设置会保留。", "简单压缩", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r != MessageBoxResult.Yes) return;
            try
            {
                if (!AssocManager.IsAdministrator)
                {
                    if (!AssocManager.TryRunElevated("--unregister-assoc", out int code, out string err))
                    {
                        MessageBox.Show(this, "无法获得管理员权限：" + err + "\n\n请右键以管理员身份运行本程序。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    if (code != 0)
                    {
                        MessageBox.Show(this, "移除失败（退出码 " + code + "）。请关闭占用 7-zip.dll 的程序后重试。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                else AssocManager.UnregisterAll();
                MessageBox.Show(this, "已移除压缩包关联与右键菜单。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "移除失败：" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MenuAssocStatus_Click(object sender, RoutedEventArgs e)
        {
            int n = AssocManager.CountAssociations();
            bool shell = AssocManager.ShellExtensionRegistered();
            bool admin = AssocManager.IsAdministrator;
            string themeName = Settings.Theme == "dark" ? "深色" : (Settings.Theme == "system" ? "跟随系统" : "浅色");
            MessageBox.Show(this,
                string.Format("压缩包文件关联：已生效 {0}/24\n资源管理器右键菜单（7-zip.dll）：{1}\n主题：{2}\n当前权限：{3}",
                    n, shell ? "已注册" : "未注册", themeName, admin ? "管理员" : "普通用户"),
                "文件关联状态", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void MenuSettings_Click(object sender, RoutedEventArgs e)
        {
            var win = new SettingsWindow { Owner = this };
            win.ShowDialog();
            RefreshFromSettings();
        }

        /// <summary>设置窗口修改后立即同步主窗口。</summary>
        public void RefreshFromSettings()
        {
            ThemeManager.Apply(Settings.Theme);
            UpdateMenuChecks();
            ApplyWindowChrome();
            RefreshList();
        }

        private void Theme_Click(object sender, RoutedEventArgs e)
        {
            string theme = (sender as MenuItem)?.Tag as string ?? "light";
            Settings.Theme = theme;
            ThemeManager.Apply(Settings.Theme);
            UpdateMenuChecks();
            ApplyWindowChrome();
        }

        private void UpdateMenuChecks()
        {
            string theme = Settings.Theme;
            ThemeLightItem.IsChecked = theme == "light";
            ThemeDarkItem.IsChecked = theme == "dark";
            ThemeSystemItem.IsChecked = theme == "system";
        }

        private void MenuAbout_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show(this,
                "简单压缩 26.06（SimpleZip）\n\n" +
                "基于 7-Zip 26.06 引擎与原生资源管理器 Shell 扩展的 WPF Fluent 界面压缩软件。\n" +
                "压缩/解压核心：7z.dll / 7z.exe\n" +
                "右键菜单扩展：7-zip.dll\n" +
                "界面框架：WPF (.NET Framework 4.6.2)\n\n" +
                "授权：GNU LGPL v2.1+（详见 License.txt）",
                "关于简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ================= 窗口控制 =================
        private void MinButton_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }

        private void MaxButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) { Close(); }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (RootBorder == null) return;
            if (WindowState == WindowState.Maximized) RootBorder.Margin = new Thickness(7);
            else RootBorder.Margin = new Thickness(0);
            UpdateMaximizeIcon();
        }

        private void UpdateMaximizeIcon()
        {
            if (MaxIcon == null) return;
            MaxIcon.Data = Geometry.Parse(WindowState == WindowState.Maximized
                ? "M0.5,2.5 H8 V10 H0.5 Z M2.5,2.5 V0.5 H10 V8 H8"
                : "M0.5,0.5 H9.5 V9.5 H0.5 Z");
            MaxButton.ToolTip = WindowState == WindowState.Maximized ? "还原" : "最大化";
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                return;
            }
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void TitleBar_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            try { SystemCommands.ShowSystemMenu(this, PointToScreen(e.GetPosition(this))); } catch { }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_loc.IsArchive && !string.IsNullOrEmpty(_loc.Folder))
                try { Settings.LastFolder = _loc.Folder; } catch { }
        }
    }
}