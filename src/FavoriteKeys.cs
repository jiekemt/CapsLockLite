using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Rules for favourite shortcuts. A favourite is one shortcut record (main key
    /// plus its exact modifier chord), not a physical key: KeyMapping.Favorite is
    /// persisted with that record, so other chords on the same key stay independent.
    /// </summary>
    internal static class FavoriteKeys
    {
        private static readonly Dictionary<int, int> Canonical = BuildCanonicalMap();

        private static Dictionary<int, int> BuildCanonicalMap()
        {
            Dictionary<int, int> map = new Dictionary<int, int>();
            foreach (KeyCap cap in KeyboardLayout.Create())
            {
                if (cap.Modifier != KeyModifier.None) continue;
                int code = (int)(cap.Code & Keys.KeyCode);
                if (code == 0) continue;
                map[code] = code;
                if (cap.AliasCode != Keys.None)
                {
                    int alias = (int)(cap.AliasCode & Keys.KeyCode);
                    if (alias != 0) map[alias] = code;
                }
            }
            foreach (Keys key in MouseKeys.All)
            {
                int code = (int)key;
                if (code != 0) map[code] = code;
            }
            return map;
        }

        /// <summary>Maps a raw key value to its canonical main keycap; 0 for modifiers and unknown keys.</summary>
        public static int CanonicalKey(int raw)
        {
            int masked = raw & (int)Keys.KeyCode;
            int canonical;
            return Canonical.TryGetValue(masked, out canonical) ? canonical : 0;
        }

        public static int CanonicalKey(Keys key)
        {
            return CanonicalKey((int)key);
        }

        public static bool MatchesMainKey(KeyMapping mapping, int rawKey)
        {
            if (mapping == null) return false;
            int mappingKey = CanonicalKey(mapping.Key);
            int targetKey = CanonicalKey(rawKey);
            return mappingKey != 0 && mappingKey == targetKey;
        }

        /// <summary>
        /// A record can be pinned only when it names a real main key and carries an
        /// executable action. Disabled rows and actions from a temporarily unloaded
        /// plugin still count; an empty action or the intercept-only "none" does not.
        /// </summary>
        public static bool IsActionable(KeyMapping mapping)
        {
            if (mapping == null) return false;
            if (CanonicalKey(mapping.Key) == 0) return false;
            string action = mapping.Action;
            if (string.IsNullOrEmpty(action)) return false;
            if (string.Equals(action, ActionCatalog.None, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>
        /// Eligible favourite records for the chord currently marked on a main key.
        /// The modifier selection is an exact chord, not a prefix; with no modifier
        /// selected the board is a neutral overview and nothing is eligible.
        /// </summary>
        public static List<KeyMapping> EligibleOnChord(IList<KeyMapping> mappings, Keys rawKey,
            bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            List<KeyMapping> eligible = new List<KeyMapping>();
            if (mappings == null || CanonicalKey(rawKey) == 0) return eligible;
            if (!KeyboardFilter.HasSelection(caps, ctrl, alt, shift, win)) return eligible;
            foreach (KeyMapping mapping in mappings)
            {
                if (!IsActionable(mapping)) continue;
                if (!MatchesMainKey(mapping, (int)rawKey)) continue;
                if (!KeyboardFilter.Exact(mapping, caps, ctrl, alt, shift, win)) continue;
                eligible.Add(mapping);
            }
            return eligible;
        }

        public static bool HasFavoriteOnChord(IList<KeyMapping> mappings, Keys rawKey,
            bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            List<KeyMapping> eligible = EligibleOnChord(mappings, rawKey, caps, ctrl, alt, shift, win);
            foreach (KeyMapping mapping in eligible) if (mapping.Favorite) return true;
            return false;
        }

        /// <summary>
        /// Toggles the favourite flag on the exact chord shown by this key. Duplicate
        /// records sharing that chord are pinned or unpinned together; no other chord
        /// on the same physical key is touched. Returns false when the marked chord
        /// has no actionable shortcut.
        /// </summary>
        public static bool ToggleChord(IList<KeyMapping> mappings, Keys rawKey,
            bool caps, bool ctrl, bool alt, bool shift, bool win, out bool nowFavorite)
        {
            nowFavorite = false;
            List<KeyMapping> eligible = EligibleOnChord(mappings, rawKey, caps, ctrl, alt, shift, win);
            if (eligible.Count == 0) return false;
            bool any = false;
            foreach (KeyMapping mapping in eligible) if (mapping.Favorite) { any = true; break; }
            nowFavorite = !any;
            foreach (KeyMapping mapping in eligible) mapping.Favorite = nowFavorite;
            return true;
        }

        public static bool IsProtected(KeyMapping mapping)
        {
            return mapping != null && mapping.Favorite;
        }

        public static bool AnyProtected(IEnumerable<KeyMapping> mappings)
        {
            if (mappings == null) return false;
            foreach (KeyMapping mapping in mappings) if (IsProtected(mapping)) return true;
            return false;
        }

        public static int CountProtected(IEnumerable<KeyMapping> mappings)
        {
            int count = 0;
            if (mappings == null) return count;
            foreach (KeyMapping mapping in mappings) if (IsProtected(mapping)) count++;
            return count;
        }

        /// <summary>
        /// Removes stars from records that cannot own one after config loading or a
        /// hand edit: unknown main keys, modifier keys and actionless rows. Returns
        /// how many stars remain.
        /// </summary>
        public static int Normalize(IList<KeyMapping> mappings)
        {
            int kept = 0;
            if (mappings == null) return kept;
            foreach (KeyMapping mapping in mappings)
            {
                if (mapping == null || !mapping.Favorite) continue;
                if (!IsActionable(mapping)) { mapping.Favorite = false; continue; }
                kept++;
            }
            return kept;
        }
    }
}
