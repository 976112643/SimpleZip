using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SimpleZip.Services
{
    /// <summary>
    /// 统一文件日志：%LOCALAPPDATA%\SimpleZip\logs\simplezip.log。
    /// 线程安全、按大小滚动（单文件 2MB，保留当前 + 2 份历史，合计不超过 6MB）；
    /// 任何日志异常都会被吞掉，不能影响主流程。
    /// </summary>
    public static class Logger
    {
        public const long MaxBytes = 2 * 1024 * 1024;
        public const int BackupCount = 2;

        private static readonly object Sync = new object();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Regex PasswordSwitchRegex =
            new Regex(@"(^|\s)([""']?)-p(?:""[^""]*""|[^\s""']*)", RegexOptions.Compiled);
        private static bool _initialized;
        private static string _logDir;
        private static string _logPath;
        private static long _size = -1;

        public static string LogDirectory
        {
            get { EnsureInit(); return _logDir; }
        }

        public static string LogPath
        {
            get { EnsureInit(); return _logPath; }
        }

        private static void EnsureInit()
        {
            if (_initialized) return;
            lock (Sync)
            {
                if (_initialized) return;
                try
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrEmpty(local)) local = Path.GetTempPath();
                    _logDir = Path.Combine(local, "SimpleZip", "logs");
                    _logPath = Path.Combine(_logDir, "simplezip.log");
                    try { Directory.CreateDirectory(_logDir); }
                    catch
                    {
                        _logDir = Path.Combine(Path.GetTempPath(), "SimpleZip", "logs");
                        _logPath = Path.Combine(_logDir, "simplezip.log");
                        try { Directory.CreateDirectory(_logDir); } catch { }
                    }
                    try { _size = File.Exists(_logPath) ? new FileInfo(_logPath).Length : 0; }
                    catch { _size = 0; }
                }
                catch
                {
                    _logDir = Path.GetTempPath();
                    _logPath = Path.Combine(_logDir, "simplezip.log");
                    _size = 0;
                }
                _initialized = true;
            }
        }

        /// <summary>对命令行文本中的 7z 密码开关（-p...）脱敏。</summary>
        public static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            try { return PasswordSwitchRegex.Replace(text, "$1$2-p***"); }
            catch { return text; }
        }

        public static void Init(string[] args)
        {
            EnsureInit();
            try
            {
                string version = "26.06";
                try
                {
                    var asm = typeof(Logger).Assembly;
                    var fvi = FileVersionInfo.GetVersionInfo(asm.Location);
                    if (!string.IsNullOrEmpty(fvi.FileVersion)) version = fvi.FileVersion;
                    else if (asm.GetName().Version != null) version = asm.GetName().Version.ToString();
                }
                catch { }
                Info("==================== SimpleZip 启动 ====================");
                Info("版本=" + version + " PID=" + Process.GetCurrentProcess().Id + " OS=" + Environment.OSVersion.VersionString +
                     " x64OS=" + Environment.Is64BitOperatingSystem + " CLR=" + Environment.Version);
                Info("程序=" + SafeExePath());
                Info("工作目录=" + Environment.CurrentDirectory);
                Info("原始命令行(脱敏)=" + Redact(Environment.CommandLine));
                Info("参数(脱敏)=" + Redact(string.Join(" ", (args ?? new string[0]).Select(a => "\"" + (a ?? "") + "\""))));
                Info("日志文件=" + _logPath + " 单文件上限=" + (MaxBytes / 1024 / 1024) + "MB 保留份数=" + (BackupCount + 1));
            }
            catch { }
        }

        private static string SafeExePath()
        {
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch { return ""; }
        }

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Warn(string message, Exception ex = null)
        {
            Write("WARN", message, ex);
        }

        public static void Error(string message, Exception ex = null)
        {
            Write("ERROR", message, ex);
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                EnsureInit();
                lock (Sync)
                {
                    try
                    {
                        DateTime now = DateTime.Now;
                        var sb = new StringBuilder();
                        sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                        sb.Append(" [").Append(level).Append("] [T").Append(Thread.CurrentThread.ManagedThreadId).Append("] ");
                        sb.Append(message ?? "");
                        if (ex != null)
                        {
                            sb.Append(Environment.NewLine);
                            sb.Append(ex.ToString());
                        }
                        sb.Append(Environment.NewLine);
                        string entry = sb.ToString();
                        byte[] bytes = Utf8NoBom.GetBytes(entry);
                        if (_size < 0)
                        {
                            try { _size = File.Exists(_logPath) ? new FileInfo(_logPath).Length : 0; } catch { _size = 0; }
                        }
                        if (_size > 0 && _size + bytes.Length > MaxBytes) RotateLocked();
                        try { Directory.CreateDirectory(_logDir); } catch { }
                        for (int attempt = 0; ; attempt++)
                        {
                            try
                            {
                                using (var fs = new FileStream(_logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                                {
                                    fs.Write(bytes, 0, bytes.Length);
                                    fs.Flush();
                                }
                                break;
                            }
                            catch (IOException)
                            {
                                if (attempt >= 4) throw;
                                try { Thread.Sleep(20 * (attempt + 1)); } catch { }
                            }
                        }
                        try { _size = new FileInfo(_logPath).Length; } catch { _size += bytes.Length; }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void RotateLocked()
        {
            try
            {
                string dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string oldest = _logPath + "." + BackupCount;
                if (File.Exists(oldest)) File.Delete(oldest);
                for (int i = BackupCount - 1; i >= 1; i--)
                {
                    string src = _logPath + "." + i;
                    string dst = _logPath + "." + (i + 1);
                    if (File.Exists(src))
                    {
                        if (File.Exists(dst)) File.Delete(dst);
                        File.Move(src, dst);
                    }
                }
                if (File.Exists(_logPath))
                {
                    string first = _logPath + ".1";
                    if (File.Exists(first)) File.Delete(first);
                    File.Move(_logPath, first);
                }
            }
            catch { }
            _size = 0;
        }

        public static void OpenLogFolder()
        {
            EnsureInit();
            try { Directory.CreateDirectory(_logDir); } catch { }
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _logDir + "\"") { UseShellExecute = true });
        }
    }
}
