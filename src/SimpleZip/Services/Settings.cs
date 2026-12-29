using Microsoft.Win32;
using System;
using System.IO;

namespace SimpleZip.Services
{
    public static class Settings
    {
        private const string KeyPath = @"Software\SimpleZip";

        public static string AppDir
        {
            get
            {
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                return Path.GetDirectoryName(exe);
            }
        }

        public static string EngineDir
        {
            get
            {
                string dir = AppDir;
                // 开发目录兼容：bin\Debug\net462 下运行时回退到项目/仓库根寻找 7z.exe
                if (File.Exists(Path.Combine(dir, "7z.exe"))) return dir;
                string probe = dir;
                for (int i = 0; i < 6 && !string.IsNullOrEmpty(probe); i++)
                {
                    string cand = Path.Combine(probe, "7z.exe");
                    if (File.Exists(cand)) return probe;
                    probe = Path.GetDirectoryName(probe);
                }
                return dir;
            }
        }

        public static string SevenZipExe { get { return Path.Combine(EngineDir, "7z.exe"); } }
        public static string SevenZipDll { get { return Path.Combine(EngineDir, "7z.dll"); } }
        public static string ShellDll { get { return Path.Combine(AppDir, "7-zip.dll"); } }

        public static int IconStyle
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                    {
                        object v = k?.GetValue("IconStyle");
                        int n = v is int ? (int)v : 1;
                        return n >= 1 && n <= 4 ? n : 1;
                    }
                }
                catch { return 1; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    k.SetValue("IconStyle", Math.Max(1, Math.Min(4, value)), RegistryValueKind.DWord);
                }
            }
        }

        public static string Theme
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                    {
                        string v = k?.GetValue("Theme") as string;
                        return string.Equals(v, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light";
                    }
                }
                catch { return "light"; }
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    k.SetValue("Theme", string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light", RegistryValueKind.String);
                }
            }
        }

        public static string LastFolder
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                    {
                        string v = k?.GetValue("LastFolder") as string;
                        return (!string.IsNullOrEmpty(v) && Directory.Exists(v)) ? v : null;
                    }
                }
                catch { return null; }
            }
            set
            {
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                    {
                        if (string.IsNullOrEmpty(value)) k.DeleteValue("LastFolder", false);
                        else k.SetValue("LastFolder", value, RegistryValueKind.String);
                    }
                }
                catch { }
            }
        }
    }
}