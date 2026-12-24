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

        private static readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();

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
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        public static List<Macro> Load(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            MacroFile file = _serializer.Deserialize<MacroFile>(json);
            if (file == null) throw new InvalidDataException("宏文件内容为空。");
            if (file.Version < 1 || file.Version > 2)
                throw new InvalidDataException("这个宏文件来自更新版本的 CapsLock Lite，当前版本无法读取。");
            List<Macro> list = file.Macros == null ? new List<Macro>() : file.Macros;
            return ConfigStore.NormalizeMacroList(list);
        }
    }

    /// <summary>Helpers shared by the macro page, the editor and the runner.</summary>
    internal static class MacroLibrary
    {
        public const int MaxNesting = 8;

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
            List<string> stack = new List<string>();
            return Walk(macros, root, stack);
        }

        private static string Walk(IList<Macro> macros, Macro macro, List<string> stack)
        {
            if (macro == null) return null;
            if (stack.Count >= MaxNesting)
                return "嵌套层数超过 " + MaxNesting + " 层，请精简宏结构。";
            for (int i = 0; i < stack.Count; i++)
            {
                if (string.Equals(stack[i], macro.Id, StringComparison.OrdinalIgnoreCase))
                    return "检测到循环引用：" + macro.Name + " 间接引用了自己。";
            }
            stack.Add(macro.Id);
            foreach (MacroStep step in macro.AllSteps)
            {
                if (step == null || !ActionCatalog.IsMacroActionId(step.Action)) continue;
                Macro child = FindByActionId(macros, step.Action);
                // Missing macros are allowed in a draft; they simply do nothing at run time.
                if (child == null) continue;
                if (child.IsHighOrder)
                {
                    stack.RemoveAt(stack.Count - 1);
                    return "高阶宏“" + child.Name + "”不能嵌套在宏中，请直接为它设置快捷键。";
                }
                if (child.Kind != MacroKinds.Standard)
                {
                    stack.RemoveAt(stack.Count - 1);
                    return "宏“" + child.Name + "”的类型不受支持。";
                }
                string error = Walk(macros, child, stack);
                if (error != null) return error;
            }
            stack.RemoveAt(stack.Count - 1);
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
            Dictionary<string, string> ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < incoming.Count; i++)
            {
                Macro macro = incoming[i];
                if (macro == null) continue;
                ids[macro.Id] = Guid.NewGuid().ToString("N");
            }
            for (int i = 0; i < incoming.Count; i++)
            {
                Macro macro = incoming[i];
                if (macro == null) continue;
                macro.Id = ids[macro.Id];
                foreach (MacroStep step in macro.AllSteps)
                {
                    if (step == null || !ActionCatalog.IsMacroActionId(step.Action)) continue;
                    string oldId = step.Action.Substring(ActionCatalog.MacroIdPrefix.Length);
                    string newId;
                    if (ids.TryGetValue(oldId, out newId))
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
