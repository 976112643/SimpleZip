using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace SimpleZip.Services
{
    /// <summary>一键解压确认判定结果。</summary>
    public sealed class OneClickExtractCheck
    {
        public bool IsCurrentFolder { get; set; }
        public int NewTopLevelCount { get; set; }
        public int TotalFiles { get; set; }
        public long TotalSize { get; set; }
        public long TotalPacked { get; set; }
        public double Ratio { get; set; }
        public bool HighRatio { get; set; }
        public bool Huge { get; set; }
        public bool ManyNewTopLevel { get; set; }
        public bool Bomb { get; set; }
        public bool NeedConfirm { get; set; }
    }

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
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenEventW(uint dwDesiredAccess, bool bInheritHandle, string lpName);
        [DllImport("kernel32.dll")]
        private static extern bool SetEvent(IntPtr hEvent);

        private const uint FILE_MAP_READ = 0x0004;
        private const uint EVENT_MODIFY_STATE = 0x0002;
        private static readonly object SharedMapCacheLock = new object();
        private static readonly Dictionary<string, List<string>> SharedMapCache = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        /// <summary>在启动早期预读 -i# / -ai# 共享内存并立即通知命名事件，避免后续主题/窗口初始化延误 Explorer 解阻塞。</summary>
        public static void PreReadSharedMaps(string[] args)
        {
            if (args == null) return;
            var sbRead = new StringBuilder();
            sbRead.Append("ShellCli: PreReadSharedMaps 参数数=").Append(args.Length);
            bool afterDash = false;
            foreach (string tok in args)
            {
                if (tok == "--") { afterDash = true; continue; }
                if (afterDash) continue;
                if (tok != null && (tok.StartsWith("-i#") || tok.StartsWith("-ai#")))
                {
                    int hash = tok.IndexOf('#');
                    if (hash >= 0)
                    {
                        string spec = tok.Substring(hash + 1);
                        sbRead.Append(" ").Append(tok.StartsWith("-ai#") ? "-ai#" : "-i#").Append("=").Append(spec);
                    }
                }
            }
            Logger.Info(sbRead.ToString());
        }

        private static List<string> ReadSharedMapCached(string spec)
        {
            lock (SharedMapCacheLock)
            {
                if (SharedMapCache.TryGetValue(spec ?? "", out var cached))
                {
                    Logger.Info("ShellCli: 共享内存缓存命中 spec=" + spec);
                    return new List<string>(cached);
                }
            }
            var list = ReadSharedMap(spec);
            lock (SharedMapCacheLock) { SharedMapCache[spec ?? ""] = new List<string>(list); }
            return list;
        }

        // 与上游 7-Zip ArchiveCommandLine.cpp 的 CEventSetEnd 相同：读完共享内存（或读取失败）后
        // OpenEventW(EVENT_MODIFY_STATE) + SetEvent，使 Shell 扩展的 InvokeCommand 立即返回。
        private static bool SignalSharedEvent(string eventName, out bool opened)
        {
            opened = false;
            if (string.IsNullOrEmpty(eventName)) return false;
            IntPtr ev = IntPtr.Zero;
            try
            {
                ev = OpenEventW(EVENT_MODIFY_STATE, false, eventName);
                if (ev == IntPtr.Zero)
                {
                    Logger.Warn("ShellCli: OpenEventW 失败 event=[" + eventName + "] err=" + Marshal.GetLastWin32Error());
                    return false;
                }
                opened = true;
                bool ok = SetEvent(ev);
                if (!ok) Logger.Warn("ShellCli: SetEvent 失败 event=[" + eventName + "] err=" + Marshal.GetLastWin32Error());
                return ok;
            }
            catch (Exception ex)
            {
                Logger.Error("ShellCli: 通知共享内存事件异常 event=[" + eventName + "]", ex);
                return false;
            }
            finally
            {
                if (ev != IntPtr.Zero) CloseHandle(ev);
            }
        }

        public static List<string> ReadSharedMap(string spec)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(spec))
            {
                Logger.Warn("ShellCli: 共享内存 spec 为空");
                return result;
            }
            int colon1 = spec.IndexOf(':');
            int colon2 = colon1 >= 0 ? spec.IndexOf(':', colon1 + 1) : -1;
            string mapName = colon1 > 0 ? spec.Substring(0, colon1) : null;
            string sizeText = colon1 >= 0 && colon2 > colon1 ? spec.Substring(colon1 + 1, colon2 - colon1 - 1) : null;
            string eventName = colon2 >= 0 ? spec.Substring(colon2 + 1) : null;
            long totalSize = 0;
            if (!string.IsNullOrEmpty(sizeText)) long.TryParse(sizeText, out totalSize);
            IntPtr h = IntPtr.Zero, view = IntPtr.Zero;
            string readError = null;
            try
            {
                if (string.IsNullOrEmpty(mapName)) { readError = "mapName 为空"; return result; }
                h = OpenFileMapping(FILE_MAP_READ, false, mapName);
                if (h == IntPtr.Zero) { readError = "OpenFileMapping 失败 err=" + Marshal.GetLastWin32Error(); return result; }
                view = MapViewOfFile(h, FILE_MAP_READ, 0, 0, new UIntPtr((uint)Math.Max(0, totalSize)));
                if (view == IntPtr.Zero) { readError = "MapViewOfFile 失败 err=" + Marshal.GetLastWin32Error(); return result; }
                int bytes = (int)totalSize;
                if (bytes <= 2) { readError = "共享内存大小无效: " + bytes; return result; }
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
            catch (Exception ex)
            {
                readError = "读取异常: " + ex.Message;
                Logger.Error("ShellCli: 读取共享内存异常 spec=" + spec, ex);
            }
            finally
            {
                if (view != IntPtr.Zero) UnmapViewOfFile(view);
                if (h != IntPtr.Zero) CloseHandle(h);
                bool opened = false;
                bool signaled = SignalSharedEvent(eventName, out opened);
                string summary = "ShellCli: 共享内存读取 spec=[" + spec + "] paths=" + result.Count +
                                 (result.Count > 0 ? " [" + string.Join(" | ", result) + "]" : "") +
                                 " event=[" + (eventName ?? "") + "] eventOpened=" + opened + " eventSet=" + signaled;
                if (readError != null)
                {
                    Logger.Error(summary + " error=" + readError);
                }
                else
                {
                    Logger.Info(summary);
                }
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

        public static async Task<int> RunAsync(string[] args, Window owner = null)
        {
            if (args == null || args.Length == 0)
            {
                Logger.Warn("ShellCli.RunAsync: 空参数");
                return 2;
            }
            string cmd = args[0].Trim();
            Logger.Info("ShellCli.RunAsync 开始: 参数=" + Logger.Redact(string.Join(" ", args.Select(a => "\"" + (a ?? "") + "\""))));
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
                        fromMap.AddRange(ReadSharedMapCached(tok.Substring(hash + 1)));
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

            Logger.Info("ShellCli 参数解析: cmd=" + cmd + " type=" + (type ?? "") + " showDialog=" + showDialog + " addExt=" + addExt +
                        " noArcName=" + noArcName + " hashMode=" + hashMode + " outFolder=[" + (outFolder ?? "") +
                        "] archiveArg=[" + (archiveArg ?? "") + "] mapInputs=" + fromMap.Count +
                        (fromMap.Count > 0 ? " [" + string.Join(" | ", fromMap) + "]" : "") +
                        " positional=" + positional.Count + " [" + string.Join(" | ", positional) + "] password=" +
                        (string.IsNullOrEmpty(password) ? "无" : "已设置") + " scrc=" + (scrc ?? "") + " level=" + (levelStr ?? ""));

            try
            {
                switch (cmd)
                {
                    case "a":
                        return RunCompress(inputs, archiveArg, type, showDialog, addExt, noArcName, password, levelStr, hashMode);
                    case "x":
                    case "e":
                        return await RunExtractAsync(inputs.Count > 0 ? inputs : positional, outFolder, showDialog, password, cmd == "e");
                    case "t":
                        return RunTest(inputs.Count > 0 ? inputs : positional, showDialog);
                    case "h":
                        return RunHash(inputs.Count > 0 ? inputs : positional, scrc);
                    case "l":
                        return 0;
                    default:
                        Logger.Warn("ShellCli: 未知命令 cmd=" + cmd);
                        return 2;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("ShellCli.RunAsync 异常: cmd=" + cmd + " 参数=" + Logger.Redact(string.Join(" ", args.Select(a => "\"" + (a ?? "") + "\""))), ex);
                if (JobRunner.Headless)
                {
                    try { Console.Error.WriteLine("操作失败：" + ex.Message); } catch { }
                }
                else
                {
                    UiDialogs.Show(owner, "操作失败：\n" + ex.Message, "简单压缩", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                return 1;
            }
        }

        private static int RunCompress(List<string> inputs, string archiveArg, string type, bool showDialog, bool addExt, bool noArcName, string password, string level, bool hashMode)
        {
            Logger.Info("ShellCli.RunCompress: archiveArg=[" + (archiveArg ?? "") + "] type=" + (type ?? "") + " showDialog=" + showDialog +
                        " addExt=" + addExt + " noArcName=" + noArcName + " hashMode=" + hashMode + " level=" + (level ?? "") +
                        " inputs=" + (inputs == null ? 0 : inputs.Count) + " [" + string.Join(" | ", inputs ?? new List<string>()) + "]");
            inputs = (inputs ?? new List<string>()).Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (hashMode)
            {
                // 7z a -thash 输出校验文件：直接调用 7z 执行
                string outFile = archiveArg ?? Path.Combine(inputs.Count > 0 ? Path.GetDirectoryName(inputs[0]) ?? "." : ".", "checksums.sha256");
                var args = new List<string> { "-sccUTF-8", "a", "-thash", "-bsp1" };
                args.Add("--"); args.Add(outFile); args.AddRange(inputs);
                if (JobRunner.Headless)
                {
                    try { SevenZip.RunCapture(args, 300000); return 0; }
                    catch (Exception ex) { Logger.Error("生成校验文件失败: out=[" + outFile + "]", ex); return 1; }
                }
                var win0 = new ProgressWindow("正在计算校验值 " + Path.GetFileName(outFile), "正在生成校验文件...", new List<string> { string.Join(" ", args.Select(SevenZip.QuoteArg)) }, SevenZip.EstimateInputSize(inputs), null, Path.GetDirectoryName(outFile), true, null);
                win0.ShowDialog();
                int code0 = win0.Result != null && win0.Result.Success ? 0 : 1;
                Logger.Info("生成校验文件结束: out=[" + outFile + "] exitCode=" + code0 + " result=" + (win0.Result == null ? "null" : ("success=" + win0.Result.Success + " exit=" + win0.Result.ExitCode + " error=" + win0.Result.Error)));
                return code0;
            }
            if (inputs.Count == 0)
            {
                Logger.Warn("压缩失败: 没有可压缩的文件或文件夹");
                if (!JobRunner.Headless)
                    UiDialogs.Show(null, "没有可压缩的文件或文件夹。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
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

            Logger.Info("ShellCli 压缩目标: archive=[" + archivePath + "] fmt=" + fmt + " showDialog=" + showDialog);
            if (showDialog && !JobRunner.Headless)
            {
                Logger.Info("显示压缩设置对话框");
                var dlg = new CompressDialog(inputs, archivePath, fmt);
                if (dlg.ShowDialog() == true && dlg.ResultOptions != null)
                {
                    Logger.Info("压缩设置对话框已确认: archive=[" + dlg.ResultOptions.ArchivePath + "] level=" + dlg.ResultOptions.Level + " format=" + dlg.ResultOptions.Format);
                    var res = JobRunner.RunCompress(null, dlg.ResultOptions);
                    if (res != null && res.Success && !JobRunner.Headless) ExplorerReveal.Reveal(dlg.ResultOptions.ArchivePath);
                    return res != null && res.Success ? 0 : 1;
                }
                Logger.Info("压缩设置对话框已取消");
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
                if (res != null && res.Success && !JobRunner.Headless) ExplorerReveal.Reveal(opt.ArchivePath);
                return res != null && res.Success ? 0 : 1;
            }
        }

        /// <summary>列出压缩包根部顶层条目名（用于解压完成后定位/选中目标）。</summary>
        public static List<string> GetTopLevelNames(IEnumerable<string> archives)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string arc in (archives ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)))
            {
                try
                {
                    var l = SevenZip.ListArchive(arc);
                    foreach (var e in l.Entries)
                    {
                        string p = (e.FullPath ?? "").Replace('\\', '/').Trim('/');
                        if (p.Length == 0) continue;
                        int slash = p.IndexOf('/');
                        string top = slash >= 0 ? p.Substring(0, slash) : p;
                        if (top.Length > 0 && top != "." && top != ".." && seen.Add(top)) names.Add(top);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("列出压缩包顶层条目失败: arc=[" + arc + "] err=" + ex.Message);
                }
            }
            return names;
        }

        /// <summary>
        /// 解压完成后在资源管理器中定位并选中的目标：
        /// 解压到专用目标目录时选中该目录；解压到当前文件夹时若只有一个根条目则选中它，
        /// 多顶层条目时选中第一个实际存在的根条目，否则退回目标目录。
        /// </summary>
        public static string ResolveExtractSelection(IEnumerable<string> archives, string target, bool? currentFolder = null)
        {
            string fullTarget;
            try { fullTarget = Path.GetFullPath(target ?? ""); }
            catch { return target; }
            if (string.IsNullOrWhiteSpace(fullTarget)) return target;
            var arcList = (archives ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            bool isCurrent = currentFolder ?? false;
            if (!currentFolder.HasValue && arcList.Count > 0)
            {
                try
                {
                    string arcDir = Path.GetFullPath(Path.GetDirectoryName(arcList[0]) ?? "");
                    isCurrent = string.Equals(fullTarget.TrimEnd('\\', '/'), arcDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
                }
                catch { isCurrent = false; }
            }
            if (!isCurrent) return fullTarget;
            var roots = GetTopLevelNames(arcList);
            if (roots.Count == 1)
            {
                string one = Path.Combine(fullTarget, roots[0]);
                if (File.Exists(one) || Directory.Exists(one)) return one;
            }
            foreach (string root in roots)
            {
                string p = Path.Combine(fullTarget, root);
                if (File.Exists(p) || Directory.Exists(p)) return p;
            }
            return fullTarget;
        }

        private static void RevealExtractResult(List<string> archives, string outputFolder)
        {
            if (JobRunner.Headless) return;
            try
            {
                string selection = ResolveExtractSelection(archives, outputFolder);
                Logger.Info("解压完成定位目标: output=[" + (outputFolder ?? "") + "] selection=[" + (selection ?? "") + "]");
                ExplorerReveal.Reveal(selection);
            }
            catch (Exception ex)
            {
                Logger.Error("解压完成定位目标失败", ex);
            }
        }

        private static async Task<int> RunExtractAsync(List<string> archives, string outFolder, bool showDialog, string password, bool flat)
        {
            Logger.Info("ShellCli.RunExtractAsync: showDialog=" + showDialog + " flat=" + flat + " outFolder=[" + (outFolder ?? "") +
                        "] password=" + (string.IsNullOrEmpty(password) ? "无" : "已设置") +
                        " archives=" + (archives == null ? 0 : archives.Count) + " [" + string.Join(" | ", archives ?? new List<string>()) + "]");
            archives = (archives ?? new List<string>()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            if (archives.Count == 0)
            {
                Logger.Warn("解压失败: 没有可解压的压缩包");
                if (JobRunner.Headless)
                {
                    try { Console.Error.WriteLine("没有可解压的压缩包。"); } catch { }
                }
                else
                {
                    UiDialogs.Show(null, "没有可解压的压缩包。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return 2;
            }
            string target = !string.IsNullOrWhiteSpace(outFolder)
                ? outFolder
                : Path.Combine(Path.GetDirectoryName(archives[0]) ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StripExt(Path.GetFileName(archives[0])));
            Logger.Info("ShellCli 解压目标: target=[" + target + "] outFolder=[" + (outFolder ?? "") + "]");

            if (showDialog && !JobRunner.Headless)
            {
                Logger.Info("显示解压设置对话框");
                var dlg = new ExtractDialog(archives, outFolder);
                if (dlg.ShowDialog() == true && dlg.ResultOptions != null)
                {
                    Logger.Info("解压设置对话框已确认: target=[" + (dlg.ResultOptions.OutputFolder ?? "") + "] overwrite=" + dlg.ResultOptions.Overwrite +
                                " openFolderAfter=" + dlg.ResultOptions.OpenFolderAfter + " keepPaths=" + dlg.ResultOptions.KeepPaths);
                    var res = JobRunner.RunExtract(null, dlg.ResultOptions);
                    if (res != null && res.Success) RevealExtractResult(dlg.ResultOptions.Archives, dlg.ResultOptions.OutputFolder);
                    return res != null && res.Success ? 0 : 1;
                }
                Logger.Info("解压设置对话框已取消");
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
                if (!await ConfirmOneClickExtractAsync(archives, target, archiveDir))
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
                if (res != null && res.Success) RevealExtractResult(opt.Archives, opt.OutputFolder);
                return res != null && res.Success ? 0 : 1;
            }
        }

        private const int NewTopLevelThreshold = 5;
        private const long BombLargeBytes = 4L * 1024 * 1024 * 1024;
        private const long BombHugeBytes = 20L * 1024 * 1024 * 1024;

        /// <summary>
        /// 汇总一键解压判定：仅在解压到压缩包所在当前文件夹时统计顶层新增条目；
        /// 解压到指定文件夹或包名同名的专用文件夹不按条目数提示。
        /// 压缩包炸弹阈值：解压后 &gt; 20 GB，或 &gt; 4 GB 且压缩比 &gt; 100:1。
        /// </summary>
        public static OneClickExtractCheck AnalyzeOneClickExtract(IEnumerable<string> archives, string target, string archiveDir = null)
        {
            var arcList = (archives ?? Enumerable.Empty<string>()).Where(a => !string.IsNullOrEmpty(a)).ToList();
            if (string.IsNullOrEmpty(archiveDir) && arcList.Count > 0)
            {
                try { archiveDir = Path.GetDirectoryName(arcList[0]); } catch { }
            }
            bool isCurrentFolder = false;
            try
            {
                if (!string.IsNullOrEmpty(target) && !string.IsNullOrEmpty(archiveDir))
                {
                    string t = Path.GetFullPath(target).TrimEnd('\\', '/');
                    string d = Path.GetFullPath(archiveDir).TrimEnd('\\', '/');
                    isCurrentFolder = string.Equals(t, d, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { isCurrentFolder = false; }

            int totalFiles = 0;
            long totalSize = 0, totalPacked = 0;
            var topNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string arc in arcList)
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
                    foreach (var e in l.Entries)
                    {
                        string p = (e.FullPath ?? "").Replace('\\', '/').Trim('/');
                        if (p.Length == 0) continue;
                        int slash = p.IndexOf('/');
                        string top = slash >= 0 ? p.Substring(0, slash) : p;
                        if (top.Length > 0 && top != "." && top != "..") topNames.Add(top);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("一键解压探测: 列出压缩包失败 arc=[" + arc + "] err=" + ex.Message);
                }
            }
            var check = EvaluateOneClickExtract(isCurrentFolder, topNames, target, totalFiles, totalSize, totalPacked);
            try
            {
                Logger.Info("一键解压探测结果: isCurrentFolder=" + check.IsCurrentFolder + " target=[" + (target ?? "") + "] archiveDir=[" + (archiveDir ?? "") +
                            "] newTopLevel=" + check.NewTopLevelCount + " manyTopLevel=" + check.ManyNewTopLevel +
                            " topNames=" + topNames.Count + " [" + string.Join(" | ", topNames) + "]" +
                            " totalFiles=" + check.TotalFiles + " totalSize=" + check.TotalSize + " totalPacked=" + check.TotalPacked +
                            " ratio=" + check.Ratio.ToString("0.##") + " highRatio=" + check.HighRatio + " huge=" + check.Huge +
                            " bomb=" + check.Bomb + " needConfirm=" + check.NeedConfirm);
            }
            catch { }
            return check;
        }

        /// <summary>根据汇总数据计算是否需要弹出一键解压确认。</summary>
        public static OneClickExtractCheck EvaluateOneClickExtract(
            bool isCurrentFolder, IEnumerable<string> topLevelNames, string target,
            int totalFiles, long totalSize, long totalPacked)
        {
            var check = new OneClickExtractCheck
            {
                IsCurrentFolder = isCurrentFolder,
                TotalFiles = totalFiles,
                TotalSize = Math.Max(0, totalSize),
                TotalPacked = Math.Max(0, totalPacked)
            };
            check.Ratio = check.TotalPacked > 0 ? (double)check.TotalSize / check.TotalPacked : 0;
            if (isCurrentFolder && !string.IsNullOrEmpty(target))
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in topLevelNames ?? Enumerable.Empty<string>())
                {
                    string name = (raw ?? "").Trim().Trim('/', '\\');
                    if (name.Length == 0 || name == "." || name == "..") continue;
                    if (!seen.Add(name)) continue;
                    try
                    {
                        string full = Path.Combine(target, name);
                        if (!File.Exists(full) && !Directory.Exists(full)) check.NewTopLevelCount++;
                    }
                    catch { check.NewTopLevelCount++; }
                }
            }
            check.HighRatio = check.TotalSize > BombLargeBytes && check.Ratio > 100.0;
            check.Huge = check.TotalSize > BombHugeBytes;
            check.Bomb = check.HighRatio || check.Huge;
            check.ManyNewTopLevel = isCurrentFolder && check.NewTopLevelCount > NewTopLevelThreshold;
            check.NeedConfirm = check.ManyNewTopLevel || check.Bomb;
            return check;
        }

        /// <summary>
        /// 一键解压前探测：仅“解压到当前文件夹”且当前目录顶层将新增超过 5 个项目时按条目数确认；
        /// 压缩包炸弹（解压后 &gt; 20GB，或 &gt; 4GB 且压缩比 &gt; 100:1）在任何一键解压目标下确认。
        /// </summary>
        private static async Task<bool> ConfirmOneClickExtractAsync(List<string> archives, string target, string archiveDir)
        {
            // 列表解析（启动 7z 探测）放到后台线程，保持 WPF UI 线程可响应
            OneClickExtractCheck check;
            try { check = await Task.Run(() => AnalyzeOneClickExtract(archives, target, archiveDir)); }
            catch (Exception ex)
            {
                Logger.Error("一键解压确认探测异常: archives=[" + string.Join(" | ", archives ?? new List<string>()) + "] target=[" + target + "]", ex);
                check = new OneClickExtractCheck { IsCurrentFolder = false, NeedConfirm = false };
            }
            if (!check.NeedConfirm)
            {
                Logger.Info("一键解压确认: 无需确认 (needConfirm=false)");
                return true;
            }
            if (JobRunner.Headless)
            {
                Logger.Info("一键解压确认: Headless 模式跳过确认，直接继续");
                return true;
            }

            string dest;
            try
            {
                string t = Path.GetFullPath(target).TrimEnd('\\');
                string d = Path.GetFullPath(archiveDir).TrimEnd('\\');
                dest = string.Equals(t, d, StringComparison.OrdinalIgnoreCase) ? "当前文件夹" : ("目标文件夹“" + target.TrimEnd('\\') + "”");
            }
            catch { dest = "目标文件夹“" + (target ?? "") + "”"; }

            string sizeText = check.TotalSize > 0 ? ProgressWindow.FormatBytes(check.TotalSize) : null;
            var parts = new List<string>();
            if (check.ManyNewTopLevel)
                parts.Add("将在" + dest + "新增 " + check.NewTopLevelCount + " 个项目");
            if (!string.IsNullOrEmpty(sizeText))
                parts.Add("解压后约 " + sizeText);
            if (parts.Count == 0) parts.Add("将解压到" + dest);
            string msg = string.Join("，", parts) + "，是否继续？";
            if (check.Bomb)
            {
                var sb = new StringBuilder();
                sb.Append(msg);
                sb.Append("\n\n");
                if (check.HighRatio)
                    sb.Append("该压缩包解压后体积超过 4 GB 且压缩比高于 100:1，可能存在异常。");
                if (check.Huge)
                {
                    if (check.HighRatio) sb.Append("\n");
                    sb.Append("该压缩包解压后大小超过 20 GB，占用空间较大。");
                }
                sb.Append("请确认来源可信并确保目标磁盘空间充足。");
                msg = sb.ToString();
            }

            string reason = "manyNewTopLevel=" + check.ManyNewTopLevel + " newTopLevel=" + check.NewTopLevelCount +
                            " bomb=" + check.Bomb + " huge=" + check.Huge + " highRatio=" + check.HighRatio +
                            " totalSize=" + check.TotalSize + " ratio=" + check.Ratio.ToString("0.##");
            Logger.Info("一键解压确认: 弹出确认框 reason=[" + reason + "] target=[" + target + "] message=" + msg.Replace("\n", "\\n"));
            bool confirmed = false;
            try
            {
                var dlg = new SimpleZip.ConfirmDialog("确认解压", msg, "继续解压", "取消");
                confirmed = dlg.ShowDialog() == true && dlg.Confirmed;
            }
            catch (Exception ex)
            {
                Logger.Error("一键解压确认框异常", ex);
                throw;
            }
            Logger.Info("一键解压确认: 用户选择=" + (confirmed ? "继续解压" : "取消"));
            return confirmed;
        }

        private static int RunTest(List<string> archives, bool showDialog)
        {
            Logger.Info("ShellCli.RunTest: showDialog=" + showDialog + " archives=[" + string.Join(" | ", archives ?? new List<string>()) + "]");
            archives = (archives ?? new List<string>()).Where(File.Exists).ToList();
            if (archives.Count == 0)
            {
                Logger.Warn("测试失败: 没有可测试的压缩包");
                if (!JobRunner.Headless)
                    UiDialogs.Show(null, "没有可测试的压缩包。", "简单压缩", MessageBoxButton.OK, MessageBoxImage.Information);
                return 2;
            }
            var res = JobRunner.RunTest(null, archives);
            int code = res != null && res.Success ? 0 : 1;
            Logger.Info("ShellCli.RunTest 结束: exitCode=" + code + " success=" + (res != null && res.Success) + " error=" + (res == null ? "null" : res.Error));
            return code;
        }

        private static int RunHash(List<string> inputs, string scrc)
        {
            inputs = (inputs ?? new List<string>()).Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            Logger.Info("ShellCli.RunHash: scrc=" + (scrc ?? "") + " inputs=" + inputs.Count + " [" + string.Join(" | ", inputs) + "]");
            if (inputs.Count == 0)
            {
                Logger.Warn("哈希失败: 没有可计算的文件或文件夹");
                return 2;
            }
            var args = new List<string> { "-sccUTF-8", "h" };
            if (!string.IsNullOrEmpty(scrc)) args.Add("-scrc" + scrc);
            args.Add("--");
            args.AddRange(inputs);
            string output;
            bool okHash = true;
            try { output = SevenZip.RunCapture(args, 300000); }
            catch (Exception ex)
            {
                Logger.Error("计算校验值失败: scrc=" + (scrc ?? "") + " inputs=[" + string.Join(" | ", inputs) + "]", ex);
                okHash = false;
                output = ex.Message;
            }
            Logger.Info("ShellCli.RunHash 结束: ok=" + okHash + " outputLength=" + ((output ?? "").Length));
            if (JobRunner.Headless)
            {
                try { Console.WriteLine(output ?? ""); } catch { }
                return okHash ? 0 : 1;
            }
            UiDialogs.Show(null, (output ?? "").Trim(), "校验值", MessageBoxButton.OK, MessageBoxImage.Information);
            return okHash ? 0 : 1;
        }
    }
}