using System;
using System.Collections.Generic;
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

        public static JobResult RunCompress(Window owner, CompressOptions options)
        {
            var prepared = SevenZip.PrepareCompress(options);
            if (Headless)
                return RunHeadless(prepared.Steps, prepared.TotalBytes, prepared.CleanupTemp, prepared.WorkingDirectory);
            string archiveName = Path.GetFileName(options.ArchivePath);
            var win = new ProgressWindow("正在压缩 " + archiveName, "正在添加到压缩包...",
                prepared.Steps, prepared.TotalBytes, prepared.CleanupTemp,
                Path.GetDirectoryName(options.ArchivePath), true, prepared.WorkingDirectory);
            if (owner != null && owner.IsLoaded) win.Owner = owner;
            win.WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            win.ShowDialog();
            return win.Result;
        }

        public static JobResult RunExtract(Window owner, ExtractOptions options)
        {
            try
            {
                if (!string.IsNullOrEmpty(options.OutputFolder) && !Directory.Exists(options.OutputFolder))
                    Directory.CreateDirectory(options.OutputFolder);
            }
            catch (Exception ex)
            {
                if (!Headless)
                    MessageBox.Show(owner, "无法创建目标文件夹：\n" + ex.Message, "解压", MessageBoxButton.OK, MessageBoxImage.Warning);
                return new JobResult { Success = false, Error = ex.Message };
            }
            OverwritePolicy effective = options.Overwrite;
            if (effective == OverwritePolicy.Ask)
            {
                if (Headless)
                {
                    effective = OverwritePolicy.OverwriteAll;
                }
                else
                {
                    int conflicts = CountConflicts(options);
                    if (conflicts > 0)
                    {
                        var r = MessageBox.Show(owner ?? Application.Current.MainWindow,
                            string.Format("目标文件夹中已存在 {0} 个同名文件或文件夹。\n\n选择“是”覆盖全部，选择“否”跳过已存在的文件，选择“取消”停止解压。", conflicts),
                            "解压 - 文件已存在", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                        if (r == MessageBoxResult.Cancel) return new JobResult { Success = false, Cancelled = true };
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
            if (Headless)
                return RunHeadless(steps, total, null, null);
            var win = new ProgressWindow("正在解压 " + firstName, "正在解压到 " + options.OutputFolder,
                steps, total, null, openFolder, true, null);
            if (owner != null && owner.IsLoaded) win.Owner = owner;
            win.WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            win.ShowDialog();
            return win.Result;
        }

        public static JobResult RunTest(Window owner, List<string> archives)
        {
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
            if (Headless)
                return RunHeadless(steps, total, null, null);
            var win = new ProgressWindow("正在测试 " + name, "正在校验压缩包完整性...", steps, total, null,
                Path.GetDirectoryName(archives.FirstOrDefault() ?? ""), true, null);
            if (owner != null && owner.IsLoaded) win.Owner = owner;
            win.WindowStartupLocation = owner != null && owner.IsLoaded ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
            win.ShowDialog();
            return win.Result;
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
                catch { }
            }
            return count;
        }
    }
}