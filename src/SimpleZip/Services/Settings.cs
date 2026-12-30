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

        private static string GetString(string name, string fallback)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    string v = k?.GetValue(name) as string;
                    return string.IsNullOrEmpty(v) ? fallback : v;
                }
            }
            catch { return fallback; }
        }

        private static void SetString(string name, string value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                    k.SetValue(name, value, RegistryValueKind.String);
            }
            catch { }
        }

        private static int GetInt(string name, int fallback)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    object v = k?.GetValue(name);
                    if (v is int) return (int)v;
                    string s = v as string;
                    int n;
                    if (int.TryParse(s, out n)) return n;
                }
            }
            catch { }
            return fallback;
        }

        private static void SetInt(string name, int value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                    k.SetValue(name, value, RegistryValueKind.DWord);
            }
            catch { }
        }

        /// <summary>界面主题：light / dark / system。</summary>
        public static string Theme
        {
            get
            {
                string v = GetString("Theme", "light").Trim().ToLowerInvariant();
                if (v == "dark" || v == "system") return v;
                return "light";
            }
            set { SetString("Theme", ThemeManager.Normalize(value)); }
        }

        /// <summary>压缩对话框默认格式：7z/zip/tar/tar.gz/xz/bz2。</summary>
        public static string DefaultFormat
        {
            get
            {
                string v = GetString("DefaultFormat", "zip").Trim().ToLowerInvariant();
                switch (v)
                {
                    case "7z":
                    case "zip":
                    case "tar":
                    case "tar.gz":
                    case "xz":
                    case "bz2":
                        return v;
                    default:
                        return "zip";
                }
            }
            set
            {
                string v = (value ?? "").Trim().ToLowerInvariant();
                if (v != "7z" && v != "zip" && v != "tar" && v != "tar.gz" && v != "xz" && v != "bz2") v = "zip";
                SetString("DefaultFormat", v);
            }
        }

        /// <summary>压缩对话框默认等级：0/1/3/5/7/9。</summary>
        public static int DefaultLevel
        {
            get
            {
                int n = GetInt("DefaultLevel", 5);
                if (n == 0 || n == 1 || n == 3 || n == 5 || n == 7 || n == 9) return n;
                return 5;
            }
            set
            {
                int n = value;
                if (n != 0 && n != 1 && n != 3 && n != 5 && n != 7 && n != 9) n = 5;
                SetInt("DefaultLevel", n);
            }
        }

        /// <summary>解压默认覆盖策略：ask/overwrite/skip/rename。</summary>
        public static string ExtractOverwrite
        {
            get
            {
                string v = GetString("ExtractOverwrite", "ask").Trim().ToLowerInvariant();
                if (v == "overwrite" || v == "skip" || v == "rename") return v;
                return "ask";
            }
            set
            {
                string v = (value ?? "").Trim().ToLowerInvariant();
                if (v != "overwrite" && v != "skip" && v != "rename") v = "ask";
                SetString("ExtractOverwrite", v);
            }
        }

        /// <summary>默认解压位置：subfolder（压缩包同名子文件夹）/ current（压缩包所在文件夹）。</summary>
        public static string ExtractFolderMode
        {
            get
            {
                string v = GetString("ExtractFolderMode", "subfolder").Trim().ToLowerInvariant();
                return v == "current" ? "current" : "subfolder";
            }
            set
            {
                SetString("ExtractFolderMode", string.Equals(value, "current", StringComparison.OrdinalIgnoreCase) ? "current" : "subfolder");
            }
        }

        /// <summary>窗口材质：glass（玻璃/亚克力，自动降级）/ solid（纯色）。</summary>
        public static string WindowMaterial
        {
            get
            {
                string v = GetString("WindowMaterial", "glass").Trim().ToLowerInvariant();
                return v == "solid" ? "solid" : "glass";
            }
            set
            {
                SetString("WindowMaterial", string.Equals(value, "solid", StringComparison.OrdinalIgnoreCase) ? "solid" : "glass");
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