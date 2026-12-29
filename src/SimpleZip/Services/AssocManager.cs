using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;

namespace SimpleZip.Services
{
    /// <summary>文件关联、原生 Shell 扩展注册与图标样式切换。</summary>
    public static class AssocManager
    {
        public static readonly string[] Extensions =
        {
            "7z", "zip", "rar", "tar", "gz", "tgz", "bz2", "tbz", "tbz2", "xz", "txz", "cab",
            "iso", "wim", "lzh", "arj", "cpio", "deb", "rpm", "vhd", "vhdx", "dmg", "msi", "001"
        };

        public const string ShellExtClsid = "{23170F69-40C1-278A-1000-000100020000}";
        private const string ProgIdPrefix = "7-Zip.";
        private const string ClassesPath = @"Software\Classes";
        private const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved";

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
        private const uint SHCNE_ASSOCCHANGED = 0x08000000;
        private const uint SHCNF_IDLIST = 0x0;

        public static bool IsAdministrator
        {
            get
            {
                try
                {
                    using (var id = WindowsIdentity.GetCurrent())
                        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch { return false; }
            }
        }

        public static string ProgId(string ext) { return ProgIdPrefix + ext; }

        private static RegistryKey OpenBase(bool writable)
        {
            // 管理员写 HKLM，普通用户回退 HKCU\Software\Classes
            if (IsAdministrator)
                return Registry.LocalMachine.OpenSubKey(ClassesPath, writable) ?? Registry.LocalMachine.CreateSubKey(ClassesPath);
            return Registry.CurrentUser.CreateSubKey(ClassesPath);
        }

        private static RegistryKey OpenHkcuClasses(bool writable)
        {
            return writable ? Registry.CurrentUser.CreateSubKey(ClassesPath) : Registry.CurrentUser.OpenSubKey(ClassesPath);
        }

        public static string IconPath(int style)
        {
            if (style < 1 || style > 4) style = 1;
            string p = Path.Combine(Settings.AppDir, "icons", "style" + style + ".ico");
            if (File.Exists(p)) return p;
            // 开发目录回退
            string dev = Path.Combine(Settings.EngineDir, "assets", "icons", "style" + style + ".ico");
            if (File.Exists(dev)) return dev;
            return Path.Combine(Settings.AppDir, "SimpleZip.exe");
        }

        public static void ApplyIconStyle(int style)
        {
            if (style < 1 || style > 4) style = 1;
            Settings.IconStyle = style;
            string icon = IconPath(style) + ",0";
            foreach (string ext in Extensions)
            {
                using (var b = OpenBase(true))
                using (var k = b.CreateSubKey(ProgId(ext) + @"\DefaultIcon"))
                {
                    k?.SetValue("", icon, RegistryValueKind.String);
                }
            }
            NotifyShell();
        }

        public static void NotifyShell()
        {
            try { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        /// <summary>
        /// 清除 HKCU\Software\Classes 下同 ProgID/CLSID 的用户级旧注册。
        /// Windows 合并 HKCR 时用户级键优先于 HKLM，旧版非管理员注册会遮蔽本次 HKLM 写入，
        /// 导致资源管理器加载旧目录的 7-zip.dll 甚至加载失败。
        /// </summary>
        private static void ClearUserScopedOverrides()
        {
            try
            {
                using (var cu = Registry.CurrentUser.OpenSubKey(ClassesPath, true))
                {
                    if (cu == null) return;
                    try { cu.DeleteSubKeyTree(@"CLSID\" + ShellExtClsid, false); } catch { }
                    foreach (string verb in new[] { "*", "Directory", "Folder", "Drive" })
                    {
                        try { cu.DeleteSubKeyTree(verb + @"\shellex\ContextMenuHandlers\7-Zip", false); } catch { }
                    }
                    foreach (string ext in Extensions)
                    {
                        string pid = ProgId(ext);
                        try
                        {
                            using (var ek = cu.OpenSubKey("." + ext, true))
                            {
                                if (ek != null)
                                {
                                    if (string.Equals(ek.GetValue("") as string, pid, StringComparison.OrdinalIgnoreCase))
                                        ek.DeleteValue("", false);
                                    using (var ow = ek.OpenSubKey("OpenWithProgids", true))
                                        ow?.DeleteValue(pid, false);
                                }
                            }
                        }
                        catch { }
                        try { cu.DeleteSubKeyTree(pid, false); } catch { }
                    }
                }
            }
            catch { }
            try
            {
                using (var ap = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved", true))
                    ap?.DeleteValue(ShellExtClsid, false);
            }
            catch { }
        }

        /// <summary>校验 HKLM(64 位) 与合并 HKCR 下的 Shell 扩展及 24 个关联是否真正生效。</summary>
        public static bool VerifyRegistration(out string error)
        {
            error = null;
            foreach (string ext in Extensions)
            {
                try
                {
                    using (var ek = Registry.ClassesRoot.OpenSubKey("." + ext))
                    {
                        string v = ek?.GetValue("") as string;
                        if (!string.Equals(v, ProgId(ext), StringComparison.OrdinalIgnoreCase))
                        {
                            error = "." + ext + " 的默认 ProgID 不是 " + ProgId(ext) + "（实际：" + (v ?? "空") + "）";
                            return false;
                        }
                    }
                }
                catch (Exception ex) { error = "读取 ." + ext + " 失败：" + ex.Message; return false; }
            }
            string expectedDll = Path.Combine(Settings.AppDir, "7-zip.dll");
            if (!File.Exists(expectedDll)) { error = "未找到 " + expectedDll; return false; }
            try
            {
                using (var k = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + ShellExtClsid + @"\InprocServer32"))
                {
                    string dll = (k?.GetValue("") as string ?? "").Trim().Trim('"');
                    if (!string.Equals(dll, expectedDll, StringComparison.OrdinalIgnoreCase))
                    {
                        error = "Shell 扩展 InprocServer32 指向 " + (string.IsNullOrEmpty(dll) ? "空" : dll) + "，期望 " + expectedDll;
                        return false;
                    }
                    string tm = k?.GetValue("ThreadingModel") as string ?? "";
                    if (!string.Equals(tm, "Apartment", StringComparison.OrdinalIgnoreCase))
                    {
                        error = "Shell 扩展 ThreadingModel 不是 Apartment";
                        return false;
                    }
                }
            }
            catch (Exception ex) { error = "读取 Shell 扩展 CLSID 失败：" + ex.Message; return false; }
            foreach (string verb in new[] { "*", "Directory", "Folder", "Drive" })
            {
                try
                {
                    using (var h = Registry.ClassesRoot.OpenSubKey(verb + @"\shellex\ContextMenuHandlers\7-Zip"))
                    {
                        string v = (h?.GetValue("") as string ?? "").Trim();
                        if (!string.Equals(v, ShellExtClsid, StringComparison.OrdinalIgnoreCase))
                        {
                            error = verb + @"\shellex\ContextMenuHandlers\7-Zip 未指向 Shell 扩展 CLSID";
                            return false;
                        }
                    }
                }
                catch (Exception ex) { error = "读取 " + verb + " 右键处理器失败：" + ex.Message; return false; }
            }
            // 最终以合并 HKCR 再确认没有 HKCU 残留遮蔽 HKLM
            try
            {
                using (var ck = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + ShellExtClsid + @"\InprocServer32"))
                {
                    string v = (ck?.GetValue("") as string ?? "").Trim().Trim('"');
                    if (!string.Equals(v, expectedDll, StringComparison.OrdinalIgnoreCase))
                    {
                        error = "HKCU 存在旧的 Shell 扩展覆盖注册，仍指向 " + (string.IsNullOrEmpty(v) ? "空" : v);
                        return false;
                    }
                }
            }
            catch (Exception ex) { error = "最终校验失败：" + ex.Message; return false; }
            return true;
        }

        /// <summary>关闭并让系统重启资源管理器，使旧的 Shell 扩展缓存失效并重新读取注册表。</summary>
        public static void RestartExplorer()
        {
            try
            {
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                var psi = new ProcessStartInfo(Path.Combine(win, "System32", "taskkill.exe"), "/F /IM explorer.exe")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(5000);
                }
                for (int i = 0; i < 30; i++)
                {
                    Thread.Sleep(150);
                    if (Process.GetProcessesByName("explorer").Length > 0) return;
                }
                // 部分环境结束 explorer 后不会自动重启；直接创建进程（UseShellExecute=false，避免隐藏启动参数影响）
                string explorer = Path.Combine(win, "explorer.exe");
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        var startInfo = new ProcessStartInfo(explorer)
                        {
                            UseShellExecute = false,
                            WorkingDirectory = win,
                            WindowStyle = ProcessWindowStyle.Normal
                        };
                        Process.Start(startInfo);
                    }
                    catch { }
                    for (int i = 0; i < 20; i++)
                    {
                        Thread.Sleep(150);
                        if (Process.GetProcessesByName("explorer").Length > 0) return;
                    }
                }
            }
            catch { }
        }

        public static int RegisterAll()
        {
            ClearUserScopedOverrides();
            string exe = Path.Combine(Settings.AppDir, "SimpleZip.exe");
            string dll = Path.Combine(Settings.AppDir, "7-zip.dll");
            string icon = IconPath(Settings.IconStyle) + ",0";
            using (var classes = OpenBase(true))
            {
                foreach (string ext in Extensions)
                {
                    string pid = ProgId(ext);
                    using (var pk = classes.CreateSubKey(pid))
                    {
                        pk.SetValue("", "简单压缩压缩包 (." + ext + ")", RegistryValueKind.String);
                        using (var ik = pk.CreateSubKey("DefaultIcon")) ik.SetValue("", icon, RegistryValueKind.String);
                        using (var sk = pk.CreateSubKey("shell")) sk.SetValue("", "open", RegistryValueKind.String);
                        using (var ok = pk.CreateSubKey(@"shell\open")) ok.SetValue("", "打开(&O)", RegistryValueKind.String);
                        using (var ck = pk.CreateSubKey(@"shell\open\command")) ck.SetValue("", "\"" + exe + "\" \"%1\"", RegistryValueKind.String);
                    }
                    using (var ek = classes.CreateSubKey("." + ext))
                    {
                        ek.SetValue("", pid, RegistryValueKind.String);
                        using (var ow = ek.CreateSubKey("OpenWithProgids")) ow.SetValue(pid, "", RegistryValueKind.String);
                    }
                }

                // 原生 Shell 扩展
                using (var ck = classes.CreateSubKey(@"CLSID\" + ShellExtClsid))
                {
                    ck.SetValue("", "简单压缩 Shell 扩展", RegistryValueKind.String);
                    using (var ip = ck.CreateSubKey("InprocServer32"))
                    {
                        ip.SetValue("", dll, RegistryValueKind.String);
                        ip.SetValue("ThreadingModel", "Apartment", RegistryValueKind.String);
                    }
                }
                foreach (string verb in new[] { "*", "Directory", "Folder", "Drive" })
                {
                    using (var sk = classes.CreateSubKey(verb + @"\shellex\ContextMenuHandlers\7-Zip"))
                        sk.SetValue("", ShellExtClsid, RegistryValueKind.String);
                }
            }

            using (var hk = Registry.LocalMachine.CreateSubKey(ApprovedPath))
                hk?.SetValue(ShellExtClsid, "简单压缩 Shell 扩展", RegistryValueKind.String);

            // 记录安装目录，供卸载清理使用（不强制）
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\SimpleZip"))
                {
                    if (k.GetValue("Theme") == null) k.SetValue("Theme", "light", RegistryValueKind.String);
                    if (k.GetValue("IconStyle") == null) k.SetValue("IconStyle", Settings.IconStyle, RegistryValueKind.DWord);
                }
            }
            catch { }

            NotifyShell();
            return CountAssociations();
        }

        /// <summary>仅重写 Shell 扩展注册（安装器“修复关联与右键菜单”使用）。</summary>
        public static int RegisterShellExtensionOnly()
        {
            ClearUserScopedOverrides();
            string dll = Path.Combine(Settings.AppDir, "7-zip.dll");
            using (var classes = OpenBase(true))
            {
                using (var ck = classes.CreateSubKey(@"CLSID\" + ShellExtClsid))
                {
                    ck.SetValue("", "简单压缩 Shell 扩展", RegistryValueKind.String);
                    using (var ip = ck.CreateSubKey("InprocServer32"))
                    {
                        ip.SetValue("", dll, RegistryValueKind.String);
                        ip.SetValue("ThreadingModel", "Apartment", RegistryValueKind.String);
                    }
                }
                foreach (string verb in new[] { "*", "Directory", "Folder", "Drive" })
                {
                    using (var sk = classes.CreateSubKey(verb + @"\shellex\ContextMenuHandlers\7-Zip"))
                        sk.SetValue("", ShellExtClsid, RegistryValueKind.String);
                }
            }
            using (var hk = Registry.LocalMachine.CreateSubKey(ApprovedPath))
                hk?.SetValue(ShellExtClsid, "简单压缩 Shell 扩展", RegistryValueKind.String);
            NotifyShell();
            return CountAssociations();
        }

        /// <summary>仅移除指向当前安装目录的关联与扩展注册，避免误删其他 7-Zip 安装的注册。</summary>
        private static bool OwnsProgId(RegistryKey classes, string pid)
        {
            try
            {
                using (var ck = classes.OpenSubKey(pid + @"\shell\open\command"))
                {
                    string cmd = ck?.GetValue("") as string ?? "";
                    return cmd.IndexOf(Settings.AppDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        private static bool OwnsShellClsid(RegistryKey classes)
        {
            try
            {
                using (var ik = classes.OpenSubKey(@"CLSID\" + ShellExtClsid + @"\InprocServer32"))
                {
                    string dll = ik?.GetValue("") as string ?? "";
                    return string.Equals(dll.Trim(), Path.Combine(Settings.AppDir, "7-zip.dll"), StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public static void UnregisterAll()
        {
            bool ownsClsid = false;
            using (var classes = OpenBase(true))
            {
                ownsClsid = OwnsShellClsid(classes);
                foreach (string ext in Extensions)
                {
                    string pid = ProgId(ext);
                    try
                    {
                        using (var ek = classes.OpenSubKey("." + ext, true))
                        {
                            if (ek != null && string.Equals(ek.GetValue("") as string, pid, StringComparison.OrdinalIgnoreCase))
                                ek.DeleteValue("", false);
                            using (var ow = ek?.OpenSubKey("OpenWithProgids", true))
                                ow?.DeleteValue(pid, false);
                        }
                    }
                    catch { }
                    try
                    {
                        if (OwnsProgId(classes, pid)) classes.DeleteSubKeyTree(pid, false);
                    }
                    catch { }
                }
                if (ownsClsid)
                {
                    try { classes.DeleteSubKeyTree(@"CLSID\" + ShellExtClsid, false); } catch { }
                    foreach (string verb in new[] { "*", "Directory", "Folder", "Drive" })
                    {
                        try { classes.DeleteSubKeyTree(verb + @"\shellex\ContextMenuHandlers\7-Zip", false); } catch { }
                    }
                }
            }
            try
            {
                if (ownsClsid)
                {
                    using (var hk = Registry.LocalMachine.OpenSubKey(ApprovedPath, true))
                        hk?.DeleteValue(ShellExtClsid, false);
                }
            }
            catch { }
            // 清理 HKCU 用户级旧注册/回退注册（会遮蔽 HKLM）
            ClearUserScopedOverrides();
            NotifyShell();
        }

        public static int CountAssociations()
        {
            int n = 0;
            foreach (string ext in Extensions)
            {
                try
                {
                    using (var k = Registry.ClassesRoot.OpenSubKey("." + ext))
                    {
                        if (k != null && string.Equals(k.GetValue("") as string, ProgId(ext), StringComparison.OrdinalIgnoreCase))
                            n++;
                    }
                }
                catch { }
            }
            return n;
        }

        public static bool ShellExtensionRegistered()
        {
            try
            {
                using (var k = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + ShellExtClsid + @"\InprocServer32"))
                {
                    string v = k?.GetValue("") as string;
                    return !string.IsNullOrEmpty(v) && File.Exists(v);
                }
            }
            catch { return false; }
        }

        /// <summary>以管理员身份重新运行指定参数；成功返回 true 并得到退出码。</summary>
        public static bool TryRunElevated(string arguments, out int exitCode, out string error)
        {
            exitCode = -1;
            error = null;
            try
            {
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, arguments)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}