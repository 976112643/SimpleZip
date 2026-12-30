using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleZip.Services
{
    public enum UpdateSource
    {
        Gitee,
        GitHub
    }

    public enum UpdateCheckStatus
    {
        UpdateAvailable,
        UpToDate,
        NoRelease,
        Error,
        Canceled
    }

    public struct AppVersion : IComparable<AppVersion>, IEquatable<AppVersion>
    {
        public readonly int Year;
        public readonly int Month;
        public readonly int Day;
        public readonly int Sequence;

        public AppVersion(int year, int month, int day, int sequence)
        {
            Year = year;
            Month = month;
            Day = day;
            Sequence = sequence;
        }

        public int CompareTo(AppVersion other)
        {
            int c = Year.CompareTo(other.Year);
            if (c != 0) return c;
            c = Month.CompareTo(other.Month);
            if (c != 0) return c;
            c = Day.CompareTo(other.Day);
            if (c != 0) return c;
            return Sequence.CompareTo(other.Sequence);
        }

        public bool Equals(AppVersion other) { return CompareTo(other) == 0; }
        public override bool Equals(object obj) { return obj is AppVersion && Equals((AppVersion)obj); }
        public override int GetHashCode()
        {
            unchecked
            {
                int h = Year;
                h = (h * 397) ^ Month;
                h = (h * 397) ^ Day;
                h = (h * 397) ^ Sequence;
                return h;
            }
        }
        public override string ToString()
        {
            // 用户可见版本统一为 10 位 YYYYMMDDNN（当日序号两位补零）
            return string.Format(CultureInfo.InvariantCulture, "{0:D4}{1:D2}{2:D2}{3:D2}", Year, Month, Day, Sequence);
        }

        /// <summary>内部四段数字版本（用于需要四段数字的文件版本/清单版本等）。</summary>
        public string ToFourPartString()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:D4}.{1:D2}.{2:D2}.{3}", Year, Month, Day, Sequence);
        }
    }

    public sealed class UpdateAsset
    {
        public string Name { get; set; }
        public string Url { get; set; }
        public long Size { get; set; }
        public UpdateSource Source { get; set; }
        public bool IsInstaller { get; set; }
        public bool IsChecksum { get; set; }
    }

    public sealed class UpdateCandidate
    {
        public UpdateSource Source { get; set; }
        public string TagName { get; set; }
        public AppVersion Version { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public string HtmlUrl { get; set; }
        public List<UpdateAsset> Assets { get; set; }
        public UpdateAsset Installer { get; set; }
        public UpdateAsset ChecksumAsset { get; set; }

        public string SourceName { get { return UpdateService.GetSourceDisplayName(Source); } }
        public string VersionText { get { return Version.ToString(); } }
    }

    public sealed class UpdateCheckResult
    {
        public UpdateCheckStatus Status { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public DateTime CheckedAtUtc { get; set; }
        public string SourceName { get; set; }
        public string Title { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleaseUrl { get; set; }
        public string ErrorMessage { get; set; }
        public UpdateCandidate Selected { get; set; }
        public UpdateCandidate GitHub { get; set; }
        public UpdateCandidate Gitee { get; set; }
        public string GiteeStatus { get; set; }
        public string GitHubStatus { get; set; }
        public string GiteeError { get; set; }
        public string GitHubError { get; set; }
        public string GiteeReleasesPageUrl { get { return UpdateService.GiteeReleasesPage; } }
        public string GitHubReleasesPageUrl { get { return UpdateService.GitHubReleasesPage; } }
    }

    public sealed class DownloadProgress
    {
        public long BytesReceived { get; set; }
        public long TotalBytes { get; set; }
        public double Fraction
        {
            get
            {
                if (TotalBytes <= 0) return 0;
                double f = (double)BytesReceived / TotalBytes;
                if (f < 0) return 0;
                if (f > 1) return 1;
                return f;
            }
        }
        public int Percent
        {
            get
            {
                if (TotalBytes <= 0) return 0;
                return Math.Max(0, Math.Min(100, (int)Math.Round(Fraction * 100)));
            }
        }
    }

    public sealed class DownloadResult
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string Sha256 { get; set; }
        public string ExpectedSha256 { get; set; }
        public long Bytes { get; set; }
        public bool Verified { get; set; }
        public string VerificationMessage { get; set; }
        public string InstallerName { get; set; }
    }

    public sealed class UpdateException : Exception
    {
        public UpdateException(string message) : base(message) { }
    }

    /// <summary>
    /// 更新检查与安装包下载：直接使用 .NET 自带 HttpClient + DataContractJsonSerializer，不依赖第三方包。
    /// 版本格式 YYYYMMDDNN（兼容带 v 前缀、旧 YYYY.MM.DD.N 与 YYYYMMDD-N，忽略旧 26.06）；
    /// 查询 Gitee 与 GitHub latest release，选择更高版本并支持从发行版下载 Setup 与 SHA256SUMS 校验。
    /// </summary>
    public static class UpdateService
    {
        public const string GiteeApiUrl = "https://gitee.com/api/v5/repos/id0911/SimpleZip/releases/latest";
        public const string GitHubApiUrl = "https://api.github.com/repos/976112643/SimpleZip/releases/latest";
        public const string GiteeReleasesPage = "https://gitee.com/id0911/SimpleZip/releases";
        public const string GitHubReleasesPage = "https://github.com/976112643/SimpleZip/releases";
        public const string UpdateFolderName = "SimpleZip-Update";
        public const long MinInstallerSizeBytes = 512 * 1024;
        public const int RequestTimeoutSeconds = 15;

        private static readonly HashSet<string> AllowedDownloadHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "www.github.com",
            "api.github.com",
            "objects.githubusercontent.com",
            "github-releases.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "gitee.com",
            "www.gitee.com",
            "api.gitee.com",
            "objects.gitee.com",
            "file.gitee.com"
        };

        private static readonly Regex CompactVersionRegex = new Regex(
            @"^[vV]?(\d{4})(\d{2})(\d{2})(\d{2})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex DottedVersionRegex = new Regex(
            @"^[vV]?(\d{4})\.(\d{1,2})\.(\d{1,2})\.(\d+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex LegacyVersionRegex = new Regex(
            @"^[vV]?(\d{4})(\d{2})(\d{2})-(\d+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex ChecksumLineRegex = new Regex(
            @"^([0-9a-fA-F]{64})\s+\*?(.+?)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        static UpdateService()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static string GetSourceDisplayName(UpdateSource source)
        {
            return source == UpdateSource.GitHub ? "GitHub" : "Gitee";
        }

        public static string GetSourceApiUrl(UpdateSource source)
        {
            return source == UpdateSource.GitHub ? GitHubApiUrl : GiteeApiUrl;
        }

        public static string GetSourceReleasesPage(UpdateSource source)
        {
            return source == UpdateSource.GitHub ? GitHubReleasesPage : GiteeReleasesPage;
        }

        public static string GetCurrentVersionString()
        {
            try
            {
                var asm = typeof(UpdateService).Assembly;
                foreach (object attr in asm.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false))
                {
                    var info = attr as AssemblyInformationalVersionAttribute;
                    if (info == null || string.IsNullOrWhiteSpace(info.InformationalVersion)) continue;
                    string raw = info.InformationalVersion.Trim();
                    int plus = raw.IndexOf('+');
                    if (plus > 0) raw = raw.Substring(0, plus).Trim();
                    AppVersion parsed;
                    if (TryParseVersion(raw, out parsed)) return parsed.ToString();
                }
                var fvi = FileVersionInfo.GetVersionInfo(asm.Location);
                string fileVersion = (fvi.FileVersion ?? "").Trim();
                AppVersion fromFile;
                if (!string.IsNullOrWhiteSpace(fileVersion) && TryParseVersion(fileVersion, out fromFile)) return fromFile.ToString();
                var ver = asm.GetName().Version;
                if (ver != null)
                {
                    string fourPart = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}", ver.Major, ver.Minor, ver.Build, ver.Revision);
                    AppVersion fromAsm;
                    if (TryParseVersion(fourPart, out fromAsm)) return fromAsm.ToString();
                    return ver.ToString();
                }
            }
            catch { }
            return "0.0.0.0";
        }

        public static bool TryParseVersion(string text, out AppVersion version)
        {
            version = default(AppVersion);
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            Match m = CompactVersionRegex.Match(s);
            if (!m.Success) m = DottedVersionRegex.Match(s);
            if (!m.Success) m = LegacyVersionRegex.Match(s);
            if (!m.Success) return false;
            int year, month, day, seq;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out year)) return false;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out month)) return false;
            if (!int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out day)) return false;
            if (!int.TryParse(m.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out seq)) return false;
            if (seq < 1 || year < 2000) return false;
            try
            {
                new DateTime(year, month, day);
            }
            catch { return false; }
            version = new AppVersion(year, month, day, seq);
            return true;
        }

        public static int CompareVersions(string a, string b)
        {
            AppVersion va, vb;
            if (!TryParseVersion(a, out va)) throw new ArgumentException("无法识别的版本号：" + (a ?? ""));
            if (!TryParseVersion(b, out vb)) throw new ArgumentException("无法识别的版本号：" + (b ?? ""));
            return va.CompareTo(vb);
        }

        public static bool IsInstallerAssetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0) return false;
            if (!name.StartsWith("SimpleZip-Setup-", StringComparison.OrdinalIgnoreCase)) return false;
            if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            return name.Length > "SimpleZip-Setup-.exe".Length;
        }

        public static bool IsChecksumAssetName(string name)
        {
            return !string.IsNullOrWhiteSpace(name) &&
                   string.Equals(name.Trim(), "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>仅允许 https 且主机位于 GitHub/Gitee 资源白名单的 URL。</summary>
        public static bool IsAllowedUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            return AllowedDownloadHosts.Contains(uri.Host);
        }

        public static bool ValidateDownloadUrl(string url)
        {
            return IsAllowedUrl(url);
        }

        public static string GetUpdateTempDirectory()
        {
            return Path.Combine(Path.GetTempPath(), UpdateFolderName);
        }

        /// <summary>清理文件名中的路径与非法字符，返回不含目录的单级文件名。</summary>
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            string s = name.Trim();
            try { s = Path.GetFileName(s); } catch { }
            if (string.IsNullOrEmpty(s)) return "";
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                if (ch < 32 || Array.IndexOf(invalid, ch) >= 0) sb.Append('_');
                else if (ch == '/' || ch == '\\' || ch == ':') sb.Append('_');
                else sb.Append(ch);
            }
            string result = sb.ToString().Trim().TrimEnd('.', ' ');
            if (result == "." || result == "..") return "";
            return result;
        }

        public static bool IsAcceptableInstallerSize(long bytes)
        {
            return bytes >= MinInstallerSizeBytes;
        }

        public static string GetPartPath(string finalPath)
        {
            return (finalPath ?? "") + ".part";
        }

        /// <summary>删除目录下遗留的 .part 临时文件，保留已下载完成的安装包；返回删除数量。</summary>
        public static int CleanupPartialFiles(string directory)
        {
            int removed = 0;
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return 0;
            try
            {
                foreach (string file in Directory.GetFiles(directory, "*.part"))
                {
                    try { File.Delete(file); removed++; } catch { }
                }
            }
            catch { }
            return removed;
        }

        public static Dictionary<string, string> ParseSha256Sums(string text)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text)) return map;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                Match m = ChecksumLineRegex.Match(line);
                if (!m.Success) continue;
                string hash = m.Groups[1].Value.ToLowerInvariant();
                string file = m.Groups[2].Value.Trim().Trim('"');
                while (file.StartsWith("./", StringComparison.Ordinal)) file = file.Substring(2);
                try
                {
                    string baseName = Path.GetFileName(file);
                    if (!string.IsNullOrEmpty(baseName)) map[baseName] = hash;
                    if (!string.IsNullOrEmpty(file)) map[file] = hash;
                }
                catch { }
            }
            return map;
        }

        public static string FindChecksum(Dictionary<string, string> checksums, string fileName)
        {
            if (checksums == null || string.IsNullOrWhiteSpace(fileName)) return null;
            string hash;
            if (checksums.TryGetValue(fileName.Trim(), out hash)) return hash;
            string baseName = SanitizeFileName(fileName);
            if (!string.IsNullOrEmpty(baseName) && checksums.TryGetValue(baseName, out hash)) return hash;
            return null;
        }

        public static UpdateCandidate SelectBestCandidate(UpdateCandidate a, UpdateCandidate b)
        {
            if (a == null) return b;
            if (b == null) return a;
            int c = a.Version.CompareTo(b.Version);
            if (c > 0) return a;
            if (c < 0) return b;
            int sa = CandidatePreferenceScore(a);
            int sb = CandidatePreferenceScore(b);
            if (sa > sb) return a;
            if (sb > sa) return b;
            return a.Source == UpdateSource.GitHub ? a : b;
        }

        private static int CandidatePreferenceScore(UpdateCandidate c)
        {
            int score = 0;
            if (c != null && c.Installer != null && ValidateDownloadUrl(c.Installer.Url)) score += 2;
            if (c != null && c.Source == UpdateSource.GitHub) score += 1;
            return score;
        }

        [DataContract]
        private sealed class ReleaseDto
        {
            [DataMember(Name = "tag_name")] public string TagName { get; set; }
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "html_url")] public string HtmlUrl { get; set; }
            [DataMember(Name = "body")] public string Body { get; set; }
            [DataMember(Name = "draft")] public bool Draft { get; set; }
            [DataMember(Name = "prerelease")] public bool Prerelease { get; set; }
            [DataMember(Name = "assets")] public List<AssetDto> Assets { get; set; }
        }

        [DataContract]
        private sealed class AssetDto
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "browser_download_url")] public string BrowserDownloadUrl { get; set; }
            [DataMember(Name = "download_url")] public string DownloadUrl { get; set; }
            [DataMember(Name = "size")] public long Size { get; set; }
        }

        /// <summary>解析 GitHub/Gitee Release JSON，并筛选出 Setup 安装包与 SHA256SUMS.txt 资产。</summary>
        public static bool TryParseReleaseJson(string json, UpdateSource source, out UpdateCandidate candidate, out string error)
        {
            candidate = null;
            error = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "响应内容为空";
                return false;
            }
            ReleaseDto dto;
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(ReleaseDto));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    dto = serializer.ReadObject(ms) as ReleaseDto;
                }
            }
            catch (Exception ex)
            {
                error = "JSON 解析失败：" + ex.Message;
                return false;
            }
            if (dto == null)
            {
                error = "Release 数据为空";
                return false;
            }
            AppVersion version;
            string tag = (dto.TagName ?? "").Trim();
            if (!TryParseVersion(tag, out version))
            {
                error = "发行版版本号格式不受支持：" + (string.IsNullOrEmpty(tag) ? "(空)" : tag);
                return false;
            }
            var c = new UpdateCandidate
            {
                Source = source,
                TagName = tag,
                Version = version,
                Title = !string.IsNullOrWhiteSpace(dto.Name) ? dto.Name.Trim() : version.ToString(),
                Body = dto.Body ?? "",
                HtmlUrl = dto.HtmlUrl ?? "",
                Assets = new List<UpdateAsset>()
            };
            if (dto.Assets != null)
            {
                foreach (AssetDto a in dto.Assets)
                {
                    if (a == null) continue;
                    string name = (a.Name ?? "").Trim();
                    string url = !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl) ? a.BrowserDownloadUrl.Trim() : (a.DownloadUrl ?? "").Trim();
                    if (name.Length == 0 || url.Length == 0) continue;
                    bool isInstaller = IsInstallerAssetName(name);
                    bool isChecksum = IsChecksumAssetName(name);
                    if (!isInstaller && !isChecksum) continue;
                    if (!ValidateDownloadUrl(url))
                    {
                        Logger.Warn("[Update] 忽略来源=" + GetSourceDisplayName(source) + " 资产=" + name + " 原因=不是白名单内的 https URL url=" + url);
                        continue;
                    }
                    var asset = new UpdateAsset
                    {
                        Name = name,
                        Url = url,
                        Size = a.Size,
                        Source = source,
                        IsInstaller = isInstaller,
                        IsChecksum = isChecksum
                    };
                    c.Assets.Add(asset);
                    if (isInstaller && c.Installer == null) c.Installer = asset;
                    if (isChecksum && c.ChecksumAsset == null) c.ChecksumAsset = asset;
                }
            }
            candidate = c;
            return true;
        }

        private sealed class SourceOutcome
        {
            public enum OutcomeKind { Ok, NoRelease, Failed }
            public OutcomeKind Kind { get; set; }
            public UpdateCandidate Candidate { get; set; }
            public string Detail { get; set; }
            public long ElapsedMs { get; set; }

            public static SourceOutcome Ok(UpdateCandidate c, long ms) { return new SourceOutcome { Kind = OutcomeKind.Ok, Candidate = c, ElapsedMs = ms }; }
            public static SourceOutcome NoRelease(string detail, long ms) { return new SourceOutcome { Kind = OutcomeKind.NoRelease, Detail = detail, ElapsedMs = ms }; }
            public static SourceOutcome Failed(string detail, long ms) { return new SourceOutcome { Kind = OutcomeKind.Failed, Detail = detail, ElapsedMs = ms }; }
        }

        private static HttpClient CreateHttpClient(string userAgentVersion)
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = true
            };
            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds);
            string uaVersion = string.IsNullOrWhiteSpace(userAgentVersion) ? "0.0.0.0" : userAgentVersion.Trim();
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "SimpleZip/" + uaVersion);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            return client;
        }

        public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken cancellationToken)
        {
            string currentText = GetCurrentVersionString();
            AppVersion current;
            if (!TryParseVersion(currentText, out current))
            {
                Logger.Warn("[Update] 当前版本号无法解析，按 0.0.0.0 处理 current=" + currentText);
                current = new AppVersion(0, 0, 0, 0);
            }
            var totalWatch = Stopwatch.StartNew();
            Logger.Info("[Update] 开始检查更新 current=" + currentText + " gitee=" + GiteeApiUrl + " github=" + GitHubApiUrl);
            try
            {
                using (var client = CreateHttpClient(currentText))
                {
                    Task<SourceOutcome> giteeTask = QuerySourceSafeAsync(client, UpdateSource.Gitee, cancellationToken);
                    Task<SourceOutcome> githubTask = QuerySourceSafeAsync(client, UpdateSource.GitHub, cancellationToken);
                    SourceOutcome[] outcomes = await Task.WhenAll(giteeTask, githubTask).ConfigureAwait(false);
                    UpdateCheckResult result = CombineOutcomes(outcomes[0], outcomes[1], current, currentText);
                    result.CheckedAtUtc = DateTime.UtcNow;
                    Logger.Info("[Update] 检查完成 status=" + result.Status + " selected=" + (result.LatestVersion ?? "-") +
                                " source=" + (result.SourceName ?? "-") + " elapsed=" + totalWatch.ElapsedMilliseconds + "ms");
                    return result;
                }
            }
            catch (OperationCanceledException)
            {
                Logger.Info("[Update] 检查已取消 elapsed=" + totalWatch.ElapsedMilliseconds + "ms");
                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.Canceled,
                    CurrentVersion = currentText,
                    CheckedAtUtc = DateTime.UtcNow,
                    GiteeStatus = "已取消",
                    GitHubStatus = "已取消",
                    ErrorMessage = "已取消检查"
                };
            }
            catch (Exception ex)
            {
                string msg = ex is TaskCanceledException ? "请求超时（" + RequestTimeoutSeconds + " 秒）" : ex.Message;
                Logger.Error("[Update] 检查更新异常", ex);
                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.Error,
                    CurrentVersion = currentText,
                    CheckedAtUtc = DateTime.UtcNow,
                    GiteeStatus = "未知",
                    GitHubStatus = "未知",
                    ErrorMessage = "检查更新失败：" + msg
                };
            }
        }

        private static async Task<SourceOutcome> QuerySourceSafeAsync(HttpClient client, UpdateSource source, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            string sourceName = GetSourceDisplayName(source);
            string api = GetSourceApiUrl(source);
            try
            {
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                using (var request = new HttpRequestMessage(HttpMethod.Get, api))
                {
                    if (source == UpdateSource.GitHub)
                        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                    using (HttpResponseMessage resp = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                    {
                        if (resp.StatusCode == HttpStatusCode.NotFound)
                        {
                            Logger.Info("[Update] 来源=" + sourceName + " 结果=NoRelease HTTP 404 elapsed=" + sw.ElapsedMilliseconds + "ms");
                            return SourceOutcome.NoRelease("尚未发布 Release (HTTP 404)", sw.ElapsedMilliseconds);
                        }
                        if (!resp.IsSuccessStatusCode)
                        {
                            string body = "";
                            try { body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false); } catch { }
                            string snippet = Shorten(body, 160);
                            string msg = "HTTP " + (int)resp.StatusCode + " " + (resp.ReasonPhrase ?? "");
                            if (!string.IsNullOrEmpty(snippet)) msg += "：" + snippet;
                            Logger.Warn("[Update] 来源=" + sourceName + " 结果=HTTP 失败 " + msg + " elapsed=" + sw.ElapsedMilliseconds + "ms");
                            return SourceOutcome.Failed(msg, sw.ElapsedMilliseconds);
                        }
                        string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        UpdateCandidate candidate;
                        string parseError;
                        if (!TryParseReleaseJson(json, source, out candidate, out parseError))
                        {
                            Logger.Warn("[Update] 来源=" + sourceName + " 结果=忽略 " + parseError + " elapsed=" + sw.ElapsedMilliseconds + "ms");
                            return SourceOutcome.NoRelease(parseError, sw.ElapsedMilliseconds);
                        }
                        Logger.Info("[Update] 来源=" + sourceName + " 结果=Ok version=" + candidate.VersionText +
                                    " installer=" + (candidate.Installer != null ? candidate.Installer.Name : "(无)") +
                                    " checksum=" + (candidate.ChecksumAsset != null ? "有" : "无") +
                                    " elapsed=" + sw.ElapsedMilliseconds + "ms");
                        return SourceOutcome.Ok(candidate, sw.ElapsedMilliseconds);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                Logger.Warn("[Update] 来源=" + sourceName + " 请求超时 elapsed=" + sw.ElapsedMilliseconds + "ms");
                return SourceOutcome.Failed("请求超时（" + RequestTimeoutSeconds + " 秒）", sw.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                string msg = ex is HttpRequestException ? ("网络请求失败：" + ex.Message) : ex.Message;
                Logger.Warn("[Update] 来源=" + sourceName + " 请求异常 " + msg + " elapsed=" + sw.ElapsedMilliseconds + "ms");
                return SourceOutcome.Failed(msg, sw.ElapsedMilliseconds);
            }
        }

        private static UpdateCheckResult CombineOutcomes(SourceOutcome gitee, SourceOutcome github, AppVersion current, string currentText)
        {
            var result = new UpdateCheckResult
            {
                CurrentVersion = currentText,
                CheckedAtUtc = DateTime.UtcNow,
                Gitee = gitee != null ? gitee.Candidate : null,
                GitHub = github != null ? github.Candidate : null,
                GiteeStatus = DescribeOutcome(gitee),
                GitHubStatus = DescribeOutcome(github),
                GiteeError = gitee != null && gitee.Kind == SourceOutcome.OutcomeKind.Failed ? gitee.Detail : null,
                GitHubError = github != null && github.Kind == SourceOutcome.OutcomeKind.Failed ? github.Detail : null
            };
            UpdateCandidate best = SelectBestCandidate(result.Gitee, result.GitHub);
            bool giteeOk = gitee != null && gitee.Kind == SourceOutcome.OutcomeKind.Ok && gitee.Candidate != null;
            bool githubOk = github != null && github.Kind == SourceOutcome.OutcomeKind.Ok && github.Candidate != null;
            if (best == null)
            {
                bool bothNoRelease = gitee != null && github != null &&
                                     gitee.Kind == SourceOutcome.OutcomeKind.NoRelease &&
                                     github.Kind == SourceOutcome.OutcomeKind.NoRelease;
                if (bothNoRelease)
                {
                    result.Status = UpdateCheckStatus.NoRelease;
                    result.ErrorMessage = "暂无发行版：Gitee 与 GitHub 均尚未发布 Release。";
                }
                else
                {
                    result.Status = UpdateCheckStatus.Error;
                    var parts = new List<string>();
                    if (gitee != null && gitee.Kind == SourceOutcome.OutcomeKind.Failed) parts.Add("Gitee：" + gitee.Detail);
                    if (github != null && github.Kind == SourceOutcome.OutcomeKind.Failed) parts.Add("GitHub：" + github.Detail);
                    if (gitee != null && gitee.Kind == SourceOutcome.OutcomeKind.NoRelease) parts.Add("Gitee：" + gitee.Detail);
                    if (github != null && github.Kind == SourceOutcome.OutcomeKind.NoRelease) parts.Add("GitHub：" + github.Detail);
                    result.ErrorMessage = "检查更新失败：" + (parts.Count > 0 ? string.Join("；", parts) : "无法获取发行版信息");
                }
                return result;
            }
            result.Selected = best;
            result.LatestVersion = best.VersionText;
            result.SourceName = best.SourceName;
            result.Title = best.Title;
            result.ReleaseNotes = best.Body;
            result.ReleaseUrl = GetPreferredReleasePageUrl(result);
            if (best.Version.CompareTo(current) > 0)
            {
                result.Status = UpdateCheckStatus.UpdateAvailable;
            }
            else
            {
                result.Status = UpdateCheckStatus.UpToDate;
            }
            return result;
        }

        private static string DescribeOutcome(SourceOutcome outcome)
        {
            if (outcome == null) return "未知";
            if (outcome.Kind == SourceOutcome.OutcomeKind.Ok && outcome.Candidate != null)
                return "发现 v" + outcome.Candidate.VersionText + "（" + outcome.ElapsedMs + " ms）";
            if (outcome.Kind == SourceOutcome.OutcomeKind.NoRelease)
                return "暂无 Release（" + outcome.ElapsedMs + " ms）" + (string.IsNullOrEmpty(outcome.Detail) ? "" : "：" + outcome.Detail);
            return "失败（" + outcome.ElapsedMs + " ms）：" + (outcome.Detail ?? "未知错误");
        }

        public static string GetPreferredReleasePageUrl(UpdateCheckResult result)
        {
            if (result != null)
            {
                if (result.Selected != null && IsAllowedUrl(result.Selected.HtmlUrl)) return result.Selected.HtmlUrl;
                if (result.GitHub != null && IsAllowedUrl(result.GitHub.HtmlUrl)) return result.GitHub.HtmlUrl;
                if (result.Gitee != null && IsAllowedUrl(result.Gitee.HtmlUrl)) return result.Gitee.HtmlUrl;
            }
            return GitHubReleasesPage;
        }

        public static bool TryOpenUrl(string url, out string error)
        {
            error = null;
            if (!IsAllowedUrl(url))
            {
                error = "链接不在允许的 https 白名单内";
                Logger.Warn("[Update] 拒绝打开 URL=" + (url ?? ""));
                return false;
            }
            try
            {
                Logger.Info("[Update] 打开链接 " + url);
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Logger.Error("[Update] 打开链接失败 " + url, ex);
                return false;
            }
        }

        public static bool TryOpenReleasePage(UpdateCheckResult result, out string error)
        {
            string url = GetPreferredReleasePageUrl(result);
            return TryOpenUrl(url, out error);
        }

        public static async Task<DownloadResult> DownloadInstallerAsync(
            UpdateAsset asset,
            UpdateAsset checksumAsset,
            IProgress<DownloadProgress> progress,
            CancellationToken cancellationToken)
        {
            if (asset == null) throw new UpdateException("未选择下载资产");
            if (!asset.IsInstaller || !IsInstallerAssetName(asset.Name))
                throw new UpdateException("资产不是有效的安装包：" + (asset.Name ?? ""));
            if (!ValidateDownloadUrl(asset.Url))
                throw new UpdateException("下载地址不在允许的 https 白名单内");
            string fileName = SanitizeFileName(asset.Name);
            if (!IsInstallerAssetName(fileName))
                throw new UpdateException("安装包文件名无效：" + asset.Name);
            string dir = GetUpdateTempDirectory();
            Directory.CreateDirectory(dir);
            CleanupPartialFiles(dir);
            string finalPath = Path.Combine(dir, fileName);
            string partPath = GetPartPath(finalPath);
            TryDelete(partPath);
            Logger.Info("[Update] 开始下载 source=" + GetSourceDisplayName(asset.Source) + " asset=" + fileName +
                        " url=" + asset.Url + " size=" + asset.Size);

            bool moved = false;
            string actualHash = null;
            long received = 0;
            long total = asset.Size;
            var sw = Stopwatch.StartNew();
            try
            {
                using (var client = CreateHttpClient(GetCurrentVersionString()))
                using (HttpResponseMessage resp = await client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode)
                        throw new UpdateException("下载失败：HTTP " + (int)resp.StatusCode + " " + (resp.ReasonPhrase ?? ""));
                    Uri finalUri = resp.RequestMessage != null ? resp.RequestMessage.RequestUri : null;
                    if (finalUri != null && !IsAllowedUrl(finalUri.AbsoluteUri))
                        throw new UpdateException("下载失败：重定向地址不在允许的 https 白名单内");
                    long contentLength = resp.Content.Headers.ContentLength ?? -1;
                    if (contentLength > 0) total = contentLength;
                    if (progress != null) progress.Report(new DownloadProgress { BytesReceived = 0, TotalBytes = total });

                    using (Stream stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var sha = SHA256.Create())
                    using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        byte[] buffer = new byte[65536];
                        long lastReportMs = -100000;
                        while (true)
                        {
                            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
                            int read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                            if (read <= 0) break;
                            await fs.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                            sha.TransformBlock(buffer, 0, read, null, 0);
                            received += read;
                            long elapsed = sw.ElapsedMilliseconds;
                            if (progress != null && (elapsed - lastReportMs >= 100 || (total > 0 && received >= total)))
                            {
                                lastReportMs = elapsed;
                                progress.Report(new DownloadProgress { BytesReceived = received, TotalBytes = total });
                            }
                        }
                        await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        byte[] hashBytes = sha.Hash;
                        actualHash = ToHex(hashBytes);
                    }
                    if (progress != null) progress.Report(new DownloadProgress { BytesReceived = received, TotalBytes = total });
                }

                if (!IsAcceptableInstallerSize(received))
                {
                    throw new UpdateException("更新包体积异常（过小）：" + received + " 字节");
                }
                if (File.Exists(finalPath)) File.Delete(finalPath);
                File.Move(partPath, finalPath);
                moved = true;
                Logger.Info("[Update] 下载完成 asset=" + fileName + " bytes=" + received + " elapsed=" + sw.ElapsedMilliseconds + "ms");

                bool checksumAssetPresent = checksumAsset != null;
                if (checksumAssetPresent)
                {
                    if (!ValidateDownloadUrl(checksumAsset.Url))
                        throw new UpdateException("更新包校验失败：SHA256SUMS.txt 地址不在白名单内");
                    Logger.Info("[Update] 下载校验文件 url=" + checksumAsset.Url);
                    string checksumText;
                    using (var client = CreateHttpClient(GetCurrentVersionString()))
                    {
                        checksumText = await DownloadStringAsync(client, checksumAsset.Url, cancellationToken).ConfigureAwait(false);
                    }
                    Dictionary<string, string> sums = ParseSha256Sums(checksumText);
                    string expected = FindChecksum(sums, fileName);
                    if (string.IsNullOrEmpty(expected)) expected = FindChecksum(sums, asset.Name);
                    if (string.IsNullOrEmpty(expected))
                        throw new UpdateException("更新包校验失败：SHA256SUMS.txt 中未找到 " + fileName + " 的记录");
                    if (!string.Equals(expected, actualHash, StringComparison.OrdinalIgnoreCase))
                    {
                        Logger.Error("[Update] SHA256 校验失败 asset=" + fileName + " expected=" + expected + " actual=" + actualHash);
                        throw new UpdateException("更新包校验失败：SHA256 不匹配");
                    }
                    Logger.Info("[Update] SHA256 校验通过 asset=" + fileName + " sha256=" + actualHash);
                    return new DownloadResult
                    {
                        FilePath = finalPath,
                        FileName = fileName,
                        Sha256 = actualHash,
                        ExpectedSha256 = expected,
                        Bytes = received,
                        Verified = true,
                        VerificationMessage = "SHA256 校验通过",
                        InstallerName = asset.Name
                    };
                }
                else
                {
                    Logger.Warn("[Update] 未提供 SHA256SUMS.txt，安装包未校验 asset=" + fileName + " sha256=" + actualHash);
                    return new DownloadResult
                    {
                        FilePath = finalPath,
                        FileName = fileName,
                        Sha256 = actualHash,
                        ExpectedSha256 = null,
                        Bytes = received,
                        Verified = false,
                        VerificationMessage = "未提供 SHA256SUMS.txt，未校验更新包完整性",
                        InstallerName = asset.Name
                    };
                }
            }
            catch (OperationCanceledException)
            {
                TryDelete(partPath);
                if (moved) TryDelete(finalPath);
                Logger.Info("[Update] 下载已取消，已清理临时文件 asset=" + fileName);
                throw;
            }
            catch (Exception ex)
            {
                TryDelete(partPath);
                if (moved) TryDelete(finalPath);
                Logger.Error("[Update] 下载/校验失败 asset=" + fileName + " url=" + asset.Url, ex);
                throw;
            }
        }

        private static async Task<string> DownloadStringAsync(HttpClient client, string url, CancellationToken ct)
        {
            using (HttpResponseMessage resp = await client.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode)
                    throw new UpdateException("更新包校验失败：无法下载 SHA256SUMS.txt（HTTP " + (int)resp.StatusCode + "）");
                Uri finalUri = resp.RequestMessage != null ? resp.RequestMessage.RequestUri : null;
                if (finalUri != null && !IsAllowedUrl(finalUri.AbsoluteUri))
                    throw new UpdateException("更新包校验失败：校验文件重定向地址不在白名单内");
                string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (text.Length > 2 * 1024 * 1024)
                    throw new UpdateException("更新包校验失败：SHA256SUMS.txt 内容过大");
                return text;
            }
        }

        public static bool TryStartInstaller(string filePath, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                {
                    error = "安装包文件不存在";
                    Logger.Warn("[Update] 启动安装器失败：文件不存在 path=" + (filePath ?? ""));
                    return false;
                }
                string full = Path.GetFullPath(filePath);
                string tempRoot = Path.GetFullPath(GetUpdateTempDirectory()).TrimEnd('\\') + "\\";
                if (!full.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase))
                {
                    error = "安装包不在更新缓存目录内";
                    Logger.Warn("[Update] 拒绝启动缓存目录外的文件 path=" + full);
                    return false;
                }
                if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    error = "安装包不是 exe 文件";
                    return false;
                }
                if (!IsAcceptableInstallerSize(new FileInfo(full).Length))
                {
                    error = "安装包体积异常";
                    return false;
                }
                var psi = new ProcessStartInfo(full)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(full)
                };
                Process p = Process.Start(psi);
                Logger.Info("[Update] 启动安装器 path=" + full + " pid=" + (p != null ? p.Id.ToString(CultureInfo.InvariantCulture) : "?"));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Logger.Error("[Update] 启动安装器异常 path=" + (filePath ?? ""), ex);
                return false;
            }
        }

        public static void RevealUpdateFile(string filePath)
        {
            Logger.Info("[Update] 打开安装包所在文件夹 path=" + (filePath ?? ""));
            ExplorerReveal.Reveal(filePath);
        }

        public static string BuildNotesSummary(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return "（发行版未填写更新说明）";
            string s = body.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            const int max = 4000;
            if (s.Length > max) s = s.Substring(0, max).TrimEnd() + "\n…";
            return s;
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }

        private static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        // ================= 无窗口纯逻辑自检 =================

        public static bool RunSelfTests(out string report)
        {
            var lines = new List<string>();
            int passed = 0;
            int failed = 0;
            Action<string, Action> test = (name, action) =>
            {
                try
                {
                    action();
                    passed++;
                    lines.Add("[PASS] " + name);
                }
                catch (Exception ex)
                {
                    failed++;
                    lines.Add("[FAIL] " + name + " -> " + ex.Message);
                }
            };

            test("版本解析：YYYYMMDDNN 与 v 前缀", () =>
            {
                AppVersion v3, v6, v6v, ignored;
                Assert(TryParseVersion("2026123003", out v3), "解析 2026123003 失败");
                Assert(TryParseVersion("2026123006", out v6), "解析 2026123006 失败");
                Assert(TryParseVersion("v2026123006", out v6v), "解析 v2026123006 失败");
                Assert(v6.CompareTo(v3) > 0, "2026123006 应大于 2026123003");
                Assert(v6.CompareTo(v6v) == 0, "v 前缀应等价");
                Assert(v6.ToString() == "2026123006", "ToString 格式错误: " + v6);
                Assert(v3.ToString() == "2026123003", "ToString 格式错误: " + v3);
                Assert(!TryParseVersion("2026123000", out ignored), "序号 00 不应接受");
                Assert(!TryParseVersion("20261230061", out ignored), "11 位版本号不应接受");
                Assert(!TryParseVersion("20261230", out ignored), "8 位版本号不应接受");
                string cur = GetCurrentVersionString();
                AppVersion curV;
                Assert(TryParseVersion(cur, out curV) && cur == curV.ToString(), "当前版本应为 YYYYMMDDNN: " + cur);
            });
            test("版本解析：兼容旧 YYYY.MM.DD.N 与 YYYYMMDD-N，忽略 26.06", () =>
            {
                AppVersion oldDot, oldHyph, cur, ignored;
                Assert(TryParseVersion("2026.12.30.5", out oldDot), "旧四段格式解析失败");
                Assert(oldDot.ToString() == "2026123005", "旧四段格式转 10 位失败: " + oldDot);
                Assert(TryParseVersion("v2026.12.30.2", out oldDot), "旧四段 v 前缀解析失败");
                Assert(oldDot.ToString() == "2026123002", "旧四段 v 前缀转 10 位失败: " + oldDot);
                Assert(TryParseVersion("2026123006", out cur), "新格式解析失败");
                Assert(cur.CompareTo(oldDot) > 0, "2026123006 应大于 2026.12.30.2");
                Assert(CompareVersions("2026123006", "2026.12.30.5") == 1, "2026123006 应大于 2026.12.30.5");
                Assert(CompareVersions("2026123003", "2026123006") == -1, "2026123003 应小于 2026123006");
                Assert(TryParseVersion("20261229-3", out oldHyph), "旧连字符格式解析失败");
                Assert(oldHyph.ToString() == "2026122903", "旧连字符格式转 10 位失败: " + oldHyph);
                Assert(cur.CompareTo(oldHyph) > 0, "跨日比较错误");
                Assert(!TryParseVersion("26.06", out ignored), "26.06 应被忽略");
                Assert(!TryParseVersion("v26.06", out ignored), "v26.06 应被忽略");
                Assert(!TryParseVersion("2026.12.30", out ignored), "三段版本号不应接受");
                Assert(!TryParseVersion("2026.13.40.1", out ignored), "旧格式非法日期不应接受");
                Assert(!TryParseVersion("2026134006", out ignored), "新格式非法日期不应接受");
                UpdateCandidate oldCandidate;
                string parseErr;
                Assert(TryParseReleaseJson("{\"tag_name\":\"2026.12.30.5\",\"assets\":[]}", UpdateSource.Gitee, out oldCandidate, out parseErr), "旧格式 Release JSON 应兼容: " + parseErr);
                Assert(oldCandidate.VersionText == "2026123005", "旧格式 Release 版本显示错误: " + oldCandidate.VersionText);
            });
            test("资产筛选：仅 Setup exe 与 SHA256SUMS.txt", () =>
            {
                Assert(IsInstallerAssetName("SimpleZip-Setup-2026123004.exe"), "Setup 应识别");
                Assert(!IsInstallerAssetName("SimpleZip-2026123004-win64.zip"), "portable zip 不应识别为安装包");
                Assert(!IsInstallerAssetName("SimpleZip-Setup-2026123004.msi"), "msi 不应识别");
                Assert(!IsInstallerAssetName("..\\SimpleZip-Setup-2026123004.exe"), "带路径不应识别");
                Assert(IsChecksumAssetName("SHA256SUMS.txt"), "SHA256SUMS 应识别");
                Assert(!IsChecksumAssetName("SHA256SUMS.txt.bak"), "非校验文件不应识别");
            });
            test("JSON 解析：GitHub 样例与资产筛选", () =>
            {
                string json = "{\"tag_name\":\"v2026123006\",\"name\":\"简单压缩 2026123006\",\"html_url\":\"https://github.com/976112643/SimpleZip/releases/tag/v2026123006\",\"body\":\"## 更新\\n- 新增检查更新\",\"assets\":[{\"name\":\"SimpleZip-Setup-2026123006.exe\",\"browser_download_url\":\"https://github.com/976112643/SimpleZip/releases/download/v2026123006/SimpleZip-Setup-2026123006.exe\",\"size\":3200000},{\"name\":\"SimpleZip-2026123006-win64.zip\",\"browser_download_url\":\"https://github.com/976112643/SimpleZip/releases/download/v2026123006/SimpleZip-2026123006-win64.zip\",\"size\":5000000},{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"https://github.com/976112643/SimpleZip/releases/download/v2026123006/SHA256SUMS.txt\",\"size\":200}]}";
                UpdateCandidate c;
                string err;
                Assert(TryParseReleaseJson(json, UpdateSource.GitHub, out c, out err), "GitHub JSON 解析失败: " + err);
                Assert(c.VersionText == "2026123006", "版本错误: " + c.VersionText);
                Assert(c.Title == "简单压缩 2026123006", "标题错误");
                Assert(c.Body.Contains("新增检查更新"), "发行说明解析错误");
                Assert(c.Installer != null && c.Installer.Name == "SimpleZip-Setup-2026123006.exe", "安装包资产筛选错误");
                Assert(c.ChecksumAsset != null && c.ChecksumAsset.Name == "SHA256SUMS.txt", "校验资产筛选错误");
                Assert(c.Assets.Count == 2, "应只保留安装包与校验文件，实际=" + c.Assets.Count);
            });
            test("JSON 解析：Gitee 样例（download_url）", () =>
            {
                string json = "{\"tag_name\":\"2026123006\",\"name\":\"SimpleZip 2026123006\",\"html_url\":\"https://gitee.com/id0911/SimpleZip/releases/tag/v2026123006\",\"body\":\"Gitee 发行说明\",\"assets\":[{\"name\":\"SimpleZip-Setup-2026123006.exe\",\"download_url\":\"https://gitee.com/id0911/SimpleZip/releases/download/v2026123006/SimpleZip-Setup-2026123006.exe\",\"size\":3200000},{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"https://gitee.com/id0911/SimpleZip/releases/download/v2026123006/SHA256SUMS.txt\",\"size\":200}]}";
                UpdateCandidate c;
                string err;
                Assert(TryParseReleaseJson(json, UpdateSource.Gitee, out c, out err), "Gitee JSON 解析失败: " + err);
                Assert(c.VersionText == "2026123006", "Gitee 版本错误: " + c.VersionText);
                Assert(c.Installer != null && c.Installer.Url.Contains("gitee.com"), "Gitee 安装包地址解析错误");
                Assert(c.ChecksumAsset != null, "Gitee 校验资产未识别");
            });
            test("JSON 解析：忽略白名单外资产 URL 与旧版本号", () =>
            {
                string json = "{\"tag_name\":\"v2026123006\",\"assets\":[{\"name\":\"SimpleZip-Setup-2026123006.exe\",\"browser_download_url\":\"https://evil.example.com/SimpleZip-Setup-2026123006.exe\"}]}";
                UpdateCandidate c;
                string err;
                Assert(TryParseReleaseJson(json, UpdateSource.GitHub, out c, out err), "白名单外资产不应导致解析失败");
                Assert(c.Installer == null, "白名单外安装包不应被选中");
                string oldJson = "{\"tag_name\":\"26.06\",\"name\":\"old\"}";
                Assert(!TryParseReleaseJson(oldJson, UpdateSource.GitHub, out c, out err), "旧版本号应被忽略");
            });
            test("选择最佳候选：版本优先，同版本优先带安装包直链，其次 GitHub", () =>
            {
                UpdateCandidate g1 = new UpdateCandidate { Source = UpdateSource.Gitee, Version = new AppVersion(2026, 12, 30, 4), Installer = new UpdateAsset { Name = "SimpleZip-Setup-2026123004.exe", Url = "https://gitee.com/id0911/SimpleZip/releases/download/x.exe" } };
                UpdateCandidate gh1 = new UpdateCandidate { Source = UpdateSource.GitHub, Version = new AppVersion(2026, 12, 30, 4) };
                Assert(SelectBestCandidate(g1, gh1) == g1, "同版本应优先有安装包直链的候选");
                UpdateCandidate g2 = new UpdateCandidate { Source = UpdateSource.Gitee, Version = new AppVersion(2026, 12, 30, 4), Installer = g1.Installer };
                UpdateCandidate gh2 = new UpdateCandidate { Source = UpdateSource.GitHub, Version = new AppVersion(2026, 12, 30, 4), Installer = new UpdateAsset { Name = "SimpleZip-Setup-2026123004.exe", Url = "https://github.com/976112643/SimpleZip/releases/download/x.exe" } };
                Assert(SelectBestCandidate(g2, gh2) == gh2, "同版本均有安装包时应优先 GitHub");
                UpdateCandidate newer = new UpdateCandidate { Source = UpdateSource.Gitee, Version = new AppVersion(2026, 12, 30, 5) };
                Assert(SelectBestCandidate(newer, gh2) == newer, "更高版本应优先");
            });
            test("SHA256SUMS 解析与匹配", () =>
            {
                string h1 = new string('a', 64);
                string h2 = new string('B', 64);
                string text = "# comment\r\n" + h1 + "  SimpleZip-Setup-2026123004.exe\r\n" + h2 + " *SimpleZip-2026123004-win64.zip\r\ninvalid line\r\n";
                Dictionary<string, string> sums = ParseSha256Sums(text);
                Assert(FindChecksum(sums, "SimpleZip-Setup-2026123004.exe") == h1, "Setup 校验值匹配错误");
                Assert(FindChecksum(sums, "SimpleZip-2026123004-win64.zip") == h2.ToLowerInvariant(), "zip 校验值应转小写");
                Assert(FindChecksum(sums, "missing.exe") == null, "不存在的文件不应匹配");
            });
            test("URL 白名单：仅允许 https + GitHub/Gitee 主机", () =>
            {
                Assert(IsAllowedUrl("https://github.com/976112643/SimpleZip/releases/download/v1/SimpleZip-Setup-1.exe"), "GitHub https 应允许");
                Assert(IsAllowedUrl("https://objects.githubusercontent.com/file"), "GitHub CDN 应允许");
                Assert(IsAllowedUrl("https://gitee.com/id0911/SimpleZip/releases/download/v1/x.exe"), "Gitee https 应允许");
                Assert(!IsAllowedUrl("http://github.com/976112643/SimpleZip/releases/download/v1/x.exe"), "http 应拒绝");
                Assert(!IsAllowedUrl("https://evil.example.com/SimpleZip-Setup-1.exe"), "非白名单主机应拒绝");
                Assert(!IsAllowedUrl("https://github.com.evil.example/SimpleZip-Setup-1.exe"), "仿冒主机应拒绝");
                Assert(!IsAllowedUrl("https://github.com@evil.example/x.exe"), "userinfo 仿冒应拒绝");
                Assert(!IsAllowedUrl("ftp://github.com/x.exe"), "ftp 应拒绝");
                Assert(!IsAllowedUrl(""), "空 URL 应拒绝");
            });
            test("文件名清理与 .part 清理", () =>
            {
                Assert(SanitizeFileName("..\\..\\SimpleZip-Setup-2026123004.exe") == "SimpleZip-Setup-2026123004.exe", "路径穿越清理失败");
                string cleaned = SanitizeFileName("SimpleZip-Setup-a<b>c?.exe");
                Assert(cleaned.IndexOf('<') < 0 && cleaned.IndexOf('>') < 0 && cleaned.IndexOf('?') < 0, "非法字符未清理: " + cleaned);
                string dir = Path.Combine(Path.GetTempPath(), "SimpleZip-Update-SelfTest-" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(dir);
                    string part = Path.Combine(dir, "SimpleZip-Setup-2026123004.exe.part");
                    string keep = Path.Combine(dir, "SimpleZip-Setup-2026123004.exe");
                    File.WriteAllText(part, "partial");
                    File.WriteAllText(keep, "complete");
                    int removed = CleanupPartialFiles(dir);
                    Assert(removed == 1, "应删除 1 个 .part，实际=" + removed);
                    Assert(!File.Exists(part), ".part 未清理");
                    Assert(File.Exists(keep), "已下载文件不应被清理");
                }
                finally
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            });
            test("下载体积下限与临时目录/Part 路径", () =>
            {
                Assert(!IsAcceptableInstallerSize(1024), "1KB 应视为过小");
                Assert(!IsAcceptableInstallerSize(MinInstallerSizeBytes - 1), "小于下限应拒绝");
                Assert(IsAcceptableInstallerSize(MinInstallerSizeBytes), "等于下限应允许");
                Assert(GetPartPath("C:\\Temp\\a.exe") == "C:\\Temp\\a.exe.part", "Part 路径错误");
                Assert(GetUpdateTempDirectory().EndsWith(UpdateFolderName, StringComparison.OrdinalIgnoreCase), "临时目录错误");
            });

            var reportBuilder = new StringBuilder();
            reportBuilder.AppendLine("SimpleZip 更新模块自检: passed=" + passed + " failed=" + failed);
            foreach (string line in lines)
            {
                reportBuilder.AppendLine(line);
                Logger.Info("[Update][SelfTest] " + line);
            }
            report = reportBuilder.ToString();
            Logger.Info("[Update][SelfTest] 完成 passed=" + passed + " failed=" + failed);
            return failed == 0;
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
    }
}
