using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CapsLockLite
{
    /// <summary>
    /// Per-plugin key/value storage backing <see cref="IPluginSettingsContext"/>.
    /// One JSON file per plugin, next to its source
    /// ("plugins\&lt;id&gt;\settings.json"), so a broken file only loses that
    /// plugin's settings and a backup of the folder keeps them together.
    /// </summary>
    internal sealed class PluginSettingsStore
    {
        private const long MaxValueChars = 4 * 1024 * 1024;
        private static readonly JavaScriptSerializer Serializer = CreateSerializer();

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = ConfigStore.MaxJsonLength;
            return s;
        }

        private readonly string _pluginId;
        private readonly string _path;
        private readonly object _gate = new object();
        private Dictionary<string, string> _values;
        private Dictionary<string, string> _lastGood;
        private bool _dirty;
        private bool _loadFailed;

        public PluginSettingsStore(string pluginId)
        {
            _pluginId = pluginId == null ? "" : pluginId;
            _path = Path.Combine(PluginRuntime.DataDirectoryOf(_pluginId), "settings.json");
        }

        public string FilePath { get { return _path; } }

        /// <summary>True when a value changed since the last save.</summary>
        public bool HasChanges { get { lock (_gate) { return _dirty; } } }

        public string Get(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key)) return fallback == null ? "" : fallback;
            lock (_gate)
            {
                EnsureLoaded();
                string value;
                if (_values.TryGetValue(key, out value)) return value;
                return fallback == null ? "" : fallback;
            }
        }

        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (_gate)
            {
                EnsureLoaded();
                value = value == null ? "" : value;
                // Never silently shorten a plugin's data. Oversize values fail in Save,
                // which reports an explicit error to the caller and keeps the draft.
                _values[key] = value;
                _dirty = true;
            }
        }

        /// <summary>Discards in-memory changes and restores the last known good snapshot.</summary>
        public void RollbackUnsaved()
        {
            lock (_gate)
            {
                if (_lastGood != null)
                    _values = new Dictionary<string, string>(_lastGood, StringComparer.Ordinal);
                else if (!_loadFailed)
                    _values = new Dictionary<string, string>(StringComparer.Ordinal);
                _dirty = false;
            }
        }

        public bool Save(out string error)
        {
            error = null;
            lock (_gate)
            {
                EnsureLoaded();
                if (_loadFailed)
                {
                    error = "插件设置文件读取失败，为保护原有配置已拒绝覆盖。";
                    return false;
                }
                try
                {
                    string directory = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                        ConfigStore.EnsurePrivateDirectoryAcl(directory);
                    }
                    string json = JsonPretty.Format(Serializer.Serialize(_values));
                    ConfigStore.WriteAtomic(_path, json, true);
                    _lastGood = new Dictionary<string, string>(_values, StringComparer.Ordinal);
                    _dirty = false;
                    return true;
                }
                catch (Exception ex)
                {
                    // Keep the edited values and dirty flag so the user/plugin can retry.
                    // Callers that need a transactional edit call RollbackUnsaved explicitly.
                    error = ex.Message;
                    return false;
                }
            }
        }

        private void EnsureLoaded()
        {
            if (_values != null) return;
            Dictionary<string, string> next = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                if (!File.Exists(_path))
                {
                    _values = next;
                    _lastGood = new Dictionary<string, string>(next, StringComparer.Ordinal);
                    return;
                }
                string json = File.ReadAllText(_path, Encoding.UTF8);
                if (json.Trim().Length == 0)
                    throw new InvalidDataException("插件设置文件为空。");
                Dictionary<string, string> loaded = Serializer.Deserialize<Dictionary<string, string>>(json);
                if (loaded == null) throw new InvalidDataException("插件设置内容不是有效的键值字典。");
                foreach (KeyValuePair<string, string> pair in loaded)
                    next[pair.Key] = pair.Value == null ? "" : pair.Value;

                _values = next;
                _lastGood = new Dictionary<string, string>(next, StringComparer.Ordinal);
            }
            catch (Exception ex)
            {
                _loadFailed = true;
                _values = _lastGood != null
                    ? new Dictionary<string, string>(_lastGood, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal);
                ConfigStore.Log("读取插件设置失败（拒绝覆盖原文件）：" + _path + " - " + ex.Message);
            }
        }
    }

    /// <summary>Host implementation of the settings-page context handed to plugins.</summary>
    internal sealed class PluginSettingsContext : IPluginSettingsContext, IPluginThemedSettingsContext
    {
        private readonly string _pluginId;
        private readonly PluginSettingsStore _store;
        private readonly ISynchronizeInvoke _synchronizer;
        private readonly Action<string> _report;
        private readonly Action<string> _error;

        public PluginSettingsContext(string pluginId, PluginSettingsStore store,
            ISynchronizeInvoke synchronizer, Action<string> report, Action<string> error)
        {
            _pluginId = pluginId == null ? "" : pluginId;
            _store = store;
            _synchronizer = synchronizer;
            _report = report;
            _error = error;
        }

        internal void Rollback() { _store.RollbackUnsaved(); }

        public string StorePath { get { return _store.FilePath; } }

        /// <summary>True when a value changed since the last save.</summary>
        public bool HasChanges { get { return _store.HasChanges; } }

        public string Get(string key, string defaultValue)
        {
            return _store.Get(key, defaultValue);
        }

        public void Set(string key, string value)
        {
            _store.Set(key, value);
        }

        public bool Save()
        {
            string error;
            if (_store.Save(out error)) return true;
            Error("保存插件设置失败：" + error);
            return false;
        }

        public void Report(string message)
        {
            Post(_report, message);
        }

        public void Error(string message)
        {
            Post(_error, string.IsNullOrEmpty(message) ? "插件设置出错。" : message);
        }

        public void Log(string message)
        {
            ConfigStore.Log("插件设置[" + _pluginId + "] " + message);
        }

        public bool DarkMode { get { return Theme.IsDark; } }

        public Color AccentColor { get { return Theme.Accent; } }

        /// <summary>Semantic palette snapshot for new/theme-aware plugin views.</summary>
        public PluginThemePalette Palette { get { return PluginThemePalette.Capture(); } }

        public int Dpi { get { return Theme.Dpi; } }

        private void Post(Action<string> target, string message)
        {
            if (target == null || string.IsNullOrEmpty(message)) return;
            if (_synchronizer != null && _synchronizer.InvokeRequired)
            {
                try { _synchronizer.BeginInvoke(target, new object[] { message }); }
                catch { }
                return;
            }
            target(message);
        }
    }
}