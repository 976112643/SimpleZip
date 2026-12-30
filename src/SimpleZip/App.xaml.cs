using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace SimpleZip
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            try { Logger.Init(e.Args ?? new string[0]); } catch { }
            AppDomain.CurrentDomain.UnhandledException += AppDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
            DispatcherUnhandledException += App_DispatcherUnhandledException;
            base.OnStartup(e);
            string[] args = ShellCli.NormalizeShellArgs(e.Args ?? new string[0]);
            Logger.Info("规范化参数=[" + Logger.Redact(string.Join(" ", args.Select(a => "\"" + (a ?? "") + "\""))) + "]");
            // Shell 扩展在 InvokeCommand 中等待命名事件；shell 命令必须在任何界面/主题/探测之前
            // 读取 -i# / -ai# 共享内存并 SetEvent，否则 Explorer 调用线程会被阻塞。
            if (ShellCli.LooksLikeShellCommand(args)) ShellCli.PreReadSharedMaps(args);
            WindowActivation.PrepareProcess();
            ThemeManager.Apply(Settings.Theme);
            if (args.Length == 0)
            {
                Logger.Info("启动分支: 主窗口");
                ShowMain(null);
                return;
            }
            string first = args[0].Trim();
            Logger.Info("启动分支: " + first);
            try
            {
                switch (first.ToLowerInvariant())
                {
                    case "--register-assoc":
                        RunAdminAction(args, () =>
                        {
                            AssocManager.RegisterAll();
                            string verifyError;
                            if (!AssocManager.VerifyRegistration(out verifyError))
                            {
                                Logger.Error("注册关联校验失败: " + (verifyError ?? "校验失败"));
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-register-error.txt"), verifyError ?? "校验失败"); } catch { }
                                return 3;
                            }
                            // 清理旧 HKCU 覆盖并写入 HKLM 后，重启资源管理器让右键扩展重新加载
                            // 安装器传 --no-restart 时由安装器以原用户身份重启，避免以管理员身份启动 Explorer
                            bool noRestart = args.Any(a => string.Equals(a, "--no-restart", StringComparison.OrdinalIgnoreCase));
                            if (!noRestart) AssocManager.RestartExplorer();
                            return 0;
                        });
                        return;
                    case "--register-shell":
                        RunAdminAction(args, () => { AssocManager.RegisterShellExtensionOnly(); return 0; });
                        return;
                    case "--unregister-assoc":
                        RunAdminAction(args, () => { AssocManager.UnregisterAll(); return 0; });
                        return;
                    case "--assoc-status":
                        Shutdown(AssocManager.CountAssociations());
                        return;
                    case "--theme":
                        if (args.Length > 1) Settings.Theme = args[1];
                        Shutdown(0);
                        return;
                    case "--bench-settings":
                        Dispatcher.BeginInvoke(new Action(RunSettingsBench), DispatcherPriority.ApplicationIdle);
                        return;
                    case "--update-self-test":
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            int code = 0;
                            string report = "";
                            try
                            {
                                bool ok = UpdateService.RunSelfTests(out report);
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-update-selftest.log"), report ?? ""); } catch { }
                                Logger.Info("[Update][SelfTest] 结果=" + (ok ? "PASS" : "FAIL"));
                                code = ok ? 0 : 1;
                            }
                            catch (Exception ex)
                            {
                                Logger.Error("[Update][SelfTest] 异常", ex);
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-update-selftest.log"), ex.ToString()); } catch { }
                                code = 1;
                            }
                            Shutdown(code);
                        }));
                        return;
                    case "--update-live-test":
                        Dispatcher.BeginInvoke(new Action(async () =>
                        {
                            int code = 0;
                            try
                            {
                                UpdateCheckResult res = await UpdateService.CheckForUpdatesAsync(CancellationToken.None).ConfigureAwait(true);
                                string text =
                                    "status=" + res.Status +
                                    "\ncurrent=" + res.CurrentVersion +
                                    "\nlatest=" + (res.LatestVersion ?? "") +
                                    "\nsource=" + (res.SourceName ?? "") +
                                    "\nselectedTitle=" + (res.Title ?? "") +
                                    "\nselectedInstaller=" + (res.Selected != null && res.Selected.Installer != null ? res.Selected.Installer.Name : "") +
                                    "\nselectedInstallerUrl=" + (res.Selected != null && res.Selected.Installer != null ? res.Selected.Installer.Url : "") +
                                    "\nselectedChecksum=" + (res.Selected != null && res.Selected.ChecksumAsset != null ? res.Selected.ChecksumAsset.Name : "") +
                                    "\ngiteeStatus=" + (res.GiteeStatus ?? "") +
                                    "\ngithubStatus=" + (res.GitHubStatus ?? "") +
                                    "\nerror=" + (res.ErrorMessage ?? "") +
                                    "\ncheckedAtUtc=" + res.CheckedAtUtc.ToString("o");
                                Logger.Info("[Update][LiveTest] " + text.Replace("\r", "").Replace("\n", " | "));
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-update-livetest.log"), text); } catch { }
                            }
                            catch (Exception ex)
                            {
                                Logger.Error("[Update][LiveTest] 异常（不阻塞构建）", ex);
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-update-livetest.log"), ex.ToString()); } catch { }
                                code = 0;
                            }
                            Shutdown(code);
                        }));
                        return;
                    case "--self-test":
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                var win = new MainWindow(null) { Opacity = 0, ShowInTaskbar = false };
                                win.Show();
                                new CompressDialog(new List<string>(), null, "zip");
                                new ExtractDialog(new List<string>());
                                new ProgressWindow("测试", "测试", new List<string>(), 0, null, null);
                                new SettingsWindow();
                                new ConfirmDialog("测试", "测试");
                                win.Close();
                                Logger.Info("自检完成");
                                Shutdown(0);
                            }
                            catch (Exception ex)
                            {
                                Logger.Error("自检失败", ex);
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-selftest.log"), ex.ToString()); } catch { }
                                Shutdown(1);
                            }
                        }));
                        return;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("初始化失败: " + first, ex);
                ShowFatal("初始化失败：" + ex.Message);
                Shutdown(1);
                return;
            }

            if (ShellCli.LooksLikeShellCommand(args))
            {
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    int code = 0;
                    try { code = await ShellCli.RunAsync(args); }
                    catch (Exception ex)
                    {
                        Logger.Error("Shell 命令未处理异常", ex);
                        if (JobRunner.Headless)
                        {
                            try { Console.Error.WriteLine("操作失败：" + ex.Message); } catch { }
                        }
                        else
                        {
                            UiDialogs.Show(null, "操作失败：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                        code = 1;
                    }
                    Logger.Info("Shell 命令结束: exitCode=" + code);
                    Shutdown(code);
                }));
                return;
            }

            // 正常启动：可传入压缩包或文件夹路径
            ShowMain(first.StartsWith("-") ? null : first);
        }

        private void RunAdminAction(string[] args, Func<int> action)
        {
            if (!AssocManager.IsAdministrator)
            {
                string argLine = string.Join(" ", args.Select(SevenZip.QuoteArg));
                try
                {
                    var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, argLine)
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                    using (var p = Process.Start(psi))
                    {
                        p.WaitForExit();
                        Logger.Info("管理员子进程结束: exitCode=" + p.ExitCode + " args=" + Logger.Redact(argLine));
                        Shutdown(p.ExitCode);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error("请求管理员权限失败", ex);
                    UiDialogs.Show(null,
                        "此操作需要管理员权限。\n\n未能获得提升权限：" + ex.Message +
                        "\n\n请右键单击 SimpleZip.exe 选择“以管理员身份运行”，或重新运行安装程序并在安装器中勾选“修复关联与右键菜单”。\n\n" +
                        "如果问题持续，请确认当前账户具有管理员权限并允许 UAC 提示。",
                        "简单压缩 - 需要管理员权限", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(2);
                    return;
                }
            }
            int code = action();
            Logger.Info("管理操作结束: code=" + code);
            Shutdown(code);
        }

        private void ShowMain(string initialTarget)
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var win = new MainWindow(initialTarget);
            MainWindow = win;
            win.Show();
            WindowActivation.Attach(win);
        }

        /// <summary>离屏基准：不激活、不抢焦点，仅测量设置窗口构造与首帧渲染。</summary>
        private void RunSettingsBench()
        {
            WindowActivation.SuppressActivation = true;
            var sw = Stopwatch.StartNew();
            int iter = 0;
            Logger.Info("设置基准: 开始");
            var guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            guard.Tick += (s, e) =>
            {
                guard.Stop();
                Logger.Info("设置基准: 超时 +" + sw.ElapsedMilliseconds + "ms");
                Shutdown(2);
            };
            guard.Start();
            Action next = null;
            next = () =>
            {
                iter++;
                long t0 = sw.ElapsedMilliseconds;
                var win = new SettingsWindow();
                Logger.Info("设置基准: 第" + iter + "次 构造返回 +" + (sw.ElapsedMilliseconds - t0) + "ms");
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                win.Left = -32000;
                win.Top = -32000;
                win.ShowInTaskbar = false;
                win.ShowActivated = false;
                win.ContentRendered += (s, e) =>
                {
                    Logger.Info("设置基准: 第" + iter + "次 ContentRendered +" + (sw.ElapsedMilliseconds - t0) + "ms");
                    var done = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                    done.Tick += (s2, e2) =>
                    {
                        done.Stop();
                        win.Close();
                        Logger.Info("设置基准: 第" + iter + "次 完成 +" + (sw.ElapsedMilliseconds - t0) + "ms");
                        if (iter < 3) Dispatcher.BeginInvoke(next, DispatcherPriority.ApplicationIdle);
                        else
                        {
                            try
                            {
                                var md = new MessageDialog("测试", "测试", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                                var ad = new AboutDialog();
                                var cd = new CompressDialog(new List<string>(), null, "zip");
                                Logger.Info("设置基准: 组件构造 OK");
                                // 排除规则与导入导出自检（无窗口逻辑）
                                var r1 = ExcludeRule.ParseInput("*.tmp");
                                var r2 = ExcludeRule.ParseInput("cache\\*");
                                var r3 = ExcludeRule.ParseInput("node_modules\\");
                                var r4 = ExcludeRule.ParseInput("\"中文 空格\\\"");
                                if (r1 == null || r1.ToSevenZipPattern() != "*.tmp") throw new Exception("通配符 *.tmp 解析失败");
                                if (r2 == null || r2.ToSevenZipPattern() != "cache\\*") throw new Exception("通配符 cache\\* 解析失败");
                                if (r3 == null || r3.Kind != ExcludeRuleKind.Folder || r3.ToSevenZipPattern() != "node_modules\\*") throw new Exception("目录 node_modules\\ 解析失败");
                                if (r4 == null || r4.Kind != ExcludeRuleKind.Folder || r4.ToSevenZipPattern() != "中文 空格\\*") throw new Exception("中文/空格/引号目录解析失败");
                                r3.IsEnabled = false;
                                var list = new List<ExcludeRule> { r1, r2, r3 };
                                string j = ExcludeRuleFileIO.ToJson(list, false);
                                var file = ExcludeRuleFileIO.FromJson(j);
                                if (file.Rules.Count != 3 || file.ExcludeEnabled != false) throw new Exception("导出 JSON 数量或总开关不符");
                                var backFolder = ExcludeRuleFileIO.ToRule(file.Rules.First(x => x.Kind == "Folder"));
                                if (backFolder == null || backFolder.IsEnabled || backFolder.ToSevenZipPattern() != "node_modules\\*") throw new Exception("导入 Folder 规则状态不符");
                                var backWild = ExcludeRuleFileIO.ToRule(file.Rules.First(x => x.Pattern == "*.tmp"));
                                if (backWild == null || !backWild.IsEnabled || backWild.ToSevenZipPattern() != "*.tmp") throw new Exception("导入 Wildcard 规则不符");
                                Logger.Info("设置基准: 排除规则/导入导出自检 OK");
                            }
                            catch (Exception ex) { Logger.Error("设置基准: 组件构造失败", ex); }
                            guard.Stop();
                            Shutdown(0);
                        }
                    };
                    done.Start();
                };
                win.Show();
                Logger.Info("设置基准: 第" + iter + "次 Show 返回 +" + (sw.ElapsedMilliseconds - t0) + "ms");
            };
            next();
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            try { Logger.Error("DispatcherUnhandledException: " + e.Exception.Message, e.Exception); } catch { }
            try
            {
                if (JobRunner.Headless)
                {
                    try { Console.Error.WriteLine("程序错误：" + e.Exception); } catch { }
                    return;
                }
                UiDialogs.Show(MainWindow, "程序遇到错误：\n" + e.Exception.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }

        private void AppDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                var ex = e.ExceptionObject as Exception;
                if (ex == null) ex = new Exception("AppDomain 未处理异常: " + (e.ExceptionObject == null ? "null" : e.ExceptionObject.ToString()));
                Logger.Error("AppDomain.UnhandledException IsTerminating=" + e.IsTerminating, ex);
            }
            catch { }
        }

        private void TaskScheduler_UnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try { Logger.Error("TaskScheduler.UnobservedTaskException", e.Exception); } catch { }
            try { e.SetObserved(); } catch { }
        }

        private static void ShowFatal(string msg)
        {
            try { Logger.Error("致命错误: " + msg); } catch { }
            UiDialogs.Show(null, msg, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}