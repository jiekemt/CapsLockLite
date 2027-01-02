using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CapsLockLite
{
    internal sealed class MarketRegistryEntry
    {
        public string Name { get; set; }
        public string Repo { get; set; }
        public string Owner { get; set; }
        public string RepoName { get; set; }
        public string FullName { get { return Owner + "/" + RepoName; } }
        public long AddedAtUnix { get; set; }
        public int RegistryIndex { get; set; }
        public MarketIcon Icon { get; set; }
        public int Stars { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }
        public string Author { get; set; }
        public string Description { get; set; }
        public string License { get; set; }
        public string MinHostVersion { get; set; }
        public string SourceSha256 { get; set; }
        public string PublishedAt { get; set; }
        public long PublishedAtUnix { get; set; }
    }

    internal enum MarketSortField
    {
        UpdatedAt,
        Stars,
        ListedAt
    }

    internal sealed class MarketPluginManifest
    {
        public int SchemaVersion { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Author { get; set; }
        public string Description { get; set; }
        public string License { get; set; }
        public string MinHostVersion { get; set; }
        public string SourceSha256 { get; set; }
        public string IconSha256 { get; set; }

        public MarketPluginManifest()
        {
            Id = "";
            Name = "";
            Version = "";
            Author = "";
            Description = "";
            License = "";
            MinHostVersion = "";
            SourceSha256 = "";
            IconSha256 = "";
        }

        public bool HasIcon { get { return !string.IsNullOrEmpty(IconSha256); } }
    }

    internal enum MarketInstallState
    {
        Available,
        Installed,
        UpdateAvailable,
        Reinstall,
        LocalNewer,
        HostTooOld,
        NoRelease,
        Unavailable,
        LocalConflict,
        Conflict
        , Downloading
        , Installing
    }

    internal sealed class MarketPluginInfo
    {
        public MarketRegistryEntry Entry { get; set; }
        public int? Stars { get; set; }
        public string RepoDescription { get; set; }
        public string ReleaseTag { get; set; }
        public string ReleaseHtmlUrl { get; set; }
        public long ReleasePublishedUnix { get; set; }
        public MarketPluginManifest Manifest { get; set; }
        public string ManifestUrl { get; set; }
        public string SourceUrl { get; set; }
        public string Error { get; set; }
        public MarketInstallState State { get; set; }
        public bool InstalledLocally { get; set; }
        public string ActionNote { get; set; }

        public MarketPluginInfo()
        {
            Stars = null;
            RepoDescription = "";
            ReleaseTag = "";
            ReleaseHtmlUrl = "";
            ManifestUrl = "";
            SourceUrl = "";
            Error = "";
            ActionNote = "";
            State = MarketInstallState.Unavailable;
        }
    }

    internal sealed class MarketCatalogResult
    {
        public bool Success { get; set; }
        public bool FromCache { get; set; }
        /// <summary>True when this load confirmed the registry with the network (200 or 304).</summary>
        public bool Refreshed { get; set; }
        public string Error { get; set; }
        public string Warning { get; set; }
        public List<MarketPluginInfo> Plugins { get; set; }

        public MarketCatalogResult()
        {
            Error = "";
            Warning = "";
            Plugins = new List<MarketPluginInfo>();
        }
    }

    internal sealed class MarketInstallRecord
    {
        public string PluginId { get; set; }
        public string Repo { get; set; }
        public string Tag { get; set; }
        public string Version { get; set; }
        public string SourceSha256 { get; set; }
        public string IconSha256 { get; set; }
        public long InstalledAtUnix { get; set; }

        public MarketInstallRecord()
        {
            PluginId = "";
            Repo = "";
            Tag = "";
            Version = "";
            SourceSha256 = "";
            IconSha256 = "";
        }
    }

    internal sealed class MarketInstallStore
    {
        public int SchemaVersion { get; set; }
        public List<MarketInstallRecord> Plugins { get; set; }

        public MarketInstallStore()
        {
            SchemaVersion = 1;
            Plugins = new List<MarketInstallRecord>();
        }
    }

    internal sealed class MarketCacheEntry
    {
        public string Url { get; set; }
        public string ETag { get; set; }
        public string Body { get; set; }
        public long FetchedAtUnix { get; set; }

        public MarketCacheEntry()
        {
            Url = "";
            ETag = "";
            Body = "";
        }
    }

    internal sealed class MarketCacheStore
    {
        public int SchemaVersion { get; set; }
        public Dictionary<string, MarketCacheEntry> Entries { get; set; }

        public MarketCacheStore()
        {
            SchemaVersion = 1;
            Entries = new Dictionary<string, MarketCacheEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Reviewed plugin market data. The official market publishes every field the
    /// listing needs (approved manifest, stars, release time and vector icon) in
    /// one plugins.json, so opening or refreshing the market performs a single
    /// request and never calls the GitHub API per plugin. Installing still fetches
    /// only the approved release tag's plugin.cs and verifies its embedded hash.
    /// </summary>
    internal sealed class PluginMarketService
    {
        internal const string MarketRepoUrl = "https://github.com/jiekemt/CapsLockLite-Plugins";
        internal const string ContributeUrl = "https://github.com/jiekemt/CapsLockLite-Plugins/blob/main/CONTRIBUTING.md";
        internal const string RegistryUrl = "https://raw.githubusercontent.com/jiekemt/CapsLockLite-Plugins/main/plugins.json";
        internal const string RawGitHubBase = "https://raw.githubusercontent.com/";
        internal const string ContentsApiBase = "https://api.github.com/repos/";
        internal const string JsDelivrBase = "https://gcore.jsdelivr.net/gh/";
        internal const string JsDelivrAltBase = "https://testingcf.jsdelivr.net/gh/";

        internal const int MaxPlugins = 500;
        internal const int MaxRegistryBytes = 4 * 1024 * 1024;
        internal const int MaxSourceBytes = 512 * 1024;

        private const int RegistryTtlSeconds = 300;
        private const int MaxCacheEntries = 600;
        private const int RegistryTimeoutMs = 10000;

        private static readonly Regex NamePattern = new Regex("^[^\\r\\n\\t]+$", RegexOptions.CultureInvariant);
        private static readonly Regex OwnerPattern = new Regex("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$", RegexOptions.CultureInvariant);
        private static readonly Regex RepoPattern = new Regex("^capslocklite-plugin-[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant);
        private static readonly Regex RepoUrlPattern = new Regex("^https://github\\.com/([A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))/(capslocklite-plugin-[a-z0-9]+(?:-[a-z0-9]+)*)$", RegexOptions.CultureInvariant);
        private static readonly Regex PluginIdPattern = new Regex("^[a-z0-9][a-z0-9_-]*(?:\\.[a-z0-9][a-z0-9_-]*)+$", RegexOptions.CultureInvariant);
        private static readonly Regex VersionPattern = new Regex("^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)$", RegexOptions.CultureInvariant);
        private static readonly Regex TagPattern = new Regex("^v((?:0|[1-9][0-9]*)\\.(?:0|[1-9][0-9]*)\\.(?:0|[1-9][0-9]*))$", RegexOptions.CultureInvariant);
        private static readonly Regex ShaPattern = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
        private static readonly Regex AddedAtPattern = new Regex("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$", RegexOptions.CultureInvariant);
        private static readonly HashSet<string> ManifestFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "schema_version", "id", "name", "version", "author", "description",
            "license", "min_host_version", "source_sha256", "icon_sha256"
        };
        private static readonly string[] RegistryEntryFields = new string[]
        {
            "name", "repo", "added_at", "icon", "stars", "id", "version", "author",
            "description", "license", "min_host_version", "source_sha256", "published_at"
        };

        private readonly string _dataDir;
        private readonly string _cachePath;
        private readonly string _installsPath;
        private readonly string _downloadsDir;
        private readonly object _sync = new object();
        private readonly object _cachePersistLock = new object();
        private readonly MarketCacheStore _cache = new MarketCacheStore();
        private readonly Dictionary<string, MarketInstallRecord> _installs =
            new Dictionary<string, MarketInstallRecord>(StringComparer.OrdinalIgnoreCase);
        private long _rateLimitedUntilUnix;

        internal static string DefaultDataDirectory
        {
            get { return Path.Combine(ConfigStore.ConfigDirectory, "plugin-market"); }
        }

        internal PluginMarketService(string dataDirectory)
        {
            _dataDir = string.IsNullOrEmpty(dataDirectory) ? DefaultDataDirectory : dataDirectory;
            _cachePath = Path.Combine(_dataDir, "github-cache.json");
            _installsPath = Path.Combine(_dataDir, "installed.json");
            _downloadsDir = Path.Combine(_dataDir, "downloads");
            try
            {
                Directory.CreateDirectory(_dataDir);
                Directory.CreateDirectory(_downloadsDir);
            }
            catch (Exception ex) { ConfigStore.Log("创建插件市场缓存目录失败：" + ex.Message); }
            LoadCache();
            LoadInstalls();
        }

        internal string DataDirectory { get { return _dataDir; } }

        private static JavaScriptSerializer Serializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 4 * 1024 * 1024;
            return serializer;
        }

        private static long UnixNow()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private void LoadCache()
        {
            try
            {
                if (!File.Exists(_cachePath)) return;
                MarketCacheStore loaded = Serializer().Deserialize<MarketCacheStore>(File.ReadAllText(_cachePath, Encoding.UTF8));
                if (loaded == null || loaded.Entries == null) return;
                lock (_sync)
                {
                    _cache.Entries.Clear();
                    foreach (KeyValuePair<string, MarketCacheEntry> pair in loaded.Entries)
                    {
                        if (pair.Value == null || string.IsNullOrEmpty(pair.Key)) continue;
                        if (!GitHubHttp.IsAllowedUrl(pair.Key)) continue;
                        if (pair.Value.Url == null) pair.Value.Url = pair.Key;
                        _cache.Entries[pair.Key] = pair.Value;
                    }
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("读取插件市场缓存失败：" + ex.Message);
                lock (_sync) _cache.Entries.Clear();
            }
        }

        private void SaveCache()
        {
            // Parallel metadata fetches finish in arbitrary order. Serialize the
            // whole snapshot+write so an older snapshot can never overwrite a newer one.
            lock (_cachePersistLock)
            {
                string json;
                lock (_sync)
                {
                    json = Serializer().Serialize(_cache);
                }
                try
                {
                    Directory.CreateDirectory(_dataDir);
                    ConfigStore.WriteAtomic(_cachePath, json, false);
                    try { ConfigStore.EnsurePrivateFileAcl(_cachePath); } catch { }
                }
                catch (Exception ex) { ConfigStore.Log("保存插件市场缓存失败：" + ex.Message); }
            }
        }

        private void LoadInstalls()
        {
            try
            {
                if (!File.Exists(_installsPath)) return;
                MarketInstallStore loaded = Serializer().Deserialize<MarketInstallStore>(File.ReadAllText(_installsPath, Encoding.UTF8));
                if (loaded == null || loaded.Plugins == null) return;
                lock (_sync)
                {
                    _installs.Clear();
                    for (int i = 0; i < loaded.Plugins.Count; i++)
                    {
                        MarketInstallRecord record = loaded.Plugins[i];
                        if (record == null || !IsValidInstallRecord(record)) continue;
                        _installs[record.PluginId] = record;
                    }
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("读取插件市场安装记录失败：" + ex.Message);
                lock (_sync) _installs.Clear();
            }
        }

        private static bool IsValidInstallRecord(MarketInstallRecord record)
        {
            return record != null && !string.IsNullOrEmpty(record.PluginId) && PluginIdPattern.IsMatch(record.PluginId)
                && !string.IsNullOrEmpty(record.Repo) && !string.IsNullOrEmpty(record.Tag)
                && !string.IsNullOrEmpty(record.Version) && VersionPattern.IsMatch(record.Version)
                && !string.IsNullOrEmpty(record.SourceSha256) && ShaPattern.IsMatch(record.SourceSha256);
        }

        private void SaveInstalls()
        {
            string json;
            lock (_sync)
            {
                MarketInstallStore store = new MarketInstallStore();
                List<MarketInstallRecord> list = new List<MarketInstallRecord>(_installs.Values);
                list.Sort(delegate(MarketInstallRecord a, MarketInstallRecord b)
                {
                    return string.Compare(a.PluginId, b.PluginId, StringComparison.OrdinalIgnoreCase);
                });
                store.Plugins = list;
                json = Serializer().Serialize(store);
            }
            try
            {
                Directory.CreateDirectory(_dataDir);
                ConfigStore.WriteAtomic(_installsPath, json, false);
                try { ConfigStore.EnsurePrivateFileAcl(_installsPath); } catch { }
            }
            catch (Exception ex) { ConfigStore.Log("保存插件市场安装记录失败：" + ex.Message); }
        }

        internal MarketInstallRecord GetInstallRecord(string pluginId)
        {
            if (string.IsNullOrEmpty(pluginId)) return null;
            lock (_sync)
            {
                MarketInstallRecord record;
                return _installs.TryGetValue(pluginId, out record) ? record : null;
            }
        }

        internal List<MarketInstallRecord> SnapshotInstallRecords()
        {
            lock (_sync) return new List<MarketInstallRecord>(_installs.Values);
        }

        internal void RecordInstalled(MarketPluginInfo info)
        {
            if (info == null || info.Entry == null || info.Manifest == null) return;
            MarketInstallRecord record = new MarketInstallRecord();
            record.PluginId = info.Manifest.Id;
            record.Repo = info.Entry.FullName;
            record.Tag = info.ReleaseTag ?? "";
            record.Version = info.Manifest.Version ?? "";
            record.SourceSha256 = info.Manifest.SourceSha256 ?? "";
            record.IconSha256 = info.Manifest.IconSha256 ?? "";
            record.InstalledAtUnix = UnixNow();
            lock (_sync) _installs[record.PluginId] = record;
            SaveInstalls();
        }

        internal void RemoveInstallRecord(string pluginId)
        {
            if (string.IsNullOrEmpty(pluginId)) return;
            bool removed;
            lock (_sync) removed = _installs.Remove(pluginId);
            if (removed) SaveInstalls();
        }

        private void RememberWarning(List<string> warnings, HashSet<string> seen, string warning)
        {
            if (string.IsNullOrEmpty(warning)) return;
            if (seen.Add(warning)) warnings.Add(warning);
        }

        private string JoinWarnings(List<string> warnings)
        {
            if (warnings.Count == 0) return "";
            int take = Math.Min(warnings.Count, 3);
            string joined = string.Join("；", warnings.GetRange(0, take).ToArray());
            if (warnings.Count > take) joined += "；……";
            return joined;
        }

        private bool TryGetCachedText(string url, out string body)
        {
            body = null;
            lock (_sync)
            {
                MarketCacheEntry entry;
                if (_cache.Entries.TryGetValue(url, out entry) && entry != null && !string.IsNullOrEmpty(entry.Body))
                {
                    body = entry.Body;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Maps a raw.githubusercontent.com file URL to the equivalent GitHub
        /// Contents API URL. raw.githubusercontent.com is often slow or reset on
        /// mainland Chinese networks while api.github.com stays reachable, so the
        /// market reads files through the Contents API first and falls back to the
        /// raw host only when the API request fails. The cache key stays the raw
        /// URL so existing cached entries keep working across the switch.
        /// </summary>
        private static bool TrySplitRawUrl(string rawUrl, out string owner, out string repo,
            out string reference, out string path)
        {
            owner = null;
            repo = null;
            reference = null;
            path = null;
            if (string.IsNullOrEmpty(rawUrl) || !rawUrl.StartsWith(RawGitHubBase, StringComparison.OrdinalIgnoreCase))
                return false;
            string rest = rawUrl.Substring(RawGitHubBase.Length);
            int first = rest.IndexOf('/');
            if (first <= 0) return false;
            owner = rest.Substring(0, first);
            rest = rest.Substring(first + 1);
            int second = rest.IndexOf('/');
            if (second <= 0) return false;
            repo = rest.Substring(0, second);
            rest = rest.Substring(second + 1);
            int third = rest.IndexOf('/');
            if (third <= 0) return false;
            reference = rest.Substring(0, third);
            path = rest.Substring(third + 1);
            return path.Length > 0;
        }

        internal static string ContentsApiUrl(string rawUrl)
        {
            string owner, repo, reference, path;
            if (!TrySplitRawUrl(rawUrl, out owner, out repo, out reference, out path)) return null;
            return ContentsApiBase + owner + "/" + repo + "/contents/" + path
                + "?ref=" + Uri.EscapeDataString(reference);
        }

        /// <summary>
        /// jsDelivr mirrors public GitHub repositories without an API quota. These
        /// URLs are the final fallback after the raw direct URL and the Contents
        /// API both fail (the anonymous 60/hour quota is shared by every app
        /// behind the same public IP).
        /// </summary>
        internal static string[] JsDelivrUrls(string rawUrl)
        {
            string owner, repo, reference, path;
            if (!TrySplitRawUrl(rawUrl, out owner, out repo, out reference, out path))
                return new string[0];
            string suffix = owner + "/" + repo + "@" + reference + "/" + path;
            return new string[] { JsDelivrBase + suffix, JsDelivrAltBase + suffix };
        }

        private static GitHubHttpResponse FetchMarketFile(string url, string accept, string ifNoneMatch,
            int timeoutMs, int maxBytes)
        {
            GitHubRateLimitException rateLimit = null;
            GitHubHttpException firstError = null;
            try
            {
                // Direct raw is normally the fastest and always the freshest copy.
                // It also avoids spending the shared anonymous GitHub API quota.
                return GitHubHttp.Get(url, accept, ifNoneMatch, timeoutMs, maxBytes);
            }
            catch (GitHubRateLimitException ex) { rateLimit = ex; }
            catch (GitHubHttpException ex) { firstError = ex; }

            string apiUrl = ContentsApiUrl(url);
            if (!string.IsNullOrEmpty(apiUrl))
            {
                try
                {
                    return GitHubHttp.Get(apiUrl, "application/vnd.github.raw+json", ifNoneMatch, timeoutMs, maxBytes);
                }
                catch (GitHubRateLimitException ex)
                {
                    if (rateLimit == null) rateLimit = ex;
                }
                catch (GitHubHttpException ex)
                {
                    if (firstError == null) firstError = ex;
                }
            }
            string[] cdnUrls = JsDelivrUrls(url);
            for (int i = 0; i < cdnUrls.Length; i++)
            {
                try
                {
                    return GitHubHttp.Get(cdnUrls[i], accept, ifNoneMatch, timeoutMs, maxBytes);
                }
                catch (GitHubRateLimitException ex)
                {
                    if (rateLimit == null) rateLimit = ex;
                }
                catch (GitHubHttpException ex)
                {
                    if (firstError == null) firstError = ex;
                }
            }
            if (rateLimit != null) throw rateLimit;
            if (firstError != null) throw firstError;
            throw new GitHubHttpException(0, "读取插件市场文件失败。");
        }

        private string FetchCachedText(string url, string accept, int maxBytes, int ttlSeconds,
            bool forceRefresh, out bool fromCache, out string notice, out bool refreshed, bool cacheOnly = false)
        {
            fromCache = false;
            notice = "";
            refreshed = false;
            MarketCacheEntry entry = null;
            lock (_sync)
            {
                MarketCacheEntry stored;
                if (_cache.Entries.TryGetValue(url, out stored)) entry = stored;
            }
            long now = UnixNow();
            if (cacheOnly)
            {
                if (entry != null && !string.IsNullOrEmpty(entry.Body))
                {
                    fromCache = true;
                    return entry.Body;
                }
                throw new GitHubHttpException(0, "本地缓存中没有可用的数据。");
            }
            bool fresh = entry != null && !string.IsNullOrEmpty(entry.Body)
                && now - entry.FetchedAtUnix < ttlSeconds && now >= entry.FetchedAtUnix - 300;
            if (fresh && !forceRefresh)
            {
                fromCache = true;
                return entry.Body;
            }
            long limitedUntil;
            lock (_sync) limitedUntil = _rateLimitedUntilUnix;
            if (limitedUntil > now)
            {
                if (entry != null && !string.IsNullOrEmpty(entry.Body))
                {
                    fromCache = true;
                    notice = "GitHub API 速率受限，显示本地缓存。";
                    return entry.Body;
                }
                throw new GitHubRateLimitException(403, limitedUntil, "GitHub API 请求已达速率限制，请稍后重试。");
            }
            try
            {
                GitHubHttpResponse response = FetchMarketFile(url, accept,
                    entry != null ? (entry.ETag ?? "") : "", RegistryTimeoutMs, maxBytes);
                if (response.StatusCode == 304)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.Body))
                        throw new GitHubHttpException(304, "GitHub 返回了无效的 304 响应。");
                    lock (_sync) entry.FetchedAtUnix = now;
                    SaveCache();
                    fromCache = true;
                    refreshed = true;
                    return entry.Body;
                }
                string body = response.Text ?? "";
                MarketCacheEntry updated = new MarketCacheEntry();
                updated.Url = url;
                updated.ETag = response.ETag ?? "";
                updated.Body = body;
                updated.FetchedAtUnix = now;
                lock (_sync)
                {
                    _cache.Entries[url] = updated;
                    TrimCacheLocked();
                }
                SaveCache();
                refreshed = true;
                return body;
            }
            catch (GitHubRateLimitException ex)
            {
                lock (_sync) _rateLimitedUntilUnix = ex.ResetAtUnix > now ? ex.ResetAtUnix : now + 60;
                if (entry != null && !string.IsNullOrEmpty(entry.Body))
                {
                    fromCache = true;
                    notice = ex.Message;
                    return entry.Body;
                }
                throw;
            }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                if (entry != null && !string.IsNullOrEmpty(entry.Body))
                {
                    fromCache = true;
                    notice = "刷新失败，显示本地缓存：" + ex.Message;
                    return entry.Body;
                }
                if (ex is GitHubHttpException) throw;
                throw new GitHubHttpException(0, ex.Message);
            }
        }

        private void TrimCacheLocked()
        {
            if (_cache.Entries.Count <= MaxCacheEntries) return;
            List<KeyValuePair<string, MarketCacheEntry>> list = new List<KeyValuePair<string, MarketCacheEntry>>(_cache.Entries);
            list.Sort(delegate(KeyValuePair<string, MarketCacheEntry> a, KeyValuePair<string, MarketCacheEntry> b)
            {
                return b.Value.FetchedAtUnix.CompareTo(a.Value.FetchedAtUnix);
            });
            for (int i = MaxCacheEntries; i < list.Count; i++) _cache.Entries.Remove(list[i].Key);
        }

        internal MarketCatalogResult LoadCatalog(bool forceRefresh)
        {
            MarketCatalogResult result = new MarketCatalogResult();
            List<string> warnings = new List<string>();
            HashSet<string> seenWarnings = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                List<MarketRegistryEntry> entries = FetchRegistry(forceRefresh, warnings, seenWarnings, result);
                IList<PluginStatus> runtime = PluginRuntime.SnapshotPlugins();
                result.Plugins.AddRange(BuildPluginInfos(entries));
                RefreshStates(result.Plugins, runtime);
                result.Success = true;
                result.Warning = JoinWarnings(warnings);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Error = ex.Message;
                result.Warning = JoinWarnings(warnings);
            }
            return result;
        }

        /// <summary>
        /// Builds a catalog snapshot strictly from the on-disk/in-memory cache without
        /// any network access. Used to show stale content immediately while a background
        /// refresh runs; missing entries surface as unavailable rows with their own error.
        /// </summary>
        internal MarketCatalogResult LoadCatalogCached()
        {
            MarketCatalogResult result = new MarketCatalogResult();
            List<string> warnings = new List<string>();
            HashSet<string> seenWarnings = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                List<MarketRegistryEntry> entries = FetchRegistry(false, warnings, seenWarnings, result, true);
                IList<PluginStatus> runtime = PluginRuntime.SnapshotPlugins();
                result.Plugins.AddRange(BuildPluginInfos(entries));
                RefreshStates(result.Plugins, runtime);
                result.Success = true;
                result.FromCache = true;
                result.Warning = JoinWarnings(warnings);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.FromCache = true;
                result.Error = ex.Message;
                result.Warning = JoinWarnings(warnings);
            }
            return result;
        }

        private List<MarketRegistryEntry> FetchRegistry(bool forceRefresh, List<string> warnings,
            HashSet<string> seenWarnings, MarketCatalogResult result, bool cacheOnly = false)
        {
            bool fromCache;
            bool refreshed;
            string notice;
            string json = FetchCachedText(RegistryUrl, "application/json", MaxRegistryBytes,
                RegistryTtlSeconds, forceRefresh, out fromCache, out notice, out refreshed, cacheOnly);
            result.FromCache = fromCache;
            result.Refreshed = refreshed;
            RememberWarning(warnings, seenWarnings, notice);
            Dictionary<string, object> root = ParseObject(json, "plugins.json");
            if ((root == null || ReadInt(root, "schema_version") != 2) && fromCache && !cacheOnly && !forceRefresh)
            {
                // A cache written by a pre-v2 client can still be inside its short TTL
                // right after upgrading. Bypass it once so the schema upgrade takes
                // effect immediately instead of showing an error for five minutes.
                json = FetchCachedText(RegistryUrl, "application/json", MaxRegistryBytes,
                    RegistryTtlSeconds, true, out fromCache, out notice, out refreshed, false);
                result.FromCache = fromCache;
                result.Refreshed = refreshed;
                RememberWarning(warnings, seenWarnings, notice);
                root = ParseObject(json, "plugins.json");
            }
            if (root == null || ReadInt(root, "schema_version") != 2)
                throw new InvalidDataException("插件市场名单版本不受支持，请升级 CapsLockLite。");
            object[] rawPlugins = ReadArray(root, "plugins");
            if (rawPlugins == null) throw new InvalidDataException("插件市场名单缺少 plugins 列表。");
            if (rawPlugins.Length > MaxPlugins) throw new InvalidDataException("插件市场名单超过数量上限。");
            List<MarketRegistryEntry> entries = new List<MarketRegistryEntry>();
            Dictionary<string, string> seenNames = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string> seenRepos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> seenIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rawPlugins.Length; i++)
            {
                Dictionary<string, object> obj = rawPlugins[i] as Dictionary<string, object>;
                if (obj == null || !HasExactRegistryFields(obj))
                {
                    RememberWarning(warnings, seenWarnings, "忽略格式错误的插件市场条目。");
                    continue;
                }
                string name = ReadString(obj, "name");
                string repo = ReadString(obj, "repo");
                long addedAt = ParseListedAt(ReadString(obj, "added_at"));
                Match match = RepoUrlPattern.Match(repo ?? "");
                if (string.IsNullOrEmpty(name) || name.Length > 60 || !NamePattern.IsMatch(name) || name != name.Trim()
                    || !match.Success || match.Groups[2].Value.Length > 60)
                {
                    RememberWarning(warnings, seenWarnings, "忽略不符合命名规则的插件市场条目。");
                    continue;
                }
                if (addedAt <= 0)
                {
                    RememberWarning(warnings, seenWarnings, "忽略收录时间无效的插件市场条目。");
                    continue;
                }
                MarketIcon icon = null;
                string iconError;
                if (!MarketIcon.TryParse(obj["icon"], out icon, out iconError))
                {
                    RememberWarning(warnings, seenWarnings, "忽略图标无效的插件市场条目：" + iconError);
                    continue;
                }
                string owner = match.Groups[1].Value;
                string repoName = match.Groups[2].Value;
                if (!OwnerPattern.IsMatch(owner) || !RepoPattern.IsMatch(repoName))
                {
                    RememberWarning(warnings, seenWarnings, "忽略不符合命名规则的插件市场条目。");
                    continue;
                }
                int stars;
                if (!TryReadNonNegativeInt(obj, "stars", out stars))
                {
                    RememberWarning(warnings, seenWarnings, "忽略 Star 数量无效的插件市场条目。");
                    continue;
                }
                string id = ReadString(obj, "id");
                string version = ReadString(obj, "version");
                string author = ReadString(obj, "author");
                string description = ReadString(obj, "description");
                string license = ReadString(obj, "license");
                string minHost = ReadString(obj, "min_host_version");
                string sourceSha = ReadString(obj, "source_sha256");
                long publishedAt = ParseListedAt(ReadString(obj, "published_at"));
                if (string.IsNullOrEmpty(id) || id.Length > 64 || !IsTrimmedSingleLine(id) || !PluginIdPattern.IsMatch(id)
                    || string.IsNullOrEmpty(version) || version.Length > 20 || !VersionPattern.IsMatch(version)
                    || !IsTrimmedSingleLine(author) || author.Length > 60
                    || !IsTrimmedSingleLine(description) || description.Length > 160
                    || !IsTrimmedSingleLine(license) || license.Length > 40
                    || !VersionPattern.IsMatch(minHost ?? "") || minHost.Length > 20
                    || !ShaPattern.IsMatch(sourceSha ?? "") || publishedAt <= 0)
                {
                    RememberWarning(warnings, seenWarnings, "忽略版本或清单信息无效的插件市场条目。");
                    continue;
                }
                string fullName = owner + "/" + repoName;
                string nameKey = PluginNameRules.NormalizeKey(name);
                string existingName;
                if (seenNames.TryGetValue(nameKey, out existingName))
                {
                    RememberWarning(warnings, seenWarnings, "忽略重复的插件市场条目：名称「" + name
                        + "」与「" + existingName + "」重名（仓库 " + fullName + "）。");
                    continue;
                }
                string existingRepo;
                if (seenRepos.TryGetValue(fullName, out existingRepo))
                {
                    RememberWarning(warnings, seenWarnings, "忽略重复的插件市场条目：仓库 " + fullName + " 重复。");
                    continue;
                }
                string existingId;
                if (seenIds.TryGetValue(id, out existingId))
                {
                    RememberWarning(warnings, seenWarnings, "忽略重复的插件市场条目：插件 Id " + id + " 重复。");
                    continue;
                }
                seenNames[nameKey] = name;
                seenRepos[fullName] = fullName;
                seenIds[id] = id;
                MarketRegistryEntry entry = new MarketRegistryEntry();
                entry.Name = name;
                entry.Repo = repo;
                entry.Owner = owner;
                entry.RepoName = repoName;
                entry.AddedAtUnix = addedAt;
                entry.RegistryIndex = entries.Count;
                entry.Icon = icon;
                entry.Stars = stars;
                entry.Id = id;
                entry.Version = version;
                entry.Author = author;
                entry.Description = description;
                entry.License = license;
                entry.MinHostVersion = minHost;
                entry.SourceSha256 = sourceSha;
                entry.PublishedAt = ReadString(obj, "published_at");
                entry.PublishedAtUnix = publishedAt;
                entries.Add(entry);
            }
            return entries;
        }

        private static bool HasExactRegistryFields(Dictionary<string, object> obj)
        {
            if (obj == null || obj.Count != RegistryEntryFields.Length) return false;
            for (int i = 0; i < RegistryEntryFields.Length; i++)
                if (!obj.ContainsKey(RegistryEntryFields[i])) return false;
            return true;
        }

        private static bool IsTrimmedSingleLine(string value)
        {
            return value != null && value.Length > 0 && value == value.Trim()
                && value.IndexOf('\r') < 0 && value.IndexOf('\n') < 0 && value.IndexOf('\t') < 0;
        }

        private static bool TryReadNonNegativeInt(Dictionary<string, object> obj, string key, out int value)
        {
            value = 0;
            object raw;
            if (obj == null || !obj.TryGetValue(key, out raw) || raw == null) return false;
            try
            {
                long parsed = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                if (parsed < 0 || parsed > 1000000000L) return false;
                value = (int)parsed;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Builds every row from fields already embedded in the reviewed registry.
        /// This method performs no network access and creates no background threads.
        /// </summary>
        private List<MarketPluginInfo> BuildPluginInfos(IList<MarketRegistryEntry> entries)
        {
            List<MarketPluginInfo> results = new List<MarketPluginInfo>();
            if (entries == null || entries.Count == 0) return results;
            for (int i = 0; i < entries.Count; i++)
            {
                MarketRegistryEntry entry = entries[i];
                MarketPluginInfo info = new MarketPluginInfo();
                info.Entry = entry;
                info.Stars = entry.Stars;
                info.ReleaseTag = "v" + entry.Version;
                info.ReleasePublishedUnix = entry.PublishedAtUnix;
                info.ReleaseHtmlUrl = "https://github.com/" + entry.FullName + "/releases/tag/"
                    + Uri.EscapeDataString(info.ReleaseTag);
                info.RepoDescription = entry.Description;
                MarketPluginManifest manifest = new MarketPluginManifest();
                manifest.SchemaVersion = 1;
                manifest.Id = entry.Id;
                manifest.Name = entry.Name;
                manifest.Version = entry.Version;
                manifest.Author = entry.Author;
                manifest.Description = entry.Description;
                manifest.License = entry.License;
                manifest.MinHostVersion = entry.MinHostVersion;
                manifest.SourceSha256 = entry.SourceSha256;
                manifest.IconSha256 = "";
                info.Manifest = manifest;
                string baseUrl = RawGitHubBase + entry.Owner + "/" + entry.RepoName
                    + "/" + Uri.EscapeDataString(info.ReleaseTag) + "/";
                info.ManifestUrl = baseUrl + "plugin.json";
                info.SourceUrl = baseUrl + "plugin.cs";
                info.Error = "";
                results.Add(info);
            }
            return results;
        }

        /// <summary>Checks only market-managed repositories, used by auto-update.</summary>
        internal MarketCatalogResult CheckInstalledUpdates(bool forceRefresh)
        {
            MarketCatalogResult result = new MarketCatalogResult();
            List<string> warnings = new List<string>();
            HashSet<string> seenWarnings = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                List<MarketRegistryEntry> entries = FetchRegistry(forceRefresh, warnings, seenWarnings, result);
                Dictionary<string, MarketRegistryEntry> byRepo =
                    new Dictionary<string, MarketRegistryEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < entries.Count; i++) byRepo[entries[i].FullName] = entries[i];
                List<MarketInstallRecord> records = SnapshotInstallRecords();
                IList<PluginStatus> runtime = PluginRuntime.SnapshotPlugins();
                List<MarketRegistryEntry> targets = new List<MarketRegistryEntry>();
                for (int i = 0; i < records.Count; i++)
                {
                    MarketRegistryEntry entry;
                    if (!byRepo.TryGetValue(records[i].Repo ?? "", out entry)) continue;
                    targets.Add(entry);
                }
                List<MarketPluginInfo> fetched = BuildPluginInfos(targets);
                for (int i = 0; i < fetched.Count; i++)
                {
                    MarketPluginInfo info = fetched[i];
                    RefreshStates(new List<MarketPluginInfo> { info }, runtime);
                    if (info.State == MarketInstallState.UpdateAvailable) result.Plugins.Add(info);
                }
                result.Success = true;
                result.Warning = JoinWarnings(warnings);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Error = ex.Message;
                result.Warning = JoinWarnings(warnings);
            }
            return result;
        }

        internal void RefreshStates(IList<MarketPluginInfo> plugins, IList<PluginStatus> runtime)
        {
            if (plugins == null) return;
            Version host;
            bool hostParsed = Version.TryParse(AppInfo.Version, out host);
            for (int i = 0; i < plugins.Count; i++)
            {
                MarketPluginInfo info = plugins[i];
                if (info == null) continue;
                info.ActionNote = "";
                if (info.Manifest == null)
                {
                    if (info.State != MarketInstallState.NoRelease) info.State = MarketInstallState.Unavailable;
                    continue;
                }
                PluginStatus existing = FindRuntimePlugin(runtime, info.Manifest.Id);
                // Independent of the displayed market state: a local plugin with this Id
                // still counts as installed for the market "show installed only" filter,
                // even when the listing cannot be updated on this host version.
                info.InstalledLocally = existing != null && existing.FileExists;
                Version minimum;
                if (!hostParsed || !Version.TryParse(info.Manifest.MinHostVersion, out minimum) || host < minimum)
                {
                    info.State = MarketInstallState.HostTooOld;
                    info.ActionNote = "需要 CapsLock Lite " + info.Manifest.MinHostVersion + " 或更高版本";
                    continue;
                }
                MarketInstallRecord record = GetInstallRecord(info.Manifest.Id);
                if (record != null && !string.Equals(record.Repo, info.Entry.FullName, StringComparison.OrdinalIgnoreCase))
                {
                    info.State = MarketInstallState.Conflict;
                    info.ActionNote = "插件 ID 已被其他仓库占用";
                    continue;
                }
                if (record == null)
                {
                    if (existing != null && existing.FileExists)
                    {
                        info.State = MarketInstallState.LocalConflict;
                        info.ActionNote = "本地已安装同 ID 插件，安装将替换其源文件";
                    }
                    else
                    {
                        info.State = MarketInstallState.Available;
                    }
                    continue;
                }
                if (existing == null || !existing.FileExists)
                {
                    info.State = MarketInstallState.Available;
                    info.ActionNote = "市场安装记录对应的文件已不存在";
                    continue;
                }
                bool sourceMatchesInstalled = existing.Hash != null
                    && string.Equals(existing.Hash, record.SourceSha256, StringComparison.OrdinalIgnoreCase);
                if (!sourceMatchesInstalled)
                {
                    info.State = MarketInstallState.Reinstall;
                    info.ActionNote = "本地插件源文件已修改，重新安装可恢复市场版本";
                    continue;
                }
                if (!existing.Trusted || !existing.IsLoaded)
                {
                    info.State = MarketInstallState.Reinstall;
                    info.ActionNote = "插件未信任或未能加载，可重新安装";
                    continue;
                }
                if (string.Equals(record.SourceSha256, info.Manifest.SourceSha256, StringComparison.OrdinalIgnoreCase))
                {
                    info.State = MarketInstallState.Installed;
                    continue;
                }
                int cmp = CompareVersions(info.Manifest.Version, record.Version);
                if (cmp < 0)
                {
                    info.State = MarketInstallState.LocalNewer;
                    info.ActionNote = "本地版本 " + record.Version + " 高于市场版本";
                }
                else
                {
                    info.State = MarketInstallState.UpdateAvailable;
                    info.ActionNote = cmp == 0 ? "同一版本的内容已变化" : "可从 " + record.Version + " 更新";
                }
            }
        }

        private static long ParseListedAt(string value)
        {
            if (string.IsNullOrEmpty(value) || !AddedAtPattern.IsMatch(value)) return 0;
            DateTimeOffset parsed;
            if (!DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed)) return 0;
            return parsed.ToUnixTimeSeconds();
        }

        private static bool TrySortValue(MarketPluginInfo info, MarketSortField field, out long value)
        {
            value = 0;
            if (info == null) return false;
            if (field == MarketSortField.UpdatedAt)
            {
                value = info.ReleasePublishedUnix;
                return value > 0;
            }
            if (field == MarketSortField.Stars)
            {
                if (!info.Stars.HasValue) return false;
                value = info.Stars.Value;
                return true;
            }
            value = info.Entry == null ? 0 : info.Entry.AddedAtUnix;
            return value > 0;
        }

        /// <summary>Missing values always sort last; registry order breaks equal values.</summary>
        internal static int CompareForSort(MarketPluginInfo left, MarketPluginInfo right,
            MarketSortField field, bool descending)
        {
            long leftValue;
            long rightValue;
            bool hasLeft = TrySortValue(left, field, out leftValue);
            bool hasRight = TrySortValue(right, field, out rightValue);
            if (hasLeft != hasRight) return hasLeft ? -1 : 1;
            if (hasLeft)
            {
                int result = leftValue.CompareTo(rightValue);
                if (result != 0) return descending ? -result : result;
            }
            int leftIndex = left == null || left.Entry == null ? int.MaxValue : left.Entry.RegistryIndex;
            int rightIndex = right == null || right.Entry == null ? int.MaxValue : right.Entry.RegistryIndex;
            return leftIndex.CompareTo(rightIndex);
        }

        internal static int CompareVersions(string left, string right)
        {
            Version a, b;
            if (!Version.TryParse(left ?? "", out a) || !Version.TryParse(right ?? "", out b)) return 0;
            return a.CompareTo(b);
        }

        private static PluginStatus FindRuntimePlugin(IList<PluginStatus> runtime, string pluginId)
        {
            if (runtime == null || string.IsNullOrEmpty(pluginId)) return null;
            for (int i = 0; i < runtime.Count; i++)
            {
                PluginStatus status = runtime[i];
                if (status != null && string.Equals(status.Id, pluginId, StringComparison.OrdinalIgnoreCase))
                    return status;
            }
            return null;
        }

        internal string DownloadSource(MarketPluginInfo info, out string error)
        {
            error = "";
            if (info == null || info.Manifest == null || string.IsNullOrEmpty(info.SourceUrl))
            {
                error = "插件缺少可下载的源码信息。";
                return null;
            }
            string directory = Path.Combine(_downloadsDir, Guid.NewGuid().ToString("N"));
            string temp = Path.Combine(directory, "plugin.cs");
            try
            {
                Directory.CreateDirectory(directory);
                GitHubHttpResponse response = FetchMarketFile(info.SourceUrl, "application/octet-stream", "", 30000, MaxSourceBytes);
                byte[] bytes = response.Bytes ?? new byte[0];
                if (bytes.Length == 0) throw new InvalidDataException("插件源码为空。");
                string actual = HashBytes(bytes);
                if (!string.Equals(actual, info.Manifest.SourceSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("插件源码 SHA-256 与 plugin.json 不一致。");
                File.WriteAllBytes(temp, bytes);
                return temp;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                TryDelete(temp);
                TryDeleteEmptyDirectory(directory);
                return null;
            }
        }

        internal void DiscardDownload(string path)
        {
            TryDelete(path);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string parent = Path.GetDirectoryName(path) ?? "";
                string downloads = Path.GetFullPath(_downloadsDir).TrimEnd('\\');
                string full = Path.GetFullPath(parent).TrimEnd('\\');
                if (full.StartsWith(downloads + "\\", StringComparison.OrdinalIgnoreCase)) TryDeleteEmptyDirectory(full);
            }
            catch { }
        }

        private static void TryDeleteEmptyDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length == 0)
                    Directory.Delete(path);
            }
            catch { }
        }

        internal static string FallbackIconText(string name, string fallbackId)
        {
            string source = (name ?? "").Trim();
            if (source.Length == 0) source = (fallbackId ?? "").Trim();
            if (source.Length == 0) return "?";
            try
            {
                string element = StringInfo.GetNextTextElement(source);
                return string.IsNullOrEmpty(element) ? source.Substring(0, 1) : element;
            }
            catch { return source.Substring(0, 1); }
        }

        internal static string HashBytes(byte[] bytes)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes ?? new byte[0]);
                StringBuilder text = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) text.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return text.ToString();
            }
        }

        private static void TryDelete(string path)
        {
            try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
        }

        private static MarketPluginManifest ParseManifest(string json, string expectedName,
            string expectedVersion, string label)
        {
            Dictionary<string, object> obj = ParseObject(json, label + " plugin.json");
            if (obj == null) throw new InvalidDataException("plugin.json 无效。");
            foreach (string key in obj.Keys)
            {
                if (!ManifestFields.Contains(key)) throw new InvalidDataException("plugin.json 含有未知字段：" + key);
            }
            string[] required = { "schema_version", "id", "name", "version", "author", "description",
                "license", "min_host_version", "source_sha256" };
            for (int i = 0; i < required.Length; i++)
            {
                if (!obj.ContainsKey(required[i])) throw new InvalidDataException("plugin.json 缺少字段：" + required[i]);
            }
            if (ReadInt(obj, "schema_version") != 1) throw new InvalidDataException("不支持的 plugin.json 版本。");
            MarketPluginManifest manifest = new MarketPluginManifest();
            manifest.SchemaVersion = 1;
            manifest.Id = RequiredString(obj, "id", 64);
            manifest.Name = RequiredString(obj, "name", 60);
            manifest.Version = RequiredString(obj, "version", 20);
            manifest.Author = RequiredString(obj, "author", 60);
            manifest.Description = RequiredString(obj, "description", 160);
            manifest.License = RequiredString(obj, "license", 40);
            manifest.MinHostVersion = RequiredString(obj, "min_host_version", 20);
            manifest.SourceSha256 = RequiredString(obj, "source_sha256", 64);
            manifest.IconSha256 = obj.ContainsKey("icon_sha256") ? RequiredString(obj, "icon_sha256", 64) : "";
            if (!PluginIdPattern.IsMatch(manifest.Id)) throw new InvalidDataException("plugin.json 的插件 Id 不合法。");
            if (!VersionPattern.IsMatch(manifest.Version) || manifest.Version != expectedVersion)
                throw new InvalidDataException("plugin.json 版本与 Release tag 不一致。");
            if (!VersionPattern.IsMatch(manifest.MinHostVersion)) throw new InvalidDataException("plugin.json 的最低宿主版本无效。");
            if (manifest.Name != expectedName) throw new InvalidDataException("plugin.json 名称与市场名单不一致。");
            if (!ShaPattern.IsMatch(manifest.SourceSha256)) throw new InvalidDataException("plugin.json 的 source_sha256 无效。");
            if (manifest.HasIcon && !ShaPattern.IsMatch(manifest.IconSha256))
                throw new InvalidDataException("plugin.json 的 icon_sha256 无效。");
            return manifest;
        }

        private static string RequiredString(Dictionary<string, object> obj, string key, int maxLength)
        {
            string value = ReadString(obj, key);
            if (string.IsNullOrEmpty(value) || value.Length > maxLength || value != value.Trim()
                || value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0 || value.IndexOf('\t') >= 0)
                throw new InvalidDataException("plugin.json 字段无效：" + key);
            return value;
        }

        private static Dictionary<string, object> ParseObject(string json, string label)
        {
            if (string.IsNullOrEmpty(json)) throw new InvalidDataException(label + "：内容为空。");
            try
            {
                return Serializer().DeserializeObject(json.TrimStart('\uFEFF').Trim()) as Dictionary<string, object>;
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(label + "：JSON 解析失败：" + ex.Message);
            }
        }

        private static string ReadString(Dictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return "";
            return value as string ?? "";
        }

        private static int ReadInt(Dictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return 0;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        private static int? ReadNullableInt(Dictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return null;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); } catch { return null; }
        }

        private static bool ReadBool(Dictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value) || value == null) return false;
            if (value is bool) return (bool)value;
            bool parsed;
            return bool.TryParse(value.ToString(), out parsed) && parsed;
        }

        private static object[] ReadArray(Dictionary<string, object> obj, string key)
        {
            object value;
            if (obj == null || !obj.TryGetValue(key, out value)) return null;
            return value as object[];
        }

        private static long ParseUnixTime(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return 0;
            DateTimeOffset parsed;
            if (!DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed)) return 0;
            return parsed.ToUnixTimeSeconds();
        }
    }
}
