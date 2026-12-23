using System;
using System.Collections.Generic;

namespace CapsLockLite
{
    // Undo for the shortcut page. A favourite edit is one transaction spanning
    // the global list and every preset, so a snapshot records all those lists.
    // Ordinary local edits still touch only MappingList; restoring all lists is
    // harmless and makes Undo/Redo of propagated edits one atomic step.
    internal sealed partial class MainForm
    {
        private const int MappingHistoryLimit = 50;

        private sealed class ListState
        {
            // ConfigStore.Save normalizes each list into a fresh List instance.
            // Stable position (global first, then presets in order) therefore
            // identifies the live list; never retain a stale list reference.
            public int ListIndex;
            public List<KeyMapping> Mappings;
        }

        private sealed class MappingSnapshot
        {
            // Each list keeps its own identity and row order. Records are deep clones
            // including Favorite, Enabled, position, trigger and own Id.
            public List<ListState> Lists;
            public string Label;
        }

        private readonly List<MappingSnapshot> _mappingUndo = new List<MappingSnapshot>();
        private readonly List<MappingSnapshot> _mappingRedo = new List<MappingSnapshot>();

        private List<KeyMapping> CloneMappings()
        {
            List<KeyMapping> source = MappingList;
            List<KeyMapping> copy = new List<KeyMapping>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                KeyMapping mapping = source[i];
                if (mapping != null) copy.Add(mapping.Clone());
            }
            return copy;
        }

        /// <summary>Remembers the shortcut list before a mutation; Ctrl+Z returns here.</summary>
        private void PushMappingUndo(string label)
        {
            PushMappingUndo(CaptureMappings(label));
        }

        /// <summary>Takes the snapshot early, when a dialog might still be cancelled.</summary>
        private MappingSnapshot CaptureMappings(string label)
        {
            MappingSnapshot snapshot = new MappingSnapshot();
            snapshot.Label = label;
            snapshot.Lists = new List<ListState>();
            List<List<KeyMapping>> liveLists = ShortcutSets.All(_settings);
            for (int listIndex = 0; listIndex < liveLists.Count; listIndex++)
            {
                List<KeyMapping> list = liveLists[listIndex];
                ListState state = new ListState(); state.ListIndex = listIndex; state.Mappings = new List<KeyMapping>();
                foreach (KeyMapping mapping in list) if (mapping != null) state.Mappings.Add(mapping.Clone());
                snapshot.Lists.Add(state);
            }
            return snapshot;
        }

        private void PushMappingUndo(MappingSnapshot snapshot)
        {
            if (snapshot == null) return;
            _mappingUndo.Add(snapshot);
            if (_mappingUndo.Count > MappingHistoryLimit) _mappingUndo.RemoveAt(0);
            _mappingRedo.Clear();
        }

        private void UndoMappings()
        {
            RewindMappings(true);
        }

        private void RedoMappings()
        {
            RewindMappings(false);
        }

        private void RewindMappings(bool undo)
        {
            List<MappingSnapshot> from = undo ? _mappingUndo : _mappingRedo;
            if (from.Count == 0)
            {
                ShowStatus(undo ? "没有可撤回的快捷键修改" : "没有可重做的快捷键修改", MInfoSeverity.Info);
                return;
            }
            MappingSnapshot snapshot = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);

            // The state being replaced becomes the opposite stack's next entry, so
            // Ctrl+Z / Ctrl+Y can be pressed back and forth.
            MappingSnapshot current = CaptureMappings(snapshot.Label);
            List<MappingSnapshot> to = undo ? _mappingRedo : _mappingUndo;
            to.Add(current);
            if (to.Count > MappingHistoryLimit) to.RemoveAt(0);

            // Rewrite every captured list in place. This restores a propagated
            // edit across presets in one step and never swaps a preset's list object.
            List<List<KeyMapping>> targets = ShortcutSets.All(_settings);
            foreach (ListState state in snapshot.Lists)
            {
                if (state.ListIndex < 0 || state.ListIndex >= targets.Count) continue;
                List<KeyMapping> target = targets[state.ListIndex];
                target.Clear();
                for (int i = 0; i < state.Mappings.Count; i++) target.Add(state.Mappings[i].Clone());
            }
            SaveAndApply();
            RefreshList();
            ShowStatus((undo ? "已撤回：" : "已重做：") + snapshot.Label, MInfoSeverity.Success);
        }

        /// <summary>Drops the stack when the list was replaced wholesale.</summary>
        private void ClearMappingHistory()
        {
            _mappingUndo.Clear();
            _mappingRedo.Clear();
        }
    }
}