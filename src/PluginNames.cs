using System;
using System.Collections.Generic;
using System.Text;

namespace CapsLockLite
{
    /// <summary>
    /// Shared display-name comparison rules. Plugin ids identify plugins; names are
    /// presentation text. Market names must be unique after Unicode compatibility
    /// normalization, whitespace folding and case folding; locally installed plugins
    /// may share a name and are only flagged for disambiguation.
    /// </summary>
    internal static class PluginNameRules
    {
        public static string NormalizeKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string normalized = name.Normalize(NormalizationForm.FormKC);
            StringBuilder builder = new StringBuilder(normalized.Length);
            bool started = false;
            bool pendingSpace = false;
            for (int i = 0; i < normalized.Length; i++)
            {
                char ch = normalized[i];
                if (char.IsWhiteSpace(ch))
                {
                    if (started) pendingSpace = true;
                    continue;
                }
                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }
                builder.Append(ch);
                started = true;
            }
            return builder.ToString().ToUpperInvariant();
        }

        public static bool SameName(string left, string right)
        {
            return string.Equals(NormalizeKey(left), NormalizeKey(right), StringComparison.Ordinal);
        }

        public static List<PluginStatus> FindSameNamePlugins(IList<PluginStatus> plugins, PluginStatus target)
        {
            List<PluginStatus> matches = new List<PluginStatus>();
            if (plugins == null || target == null || !target.IsLoaded) return matches;
            string key = NormalizeKey(target.Name);
            if (key.Length == 0) return matches;
            for (int i = 0; i < plugins.Count; i++)
            {
                PluginStatus other = plugins[i];
                if (other == null || !other.IsLoaded) continue;
                if (string.Equals(other.Id, target.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(NormalizeKey(other.Name), key, StringComparison.Ordinal)) matches.Add(other);
            }
            return matches;
        }
    }
}
