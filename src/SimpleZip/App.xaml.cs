using SimpleZip.Services;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace SimpleZip
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += App_DispatcherUnhandledException;
            string[] args = ShellCli.NormalizeShellArgs(e.Args ?? new string[0]);
            // Shell 扩展在 InvokeCommand 中等待命名事件；shell 命令必须在任何界面/主题/探测之前
            // 读取 -i# / -ai# 共享内存并 SetEvent，否则 Explorer 调用线程会被阻塞。
            if (ShellCli.LooksLikeShellCommand(args)) ShellCli.PreReadSharedMaps(args);
            WindowActivation.PrepareProcess();
            ThemeManager.Apply(Settings.Theme);
            if (args.Length == 0)
            {
                ShowMain(null);
                return;
            }
            string first = args[0].Trim();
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
                                Shutdown(0);
                            }
                            catch (Exception ex)
                            {
                                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-selftest.log"), ex.ToString()); } catch { }
                                Shutdown(1);
                            }
                        }));
                        return;
                }
            }
            catch (Exception ex)
            {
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
                        if (JobRunner.Headless)
                        {
                            try { Console.Error.WriteLine("操作失败：" + ex.Message); } catch { }
                        }
                        else
                        {
                            MessageBox.Show("操作失败：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                        code = 1;
                    }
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
                        Shutdown(p.ExitCode);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "此操作需要管理员权限。\n\n未能获得提升权限：" + ex.Message +
                        "\n\n请右键单击 SimpleZip.exe 选择“以管理员身份运行”，或重新运行安装程序并在安装器中勾选“修复关联与右键菜单”。\n\n" +
                        "如果问题持续，请确认当前账户具有管理员权限并允许 UAC 提示。",
                        "简单压缩 - 需要管理员权限", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown(2);
                    return;
                }
            }
            int code = action();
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

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            try
            {
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "SimpleZip-error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + e.Exception + "\r\n");
            }
            catch { }
            MessageBox.Show("程序遇到错误：\n" + e.Exception.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private static void ShowFatal(string msg)
        {
            MessageBox.Show(msg, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
