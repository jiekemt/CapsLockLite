using System;
using System.Collections.Generic;

namespace CapsLockLite
{
    internal sealed partial class MainForm
    {
        private sealed class DeletePlan
        {
            public List<KeyMapping> Local = new List<KeyMapping>();
            public List<KeyMapping> Targets = new List<KeyMapping>();
            public List<string> TargetNames = new List<string>();
        }

        /// <summary>Returns the first pair that would both be enabled on the same
        /// canonical chord after applying desired states, or null. Only newly enabled
        /// records can introduce a conflict; already enabled favourites are not
        /// blocked merely by clicking them again.</summary>
        private KeyMapping FindEnableConflict(Dictionary<KeyMapping, bool> desired)
        {
            return FavoriteLinks.FindEnableConflict(_settings, desired);
        }

        /// <summary>Atomic enable/disable for one or many rows. Favourite changes
        /// propagate Enabled to all other-list group members; disabling is always
        /// safe, while enabling validates every affected list before any write or
        /// undo snapshot. No-op toggles do not create history.</summary>
        private bool SetEnabledTransactional(List<KeyMapping> local, bool enabled, string causeLabel)
        {
            if (local == null || local.Count == 0) return false;
            Dictionary<KeyMapping, bool> desired = new Dictionary<KeyMapping, bool>();
            foreach (KeyMapping mapping in local)
            {
                if (mapping == null) continue;
                desired[mapping] = enabled;
                if (FavoriteLinks.IsMember(mapping))
                    foreach (KeyMapping target in FavoriteLinks.Targets(_settings, MappingList, mapping)) desired[target] = enabled;
            }
            int changed = 0, synced = 0;
            foreach (KeyValuePair<KeyMapping, bool> pair in desired)
            {
                if (pair.Key.Enabled == pair.Value) continue; changed++;
                if (!FavoriteLinks.ContainsRef(local, pair.Key)) synced++;
            }
            if (changed == 0) { ShowStatus("所选快捷键已经是" + (enabled ? "启用" : "停用") + "状态", MInfoSeverity.Info); return false; }
            if (enabled)
            {
                KeyMapping conflict = FindEnableConflict(desired);
                if (conflict != null)
                {
                    ShowStatus("无法启用「" + conflict.TriggerText + "」：同一组合在受影响的快捷键列表中已有另一条启用的快捷键。整次修改未生效，没有保存或写入撤销记录。", MInfoSeverity.Warning);
                    return false;
                }
            }
            MappingSnapshot before = CaptureMappings(causeLabel ?? (enabled ? "启用快捷键" : "停用快捷键"));
            foreach (KeyValuePair<KeyMapping, bool> pair in desired) pair.Key.Enabled = pair.Value;
            PushMappingUndo(before);
            SaveAndApply(); RefreshList();
            string message = "已" + (enabled ? "启用 " : "停用 ") + local.Count + " 条快捷键";
            if (synced > 0) message += "；已同步到其他预设 " + synced + " 条收藏副本";
            ShowStatus(message, MInfoSeverity.Success); return true;
        }

        private bool EditFavoriteTransactional(KeyMapping mapping, KeyMapping candidate, MappingSnapshot before)
        {
            if (mapping == null || candidate == null) return false;
            if (!FavoriteLinks.TriggerEquals(mapping, candidate))
            { ShowStatus("已收藏组合的触发键不可更换；本次修改未生效。", MInfoSeverity.Warning); return false; }
            List<KeyMapping> targets = FavoriteLinks.Targets(_settings, MappingList, mapping);
            List<string> names = FavoriteLinks.PresetNames(_settings, MappingList, targets);
            Dictionary<KeyMapping, bool> desired = new Dictionary<KeyMapping, bool>();
            desired[mapping] = candidate.Enabled;
            foreach (KeyMapping target in targets) desired[target] = candidate.Enabled;
            if (candidate.Enabled)
            {
                KeyMapping conflict = FindEnableConflict(desired);
                if (conflict != null)
                {
                    ShowStatus("无法把「" + conflict.TriggerText + "」设为启用：同一组合在受影响的快捷键列表中已有另一条启用的快捷键。整次修改未生效，没有保存或写入撤销记录。", MInfoSeverity.Warning);
                    return false;
                }
            }
            PushMappingUndo(before);
            FavoriteLinks.CopyPayload(candidate, mapping);
            foreach (KeyMapping target in targets) FavoriteLinks.CopyPayload(candidate, target);
            SaveAndApply(); RefreshList();
            string message = "已更新：" + mapping.TriggerText;
            if (targets.Count > 0) message += "；已同步到 " + names.Count + " 个预设（" + string.Join("、", names.ToArray()) + "）共 " + targets.Count + " 条收藏副本";
            ShowStatus(message, MInfoSeverity.Success); return true;
        }

        private DeletePlan PlanDeletion(IList<KeyMapping> local)
        {
            DeletePlan plan = new DeletePlan(); if (local == null) return plan;
            foreach (KeyMapping mapping in local)
            {
                if (mapping == null || !FavoriteLinks.ContainsRef(MappingList, mapping)) continue;
                if (!FavoriteLinks.ContainsRef(plan.Local, mapping)) plan.Local.Add(mapping);
                if (!FavoriteLinks.IsMember(mapping)) continue;
                foreach (KeyMapping target in FavoriteLinks.Targets(_settings, MappingList, mapping))
                    if (!FavoriteLinks.ContainsRef(plan.Targets, target)) plan.Targets.Add(target);
            }
            plan.TargetNames = FavoriteLinks.PresetNames(_settings, MappingList, plan.Targets);
            return plan;
        }
        private static string FavoriteDeleteNotice(DeletePlan plan)
        {
            if (plan == null || plan.Targets.Count == 0) return "";
            return "\r\n\r\n此次删除操作会同步给 " + plan.Targets.Count + " 个预设（" + string.Join("、", plan.TargetNames.ToArray()) + "）。取消收藏可停止同步。";
        }
        private void ExecuteDeletion(DeletePlan plan, string label)
        {
            int local = plan.Local.Count, targets = plan.Targets.Count;
            PushMappingUndo(label);
            foreach (KeyMapping mapping in plan.Local) MappingList.Remove(mapping);
            if (targets > 0)
            {
                foreach (List<KeyMapping> list in ShortcutSets.All(_settings))
                    for (int i = list.Count - 1; i >= 0; i--) if (FavoriteLinks.ContainsRef(plan.Targets, list[i])) list.RemoveAt(i);
            }
            SaveAndApply(); RefreshList();
            string message = "已删除 " + local + " 条快捷键";
            if (targets > 0) message += "；已同步删除其他预设的 " + targets + " 条收藏副本（" + string.Join("、", plan.TargetNames.ToArray()) + "）";
            ShowStatus(message, MInfoSeverity.Success);
        }
    }
}