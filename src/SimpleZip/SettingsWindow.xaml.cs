using SimpleZip.Services;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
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
        private readonly int _initialPage;

        // 检查更新状态
        private UpdateCheckResult _updateResult;
        private UpdateCandidate _retryCandidate;
        private UpdateAsset _retryAsset;
        private UpdateAsset _retryChecksum;
        private UpdateCandidate _downloadedCandidate;
        private DownloadResult _downloadedUpdate;
        private CancellationTokenSource _updateCheckCts;
        private CancellationTokenSource _updateDownloadCts;
        private int _updateRequestVersion;
        private bool _updateChecking;
        private bool _updateDownloading;
        private bool _updateCheckStarted;
        private bool _updatePagePendingCheck;

        public SettingsWindow() : this(0)
        {
        }

        public SettingsWindow(int initialPage)
        {
            _openWatch = Stopwatch.StartNew();
            _ctorTicks = Stopwatch.GetTimestamp();
            long s0 = _ctorTicks;
            InitializeComponent();
            _initialPage = Math.Max(0, Math.Min(initialPage, NavList.Items.Count - 1));
            long tInit = Stopwatch.GetTimestamp();
            SelectThemeRadio(Settings.Theme);
            SelectMaterialRadio(Settings.WindowMaterial);
            SelectByTag(FormatCombo, Settings.DefaultFormat, 0);
            SelectByTag(LevelCombo, Settings.DefaultLevel.ToString(), 3);
            SelectByTag(OverwriteCombo, Settings.ExtractOverwrite, 0);
            SelectByTag(FolderModeCombo, Settings.ExtractFolderMode, 0);
            long tSelect = Stopwatch.GetTimestamp();
            NavList.SelectedIndex = _initialPage;
            _updatePagePendingCheck = _initialPage == 4;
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
            try { UpdateCurrentVersionText.Text = "SimpleZip " + UpdateService.GetCurrentVersionString(); }
            catch { }
            // 先让窗口立即显示，关联状态在后台线程查询后再回填，避免注册表/文件检查阻塞首帧
            Dispatcher.BeginInvoke(new Action(UpdateAssocStatusAsync), DispatcherPriority.Background);
            // 只有进入“检查更新”页才发起网络检查；窗口启动与预热不自动检查
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_updatePagePendingCheck || NavList.SelectedIndex == 4)
                {
                    _updatePagePendingCheck = false;
                    EnsureUpdateCheckStarted();
                }
            }), DispatcherPriority.Background);
            WindowActivation.Attach(this);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            CancelUpdateOperations();
            base.OnClosing(e);
        }

        private void CancelUpdateOperations()
        {
            _updateRequestVersion++;
            _updateChecking = false;
            _updateDownloading = false;
            CancelCts(ref _updateCheckCts);
            CancelCts(ref _updateDownloadCts);
        }

        private static void CancelCts(ref CancellationTokenSource cts)
        {
            var c = cts;
            cts = null;
            if (c == null) return;
            try { c.Cancel(); } catch { }
            try { c.Dispose(); } catch { }
        }

        /// <summary>供“关于”页或外部调用跳转到指定设置页。</summary>
        public void NavigateToPage(int page)
        {
            int index = Math.Max(0, Math.Min(page, NavList.Items.Count - 1));
            NavList.SelectedIndex = index;
            if (index == 4)
            {
                _updatePagePendingCheck = false;
                EnsureUpdateCheckStarted();
            }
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
            PageUpdate.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = index == 5 ? Visibility.Visible : Visibility.Collapsed;
            if (index == 3) UpdateAssocStatusAsync();
            if (index == 4)
            {
                if (_loading) _updatePagePendingCheck = true;
                else EnsureUpdateCheckStarted();
            }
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

        // ================= 检查更新 =================

        private void PostToUi(Action action)
        {
            try
            {
                if (Dispatcher == null || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                Dispatcher.BeginInvoke(action);
            }
            catch { }
        }

        private static void SetVisible(UIElement element, bool visible)
        {
            if (element != null) element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void HideUpdateActions()
        {
            SetVisible(UpdateCheckButton, false);
            SetVisible(UpdateCancelCheckButton, false);
            SetVisible(UpdateGitHubDownloadButton, false);
            SetVisible(UpdateGiteeDownloadButton, false);
            SetVisible(UpdateInstallButton, false);
            SetVisible(UpdateRetryButton, false);
            SetVisible(UpdateOpenReleaseButton, false);
            SetVisible(UpdateOpenFolderButton, false);
            SetVisible(UpdateCancelDownloadButton, false);
        }

        private void EnsureUpdateCheckStarted()
        {
            if (_updateCheckStarted || _updateChecking || _updateDownloading) return;
            StartUpdateCheck();
        }

        private void StartUpdateCheck()
        {
            if (_updateChecking || _updateDownloading) return;
            CancelCts(ref _updateCheckCts);
            _updateCheckStarted = true;
            _updateChecking = true;
            _updateResult = null;
            _retryCandidate = null;
            _retryAsset = null;
            _retryChecksum = null;
            _downloadedCandidate = null;
            _downloadedUpdate = null;
            int version = ++_updateRequestVersion;
            var cts = new CancellationTokenSource();
            _updateCheckCts = cts;
            CancellationToken token = cts.Token;
            Logger.Info("[Update] 用户触发检查更新");
            ShowUpdateCheckingState();
            Task.Run(async () =>
            {
                UpdateCheckResult result = null;
                Exception error = null;
                try
                {
                    result = await UpdateService.CheckForUpdatesAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex; }
                PostToUi(() =>
                {
                    if (version != _updateRequestVersion) return;
                    _updateChecking = false;
                    if (_updateCheckCts == cts) _updateCheckCts = null;
                    if (cts.IsCancellationRequested) return;
                    if (error != null)
                    {
                        result = new UpdateCheckResult
                        {
                            Status = UpdateCheckStatus.Error,
                            CurrentVersion = UpdateService.GetCurrentVersionString(),
                            CheckedAtUtc = DateTime.UtcNow,
                            ErrorMessage = "检查更新失败：" + error.Message
                        };
                    }
                    ApplyUpdateCheckResult(result);
                });
            });
        }

        private void ShowUpdateCheckingState()
        {
            HideUpdateActions();
            SetVisible(UpdateCancelCheckButton, true);
            SetVisible(UpdateDownloadPanel, false);
            SetVisible(UpdateNotesBox, false);
            UpdateProgressBar.Value = 0;
            UpdateStatusTitle.Text = "正在检查更新…";
            UpdateStatusDetail.Text = "正在查询 Gitee 与 GitHub 的最新 Release…";
        }

        private void ShowUpdateIdle(string detail)
        {
            HideUpdateActions();
            SetVisible(UpdateCheckButton, true);
            UpdateCheckButton.Content = "检查更新";
            SetVisible(UpdateDownloadPanel, false);
            SetVisible(UpdateNotesBox, false);
            UpdateStatusTitle.Text = "尚未检查更新";
            UpdateStatusDetail.Text = string.IsNullOrEmpty(detail) ? "点击下方按钮查询 Gitee 与 GitHub 的最新发行版。" : detail;
        }

        private void ApplyUpdateCheckResult(UpdateCheckResult result)
        {
            if (result == null || result.Status == UpdateCheckStatus.Canceled)
            {
                ShowUpdateIdle("已取消检查。");
                return;
            }
            _updateResult = result;
            if (!string.IsNullOrWhiteSpace(result.CurrentVersion))
            {
                try { UpdateCurrentVersionText.Text = "SimpleZip " + result.CurrentVersion; } catch { }
            }
            switch (result.Status)
            {
                case UpdateCheckStatus.UpdateAvailable:
                    ShowUpdateAvailableState(null);
                    break;
                case UpdateCheckStatus.UpToDate:
                    ShowUpdateUpToDateState(result);
                    break;
                case UpdateCheckStatus.NoRelease:
                    ShowUpdateNoReleaseState(result);
                    break;
                default:
                    ShowUpdateError("检查更新失败：" + (result.ErrorMessage ?? "未知错误"), false);
                    break;
            }
        }

        private void ShowUpdateAvailableState(string extraDetail)
        {
            UpdateCheckResult r = _updateResult;
            if (r == null || r.Selected == null)
            {
                ShowUpdateError("没有可用的更新信息", false);
                return;
            }
            HideUpdateActions();
            UpdateCheckButton.Content = "重新检查";
            SetVisible(UpdateCheckButton, true);
            SetVisible(UpdateOpenReleaseButton, true);
            UpdateCandidate latest = r.Selected;
            bool ghHasInstaller = r.GitHub != null && r.GitHub.Version.Equals(latest.Version) && r.GitHub.Installer != null;
            bool giteeHasInstaller = r.Gitee != null && r.Gitee.Version.Equals(latest.Version) && r.Gitee.Installer != null;
            SetVisible(UpdateGitHubDownloadButton, ghHasInstaller);
            SetVisible(UpdateGiteeDownloadButton, giteeHasInstaller);
            UpdateStatusTitle.Text = "发现新版本 v" + r.LatestVersion;
            var sb = new System.Text.StringBuilder();
            sb.Append("当前版本：v").Append(r.CurrentVersion).Append(" · 来源：").Append(r.SourceName ?? latest.SourceName);
            sb.Append("\n检查时间：").Append(r.CheckedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
            sb.Append("\nGitee：").Append(r.GiteeStatus ?? "未知");
            sb.Append("\nGitHub：").Append(r.GitHubStatus ?? "未知");
            if (!ghHasInstaller && !giteeHasInstaller)
                sb.Append("\n该发行版未提供 Setup 安装包，可打开发行版页手动下载。");
            if (!string.IsNullOrWhiteSpace(extraDetail)) sb.Append("\n").Append(extraDetail);
            UpdateStatusDetail.Text = sb.ToString();
            UpdateNotesText.Text = UpdateService.BuildNotesSummary(r.ReleaseNotes);
            SetVisible(UpdateNotesBox, true);
            SetVisible(UpdateDownloadPanel, false);
            UpdateProgressBar.Value = 0;
        }

        private void ShowUpdateUpToDateState(UpdateCheckResult r)
        {
            HideUpdateActions();
            UpdateCheckButton.Content = "重新检查";
            SetVisible(UpdateCheckButton, true);
            SetVisible(UpdateOpenReleaseButton, true);
            SetVisible(UpdateNotesBox, false);
            SetVisible(UpdateDownloadPanel, false);
            UpdateProgressBar.Value = 0;
            UpdateStatusTitle.Text = "当前已是最新版本";
            UpdateStatusDetail.Text =
                "当前版本：v" + r.CurrentVersion +
                "\n检查时间：" + r.CheckedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") +
                "\nGitee：" + (r.GiteeStatus ?? "未知") +
                "\nGitHub：" + (r.GitHubStatus ?? "未知");
        }

        private void ShowUpdateNoReleaseState(UpdateCheckResult r)
        {
            HideUpdateActions();
            UpdateCheckButton.Content = "重新检查";
            SetVisible(UpdateCheckButton, true);
            SetVisible(UpdateOpenReleaseButton, true);
            SetVisible(UpdateNotesBox, false);
            SetVisible(UpdateDownloadPanel, false);
            UpdateProgressBar.Value = 0;
            UpdateStatusTitle.Text = "暂无发行版";
            string msg = r.ErrorMessage ?? "暂无发行版：Gitee 与 GitHub 均尚未发布 Release。";
            if (msg.IndexOf("暂无发行版", StringComparison.Ordinal) < 0) msg = "暂无发行版：" + msg;
            UpdateStatusDetail.Text = msg + "\nGitee：" + (r.GiteeStatus ?? "未知") + "\nGitHub：" + (r.GitHubStatus ?? "未知") + "\n可打开发行版页查看仓库发布动态。";
        }

        private void ShowUpdateError(string message, bool downloadError)
        {
            if (!downloadError)
            {
                _retryCandidate = null;
                _retryAsset = null;
                _retryChecksum = null;
            }
            _updateChecking = false;
            _updateDownloading = false;
            HideUpdateActions();
            UpdateRetryButton.Content = downloadError ? "重试下载" : "重试检查";
            SetVisible(UpdateRetryButton, true);
            SetVisible(UpdateOpenReleaseButton, true);
            SetVisible(UpdateNotesBox, false);
            SetVisible(UpdateDownloadPanel, false);
            UpdateProgressBar.Value = 0;
            UpdateStatusTitle.Text = downloadError ? "下载更新失败" : "检查更新失败";
            var sb = new System.Text.StringBuilder();
            sb.Append(message ?? "未知错误");
            if (!downloadError && _updateResult != null)
            {
                sb.Append("\nGitee：").Append(_updateResult.GiteeStatus ?? "未知");
                sb.Append("\nGitHub：").Append(_updateResult.GitHubStatus ?? "未知");
            }
            UpdateStatusDetail.Text = sb.ToString();
        }

        private void UpdateCheckButton_Click(object sender, RoutedEventArgs e)
        {
            StartUpdateCheck();
        }

        private void UpdateCancelCheckButton_Click(object sender, RoutedEventArgs e)
        {
            Logger.Info("[Update] 用户取消检查");
            _updateRequestVersion++;
            _updateChecking = false;
            CancelCts(ref _updateCheckCts);
            ShowUpdateIdle("已取消检查。");
        }

        private void UpdateRetryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_retryAsset != null && _retryCandidate != null)
            {
                BeginDownload(_retryCandidate, _retryAsset, _retryChecksum);
            }
            else
            {
                StartUpdateCheck();
            }
        }

        private void UpdateGitHubDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            BeginDownloadFromSource(UpdateSource.GitHub);
        }

        private void UpdateGiteeDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            BeginDownloadFromSource(UpdateSource.Gitee);
        }

        private void BeginDownloadFromSource(UpdateSource source)
        {
            if (_updateDownloading || _updateChecking) return;
            if (_updateResult == null || _updateResult.Selected == null)
            {
                UiDialogs.Show(this, "没有可用的更新信息，请先重新检查更新。", "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            UpdateCandidate candidate = source == UpdateSource.GitHub ? _updateResult.GitHub : _updateResult.Gitee;
            if (candidate == null || candidate.Installer == null || !candidate.Version.Equals(_updateResult.Selected.Version))
            {
                UiDialogs.Show(this, "该来源当前没有可用的安装包。", "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            BeginDownload(candidate, candidate.Installer, candidate.ChecksumAsset);
        }

        private void BeginDownload(UpdateCandidate candidate, UpdateAsset asset, UpdateAsset checksumAsset)
        {
            if (_updateDownloading || candidate == null || asset == null) return;
            CancelCts(ref _updateDownloadCts);
            _updateDownloading = true;
            _downloadedCandidate = null;
            _downloadedUpdate = null;
            int op = ++_updateRequestVersion;
            var cts = new CancellationTokenSource();
            _updateDownloadCts = cts;
            CancellationToken token = cts.Token;

            HideUpdateActions();
            SetVisible(UpdateCancelDownloadButton, true);
            UpdateCancelDownloadButton.IsEnabled = true;
            SetVisible(UpdateNotesBox, false);
            SetVisible(UpdateDownloadPanel, true);
            UpdateProgressBar.Value = 0;
            UpdateProgressText.Text = "0 B / " + (asset.Size > 0 ? FormatBytes(asset.Size) : "未知大小");
            UpdateProgressPercent.Text = "(0%)";
            UpdateStatusTitle.Text = "正在下载 v" + candidate.VersionText + "…";
            UpdateStatusDetail.Text = "来源：" + UpdateService.GetSourceDisplayName(asset.Source) + " · 文件：" + asset.Name +
                                      (asset.Size > 0 ? " · 大小：" + FormatBytes(asset.Size) : "");
            Logger.Info("[Update] 开始下载 source=" + UpdateService.GetSourceDisplayName(asset.Source) + " version=" + candidate.VersionText + " asset=" + asset.Name);

            var progress = new Progress<DownloadProgress>(p =>
            {
                if (op != _updateRequestVersion) return;
                ApplyDownloadProgress(p);
            });
            Task.Run(async () =>
            {
                DownloadResult result = null;
                Exception error = null;
                bool canceled = false;
                try
                {
                    result = await UpdateService.DownloadInstallerAsync(asset, checksumAsset, progress, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { canceled = true; }
                catch (Exception ex) { error = ex; }
                PostToUi(() =>
                {
                    if (op != _updateRequestVersion) return;
                    _updateDownloading = false;
                    if (_updateDownloadCts == cts) _updateDownloadCts = null;
                    if (canceled || token.IsCancellationRequested)
                    {
                        _updateRequestVersion++;
                        Logger.Info("[Update] 下载已取消，恢复可下载状态");
                        ShowUpdateAvailableState("已取消下载，可重新下载。");
                        return;
                    }
                    if (error != null)
                    {
                        _retryCandidate = candidate;
                        _retryAsset = asset;
                        _retryChecksum = checksumAsset;
                        ShowUpdateError("下载更新失败：" + error.Message, true);
                        return;
                    }
                    _downloadedCandidate = candidate;
                    _downloadedUpdate = result;
                    ShowUpdateDownloadedState(result, candidate);
                });
            });
        }

        private void ApplyDownloadProgress(DownloadProgress p)
        {
            if (p == null) return;
            UpdateProgressBar.Value = p.Percent;
            string received = FormatBytes(p.BytesReceived);
            string total = p.TotalBytes > 0 ? FormatBytes(p.TotalBytes) : "未知大小";
            UpdateProgressText.Text = received + " / " + total;
            UpdateProgressPercent.Text = "(" + p.Percent + "%)";
        }

        private void ShowUpdateDownloadedState(DownloadResult result, UpdateCandidate candidate)
        {
            HideUpdateActions();
            SetVisible(UpdateInstallButton, true);
            SetVisible(UpdateOpenFolderButton, true);
            SetVisible(UpdateOpenReleaseButton, true);
            SetVisible(UpdateNotesBox, false);
            SetVisible(UpdateDownloadPanel, false);
            UpdateProgressBar.Value = 0;
            UpdateStatusTitle.Text = "更新包下载完成";
            var sb = new System.Text.StringBuilder();
            sb.Append("版本：v").Append(candidate.VersionText).Append(" · 来源：").Append(UpdateService.GetSourceDisplayName(candidate.Source));
            sb.Append("\n文件：").Append(result.FilePath);
            sb.Append("\n校验：").Append(result.VerificationMessage ?? (result.Verified ? "SHA256 校验通过" : "未校验"));
            if (!string.IsNullOrEmpty(result.Sha256)) sb.Append("\nSHA256：").Append(result.Sha256);
            UpdateStatusDetail.Text = sb.ToString();
            Logger.Info("[Update] 下载完成并进入可安装状态 file=" + result.FilePath + " verified=" + result.Verified);
        }

        private void UpdateCancelDownloadButton_Click(object sender, RoutedEventArgs e)
        {
            var cts = _updateDownloadCts;
            if (cts == null) return;
            Logger.Info("[Update] 用户取消下载");
            try { cts.Cancel(); } catch { }
            UpdateCancelDownloadButton.IsEnabled = false;
            UpdateStatusDetail.Text = "正在取消下载并清理临时文件…";
        }

        private void UpdateInstallButton_Click(object sender, RoutedEventArgs e)
        {
            if (_downloadedUpdate == null || string.IsNullOrEmpty(_downloadedUpdate.FilePath))
            {
                ShowUpdateError("没有已下载的安装包，请重新检查并下载。", false);
                return;
            }
            if (!File.Exists(_downloadedUpdate.FilePath))
            {
                ShowUpdateError("安装包文件不存在，可能已被清理，请重新下载：" + _downloadedUpdate.FilePath, true);
                return;
            }
            string message = _downloadedUpdate.Verified
                ? "安装包已通过 SHA256 校验。\n\n即将启动安装程序并退出当前简单压缩，安装完成后请重新打开程序。\n\n文件：" + _downloadedUpdate.FilePath
                : "未找到 SHA256SUMS.txt，安装包未经过哈希校验。\n\n仍要启动安装程序并退出当前简单压缩吗？\n\n文件：" + _downloadedUpdate.FilePath;
            MessageBoxResult confirm = UiDialogs.Show(this, message, "安装更新", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
            string err;
            if (!UpdateService.TryStartInstaller(_downloadedUpdate.FilePath, out err))
            {
                UiDialogs.Show(this, "无法启动安装程序：" + (err ?? "未知错误") + "\n\n安装包路径：" + _downloadedUpdate.FilePath,
                    "安装更新", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            Logger.Info("[Update] 用户确认安装更新 version=" + (_downloadedCandidate != null ? _downloadedCandidate.VersionText : "?"));
            try { Close(); } catch { }
            PostToUi(() =>
            {
                try { Application.Current.Shutdown(0); }
                catch { try { Environment.Exit(0); } catch { } }
            });
        }

        private void UpdateOpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            if (_downloadedUpdate == null || string.IsNullOrEmpty(_downloadedUpdate.FilePath)) return;
            if (!File.Exists(_downloadedUpdate.FilePath))
            {
                UiDialogs.Show(this, "安装包文件不存在：" + _downloadedUpdate.FilePath, "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            UpdateService.RevealUpdateFile(_downloadedUpdate.FilePath);
        }

        private void UpdateOpenReleaseButton_Click(object sender, RoutedEventArgs e)
        {
            string error;
            bool ok = _updateResult != null && _updateResult.Selected != null
                ? UpdateService.TryOpenReleasePage(_updateResult, out error)
                : UpdateService.TryOpenUrl(UpdateService.GitHubReleasesPage, out error);
            if (!ok)
                UiDialogs.Show(this, "无法打开发行版页：" + (error ?? "未知错误"), "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void UpdateGiteePageLink_Click(object sender, RoutedEventArgs e)
        {
            OpenUpdateUrl(UpdateService.GiteeReleasesPage);
        }

        private void UpdateGitHubPageLink_Click(object sender, RoutedEventArgs e)
        {
            OpenUpdateUrl(UpdateService.GitHubReleasesPage);
        }

        private void OpenUpdateUrl(string url)
        {
            string error;
            if (!UpdateService.TryOpenUrl(url, out error))
                UiDialogs.Show(this, "无法打开发行版页：" + (error ?? "未知错误"), "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " KB";
            return bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " B";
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