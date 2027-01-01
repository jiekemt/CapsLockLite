using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Headless smoke test for the build. It only keeps checks that guard data
    /// formats and core routing; one-off regression checks were removed after
    /// they served their purpose (they remain in git history).
    /// </summary>
    internal static partial class SelfTest
    {
        private static readonly StringBuilder _log = new StringBuilder();
        private static int _failed;

        public static void Run()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.log");
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string testRoot = Path.Combine(baseDirectory,
                "selftest-data-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(testRoot);
            }
            catch
            {
                testRoot = Path.Combine(Path.GetTempPath(),
                    "CapsLockLite-selftest-" + Guid.NewGuid().ToString("N"));
                try { Directory.CreateDirectory(testRoot); }
                catch { }
            }
            try
            {
                ConfigStore.UseTestDirectory(testRoot);
                PluginRuntime.Initialize();

                _log.AppendLine("CapsLock Lite self-test");
                _log.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                _log.AppendLine("Executable: " + Application.ExecutablePath);
                _log.AppendLine("ConfigDir: " + ConfigStore.ConfigDirectory);
                _log.AppendLine();
                File.WriteAllText(path, _log.ToString(), new UTF8Encoding(false));

                TestRestartMinimize();
                TestDefaults();
                TestRoundTrip();
                TestKeyText();
                TestInputs();
                TestDialogs();
                TestMatching();
                TestPointerPin();
                TestModifierGuard();
                TestConflicts();
                TestPresets();
                TestPlugins();
                TestHighOrderMacros();
                TestDriverInstaller();
                TestUpdateFeature();
            }
            catch (Exception ex)
            {
                _failed++;
                _log.AppendLine("FATAL: " + ex);
            }
            finally
            {
                try { PluginRuntime.Shutdown(); }
                catch { }
                try { Directory.Delete(testRoot, true); }
                catch { }
            }

            _log.AppendLine();
            _log.AppendLine(_failed == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + _failed + ")");
            try { File.WriteAllText(path, _log.ToString(), new UTF8Encoding(false)); }
            catch { }
            ConfigStore.FlushLog(2000);
            Environment.ExitCode = _failed == 0 ? 0 : 1;
        }

        private static void Check(string name, bool condition, string detail)
        {
            if (condition)
            {
                _log.AppendLine("PASS  " + name);
            }
            else
            {
                _failed++;
                _log.AppendLine("FAIL  " + name + "  " + (detail ?? ""));
            }
        }

        private static void TestRestartMinimize()
        {
            // --show (plugin-removal and update restarts) must override the saved
            // "start minimized" preference; an explicit --minimized still wins.
            Check("restart --show suppresses saved start-minimized",
                !Program.ShouldStartMinimized(false, true, true), "");
            Check("restart without --show keeps saved start-minimized",
                Program.ShouldStartMinimized(false, true, false), "");
            Check("explicit --minimized wins over --show",
                Program.ShouldStartMinimized(true, false, true), "");
            Check("normal start honors start-minimized setting",
                Program.ShouldStartMinimized(false, true, false), "");
        }

        private static void TestDefaults()
        {
            List<KeyMapping> defaults = ActionCatalog.CreateDefaultMappings();
            Check("default mapping count", defaults.Count >= 55, "count=" + defaults.Count);

            HashSet<string> triggers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool unique = true;
            bool actionsValid = true;
            foreach (KeyMapping m in defaults)
            {
                string key = m.TriggerText;
                if (triggers.Contains(key)) unique = false;
                triggers.Add(key);
                if (ActionCatalog.Get(m.Action).Id != m.Action) actionsValid = false;
            }
            Check("default triggers are unique", unique, triggers.Count + " triggers");
            Check("default actions are valid", actionsValid, "");
            Check("default includes F2 calculator", ContainsAction(defaults, "system.calc"), "");
            Check("default F1 opens the main window",
                ContainsDefault(defaults, Keys.F1, false, "system.show", ""), "");
            Check("default Caps+E sends Up", ContainsDefault(defaults, Keys.E, false, "input.keys", "Up"), "");
        }

        private static bool ContainsAction(List<KeyMapping> list, string action)
        {
            foreach (KeyMapping m in list) if (m.Action == action) return true;
            return false;
        }

        private static bool ContainsDefault(List<KeyMapping> list, Keys key, bool alt, string action, string param)
        {
            foreach (KeyMapping m in list)
                if (m.KeyCode == key && m.Alt == alt && m.Action == action && m.Param == param) return true;
            return false;
        }

        private static void TestRoundTrip()
        {
            AppSettings original = ConfigStore.CreateDefault();
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest-settings.json");
            ConfigStore.Export(original, path);
            AppSettings restored = ConfigStore.Import(path);
            Check("config export/import count", restored.Mappings.Count == original.Mappings.Count,
                restored.Mappings.Count + " vs " + original.Mappings.Count);
            Check("config export/import action", restored.Mappings.Count > 0 && restored.Mappings[0].Action == original.Mappings[0].Action, "");
            try { File.Delete(path); }
            catch { }

            AppSettings tap = ConfigStore.CreateDefault();
            tap.TapAction = "ime";
            ConfigStore.Normalize(tap);
            Check("tap action accepts the input method", tap.TapAction == "ime", tap.TapAction);
            tap.TapAction = "bogus";
            ConfigStore.Normalize(tap);
            Check("tap action falls back on unknown values", tap.TapAction == "caps", tap.TapAction);
        }

        private static void TestKeyText()
        {
            bool ctrl, alt, shift, win;
            Keys key;
            bool ok = KeyText.TryParseCombo("Ctrl + Shift + Left", out ctrl, out alt, out shift, out win, out key);
            Check("parse combo", ok && ctrl && shift && !alt && !win && key == Keys.Left, "");
            string text = KeyText.FormatTrigger(new KeyMapping { Caps = true, Alt = true, KeyCode = Keys.E });
            Check("format trigger", text == "Caps + Alt + E", text);

            Keys[] arrows = { Keys.Up, Keys.Down, Keys.Left, Keys.Right };
            bool arrowsRoundTrip = true;
            for (int i = 0; i < arrows.Length; i++)
            {
                Keys parsed;
                bool c3, a3, s3, w3;
                string combo = KeyText.FormatCombo(true, false, false, false, arrows[i]);
                bool okArrow = KeyText.TryParseCombo(combo, out c3, out a3, out s3, out w3, out parsed);
                if (!okArrow || parsed != arrows[i] || !c3) arrowsRoundTrip = false;
            }
            Check("arrow keys survive a combo round-trip", arrowsRoundTrip, "");

            bool numpadRoundTrip = true;
            string numpadDetail = "";
            for (int i = 0; i <= 9; i++)
            {
                Keys numpad = (Keys)((int)Keys.NumPad0 + i);
                Keys parsedNumpad;
                bool c6, a6, s6, w6;
                string combo = KeyText.FormatCombo(false, false, false, false, numpad);
                if (!KeyText.TryParseCombo(combo, out c6, out a6, out s6, out w6, out parsedNumpad)
                    || parsedNumpad != numpad)
                {
                    numpadRoundTrip = false;
                    numpadDetail = "failed at " + combo;
                    break;
                }
            }
            Check("numpad digits survive a combo round-trip", numpadRoundTrip, numpadDetail);
        }

        private static void TestInputs()
        {
            using (MNumberBox box = new MNumberBox())
            {
                box.Minimum = 10;
                box.Maximum = 20;
                box.Value = 99;
                bool high = box.Value == 20;
                box.Value = 1;
                bool low = box.Value == 10;
                box.Value = 15;
                Check("number box clamps to its range", high && low && box.Value == 15,
                    "high=" + high + " low=" + low + " value=" + box.Value);
            }
        }

        private static void TestDialogs()
        {
            const string installMessage = "插件：屏幕准心\r\n"
                + "仓库：https://github.com/jiekemt/capslocklite-plugin-crosshair\r\n"
                + "版本：v2.3.0\r\n"
                + "插件 Id：com.capslocklite.crosshair\r\n"
                + "源码 SHA-256：ba0d90610509ec4098ebddb0bc375bff56c29523b0537978c9e53f284283314e\r\n"
                + "最低宿主版本：1.32.1\r\n\r\n"
                + "插件会与 CapsLock Lite 同进程、以当前用户权限运行，没有沙箱。"
                + "只应安装你信任的插件。是否安装并信任此版本？";
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            using (MDialogForm form = new MDialogForm("安装市场插件", installMessage,
                MDialogKind.Warning, true, "安装并信任", "取消"))
            {
                string[] lines = (string[])typeof(MDialogForm).GetField("_lines", flags).GetValue(form);
                string flattened = string.Join("", lines).Replace(" ", "");
                string expected = installMessage.Replace("\r", "").Replace("\n", "").Replace(" ", "");
                Check("dialog keeps every line of the install message", flattened == expected,
                    "lines=" + lines.Length + " tail=" + (lines.Length > 0 ? lines[lines.Length - 1] : ""));
                bool labelStaysWithValue = false;
                foreach (string line in lines)
                    if (line.StartsWith("源码 SHA-256：", StringComparison.Ordinal)) labelStaysWithValue = true;
                Check("dialog does not orphan a label before a long hash", labelStaysWithValue, "");
            }

            StringBuilder longMessage = new StringBuilder();
            for (int i = 1; i <= 60; i++)
                longMessage.Append("第 ").Append(i).Append(" 行：这是一条很长的弹窗通知内容。\r\n");
            using (MDialogForm form = new MDialogForm("长通知", longMessage.ToString(),
                MDialogKind.Info, true, "继续", "取消"))
            {
                string[] lines = (string[])typeof(MDialogForm).GetField("_lines", flags).GetValue(form);
                MethodInfo apply = typeof(MDialogForm).GetMethod("ApplyLayout", flags);
                apply.Invoke(form, new object[] { 3 });
                bool scrollable = (bool)typeof(MDialogForm).GetField("_scrollable", flags).GetValue(form);
                int visible = (int)typeof(MDialogForm).GetField("_visibleLines", flags).GetValue(form);
                MethodInfo setFirst = typeof(MDialogForm).GetMethod("SetFirstLine", flags);
                setFirst.Invoke(form, new object[] { int.MaxValue });
                int first = (int)typeof(MDialogForm).GetField("_firstLine", flags).GetValue(form);
                Check("dialog keeps long messages complete", lines.Length >= 60, "lines=" + lines.Length);
                Check("dialog becomes scrollable when taller than the limit",
                    scrollable && visible == 3 && first + visible == lines.Length,
                    "scrollable=" + scrollable + " visible=" + visible + " first=" + first + " total=" + lines.Length);
            }

            // ---- explanatory copy wraps instead of ending in an ellipsis ----
            string longCaption = "这是一段用于验证自动换行的说明文字，它比单行宽得多，必须完整显示而不能被省略号截断。"
                + "第二句继续说明同一个设置项，确保窄宽度时至少换到两行。";
            Label probe = Theme.MakeBlock(longCaption, Theme.Caption, Color.Black, 0, 0, Theme.S(520));
            int wideHeight = probe.Height;
            Theme.FitBlock(probe, Theme.S(180));
            int narrowHeight = probe.Height;
            Check("wrapped labels grow when narrowed",
                narrowHeight > wideHeight
                && narrowHeight >= Theme.BlockHeight(longCaption, Theme.Caption, Theme.S(180))
                && !probe.AutoEllipsis,
                "wide=" + wideHeight + " narrow=" + narrowHeight);
            probe.Dispose();

            using (Form probeForm = new Form())
            {
                probeForm.ClientSize = new Size(Theme.S(420), Theme.S(300));
                string subtitle = "这是一段需要完整显示的对话框说明，不能再以省略号结尾；窗口较窄时应当自动换行，后续内容顺延到下方。";
                int topAfter = Theme.DialogHeader(probeForm, "自动换行", subtitle);
                Label subLabel = null;
                foreach (Control c in probeForm.Controls)
                    if (c is Label && ((Label)c).Text == subtitle) subLabel = (Label)c;
                Check("dialog header subtitles wrap and push content down",
                    subLabel != null && !subLabel.AutoEllipsis
                    && subLabel.Height >= Theme.BlockHeight(subtitle, Theme.Caption, subLabel.Width)
                    && topAfter >= subLabel.Bottom,
                    subLabel == null ? "label missing" : "height=" + subLabel.Height + " width=" + subLabel.Width + " top=" + topAfter);
            }

            KeyMapping editMe = new KeyMapping();
            editMe.Id = "selftest-wrap-editor";
            editMe.KeyCode = Keys.E;
            editMe.Action = "input.keys";
            editMe.Param = "Ctrl + Alt + F11";
            using (MappingEditorForm editor = new MappingEditorForm(editMe, false))
            {
                Label desc = (Label)typeof(MappingEditorForm).GetField("_actionDesc", flags).GetValue(editor);
                Label hint = (Label)typeof(MappingEditorForm).GetField("_hint", flags).GetValue(editor);
                Label error = (Label)typeof(MappingEditorForm).GetField("_error", flags).GetValue(editor);
                ActionDef keyDef = ActionCatalog.Get("input.keys");
                bool descFits = desc != null && keyDef != null && desc.Text == keyDef.Description
                    && !desc.AutoEllipsis && desc.Height >= Theme.BlockHeight(desc.Text, desc.Font, desc.Width);
                Check("shortcut editor wraps the action description", descFits,
                    desc == null ? "missing" : "h=" + desc.Height + " w=" + desc.Width + " desc=" + desc.Text);
                Check("shortcut editor wraps trigger hint and validation line",
                    hint != null && error != null && !hint.AutoEllipsis && !error.AutoEllipsis
                    && hint.Height >= Theme.BlockHeight(hint.Text, hint.Font, hint.Width),
                    "");
                Check("shortcut editor keeps the footer inside the dialog",
                    desc != null && error != null && error.Bottom <= editor.ClientSize.Height
                    && error.Bottom > desc.Bottom,
                    "clientH=" + editor.ClientSize.Height + " errorBottom=" + (error == null ? -1 : error.Bottom));
            }

            Macro wrapMacro = new Macro();
            wrapMacro.Id = "selftest-wrap-macro";
            wrapMacro.Name = "自动换行测试";
            wrapMacro.Kind = MacroKinds.HighOrder;
            wrapMacro.PressSteps.Add(new MacroStep());
            wrapMacro.ReleaseSteps.Add(new MacroStep());
            using (MacroEditorForm macroEditor = new MacroEditorForm(wrapMacro, new List<Macro>(), false))
            {
                bool staleHeading = false;
                foreach (Control c in macroEditor.Controls)
                {
                    Label l = c as Label;
                    if (l != null && (l.Text == "执行阶段" || l.Text == "三段严格串行，不重叠")) staleHeading = true;
                }
                Check("high-order macro editor drops the redundant phase heading", !staleHeading, "");
                List<MacroPhaseCard> cards = (List<MacroPhaseCard>)typeof(MacroEditorForm).GetField("_phaseCards", flags).GetValue(macroEditor);
                bool cardFits = cards != null && cards.Count == 3;
                if (cardFits)
                    for (int i = 0; i < cards.Count; i++)
                        if (cards[i].Height < cards[i].MeasureHeight(cards[i].Width)) cardFits = false;
                Check("high-order phase cards measure wrapped descriptions", cardFits,
                    cards == null ? "missing" : "count=" + cards.Count);
            }
        }

        private static void TestMatching()
        {
            AppSettings settings = ConfigStore.CreateDefault();
            settings.TapAction = "none";
            HotkeyManager manager = new HotkeyManager(settings, IntPtr.Zero);
            MethodInfo handler = typeof(HotkeyManager).GetMethod("OnHookKey",
                BindingFlags.Instance | BindingFlags.NonPublic);
            List<string> fired = new List<string>();
            manager.ActionTriggered += delegate(KeyMapping m) { fired.Add(m.Action); };
            List<KeyMapping> held = new List<KeyMapping>();
            manager.HoldStarted += delegate(KeyMapping m) { held.Add(m); };

            bool capsDown = (bool)handler.Invoke(manager, new object[] { Key(Keys.CapsLock, true) });
            bool keyDown = (bool)handler.Invoke(manager, new object[] { Key(Keys.E, true) });
            handler.Invoke(manager, new object[] { Key(Keys.E, false) });
            bool capsUp = (bool)handler.Invoke(manager, new object[] { Key(Keys.CapsLock, false) });
            Check("caps layer swallows caps", capsDown && capsUp, "");
            Check("caps layer triggers E",
                keyDown && ((fired.Count == 1 && fired[0] == "input.keys")
                    || (held.Count == 1 && held[0].Action == "input.keys")),
                string.Join(",", fired.ToArray()) + "/" + held.Count);

            fired.Clear();
            handler.Invoke(manager, new object[] { Key(Keys.CapsLock, true) });
            handler.Invoke(manager, new object[] { Key(Keys.LMenu, true) });
            bool altE = (bool)handler.Invoke(manager, new object[] { Key(Keys.E, true) });
            handler.Invoke(manager, new object[] { Key(Keys.E, false) });
            handler.Invoke(manager, new object[] { Key(Keys.LMenu, false) });
            handler.Invoke(manager, new object[] { Key(Keys.CapsLock, false) });
            Check("caps+alt does not fire the plain E binding", fired.Count == 0, altE + ":" + string.Join(",", fired.ToArray()));

            fired.Clear();
            handler.Invoke(manager, new object[] { Key(Keys.CapsLock, true) });
            bool unmapped = (bool)handler.Invoke(manager, new object[] { Key(Keys.Q, true) });
            handler.Invoke(manager, new object[] { Key(Keys.Q, false) });
            handler.Invoke(manager, new object[] { Key(Keys.CapsLock, false) });
            Check("unmapped key stays silent in the Caps layer", unmapped && fired.Count == 0, "");

            manager.Dispose();
        }

        private static KeyboardEventArgs Key(Keys key, bool down)
        {
            return new KeyboardEventArgs(key, down, !down, false, 0);
        }

        private static void TestConflicts()
        {
            KeyMapping first = new KeyMapping();
            first.Id = "conflict-a";
            first.Caps = true;
            first.KeyCode = Keys.E;

            KeyMapping duplicate = new KeyMapping();
            duplicate.Id = "conflict-b";
            duplicate.Caps = true;
            duplicate.KeyCode = Keys.E;

            KeyMapping global = new KeyMapping();
            global.Id = "conflict-c";
            global.Caps = false;
            global.KeyCode = Keys.E;

            KeyMapping disabled = new KeyMapping();
            disabled.Id = "conflict-d";
            disabled.Caps = true;
            disabled.KeyCode = Keys.E;
            disabled.Enabled = false;

            HashSet<string> shadowed = MappingConflicts.FindShadowed(
                new KeyMapping[] { first, duplicate, global, disabled });

            Check("duplicate trigger is flagged",
                shadowed.Count == 1 && shadowed.Contains("conflict-b"),
                string.Join(",", new List<string>(shadowed).ToArray()));
            Check("same key in another scope is not a duplicate",
                !shadowed.Contains("conflict-c"), "");
            Check("disabled duplicate is ignored", !shadowed.Contains("conflict-d"), "");
        }

        private static void TestPresets()
        {
            ShortcutPreset code = new ShortcutPreset();
            code.Id = "preset-code";
            code.Name = "  Visual Studio Code  ";
            code.Process = "C:\\Program Files\\Microsoft VS Code\\Code.exe";
            KeyMapping copy = new KeyMapping();
            copy.Id = "preset-copy";
            copy.Action = "input.keys";
            copy.Param = "Ctrl + C";
            code.Mappings.Add(copy);

            ShortcutPreset duplicate = new ShortcutPreset();
            duplicate.Id = "preset-code";
            duplicate.Name = new string('长', 70);
            duplicate.Process = "code.EXE";

            List<ShortcutPreset> normalized = ConfigStore.NormalizePresetList(
                new List<ShortcutPreset> { code, duplicate });

            Check("preset ids are made unique",
                normalized.Count == 2 && normalized[0].Id != normalized[1].Id,
                "count=" + normalized.Count);
            Check("preset name is trimmed and capped",
                normalized[0].Name == "Visual Studio Code" && normalized[1].Name.Length == 60,
                normalized[0].Name);
            Check("one program keeps one preset",
                normalized[0].Process == "Code" && normalized[1].Process == "",
                normalized[0].Process + " / " + normalized[1].Process);
            Check("legacy Process-only preset migrates to the Processes list",
                normalized[0].Processes.Count == 1 && normalized[0].Processes[0] == "Code"
                && normalized[1].Processes.Count == 0 && normalized[0].Process == normalized[0].Processes[0], "");

            ShortcutPreset multi = new ShortcutPreset();
            multi.Id = "preset-multi";
            multi.Name = "多程序工作区";
            multi.Processes = new List<string> { " C:\\Apps\\Code.exe ", "Notepad.EXE", " code ", "", "chrome.exe" };
            ShortcutPreset partial = new ShortcutPreset();
            partial.Id = "preset-partial";
            partial.Name = "部分冲突";
            partial.Processes = new List<string> { "code.EXE", "WINWORD.exe", "notepad.exe", "C:\\Office\\Winword.exe" };
            List<ShortcutPreset> many = ConfigStore.NormalizePresetList(new List<ShortcutPreset> { multi, partial });
            Check("one preset accepts several distinct processes in order",
                many.Count == 2 && many[0].Processes.Count == 3
                && many[0].Processes[0] == "Code" && many[0].Processes[1] == "Notepad" && many[0].Processes[2] == "chrome"
                && many[0].Process == "Code" && many[0].Name == "多程序工作区",
                string.Join(",", many[0].Processes.ToArray()));
            Check("duplicate and conflicting processes drop individually without dropping other bindings",
                many[1].Processes.Count == 1 && many[1].Processes[0] == "WINWORD" && many[1].Process == "WINWORD",
                string.Join(",", many[1].Processes.ToArray()));

            ShortcutPreset clone = normalized[0].Clone();
            clone.Mappings[0].Param = "Ctrl + V";
            Check("preset clone owns its mappings",
                normalized[0].Mappings[0].Param == "Ctrl + C", "");

            AppSettings settings = new AppSettings();
            KeyMapping global = new KeyMapping();
            global.Id = "global-one";
            global.Action = "input.keys";
            settings.Mappings.Add(global);
            settings.Presets.Add(normalized[0]);
            Check("preset matches the process name case-insensitively",
                ShortcutSets.ForProcess(settings, "code.exe") == normalized[0].Mappings, "");
            Check("unknown process falls back to the global list",
                ShortcutSets.ForProcess(settings, "notepad") == settings.Mappings, "");

            ShortcutPreset cloneMulti = many[0].Clone();
            cloneMulti.Processes[1] = "excel";
            Check("preset clone copies the process list independently",
                many[0].Processes[1] == "Notepad" && cloneMulti.Processes[0] == "Code" && cloneMulti.Processes[2] == "chrome"
                && !ReferenceEquals(many[0].Processes, cloneMulti.Processes), "");

            AppSettings multiSettings = new AppSettings();
            multiSettings.Mappings.Add(global);
            multiSettings.Presets.Add(many[0]);
            multiSettings.Presets.Add(many[1]);
            Check("every process bound to a preset resolves to that preset's shortcut list",
                ShortcutSets.ForProcess(multiSettings, "code.exe") == many[0].Mappings
                && ShortcutSets.ForProcess(multiSettings, "NOTEPAD.exe") == many[0].Mappings
                && ShortcutSets.ForProcess(multiSettings, "chrome") == many[0].Mappings
                && ShortcutSets.ForProcess(multiSettings, "winword.EXE") == many[1].Mappings,
                "");
            Check("FindByProcess recognizes secondary bound processes case-insensitively",
                ShortcutSets.FindByProcess(multiSettings, " ChRoMe.EXE ") == many[0]
                && ShortcutSets.FindByProcess(multiSettings, "notepad") == many[0]
                && ShortcutSets.FindByProcess(multiSettings, "unknown") == null, "");
            Check("unbound fallback still uses global after multi-bind matching",
                ShortcutSets.ForProcess(multiSettings, "unknown") == multiSettings.Mappings, "");

            string path = Path.Combine(ConfigStore.ConfigDirectory, "selftest-preset-multibind.json");
            try
            {
                ConfigStore.Export(multiSettings, path);
                AppSettings restored = ConfigStore.Import(path);
                Check("multi-process bindings survive config export/import with legacy mirror",
                    restored.Presets.Count == 2 && restored.Presets[0].Processes.Count == 3
                    && restored.Presets[0].Processes[0] == "Code" && restored.Presets[0].Processes[2] == "chrome"
                    && restored.Presets[0].Process == "Code" && restored.Presets[1].Processes.Count == 1
                    && restored.Presets[1].Processes[0] == "WINWORD" && restored.Presets[1].Process == "WINWORD",
                    "");
                Check("imported multi-process preset still drives shortcut resolution",
                    ShortcutSets.ForProcess(restored, "chrome.exe") == restored.Presets[0].Mappings
                    && ShortcutSets.FindByProcess(restored, "winword") == restored.Presets[1], "");
            }
            finally { try { File.Delete(path); } catch { } }
        }

        private static void TestPointerPin()
        {
            PointerPin.Release();
            Check("no pin lets every move through", PointerPin.ShouldPass(10, 10), "");
            Check("an unpinned pointer takes the hint fast path", !PointerPin.IsPinnedHint, "");

            PointerPin.Pin(100, 200, 500);
            Check("a live pin raises the fast-path hint", PointerPin.IsPinnedHint, "");
            bool own = PointerPin.ShouldPass(100, 200);
            // No tolerance: a 1 px hand movement is blocked too (SetCursorPos never
            // reaches the hook, so nothing of ours needs the slack).
            bool near = !PointerPin.ShouldPass(101, 200);
            bool away = !PointerPin.ShouldPass(160, 240);
            int blocked = PointerPin.BlockedCount;
            int reported = PointerPin.Release();
            Check("a pin lets the pinned point through and swallows a hand moving away",
                own && near && away && blocked == 2 && reported == 2,
                own + "/" + near + "/" + away + " blocked=" + blocked);

            // A release queued by an earlier action must not drop a newer pin.
            int first = PointerPin.Pin(10, 10, 500);
            int second = PointerPin.Pin(20, 20, 500);
            PointerPin.Release(first);
            bool stillPinned = PointerPin.ShouldPass(30, 30) == false;
            PointerPin.Release(second);
            Check("a stale release cannot drop a newer pin", stillPinned && !PointerPin.IsActive, "");

            // Mid-macro the per-action releases are ignored, so the pointer stays put
            // through the step delays as well.
            PointerPin.BeginMacro();
            int macroPin = PointerPin.Pin(40, 40, 500);
            PointerPin.Release(macroPin);
            bool heldThroughMacro = PointerPin.IsActive && !PointerPin.ShouldPass(60, 60);
            PointerPin.Release();
            Check("a macro keeps the pointer pinned between steps",
                heldThroughMacro && !PointerPin.IsActive, "");
            Check("releasing the pin frees the pointer",
                !PointerPin.IsActive && !PointerPin.IsPinnedHint && PointerPin.ShouldPass(160, 240), "");

            PointerPin.Pin(5, 5, 20);
            Thread.Sleep(60);
            Check("a pin always expires on its own",
                !PointerPin.IsActive && PointerPin.ShouldPass(500, 500), "");
            PointerPin.Release();
        }

        private static void TestModifierGuard()
        {
            ModifierGuard.ResetForTest();
            // The settle window is a timing guard; a test cannot wait for it.
            ModifierGuard.SettleMs = 0;
            List<Keys> sent = new List<Keys>();
            ModifierGuard.SendUp = delegate(Keys key) { sent.Add(key); return true; };

            bool osDown = true;
            ModifierGuard.KeyIsDown = delegate(Keys key) { return osDown; };
            ModifierGuard.RegisterPhysicalHeldProvider(delegate(Keys key) { return false; });

            ModifierGuard.NoteStroke(Keys.LShiftKey, true);
            ModifierGuard.NoteStroke(Keys.LShiftKey, false);
            osDown = false;
            int repaired = ModifierGuard.Reconcile("测试");
            Check("a clean release needs no repair", repaired == 0 && sent.Count == 0,
                repaired + "/" + sent.Count);

            sent.Clear();
            osDown = true;
            ModifierGuard.NoteStroke(Keys.LShiftKey, true);
            ModifierGuard.NoteStroke(Keys.LShiftKey, false);
            repaired = ModifierGuard.Reconcile("测试");
            Check("a lost modifier release is forced up",
                repaired == 1 && sent.Count == 1 && sent[0] == Keys.LShiftKey,
                repaired + "/" + sent.Count);

            sent.Clear();
            ModifierGuard.RegisterPhysicalHeldProvider(delegate(Keys key) { return true; });
            ModifierGuard.NoteStroke(Keys.LShiftKey, true);
            ModifierGuard.NoteStroke(Keys.LShiftKey, false);
            repaired = ModifierGuard.Reconcile("测试");
            Check("a modifier the user holds is left alone",
                repaired == 0 && sent.Count == 0, repaired + "/" + sent.Count);

            // A stroke this app has just sent may not be through the input stack yet.
            // Reading the key state inside that window used to produce a repair -- and a
            // log line -- at nearly every macro end, which is what the settle window
            // exists to stop. Nothing may be sent while a stroke is still settling, and
            // the deferred look must be harmless once the state is right.
            ModifierGuard.SettleMs = 500;
            sent.Clear();
            osDown = false;
            ModifierGuard.NoteStroke(Keys.LShiftKey, false);   // clean slate
            osDown = true;
            ModifierGuard.NoteStroke(Keys.LShiftKey, true);
            ModifierGuard.NoteStroke(Keys.LShiftKey, false);
            repaired = ModifierGuard.Reconcile("测试");
            bool deferred = repaired == 0 && sent.Count == 0;
            osDown = false;
            int afterSettle = ModifierGuard.Reconcile("测试");
            ModifierGuard.SettleMs = 0;
            Check("a release still in flight is not repaired",
                deferred && afterSettle == 0 && sent.Count == 0,
                repaired + "/" + afterSettle + "/" + sent.Count);

            // Shutdown: a modifier this app pressed is let go even if the record says it
            // was already released.
            sent.Clear();
            osDown = false;
            ModifierGuard.RegisterPhysicalHeldProvider(delegate(Keys key) { return false; });
            ModifierGuard.SettleMs = 0;
            ModifierGuard.NoteStroke(Keys.LShiftKey, false);   // clean slate
            osDown = true;
            ModifierGuard.NoteStroke(Keys.LShiftKey, true);
            int released = ModifierGuard.ReleaseAll("测试");
            Check("shutdown releases every modifier this app pressed",
                released == 1 && sent.Count == 1, released + "/" + sent.Count);

            ModifierGuard.ResetForTest();
        }

        private static void TestPlugins()
        {
            Check("plugin id accepts dotted id",
                PluginRuntime.IsValidPluginId("com.example.screenshot"), "");
            Check("plugin id rejects single segment",
                !PluginRuntime.IsValidPluginId("screenshot"), "");
            Check("plugin action id rejects slash",
                !PluginRuntime.IsValidPluginActionId("a/b"), "");
        }

        private static void TestDriverInstaller()
        {
            string root = Path.Combine(Path.GetTempPath(),
                "capslocklite-driver-test-" + Guid.NewGuid().ToString("N"));
            string src = Path.Combine(root, "src");
            try
            {
                string installerDir = Path.Combine(src, "Interception", "command line installer");
                Directory.CreateDirectory(installerDir);
                File.WriteAllText(Path.Combine(src, "Interception", "readme.txt"), "placeholder");
                string installer = Path.Combine(installerDir, DriverInstaller.InstallerFileName);
                File.WriteAllText(installer, "placeholder");

                string zip = Path.Combine(root, "release.zip");
                ZipFile.CreateFromDirectory(src, zip);
                string extracted = Path.Combine(root, "out");
                Directory.CreateDirectory(extracted);
                ZipFile.ExtractToDirectory(zip, extracted);

                string found = DriverInstaller.FindInstaller(extracted);
                Check("driver installer found in the extracted release",
                    File.Exists(found)
                    && found.EndsWith(
                        Path.Combine("command line installer", DriverInstaller.InstallerFileName),
                        StringComparison.OrdinalIgnoreCase),
                    found);

                string empty = Path.Combine(root, "empty");
                Directory.CreateDirectory(empty);
                bool threw = false;
                try { DriverInstaller.FindInstaller(empty); }
                catch (FileNotFoundException) { threw = true; }
                Check("driver installer missing file is reported", threw, "");

                string sample = Path.Combine(root, "sample.bin");
                File.WriteAllText(sample, "abc");
                Check("driver installer hash",
                    DriverInstaller.Sha256OfFile(sample)
                        == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                    "");

                Check("driver release pin is a complete sha-256",
                    DriverInstaller.ReleaseSha256.Length == 64
                    && DriverInstaller.ReleaseUrl.EndsWith(".zip", StringComparison.Ordinal), "");
            }
            finally
            {
                try { Directory.Delete(root, true); }
                catch { }
            }
        }
    }
}
