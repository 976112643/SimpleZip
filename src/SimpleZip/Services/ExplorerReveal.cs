using System;
using System.Diagnostics;
using System.IO;

namespace SimpleZip.Services
{
    /// <summary>在资源管理器中定位并选中目标文件/文件夹。</summary>
    public static class ExplorerReveal
    {
        public static void Reveal(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string full = Path.GetFullPath(path).TrimEnd('\\');
                if (full.Length == 3 && full[1] == ':') full += "\\";
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    Logger.Warn("定位并选中: 目标不存在 [" + full + "]");
                    return;
                }
                Logger.Info("定位并选中: [" + full + "]");
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + full + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error("定位并选中失败: [" + (path ?? "") + "]", ex);
            }
        }
    }
}
