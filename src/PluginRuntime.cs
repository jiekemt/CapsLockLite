using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Load state of one plugin file, as shown on the plugins page.</summary>
    internal sealed class PluginStatus
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Author { get; set; }
        public string Description { get; set; }
        public int ActionCount { get; set; }
        public IList<ActionDef> Actions { get; set; }

        /// <summary>The plugin's own folder ("plugins\&lt;id&gt;").</summary>
        public string DataDirectory { get; set; }

        /// <summary>The plugin instance; lets the host ask for its settings page.</summary>
        public IPlugin Instance { get; set; }

        /// <summary>True when the plugin source matches a hash in the trust store.</summary>
        public bool Trusted { get; set; }

        /// <summary>SHA-256 of the source file when it was scanned.</summary>
        public string Hash { get; set; }

        /// <summary>True when the plugin provides host-drawn or legacy settings.</summary>
        public bool HasSettings { get { return Instance is IPluginWithSettings || Instance is IPluginWithSettingsSchema; } }

        /// <summary>Null when the plugin loaded, otherwise the reason it did not.</summary>
        public string Error { get; set; }

        public bool IsLoaded { get { return string.IsNullOrEmpty(Error); } }

        public bool FileExists
        {
            get
            {
                try { return !string.IsNullOrEmpty(FilePath) && File.Exists(FilePath); }
                catch { return false; }
            }
        }

        public PluginStatus()
        {
            FilePath = "";
            FileName = "";
            Id = "";
            Name = "";
            Version = "";
            Author = "";
            Description = "";
            DataDirectory = "";
            Hash = "";
            Actions = new List<ActionDef>();
        }
    }

    /// <summary>
    /// One plugin source that passed compile-only inspection and is waiting for
    /// the user's trust decision. No plugin code has been instantiated at this
    /// point.
    /// </summary>
    internal sealed class PluginImportResult
    {
        public string DisplayName { get; set; }
        public string FilePath { get; set; }
        public string StagedPath { get; set; }
        public string Hash { get; set; }
        public string PluginName { get; set; }
        public int ActionCount { get; set; }

        /// <summary>True when the source was staged; it is not trusted yet.</summary>
        public bool Imported { get; set; }

        public bool Trusted { get; set; }

        /// <summary>True only when TrustImports reloaded and this source is running.</summary>
        public bool Loaded { get; set; }
        public string Error { get; set; }

        public PluginImportResult()
        {
            DisplayName = "";
            FilePath = "";
            StagedPath = "";
            Hash = "";
            PluginName = "";
            Error = "";
        }
    }

    /// <summary>
    /// Loads plugin source files, compiles them against this executable and
    /// registers their actions in <see cref="ActionCatalog"/>.
    ///
    /// Security model:
    /// - plugin execution is gated only by the trust store, not by a global switch;
    /// - a source file is skipped unless its SHA-256 is present in
    ///   plugins\trusted.txt, so a dropped file is never compiled or executed;
    /// - import only compiles and inspects metadata, it does not instantiate the
    ///   plugin before the user explicitly trusts the file;
    /// - plugin actions run on a dedicated STA thread, not on the UI/hook thread.
    /// </summary>
    internal static class PluginRuntime
    {
        /// <summary>Contract version. Bumped only on breaking API changes.</summary>
        public const int ApiVersion = 1;

        private static readonly Regex PluginIdPattern = new Regex(
            @"^[a-z0-9][a-z0-9_-]*(\.[a-z0-9][a-z0-9_-]*)+$", RegexOptions.CultureInvariant);

        private static readonly Regex ActionIdPattern = new Regex(
            @"^[a-z0-9][a-z0-9._-]*$", RegexOptions.CultureInvariant);

        private const int MaxArchiveEntries = 500;
        private const int MaxPluginSourceBytes = 512 * 1024;
        private const int MaxArchiveTotalBytes = 16 * 1024 * 1024;
        private const int CompileTimeoutMs = 30000;

        private sealed class RegisteredAction
        {
            public string PluginId;
            public IPluginAction Action;

            public RegisteredAction(string pluginId, IPluginAction action)
            {
                PluginId = pluginId;
                Action = action;
            }
        }

        private static readonly Dictionary<string, RegisteredAction> _byActionId =
            new Dictionary<string, RegisteredAction>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<PluginStatus> _plugins = new List<PluginStatus>();
        private static readonly HashSet<string> _trustedHashes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly object _sync = new object();
        private static bool _initialized;
        private static PluginDispatcher _dispatcher;
        private static int _lifecycleGeneration;
        private static bool _shuttingDown;

        public static IList<PluginStatus> Plugins { get { return _plugins; } }

        /// <summary>Thread-safe snapshot for background market metadata checks.</summary>
        internal static PluginStatus[] SnapshotPlugins()
        {
            lock (_sync) return _plugins.ToArray();
        }

        /// <summary>Other loaded plugins whose display name matches after normalization.</summary>
        internal static List<PluginStatus> FindSameNamePlugins(PluginStatus target)
        {
            return PluginNameRules.FindSameNamePlugins(SnapshotPlugins(), target);
        }

        public static string PluginDirectory
        {
            get { return Path.Combine(ConfigStore.ConfigDirectory, "plugins"); }
        }

        public static string PendingDirectory
        {
            get { return Path.Combine(PluginDirectory, ".pending"); }
        }

        private static string TrustStorePath
        {
            get { return Path.Combine(PluginDirectory, "trusted.txt"); }
        }

        /// <summary>Notifies loaded theme-aware plugins after a named theme or DPI
        /// change. Each callback is isolated so a faulty overlay cannot break
        /// the host's own repaint.</summary>
        public static void NotifyThemeChanged()
        {
            PluginThemePalette palette = PluginThemePalette.Capture();
            PluginStatus[] snapshot;
            lock (_sync) { snapshot = _plugins.ToArray(); }
            for (int i = 0; i < snapshot.Length; i++)
            {
                IPluginThemeAware aware = snapshot[i] == null ? null : snapshot[i].Instance as IPluginThemeAware;
                if (aware == null) continue;
                try { aware.OnThemeChanged(palette); }
                catch (Exception ex) { try { ConfigStore.Log("插件换肤通知失败：" + snapshot[i].Id + " - " + ex.Message); } catch { } }
            }
        }

        public static bool IsValidPluginId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.Length <= 64 && PluginIdPattern.IsMatch(id);
        }

        public static bool IsValidPluginActionId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.Length <= 48 && ActionIdPattern.IsMatch(id);
        }

        /// <summary>Initializes the plugin subsystem and loads trusted plugins.</summary>
        public static void Initialize()
        {
            lock (_sync)
            {
                if (_initialized) return;
                _initialized = true;
                _shuttingDown = false;
            }
            AppDomain.CurrentDomain.AssemblyResolve += ResolveHostAssembly;
            Reload();
        }

        /// <summary>Releases plugin instances and the dedicated plugin thread.</summary>
        public static void Shutdown()
        {
            lock (_sync)
            {
                _lifecycleGeneration++;
                _shuttingDown = true;
            }
            DisposePlugins();
            ActionCatalog.UnregisterPluginActions();
            lock (_sync)
            {
                _byActionId.Clear();
                _plugins.Clear();
            }

            PluginDispatcher dispatcher;
            lock (_sync)
            {
                dispatcher = _dispatcher;
                _dispatcher = null;
            }
            if (dispatcher != null)
            {
                try { dispatcher.Dispose(); }
                catch { }
            }
        }

        /// <summary>Recompiles every trusted plugin file and rebuilds the registry.</summary>
        public static void Reload()
        {
            lock (_sync)
            {
                _lifecycleGeneration++;
                _shuttingDown = false;
            }
            DisposePlugins();
            ActionCatalog.UnregisterPluginActions();
            lock (_sync)
            {
                _byActionId.Clear();
                _plugins.Clear();
            }


            try
            {
                Directory.CreateDirectory(PluginDirectory);
                ConfigStore.EnsurePrivateDirectoryAcl(ConfigStore.ConfigDirectory);
                ConfigStore.EnsurePrivateDirectoryAcl(PluginDirectory);
                LoadTrustStore();
                CleanBuildDirectory();
                CleanImportDirectory();
            }
            catch (Exception ex)
            {
                ConfigStore.Log("创建插件目录失败：" + ex.Message);
                return;
            }

            if (!ConfigStore.IsConfigDirectoryPrivate)
            {
                PluginStatus blocked = new PluginStatus();
                blocked.Name = "插件目录不安全";
                blocked.FilePath = PluginDirectory;
                blocked.Trusted = false;
                blocked.Error = "配置目录可被其他用户写入，已拒绝加载插件。请修复目录权限后重试。";
                _plugins.Add(blocked);
                ConfigStore.Log("插件目录权限过宽，已拒绝加载：" + PluginDirectory);
                return;
            }

            List<string> files = FindPluginFiles(PluginDirectory);
            List<string> pendingFiles = FindTrustedPendingFiles();
            if (pendingFiles.Count > 0) files.InsertRange(0, pendingFiles);
            HashSet<string> pluginIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> actionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                if (!File.Exists(file)) continue;
                bool alreadyLoadedPath = false;
                lock (_sync)
                {
                    for (int p = 0; p < _plugins.Count; p++)
                    {
                        if (string.Equals(_plugins[p].FilePath, file, StringComparison.OrdinalIgnoreCase))
                        {
                            alreadyLoadedPath = true;
                            break;
                        }
                    }
                }
                if (alreadyLoadedPath) continue;

                try
                {
                    FileInfo info = new FileInfo(file);
                    if (info.Length > MaxPluginSourceBytes)
                    {
                        PluginStatus tooLarge = UntrustedStatus(file);
                        tooLarge.Error = "插件源文件超过 " + (MaxPluginSourceBytes / 1024) + " KB，已跳过。";
                        _plugins.Add(tooLarge);
                        continue;
                    }
                }
                catch { }

                string hash;
                try
                {
                    hash = ComputeHash(file);
                }
                catch (Exception ex)
                {
                    PluginStatus bad = UntrustedStatus(file);
                    bad.Error = "读取插件失败：" + Describe(ex);
                    _plugins.Add(bad);
                    continue;
                }

                if (!_trustedHashes.Contains(hash))
                {
                    bool trustedNow;
                    lock (_sync) trustedNow = _trustedHashes.Contains(hash);
                    if (!trustedNow)
                    {
                        PluginStatus untrusted = UntrustedStatus(file);
                        untrusted.Hash = hash;
                        untrusted.Error = "插件未信任：请先阅读源码，再在插件页右键该插件并选择“信任此插件…”。";
                        lock (_sync) _plugins.Add(untrusted);
                        continue;
                    }
                }

                PluginStatus status;
                try
                {
                    status = LoadFile(file, hash, pluginIds, actionIds, true);
                }
                catch (Exception ex)
                {
                    status = UntrustedStatus(file);
                    status.Trusted = true;
                    status.Hash = hash;
                    status.Error = "插件加载失败：" + Describe(ex);
                }
                lock (_sync) _plugins.Add(status);
                if (!status.IsLoaded)
                {
                    ConfigStore.Log("插件加载失败：" + status.FilePath + " - " + status.Error);
                }
            }

            CleanEmptyPendingFolders();
        }

        /// <summary>
        /// Queues a plugin action on the dedicated STA thread. Returns false when
        /// the thread could not be created; the caller should report that.
        /// </summary>
        public static bool Dispatch(KeyMapping mapping, IAppHost host, Action completed = null)
        {
            if (mapping == null) return false;
            int generation;
            lock (_sync)
            {
                if (_shuttingDown) return false;
                generation = _lifecycleGeneration;
            }
            PluginDispatcher dispatcher = EnsureDispatcher();
            if (dispatcher == null)
            {
                ReportStatus(host, "插件执行线程不可用，动作未执行。", true);
                return false;
            }
            bool posted = dispatcher.Post(delegate
            {
                try
                {
                    bool current;
                    lock (_sync) current = generation == _lifecycleGeneration && !_shuttingDown;
                    if (current) Execute(mapping, host);
                }
                finally { if (completed != null) completed(); }
            });
            if (!posted)
                ReportStatus(host, "插件动作队列已满或执行线程已停止，动作未执行。", true);
            return posted;
        }

        /// <summary>Runs a plugin action directly. Used by tests and the dispatcher.</summary>
        public static void Execute(KeyMapping mapping, IAppHost host)
        {
            if (mapping == null) return;

            RegisteredAction registered;
            lock (_sync)
            {
                if (!_byActionId.TryGetValue(mapping.Action, out registered))
                    registered = null;
            }
            if (registered == null)
            {
                ReportStatus(host, "插件动作未加载：" + mapping.Action, true);
                return;
            }

            ISynchronizeInvoke synchronizer = host as ISynchronizeInvoke;
            PluginContext context = new PluginContext(
                registered.PluginId, mapping.Action, mapping.Param, synchronizer,
                delegate(string message) { ReportStatus(host, message, false); },
                delegate(string message) { ReportStatus(host, message, true); });

            try
            {
                registered.Action.Execute(context);
            }
            catch (Exception ex)
            {
                ConfigStore.Log("插件动作执行失败：" + mapping.Action + " - " + ex);
                ReportStatus(host, "插件动作失败：" + ex.Message, true);
            }
        }

        /// <summary>Used by the self-test: compile and register one trusted file.</summary>
        internal static PluginStatus LoadForTest(string path)
        {
            string hash = ComputeHash(path);
            lock (_sync) _trustedHashes.Add(hash);
            return LoadFile(path, hash,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase), true);
        }

        /// <summary>
        /// Imports plugin files dropped on the window or picked in the dialog.
        /// It compiles each candidate and inspects the type metadata, but it does
        /// NOT instantiate the plugin or create its final data folder. The caller
        /// must show a trust prompt and then call <see cref="TrustImports"/> or
        /// <see cref="DiscardImports"/>.
        /// </summary>
        public static IList<PluginImportResult> ImportPaths(string[] paths)
        {
            List<PluginImportResult> results = new List<PluginImportResult>();
            string importDirectory = Path.Combine(PluginDirectory, ".import");

            if (!ConfigStore.IsConfigDirectoryPrivate)
            {
                results.Add(ImportFailed("插件目录", "配置目录可被其他用户写入，已拒绝导入。请修复目录权限。"));
                return results;
            }

            try
            {
                Directory.CreateDirectory(PluginDirectory);
                Directory.CreateDirectory(importDirectory);
                if (paths != null)
                {
                    for (int i = 0; i < paths.Length; i++)
                    {
                        string path = paths[i];
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                        {
                            results.Add(ImportFailed(Path.GetFileName(path), "文件不存在。"));
                            continue;
                        }

                        string extension = Path.GetExtension(path).ToLowerInvariant();
                        if (extension == ".cs")
                        {
                            ImportFile(path, importDirectory, results);
                        }
                        else if (extension == ".zip")
                        {
                            ImportArchive(path, importDirectory, results);
                        }
                        else
                        {
                            results.Add(ImportFailed(Path.GetFileName(path), "只支持 .cs 或 .zip 文件。"));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                results.Add(ImportFailed("导入", "读取失败：" + Describe(ex)));
            }
            finally
            {
                try { if (Directory.Exists(importDirectory)) Directory.Delete(importDirectory, true); }
                catch { }
            }
            return results;
        }

        /// <summary>
        /// Adds the staged hashes to the trust store, promotes the staged files
        /// out of .pending and reloads them. Returns false only when the trust
        /// store itself could not be saved. Per-file outcomes are written to
        /// result.Loaded / result.Error / result.FilePath after the reload.
        /// </summary>
        public static bool TrustImports(IList<PluginImportResult> results)
        {
            if (!ConfigStore.IsConfigDirectoryPrivate) return false;
            HashSet<string> next = SnapshotTrustedHashes();
            List<PluginImportResult> accepted = new List<PluginImportResult>();
            if (results != null)
            {
                for (int i = 0; i < results.Count; i++)
                {
                    PluginImportResult result = results[i];
                    if (result == null || !result.Imported || string.IsNullOrEmpty(result.Hash)) continue;
                    next.Add(result.Hash);
                    accepted.Add(result);
                }
            }
            if (!SaveTrustStore(next)) return false;
            ApplyTrustedHashes(next);
            for (int i = 0; i < accepted.Count; i++)
            {
                accepted[i].Trusted = true;
                accepted[i].Loaded = false;
                accepted[i].Error = "";
            }
            Reload();

            for (int i = 0; i < accepted.Count; i++)
            {
                PluginImportResult result = accepted[i];
                PluginStatus matched = null;
                lock (_sync)
                {
                    for (int j = 0; j < _plugins.Count; j++)
                    {
                        PluginStatus candidate = _plugins[j];
                        if (candidate != null && string.Equals(candidate.Hash, result.Hash, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = candidate;
                            if (candidate.IsLoaded) break;
                        }
                    }
                }
                if (matched != null && matched.IsLoaded)
                {
                    result.Loaded = true;
                    result.Error = "";
                    result.FilePath = matched.FilePath;
                }
                else
                {
                    result.Loaded = false;
                    result.Error = matched != null && !string.IsNullOrEmpty(matched.Error)
                        ? matched.Error
                        : "插件文件已移出暂存区，但未能完成加载。";
                }
            }
            return true;
        }

        /// <summary>Deletes staged files when the user declines the trust prompt.</summary>
        public static void DiscardImports(IList<PluginImportResult> results)
        {
            if (results == null) return;
            for (int i = 0; i < results.Count; i++)
            {
                PluginImportResult result = results[i];
                if (result == null || string.IsNullOrEmpty(result.StagedPath)) continue;
                if (!IsUnderPluginRoot(result.StagedPath)) continue;
                TryDelete(result.StagedPath);
            }
            CleanEmptyPendingFolders();
        }

        /// <summary>
        /// Trusts one source file by hash. The file must live inside the plugin
        /// folder; this is the explicit user decision that allows it to run.
        /// </summary>
        public static bool TrustFile(string path)
        {
            if (!ConfigStore.IsConfigDirectoryPrivate) return false;
            string full;
            if (!TryResolvePluginFile(path, out full)) return false;
            return TrustFiles(new string[] { full });
        }

        /// <summary>Trusts several plugin files in one batch and reloads only once.</summary>
        public static bool TrustFiles(IEnumerable<string> paths)
        {
            if (!ConfigStore.IsConfigDirectoryPrivate || paths == null) return false;
            HashSet<string> hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                string full;
                if (!TryResolvePluginFile(path, out full)) return false;
                try { hashes.Add(ComputeHash(full)); }
                catch (Exception ex)
                {
                    ConfigStore.Log("计算插件哈希失败：" + full + " - " + ex.Message);
                    return false;
                }
            }
            if (hashes.Count == 0) return false;

            HashSet<string> next = SnapshotTrustedHashes();
            foreach (string hash in hashes) next.Add(hash);
            if (!SaveTrustStore(next)) return false;
            ApplyTrustedHashes(next);
            Reload();
            return true;
        }

        private static HashSet<string> SnapshotTrustedHashes()
        {
            lock (_sync) return new HashSet<string>(_trustedHashes, StringComparer.OrdinalIgnoreCase);
        }

        private sealed class MarketSourceBackup
        {
            public string Path;
            public byte[] Bytes;
        }

        /// <summary>
        /// Compiles and stages a source file downloaded from the GitHub plugin
        /// market. The bytes are re-checked against the manifest hash; nothing is
        /// instantiated before the caller obtains the user's trust decision.
        /// </summary>
        internal static PluginImportResult PrepareMarketImport(string sourceFile, string expectedSha256)
        {
            if (!ConfigStore.IsConfigDirectoryPrivate)
                return ImportFailed("插件市场", "配置目录可被其他用户写入，已拒绝导入。请修复目录权限。");
            if (string.IsNullOrEmpty(expectedSha256) || !IsHexHash(expectedSha256))
                return ImportFailed("插件市场", "插件市场清单的 SHA-256 无效。");
            if (string.IsNullOrEmpty(sourceFile) || !File.Exists(sourceFile))
                return ImportFailed("插件市场", "下载的插件源码不存在。");
            string actual;
            try { actual = ComputeHash(sourceFile); }
            catch (Exception ex)
            {
                return ImportFailed("插件市场", "读取下载的插件源码失败：" + Describe(ex));
            }
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                return ImportFailed("插件市场", "插件源码 SHA-256 与市场清单不一致。");
            IList<PluginImportResult> results = ImportPaths(new string[] { sourceFile });
            if (results == null || results.Count == 0)
                return ImportFailed("插件市场", "插件源码未能进入暂存区。");
            if (results.Count != 1 || !results[0].Imported)
            {
                PluginImportResult failed = results[0] ?? ImportFailed("插件市场", "插件源码未能通过编译检查。");
                DiscardImports(results);
                return failed;
            }
            PluginImportResult prepared = results[0];
            if (!string.Equals(prepared.Hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                DiscardImports(results);
                return ImportFailed("插件市场", "暂存后的插件源码哈希与市场清单不一致。");
            }
            return prepared;
        }

        /// <summary>
        /// Installs or updates one plugin from a prepared market source. Existing
        /// source files for the same plugin id and the trust store are backed up
        /// before anything changes. Loading must produce the expected plugin id,
        /// version and hash; otherwise the old source and trust state are restored
        /// and the old plugin is reloaded. Plugin-owned data files are never touched.
        /// </summary>
        internal static bool ApplyMarketImport(PluginImportResult prepared, string expectedPluginId,
            string expectedVersion, out string error)
        {
            error = "";
            if (!ConfigStore.IsConfigDirectoryPrivate)
            {
                error = "配置目录可被其他用户写入，已拒绝安装。请修复目录权限。";
                if (prepared != null) DiscardImports(new PluginImportResult[] { prepared });
                return false;
            }
            if (prepared == null || !prepared.Imported || string.IsNullOrEmpty(prepared.StagedPath)
                || !File.Exists(prepared.StagedPath) || !IsHexHash(prepared.Hash))
            {
                error = "插件源码暂存已失效，请重新下载。";
                if (prepared != null) DiscardImports(new PluginImportResult[] { prepared });
                return false;
            }
            if (!IsValidPluginId(expectedPluginId) || string.IsNullOrEmpty(expectedVersion))
            {
                error = "市场插件的 Id 或版本无效。";
                DiscardImports(new PluginImportResult[] { prepared });
                return false;
            }

            HashSet<string> oldTrust = SnapshotTrustedHashes();
            List<MarketSourceBackup> backups = new List<MarketSourceBackup>();
            try
            {
                CaptureMarketSourceBackups(expectedPluginId, backups);
                for (int i = 0; i < backups.Count; i++)
                {
                    if (File.Exists(backups[i].Path)) File.Delete(backups[i].Path);
                }
            }
            catch (Exception ex)
            {
                RestoreMarketSourceBackups(backups);
                DiscardImports(new PluginImportResult[] { prepared });
                error = "备份现有插件失败，未安装新版本：" + Describe(ex);
                return false;
            }

            HashSet<string> nextTrust = new HashSet<string>(oldTrust, StringComparer.OrdinalIgnoreCase);
            nextTrust.Add(prepared.Hash);
            if (!SaveTrustStore(nextTrust))
            {
                RestoreMarketSourceBackups(backups);
                DiscardImports(new PluginImportResult[] { prepared });
                error = "保存插件信任库失败，未安装新版本。";
                return false;
            }
            ApplyTrustedHashes(nextTrust);

            try
            {
                Reload();
                PluginStatus loaded = FindMarketLoaded(expectedPluginId, prepared.Hash);
                if (loaded == null || !loaded.IsLoaded)
                {
                    string detail = loaded != null && !string.IsNullOrEmpty(loaded.Error) ? loaded.Error : "插件未能加载";
                    throw new InvalidOperationException(detail);
                }
                if (!string.Equals(loaded.Version ?? "", expectedVersion, StringComparison.Ordinal))
                    throw new InvalidOperationException("加载后的插件版本 " + (loaded.Version ?? "")
                        + " 与市场版本 " + expectedVersion + " 不一致");
                prepared.Trusted = true;
                prepared.Loaded = true;
                prepared.FilePath = loaded.FilePath;
                prepared.Error = "";
                return true;
            }
            catch (Exception ex)
            {
                error = "安装插件失败：" + Describe(ex);
                RollbackMarketImport(expectedPluginId, prepared, oldTrust, backups);
                return false;
            }
        }

        private static PluginStatus FindMarketLoaded(string pluginId, string hash)
        {
            PluginStatus[] snapshot;
            lock (_sync) snapshot = _plugins.ToArray();
            PluginStatus matched = null;
            for (int i = 0; i < snapshot.Length; i++)
            {
                PluginStatus status = snapshot[i];
                if (status == null) continue;
                if (!string.Equals(status.Id, pluginId, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(status.Hash, hash, StringComparison.OrdinalIgnoreCase)) continue;
                matched = status;
                if (status.IsLoaded) return status;
            }
            return matched;
        }

        private static void CaptureMarketSourceBackups(string pluginId, List<MarketSourceBackup> backups)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PluginStatus[] snapshot;
            lock (_sync) snapshot = _plugins.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                PluginStatus status = snapshot[i];
                if (status == null || string.IsNullOrEmpty(status.FilePath)) continue;
                if (!string.Equals(status.Id, pluginId, StringComparison.OrdinalIgnoreCase)) continue;
                AddMarketSourceBackup(status.FilePath, backups, seen);
            }
            string folder = FolderOfId(pluginId);
            try
            {
                if (Directory.Exists(folder))
                {
                    FileAttributes folderAttributes = File.GetAttributes(folder);
                    if ((folderAttributes & FileAttributes.ReparsePoint) == 0)
                    {
                        string[] siblings = Directory.GetFiles(folder, "*.cs", SearchOption.TopDirectoryOnly);
                        for (int i = 0; i < siblings.Length; i++) AddMarketSourceBackup(siblings[i], backups, seen);
                    }
                }
            }
            catch (Exception ex)
            {
                throw new IOException("无法读取现有插件目录：" + Describe(ex));
            }
        }

        private static void AddMarketSourceBackup(string path, List<MarketSourceBackup> backups, HashSet<string> seen)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            string full = Path.GetFullPath(path);
            if (!seen.Add(full)) return;
            if (!IsUnderPluginRoot(full)) return;
            FileAttributes attributes = File.GetAttributes(full);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return;
            FileInfo info = new FileInfo(full);
            if (info.Length > MaxPluginSourceBytes)
                throw new IOException("现有插件源文件超过大小上限，无法安全备份：" + info.Name);
            MarketSourceBackup backup = new MarketSourceBackup();
            backup.Path = full;
            backup.Bytes = File.ReadAllBytes(full);
            backups.Add(backup);
        }

        private static void RestoreMarketSourceBackups(List<MarketSourceBackup> backups)
        {
            if (backups == null) return;
            for (int i = 0; i < backups.Count; i++)
            {
                MarketSourceBackup backup = backups[i];
                try
                {
                    string folder = Path.GetDirectoryName(backup.Path);
                    if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                    File.WriteAllBytes(backup.Path, backup.Bytes);
                }
                catch (Exception ex)
                {
                    ConfigStore.Log("恢复插件市场旧源文件失败：" + backup.Path + " - " + Describe(ex));
                }
            }
        }

        private static void RollbackMarketImport(string pluginId, PluginImportResult prepared,
            HashSet<string> oldTrust, List<MarketSourceBackup> backups)
        {
            try
            {
                string folder = FolderOfId(pluginId);
                HashSet<string> backupPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (backups != null)
                {
                    for (int i = 0; i < backups.Count; i++) backupPaths.Add(Path.GetFullPath(backups[i].Path));
                }
                HashSet<string> newHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (prepared != null && !string.IsNullOrEmpty(prepared.Hash)) newHashes.Add(prepared.Hash);
                try
                {
                    if (Directory.Exists(folder))
                    {
                        FileAttributes folderAttributes = File.GetAttributes(folder);
                        if ((folderAttributes & FileAttributes.ReparsePoint) == 0)
                        {
                            string[] siblings = Directory.GetFiles(folder, "*.cs", SearchOption.TopDirectoryOnly);
                            for (int i = 0; i < siblings.Length; i++)
                            {
                                string full = Path.GetFullPath(siblings[i]);
                                if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) continue;
                                bool isNew = !backupPaths.Contains(full);
                                if (!isNew)
                                {
                                    try { isNew = newHashes.Contains(ComputeHash(full)); } catch { }
                                }
                                if (isNew) TryDelete(full);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ConfigStore.Log("清理失败的插件市场安装残留失败：" + pluginId + " - " + Describe(ex));
                }
                RestoreMarketSourceBackups(backups);
                if (prepared != null && !string.IsNullOrEmpty(prepared.StagedPath)) TryDelete(prepared.StagedPath);
                if (prepared != null) DiscardImports(new PluginImportResult[] { prepared });
                try
                {
                    if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0)
                        Directory.Delete(folder);
                }
                catch { }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("回滚插件市场源文件失败：" + Describe(ex));
            }
            try
            {
                if (!SaveTrustStore(oldTrust)) ConfigStore.Log("回滚插件市场信任库失败。");
                ApplyTrustedHashes(oldTrust);
                Reload();
            }
            catch (Exception ex)
            {
                ConfigStore.Log("回滚后重新加载插件失败：" + Describe(ex));
            }
        }

        /// <summary>True when this exact content hash currently has a trust record.</summary>
        public static bool IsHashTrusted(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return false;
            lock (_sync) return _trustedHashes.Contains(hash.Trim());
        }

        private static void ApplyTrustedHashes(HashSet<string> hashes)
        {
            lock (_sync)
            {
                _trustedHashes.Clear();
                if (hashes != null) _trustedHashes.UnionWith(hashes);
            }
        }

        public static bool UntrustHashes(IEnumerable<string> hashes)
        {
            if (hashes == null) return true;
            HashSet<string> next = SnapshotTrustedHashes();
            bool changed = false;
            foreach (string raw in hashes)
            {
                string hash = (raw ?? "").Trim();
                if (hash.Length == 0) continue;
                if (next.Remove(hash)) changed = true;
            }
            if (!changed) return true;
            if (!SaveTrustStore(next)) return false;
            ApplyTrustedHashes(next);
            Reload();
            return true;
        }

        /// <summary>Removes the trust record for one existing plugin source file.</summary>
        public static bool UntrustFile(string path)
        {
            string hash = null;
            string full;
            if (!TryResolvePluginFile(path, out full)) return false;
            if (File.Exists(full))
            {
                try { hash = ComputeHash(full); }
                catch (Exception ex)
                {
                    ConfigStore.Log("计算插件哈希失败：" + full + " - " + ex.Message);
                    return false;
                }
            }
            if (hash != null) return UntrustHashes(new string[] { hash });
            return UntrustHashes(new string[] { hash });
        }

        /// <summary>SHA-256 of a file, lowercase hex, no separators.</summary>
        public static string ComputeHash(string path)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(stream);
                StringBuilder text = new StringBuilder(digest.Length * 2);
                for (int i = 0; i < digest.Length; i++) text.Append(digest[i].ToString("x2"));
                return text.ToString();
            }
        }

        private static PluginDispatcher EnsureDispatcher(bool allowDuringShutdown = false)
        {
            lock (_sync)
            {
                if (_shuttingDown && !allowDuringShutdown) return null;
                // Existing work (including lifecycle disposal) keeps using the live STA.
                if (_dispatcher != null && _dispatcher.IsAlive) return _dispatcher;
                // During shutdown never replace a dead thread with a new one; fall back inline.
                if (_shuttingDown) return null;
                PluginDispatcher stale = _dispatcher;
                _dispatcher = null;
                if (stale != null)
                {
                    try { stale.Dispose(); } catch { }
                }
                try
                {
                    PluginDispatcher created = new PluginDispatcher();
                    if (!created.IsAlive)
                    {
                        try { created.Dispose(); } catch { }
                        return null;
                    }
                    _dispatcher = created;
                }
                catch (Exception ex)
                {
                    ConfigStore.Log("创建插件执行线程失败：" + ex);
                    return null;
                }
                return _dispatcher;
            }
        }

        /// <summary>Runs work on the plugin STA thread, waiting up to timeoutMs.</summary>
        private static void RunOnPluginThread(Action work, int timeoutMs)
        {
            if (work == null) return;
            PluginDispatcher dispatcher;
            lock (_sync) dispatcher = EnsureDispatcher(true);
            if (dispatcher == null || !dispatcher.IsAlive)
            {
                // Never block indefinitely when the plugin loop failed to start.
                work();
                return;
            }

            ManualResetEvent done = new ManualResetEvent(false);
            Exception failure = null;
            bool posted = dispatcher.Post(delegate
            {
                try { work(); }
                catch (Exception ex) { failure = ex; }
                finally { try { done.Set(); } catch { } }
            });
            if (!posted)
            {
                done.Dispose();
                throw new InvalidOperationException("插件执行线程队列不可用。");
            }
            bool completed = done.WaitOne(timeoutMs);
            try { done.Dispose(); } catch { }
            if (!completed)
                throw new TimeoutException("插件操作超时（" + (timeoutMs / 1000) + " 秒），已跳过等待。");
            if (failure != null)
                throw new TargetInvocationException(failure);
        }

        private static void ReportStatus(IAppHost host, string message, bool error)
        {
            if (host == null || string.IsNullOrEmpty(message)) return;
            ISynchronizeInvoke synchronizer = host as ISynchronizeInvoke;
            if (synchronizer != null && synchronizer.InvokeRequired)
            {
                try { synchronizer.BeginInvoke(new Action<string, bool>(host.ShowStatus), new object[] { message, error }); }
                catch { }
                return;
            }
            host.ShowStatus(message, error);
        }

        private static void DisposePlugins()
        {
            PluginStatus[] snapshot;
            lock (_sync) { snapshot = _plugins.ToArray(); }
            List<IPlugin> instances = new List<IPlugin>();
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i] != null && snapshot[i].Instance != null)
                {
                    instances.Add(snapshot[i].Instance);
                    snapshot[i].Instance = null;
                }
            }
            if (instances.Count == 0) return;

            Action disposeAll = delegate
            {
                for (int i = 0; i < instances.Count; i++)
                {
                    IPlugin instance = instances[i];
                    try
                    {
                        IPluginLifecycle lifecycle = instance as IPluginLifecycle;
                        if (lifecycle != null) lifecycle.Shutdown();
                    }
                    catch (Exception ex)
                    {
                        ConfigStore.Log("插件关闭失败：" + ex.Message);
                    }
                    try
                    {
                        IDisposable disposable = instance as IDisposable;
                        if (disposable != null) disposable.Dispose();
                    }
                    catch (Exception ex)
                    {
                        ConfigStore.Log("插件释放失败：" + ex.Message);
                    }
                }
            };

            try { RunOnPluginThread(disposeAll, 10000); }
            catch (Exception ex) { ConfigStore.Log("插件关闭阶段异常：" + ex.Message); }
        }

        private static PluginStatus UntrustedStatus(string file)
        {
            PluginStatus status = new PluginStatus();
            status.FilePath = file;
            status.FileName = Path.GetFileName(file);
            status.Name = Path.GetFileNameWithoutExtension(file);
            status.DataDirectory = "";
            status.Trusted = false;
            return status;
        }

        private static void LoadTrustStore()
        {
            lock (_sync) _trustedHashes.Clear();
            try
            {
                if (!File.Exists(TrustStorePath)) return;
                string[] lines = File.ReadAllLines(TrustStorePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = (lines[i] ?? "").Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                    if (IsHexHash(line)) { lock (_sync) _trustedHashes.Add(line); }
                    else ConfigStore.Log("忽略无效的插件信任条目：" + line);
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("读取插件信任库失败：" + ex.Message);
            }
        }

        private static bool SaveTrustStore(HashSet<string> hashesSource)
        {
            try
            {
                Directory.CreateDirectory(PluginDirectory);
                List<string> hashes = new List<string>(hashesSource ?? SnapshotTrustedHashes());
                hashes.Sort(StringComparer.OrdinalIgnoreCase);
                StringBuilder text = new StringBuilder();
                text.AppendLine("# CapsLockLite trusted plugin SHA-256 (one per line)");
                for (int i = 0; i < hashes.Count; i++) text.AppendLine(hashes[i]);

                ConfigStore.WriteAtomic(TrustStorePath, text.ToString(), false);
                ConfigStore.EnsurePrivateFileAcl(TrustStorePath);
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("保存插件信任库失败：" + ex.Message);
                return false;
            }
        }

        private static bool IsHexHash(string text)
        {
            if (text == null || text.Length != 64) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        private static bool IsUnderPluginRoot(string path)
        {
            try
            {
                string root = Path.GetFullPath(PluginDirectory).TrimEnd('\\');
                string full = Path.GetFullPath(path).TrimEnd('\\');
                return full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool TryResolvePluginFile(string path, out string full)
        {
            full = "";
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                full = Path.GetFullPath(path);
                if (!IsUnderPluginRoot(full)) return false;
                if (!File.Exists(full)) return false;
                FileAttributes attributes = File.GetAttributes(full);
                if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static PluginImportResult ImportFailed(string name, string error)
        {
            PluginImportResult result = new PluginImportResult();
            result.DisplayName = string.IsNullOrEmpty(name) ? "插件文件" : name;
            result.Error = error;
            return result;
        }

        private static bool CopyWithByteLimit(string sourcePath, string destination, long limit, bool cumulative)
        {
            long written = 0;
            using (Stream input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = new FileStream(destination, FileMode.Create, FileAccess.Write))
            {
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    written += read;
                    if (written > limit) return false;
                    output.Write(buffer, 0, read);
                }
            }
            return true;
        }

        private static void ImportFile(string sourcePath, string importDirectory,
            List<PluginImportResult> results)
        {
            string display = Path.GetFileName(sourcePath);
            try
            {
                FileInfo info = new FileInfo(sourcePath);
                if (info.Length > MaxPluginSourceBytes)
                {
                    results.Add(ImportFailed(display, "源文件超过 " + (MaxPluginSourceBytes / 1024) + " KB，已跳过。"));
                    return;
                }
            }
            catch (Exception ex)
            {
                results.Add(ImportFailed(display, "读取失败：" + Describe(ex)));
                return;
            }

            string temp = Path.Combine(importDirectory,
                Guid.NewGuid().ToString("N") + "-" + SanitizeFileName(display));
            try
            {
                if (!CopyWithByteLimit(sourcePath, temp, MaxPluginSourceBytes, false))
                {
                    TryDelete(temp);
                    results.Add(ImportFailed(display, "源文件超过 " + (MaxPluginSourceBytes / 1024) + " KB，已丢弃。"));
                    return;
                }
            }
            catch (Exception ex)
            {
                TryDelete(temp);
                results.Add(ImportFailed(display, "读取失败：" + Describe(ex)));
                return;
            }
            InspectAndStage(temp, display, results);
        }

        private static void ImportArchive(string zipPath, string importDirectory,
            List<PluginImportResult> results)
        {
            string archiveName = Path.GetFileName(zipPath);
            int found = 0;
            try
            {
                using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                {
                    int scanned = 0;
                    int index = 0;
                    long total = 0;
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (++scanned > MaxArchiveEntries) break;
                        if (!entry.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
                        if (entry.FullName.IndexOf("__MACOSX", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                        found++;
                        index++;
                        string display = entry.Name;
                        if (entry.Length > MaxPluginSourceBytes)
                        {
                            results.Add(ImportFailed(display, "源文件声明大小超过 " + (MaxPluginSourceBytes / 1024) + " KB，已跳过。"));
                            continue;
                        }
                        if (total + entry.Length > MaxArchiveTotalBytes)
                        {
                            results.Add(ImportFailed(archiveName, "压缩包声明总量超过 " + (MaxArchiveTotalBytes / 1024 / 1024) + " MB，已停止。"));
                            break;
                        }

                        string temp = Path.Combine(importDirectory,
                            index.ToString() + "-" + SanitizeFileName(display));
                        long written = 0;
                        bool totalExceeded = false;
                        try
                        {
                            using (Stream input = entry.Open())
                            using (FileStream output = File.Create(temp))
                            {
                                byte[] buffer = new byte[64 * 1024];
                                int read;
                                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    written += read;
                                    if (written > MaxPluginSourceBytes) break;
                                    if (total + written > MaxArchiveTotalBytes) { totalExceeded = true; break; }
                                    output.Write(buffer, 0, read);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            TryDelete(temp);
                            results.Add(ImportFailed(display, "无法从压缩包解出：" + Describe(ex)));
                            continue;
                        }
                        if (written > MaxPluginSourceBytes || (new FileInfo(temp)).Length > MaxPluginSourceBytes)
                        {
                            TryDelete(temp);
                            results.Add(ImportFailed(display, "源文件实际解压大小超过 " + (MaxPluginSourceBytes / 1024) + " KB，已丢弃。"));
                            continue;
                        }
                        if (totalExceeded)
                        {
                            TryDelete(temp);
                            results.Add(ImportFailed(archiveName, "压缩包实际解压总量超过 " + (MaxArchiveTotalBytes / 1024 / 1024) + " MB，已停止解压。"));
                            break;
                        }
                        total += written;

                        InspectAndStage(temp, display, results);
                    }
                }

                if (found == 0)
                    results.Add(ImportFailed(archiveName, "压缩包里没有找到 .cs 文件。"));
            }
            catch (Exception ex)
            {
                results.Add(ImportFailed(archiveName, "无法读取压缩包：" + Describe(ex)));
            }
        }

        /// <summary>
        /// Compiles a candidate and checks that it contains exactly one public
        /// IPlugin type. It deliberately does not call Activator.CreateInstance,
        /// Initialize or CreateActions: those are only reached after the user has
        /// trusted the file.
        /// </summary>
        private static void InspectAndStage(string tempPath, string displayName,
            List<PluginImportResult> results)
        {
            string compileError;
            string inspectDll;
            if (!CompileToDll(tempPath, out inspectDll, out compileError))
            {
                if (inspectDll != null) TryDelete(inspectDll);
                results.Add(ImportFailed(displayName, compileError));
                return;
            }

            try
            {
                string inspectError = InspectInIsolatedDomain(inspectDll);
                if (inspectError != null)
                {
                    results.Add(ImportFailed(displayName, inspectError));
                    return;
                }
            }
            catch (Exception ex)
            {
                results.Add(ImportFailed(displayName, "类型检查失败：" + Describe(ex)));
                return;
            }
            finally
            {
                TryDelete(inspectDll);
            }

            string hash;
            try { hash = ComputeHash(tempPath); }
            catch (Exception ex)
            {
                results.Add(ImportFailed(displayName, "读取失败：" + Describe(ex)));
                return;
            }

            try
            {
                string pending = Path.Combine(PendingDirectory, hash);
                Directory.CreateDirectory(pending);
                try { ConfigStore.EnsurePrivateDirectoryAcl(PendingDirectory); } catch { }
                string staged = Path.Combine(pending, SanitizeFileName(displayName));
                File.Copy(tempPath, staged, true);

                PluginImportResult result = new PluginImportResult();
                result.DisplayName = displayName;
                result.FilePath = staged;
                result.StagedPath = staged;
                result.Hash = hash;
                result.PluginName = Path.GetFileNameWithoutExtension(displayName);
                result.Imported = true;
                results.Add(result);
            }
            catch (Exception ex)
            {
                results.Add(ImportFailed(displayName, "写入待启用目录失败：" + Describe(ex)));
            }
        }

        private static string SanitizeFileName(string name)
        {
            string file = Path.GetFileName(name == null ? "" : name);
            if (string.IsNullOrEmpty(file)) file = "plugin.cs";
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
                file = file.Replace(invalid[i], '_');
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) file += ".cs";
            return file;
        }

        private static PluginStatus FindLoaded(string filePath)
        {
            for (int i = 0; i < _plugins.Count; i++)
            {
                if (string.Equals(_plugins[i].FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                    return _plugins[i];
            }
            return null;
        }

        private static PluginStatus FindById(string pluginId)
        {
            for (int i = 0; i < _plugins.Count; i++)
            {
                if (string.Equals(_plugins[i].Id, pluginId, StringComparison.OrdinalIgnoreCase))
                    return _plugins[i];
            }
            return null;
        }

        /// <summary>Conventional folder for a plugin id ("plugins\&lt;id&gt;").</summary>
        internal static string FolderOfId(string pluginId)
        {
            return Path.Combine(PluginDirectory, SanitizeFolderName(pluginId));
        }

        /// <summary>
        /// The folder a loaded plugin actually lives in; falls back to the
        /// conventional one for ids that are not loaded right now.
        /// </summary>
        internal static string DataDirectoryOf(string pluginId)
        {
            PluginStatus loaded = FindById(pluginId);
            if (loaded != null && !string.IsNullOrEmpty(loaded.DataDirectory))
                return loaded.DataDirectory;
            return FolderOfId(pluginId);
        }

        // A source move is not committed until Initialize/CreateActions and action
        // registration have all succeeded. Until then both the old installed source
        // and the newly trusted source must be recoverable.
        private sealed class PluginSourceMigration
        {
            public string Source;
            public string Target;
            public string Backup;
            public string OriginalFileName;
            public bool HadTarget;
            public bool TargetReplaced;
            public bool Committed;
        }

        private static PluginSourceMigration MigrateIntoFolder(PluginStatus status, string pluginFolder, bool move)
        {
            if (!move) return null;
            string source = status.FilePath;
            string target = Path.Combine(pluginFolder, Path.GetFileName(source));
            if (string.Equals(target, source, StringComparison.OrdinalIgnoreCase)) return null;
            PluginSourceMigration m = new PluginSourceMigration();
            m.Source = source;
            m.Target = target;
            m.OriginalFileName = status.FileName;
            try
            {
                Directory.CreateDirectory(pluginFolder);
                if (File.Exists(target))
                {
                    m.HadTarget = true;
                    m.Backup = Path.Combine(pluginFolder, "." + Path.GetFileName(target) + ".capslock-rollback-" + Guid.NewGuid().ToString("N"));
                    File.Copy(target, m.Backup, false);
                }
                // Copy to a distinct target, then remove the staged original. Copying
                // (rather than overwriting in place) leaves the original available
                // for rollback if the copy itself fails part way through.
                File.Copy(source, target, true);
                m.TargetReplaced = true;
                File.Delete(source);
                status.FilePath = target;
                status.FileName = Path.GetFileName(target);
                ConfigStore.Log("插件已移入独立目录（等待加载校验）：" + source + " → " + target);
                return m;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("插件移入独立目录失败：" + source + " - " + ex.Message);
                RollbackSourceMigration(m, status);
                throw;
            }
        }

        private static void CommitSourceMigration(PluginSourceMigration m, PluginStatus status)
        {
            if (m == null || m.Committed) return;
            m.Committed = true;
            string target = m.Target;
            string source = m.Source;
            try
            {
                if (m.HadTarget)
                {
                    ConfigStore.Log("插件源文件已覆盖更新：" + target);
                    TryDelete(m.Backup);
                }
                else
                {
                    ConfigStore.Log("插件已移入独立目录：" + source + " → " + target);
                }
                // Only the canonical plugins\<id> folder holds this single plugin's
                // sources. Remove stale copies AFTER commit; a failed update must
                // leave the previous working source and its siblings untouched.
                string ownFull = Path.GetFullPath(FolderOfId(status.Id)).TrimEnd('\\');
                string folderFull = Path.GetFullPath(Path.GetDirectoryName(target)).TrimEnd('\\');
                if (string.Equals(ownFull, folderFull, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(ownFull, Path.GetFullPath(PluginDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    string targetFull = Path.GetFullPath(target);
                    string[] siblings = Directory.GetFiles(Path.GetDirectoryName(target), "*.cs");
                    for (int i = 0; i < siblings.Length; i++)
                    {
                        if (string.Equals(Path.GetFullPath(siblings[i]), targetFull, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            FileAttributes attr = File.GetAttributes(siblings[i]);
                            if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        }
                        catch { continue; }
                        ConfigStore.Log("清理插件目录中的旧源文件副本：" + siblings[i]);
                        TryDelete(siblings[i]);
                    }
                }
            }
            catch (Exception ex) { ConfigStore.Log("提交插件源文件迁移时清理旧副本失败：" + ex.Message); }
        }

        private static void RollbackSourceMigration(PluginSourceMigration m, PluginStatus status)
        {
            if (m == null || m.Committed) return;
            bool restored = true;
            try
            {
                // If the new bytes reached Target, move them back to the staging
                // location. If Source still exists it was never lost and is intact.
                if (m.TargetReplaced && !File.Exists(m.Source))
                    File.Copy(m.Target, m.Source, false);
            }
            catch (Exception ex)
            {
                restored = false;
                ConfigStore.Log("恢复插件原待加载源文件失败：" + m.Source + " - " + ex.Message);
            }
            try
            {
                if (m.HadTarget)
                {
                    if (m.Backup != null && File.Exists(m.Backup))
                    {
                        File.Copy(m.Backup, m.Target, true);
                        if (restored) TryDelete(m.Backup);
                    }
                }
                else if (File.Exists(m.Target)) TryDelete(m.Target);
            }
            catch (Exception ex)
            {
                restored = false;
                ConfigStore.Log("恢复插件旧版本源文件失败：" + m.Target + " - " + ex.Message
                    + (m.Backup != null ? "；备份保留于 " + m.Backup : ""));
            }
            if (status != null)
            {
                status.FilePath = m.Source;
                status.FileName = m.OriginalFileName;
            }
            if (restored) ConfigStore.Log("插件加载未成功，已恢复迁移前的源文件：" + m.Source);
        }

        private static bool IsWorkingFile(string path)
        {
            string normalized = path == null ? "" : path.Replace('/', '\\');
            return normalized.IndexOf("\\.build\\", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("\\.import\\", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("\\.pending\\", StringComparison.OrdinalIgnoreCase) >= 0
                || normalized.IndexOf("\\settings\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsWorkingDirectory(string name)
        {
            return string.Equals(name, ".build", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ".import", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ".pending", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "settings", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Staged files in .pending are excluded from normal directory scans so
        /// untrusted candidates never appear in the plugin list or run. Only
        /// staged files whose current SHA-256 is already in the trust store are
        /// returned here (for example right after TrustImports or after a crash
        /// between saving trust and moving the staged file); LoadFile moves them
        /// out of .pending into their final plugin folder.
        /// </summary>
        private static List<string> FindTrustedPendingFiles()
        {
            List<string> files = new List<string>();
            try
            {
                if (!Directory.Exists(PendingDirectory)) return files;
                string[] found = Directory.GetFiles(PendingDirectory, "*.cs", SearchOption.AllDirectories);
                HashSet<string> trusted = SnapshotTrustedHashes();
                for (int i = 0; i < found.Length && files.Count < 500; i++)
                {
                    try
                    {
                        FileAttributes attr = File.GetAttributes(found[i]);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        string hash = ComputeHash(found[i]);
                        if (trusted.Contains(hash)) files.Add(found[i]);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("读取暂存插件目录失败：" + ex.Message);
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static List<string> FindPluginFiles(string root)
        {
            List<string> files = new List<string>();
            try
            {
                FileAttributes rootAttributes = File.GetAttributes(root);
                if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
                {
                    ConfigStore.Log("插件根目录是重解析点，已跳过：" + root);
                    return files;
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("读取插件根目录失败：" + root + " - " + ex.Message);
                return files;
            }

            Stack<string> pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                string directory = pending.Pop();
                try
                {
                    string[] found = Directory.GetFiles(directory, "*.cs");
                    for (int i = 0; i < found.Length; i++)
                    {
                        if (IsWorkingFile(found[i])) continue;
                        try
                        {
                            FileAttributes attributes = File.GetAttributes(found[i]);
                            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                        }
                        catch { continue; }
                        files.Add(found[i]);
                    }

                    string[] children = Directory.GetDirectories(directory);
                    for (int i = 0; i < children.Length; i++)
                    {
                        string name = Path.GetFileName(children[i]);
                        if (IsWorkingDirectory(name)) continue;
                        try
                        {
                            FileAttributes attributes = File.GetAttributes(children[i]);
                            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                        }
                        catch { continue; }
                        pending.Push(children[i]);
                    }
                }
                catch (Exception ex)
                {
                    ConfigStore.Log("读取插件目录失败：" + directory + " - " + ex.Message);
                }
            }

            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static string SanitizeFolderName(string pluginId)
        {
            if (string.IsNullOrEmpty(pluginId)) return "plugin";

            StringBuilder builder = new StringBuilder(pluginId.Length);
            for (int i = 0; i < pluginId.Length; i++)
            {
                char c = pluginId[i];
                if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') builder.Append(c);
                else builder.Append('_');
            }
            return builder.ToString();
        }

        private static PluginStatus LoadFile(string file, string hash,
            HashSet<string> usedPluginIds, HashSet<string> usedActionIds, bool register)
        {
            PluginStatus status = new PluginStatus();
            status.FilePath = file;
            status.FileName = Path.GetFileName(file);
            status.Name = Path.GetFileNameWithoutExtension(file);
            status.Hash = hash;
            status.Trusted = false;

            bool alreadyTrusted;
            lock (_sync) alreadyTrusted = _trustedHashes.Contains(hash);
            if (register && !alreadyTrusted)
            {
                status.Error = "插件未信任。";
                return status;
            }
            status.Trusted = true;

            string compileError;
            Assembly assembly = CompileFile(file, out compileError);
            if (assembly == null)
            {
                status.Error = string.IsNullOrEmpty(compileError) ? "编译失败。" : compileError;
                return status;
            }

            bool initializeStarted = false;
            PluginSourceMigration migration = null;
            try
            {
                Type pluginType = FindPluginType(assembly);
                if (pluginType == null)
                {
                    status.Error = "未找到 public 的 CapsLockLite.IPlugin 实现。";
                    return status;
                }

                IPlugin plugin = (IPlugin)Activator.CreateInstance(pluginType);
                status.Instance = plugin;
                status.Id = plugin.Id == null ? "" : plugin.Id;
                status.Name = string.IsNullOrEmpty(plugin.Name) ? status.Id : plugin.Name;
                status.Version = plugin.Version == null ? "" : plugin.Version;
                status.Author = plugin.Author == null ? "" : plugin.Author;
                status.Description = plugin.Description == null ? "" : plugin.Description;

                if (!IsValidPluginId(status.Id))
                {
                    status.Error = "插件 Id 不合法：" + status.Id
                        + "（要求小写、点分，例如 com.example.screenshot）";
                    return status;
                }
                if (usedPluginIds.Contains(status.Id))
                {
                    status.Error = "插件 Id 与另一个插件重复：" + status.Id;
                    return status;
                }

                string normalized = file.Replace('/', '\\');
                string currentDirectory = Path.GetDirectoryName(file) ?? "";
                string ownFolder = FolderOfId(status.Id);
                bool inPluginsRoot = string.Equals(
                    currentDirectory.TrimEnd('\\'), PluginDirectory.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
                bool alreadyInOwnFolder = string.Equals(
                    currentDirectory.TrimEnd('\\'), ownFolder.TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
                bool inPending = normalized.IndexOf("\\.pending\\", StringComparison.OrdinalIgnoreCase) >= 0;

                bool useOwnFolder = !alreadyInOwnFolder && (inPluginsRoot || inPending);
                if (string.IsNullOrEmpty(currentDirectory)) useOwnFolder = true;
                string pluginFolder = useOwnFolder ? ownFolder : currentDirectory;

                // Stage the move before Initialize so the plugin receives its final
                // FilePath. It stays reversible until registration has fully succeeded.
                if (register) migration = MigrateIntoFolder(status, pluginFolder, inPluginsRoot || inPending);
                try { Directory.CreateDirectory(pluginFolder); } catch { }
                try { ConfigStore.EnsurePrivateDirectoryAcl(pluginFolder); } catch { }
                status.DataDirectory = pluginFolder;

                List<IPluginAction> valid = new List<IPluginAction>();
                List<string> newActionIds = new List<string>();
                string checkError = null;

                int themeDpi = Theme.Dpi;
                bool themeDark = Theme.IsDark;
                System.Drawing.Color themeAccent = Theme.Accent;
                RunOnPluginThread(delegate
                {
                    IPluginHosted hosted = plugin as IPluginHosted;
                    if (hosted != null)
                    {
                        initializeStarted = true;
                        hosted.Initialize(new PluginHostInfo(status.Id, status.FilePath, pluginFolder,
                            PluginDirectory, themeDpi, themeDark, themeAccent));
                    }

                    IPluginAction[] actions = plugin.CreateActions();
                    if (actions == null) actions = new IPluginAction[0];
                    if (actions.Length == 0)
                    {
                        checkError = "插件没有提供任何动作。";
                        return;
                    }

                    HashSet<string> localIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < actions.Length; i++)
                    {
                        IPluginAction action = actions[i];
                        if (action == null) { checkError = "CreateActions 返回了 null 动作。"; return; }
                        string localId = action.Id == null ? "" : action.Id;
                        if (!IsValidPluginActionId(localId))
                        {
                            checkError = "动作 Id 不合法：" + localId + "（要求小写，可含点、下划线、连字符）";
                            return;
                        }
                        if (!localIds.Add(localId)) { checkError = "插件内动作 Id 重复：" + localId; return; }
                        if (string.IsNullOrEmpty(action.Name))
                        {
                            checkError = "动作 " + localId + " 的 Name 不能为空。";
                            return;
                        }
                        string fullId = ActionCatalog.PluginIdPrefix + status.Id + "." + localId;
                        if (fullId.Length > 120) { checkError = "动作 Id 过长：" + fullId; return; }
                        if (usedActionIds.Contains(fullId) || ActionCatalog.Contains(fullId))
                        {
                            checkError = "动作 Id 与其他动作冲突：" + fullId;
                            return;
                        }
                        valid.Add(action);
                        newActionIds.Add(fullId);
                    }
                }, 15000);

                if (checkError != null)
                {
                    status.Error = checkError;
                    return status;
                }

                List<ActionDef> defs = new List<ActionDef>();
                if (register)
                {
                    List<string> registrationErrors = new List<string>();
                    IList<ActionDef> registered = ActionCatalog.RegisterPluginActions(
                        status.Id, valid, registrationErrors);
                    if (registrationErrors.Count > 0 || registered.Count != valid.Count)
                    {
                        status.Error = registrationErrors.Count > 0
                            ? string.Join("；", registrationErrors.ToArray())
                            : "插件动作注册未完整提交。";
                        return status;
                    }
                    for (int i = 0; i < registered.Count; i++) defs.Add(registered[i]);
                }

                status.Actions = defs;
                status.ActionCount = defs.Count;
                usedPluginIds.Add(status.Id);
                for (int i = 0; i < newActionIds.Count; i++) usedActionIds.Add(newActionIds[i]);
                if (register)
                {
                    lock (_sync)
                    {
                        for (int i = 0; i < defs.Count; i++)
                            _byActionId[defs[i].Id] = new RegisteredAction(status.Id, defs[i].PluginAction);
                    }
                }
                if (register) CommitSourceMigration(migration, status);
                return status;
            }
            catch (TargetInvocationException ex)
            {
                Exception inner = ex;
                while (inner is TargetInvocationException && inner.InnerException != null)
                    inner = inner.InnerException;
                status.Error = "插件初始化失败：" + Describe(inner);
                return status;
            }
            catch (Exception ex)
            {
                status.Error = "插件加载失败：" + Describe(ex);
                return status;
            }
            finally
            {
                if (migration != null && !migration.Committed)
                {
                    try { RollbackSourceMigration(migration, status); }
                    catch (Exception rollbackEx) { ConfigStore.Log("回滚插件源文件迁移异常：" + rollbackEx.Message); }
                }
                if (!status.IsLoaded && status.Instance != null)
                {
                    IPlugin failedPlugin = status.Instance;
                    bool shutdownNeeded = initializeStarted || failedPlugin is IPluginHosted;
                    try
                    {
                        RunOnPluginThread(delegate
                        {
                            if (shutdownNeeded)
                            {
                                try
                                {
                                    IPluginLifecycle lifecycle = failedPlugin as IPluginLifecycle;
                                    if (lifecycle != null) lifecycle.Shutdown();
                                }
                                catch { }
                            }
                            try
                            {
                                IDisposable disposable = failedPlugin as IDisposable;
                                if (disposable != null) disposable.Dispose();
                            }
                            catch { }
                        }, 5000);
                    }
                    catch (Exception cleanupEx)
                    {
                        ConfigStore.Log("清理加载失败的插件异常：" + cleanupEx.Message);
                    }
                    status.Instance = null;
                }
            }
        }

        private static string Describe(Exception ex)
        {
            if (ex == null) return "";
            Exception inner = ex;
            while (inner.InnerException != null) inner = inner.InnerException;
            return inner.GetType().Name + ": " + inner.Message;
        }

        private static Type FindPluginType(Assembly assembly)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types;
            }
            if (types == null) return null;

            Type found = null;
            for (int i = 0; i < types.Length; i++)
            {
                Type type = types[i];
                if (type == null || !type.IsPublic || type.IsAbstract || type.IsInterface) continue;
                if (!typeof(IPlugin).IsAssignableFrom(type)) continue;
                if (type.GetConstructor(Type.EmptyTypes) == null) continue;
                if (found != null)
                    throw new InvalidOperationException("一个插件文件只能包含一个 public 的 IPlugin 实现。");
                found = type;
            }
            return found;
        }

        private static string InspectInIsolatedDomain(string dllPath)
        {
            string hostExe = typeof(PluginRuntime).Assembly.Location;
            AppDomainSetup setup = new AppDomainSetup();
            setup.ApplicationBase = Path.GetDirectoryName(hostExe);
            setup.ShadowCopyFiles = "false";
            AppDomain domain = AppDomain.CreateDomain("CapsLockLite.PluginInspect", null, setup);
            try
            {
                object proxy = domain.CreateInstanceAndUnwrap(
                    typeof(PluginInspectProxy).Assembly.FullName, typeof(PluginInspectProxy).FullName);
                return ((PluginInspectProxy)proxy).Inspect(dllPath, hostExe);
            }
            finally
            {
                try { AppDomain.Unload(domain); }
                catch (Exception ex) { ConfigStore.Log("卸载插件检查域失败：" + ex.Message); }
            }
        }

        private static Assembly CompileFile(string file, out string error)
        {
            string dllPath;
            if (!CompileToDll(file, out dllPath, out error))
            {
                if (dllPath != null) TryDelete(dllPath);
                return null;
            }
            try
            {
                // Load from bytes so the temporary dll is not locked and can be
                // deleted right away; the assembly stays usable for the lifetime.
                return Assembly.Load(File.ReadAllBytes(dllPath));
            }
            catch (Exception ex)
            {
                error = "加载插件编译结果失败：" + Describe(ex);
                return null;
            }
            finally
            {
                TryDelete(dllPath);
            }
        }

        private static bool CompileToDll(string file, out string dllPath, out string error)
        {
            error = null;
            dllPath = null;
            string buildDirectory = Path.Combine(PluginDirectory, ".build");
            string token = Guid.NewGuid().ToString("N");
            string output = Path.Combine(buildDirectory, "plugin-" + token + ".dll");

            try
            {
                Directory.CreateDirectory(buildDirectory);

                string compiler = FindCompiler();
                if (compiler == null)
                {
                    error = "找不到 C# 编译器 csc.exe，需要 .NET Framework 4.x。";
                    return false;
                }

                string framework = RuntimeEnvironment.GetRuntimeDirectory();
                string arguments = "/nologo /target:library /langversion:5 /optimize+ /debug-"
                    + " /out:" + Quote(output)
                    + " /r:" + Quote(Path.Combine(framework, "System.dll"))
                    + " /r:" + Quote(Path.Combine(framework, "System.Core.dll"))
                    + " /r:" + Quote(Path.Combine(framework, "System.Drawing.dll"))
                    + " /r:" + Quote(Path.Combine(framework, "System.Windows.Forms.dll"))
                    // The contract lives in this executable; compiling against the
                    // running host turns API drift into a compile error.
                    + " /r:" + Quote(typeof(PluginRuntime).Assembly.Location)
                    + " " + Quote(file);

                ProcessStartInfo info = new ProcessStartInfo();
                // Run csc directly, without cmd.exe. That removes the shell from
                // the trust boundary: percent signs and other cmd metacharacters
                // in a plugin file name are just characters in an argument.
                info.FileName = compiler;
                info.Arguments = arguments;
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.WindowStyle = ProcessWindowStyle.Hidden;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;

                // Give the compiler a scratch directory we know is writable, so a
                // locked-down or sandboxed TEMP cannot break plugin loading.
                try
                {
                    info.EnvironmentVariables["TEMP"] = buildDirectory;
                    info.EnvironmentVariables["TMP"] = buildDirectory;
                }
                catch { }

                StringBuilder diagnostics = new StringBuilder();
                object diagnosticsGate = new object();
                DataReceivedEventHandler collect = delegate(object sender, DataReceivedEventArgs args)
                {
                    if (args == null || args.Data == null) return;
                    lock (diagnosticsGate) diagnostics.AppendLine(args.Data);
                };

                using (Process process = new Process())
                {
                    process.StartInfo = info;
                    process.OutputDataReceived += collect;
                    process.ErrorDataReceived += collect;
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    if (!process.WaitForExit(CompileTimeoutMs))
                    {
                        try { process.Kill(); }
                        catch { }
                        try { process.WaitForExit(2000); }
                        catch { }
                        error = "编译器超时（" + (CompileTimeoutMs / 1000) + " 秒），已终止。";
                        return false;
                    }
                    // Flush the asynchronous output handlers.
                    process.WaitForExit();

                    int exitCode = process.ExitCode;
                    string text;
                    lock (diagnosticsGate) text = diagnostics.ToString();

                    if (exitCode != 0 || !File.Exists(output))
                    {
                        error = string.IsNullOrEmpty(text)
                            ? "编译失败，退出码 " + exitCode + "。"
                            : text.Trim();
                        return false;
                    }

                    dllPath = output;
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = "编译插件失败：" + Describe(ex);
                TryDelete(output);
                return false;
            }
            finally
            {
                if (dllPath == null) TryDelete(output);
            }
        }



        private static string FindCompiler()
        {
            // Deliberately ignore a CSC environment override: plugin compilation
            // should always use the framework compiler that ships with Windows.
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string[] candidates = new string[]
            {
                Path.Combine(windows, @"Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
                Path.Combine(windows, @"Microsoft.NET\Framework\v4.0.30319\csc.exe")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        private static string Quote(string value)
        {
            return "\"" + value + "\"";
        }

        private static string ReadText(string path)
        {
            try
            {
                if (!File.Exists(path)) return "";
                // csc writes diagnostics in the console code page, not UTF-8.
                return File.ReadAllText(path, Encoding.Default);
            }
            catch
            {
                return "";
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        private static void CleanBuildDirectory()
        {
            string buildDirectory = Path.Combine(PluginDirectory, ".build");
            try
            {
                if (!Directory.Exists(buildDirectory)) return;
                string[] leftovers = Directory.GetFiles(buildDirectory);
                for (int i = 0; i < leftovers.Length; i++) TryDelete(leftovers[i]);
            }
            catch { }
        }

        /// <summary>Removes extraction leftovers from an interrupted import.</summary>
        private static void CleanImportDirectory()
        {
            string importDirectory = Path.Combine(PluginDirectory, ".import");
            try
            {
                if (Directory.Exists(importDirectory))
                    Directory.Delete(importDirectory, true);
            }
            catch { }
        }

        private static void CleanEmptyPendingFolders()
        {
            try
            {
                if (!Directory.Exists(PendingDirectory)) return;
                string[] directories = Directory.GetDirectories(PendingDirectory);
                for (int i = 0; i < directories.Length; i++)
                {
                    try
                    {
                        if (Directory.GetFiles(directories[i]).Length == 0
                            && Directory.GetDirectories(directories[i]).Length == 0)
                            Directory.Delete(directories[i]);
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>
        /// Plugins are compiled in memory and reference this executable by name;
        /// resolve that reference to the already loaded host assembly.
        /// </summary>
        private static Assembly ResolveHostAssembly(object sender, ResolveEventArgs args)
        {
            Assembly host = typeof(PluginRuntime).Assembly;
            AssemblyName requested;
            try { requested = new AssemblyName(args.Name); }
            catch { return null; }
            if (string.Equals(requested.Name, host.GetName().Name, StringComparison.OrdinalIgnoreCase))
                return host;
            return null;
        }
    }

    /// <summary>Marshal-by-reference proxy used only inside a throwaway inspection AppDomain.</summary>
    public sealed class PluginInspectProxy : MarshalByRefObject
    {
        public override object InitializeLifetimeService()
        {
            return null;
        }

        public string Inspect(string dllPath, string hostExePath)
        {
            string hostName = System.Reflection.AssemblyName.GetAssemblyName(hostExePath).Name;
            AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs args)
            {
                string requested = new AssemblyName(args.Name).Name;
                if (string.Equals(requested, hostName, StringComparison.OrdinalIgnoreCase))
                    return Assembly.LoadFrom(hostExePath);
                return null;
            };
            Assembly asm = Assembly.Load(File.ReadAllBytes(dllPath));
            Type pluginContract = Assembly.LoadFrom(hostExePath).GetType("CapsLockLite.IPlugin", true);
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; }

            Type found = null;
            if (types != null)
            {
                for (int i = 0; i < types.Length; i++)
                {
                    Type t = types[i];
                    if (t == null || !t.IsPublic || t.IsAbstract || t.IsInterface) continue;
                    if (!pluginContract.IsAssignableFrom(t)) continue;
                    if (t.GetConstructor(Type.EmptyTypes) == null) continue;
                    if (found != null)
                        return "一个插件文件只能包含一个 public 的无参 IPlugin 实现。";
                    found = t;
                }
            }
            return found == null ? "未找到 public 的 CapsLockLite.IPlugin 实现（需有无参构造函数）。" : null;
        }
    }
}
