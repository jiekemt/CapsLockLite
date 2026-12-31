using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static class ConfigStore
    {
        private static string _configDirectory;

        public static string ConfigDirectory
        {
            get
            {
                if (_configDirectory == null)
                    _configDirectory = ResolveConfigDirectory();
                return _configDirectory;
            }
        }

        /// <summary>
        /// Test-only override used by --selftest. It keeps the self-test away
        /// from the real %APPDATA% folder and from the user's plugins.
        /// </summary>
        internal static void UseTestDirectory(string directory)
        {
            if (string.IsNullOrEmpty(directory)) return;
            _configDirectory = Path.GetFullPath(directory);
            _saveBlockedReason = null;
            LastLoadNotice = null;
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDirectory, "settings.json"); }
        }

        /// <summary>
        /// True when the config/plugin directory is not writable by a broad
        /// principal such as Everyone, Authenticated Users, Users or
        /// Interactive. Plugin loading is refused when this is false: otherwise
        /// another local user could plant plugin source.
        /// </summary>
        public static bool IsConfigDirectoryPrivate
        {
            get
            {
                if (!IsDirectoryPrivate(ConfigDirectory)) return false;
                string plugins = Path.Combine(ConfigDirectory, "plugins");
                if (Directory.Exists(plugins) && !IsDirectoryPrivate(plugins)) return false;
                string trust = Path.Combine(plugins, "trusted.txt");
                if (File.Exists(trust) && !IsPathPrivateToTrustedPrincipals(trust)) return false;
                return true;
            }
        }

        public static string LogPath
        {
            get { return Path.Combine(ConfigDirectory, "error.log"); }
        }

        public static string DisplayConfigPath
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrEmpty(appData)
                    && ConfigPath.StartsWith(appData, StringComparison.OrdinalIgnoreCase))
                    return "%APPDATA%" + ConfigPath.Substring(appData.Length);
                return ConfigPath;
            }
        }

        private static string ResolveConfigDirectory()
        {
            // Keep all writable state inside a per-user directory. The old
            // CAPSLOCKLITE_DATA_DIR override and the "next to the exe" fallback
            // both allowed another user (or a redirect) to plant plugin source
            // that this process would later execute. Portable deployments should
            // use a per-user folder, not a shared one.
            string fallback = null;

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                string candidate = Path.Combine(appData, "CapsLockLite");
                if (CanWrite(candidate))
                {
                    if (fallback == null) fallback = candidate;
                    if (IsDirectoryPrivate(candidate)) return candidate;
                }
            }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
            {
                string candidate = Path.Combine(local, "CapsLockLite");
                if (CanWrite(candidate))
                {
                    if (fallback == null) fallback = candidate;
                    if (IsDirectoryPrivate(candidate)) return candidate;
                }
            }

            // Last resort: a per-user temp directory. It is still private to the
            // current user on a normal Windows installation.
            string temp = Path.Combine(Path.GetTempPath(), "CapsLockLite");
            if (CanWrite(temp))
            {
                if (fallback == null) fallback = temp;
                if (IsDirectoryPrivate(temp)) return temp;
            }

            if (fallback != null) return fallback;

            // Let the first real write report the failure instead of silently
            // using a path we know is unusable.
            return Path.Combine(appData ?? "", "CapsLockLite");
        }

        private static bool IsDirectoryPrivate(string directory)
        {
            try
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return false;
                DirectoryInfo info = new DirectoryInfo(directory);
                DirectorySecurity security = info.GetAccessControl();
                AuthorizationRuleCollection rules = security.GetAccessRules(
                    true, true, typeof(SecurityIdentifier));
                return RulesOnlyAllowTrustedPrincipals(rules);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPathPrivateToTrustedPrincipals(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    DirectorySecurity security = new DirectoryInfo(path).GetAccessControl();
                    return RulesOnlyAllowTrustedPrincipals(security.GetAccessRules(true, true, typeof(SecurityIdentifier)));
                }
                if (File.Exists(path))
                {
                    FileSecurity security = new FileInfo(path).GetAccessControl();
                    return RulesOnlyAllowTrustedPrincipals(security.GetAccessRules(true, true, typeof(SecurityIdentifier)));
                }
                return IsDirectoryPrivate(Path.GetDirectoryName(path));
            }
            catch { return false; }
        }

        private static HashSet<string> GetTrustedPrincipalSids()
        {
            HashSet<string> sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            sids.Add("S-1-5-18");
            sids.Add("S-1-5-32-544");
            sids.Add("S-1-3-0");
            sids.Add("S-1-3-1");
            try
            {
                SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
                if (user != null) sids.Add(user.Value);
            }
            catch { }
            return sids;
        }

        private static bool RulesOnlyAllowTrustedPrincipals(AuthorizationRuleCollection rules)
        {
            HashSet<string> allowed = GetTrustedPrincipalSids();
            foreach (AuthorizationRule raw in rules)
            {
                FileSystemAccessRule rule = raw as FileSystemAccessRule;
                if (rule == null) continue;
                if (rule.AccessControlType != AccessControlType.Allow) continue;
                string sid = rule.IdentityReference == null ? "" : rule.IdentityReference.Value;
                if (!allowed.Contains(sid)) return false;
            }
            return true;
        }

        internal static void EnsurePrivateDirectoryAcl(string directory)
        {
            try
            {
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
                DirectorySecurity security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                foreach (string sid in new string[] { "S-1-5-18", "S-1-5-32-544" })
                {
                    security.AddAccessRule(new FileSystemAccessRule(
                        new SecurityIdentifier(sid), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                }
                SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
                if (user != null)
                    security.AddAccessRule(new FileSystemAccessRule(
                        user, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(directory).SetAccessControl(security);
            }
            catch (Exception ex) { Log("设置私有目录 ACL 失败：" + ex.Message); }
        }

        internal static void EnsurePrivateFileAcl(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                FileSecurity security = new FileSecurity();
                security.SetAccessRuleProtection(true, false);
                foreach (string sid in new string[] { "S-1-5-18", "S-1-5-32-544" })
                {
                    security.AddAccessRule(new FileSystemAccessRule(
                        new SecurityIdentifier(sid), FileSystemRights.FullControl, AccessControlType.Allow));
                }
                SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
                if (user != null)
                    security.AddAccessRule(new FileSystemAccessRule(
                        user, FileSystemRights.FullControl, AccessControlType.Allow));
                new FileInfo(path).SetAccessControl(security);
            }
            catch (Exception ex) { Log("设置私有文件 ACL 失败：" + ex.Message); }
        }

        private static bool CanWrite(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public const int MaxJsonLength = 64 * 1024 * 1024;

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = MaxJsonLength;
            return s;
        }

        private static readonly JavaScriptSerializer _serializer = CreateSerializer();

        public static string LastLoadNotice { get; private set; }

        // A failed read must not turn the defaults shown in memory into the next
        // autosave's "latest" configuration. Keep the session read-only until a
        // later LoadOrCreate actually manages to read or write the store.
        private static volatile string _saveBlockedReason;

        internal static bool IsSaveBlocked { get { return _saveBlockedReason != null; } }

        private static void BlockSaves(string reason)
        {
            _saveBlockedReason = string.IsNullOrEmpty(reason) ? "配置读写失败。" : reason;
        }

        public static AppSettings LoadOrCreate()
        {
            LastLoadNotice = null;
            _saveBlockedReason = null;
            if (!File.Exists(ConfigPath))
            {
                AppSettings fromBak = TryRecoverBackup(true);
                if (fromBak != null) return fromBak;
                AppSettings fresh = CreateDefault();
                try { Save(fresh); }
                catch (Exception ex) { Log("默认配置首次写入失败：" + ex.Message); }
                return fresh;
            }

            bool jsonCorrupt = false;
            Exception lastIo = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    AppSettings settings = _serializer.Deserialize<AppSettings>(json);
                    if (settings == null) throw new InvalidDataException("配置文件内容为空。");
                    Normalize(settings);
                    return settings;
                }
                catch (Exception ex)
                {
                    if (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        lastIo = ex;
                        if (attempt < 2) Thread.Sleep(100);
                        continue;
                    }
                    jsonCorrupt = true;
                    Log("配置 JSON 解析失败：" + ex.Message);
                    break;
                }
            }

            if (!jsonCorrupt && lastIo != null)
            {
                // Antivirus / sync lock / ACL error: never write defaults over a file
                // we merely failed to read, and never rotate the good .bak.
                BlockSaves("配置文件暂时无法读取：" + lastIo.Message);
                LastLoadNotice = "配置文件暂时被占用，本次暂未加载已保存的快捷键；原文件与备份均未改动。本次运行不会保存配置，请解除占用后重新加载或重启。";
                Log("配置被占用（重试 3 次后仍失败），本次不覆盖写盘：" + lastIo.Message);
                return CreateDefault();
            }

            // Keep the damaged main file before recovery replaces it. The backup
            // write uses no rotation, so this copy is the only forensic record.
            string brokenPath = ConfigPath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".json";
            bool brokenCopied = false;
            try { File.Copy(ConfigPath, brokenPath, false); brokenCopied = true; }
            catch (Exception ex) { Log("损坏配置原文另存失败：" + ex.Message); }
            AppSettings recovered = TryRecoverBackup(brokenCopied);
            if (recovered != null) return recovered;

            AppSettings defaults = CreateDefault();
            bool defaultsWritten = false;
            try
            {
                WriteAtomic(ConfigPath, JsonPretty.Format(_serializer.Serialize(defaults)), false);
                defaultsWritten = true;
            }
            catch (Exception ex) { Log("损坏配置另存/默认配置写入失败：" + ex.Message); }
            if (!defaultsWritten) BlockSaves("损坏配置未能安全保存为默认配置。");
            LastLoadNotice = defaultsWritten
                ? (brokenCopied ? "配置文件及备份均损坏，已重置为默认配置（原文件已另存为 .broken 备份）。"
                    : "配置文件及备份均损坏，已重置为默认配置，但未能另存原损坏文件。")
                : "配置文件及备份均损坏，默认配置仅载入内存，未能安全写回；本次运行不会自动保存配置。";
            Log(LastLoadNotice);
            return defaults;
        }

        private static AppSettings TryRecoverBackup(bool canReplaceMain)
        {
            string bak = ConfigPath + ".bak";
            try
            {
                if (!File.Exists(bak)) return null;
                string json = File.ReadAllText(bak, Encoding.UTF8);
                AppSettings bakSettings = _serializer.Deserialize<AppSettings>(json);
                if (bakSettings == null) return null;
                Normalize(bakSettings);
                if (!canReplaceMain)
                {
                    BlockSaves("损坏的主配置未能另存，未写回恢复内容。");
                    LastLoadNotice = "已从备份 (.bak) 恢复配置到内存，但未能在替换前另存损坏的主文件；本次运行不会自动保存配置。";
                    Log(LastLoadNotice);
                    return bakSettings;
                }
                try
                {
                    WriteAtomic(ConfigPath, JsonPretty.Format(_serializer.Serialize(bakSettings)), false);
                    LastLoadNotice = "配置文件异常，已从备份 (.bak) 恢复。";
                }
                catch (Exception writeEx)
                {
                    // The main file is still the broken one. Allowing a normal Save
                    // to rotate it into .bak would destroy the only good copy.
                    BlockSaves("从备份恢复后写回主文件失败：" + writeEx.Message);
                    LastLoadNotice = "已从备份 (.bak) 恢复配置到内存，但写回主文件失败；本次运行不会自动保存配置：" + writeEx.Message;
                    Log(LastLoadNotice);
                }
                Log("已从 .bak 恢复配置。");
                return bakSettings;
            }
            catch (Exception ex)
            {
                Log(".bak 备份也不可用：" + ex.Message);
                return null;
            }
        }

        public static AppSettings CreateDefault()
        {
            AppSettings s = new AppSettings();
            s.ThemeId = ThemeIds.Default;
            s.Mappings = ActionCatalog.CreateDefaultMappings();
            return s;
        }

        public static void Save(AppSettings settings)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            string blocked = _saveBlockedReason;
            if (blocked != null)
                throw new InvalidOperationException("配置处于只读降级状态，未写入文件以免覆盖已保存的配置（" + blocked + "）。");
            Normalize(settings);
            string json = JsonPretty.Format(_serializer.Serialize(settings));
            WriteAtomic(ConfigPath, json, true);
        }

        internal static void WriteAtomic(string path, string text, bool rotateBackup)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            bool ok = false;
            try
            {
                string backup = path + ".bak";
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(temp, path, rotateBackup ? backup : null, true);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        // Only unsupported API (not real IO failures): copy fallback.
                        if (rotateBackup) { try { File.Copy(path, backup, true); } catch { } }
                        File.Copy(temp, path, true);
                        TryDelete(temp);
                    }
                    catch (NotSupportedException)
                    {
                        if (rotateBackup) { try { File.Copy(path, backup, true); } catch { } }
                        File.Copy(temp, path, true);
                        TryDelete(temp);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
                ok = true;
            }
            finally
            {
                // Keep .tmp on write failure so a half-written copy never leaves
                // the user with zero intact copies of their configuration.
                if (ok) TryDelete(temp);
            }
        }

        internal static void SaveConfigTextAtomic(string path, string text)
        {
            // Validate the edited text parses into settings before replacing on disk.
            AppSettings parsed = _serializer.Deserialize<AppSettings>(text);
            if (parsed == null) throw new InvalidDataException("JSON 内容为空或不是有效配置。");
            Normalize(parsed);
            WriteAtomic(path, JsonPretty.Format(_serializer.Serialize(parsed)), true);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }

        public static void Export(AppSettings settings, string path)
        {
            string json = JsonPretty.Format(_serializer.Serialize(settings));
            WriteAtomic(path, json, false);
        }

        public static AppSettings Import(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            AppSettings settings = _serializer.Deserialize<AppSettings>(json);
            if (settings == null) throw new InvalidDataException("不是有效的配置文件。");
            string capError = MacroLibrary.ValidateImportLimits(null, settings.Macros);
            if (capError != null) throw new InvalidDataException(capError);
            Normalize(settings);
            return settings;
        }

        public static string ValidateJson(string json)
        {
            try
            {
                AppSettings settings = _serializer.Deserialize<AppSettings>(json);
                if (settings == null) return "配置内容为空。";
                Normalize(settings);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        /// <summary>
        /// v2: "打开说明文档" (`system.help`) became "打开主界面" (`system.show`), and
        /// the default Caps+F1 follows it. Only the untouched default binding is
        /// rewritten, so a shortcut the user changed keeps whatever it has.
        /// </summary>
        private static void MigrateToVersion2(AppSettings settings)
        {
            if (settings.Mappings == null) return;
            for (int i = 0; i < settings.Mappings.Count; i++)
            {
                KeyMapping mapping = settings.Mappings[i];
                if (mapping == null) continue;
                if (!mapping.Caps || mapping.Ctrl || mapping.Alt || mapping.Shift || mapping.Win) continue;
                if (mapping.Key != (int)Keys.F1) continue;
                if (!string.Equals(mapping.Action, "system.help", StringComparison.Ordinal)) continue;
                mapping.Action = "system.show";
            }
        }

        public static void Normalize(AppSettings settings)
        {
            if (settings.ConfigVersion < 2) MigrateToVersion2(settings);
            settings.ConfigVersion = 9;
            // One-time migration from the old bool: legacy files have no ThemeId
            // and keep their approved dark/light choice. New writes always carry
            // the named theme, and DarkMode remains a derived compatibility mirror.
            settings.ThemeId = Theme.NormalizeId(settings.ThemeId, settings.DarkMode);
            settings.DarkMode = Theme.IsDarkId(settings.ThemeId);
            settings.UpdateFrequency = CapsLockLite.UpdateFrequency.Normalize(settings.UpdateFrequency);
            if (settings.LastUpdateCheckUnix < 0) settings.LastUpdateCheckUnix = 0;
            if (settings.TapAction == null) settings.TapAction = "caps";
            if (settings.TapAction != "caps" && settings.TapAction != "esc"
                && settings.TapAction != "none" && settings.TapAction != "ime")
                settings.TapAction = "caps";
            if (settings.InputBackend == null) settings.InputBackend = InputPipeline.BackendAuto;
            if (settings.InputBackend != InputPipeline.BackendAuto
                && settings.InputBackend != InputPipeline.BackendSystem
                && settings.InputBackend != InputPipeline.BackendDriver)
                settings.InputBackend = InputPipeline.BackendAuto;
            if (settings.LongPressMs < 50) settings.LongPressMs = 50;
            if (settings.LongPressMs > 2000) settings.LongPressMs = 2000;
            if (settings.WheelStep < 40) settings.WheelStep = 40;
            if (settings.WheelStep > 1200) settings.WheelStep = 1200;
            if (settings.Mappings == null) settings.Mappings = new List<KeyMapping>();
            if (settings.PluginOrder == null) settings.PluginOrder = new List<string>();
            // The order list is a hint, not data: drop blanks and duplicates so a
            // hand-edited file cannot make the plugin page loop or mis-sort.
            List<string> order = new List<string>();
            HashSet<string> orderSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in settings.PluginOrder)
            {
                if (string.IsNullOrEmpty(name)) continue;
                if (orderSeen.Add(name)) order.Add(name);
            }
            settings.PluginOrder = order;
            // A remembered window size outside any plausible desktop is treated as
            // "not set" so a config copied from a bigger machine cannot open the
            // window somewhere unreachable.
            if (settings.WindowWidth < 600 || settings.WindowWidth > 8000) settings.WindowWidth = 0;
            if (settings.WindowHeight < 400 || settings.WindowHeight > 8000) settings.WindowHeight = 0;
            if (settings.MarketWindowWidth < 480 || settings.MarketWindowWidth > 8000) settings.MarketWindowWidth = 0;
            if (settings.MarketWindowHeight < 320 || settings.MarketWindowHeight > 8000) settings.MarketWindowHeight = 0;
            if (settings.PluginSettingsWindowWidth < 480 || settings.PluginSettingsWindowWidth > 8000) settings.PluginSettingsWindowWidth = 0;
            if (settings.PluginSettingsWindowHeight < 320 || settings.PluginSettingsWindowHeight > 8000) settings.PluginSettingsWindowHeight = 0;

            settings.Mappings = NormalizeMappings(settings.Mappings);

            // v5: only the Caps layer exists. A mapping saved as a system-wide
            // hotkey would silently stop firing once registration is gone, so fold
            // it into the Caps layer instead of losing the shortcut.
            foreach (KeyMapping m in settings.Mappings)
            {
                if (m != null && !m.Caps) m.Caps = true;
            }
            // Stars live on the shortcut records themselves; drop any that a hand-edited
            // file attached to a modifier, missing main key or actionless row.
            FavoriteKeys.Normalize(settings.Mappings);

            NormalizePresets(settings);
            NormalizeMacros(settings);
        }

        /// <summary>
        /// Repairs one shortcut list. Shared by the global list and by every
        /// preset: ids, retired action ids, parameters, notes and the Caps-layer
        /// invariant are the same rules wherever a list comes from.
        /// </summary>
        public static List<KeyMapping> NormalizeMappings(List<KeyMapping> source)
        {
            List<KeyMapping> result = new List<KeyMapping>();
            if (source == null) return result;

            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < source.Count; i++)
            {
                KeyMapping m = source[i];
                if (m == null) continue;
                if (string.IsNullOrEmpty(m.Id) || ids.Contains(m.Id))
                    m.Id = Guid.NewGuid().ToString("N");
                ids.Add(m.Id);
                // A mapping without a main key can never fire, but dropping it here
                // used to delete hand-edited entries without a word. Keep it; the
                // editor is the place that refuses to save one without a key.
                // 1.14.1: single-key native actions were folded into input.keys.
                ActionCatalog.MigrateKeySendAction(m);
                ActionDef def = ActionCatalog.Get(m.Action);
                if (!string.Equals(def.Id, m.Action, StringComparison.Ordinal))
                {
                    m.Action = ActionCatalog.None;
                    def = ActionCatalog.Get(m.Action);
                }
                // A shortcut pointing at a plugin that is not installed keeps its
                // id, parameter and trigger mode. Normalising only live actions
                // means a temporarily missing plugin is not silent data loss.
                if (!def.Missing)
                {
                    m.Param = ActionCatalog.NormalizeParam(m.Action, m.Param);
                    // A wheel notch has no key-up, so a hand-edited "hold" on a
                    // wheel trigger can never repeat; the editor already locks
                    // this, normalize external files the same way.
                    if (!ActionCatalog.IsRepeatable(m.Action) || MouseKeys.IsWheel((Keys)m.Key))
                        m.TriggerMode = "once";
                    else if (m.TriggerMode != "hold" && m.TriggerMode != "once")
                        m.TriggerMode = ActionCatalog.IsMacroActionId(m.Action) ? "once" : "hold";
                }
                m.Note = m.Note == null ? "" : m.Note.Trim();
                if (m.Note.Length > 40) m.Note = m.Note.Substring(0, 40);
                // Only actions whose display text would otherwise be a raw key
                // combination (or mouse coordinates) keep a note; everything else
                // shows its own action name.
                if (!ActionCatalog.SupportsNote(m.Action)) m.Note = "";
                result.Add(m);
            }
            return result;
        }

        /// <summary>
        /// Presets are user data like macros: repair shapes here once instead of
        /// in every reader. A preset may bind several programs, but one program
        /// can only own one preset: a later duplicate binding is detached (the
        /// preset's remaining bindings and shortcuts stay) rather than dropped.
        /// </summary>
        private static void NormalizePresets(AppSettings settings)
        {
            settings.Presets = NormalizePresetList(settings.Presets);
        }

        /// <summary>Repairs a preset list: ids, names, bound programs and shortcut lists.</summary>
        public static List<ShortcutPreset> NormalizePresetList(List<ShortcutPreset> source)
        {
            List<ShortcutPreset> result = new List<ShortcutPreset>();
            if (source == null) return result;

            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Programs already claimed by an earlier preset. A preset may list many
            // distinct programs; each individual program maps to only one preset.
            HashSet<string> processes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < source.Count && result.Count < 50; i++)
            {
                ShortcutPreset preset = source[i];
                if (preset == null) continue;
                if (string.IsNullOrEmpty(preset.Id) || ids.Contains(preset.Id))
                    preset.Id = Guid.NewGuid().ToString("N");
                ids.Add(preset.Id);

                preset.Name = preset.Name == null ? "" : preset.Name.Trim();
                if (preset.Name.Length > 60) preset.Name = preset.Name.Substring(0, 60);

                // Processes is authoritative. Old configs only contain Process, so seed
                // the list from that mirror when no new-format bindings are present.
                List<string> candidates = new List<string>();
                HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (preset.Processes != null)
                {
                    for (int p = 0; p < preset.Processes.Count; p++)
                    {
                        string name = NormalizeProcessName(preset.Processes[p]);
                        if (name.Length > 0 && own.Add(name)) candidates.Add(name);
                    }
                }
                if (candidates.Count == 0)
                {
                    string legacy = NormalizeProcessName(preset.Process);
                    if (legacy.Length > 0 && own.Add(legacy)) candidates.Add(legacy);
                }
                List<string> kept = new List<string>();
                for (int p = 0; p < candidates.Count; p++)
                {
                    // A hand-edited file can bind one program to two presets. Keep
                    // the first preset's claim and drop only the conflicting program
                    // from the later preset; its other bindings and shortcuts remain.
                    if (processes.Add(candidates[p])) kept.Add(candidates[p]);
                }
                preset.Processes = kept;
                preset.Process = kept.Count > 0 ? kept[0] : "";
                if (preset.Name.Length == 0)
                    preset.Name = preset.Process.Length > 0 ? preset.Process : "未命名预设";

                preset.Mappings = NormalizeMappings(preset.Mappings);
                FavoriteKeys.Normalize(preset.Mappings);
                result.Add(preset);
            }
            return result;
        }

        /// <summary>
        /// Reduces a path or a file name to the bare executable name used for
        /// matching, so "C:\...\Code.exe" and "code" are the same preset target.
        /// </summary>
        public static string NormalizeProcessName(string value)
        {
            string name = value == null ? "" : value.Trim().Trim('"');
            if (name.Length == 0) return "";
            try
            {
                name = System.IO.Path.GetFileName(name);
            }
            catch { }
            if (name == null) return "";
            name = name.Trim().Trim('"');
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            return name.Trim();
        }

        /// <summary>
        /// Macro data comes from two places this app does not fully control: the
        /// config file (hand edit, older version) and imported .clmacro files.
        /// Everything downstream assumes unique ids, clamped numbers and a step
        /// list that is never null, so repair it here once instead of in every
        /// caller.
        /// </summary>
        private static void NormalizeMacros(AppSettings settings)
        {
            settings.Macros = NormalizeMacroList(settings.Macros);
        }

        /// <summary>Repairs a macro list: nulls, duplicate ids, ranges, name lengths.</summary>
        public static List<Macro> NormalizeMacroList(List<Macro> source)
        {
            List<Macro> result = new List<Macro>();
            if (source == null) return result;

            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < source.Count && result.Count < MacroLibrary.MaxMacros; i++)
            {
                Macro macro = source[i];
                if (macro == null) continue;
                if (string.IsNullOrEmpty(macro.Id) || ids.Contains(macro.Id))
                    macro.Id = Guid.NewGuid().ToString("N");
                ids.Add(macro.Id);
                macro.Name = macro.Name == null ? "" : macro.Name.Trim();
                if (macro.Name.Length == 0) macro.Name = "未命名宏";
                if (macro.Name.Length > 60) macro.Name = macro.Name.Substring(0, 60);
                if (macro.Note == null) macro.Note = "";
                if (macro.Steps == null) macro.Steps = new List<MacroStep>();
                if (macro.PressSteps == null) macro.PressSteps = new List<MacroStep>();
                if (macro.HoldSteps == null) macro.HoldSteps = new List<MacroStep>();
                if (macro.ReleaseSteps == null) macro.ReleaseSteps = new List<MacroStep>();

                // Missing Kind is the original flat macro. Unknown spellings are
                // kept so import validation can explain why they are unsupported.
                if (string.IsNullOrEmpty(macro.Kind)
                    || string.Equals(macro.Kind, MacroKinds.Standard, StringComparison.OrdinalIgnoreCase))
                    macro.Kind = MacroKinds.Standard;
                else if (string.Equals(macro.Kind, MacroKinds.HighOrder, StringComparison.OrdinalIgnoreCase))
                    macro.Kind = MacroKinds.HighOrder;

                int budget = MacroLibrary.MaxMacroSteps;
                if (macro.IsHighOrder)
                {
                    // Normalize a malformed Kind=highOrder file that still carries
                    // a flat list by treating that list as its press phase.
                    if (macro.Steps.Count > 0)
                    {
                        macro.PressSteps.AddRange(macro.Steps);
                        macro.Steps.Clear();
                    }
                    macro.PressSteps = NormalizeMacroSteps(macro.PressSteps, ref budget);
                    macro.HoldSteps = NormalizeMacroSteps(macro.HoldSteps, ref budget);
                    macro.ReleaseSteps = NormalizeMacroSteps(macro.ReleaseSteps, ref budget);
                }
                else
                {
                    macro.Steps = NormalizeMacroSteps(macro.Steps, ref budget);
                    // Only the active representation is meaningful for each kind.
                    macro.PressSteps = new List<MacroStep>();
                    macro.HoldSteps = new List<MacroStep>();
                    macro.ReleaseSteps = new List<MacroStep>();
                }
                result.Add(macro);
            }
            return result;
        }

        private static List<MacroStep> NormalizeMacroSteps(List<MacroStep> source, ref int budget)
        {
            List<MacroStep> steps = new List<MacroStep>();
            for (int s = 0; s < source.Count && budget > 0; s++)
            {
                MacroStep step = source[s];
                if (step == null) continue;
                if (string.IsNullOrEmpty(step.Action)) step.Action = ActionCatalog.None;
                // Macro files are portable, so they can arrive with retired ids.
                ActionCatalog.MigrateKeySendStep(step);
                if (step.Param == null) step.Param = "";
                step.Note = step.Note == null ? "" : step.Note.Trim();
                if (step.Note.Length > 60) step.Note = step.Note.Substring(0, 60);
                if (step.DelayMs < 0) step.DelayMs = 0;
                if (step.DelayMs > 60000) step.DelayMs = 60000;
                if (step.Count < 1) step.Count = 1;
                if (step.Count > 999) step.Count = 999;
                if (step.HoldMs < -1) step.HoldMs = -1;
                if (step.HoldMs > MacroStep.MaxHoldMs) step.HoldMs = MacroStep.MaxHoldMs;
                steps.Add(step);
                budget--;
            }
            return steps;
        }

        /// <summary>
        /// A macro writes one line per step and one per click, so the log grows with
        /// normal use. Cap it: when the file passes <see cref="MaxLogBytes"/> it is
        /// moved aside to error.1.log (the previous one is replaced) and a fresh file
        /// starts. One rotation is enough to keep the current run and the one before.
        /// </summary>
        private const long MaxLogBytes = 1024 * 1024;

        /// <summary>
        /// Lines waiting to be written. A whole macro is a handful of lines, so this
        /// is only ever large when something is spamming (a failing hook, say).
        /// </summary>
        private const int MaxQueuedLines = 4000;

        private static readonly object _logGate = new object();
        private static readonly Queue<string> _logQueue = new Queue<string>();
        private static Thread _logThread;
        private static int _logDropped;
        private static bool _logWriting;

        /// <summary>
        /// Queues a log line. This must stay cheap: it is called from the input and hook
        /// threads, i.e. inside a macro's timing. Writing used to happen right here, and
        /// a log that had grown to ~2 MB (antivirus re-scanning it on every append) added
        /// enough delay between the modifier press and the click to make Ctrl+click land
        /// as a plain click. The line is stamped now; the disk sees it later.
        /// </summary>
        public static void Log(string message)
        {
            try
            {
                string safe = (message ?? "").Replace("\r\n", " / ").Replace('\r', ' ').Replace('\n', ' ').Replace('\0', ' ');
                if (safe.Length > 2048) safe = safe.Substring(0, 2048) + "…";
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + safe + Environment.NewLine;
                lock (_logGate)
                {
                    if (_logQueue.Count >= MaxQueuedLines)
                    {
                        _logDropped++;
                        return;
                    }
                    _logQueue.Enqueue(line);
                    Monitor.Pulse(_logGate);
                    if (_logThread != null) return;
                    _logThread = new Thread(LogWriterLoop);
                    _logThread.IsBackground = true;
                    _logThread.Name = "CapsLockLite.Log";
                    _logThread.Start();
                }
            }
            catch { }
        }

        /// <summary>Writes what is queued, then returns. Used when the app is closing.</summary>
        public static void FlushLog(int timeoutMs)
        {
            long limit = Native.NowMs() + (timeoutMs < 1 ? 1 : timeoutMs);
            try
            {
                while (Native.NowMs() < limit)
                {
                    lock (_logGate)
                    {
                        if (_logQueue.Count == 0 && !_logWriting) return;
                    }
                    Thread.Sleep(5);
                }
            }
            catch { }
        }

        private static void LogWriterLoop()
        {
            StringBuilder batch = new StringBuilder();
            string lastFailedPayload = null;
            while (true)
            {
                bool ok = true;
                try
                {
                    lock (_logGate)
                    {
                        while (_logQueue.Count == 0) Monitor.Wait(_logGate, 5000);
                        while (_logQueue.Count > 0) batch.Append(_logQueue.Dequeue());
                        if (_logDropped > 0)
                        {
                            batch.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
                                .Append("  （日志过多，丢弃 ").Append(_logDropped).Append(" 行）")
                                .Append(Environment.NewLine);
                            _logDropped = 0;
                        }
                        _logWriting = true;
                    }
                    if (batch.Length == 0)
                    {
                        lock (_logGate) _logWriting = false;
                        continue;
                    }
                    string payload = batch.ToString();
                    batch.Length = 0;
                    ok = WriteBatch(payload);
                    lock (_logGate)
                    {
                        _logWriting = false;
                        if (ok)
                        {
                            lastFailedPayload = null;
                        }
                        else if (!ReferenceEquals(lastFailedPayload, payload))
                        {
                            // Requeue a failed batch at most once; drop the oldest
                            // lines on overflow so a full disk never grows RAM forever.
                            string[] lines = payload.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                            for (int i = 0; i < lines.Length; i++)
                            {
                                if (_logQueue.Count >= MaxQueuedLines)
                                {
                                    _logQueue.Dequeue();
                                    _logDropped++;
                                }
                                _logQueue.Enqueue(lines[i] + Environment.NewLine);
                            }
                            lastFailedPayload = payload;
                            Monitor.Pulse(_logGate);
                        }
                        else
                        {
                            int lost = 0;
                            for (int i = 0; i < payload.Length; i++) if (payload[i] == '\n') lost++;
                            _logDropped += Math.Max(1, lost);
                            lastFailedPayload = null;
                        }
                    }
                }
                catch
                {
                    lock (_logGate) _logWriting = false;
                }
                if (!ok) Thread.Sleep(500);
            }
        }

        private static bool WriteBatch(string text)
        {
            try
            {
                Directory.CreateDirectory(ConfigDirectory);
                RotateLogIfNeeded();
                File.AppendAllText(LogPath, text, Encoding.UTF8);
                return true;
            }
            catch { return false; }
        }

        private static void RotateLogIfNeeded()
        {
            try
            {
                FileInfo file = new FileInfo(LogPath);
                if (!file.Exists || file.Length < MaxLogBytes) return;
                string backup = LogPath + ".1";
                if (File.Exists(backup)) File.Delete(backup);
                File.Move(LogPath, backup);
            }
            catch { }
        }

        private static void TryBackupBrokenConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;
                string backup = ConfigPath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(ConfigPath, backup, true);
            }
            catch { }
        }

        public static string EnsureDirectory()
        {
            Directory.CreateDirectory(ConfigDirectory);
            return ConfigDirectory;
        }
    }
}
