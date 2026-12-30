using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SimpleZip.Services
{
    [DataContract]
    public class ExcludeRuleFileItem
    {
        [DataMember(Name = "kind", Order = 1)]
        public string Kind { get; set; }

        [DataMember(Name = "pattern", Order = 2)]
        public string Pattern { get; set; }

        [DataMember(Name = "enabled", Order = 3)]
        public bool Enabled { get; set; }
    }

    [DataContract]
    public class ExcludeRuleFile
    {
        [DataMember(Name = "format", Order = 1)]
        public string Format { get; set; }

        [DataMember(Name = "version", Order = 2)]
        public int Version { get; set; }

        [DataMember(Name = "excludeEnabled", Order = 3)]
        public bool? ExcludeEnabled { get; set; }

        [DataMember(Name = "rules", Order = 4)]
        public List<ExcludeRuleFileItem> Rules { get; set; }
    }

    /// <summary>
    /// 排除规则导入/导出：JSON 文件带 format 标识、version 版本号、总开关状态与每条规则的启用状态；
    /// 扩展名 .szex（也兼容 .json），导入时校验格式并汇总新增/去重/无效数量。
    /// </summary>
    public static class ExcludeRuleFileIO
    {
        public const string FormatName = "simplezip-exclude-rules";
        public const int CurrentVersion = 1;
        public const string DefaultExtension = ".szex";
        private const int MaxRules = 5000;

        public static string ToJson(IEnumerable<ExcludeRule> rules, bool excludeEnabled)
        {
            var file = new ExcludeRuleFile
            {
                Format = FormatName,
                Version = CurrentVersion,
                ExcludeEnabled = excludeEnabled,
                Rules = (rules ?? Enumerable.Empty<ExcludeRule>())
                    .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Pattern))
                    .Select(r => new ExcludeRuleFileItem
                    {
                        Kind = r.Kind.ToString(),
                        Pattern = r.Pattern,
                        Enabled = r.IsEnabled
                    }).ToList()
            };
            var ser = new DataContractJsonSerializer(typeof(ExcludeRuleFile));
            using (var ms = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                {
                    ser.WriteObject(writer, file);
                    writer.Flush();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static ExcludeRuleFile FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("文件内容为空。");
            var ser = new DataContractJsonSerializer(typeof(ExcludeRuleFile));
            ExcludeRuleFile file;
            try
            {
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    file = ser.ReadObject(ms) as ExcludeRuleFile;
                }
            }
            catch (Exception ex)
            {
                throw new InvalidDataException("不是有效的排除规则 JSON 文件：" + ex.Message);
            }
            if (file == null)
                throw new InvalidDataException("无法解析排除规则文件。");
            if (!string.Equals(file.Format, FormatName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("文件格式标识不匹配，不是简单压缩导出的排除规则文件。");
            if (file.Version != CurrentVersion)
                throw new InvalidDataException("不支持的文件版本：" + file.Version + "（当前支持版本 " + CurrentVersion + "）。");
            if (file.Rules != null && file.Rules.Count > MaxRules)
                throw new InvalidDataException("规则数量过多（" + file.Rules.Count + " 条），最多支持 " + MaxRules + " 条。");
            if (file.Rules == null) file.Rules = new List<ExcludeRuleFileItem>();
            return file;
        }

        public static ExcludeRule ToRule(ExcludeRuleFileItem item)
        {
            if (item == null) return null;
            string pattern = (item.Pattern ?? "").Trim();
            if (pattern.Length == 0) return null;
            if (pattern.IndexOf('\n') >= 0 || pattern.IndexOf('\r') >= 0 || pattern.IndexOf('\0') >= 0) return null;
            ExcludeRuleKind kind;
            if (!Enum.TryParse(item.Kind ?? "", true, out kind) || !Enum.IsDefined(typeof(ExcludeRuleKind), kind))
            {
                ExcludeRule parsed = ExcludeRule.ParseInput(pattern);
                if (parsed == null) return null;
                parsed.IsEnabled = item.Enabled;
                return parsed;
            }
            var rule = new ExcludeRule(kind, pattern);
            rule.IsEnabled = item.Enabled;
            return rule;
        }
    }
}