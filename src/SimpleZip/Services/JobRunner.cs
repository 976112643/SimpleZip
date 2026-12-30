using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace SimpleZip.Services
{
    /// <summary>把 7z 命令组织成任务并显示进度窗口。</summary>
    public static class JobRunner
    {
        public static bool Headless
        {
            get { return Environment.GetEnvironmentVariable("SIMPLEZIP_HEADLESS") == "1"; }
        }

        private static JobResult RunHeadless(List<string> steps, long totalBytes, string cleanupTemp, string workDir)
        {
            var job = new SevenZipJob(steps, totalBytes, cleanupTemp, null, workDir);
            job.Start();
            job.Wait();
            return job.Result ?? new JobResult { Success = false, Error = "任务未返回结果" };
        }

        private static void LogResult(string op, JobResult r, Stopwatch sw)
        {
            try
            {
                r = r ?? new JobResult { Success = false, Error = "无结果" };
                string line = op + " 结束: success=" + r.Success + " cancelled=" + r.Cancelled +
                              " exitCode=" + r.ExitCode + " elapsed_ms=" + sw.ElapsedMilliseconds +
                              (string.IsNullOrEmpty(r.Error) ? "" : " error=" + r.Error);
                if (!r.Success && !r.Cancelled) Logger.Error(line);
                else Logger.Info(line);
            }
            catch { }
        }

        public static JobResult RunCompress(Window owner, CompressOptions options)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                Logger.Info("压缩请求: archive=" + options.ArchivePath + " format=" + options.Format + " level=" + options.Level +
                            " update=" + options.UpdateMode + " inputs=" + (options.Inputs == null ? 0 : options.Inputs.Count) +
                            " [" + string.Join(" | ", options.Inputs ?? new List<string>()) + "] password=" +
                            (string.IsNullOrEmpty(options.Password) ? "无" : "已设置") + " headless=" + Headless +
                            " excludes=" + ((options.ExcludeItems == null ? 0 : options.ExcludeItems.Count)) +
                            " [" + string.Join(" | ", options.ExcludeItems ?? new List<string>()) + "]");
            }
            catch { }
            JobResult result;
            try
            {
                var prepared = SevenZip.PrepareCompress(options);
                if (Headless)
                {
                    result = RunHeadless(prepared.Steps, prepared.TotalBytes, prepared.CleanupTemp, prepared.WorkingDirectory);
                    LogResult("压缩任务(Headless)", result, sw);
                    return result;
                }
                string archiveName = Path.GetFileName(options.ArchivePath);
                var win = new ProgressWindow("正在压缩 " + archiveName, "正在添加到压缩包...",
                    prepared.Steps, prepared.TotalBytes, prepared.CleanupTemp,
                    Path.GetDirectoryName(options.ArchivePath), true, prepared.WorkingDirectory);
                if (owner != null && owner.IsLoaded) win.Owner = owner;
                win.WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
                win.ShowDialog();
                result = win.Result;
            }
            catch (Exception ex)
            {
                Logger.Error("压缩任务异常: archive=" + (options == null ? "" : options.ArchivePath), ex);
                throw;
            }
            LogResult("压缩任务", result, sw);
            return result;
        }

        public static JobResult RunExtract(Window owner, ExtractOptions options)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                Logger.Info("解压请求: archives=" + (options.Archives == null ? 0 : options.Archives.Count) +
                            " [" + string.Join(" | ", options.Archives ?? new List<string>()) + "] output=[" + options.OutputFolder +
                            "] overwrite=" + options.Overwrite + " keepPaths=" + options.KeepPaths +
                            " openFolderAfter=" + options.OpenFolderAfter + " password=" +
                            (string.IsNullOrEmpty(options.Password) ? "无" : "已设置") + " headless=" + Headless);
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(options.OutputFolder) && !Directory.Exists(options.OutputFolder))
                    Directory.CreateDirectory(options.OutputFolder);
            }
            catch (Exception ex)
            {
                Logger.Error("创建目标文件夹失败: output=[" + options.OutputFolder + "]", ex);
                if (!Headless)
                    UiDialogs.Show(owner, "无法创建目标文件夹：\n" + ex.Message, "解压", MessageBoxButton.OK, MessageBoxImage.Warning);
                var failed = new JobResult { Success = false, Error = ex.Message };
                LogResult("解压任务", failed, sw);
                return failed;
            }
            OverwritePolicy effective = options.Overwrite;
            if (effective == OverwritePolicy.Ask)
            {
                if (Headless)
                {
                    effective = OverwritePolicy.OverwriteAll;
                    Logger.Info("同名冲突策略: Headless 自动覆盖");
                }
                else
                {
                    int conflicts = CountConflicts(options);
                    if (conflicts > 0)
                    {
                        Logger.Info("目标文件夹存在同名冲突: count=" + conflicts + " (达到 20 时前端截断)，显示覆盖询问框");
                        var r = UiDialogs.Show(owner,
                            string.Format("目标文件夹中已存在 {0} 个同名文件或文件夹。\n\n选择“是”覆盖全部，选择“否”跳过已存在的文件，选择“取消”停止解压。", conflicts),
                            "解压 - 文件已存在", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                        Logger.Info("用户冲突选择: " + r);
                        if (r == MessageBoxResult.Cancel)
                        {
                            var cancelled = new JobResult { Success = false, Cancelled = true };
                            LogResult("解压任务", cancelled, sw);
                            return cancelled;
                        }
                        effective = r == MessageBoxResult.Yes ? OverwritePolicy.OverwriteAll : OverwritePolicy.SkipExisting;
                    }
                    else effective = OverwritePolicy.OverwriteAll;
                }
            }
            var steps = SevenZip.BuildExtractSteps(options, effective);
            long total = 0;
            try { total = SevenZip.EstimateExtractSize(options.Archives); } catch { }
            if (total <= 0)
            {
                foreach (var a in options.Archives)
                {
                    try { total += new FileInfo(a).Length * 2; } catch { }
                }
            }
            string firstName = Path.GetFileName(options.Archives.FirstOrDefault() ?? "压缩包");
            string openFolder = options.OpenFolderAfter ? options.OutputFolder : null;
            JobResult result;
            try
            {
                if (Headless)
                {
                    result = RunHeadless(steps, total, null, null);
                    LogResult("解压任务(Headless)", result, sw);
                    return result;
                }
                var win = new ProgressWindow("正在解压 " + firstName, "正在解压到 " + options.OutputFolder,
                    steps, total, null, openFolder, true, null);
                if (owner != null && owner.IsLoaded) win.Owner = owner;
                win.WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
                win.ShowDialog();
                result = win.Result;
            }
            catch (Exception ex)
            {
                Logger.Error("解压任务异常: archives=[" + string.Join(" | ", options.Archives ?? new List<string>()) + "] output=[" + options.OutputFolder + "]", ex);
                throw;
            }
            LogResult("解压任务", result, sw);
            return result;
        }

        public static JobResult RunTest(Window owner, List<string> archives)
        {
            var sw = Stopwatch.StartNew();
            try { Logger.Info("测试请求: archives=[" + string.Join(" | ", archives ?? new List<string>()) + "] headless=" + Headless); } catch { }
            var steps = new List<string>();
            long total = 0;
            foreach (string arc in archives)
            {
                steps.Add("-sccUTF-8 t -y -bsp1 -snz -- " + SevenZip.QuoteArg(arc));
                try
                {
                    var l = SevenZip.ListArchive(arc);
                    total += l.TotalSize > 0 ? l.TotalSize : new FileInfo(arc).Length;
                }
                catch
                {
                    try { total += new FileInfo(arc).Length; } catch { }
                }
            }
            string name = Path.GetFileName(archives.FirstOrDefault() ?? "压缩包");
            JobResult result;
            try
            {
                if (Headless)
                {
                    result = RunHeadless(steps, total, null, null);
                    LogResult("测试任务(Headless)", result, sw);
                    return result;
                }
                var win = new ProgressWindow("正在测试 " + name, "正在校验压缩包完整性...", steps, total, null,
                    Path.GetDirectoryName(archives.FirstOrDefault() ?? ""), true, null);
                if (owner != null && owner.IsLoaded) win.Owner = owner;
                win.WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
                win.ShowDialog();
                result = win.Result;
            }
            catch (Exception ex)
            {
                Logger.Error("测试任务异常", ex);
                throw;
            }
            LogResult("测试任务", result, sw);
            return result;
        }

        private static int CountConflicts(ExtractOptions options)
        {
            int count = 0;
            string outDir = options.OutputFolder;
            if (string.IsNullOrEmpty(outDir) || !Directory.Exists(outDir)) return 0;
            foreach (string arc in options.Archives)
            {
                try
                {
                    var listing = SevenZip.ListArchive(arc, options.Password);
                    // 若是单文件归档（tar.gz/xz/bz2），解压产物名由归档名推导
                    if (listing.Entries.Count == 0)
                    {
                        string baseName = Path.GetFileNameWithoutExtension(arc);
                        if (baseName.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) baseName = Path.GetFileNameWithoutExtension(baseName);
                        if (File.Exists(Path.Combine(outDir, baseName)) || Directory.Exists(Path.Combine(outDir, baseName))) count++;
                        continue;
                    }
                    foreach (var e in listing.Entries)
                    {
                        string rel = options.KeepPaths ? e.FullPath.Replace('/', '\\') : e.Name;
                        if (string.IsNullOrEmpty(rel)) continue;
                        string target = Path.Combine(outDir, rel);
                        if (e.IsDirectory ? Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any() : File.Exists(target))
                        {
                            count++;
                            if (count >= 20) return count;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn("统计同名冲突时列出压缩包失败: " + arc + " err=" + ex.Message);
                }
            }
            return count;
        }
    }
}