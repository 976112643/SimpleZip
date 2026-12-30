using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleZip.Services
{
    public class ArchiveEntry
    {
        public string FullPath { get; set; }      // 压缩包内部路径，统一 / 分隔
        public string Name { get; set; }
        public bool IsDirectory { get; set; }
        public long Size { get; set; }
        public long PackedSize { get; set; }
        public DateTime? Modified { get; set; }
        public string Attributes { get; set; }
    }

    public class ArchiveListing
    {
        public string ArchivePath { get; set; }
        public string Format { get; set; }
        public long PhysicalSize { get; set; }
        public string Method { get; set; }
        public bool Encrypted { get; set; }
        public List<ArchiveEntry> Entries { get; set; } = new List<ArchiveEntry>();
        public long TotalSize { get; set; }
        public long TotalPacked { get; set; }
        public int FileCount { get; set; }
        public int FolderCount { get; set; }

        public List<ArchiveEntry> GetChildren(string dirPath)
        {
            string prefix = string.IsNullOrEmpty(dirPath) ? "" : dirPath.TrimEnd('/') + "/";
            if (prefix.Length == 0) return Entries.Where(e => e.FullPath.IndexOf('/') < 0).ToList();
            return Entries.Where(e =>
            {
                if (!e.FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
                string rest = e.FullPath.Substring(prefix.Length);
                return rest.Length > 0 && rest.IndexOf('/') < 0;
            }).ToList();
        }
    }

    public enum OverwritePolicy { Ask, OverwriteAll, SkipExisting, AutoRename }

    public class CompressOptions
    {
        public string ArchivePath { get; set; }
        public string Format { get; set; } = "7z"; // 7z, zip, tar, tar.gz, xz, bz2
        public int Level { get; set; } = 5;
        public string UpdateMode { get; set; } = "add"; // add | onlynew
        public string Password { get; set; }
        public string ExcludePatterns { get; set; }
        /// <summary>结构化排除项（已转换为 7-Zip 通配符，不含 -x! 前缀）；优先于 ExcludePatterns。</summary>
        public List<string> ExcludeItems { get; set; } = new List<string>();
        public string ThreadCount { get; set; }
        public string DictionarySize { get; set; }
        public string WordSize { get; set; }
        public bool DeleteSource { get; set; }
        public List<string> Inputs { get; set; } = new List<string>();
        public string WorkingDirectory { get; set; }
        public bool AddExtension { get; set; }
    }

    public class PreparedJob
    {
        public List<string> Steps { get; set; } = new List<string>();
        public long TotalBytes { get; set; }
        public string CleanupTemp { get; set; }
        public string WorkingDirectory { get; set; }
        public List<string> StepTotals { get; set; }
    }

    public class ExtractOptions
    {
        public List<string> Archives { get; set; } = new List<string>();
        public string OutputFolder { get; set; }
        public OverwritePolicy Overwrite { get; set; } = OverwritePolicy.Ask;
        public bool KeepPaths { get; set; } = true;
        public string Password { get; set; }
        public bool OpenFolderAfter { get; set; } = true;
    }

    public class JobResult
    {
        public bool Success { get; set; }
        public bool Cancelled { get; set; }
        public int ExitCode { get; set; }
        public string Error { get; set; }
        public string Output { get; set; }
    }

    /// <summary>7z.exe 命令封装：列表解析、压缩/解压/测试任务执行与进度解析。</summary>
    public static class SevenZip
    {
        public static readonly string[] Formats = { "7z", "zip", "tar", "tar.gz", "xz", "bz2" };

        public static string FormatDisplay(string fmt)
        {
            switch (fmt)
            {
                case "7z": return "7Z";
                case "zip": return "ZIP";
                case "tar": return "TAR";
                case "tar.gz": return "TAR.GZ";
                case "xz": return "XZ";
                case "bz2": return "BZ2";
                default: return (fmt ?? "").ToUpperInvariant();
            }
        }

        public static string FormatExt(string fmt)
        {
            switch (fmt)
            {
                case "tar.gz": return ".tar.gz";
                case "tar": return ".tar";
                case "xz": return ".tar.xz";
                case "bz2": return ".tar.bz2";
                case "zip": return ".zip";
                default: return ".7z";
            }
        }

        public static string FormatFromExtension(string path)
        {
            string l = (path ?? "").ToLowerInvariant();
            if (l.EndsWith(".tar.gz")) return "tar.gz";
            if (l.EndsWith(".tar.xz")) return "xz";
            if (l.EndsWith(".tar.bz2")) return "bz2";
            if (l.EndsWith(".zip")) return "zip";
            if (l.EndsWith(".7z")) return "7z";
            if (l.EndsWith(".tar")) return "tar";
            if (l.EndsWith(".xz") || l.EndsWith(".txz")) return "xz";
            if (l.EndsWith(".bz2") || l.EndsWith(".tbz") || l.EndsWith(".tbz2")) return "bz2";
            if (l.EndsWith(".gz") || l.EndsWith(".tgz")) return "tar.gz";
            return "zip";
        }

        public static string QuoteArg(string a)
        {
            if (a == null) return "\"\"";
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            // 处理末尾反斜杠，避免转义闭合引号
            string s = a;
            int trailing = 0;
            for (int i = s.Length - 1; i >= 0 && s[i] == '\\'; i--) trailing++;
            string escaped = s.Replace("\"", "\\\"");
            return "\"" + escaped + new string('\\', trailing) + "\"";
        }

        private static ProcessStartInfo MakePsi(string args)
        {
            var psi = new ProcessStartInfo(Settings.SevenZipExe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Settings.EngineDir
            };
            return psi;
        }

        public static string RunCapture(IEnumerable<string> args, int timeoutMs = 60000)
        {
            var argList = args.ToList();
            string argLine = string.Join(" ", argList.Select(QuoteArg));
            if (!argList.Any(a => a == "-sccUTF-8" || a.StartsWith("-scc", StringComparison.OrdinalIgnoreCase)))
                argLine = "-sccUTF-8 " + argLine;
            string safeLine = Logger.Redact(argLine);
            var sw = Stopwatch.StartNew();
            Logger.Info("7z RunCapture 开始: timeout_ms=" + timeoutMs + " cmd=" + safeLine);
            try
            {
                var psi = MakePsi(argLine);
                using (var p = Process.Start(psi))
                {
                    var so = p.StandardOutput.ReadToEndAsync();
                    var se = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        Logger.Error("7z RunCapture 超时: elapsed_ms=" + sw.ElapsedMilliseconds + " timeout_ms=" + timeoutMs + " cmd=" + safeLine);
                        throw new TimeoutException("7z 命令执行超时");
                    }
                    string output = so.Result + "\n" + se.Result;
                    Logger.Info("7z RunCapture 结束: exitCode=" + p.ExitCode + " elapsed_ms=" + sw.ElapsedMilliseconds + " outputLen=" + output.Length);
                    if (p.ExitCode >= 2)
                    {
                        Logger.Error("7z RunCapture 失败: exitCode=" + p.ExitCode + " elapsed_ms=" + sw.ElapsedMilliseconds + " cmd=" + safeLine + "\n输出:\n" + Tail(output, 3000));
                        throw new InvalidOperationException("7z 退出码 " + p.ExitCode + "：" + output.Trim());
                    }
                    return output;
                }
            }
            catch (TimeoutException) { throw; }
            catch (InvalidOperationException) { throw; }
            catch (Exception ex)
            {
                Logger.Error("7z RunCapture 异常: elapsed_ms=" + sw.ElapsedMilliseconds + " cmd=" + safeLine, ex);
                throw;
            }
        }

        internal static string Tail(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Trim();
            return text.Length <= max ? text : text.Substring(text.Length - max);
        }

        public static ArchiveListing ListArchive(string archivePath, string password = null)
        {
            var args = new List<string> { "l", "-slt", "-y", "-an" };
            if (!string.IsNullOrEmpty(password)) { args.Add("-p" + password); args.Add("-p-" + password + "-"); }
            args.Add("--");
            args.Add(archivePath);
            // -an 在 l 命令中可能被当成不识别，改用正常参数
            args = new List<string> { "l", "-slt", "-y" };
            if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
            args.Add("--");
            args.Add(archivePath);
            string text = RunCapture(args, 120000);
            return ParseListing(archivePath, text);
        }

        private static ArchiveListing ParseListing(string archivePath, string text)
        {
            var listing = new ArchiveListing { ArchivePath = archivePath };
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            bool inEntries = false;
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var blocks = new List<Dictionary<string, string>>();
            Action flush = () =>
            {
                if (dict.Count > 0) { blocks.Add(dict); dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); }
            };
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd();
                if (!inEntries)
                {
                    if (line.StartsWith("----------")) { inEntries = true; continue; }
                    if (line.StartsWith("Path = ")) listing.ArchivePath = line.Substring(7).Trim();
                    else if (line.StartsWith("Type = ")) listing.Format = line.Substring(7).Trim();
                    else if (line.StartsWith("Physical Size = ")) { long.TryParse(line.Substring(16).Trim(), out long ps); listing.PhysicalSize = ps; }
                    else if (line.StartsWith("Method = ")) listing.Method = line.Substring(9).Trim();
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line)) { flush(); continue; }
                int eq = line.IndexOf(" = ", StringComparison.Ordinal);
                if (eq > 0)
                {
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 3).Trim();
                    dict[k] = v;
                }
            }
            flush();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in blocks)
            {
                if (!d.TryGetValue("Path", out string p) || string.IsNullOrEmpty(p)) continue;
                p = p.Replace('\\', '/').TrimStart('/');
                while (p.StartsWith("./")) p = p.Substring(2);
                if (p == "." || p.EndsWith("/.")) continue;
                // 去掉根目录前缀（7z l 显示的相对路径通常不含根）
                bool isDir = d.TryGetValue("Folder", out string folder) && folder == "+";
                if (d.TryGetValue("Attributes", out string attr) && attr.StartsWith("D")) isDir = true;
                long.TryParse(d.TryGetValue("Size", out string sz) ? sz : "0", out long size);
                long.TryParse(d.TryGetValue("Packed Size", out string psz) ? psz : "0", out long packed);
                DateTime? mod = null;
                if (d.TryGetValue("Modified", out string ms) && DateTime.TryParse(ms, out DateTime dt)) mod = dt;
                if (d.TryGetValue("Encrypted", out string enc) && enc == "+") listing.Encrypted = true;
                var e = new ArchiveEntry
                {
                    FullPath = p,
                    Name = p.Contains("/") ? p.Substring(p.LastIndexOf('/') + 1) : p,
                    IsDirectory = isDir,
                    Size = size,
                    PackedSize = packed,
                    Modified = mod,
                    Attributes = attr
                };
                if (seen.Add(e.FullPath))
                {
                    listing.Entries.Add(e);
                    if (isDir) listing.FolderCount++;
                    else { listing.FileCount++; listing.TotalSize += size; listing.TotalPacked += packed; }
                }
            }
            // 补全缺失的目录项，保证路径可逐级浏览
            var all = new List<ArchiveEntry>(listing.Entries);
            var present = new HashSet<string>(listing.Entries.Select(e => e.FullPath.TrimEnd('/')), StringComparer.OrdinalIgnoreCase);
            foreach (var e in listing.Entries)
            {
                string[] parts = e.FullPath.Split('/');
                string acc = null;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    acc = acc == null ? parts[i] : acc + "/" + parts[i];
                    if (present.Add(acc))
                    {
                        all.Add(new ArchiveEntry { FullPath = acc, Name = parts[i], IsDirectory = true, Modified = null });
                        listing.FolderCount++;
                    }
                }
            }
            listing.Entries = all;
            if (listing.PhysicalSize == 0 && File.Exists(archivePath))
            {
                try { listing.PhysicalSize = new FileInfo(archivePath).Length; } catch { }
            }
            return listing;
        }

        public static bool CanOpenListing(string archivePath)
        {
            if (!File.Exists(archivePath)) return false;
            try
            {
                var l = ListArchive(archivePath);
                return l.Entries.Count > 0 || l.Format != null;
            }
            catch { return false; }
        }

        public static List<string> BuildCompressSteps(CompressOptions o, out string cleanupTemp)
        {
            cleanupTemp = null;
            var steps = new List<string>();
            string fmt = (o.Format ?? "7z").ToLowerInvariant();
            string outPath = o.ArchivePath;
            string level = "-mx=" + Math.Max(0, Math.Min(9, o.Level));
            string tSwitch;
            bool twoStep = fmt == "tar.gz" || fmt == "xz" || fmt == "bz2";
            string tarPath = null;
            if (twoStep)
            {
                string dir = Path.GetDirectoryName(outPath);
                if (string.IsNullOrEmpty(dir)) dir = ".";
                string tempDir = Path.Combine(dir, ".simplezip-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string name = Path.GetFileName(outPath);
                string lowerName = name.ToLowerInvariant();
                string stem;
                if (lowerName.EndsWith(".tar.gz")) stem = name.Substring(0, name.Length - 7);
                else if (lowerName.EndsWith(".tgz")) stem = name.Substring(0, name.Length - 4);
                else if (lowerName.EndsWith(".tar.bz2")) stem = name.Substring(0, name.Length - 8);
                else if (lowerName.EndsWith(".tar.xz")) stem = name.Substring(0, name.Length - 7);
                else stem = Path.GetFileNameWithoutExtension(name);
                if (string.IsNullOrEmpty(stem)) stem = "archive";
                tarPath = Path.Combine(tempDir, stem + ".tar");
                try { Directory.CreateDirectory(tempDir); } catch { }
                cleanupTemp = tempDir;
                tSwitch = "-ttar";
            }
            else
            {
                tSwitch = "-t" + (fmt == "7z" ? "7z" : fmt);
            }
            string inputs = string.Join(" ", o.Inputs.Select(QuoteArg));
            IEnumerable<string> excludeSource;
            if (o.ExcludeItems != null && o.ExcludeItems.Count > 0)
                excludeSource = o.ExcludeItems;
            else
                excludeSource = (o.ExcludePatterns ?? "").Split(new[] { ';', ',', '|' }, StringSplitOptions.RemoveEmptyEntries);
            var seenExcludes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var common = excludeSource.Select(s => (s ?? "").Trim()).Where(s => s.Length > 0 && seenExcludes.Add(s))
                .Select(s => "-x!" + QuoteArg(s));
            string commonStr = string.Join(" ", common);
            string threads = string.IsNullOrWhiteSpace(o.ThreadCount) ? "" : " -mmt=" + o.ThreadCount.Trim();
            string extra = "";
            if (fmt == "7z")
            {
                if (!string.IsNullOrWhiteSpace(o.DictionarySize)) extra += " -md=" + o.DictionarySize.Trim();
                if (!string.IsNullOrWhiteSpace(o.WordSize)) extra += " -mfb=" + o.WordSize.Trim();
            }
            if (o.DeleteSource) extra += " -sdel";
            string pwd = string.IsNullOrEmpty(o.Password) ? "" : " -p" + QuoteArg(o.Password);

            if (twoStep)
            {
                // 第一步：TAR 打包
                string step1 = "-sccUTF-8 a " + tSwitch + " -bsp1 " + QuoteArg(tarPath) + " " + inputs + (commonStr.Length > 0 ? " " + commonStr : "") + " --";
                // 第二步：压缩为 gzip/xz/bzip2
                string sub = fmt == "tar.gz" ? "gzip" : (fmt == "bz2" ? "bzip2" : fmt);
                string step2 = "-sccUTF-8 a -t" + sub + " -mx=" + Math.Max(0, Math.Min(9, o.Level)) + " -bsp1 " + pwd + (o.DeleteSource ? " -sdel" : "") + " " + QuoteArg(outPath) + " " + QuoteArg(tarPath) + " --";
                steps.Add(step1);
                steps.Add(step2);
                return steps;
            }

            string cmd = "a";
            string method = "";
            if (fmt == "zip")
            {
                method = (o.Level <= 0 ? " -mm=Copy" : " -mm=Deflate");
                if (!string.IsNullOrEmpty(o.Password)) method += " -mem=AES256";
            }
            if (fmt == "7z" && !string.IsNullOrEmpty(o.Password)) method += " -mhe=on";
            string update = "";
            if (o.UpdateMode == "onlynew") update = " -ur2x1y1z1w1";
            string addExt = o.AddExtension ? " -saa" : " -sae";
            string step = "-sccUTF-8 " + cmd + " " + tSwitch + " " + level + method + threads + extra + pwd + addExt + update +
                          (commonStr.Length > 0 ? " " + commonStr : "") + " -bsp1 -- " + QuoteArg(outPath) + " " + inputs;
            steps.Add(step);
            return steps;
        }

        /// <summary>计算压缩输入的公共父目录（与 PrepareCompress 的相对路径根目录保持一致）。</summary>
        public static string GetCompressionRoot(IEnumerable<string> inputs)
        {
            var parents = new List<string>();
            foreach (string raw in inputs ?? Enumerable.Empty<string>())
            {
                try
                {
                    string p = Path.GetFullPath((raw ?? "").Trim('"'));
                    if (!File.Exists(p) && !Directory.Exists(p)) continue;
                    string d = Directory.Exists(p) ? Path.GetDirectoryName(p.TrimEnd('\\')) : Path.GetDirectoryName(p);
                    if (!string.IsNullOrEmpty(d)) parents.Add(d);
                }
                catch { }
            }
            return CommonDirectory(parents);
        }

        private static string CommonDirectory(IEnumerable<string> dirs)
        {
            var list = dirs.Where(d => !string.IsNullOrEmpty(d)).Select(d => d.TrimEnd('\\')).ToList();
            if (list.Count == 0) return null;
            string[] first = list[0].Split('\\');
            int commonLen = first.Length;
            for (int i = 1; i < list.Count; i++)
            {
                string[] parts = list[i].Split('\\');
                int n = Math.Min(commonLen, parts.Length);
                int j = 0;
                while (j < n && string.Equals(first[j], parts[j], StringComparison.OrdinalIgnoreCase)) j++;
                commonLen = j;
            }
            if (commonLen == 0) return null;
            string result = string.Join("\\", first.Take(commonLen));
            if (result.Length == 2 && result[1] == ':') result += "\\";
            return result;
        }

        /// <summary>整理压缩输入：切换到公共父目录并改用相对路径，避免压缩包内出现完整路径。</summary>
        public static PreparedJob PrepareCompress(CompressOptions o)
        {
            var job = new PreparedJob();
            var full = new List<string>();
            foreach (string raw in o.Inputs ?? new List<string>())
            {
                try
                {
                    string p = Path.GetFullPath(raw.Trim('"'));
                    if (File.Exists(p) || Directory.Exists(p)) full.Add(p);
                }
                catch { }
            }
            if (full.Count == 0) { o.Inputs = full; job.Steps = BuildCompressSteps(o, out string t0); job.CleanupTemp = t0; return job; }
            var parents = new List<string>();
            foreach (string p in full)
            {
                if (Directory.Exists(p))
                {
                    string d = Path.GetDirectoryName(p.TrimEnd('\\'));
                    if (!string.IsNullOrEmpty(d)) parents.Add(d);
                }
                else
                {
                    string d = Path.GetDirectoryName(p);
                    if (!string.IsNullOrEmpty(d)) parents.Add(d);
                }
            }
            string common = CommonDirectory(parents);
            List<string> rel = full;
            if (!string.IsNullOrEmpty(common) &&
                full.All(p => p.StartsWith(common.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                string prefix = common.TrimEnd('\\') + "\\";
                rel = full.Select(p => p.Substring(prefix.Length)).ToList();
                o.WorkingDirectory = common;
            }
            o.Inputs = rel;
            job.WorkingDirectory = o.WorkingDirectory;
            job.TotalBytes = full.Sum(p =>
            {
                try
                {
                    if (File.Exists(p)) return new FileInfo(p).Length;
                    if (Directory.Exists(p)) return Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
                }
                catch { }
                return 0L;
            });
            job.Steps = BuildCompressSteps(o, out string temp);
            job.CleanupTemp = temp;
            return job;
        }

        public static List<string> BuildExtractSteps(ExtractOptions o, OverwritePolicy effectiveOverwrite)
        {
            var steps = new List<string>();
            string ow = "-aoa";
            switch (effectiveOverwrite)
            {
                case OverwritePolicy.OverwriteAll: ow = "-aoa"; break;
                case OverwritePolicy.SkipExisting: ow = "-aos"; break;
                case OverwritePolicy.AutoRename: ow = "-aou"; break;
                default: ow = "-aoa"; break;
            }
            string mode = o.KeepPaths ? "x" : "e";
            string pwd = string.IsNullOrEmpty(o.Password) ? "" : " -p" + QuoteArg(o.Password);
            string outDir = o.OutputFolder ?? ".";
            foreach (string arc in o.Archives)
            {
                string step = "-sccUTF-8 " + mode + " -y " + ow + " -bsp1" + pwd + " -o" + QuoteArg(outDir) + " -snz -- " + QuoteArg(arc);
                steps.Add(step);
            }
            if (steps.Count == 0) steps.Add("-sccUTF-8 x -y " + ow + " -bsp1 --");
            return steps;
        }

        public static long EstimateInputSize(IEnumerable<string> inputs)
        {
            long total = 0;
            foreach (string path in inputs)
            {
                try
                {
                    if (File.Exists(path)) total += new FileInfo(path).Length;
                    else if (Directory.Exists(path))
                    {
                        foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        {
                            try { total += new FileInfo(f).Length; } catch { }
                        }
                    }
                }
                catch { }
            }
            return total;
        }

        public static long EstimateExtractSize(IEnumerable<string> archives)
        {
            long total = 0;
            foreach (string arc in archives)
            {
                try
                {
                    var l = ListArchive(arc);
                    total += l.TotalSize;
                }
                catch { }
            }
            return total;
        }
    }

    /// <summary>顺序执行一个或多个 7z 步骤，报告进度并支持暂停/取消。</summary>
    public class SevenZipJob
    {
        private readonly List<string> _steps;
        private readonly long _totalBytes;
        private readonly List<string> _stepTotals; // 每步字节估算，null 表示未知
        private readonly string _cleanupTemp;
        private readonly string _workingDirectory;
        private Process _proc;
        private volatile bool _cancel;
        private volatile bool _paused;
        private readonly ManualResetEventSlim _done = new ManualResetEventSlim(false);

        public event Action<int, string> ProgressChanged;
        public event Action<JobResult> Completed;
        public JobResult Result { get; private set; }
        private int _started;

        [DllImport("ntdll.dll")]
        private static extern int NtSuspendProcess(IntPtr processHandle);
        [DllImport("ntdll.dll")]
        private static extern int NtResumeProcess(IntPtr processHandle);

        private readonly StringBuilder _output = new StringBuilder();
        private readonly StringBuilder _errorOut = new StringBuilder();
        private readonly Stopwatch _sw = new Stopwatch();
        private long _pausedMs;
        private long _pauseStart;
        private int _lastPercent = -1;
        private int _lastLoggedPercent = -1;
        private int _progressUpdates;
        private readonly int _basePercent;
        private readonly int _spanPercent;

        public SevenZipJob(List<string> steps, long totalBytes, string cleanupTemp = null, List<string> stepTotals = null, string workingDirectory = null)
        {
            _steps = steps ?? new List<string>();
            _totalBytes = totalBytes;
            _cleanupTemp = cleanupTemp;
            _stepTotals = stepTotals;
            _workingDirectory = workingDirectory;
            _basePercent = 0;
            _spanPercent = 100;
        }

        public bool IsPaused { get { return _paused; } }

        public void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            // 使用独立后台线程执行任务，避免线程池饥饿导致完成回调延迟或卡住
            var thread = new Thread(Run) { IsBackground = true, Name = "SimpleZipJob" };
            thread.Start();
        }

        public void TogglePause()
        {
            if (_proc == null) return;
            try
            {
                if (!_paused)
                {
                    if (NtSuspendProcess(_proc.Handle) == 0)
                    {
                        _paused = true;
                        _pauseStart = _sw.ElapsedMilliseconds;
                    }
                }
                else
                {
                    if (NtResumeProcess(_proc.Handle) == 0)
                    {
                        _paused = false;
                        _pausedMs += _sw.ElapsedMilliseconds - _pauseStart;
                    }
                }
            }
            catch { }
        }

        public void Cancel()
        {
            _cancel = true;
            try
            {
                var p = _proc;
                if (p != null && !p.HasExited)
                {
                    if (_paused) { try { NtResumeProcess(p.Handle); } catch { } _paused = false; }
                    p.Kill();
                }
            }
            catch { }
        }

        public void Wait()
        {
            _done.Wait();
        }

        private void Run()
        {
            var result = new JobResult();
            _sw.Start();
            int exitCode = 0;
            bool ok = true;
            string error = null;
            Logger.Info("7z 任务开始: steps=" + _steps.Count + " totalBytes=" + _totalBytes +
                        " workDir=[" + (_workingDirectory ?? Settings.EngineDir) + "] cleanup=[" + (_cleanupTemp ?? "") + "]");
            try
            {
                for (int si = 0; si < _steps.Count && ok && !_cancel; si++)
                {
                    string step = _steps[si];
                    string stepTotalStr = null;
                    if (_stepTotals != null && si < _stepTotals.Count) stepTotalStr = _stepTotals[si];
                    Logger.Info("7z 步骤 " + (si + 1) + "/" + _steps.Count + " 开始: " + Logger.Redact(step));
                    var stepSw = Stopwatch.StartNew();
                    ok = RunStep(step, si, out exitCode, out error);
                    Logger.Info("7z 步骤 " + (si + 1) + "/" + _steps.Count + " 结束: exitCode=" + exitCode +
                                " elapsed_ms=" + stepSw.ElapsedMilliseconds + " ok=" + ok +
                                (string.IsNullOrEmpty(error) ? "" : " error=" + error));
                    if (!ok) break;
                }
            }
            catch (Exception ex)
            {
                ok = false;
                error = ex.Message;
                Logger.Error("7z 任务执行异常", ex);
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrEmpty(_cleanupTemp))
                    {
                        if (Directory.Exists(_cleanupTemp)) Directory.Delete(_cleanupTemp, true);
                        else if (File.Exists(_cleanupTemp)) File.Delete(_cleanupTemp);
                    }
                }
                catch (Exception cex) { Logger.Warn("7z 清理临时目录失败: " + _cleanupTemp + " err=" + cex.Message); }
                _sw.Stop();
            }
            result.Success = ok && !_cancel && exitCode == 0;
            result.Cancelled = _cancel;
            result.ExitCode = exitCode;
            result.Error = error;
            result.Output = _output.ToString();
            if (_cancel) result.Success = false;
            Result = result;
            try
            {
                string errOut;
                lock (_errorOut) errOut = _errorOut.ToString();
                string summary = "7z 任务结束: success=" + result.Success + " cancelled=" + result.Cancelled +
                                 " exitCode=" + result.ExitCode + " elapsed_ms=" + _sw.ElapsedMilliseconds +
                                 " progressUpdates=" + _progressUpdates + " lastPercent=" + _lastPercent +
                                 (string.IsNullOrEmpty(result.Error) ? "" : " error=" + result.Error);
                if (!result.Success)
                {
                    string detail = !string.IsNullOrWhiteSpace(errOut) ? errOut : (_output.ToString());
                    Logger.Error(summary + "\n错误输出:\n" + (string.IsNullOrWhiteSpace(detail) ? "（无）" : SevenZip.Tail(detail, 4000)));
                }
                else
                {
                    Logger.Info(summary);
                }
            }
            catch { }
            // 只有成功时才将进度补到 100%；失败/取消保留最后真实进度
            if (result.Success)
            {
                Logger.Info("7z 进度: 完成 mapped=100%");
                try { ProgressChanged?.Invoke(100, ""); } catch { }
            }
            // 先释放等待方，再通知订阅方：订阅方即使阻塞也不会卡住任务收尾/关闭窗口
            _done.Set();
            try { Completed?.Invoke(result); } catch { }
        }

        private bool RunStep(string args, int stepIndex, out int exitCode, out string error)
        {
            exitCode = -1;
            error = null;
            var psi = new ProcessStartInfo(Settings.SevenZipExe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = !string.IsNullOrEmpty(_workingDirectory) && Directory.Exists(_workingDirectory) ? _workingDirectory : Settings.EngineDir
            };
            using (var proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    try { HandleLine(e.Data, stepIndex, false); } catch { }
                };
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    try { lock (_errorOut) { if (_errorOut.Length < 4000) _errorOut.AppendLine(e.Data); } } catch { }
                    try { HandleLine(e.Data, stepIndex, true); } catch { }
                };
                try
                {
                    proc.Start();
                    _proc = proc;
                    if (_paused) { try { NtSuspendProcess(proc.Handle); } catch { } }
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    // 无参 WaitForExit 会等待 stdout/stderr 异步读取全部排空，避免残留读取线程与文件锁
                    proc.WaitForExit();
                    exitCode = proc.ExitCode;
                }
                finally
                {
                    _proc = null;
                }
            }
            if (_cancel) { error = "已取消"; return false; }
            if (exitCode != 0)
            {
                string err;
                lock (_errorOut) err = _errorOut.ToString();
                if (string.IsNullOrWhiteSpace(err)) err = _output.ToString();
                var lines = (err ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(l => !l.TrimStart().StartsWith("%")).ToArray();
                string tail = string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 8)));
                if (string.IsNullOrWhiteSpace(tail)) tail = "7z 退出码 " + exitCode;
                error = tail.Trim();
                return false;
            }
            return true;
        }

        private static readonly Regex PctRegex = new Regex(@"^\s*(\d{1,3})%", RegexOptions.Compiled);

        private void HandleLine(string line, int stepIndex, bool isErr)
        {
            if (!isErr)
            {
                lock (_output) { if (_output.Length < 4000) _output.AppendLine(line); }
            }
            var m = PctRegex.Match(line);
            if (!m.Success) return;
            int.TryParse(m.Groups[1].Value, out int pct);
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            string file = "";
            int dash = line.IndexOf(" - ", StringComparison.Ordinal);
            if (dash >= 0) file = line.Substring(dash + 3).Trim();
            int plus = line.IndexOf(" + ", StringComparison.Ordinal);
            if (dash < 0 && plus >= 0) file = line.Substring(plus + 3).Trim();
            int stepBase = stepIndex * 100 / Math.Max(1, _steps.Count);
            int stepSpan = 100 / Math.Max(1, _steps.Count);
            int mapped = stepBase + (int)((long)pct * stepSpan / 100);
            if (mapped > 100) mapped = 100;
            if (mapped >= _lastPercent)
            {
                _lastPercent = mapped;
                _progressUpdates++;
                if (_lastLoggedPercent < 0 || mapped >= _lastLoggedPercent + 10 || mapped >= 100)
                {
                    _lastLoggedPercent = mapped;
                    Logger.Info("7z 进度: step=" + (stepIndex + 1) + "/" + _steps.Count + " raw=" + pct + "% mapped=" + mapped + "%" +
                                (string.IsNullOrEmpty(file) ? "" : " file=" + file));
                }
                try { ProgressChanged?.Invoke(mapped, file); } catch { }
            }
        }

        /// <summary>当前耗时（扣除暂停时间）。</summary>
        public TimeSpan ActiveElapsed
        {
            get
            {
                long ms = _sw.ElapsedMilliseconds - _pausedMs;
                if (_paused && _pauseStart > 0) ms -= (_sw.ElapsedMilliseconds - _pauseStart);
                if (ms < 0) ms = 0;
                return TimeSpan.FromMilliseconds(ms);
            }
        }
    }
}