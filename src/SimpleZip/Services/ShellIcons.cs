using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace SimpleZip.Services
{
    /// <summary>通过 Shell 图标接口获取文件/文件夹/扩展名图标与类型描述。</summary>
    public static class ShellIcons
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        private const uint SHGFI_ICON = 0x100;
        private const uint SHGFI_SMALLICON = 0x1;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
        private const uint SHGFI_TYPENAME = 0x400;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x80;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly Dictionary<string, BitmapSource> IconCache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> TypeCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static BitmapSource FromHIcon(IntPtr hIcon)
        {
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DestroyIcon(hIcon); }
        }

        public static BitmapSource FolderIcon
        {
            get { return ForAttributes("folder", FILE_ATTRIBUTE_DIRECTORY, true); }
        }

        public static BitmapSource ArchiveIcon
        {
            get
            {
                string key = "archive-ico:" + Settings.IconStyle;
                lock (IconCache)
                {
                    if (IconCache.TryGetValue(key, out var cached)) return cached;
                    try
                    {
                        string p = Path.Combine(Settings.AppDir, "icons", "style" + Settings.IconStyle + ".ico");
                        if (!File.Exists(p)) p = Path.Combine(Settings.AppDir, "Assets", "app.ico");
                        if (!File.Exists(p)) p = System.Reflection.Assembly.GetExecutingAssembly().Location;
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(p, UriKind.Absolute);
                        bmp.DecodePixelWidth = 20;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        if (IconCache.Count > 512) IconCache.Clear();
                        IconCache[key] = bmp;
                        return bmp;
                    }
                    catch { return null; }
                }
            }
        }

        private static BitmapSource ForAttributes(string pathOrExt, uint attrs, bool useAttributes)
        {
            uint flags = SHGFI_ICON | SHGFI_SMALLICON;
            if (useAttributes) flags |= SHGFI_USEFILEATTRIBUTES;
            SHFILEINFO fi;
            IntPtr r = SHGetFileInfo(pathOrExt, attrs, out fi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
            if (r == IntPtr.Zero) return null;
            return FromHIcon(fi.hIcon);
        }

        public static BitmapSource ForFile(string path, bool isDirectory, string extForVirtual = null)
        {
            if (isDirectory) return FolderIcon;
            string ext = extForVirtual ?? Path.GetExtension(path);
            string key = "ext:" + ext.ToLowerInvariant();
            lock (IconCache)
            {
                if (IconCache.TryGetValue(key, out var cached)) return cached;
                string probe = "file" + (string.IsNullOrEmpty(ext) ? "" : ext);
                var icon = ForAttributes(probe, FILE_ATTRIBUTE_NORMAL, true);
                if (icon == null) icon = ForAttributes("file.txt", FILE_ATTRIBUTE_NORMAL, true);
                if (IconCache.Count > 512) IconCache.Clear();
                IconCache[key] = icon;
                return icon;
            }
        }

        public static string TypeName(string path, bool isDirectory, string extForVirtual = null)
        {
            if (isDirectory) return "文件夹";
            string ext = (extForVirtual ?? Path.GetExtension(path)).ToLowerInvariant();
            string key = "type:" + ext;
            lock (TypeCache)
            {
                if (TypeCache.TryGetValue(key, out var cached)) return cached;
            }
            string result = null;
            try
            {
                string probe = "file" + ext;
                SHFILEINFO fi;
                IntPtr r = SHGetFileInfo(probe, FILE_ATTRIBUTE_NORMAL, out fi, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), SHGFI_TYPENAME | SHGFI_USEFILEATTRIBUTES);
                if (r != IntPtr.Zero && !string.IsNullOrWhiteSpace(fi.szTypeName)) result = fi.szTypeName.Trim();
            }
            catch { }
            if (string.IsNullOrEmpty(result))
            {
                string e = ext.TrimStart('.');
                result = string.IsNullOrEmpty(e) ? "文件" : e.ToUpperInvariant() + " 文件";
            }
            lock (TypeCache)
            {
                if (TypeCache.Count > 256) TypeCache.Clear();
                TypeCache[key] = result;
            }
            return result;
        }
    }

    public static class ArchiveTypes
    {
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".7z", "7Z 压缩文件" }, { ".zip", "ZIP 压缩文件" }, { ".rar", "RAR 压缩文件" },
            { ".tar", "TAR 归档文件" }, { ".gz", "GZIP 压缩文件" }, { ".tgz", "TAR.GZ 压缩文件" },
            { ".bz2", "BZIP2 压缩文件" }, { ".tbz", "TAR.BZ2 压缩文件" }, { ".tbz2", "TAR.BZ2 压缩文件" },
            { ".xz", "XZ 压缩文件" }, { ".txz", "TAR.XZ 压缩文件" }, { ".cab", "CAB 压缩文件" },
            { ".iso", "ISO 光盘映像" }, { ".wim", "WIM 映像文件" }, { ".lzh", "LZH 压缩文件" },
            { ".arj", "ARJ 压缩文件" }, { ".cpio", "CPIO 归档文件" }, { ".deb", "DEB 软件包" },
            { ".rpm", "RPM 软件包" }, { ".vhd", "VHD 虚拟磁盘" }, { ".vhdx", "VHDX 虚拟磁盘" },
            { ".dmg", "DMG 磁盘映像" }, { ".msi", "MSI 安装包" }, { ".001", "分卷压缩文件" }
        };

        private static readonly HashSet<string> ArchiveExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".7z", ".zip", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".tbz2", ".xz", ".txz", ".cab",
            ".iso", ".wim", ".lzh", ".arj", ".cpio", ".deb", ".rpm", ".vhd", ".vhdx", ".dmg", ".msi", ".001"
        };

        public static bool IsArchive(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string lower = path.ToLowerInvariant();
            if (lower.EndsWith(".tar.gz") || lower.EndsWith(".tar.bz2") || lower.EndsWith(".tar.xz")) return true;
            return ArchiveExts.Contains(Path.GetExtension(lower));
        }

        public static bool IsCompoundArchiveExt(string ext)
        {
            ext = (ext ?? "").ToLowerInvariant();
            return ext == ".gz" || ext == ".bz2" || ext == ".xz";
        }

        public static string DisplayName(string ext)
        {
            return Names.TryGetValue(ext ?? "", out string n) ? n : (ext ?? "").TrimStart('.').ToUpperInvariant() + " 压缩文件";
        }
    }
}