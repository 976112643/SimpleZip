using System;
using System.Collections.Generic;
using System.Linq;

namespace SimpleZip.Services
{
    public enum ExcludeRuleKind
    {
        Folder,
        File,
        Wildcard
    }

    /// <summary>压缩排除规则：界面展示与 7-Zip -x! 参数映射共用同一套规范化逻辑。</summary>
    public class ExcludeRule
    {
        public ExcludeRuleKind Kind { get; private set; }
        public string Pattern { get; private set; }
        public string KindLabel { get; private set; }
        public string Scope { get; private set; }
        public string IconGlyph { get; private set; }

        public ExcludeRule(ExcludeRuleKind kind, string pattern)
        {
            Kind = kind;
            Pattern = pattern ?? "";
            KindLabel = kind == ExcludeRuleKind.Folder ? "文件夹" : (kind == ExcludeRuleKind.Wildcard ? "通配符" : "文件名");
            bool hasPath = Pattern.IndexOf('\\') >= 0;
            if (kind == ExcludeRuleKind.Folder) Scope = hasPath ? "指定路径" : "任意层级";
            else if (kind == ExcludeRuleKind.Wildcard) Scope = hasPath ? "相对路径" : "文件名";
            else Scope = hasPath ? "相对路径" : "任意层级";
            IconGlyph = kind == ExcludeRuleKind.Folder ? "\uE8B7" : (kind == ExcludeRuleKind.File ? "\uE7C3" : "\uE71C");
        }

        /// <summary>转换成传给 7z.exe 的排除通配符（不含 -x! 前缀）。</summary>
        public string ToSevenZipPattern()
        {
            string p = NormalizeSlashes(Pattern);
            if (Kind == ExcludeRuleKind.Folder)
            {
                p = p.TrimEnd('\\');
                if (p.Length == 0) return "*";
                if (!p.EndsWith("\\*", StringComparison.Ordinal)) p += "\\*";
                return p;
            }
            return p;
        }

        public static string NormalizeSlashes(string value)
        {
            string s = (value ?? "").Trim().Trim('"');
            s = s.Replace('/', '\\');
            while (s.StartsWith(".\\", StringComparison.Ordinal)) s = s.Substring(2);
            s = s.TrimStart('\\');
            // 折叠连续反斜杠（保留通配符语义）
            while (s.IndexOf("\\\\", StringComparison.Ordinal) >= 0)
                s = s.Replace("\\\\", "\\");
            return s.Trim();
        }

        /// <summary>从手工输入解析规则：以 \ 结尾为文件夹，含 * 或 ? 为通配符，其余为文件名/相对路径。</summary>
        public static ExcludeRule ParseInput(string raw, bool forceFolder = false)
        {
            string original = (raw ?? "").Trim().Trim('"');
            string normalized = NormalizeSlashes(original);
            if (normalized.Length == 0) return null;
            bool folder = forceFolder || original.EndsWith("\\", StringComparison.Ordinal) || original.EndsWith("/", StringComparison.Ordinal);
            if (folder) normalized = normalized.TrimEnd('\\');
            if (normalized.Length == 0) return null;
            ExcludeRuleKind kind = folder
                ? ExcludeRuleKind.Folder
                : (normalized.IndexOf('*') >= 0 || normalized.IndexOf('?') >= 0 ? ExcludeRuleKind.Wildcard : ExcludeRuleKind.File);
            return new ExcludeRule(kind, normalized);
        }

        public static List<string> BuildSevenZipPatterns(IEnumerable<ExcludeRule> rules)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rules ?? Enumerable.Empty<ExcludeRule>())
            {
                if (r == null) continue;
                string p = r.ToSevenZipPattern();
                if (string.IsNullOrEmpty(p)) continue;
                if (seen.Add(p)) result.Add(p);
            }
            return result;
        }
    }
}