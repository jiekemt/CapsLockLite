using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CapsLockLite
{
    /// <summary>
    /// On-disk shape of a macro file. One file may hold several macros so a user
    /// can export a whole set (for example "work" and "home" variants) at once.
    /// The file contains no code, only action ids, parameters, delays and counts.
    /// </summary>
    internal sealed class MacroFile
    {
        public int Version { get; set; }
        public List<Macro> Macros { get; set; }

        public MacroFile()
        {
            Version = 1;
            Macros = new List<Macro>();
        }
    }

    internal static class MacroFileStore
    {
        public const string Extension = ".clmacro";
        public const string Filter = "宏文件 (*.clmacro)|*.clmacro|所有文件 (*.*)|*.*";

        private static readonly JavaScriptSerializer _serializer = CreateSerializer();

        private static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = ConfigStore.MaxJsonLength;
            return s;
        }

        public static void Save(string path, IList<Macro> macros)
        {
            MacroFile file = new MacroFile();
            if (macros != null)
            {
                for (int i = 0; i < macros.Count; i++)
                {
                    if (macros[i] != null) file.Macros.Add(macros[i].Clone());
                }
            }
            bool hasHighOrder = false;
            for (int i = 0; i < file.Macros.Count; i++)
            {
                if (file.Macros[i] != null && file.Macros[i].IsHighOrder) hasHighOrder = true;
            }
            file.Version = hasHighOrder ? 2 : 1;
            string json = JsonPretty.Format(_serializer.Serialize(file));
            ConfigStore.WriteAtomic(path, json, true);
        }

        public static List<Macro> Load(string path)
        {
            FileInfo info = new FileInfo(path);
            if (info.Length > ConfigStore.MaxJsonLength)
                throw new InvalidDataException("宏文件超过大小上限（64 MB），已拒绝读取。");
            string json = File.ReadAllText(path, Encoding.UTF8);
            MacroFile file = _serializer.Deserialize<MacroFile>(json);
            if (file == null) throw new InvalidDataException("宏文件内容为空。");
            if (file.Version < 1 || file.Version > 2)
                throw new InvalidDataException("这个宏文件来自更新版本的 CapsLock Lite，当前版本无法读取。");
            List<Macro> list = file.Macros == null ? new List<Macro>() : file.Macros;
            string capError = MacroLibrary.ValidateImportLimits(null, list);
            if (capError != null) throw new InvalidDataException(capError);
            return ConfigStore.NormalizeMacroList(list);
        }
    }

    /// <summary>Helpers shared by the macro page, the editor and the runner.</summary>
    internal static class MacroLibrary
    {
        public const int MaxNesting = 8;
        public const int MaxMacros = 200;
        public const int MaxMacroSteps = 500;

        private static int CountSteps(List<MacroStep> list)
        {
            if (list == null) return 0;
            int count = 0;
            for (int i = 0; i < list.Count; i++) if (list[i] != null) count++;
            return count;
        }

        public static int TotalStepCount(Macro macro)
        {
            if (macro == null) return 0;
            if (macro.IsHighOrder)
                return CountSteps(macro.PressSteps) + CountSteps(macro.HoldSteps) + CountSteps(macro.ReleaseSteps);
            return CountSteps(macro.Steps);
        }

        /// <summary>Explicit errors before NormalizeMacroList would silently truncate anything.</summary>
        public static string ValidateImportLimits(IList<Macro> existing, IList<Macro> incoming)
        {
            int existingCount = existing == null ? 0 : existing.Count;
            int incomingCount = incoming == null ? 0 : incoming.Count;
            if (existingCount + incomingCount > MaxMacros)
                return "导入合并后宏总数为 " + (existingCount + incomingCount) + " 个，超过最多 " + MaxMacros + " 个宏的上限；未导入任何内容。";
            if (incoming != null)
            {
                for (int i = 0; i < incoming.Count; i++)
                {
                    Macro macro = incoming[i];
                    if (macro == null) continue;
                    int total = TotalStepCount(macro);
                    if (total > MaxMacroSteps)
                        return "宏“" + (macro.Name ?? "") + "”三段/全部步骤合计 " + total + " 步，超过单个宏最多 " + MaxMacroSteps + " 步的上限；未导入任何内容。";
                }
            }
            return null;
        }

        public static Macro FindById(IList<Macro> macros, string id)
        {
            if (macros == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < macros.Count; i++)
            {
                Macro m = macros[i];
                if (m != null && string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) return m;
            }
            return null;
        }

        public static Macro FindByActionId(IList<Macro> macros, string actionId)
        {
            if (!ActionCatalog.IsMacroActionId(actionId)) return null;
            return FindById(macros, actionId.Substring(ActionCatalog.MacroIdPrefix.Length));
        }

        public static int BoundCount(IList<KeyMapping> mappings, Macro macro)
        {
            if (mappings == null || macro == null) return 0;
            string id = macro.ActionId;
            int count = 0;
            for (int i = 0; i < mappings.Count; i++)
            {
                KeyMapping m = mappings[i];
                if (m != null && string.Equals(m.Action, id, StringComparison.OrdinalIgnoreCase)) count++;
            }
            return count;
        }

        public static string UniqueName(IList<Macro> macros, string wanted)
        {
            string baseName = string.IsNullOrEmpty(wanted) ? "新建宏" : wanted.Trim();
            if (baseName.Length > 60) baseName = baseName.Substring(0, 60);
            if (!NameExists(macros, baseName, null)) return baseName;
            for (int i = 2; i < 1000; i++)
            {
                string candidate = baseName + " " + i;
                if (!NameExists(macros, candidate, null)) return candidate;
            }
            return baseName + " " + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        /// <summary>
        /// Rewrites <paramref name="steps"/> in the order the editor list shows them.
        /// Steps the list does not know about keep their old relative order at the end,
        /// so a reorder can never drop data.
        /// </summary>
        public static List<MacroStep> ApplyStepOrder(IList<MacroStep> steps, IList<MacroStep> ordered)
        {
            List<MacroStep> result = new List<MacroStep>();
            if (ordered != null)
            {
                for (int i = 0; i < ordered.Count; i++)
                {
                    MacroStep step = ordered[i];
                    if (step == null || result.Contains(step)) continue;
                    result.Add(step);
                }
            }
            if (steps != null)
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    if (steps[i] != null && !result.Contains(steps[i])) result.Add(steps[i]);
                }
            }
            return result;
        }

        public static bool NameExists(IList<Macro> macros, string name, string exceptId)
        {
            if (macros == null || string.IsNullOrEmpty(name)) return false;
            for (int i = 0; i < macros.Count; i++)
            {
                Macro m = macros[i];
                if (m == null) continue;
                if (exceptId != null && string.Equals(m.Id, exceptId, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(m.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Rebuilds the "macro.&lt;id&gt;" actions so the picker, the mapping list
        /// and the editor all see the macros that exist right now.
        /// </summary>
        public static void RefreshCatalog(IList<Macro> macros)
        {
            ActionCatalog.RegisterMacros(macros);
        }

        /// <summary>
        /// Walks the macro graph without running anything. Returns a user facing
        /// error, or null when the macro can run. Missing nested macros are not an
        /// error here: the editor may reference a macro the user is about to create.
        /// </summary>
        public static string ValidateDefinition(Macro macro)
        {
            if (macro == null) return "宏不存在。";
            bool highOrder = macro.IsHighOrder;
            if (!highOrder && macro.Kind != MacroKinds.Standard)
                return "宏“" + macro.Name + "”的类型不受支持。";
            if (macro.StepCount == 0)
                return highOrder ? "高阶宏至少需要一个步骤。" : "宏至少需要一个步骤。";
            if (macro.StepCount > 500) return "一个宏最多包含 500 个步骤。";
            return null;
        }

        public static string ValidateNesting(IList<Macro> macros, Macro root)
        {
            string error = ValidateDefinition(root);
            if (error != null) return error;
            // Three-color DFS memoized by macro reference. Each macro body is expanded
            // once (O(macros + edges)); memo hits must still be checked against the
            // current depth, and they must not consume work budget.
            Dictionary<Macro, int> colors = new Dictionary<Macro, int>();
            Dictionary<Macro, int> heights = new Dictionary<Macro, int>();
            List<string> stack = new List<string>();
            int budget = 50000;
            return Walk(macros, root, stack, colors, heights, ref budget);
        }

        private static string Walk(IList<Macro> macros, Macro macro, List<string> stack,
            Dictionary<Macro, int> colors, Dictionary<Macro, int> heights, ref int budget)
        {
            if (macro == null) return null;
            int color;
            if (colors.TryGetValue(macro, out color))
            {
                if (color == 1) return "检测到循环引用：" + macro.Name + " 间接引用了自己。";
                // heights is the longest downward path in nodes. A node already checked
                // on a shallow branch can still overflow when shared below a deep one.
                int cachedHeight;
                if (heights.TryGetValue(macro, out cachedHeight)
                    && stack.Count + cachedHeight > MaxNesting)
                    return "嵌套层数超过 " + MaxNesting + " 层，请精简宏结构。";
                return null;
            }
            if (--budget < 0) return "宏引用关系过于复杂，请精简嵌套结构。";
            if (stack.Count >= MaxNesting)
                return "嵌套层数超过 " + MaxNesting + " 层，请精简宏结构。";
            colors[macro] = 1;
            stack.Add(macro.Id ?? "");
            string error = null;
            int height = 1;
            foreach (MacroStep step in macro.AllSteps)
            {
                if (step == null || !ActionCatalog.IsMacroActionId(step.Action)) continue;
                Macro child = FindByActionId(macros, step.Action);
                // Missing macros are allowed in a draft; they simply do nothing at run time.
                if (child == null) continue;
                if (child.IsHighOrder)
                {
                    error = "高阶宏“" + child.Name + "”不能嵌套在宏中，请直接为它设置快捷键。";
                    break;
                }
                if (child.Kind != MacroKinds.Standard)
                {
                    error = "宏“" + child.Name + "”的类型不受支持。";
                    break;
                }
                int childColor;
                if (colors.TryGetValue(child, out childColor) && childColor == 1)
                {
                    error = "检测到循环引用：" + child.Name + " 间接引用了自己。";
                    break;
                }
                if (child.StepCount == 0)
                {
                    error = "宏“" + child.Name + "”没有任何步骤，不能嵌套引用。";
                    break;
                }
                error = Walk(macros, child, stack, colors, heights, ref budget);
                if (error != null) break;
                int childHeight;
                if (heights.TryGetValue(child, out childHeight) && childHeight + 1 > height)
                    height = childHeight + 1;
            }
            stack.RemoveAt(stack.Count - 1);
            if (error != null) return error;
            heights[macro] = height;
            colors[macro] = 2;
            return null;
        }

        /// <summary>Returns the picked macros plus every macro they reference, once each.</summary>
        public static List<Macro> CollectForExport(IList<Macro> all, IList<Macro> roots, out List<string> missing)
        {
            missing = new List<string>();
            List<Macro> result = new List<Macro>();
            if (roots == null) return result;
            Queue<Macro> pending = new Queue<Macro>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < roots.Count; i++)
            {
                Macro root = roots[i];
                if (root != null && seen.Add(root.Id)) pending.Enqueue(root);
            }
            while (pending.Count > 0)
            {
                Macro current = pending.Dequeue();
                result.Add(current);
                foreach (MacroStep step in current.AllSteps)
                {
                    if (step == null || !ActionCatalog.IsMacroActionId(step.Action)) continue;
                    Macro dependency = FindByActionId(all, step.Action);
                    if (dependency == null)
                    {
                        if (!missing.Contains(step.Action)) missing.Add(step.Action);
                        continue;
                    }
                    if (seen.Add(dependency.Id)) pending.Enqueue(dependency);
                }
            }
            return result;
        }

        /// <summary>
        /// Prepares a fresh import: gives every incoming macro a new id, points internal
        /// references at those new ids, and validates the complete prospective library
        /// before the caller adds anything. A failed import is therefore all-or-nothing.
        /// </summary>
        public static string PrepareImport(IList<Macro> existing, IList<Macro> incoming, out List<Macro> prepared)
        {
            prepared = new List<Macro>();
            if (incoming == null) return null;
            string limitError = ValidateImportLimits(existing, incoming);
            if (limitError != null) return limitError;
            Dictionary<string, string> ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<Macro> sources = new List<Macro>();
            List<string> freshIds = new List<string>();
            for (int i = 0; i < incoming.Count; i++)
            {
                Macro macro = incoming[i];
                if (macro == null) continue;
                string fresh = Guid.NewGuid().ToString("N");
                if (!string.IsNullOrEmpty(macro.Id) && !ids.ContainsKey(macro.Id))
                    ids[macro.Id] = fresh;
                sources.Add(macro);
                freshIds.Add(fresh);
            }
            for (int i = 0; i < sources.Count; i++)
            {
                string selfOldId = sources[i].Id;
                // Clone so a failed import never mutates the caller's objects.
                Macro macro = sources[i].Clone();
                macro.Id = freshIds[i];
                foreach (MacroStep step in macro.AllSteps)
                {
                    if (step == null || !ActionCatalog.IsMacroActionId(step.Action)) continue;
                    string oldId = step.Action.Substring(ActionCatalog.MacroIdPrefix.Length);
                    string newId;
                    if (!string.IsNullOrEmpty(selfOldId) && string.Equals(oldId, selfOldId, StringComparison.OrdinalIgnoreCase))
                        step.Action = ActionCatalog.MacroIdPrefix + macro.Id;
                    else if (ids.TryGetValue(oldId, out newId))
                        step.Action = ActionCatalog.MacroIdPrefix + newId;
                }
                prepared.Add(macro);
            }
            List<Macro> union = new List<Macro>();
            if (existing != null) for (int i = 0; i < existing.Count; i++) if (existing[i] != null) union.Add(existing[i]);
            union.AddRange(prepared);
            for (int i = 0; i < prepared.Count; i++)
            {
                string error = ValidateNesting(union, prepared[i]);
                if (error != null) return "宏“" + prepared[i].Name + "”：" + error;
            }
            return null;
        }

        /// <summary>Copy that never shares step objects or the step list.</summary>
        public static Macro Duplicate(Macro macro)
        {
            return macro == null ? null : macro.Clone();
        }
    }
}
