using System;
using System.Collections.Generic;

namespace CapsLockLite
{
    /// <summary>Pure rules for favourite propagation. A sync group is recomputed from
    /// the canonical trigger and Favorite=true across global + every preset, including
    /// unbound ones. Record identity is never the grouping key.</summary>
    internal static class FavoriteLinks
    {
        public static bool SameTrigger(KeyMapping a, KeyMapping b)
        {
            if (a == null || b == null) return false;
            int ka = FavoriteKeys.CanonicalKey(a.Key), kb = FavoriteKeys.CanonicalKey(b.Key);
            if (ka == 0 || kb == 0 || ka != kb) return false;
            return a.Caps == b.Caps && a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Win == b.Win;
        }
        public static bool IsMember(KeyMapping m) { return m != null && m.Favorite && FavoriteKeys.CanonicalKey(m.Key) != 0; }
        public static bool TriggerEquals(KeyMapping a, KeyMapping b)
        {
            return a != null && b != null && a.Caps == b.Caps && a.Ctrl == b.Ctrl && a.Alt == b.Alt && a.Shift == b.Shift && a.Win == b.Win && a.Key == b.Key;
        }
        public static bool IsTriggerChange(KeyMapping original, KeyMapping candidate) { return !TriggerEquals(original, candidate); }

        /// <summary>Other lists' favourites in the group; duplicates in the same list
        /// are intentionally local. Returned in global-then-presets source order.</summary>
        public static List<KeyMapping> Targets(AppSettings settings, List<KeyMapping> sourceList, KeyMapping source)
        {
            List<KeyMapping> targets = new List<KeyMapping>();
            if (settings == null || sourceList == null || !IsMember(source)) return targets;
            foreach (List<KeyMapping> list in ShortcutSets.All(settings))
            {
                if (ReferenceEquals(list, sourceList)) continue;
                foreach (KeyMapping m in list) { if (IsMember(m) && SameTrigger(source, m)) targets.Add(m); }
            }
            return targets;
        }
        public static string ListName(AppSettings settings, List<KeyMapping> list)
        {
            if (settings == null || ReferenceEquals(list, settings.Mappings)) return "全局快捷键";
            if (settings.Presets != null) foreach (ShortcutPreset p in settings.Presets)
            {
                if (p == null || p.Mappings == null || !ReferenceEquals(p.Mappings, list)) continue;
                if (!string.IsNullOrWhiteSpace(p.Name)) return p.Name.Trim();
                if (!string.IsNullOrWhiteSpace(p.Process)) return p.Process.Trim();
                return "未命名预设";
            }
            return "预设";
        }
        public static List<string> PresetNames(AppSettings settings, List<KeyMapping> sourceList, IList<KeyMapping> targets)
        {
            List<string> names = new List<string>(); if (settings == null || targets == null) return names;
            foreach (List<KeyMapping> list in ShortcutSets.All(settings))
            {
                if (ReferenceEquals(list, sourceList)) continue;
                foreach (KeyMapping m in list) if (ContainsRef(targets, m) && IsMember(m))
                { string n = ListName(settings, list); if (!names.Contains(n)) names.Add(n); break; }
            }
            return names;
        }
        public static bool ContainsRef(IList<KeyMapping> items, KeyMapping wanted)
        {
            if (items == null) return false; foreach (KeyMapping m in items) if (ReferenceEquals(m, wanted)) return true; return false;
        }
        /// <summary>Payload fields may propagate; identity, star and trigger never do.</summary>
        public static void CopyPayload(KeyMapping from, KeyMapping to)
        {
            if (from == null || to == null) return;
            to.Action = from.Action; to.Param = from.Param; to.Note = from.Note; to.TriggerMode = from.TriggerMode; to.Enabled = from.Enabled;
        }
        /// <summary>First conflict after applying desired enabled states. Only newly
        /// enabled records can introduce a conflict. Every affected list is checked
        /// against all its other enabled records, including ordinary shortcuts and
        /// different Ids, before the caller mutates anything.</summary>
        public static KeyMapping FindEnableConflict(AppSettings settings, IDictionary<KeyMapping, bool> desired)
        {
            if (settings == null || desired == null) return null;
            List<KeyMapping> newlyEnabled = new List<KeyMapping>();
            foreach (KeyValuePair<KeyMapping, bool> pair in desired)
                if (pair.Value && !pair.Key.Enabled) newlyEnabled.Add(pair.Key);
            if (newlyEnabled.Count == 0) return null;
            foreach (List<KeyMapping> list in ShortcutSets.All(settings))
            {
                for (int i = 0; i < list.Count; i++)
                {
                    KeyMapping a = list[i]; if (a == null || a.Key == 0) continue;
                    bool enabledA; if (!desired.TryGetValue(a, out enabledA)) enabledA = a.Enabled;
                    if (!enabledA) continue;
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        KeyMapping b = list[j]; if (b == null || b.Key == 0) continue;
                        bool enabledB; if (!desired.TryGetValue(b, out enabledB)) enabledB = b.Enabled;
                        if (!enabledB || !SameTrigger(a, b)) continue;
                        if (ContainsRef(newlyEnabled, a)) return a;
                        if (ContainsRef(newlyEnabled, b)) return b;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Deleting a preset is local by design. Its favourite rows disappear with
        /// that preset; favourite rows in the global list or other presets are
        /// neither deleted nor rewritten. This is deliberately unlike deleting a
        /// single favourite row through ExecuteDeletion, which propagates.
        /// </summary>
        public static bool RemovePresetLocally(AppSettings settings, ShortcutPreset preset)
        {
            if (settings == null || settings.Presets == null || preset == null) return false;
            for (int i = 0; i < settings.Presets.Count; i++)
            {
                if (!ReferenceEquals(settings.Presets[i], preset)) continue;
                settings.Presets.RemoveAt(i);
                return true;
            }
            return false;
        }

        public static string NamesSuffix(IList<string> names)
        {
            if (names == null || names.Count == 0) return "";
            return "：" + string.Join("、", new List<string>(names).ToArray());
        }
    }
}