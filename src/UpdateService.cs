using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CapsLockLite
{
    /// <summary>Where an update source came from.</summary>
    internal static class UpdateSourceIds
    {
        public const string Gitee = "gitee";
        public const string GitHub = "github";
    }

    /// <summary>Downloadable asset pair of one release on one hosting site.</summary>
    internal sealed class UpdateSource
    {
        public string Id;
        public string ZipName;
        public string ZipUrl;
        public string SumsUrl;
        public string ManifestUrl;
    }

    /// <summary>A release as reported by one hosting site.</summary>
    internal sealed class UpdateRelease
    {
        public Version ParsedVersion;
        public string Tag = "";
        public string VersionText = "";
        public string Name = "";
        public string Notes = "";
        public string Summary = "";
        public string HtmlUrl = "";
        public List<UpdateSource> Sources = new List<UpdateSource>();
    }

    internal sealed class UpdateCheckResult
    {
        public bool Success;
        public bool UpdateAvailable;
        public UpdateRelease Release;
        public string Error;
        public string PartialError;
    }

    internal sealed class UpdateFileEntry
    {
        public string RelativePath;
        public string StagedPath;
        public string Sha256;
    }

    internal sealed class UpdateStageResult
    {
        public bool Success;
        public string StagingDirectory;
        public string PackageDirectory;
        public string ExePath;
        public string InterceptionDllPath;
        public string Sha256;
        public string ExeSha256;
        public string SourceId;
        public string Error;
        public List<UpdateFileEntry> Files = new List<UpdateFileEntry>();
    }

    /// <summary>
    /// Release discovery and download for the self updater. Both repositories keep
    /// an update.json on main with the current version and summary; reading that
    /// file replaces the release APIs (Gitee's anonymous release API is rate-limited
    /// to 403). The higher manifest wins and Gitee release assets are tried first
    /// because they are hosted in mainland China.
    /// </summary>
    internal static class UpdateService
    {
        internal const string GiteeUpdateManifestUrl = "https://gitee.com/jiekemt/CapsLockLite/raw/main/update.json";
        internal const string GitHubUpdateManifestRawUrl = "https://raw.githubusercontent.com/jiekemt/CapsLockLite/main/update.json";
        internal const string GitHubUpdateManifestUrl = "https://api.github.com/repos/jiekemt/CapsLockLite/contents/update.json?ref=main";
        internal const string GitHubUpdateManifestJsDelivrUrl = "https://gcore.jsdelivr.net/gh/jiekemt/CapsLockLite@main/update.json";
        internal const string GitHubUpdateManifestJsDelivrAltUrl = "https://testingcf.jsdelivr.net/gh/jiekemt/CapsLockLite@main/update.json";
        internal static readonly string[] GitHubUpdateManifestUrls = new string[]
        {
            GitHubUpdateManifestRawUrl,
            GitHubUpdateManifestUrl,
            GitHubUpdateManifestJsDelivrUrl,
            GitHubUpdateManifestJsDelivrAltUrl
        };
        internal const string GitHubAssetBase = "https://github.com/jiekemt/CapsLockLite/releases/download/";
        internal const string GitHubReleasePage = "https://github.com/jiekemt/CapsLockLite/releases/tag/";
        internal const string GiteeReleasePage = "https://gitee.com/jiekemt/CapsLockLite/releases/tag/";
        internal const string GiteeAssetBase = "https://gitee.com/jiekemt/CapsLockLite/releases/download/";
        internal const string WindowsAssetSuffix = "-win64.zip";
        internal const string SumsAssetName = "SHA256SUMS.txt";
        internal const string UpdateManifestAssetName = "update.json";
        internal const string MainExeName = "CapsLockLite.exe";
        internal const string InterceptionDllName = "interception.dll";
        private const long MaxApiBytes = 512L * 1024;
        private const long MaxPackageBytes = 100L * 1024 * 1024;
        private const int ApiTimeoutMs = 15000;
        private const int DownloadTimeoutMs = 300000;

        /// <summary>
        /// Test seam: when set, API bodies are fetched through this delegate
        /// instead of the network. Always null in production.
        /// </summary>
        internal static Func<string, string> TestFetcher;

        // ---- pure helpers (exercised by the self-test) ---------------------

        internal static bool TryParseTagVersion(string tag, out Version version)
        {
            version = null;
            if (string.IsNullOrEmpty(tag)) return false;
            string text = tag.Trim();
            if (text.Length > 0 && (text[0] == 'v' || text[0] == 'V')) text = text.Substring(1);
            string[] parts = text.Split('.');
            if (parts.Length < 2 || parts.Length > 3) return false;
            int[] numbers = new int[3];
            for (int i = 0; i < parts.Length; i++)
            {
                int value;
                if (parts[i].Length == 0 || parts[i].Length > 6) return false;
                for (int c = 0; c < parts[i].Length; c++)
                {
                    if (parts[i][c] < '0' || parts[i][c] > '9') return false;
                }
                if (!int.TryParse(parts[i], out value)) return false;
                numbers[i] = value;
            }
            version = new Version(numbers[0], numbers[1], numbers[2]);
            return true;
        }

        internal static bool IsNewer(string remoteTag, string currentVersion)
        {
            Version remote, current;
            if (!TryParseTagVersion(remoteTag, out remote)) return false;
            if (!TryParseTagVersion(currentVersion, out current)) return false;
            return remote > current;
        }

        internal static bool ShouldCheckNow(string frequency, long lastUnix, long nowUnix)
        {
            string normalized = UpdateFrequency.Normalize(frequency);
            if (normalized == UpdateFrequency.Never) return false;
            if (normalized == UpdateFrequency.Every) return true;
            if (lastUnix <= 0) return true;
            // A clock moved backwards makes the stored stamp look like the future;
            // treat that as due instead of suppressing checks for years.
            if (lastUnix > nowUnix) return true;
            return nowUnix - lastUnix >= 7L * 24L * 60L * 60L;
        }

        internal static long UnixNow()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        internal static Dictionary<string, string> ParseSha256Sums(string text)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return result;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                int split = line.IndexOf(' ');
                if (split < 0) split = line.IndexOf('\t');
                if (split <= 0) continue;
                string hash = line.Substring(0, split).Trim();
                string name = line.Substring(split + 1).Trim();
                if (name.StartsWith("*", StringComparison.Ordinal)) name = name.Substring(1);
                if (!IsSha256Hex(hash) || name.Length == 0) continue;
                result[name] = hash.ToLowerInvariant();
            }
            return result;
        }

        private static bool IsSha256Hex(string value)
        {
            if (value == null || value.Length != 64) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        internal static bool IsAllowedAssetUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            string host = uri.Host.ToLowerInvariant();
            return host == "github.com" || host == "api.github.com" || host == "objects.githubusercontent.com"
                || host == "gitee.com" || host == "raw.giteeusercontent.com";
        }

        /// <summary>
        /// Release asset links are deterministic from the version tag on both
        /// hosts: CapsLockLite-vX.Y.Z-win64.zip plus SHA256SUMS.txt next to it.
        /// Gitee is listed first because its direct downloads stay fast in
        /// mainland China; a missing or not-yet-synced Gitee asset falls back to
        /// GitHub in DownloadAndStage.
        /// </summary>
        private static void AddReleaseSources(UpdateRelease release)
        {
            if (release == null || string.IsNullOrEmpty(release.Tag)) return;
            string tag = Uri.EscapeDataString(release.Tag);
            string zipName = "CapsLockLite-" + release.Tag + WindowsAssetSuffix;
            UpdateSource gitee = new UpdateSource();
            gitee.Id = UpdateSourceIds.Gitee;
            gitee.ZipName = zipName;
            gitee.ZipUrl = GiteeAssetBase + tag + "/" + Uri.EscapeDataString(zipName);
            gitee.SumsUrl = GiteeAssetBase + tag + "/" + SumsAssetName;
            gitee.ManifestUrl = GiteeAssetBase + tag + "/" + UpdateManifestAssetName;
            release.Sources.Add(gitee);
            UpdateSource github = new UpdateSource();
            github.Id = UpdateSourceIds.GitHub;
            github.ZipName = zipName;
            github.ZipUrl = GitHubAssetBase + tag + "/" + Uri.EscapeDataString(zipName);
            github.SumsUrl = GitHubAssetBase + tag + "/" + SumsAssetName;
            github.ManifestUrl = GitHubAssetBase + tag + "/" + UpdateManifestAssetName;
            release.Sources.Add(github);
        }

        private static UpdateRelease ParseManifestRelease(string json, string sourceId, out string error)
        {
            error = "";
            Version version;
            string summary;
            if (!TryParseManifest(json, out version, out summary))
            {
                string label = sourceId == UpdateSourceIds.Gitee ? "Gitee" : "GitHub";
                error = label + "：仓库 update.json 无效或缺少 version / summary";
                return null;
            }
            UpdateRelease release = new UpdateRelease();
            release.ParsedVersion = version;
            release.VersionText = version.ToString(3);
            release.Tag = "v" + release.VersionText;
            release.Name = "CapsLock Lite " + release.VersionText;
            release.Summary = summary;
            release.HtmlUrl = (sourceId == UpdateSourceIds.Gitee ? GiteeReleasePage : GitHubReleasePage)
                + Uri.EscapeDataString(release.Tag);
            AddReleaseSources(release);
            return release;
        }

        /// <summary>Picks the highest version that has a verified download source; merges equal-version sources.</summary>
        internal static UpdateRelease SelectBestRelease(IEnumerable<UpdateRelease> candidates)
        {
            if (candidates == null) return null;
            UpdateRelease best = null;
            foreach (UpdateRelease r in candidates)
            {
                if (r == null || r.ParsedVersion == null || r.Sources == null || r.Sources.Count == 0) continue;
                if (best == null || r.ParsedVersion > best.ParsedVersion)
                {
                    UpdateRelease copy = new UpdateRelease();
                    copy.ParsedVersion = r.ParsedVersion;
                    copy.Tag = r.Tag;
                    copy.VersionText = r.VersionText;
                    copy.Name = r.Name;
                    copy.Notes = r.Notes;
                    copy.Summary = r.Summary;
                    copy.HtmlUrl = r.HtmlUrl;
                    copy.Sources.AddRange(r.Sources);
                    best = copy;
                }
                else if (r.ParsedVersion == best.ParsedVersion)
                {
                    for (int i = 0; i < r.Sources.Count; i++)
                    {
                        bool have = false;
                        for (int j = 0; j < best.Sources.Count; j++)
                            if (best.Sources[j].Id == r.Sources[i].Id && string.Equals(best.Sources[j].ZipUrl, r.Sources[i].ZipUrl, StringComparison.Ordinal)) have = true;
                        if (!have) best.Sources.Add(r.Sources[i]);
                    }
                    if (string.IsNullOrEmpty(best.Notes) && !string.IsNullOrEmpty(r.Notes)) best.Notes = r.Notes;
                    if (string.IsNullOrEmpty(best.Summary) && !string.IsNullOrEmpty(r.Summary)) best.Summary = r.Summary;
                    if (string.IsNullOrEmpty(best.Name) && !string.IsNullOrEmpty(r.Name)) best.Name = r.Name;
                    if (string.IsNullOrEmpty(best.HtmlUrl) && !string.IsNullOrEmpty(r.HtmlUrl)) best.HtmlUrl = r.HtmlUrl;
                }
            }
            if (best != null) best.Sources.Sort(delegate(UpdateSource a, UpdateSource b)
            {
                int ao = a.Id == UpdateSourceIds.Gitee ? 0 : 1;
                int bo = b.Id == UpdateSourceIds.Gitee ? 0 : 1;
                return ao.CompareTo(bo);
            });
            return best;
        }

        private static string ReadString(Dictionary<string, object> obj, string key)
        {
            object value;
            if (obj.TryGetValue(key, out value) && value != null) return value.ToString();
            return "";
        }

        // ---- release discovery ---------------------------------------------

        internal static UpdateCheckResult CheckLatest()
        {
            UpdateCheckResult result = new UpdateCheckResult();
            List<UpdateRelease> all = new List<UpdateRelease>();
            List<string> errors = new List<string>();

            // Both repositories carry the same hand-authored update.json on main.
            // Gitee's raw file is the fast anonymous source in mainland China.
            // The GitHub copy goes raw direct -> Contents API -> jsDelivr mirrors:
            // direct is freshest and avoids the anonymous API quota; the API is
            // still fresh when available; jsDelivr is only the final fallback.
            try
            {
                string json = FetchApiText(GiteeUpdateManifestUrl, null);
                string manifestError;
                UpdateRelease parsed = ParseManifestRelease(json, UpdateSourceIds.Gitee, out manifestError);
                if (parsed != null) all.Add(parsed);
                else errors.Add(manifestError);
            }
            catch (Exception ex) { errors.Add("Gitee：" + ex.Message); }

            string githubError = null;
            for (int i = 0; i < GitHubUpdateManifestUrls.Length; i++)
            {
                string url = GitHubUpdateManifestUrls[i];
                try
                {
                    string accept = url == GitHubUpdateManifestUrl
                        ? "application/vnd.github.raw+json" : null;
                    string json = FetchApiText(url, accept);
                    string manifestError;
                    UpdateRelease parsed = ParseManifestRelease(json, UpdateSourceIds.GitHub, out manifestError);
                    if (parsed != null)
                    {
                        all.Add(parsed);
                        githubError = null;
                        break;
                    }
                    githubError = manifestError;
                }
                catch (Exception ex) { githubError = "GitHub：" + ex.Message; }
            }
            if (githubError != null) errors.Add(githubError);

            if (all.Count == 0)
            {
                result.Success = false;
                result.Error = errors.Count > 0 ? string.Join("；", errors) : "更新源没有返回可用的版本信息。";
                return result;
            }

            UpdateRelease best = SelectBestRelease(all);
            if (best == null)
            {
                result.Success = false;
                result.Error = errors.Count > 0 ? string.Join("；", errors) : "更新源没有返回可用的版本信息。";
                return result;
            }
            result.Success = true;
            result.Release = best;
            Version current;
            if (!TryParseTagVersion(AppInfo.Version, out current)) current = new Version(0, 0, 0);
            result.UpdateAvailable = best.ParsedVersion > current;
            // The summary comes from the same hand-authored update.json; a manifest
            // without a summary is rejected by ParseManifestRelease rather than
            // leaving the notice blank.
            result.PartialError = errors.Count > 0 ? string.Join("；", errors) : null;
            return result;
        }

        private static string FetchApiText(string url, string accept)
        {
            Func<string, string> test = TestFetcher;
            if (test != null) return test(url) ?? "";
            return HttpGetText(url, accept, ApiTimeoutMs, MaxApiBytes);
        }

        private static string HttpGetText(string url, string accept, int timeoutMs, long maxBytes)
        {
            PrepareTls();
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = timeoutMs;
            request.ReadWriteTimeout = timeoutMs;
            request.AllowAutoRedirect = true;
            request.UserAgent = "CapsLockLite/" + AppInfo.Version;
            if (!string.IsNullOrEmpty(accept)) request.Accept = accept;
            using (WebResponse response = request.GetResponse())
            using (Stream stream = response.GetResponseStream())
            using (MemoryStream buffer = new MemoryStream())
            {
                byte[] block = new byte[32768];
                int read;
                while ((read = stream.Read(block, 0, block.Length)) > 0)
                {
                    buffer.Write(block, 0, read);
                    if (buffer.Length > maxBytes) throw new InvalidDataException("响应内容超过大小上限");
                }
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        }

        private static void PrepareTls()
        {
            // Older .NET Framework defaults negotiate TLS 1.0; GitHub/Gitee need 1.2+.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        // ---- download, verify, extract -------------------------------------

        internal static UpdateStageResult DownloadAndStage(UpdateRelease release, Action<int> progress)
        {
            UpdateStageResult result = new UpdateStageResult();
            if (release == null || release.Sources == null || release.Sources.Count == 0)
            {
                result.Error = "没有可用的更新下载源。";
                return result;
            }
            string root = Path.Combine(Path.GetTempPath(), "CapsLockLite-update-" + Guid.NewGuid().ToString("N"));
            List<string> errors = new List<string>();
            try
            {
                Directory.CreateDirectory(root);
                for (int s = 0; s < release.Sources.Count; s++)
                {
                    UpdateSource source = release.Sources[s];
                    string attemptDir = Path.Combine(root, "try-" + s);
                    try
                    {
                        Directory.CreateDirectory(attemptDir);
                        ReportProgress(progress, 0);
                        string sumsText = HttpGetText(source.SumsUrl, null, 30000, MaxApiBytes);
                        Dictionary<string, string> sums = ParseSha256Sums(sumsText);
                        string expected;
                        if (!sums.TryGetValue(source.ZipName, out expected))
                            throw new InvalidDataException("校验文件中没有 " + source.ZipName + " 的 SHA-256");
                        string zipPath = Path.Combine(attemptDir, source.ZipName);
                        HttpDownload(source.ZipUrl, zipPath, progress);
                        ReportProgress(progress, 100);
                        string actual = Sha256OfFile(zipPath);
                        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("SHA-256 校验失败");

                        string extractDir = Path.Combine(attemptDir, "files");
                        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
                        ZipFile.ExtractToDirectory(zipPath, extractDir);
                        string exe = Path.Combine(extractDir, MainExeName);
                        if (!File.Exists(exe)) throw new InvalidDataException("更新包里没有 " + MainExeName);
                        FileVersionInfo vi = FileVersionInfo.GetVersionInfo(exe);
                        Version packageVersion = new Version(vi.FileMajorPart, vi.FileMinorPart, vi.FileBuildPart);
                        if (release.ParsedVersion != null && packageVersion != release.ParsedVersion)
                            throw new InvalidDataException("更新包内程序版本 " + packageVersion + " 与目标版本 " + release.ParsedVersion + " 不一致");
                        List<UpdateFileEntry> packageFiles = SelfUpdater.CollectPackageFiles(extractDir);
                        if (packageFiles.Count == 0) throw new InvalidDataException("更新包里没有可替换的文件");
                        result.Success = true;
                        result.StagingDirectory = attemptDir;
                        result.PackageDirectory = extractDir;
                        result.Files = packageFiles;
                        result.ExePath = exe;
                        string dll = Path.Combine(extractDir, InterceptionDllName);
                        result.InterceptionDllPath = File.Exists(dll) ? dll : null;
                        result.Sha256 = actual.ToLowerInvariant();
                        result.ExeSha256 = Sha256OfFile(exe).ToLowerInvariant();
                        result.SourceId = source.Id;
                        return result;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(source.Id + "：" + ex.Message);
                        try { if (Directory.Exists(attemptDir)) Directory.Delete(attemptDir, true); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            result.Error = errors.Count > 0 ? string.Join("；", errors) : "下载更新失败。";
            return result;
        }

        private static void HttpDownload(string url, string path, Action<int> progress)
        {
            PrepareTls();
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 60000;
            request.AllowAutoRedirect = true;
            request.UserAgent = "CapsLockLite/" + AppInfo.Version;
            Stopwatch clock = Stopwatch.StartNew();
            using (WebResponse response = request.GetResponse())
            using (Stream input = response.GetResponseStream())
            using (FileStream output = File.Create(path))
            {
                long contentLength = response.ContentLength;
                if (contentLength > MaxPackageBytes) throw new InvalidDataException("更新包大小异常");
                byte[] buffer = new byte[81920];
                long total = 0;
                int lastPercent = -1;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (clock.ElapsedMilliseconds > DownloadTimeoutMs) throw new TimeoutException("下载超时");
                    total += read;
                    if (total > MaxPackageBytes) throw new InvalidDataException("更新包超过大小上限");
                    output.Write(buffer, 0, read);
                    if (contentLength > 0)
                    {
                        int percent = (int)Math.Min(100, total * 100 / contentLength);
                        if (percent != lastPercent) { lastPercent = percent; ReportProgress(progress, percent); }
                    }
                }
            }
        }

        private static void ReportProgress(Action<int> progress, int percent)
        {
            if (progress != null)
            {
                try { progress(percent); } catch { }
            }
        }

        /// <summary>
        /// Reads the hand-authored update.json shipped with a release. The file must
        /// declare the exact release version (with or without a leading "v") and a
        /// non-empty "summary"; that summary is what the About page shows. Markdown
        /// or the Release body is never used to synthesise a summary.
        /// </summary>
        private static bool TryParseManifest(string json, out Version version, out string summary)
        {
            version = null;
            summary = "";
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = (int)MaxApiBytes;
                Dictionary<string, object> obj = serializer.DeserializeObject(json.TrimStart('\uFEFF').Trim()) as Dictionary<string, object>;
                if (obj == null) return false;
                Version declared;
                if (!TryParseTagVersion(ReadString(obj, "version"), out declared)) return false;
                string raw = ReadString(obj, "summary");
                if (string.IsNullOrEmpty(raw)) return false;
                string clean = Regex.Replace(raw, @"\s+", " ").Trim();
                if (clean.Length == 0) return false;
                if (clean.Length > 200) clean = clean.Substring(0, 199).TrimEnd() + "…";
                version = declared;
                summary = clean;
                return true;
            }
            catch { version = null; summary = ""; return false; }
        }

        internal static bool TryParseUpdateManifest(string json, Version expectedVersion, out string summary)
        {
            summary = "";
            Version declared;
            if (!TryParseManifest(json, out declared, out summary)) { summary = ""; return false; }
            if (expectedVersion == null || declared != expectedVersion) { summary = ""; return false; }
            return true;
        }

        internal static string Sha256OfFile(string path)
        {
            return DriverInstaller.Sha256OfFile(path);
        }
    }
}
