using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace SimpleZip.Services
{
    /// <summary>解析 Shell 扩展（7-zip.dll）传入的 7zG/7zFM 风格命令行。</summary>
    public static class ShellCli
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenFileMapping(uint dwDesiredAccess, bool bInheritHandle, string lpName);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);
        [DllImport("kernel32.dll")]
        private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        private const uint FILE_MAP_READ = 0x0004;

        public static List<string> ReadSharedMap(string spec)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(spec)) return result;
            string[] parts = spec.Split(':');
            if (parts.Length < 2) return result;
            string name = parts[0];
            long totalSize = 0;
            long.TryParse(parts[1], out totalSize);
            IntPtr h = IntPtr.Zero, view = IntPtr.Zero;
            try
            {
                h = OpenFileMapping(FILE_MAP_READ, false, name);
                if (h == IntPtr.Zero) return result;
                view = MapViewOfFile(h, FILE_MAP_READ, 0, 0, new UIntPtr((uint)Math.Max(0, totalSize)));
                if (view == IntPtr.Zero) return result;
                int bytes = (int)totalSize;
                if (bytes <= 2) return result;
                var sb = new StringBuilder();
                for (int off = 2; off + 1 < bytes; off += 2)
                {
                    char c = (char)Marshal.ReadInt16(view, off);
                    if (c == '\0')
                    {
                        if (sb.Length > 0) { result.Add(sb.ToString()); sb.Clear(); }
                        // 连续两个结束符表示列表结束
                        if (off + 3 < bytes)
                        {
                            char next = (char)Marshal.ReadInt16(view, off + 2);
                            if (next == '\0') break;
                        }
                        else break;
                    }
                    else sb.Append(c);
                }
                if (sb.Length > 0) result.Add(sb.ToString());
            }
            catch { }
            finally
            {
                if (view != IntPtr.Zero) UnmapViewOfFile(view);
                if (h != IntPtr.Zero) CloseHandle(h);
            }
            return result;
        }

        public static bool LooksLikeShellCommand(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            string first = args[0].Trim();
            if (first == "a" || first == "x" || first == "e" || first == "t" || first == "h" || first == "b" || first == "l" || first == "u") return true;
            if (first.StartsWith("-i#") || first.StartsWith("-ai#")) return true;
            return false;
        }

        /// <summary>
        /// 标准 e.Args 在 -o"D:\dir\" 这类尾反斜杠引号下会被 Windows 解析规则并成一个参数；
        /// Shell 命令改用原始命令行重新拆分，引号只作为分隔符、反斜杠保持字面值。
        /// </summary>
        public static string[] NormalizeShellArgs(string[] args)
        {
            if (args == null) return new string[0];
            if (!LooksLikeShellCommand(args)) return args;
            try
            {
                string raw = StripExecutablePart(Environment.CommandLine ?? "");
                var parsed = SplitRawArgs(raw);
                if (parsed.Length > 0 && LooksLikeShellCommand(parsed)) return parsed;
            }
            catch { }
            return args;
        }

        private static string StripExecutablePart(string raw)
        {
            raw = (raw ?? "").TrimStart();
            if (raw.Length == 0) return raw;
            if (raw[0] == '"')
            {
                int end = raw.IndexOf('"', 1);
                return end > 0 ? raw.Substring(end + 1).TrimStart() : raw;
            }
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.IsNullOrEmpty(exe) && raw.StartsWith(exe, StringComparison.OrdinalIgnoreCase))
                    return raw.Substring(exe.Length).TrimStart();
            }
            catch { }
            int sp = raw.IndexOfAny(new[] { ' ', '\t' });
            return sp >= 0 ? raw.Substring(sp + 1).TrimStart() : "";
        }

        /// <summary>拆分 Shell 扩展构造的命令行：引号内可含空格，反斜杠一律按普通字符处理。</summary>
        public static string[] SplitRawArgs(string commandLine)
        {
            var list = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false, hasToken = false;
            foreach (char c in commandLine ?? "")
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    hasToken = true;
                    continue;
                }
                if (!inQuotes && char.IsWhiteSpace(c))
                {
                    if (hasToken) { list.Add(sb.ToString()); sb.Clear(); hasToken = false; }
                    continue;
                }
                sb.Append(c);
                hasToken = true;
            }
            if (hasToken) list.Add(sb.ToString());
            return list.ToArray();
        }

        /// <summary>规范化 -o 目标目录：去掉引号与末尾多余反斜杠，保留盘符根目录（如 C:\）。</summary>
        public static string NormalizeOutFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            string p = path.Trim();
            if (p.Length >= 2 && p[0] == '"' && p[p.Length - 1] == '"')
                p = p.Substring(1, p.Length - 2).Trim();
            if (p.Length == 0) return p;
            try
            {
                string root = Path.GetPathRoot(p);
                if (!string.IsNullOrEmpty(root))
                {
                    string trimmed = p.TrimEnd('\\', '/');
                    string rootTrim = root.TrimEnd('\\', '/');
                    if (trimmed.Length == rootTrim.Length && string.Equals(trimmed, rootTrim, StringComparison.OrdinalIgnoreCase))
                        return root.EndsWith("\\", StringComparison.Ordinal) || root.EndsWith("/", StringComparison.Ordinal)
                            ? root
                            : p;
                }
            }
            catch { }
            return p.TrimEnd('\\', '/');
        }

        private static string StripExt(string name)
        {
            string l = name.ToLowerInvariant();
            foreach (string e in new[] { ".tar.gz", ".tgz", ".tar.bz2", ".tbz2", ".tbz", ".tar.xz", ".txz", ".7z", ".zip", ".rar", ".tar", ".gz", ".bz2", ".xz" })
                if (l.EndsWith(e)) return name.Substring(0, name.Length - e.Length);
            return Path.GetFileNameWithoutExtension(name);
        }

        public static int Run(string[] args, Window owner = null)
        {
            string cmd = args[0].Trim();
            bool showDialog = false, addExt = false, noArcName = false, hashMode = false;
            string type = null, outFolder = null, password = null, scrc = null, levelStr = null;
            var fromMap = new List<string>();
            var positional = new List<string>();
            bool afterDash = false;

            for (int i = 0; i < args.Length; i++)
            {
                string tok = args[i];
                if (i == 0) continue;
                if (!afterDash)
                {
                    if (tok == "--") { afterDash = true; continue; }
                    if (tok.StartsWith("-i#") || tok.StartsWith("-ai#"))
                    {
                        int hash = tok.IndexOf('#');
                        fromMap.AddRange(ReadSharedMap(tok.Substring(hash + 1)));
                        continue;
                    }
                    if (tok == "-ad") { showDialog = true; continue; }
                    if (tok == "-an") { noArcName = true; continue; }
                    if (tok == "-saa") { addExt = true; continue; }
                    if (tok == "-sae") { addExt = false; continue; }
                    if (tok == "-thash" || tok == "-t#") { hashMode = true; continue; }
                    if (tok.StartsWith("-t") && tok.Length > 2) { type = tok.Substring(2); if (type == "hash") hashMode = true; continue; }
                    if (tok == "-t" && i + 1 < args.Length) { type = args[++i]; if (type == "hash") hashMode = true; continue; }
                    if (tok == "-o" && i + 1 < args.Length) { outFolder = args[++i]; continue; }
                    if (tok.StartsWith("-o") && tok.Length > 2) { outFolder = tok.Substring(2); continue; }
                    if (tok.StartsWith("-p") && tok.Length > 2) { password = tok.Substring(2); continue; }
                    if (tok.StartsWith("-scrc") && tok.Length > 5) { scrc = tok.Substring(5); continue; }
                    if (tok.StartsWith("-mx")) { levelStr = tok.Substring(3).TrimStart('='); continue; }
                    if (tok.StartsWith("-")) continue; // -slp / -seml. / -spe / -snzN / -bsp1 等忽略
                    positional.Add(tok);
                    continue;
                }
                positional.Add(tok);
            }

            if (!string.IsNullOrEmpty(outFolder)) outFolder = NormalizeOutFolder(outFolder);
            var inputs = fromMap.Count > 0 ? fromMap : new List<string>();
            string archiveArg = positional.Count > 0 ? positional[0] : null;
            if (fromMap.Count == 0 && positional.Count > 1) inputs.AddRange(positional.Skip(1));

            try
            {
                switch (cmd)
                {
                    case "a":
                        return RunCompress(inputs, archiveArg, type, showDialog, addExt, noArcName, password, levelStr, hashMode);
                    case "x":
                    case "e":
                        return RunExtract(inputs.Count > 0 ? inputs : positional, outFolder, showDialog, password, cmd == "e");
                    case "t":
                        return RunTest(inputs.Count > 0 ? inputs : positional, showDialog);
                    case "h":
                        return RunHash(inputs.Count > 0 ? inputs : positional, scrc);
                    case "l":
                        return 0;
                    default:
                        return 2;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "操作失败：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        private static int RunCompress(List<string> inputs, string archiveArg, string type, bool showDialog, bool addExt, bool noArcName, string password, string level, bool hashMode)
        {
            inputs = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (hashMode)
            {
                // 7z a -thash 输出校验文件：直接调用 7z 执行
                string outFile = archiveArg ?? Path.Combine(inputs.Count > 0 ? Path.GetDirectoryName(inputs[0]) ?? "." : ".", "checksums.sha256");
                var args = new List<string> { "-sccUTF-8", "a", "-thash", "-bsp1" };
                args.Add("--"); args.Add(outFile); args.AddRange(inputs);
                if (JobRunner.Headless)
                {
                    try { SevenZip.RunCapture(args, 300000); return 0; }
                    catch { return 1; }
                }
                var win0 = new ProgressWindow("正在计算校验值 " + Path.GetFileName(outFile), "正在生成校验文件...", new List<string> { string.Join(" ", args.Select(SevenZip.QuoteArg)) }, SevenZip.EstimateInputSize(inputs), null, Path.GetDirectoryName(outFile), true, null);
                win0.ShowDialog();
                return win0.Result != null && win0.Result.Success ? 0 : 1;
            }
            if (inputs.Count == 0)
            {
                if (!JobRunner.Headless)
                    MessageBox.Show("没有可压缩的文件或文件夹。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return 2;
            }
            string fmt = (type ?? "").ToLowerInvariant();
            if (fmt == "gzip" || fmt == "tgz") fmt = "tar.gz";
            if (string.IsNullOrEmpty(fmt))
            {
                if (!string.IsNullOrEmpty(archiveArg) && ArchiveTypes.IsArchive(archiveArg)) fmt = SevenZip.FormatFromExtension(archiveArg);
                else fmt = showDialog ? Settings.DefaultFormat : "7z";
            }
            string archivePath = archiveArg;
            if (addExt && !string.IsNullOrEmpty(archivePath))
            {
                string l = archivePath.ToLowerInvariant();
                if (!(l.EndsWith(".7z") || l.EndsWith(".zip") || l.EndsWith(".tar") || l.EndsWith(".tar.gz") || l.EndsWith(".tgz") || l.EndsWith(".xz") || l.EndsWith(".bz2")))
                    archivePath += SevenZip.FormatExt(fmt);
            }
            if (string.IsNullOrEmpty(archivePath))
            {
                string dir = inputs.Count > 0 ? (Directory.Exists(inputs[0]) ? Path.GetDirectoryName(inputs[0].TrimEnd('\\')) : Path.GetDirectoryName(inputs[0])) : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string baseName = inputs.Count == 1 ? Path.GetFileName(inputs[0].TrimEnd('\\')) : Path.GetFileName(dir.TrimEnd('\\'));
                if (inputs.Count == 1 && File.Exists(inputs[0])) baseName = Path.GetFileNameWithoutExtension(inputs[0]);
                archivePath = Path.Combine(dir, (string.IsNullOrEmpty(baseName) ? "压缩包" : baseName) + SevenZip.FormatExt(fmt));
            }

            if (showDialog && !JobRunner.Headless)
            {
                var dlg = new CompressDialog(inputs, archivePath, fmt);
                if (dlg.ShowDialog() == true && dlg.ResultOptions != null)
                {
                    var res = JobRunner.RunCompress(null, dlg.ResultOptions);
                    return res != null && res.Success ? 0 : 1;
                }
                return 0;
            }
            else
            {
                int lv = 5;
                int.TryParse(level, out lv);
                var opt = new CompressOptions
                {
                    ArchivePath = archivePath,
                    Format = fmt,
                    Level = lv >= 0 && lv <= 9 ? lv : 5,
                    UpdateMode = "add",
                    Password = string.IsNullOrEmpty(password) ? null : password,
                    Inputs = inputs
                };
                var res = JobRunner.RunCompress(null, opt);
                return res != null && res.Success ? 0 : 1;
            }
        }

        private static int RunExtract(List<string> archives, string outFolder, bool showDialog, string password, bool flat)
        {
            archives = archives.Where(a => !string.IsNullOrEmpty(a)).ToList();
            if (archives.Count == 0)
            {
                if (JobRunner.Headless)
                {
                    try { Console.Error.WriteLine("没有可解压的压缩包。"); } catch { }
                }
                else
                {
                    MessageBox.Show("没有可解压的压缩包。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return 2;
            }
            string target = !string.IsNullOrWhiteSpace(outFolder)
                ? outFolder
                : Path.Combine(Path.GetDirectoryName(archives[0]) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StripExt(Path.GetFileName(archives[0])));

            if (showDialog && !JobRunner.Headless)
            {
                var dlg = new ExtractDialog(archives, outFolder);
                if (dlg.ShowDialog() == true && dlg.ResultOptions != null)
                {
                    var res = JobRunner.RunExtract(null, dlg.ResultOptions);
                    return res != null && res.Success ? 0 : 1;
                }
                return 0;
            }
            else
            {
                string archiveDir = Path.GetDirectoryName(archives[0]) ?? Environment.CurrentDirectory;
                if (string.IsNullOrWhiteSpace(outFolder))
                {
                    // “解压到当前文件夹”：解压到压缩包所在目录
                    target = archiveDir;
                }
                if (!ConfirmOneClickExtract(archives, target, archiveDir))
                    return 0;
                var opt = new ExtractOptions
                {
                    Archives = archives,
                    OutputFolder = target,
                    Overwrite = OverwritePolicy.Ask,
                    KeepPaths = !flat,
                    Password = string.IsNullOrEmpty(password) ? null : password,
                    OpenFolderAfter = false
                };
                var res = JobRunner.RunExtract(null, opt);
                return res != null && res.Success ? 0 : 1;
            }
        }

        /// <summary>
        /// 一键解压前探测：包内文件数超过 5 个时确认；解压后 >20GB，或 >4GB 且压缩比 >100:1 时按可疑压缩包炸弹额外确认。
        /// </summary>
        private static bool ConfirmOneClickExtract(List<string> archives, string target, string archiveDir)
        {
            const int countThreshold = 5;
            const long bombLargeBytes = 4L * 1024 * 1024 * 1024;
            const long bombHugeBytes = 20L * 1024 * 1024 * 1024;
            int totalFiles = 0;
            long totalSize = 0;
            long totalPacked = 0;
            foreach (string arc in archives)
            {
                try
                {
                    var l = SevenZip.ListArchive(arc);
                    totalFiles += l.FileCount;
                    totalSize += l.TotalSize;
                    long packed = l.TotalPacked > 0 ? l.TotalPacked : l.PhysicalSize;
                    if (packed <= 0 && File.Exists(arc))
                    {
                        try { packed = new FileInfo(arc).Length; } catch { }
                    }
                    totalPacked += Math.Max(0, packed);
                }
                catch { }
            }
            double ratio = totalPacked > 0 ? (double)totalSize / totalPacked : 0;
            bool highRatio = totalSize > bombLargeBytes && ratio > 100.0;
            bool huge = totalSize > bombHugeBytes;
            bool bomb = highRatio || huge;
            bool tooMany = totalFiles > countThreshold;
            if (!tooMany && !bomb) return true;
            if (JobRunner.Headless) return true;

            string dest;
            try
            {
                string t = Path.GetFullPath(target).TrimEnd('\\');
                string d = Path.GetFullPath(archiveDir).TrimEnd('\\');
                dest = string.Equals(t, d, StringComparison.OrdinalIgnoreCase) ? "当前文件夹" : ("目标文件夹“" + target.TrimEnd('\\') + "”");
            }
            catch { dest = "目标文件夹“" + (target ?? "") + "”"; }

            string sizeText = totalSize > 0 ? ProgressWindow.FormatBytes(totalSize) : null;
            string msg;
            if (tooMany)
            {
                msg = "压缩包包含 " + totalFiles + " 个文件";
                if (!string.IsNullOrEmpty(sizeText)) msg += "，解压后约 " + sizeText;
                msg += "，将解压到" + dest + "，是否继续？";
            }
            else
            {
                msg = "压缩包解压后约 " + (sizeText ?? "未知大小") + "，将解压到" + dest + "，是否继续？";
            }
            if (bomb)
            {
                var sb = new StringBuilder();
                sb.Append(msg);
                sb.Append("\n\n");
                if (highRatio)
                    sb.Append("该压缩包解压后体积超过 4 GB 且压缩比高于 100:1，可能存在异常。");
                else
                    sb.Append("该压缩包解压后大小超过 20 GB，占用空间较大。");
                sb.Append("请确认来源可信并确保目标磁盘空间充足。");
                msg = sb.ToString();
            }

            var dlg = new SimpleZip.ConfirmDialog("确认解压", msg, "继续解压", "取消");
            return dlg.ShowDialog() == true && dlg.Confirmed;
        }

        private static int RunTest(List<string> archives, bool showDialog)
        {
            archives = archives.Where(File.Exists).ToList();
            if (archives.Count == 0)
            {
                if (!JobRunner.Headless)
                    MessageBox.Show("没有可测试的压缩包。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return 2;
            }
            var res = JobRunner.RunTest(null, archives);
            return res != null && res.Success ? 0 : 1;
        }

        private static int RunHash(List<string> inputs, string scrc)
        {
            inputs = inputs.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (inputs.Count == 0) return 2;
            var args = new List<string> { "-sccUTF-8", "h" };
            if (!string.IsNullOrEmpty(scrc)) args.Add("-scrc" + scrc);
            args.Add("--");
            args.AddRange(inputs);
            string output;
            bool okHash = true;
            try { output = SevenZip.RunCapture(args, 300000); }
            catch (Exception ex) { okHash = false; output = ex.Message; }
            if (JobRunner.Headless)
            {
                try { Console.WriteLine(output ?? ""); } catch { }
                return okHash ? 0 : 1;
            }
            MessageBox.Show(output.Trim(), "校验值", MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }
    }
}