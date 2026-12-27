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

                TestDefaults();
                TestRoundTrip();
                TestKeyText();
                TestInputs();
                TestSyntheticRepeat();
                TestMatching();
                TestPointerPin();
                TestModifierGuard();
                TestConflicts();
                TestPresets();
                TestPluginSettingsBackspace();
                TestMappingClipboard();
                TestFavorites();
                TestFavoriteVisuals();
                TestInterfaceTheme();
                TestWindowTitleBarTheme();
                TestPlugins();
                TestHighOrderMacros();
                TestHoldCadence();
                TestHoldCancellation();
                TestMacroRunnerState();
                TestDriverInstaller();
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
            using (MNumberBox box = new MNumberBox())
            {
                box.Minimum = 0;
                box.Maximum = 100000;
                box.Value = 0;
                MethodInfo focusBox = typeof(MNumberBox).GetMethod("OnGotFocus", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo keyPress = typeof(MNumberBox).GetMethod("OnKeyPress", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo keyDown = typeof(MNumberBox).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo commitBox = typeof(MNumberBox).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic);
                focusBox.Invoke(box, new object[] { EventArgs.Empty });
                foreach (char ch in "5000")
                {
                    KeyPressEventArgs press = new KeyPressEventArgs(ch);
                    keyPress.Invoke(box, new object[] { press });
                }
                string characterEdit = (string)typeof(MNumberBox).GetField("_edit", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(box);
                commitBox.Invoke(box, null);
                Check("number box accepts Unicode digit characters to replace a focused value",
                    characterEdit == "5000" && box.Value == 5000,
                    "edit=" + (characterEdit ?? "<null>") + " value=" + box.Value);

                focusBox.Invoke(box, new object[] { EventArgs.Empty });
                KeyEventArgs rowDigit = new KeyEventArgs(Keys.D7);
                keyDown.Invoke(box, new object[] { rowDigit });
                KeyEventArgs padDigit = new KeyEventArgs(Keys.NumPad3);
                keyDown.Invoke(box, new object[] { padDigit });
                string keyEdit = (string)typeof(MNumberBox).GetField("_edit", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(box);
                KeyPressEventArgs decimalPoint = new KeyPressEventArgs('.');
                keyPress.Invoke(box, new object[] { decimalPoint });
                string afterPoint = (string)typeof(MNumberBox).GetField("_edit", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(box);
                Check("number box handles physical digits once on KeyDown and still rejects decimal punctuation",
                    rowDigit.SuppressKeyPress && padDigit.SuppressKeyPress && keyEdit == "73" && afterPoint == "73",
                    "edit=" + (keyEdit ?? "<null>") + " afterPoint=" + (afterPoint ?? "<null>") + " suppressed=" + rowDigit.SuppressKeyPress + "/" + padDigit.SuppressKeyPress);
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

        private static void TestPluginSettingsBackspace()
        {
            using (TextBox edit = new TextBox())
            using (TextBox readOnly = new TextBox())
            using (RichTextBox rich = new RichTextBox())
            using (NumericUpDown spinner = new NumericUpDown())
            using (ComboBox editable = new ComboBox())
            using (ComboBox listOnly = new ComboBox())
            using (MTextBox box = new MTextBox())
            using (MTextArea area = new MTextArea())
            using (MNumberBox number = new MNumberBox())
            using (MComboBox picker = new MComboBox())
            using (MButton button = new MButton())
            using (MToggle toggle = new MToggle())
            using (MKeyCapture capture = new MKeyCapture())
            using (MKeyComboField combo = new MKeyComboField())
            {
                readOnly.ReadOnly = true;
                editable.DropDownStyle = ComboBoxStyle.DropDown;
                listOnly.DropDownStyle = ComboBoxStyle.DropDownList;
                Check("Backspace returns from an open plugin settings page on non-editing controls",
                    PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, null)
                    && PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, button)
                    && PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, toggle)
                    && PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, picker)
                    && PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, listOnly), "");
                Check("Backspace is not a back key outside the open plugin settings page",
                    !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", false, button)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", false, null)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "keys", true, button)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "settings", true, button)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "macros", true, button), "");
                Check("only an unmodified Backspace triggers the plugin settings back action",
                    PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, null)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back | Keys.Control, "plugins", true, null)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back | Keys.Shift, "plugins", true, null)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back | Keys.Alt, "plugins", true, null)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Delete, "plugins", true, null)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Escape, "plugins", true, null), "");
                Check("Backspace keeps editing characters in plugin text fields",
                    !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, edit)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, rich)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, box)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, box.Inner)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, area)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, area.Inner)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, editable), "");
                Check("Backspace stays with numeric and key-capture editors",
                    !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, number)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, spinner)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, capture)
                    && !PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, combo), "");
                Check("read-only text fields let Backspace return",
                    PluginSettingsKeyboard.ShouldReturnFromPluginSettings(Keys.Back, "plugins", true, readOnly)
                    && !PluginSettingsKeyboard.AcceptsTextInput(readOnly), "");
            }
        }

        private static void TestMappingClipboard()
        {
            KeyMapping a = new KeyMapping();
            a.KeyCode = Keys.E;
            a.Action = "input.keys";
            a.Param = "Up";
            a.Note = "上移";
            a.TriggerMode = "hold";
            a.Ctrl = true;
            KeyMapping b = new KeyMapping();
            b.KeyCode = (Keys)MouseKeys.Left;
            b.Action = "input.keys";
            b.Param = "Ctrl+C";
            b.Enabled = false;

            List<KeyMapping> source = new List<KeyMapping>();
            source.Add(a);
            source.Add(b);
            List<KeyMapping> copied = MappingClipboard.Copy(source);
            Check("row clipboard copies every row",
                copied.Count == 2 && !ReferenceEquals(copied[0], a) && copied[0].Id == a.Id, "");

            List<KeyMapping> list = new List<KeyMapping>();
            list.Add(a);
            list.Add(b);
            Check("row paste lands right after the anchor",
                MappingClipboard.InsertIndex(list, a) == 1, "");
            Check("row paste falls back to the end without an anchor",
                MappingClipboard.InsertIndex(list, null) == 2
                    && MappingClipboard.InsertIndex(list, new KeyMapping()) == 2, "");

            List<KeyMapping> pasted = MappingClipboard.PasteInto(list, 1, copied);
            Check("row paste inserts both rows in order",
                list.Count == 4 && pasted.Count == 2
                    && ReferenceEquals(list[1], pasted[0]) && ReferenceEquals(list[2], pasted[1]),
                "count=" + list.Count);
            Check("row paste gives every copy a new id",
                pasted[0].Id != a.Id && pasted[1].Id != b.Id && pasted[0].Id != pasted[1].Id, "");
            Check("row paste keeps chord, action, note and trigger mode",
                pasted[0].KeyCode == Keys.E && pasted[0].Action == "input.keys"
                    && pasted[0].Param == "Up" && pasted[0].Note == "上移"
                    && pasted[0].TriggerMode == "hold" && pasted[0].Ctrl
                    && !pasted[1].Enabled
                    && (int)pasted[1].KeyCode == MouseKeys.Left,
                pasted[0].TriggerText + "/" + pasted[1].Key);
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

        private static void TestFavorites()
        {
            int pipe = FavoriteKeys.CanonicalKey(Keys.OemPipe);
            int backslash = FavoriteKeys.CanonicalKey(Keys.OemBackslash);
            Check("favorites recognize the two OEM backslash aliases",
                pipe != 0 && backslash != 0 && pipe == backslash, "pipe=" + pipe + " backslash=" + backslash);

            bool mouseMain = true;
            foreach (Keys mouseKey in MouseKeys.All)
            {
                if (FavoriteKeys.CanonicalKey(mouseKey) != (int)mouseKey) mouseMain = false;
            }
            Check("favorites recognize all five mouse zones as main keys", mouseMain && MouseKeys.All.Length == 5, "");
            Check("favorites reject modifiers and virtual button codes as main keys",
                FavoriteKeys.CanonicalKey(Keys.LControlKey) == 0
                && FavoriteKeys.CanonicalKey(Keys.LButton) == 0, "");

            KeyMapping disabled = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Enabled = false };
            KeyMapping plugin = new KeyMapping { Key = (int)Keys.C, Action = "plugin.not-currently-loaded" };
            KeyMapping alias = new KeyMapping { Key = (int)Keys.OemPipe, Action = "input.keys" };
            KeyMapping wheel = new KeyMapping { Key = (int)MouseKeys.WheelDown, Action = "input.keys" };
            KeyMapping interceptOnly = new KeyMapping { Key = (int)Keys.B, Action = ActionCatalog.None };
            KeyMapping blank = new KeyMapping { Key = (int)Keys.D, Action = "" };
            KeyMapping nullAction = new KeyMapping { Key = (int)Keys.E, Action = null };
            KeyMapping modifier = new KeyMapping { Key = (int)Keys.LControlKey, Action = "input.keys" };
            KeyMapping missingKey = new KeyMapping { Key = 0, Action = "input.keys" };
            Check("favorite eligibility needs a real main key and action; disabled/plugin/aliases still qualify",
                FavoriteKeys.IsActionable(disabled) && FavoriteKeys.IsActionable(plugin)
                && FavoriteKeys.IsActionable(alias) && FavoriteKeys.IsActionable(wheel), "");
            Check("favorite eligibility rejects none, blank, null, modifier and missing keys",
                !FavoriteKeys.IsActionable(interceptOnly) && !FavoriteKeys.IsActionable(blank)
                && !FavoriteKeys.IsActionable(nullAction) && !FavoriteKeys.IsActionable(modifier)
                && !FavoriteKeys.IsActionable(missingKey) && !FavoriteKeys.IsActionable(null), "");

            KeyMapping capsA = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Caps = true };
            KeyMapping capsADuplicate = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Caps = true };
            KeyMapping altA = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Caps = true, Alt = true };
            KeyMapping ctrlA = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Caps = false, Ctrl = true };
            KeyMapping capsB = new KeyMapping { Key = (int)Keys.B, Action = ActionCatalog.None, Caps = true };
            KeyMapping altB = new KeyMapping { Key = (int)Keys.B, Action = "input.keys", Caps = true, Alt = true };
            KeyMapping leftCaps = new KeyMapping { Key = (int)MouseKeys.Left, Action = "input.keys", Caps = true };
            KeyMapping leftAlt = new KeyMapping { Key = (int)MouseKeys.Left, Action = "input.keys", Caps = true, Alt = true };
            KeyMapping rightCaps = new KeyMapping { Key = (int)MouseKeys.Right, Action = "input.keys", Caps = true };
            KeyMapping aliasBackslash = new KeyMapping { Key = (int)Keys.OemBackslash, Action = "input.keys", Caps = true };
            KeyMapping disabledD = new KeyMapping { Key = (int)Keys.D, Action = "input.keys", Caps = true, Enabled = false };
            List<KeyMapping> mappings = new List<KeyMapping> { capsA, capsADuplicate, altA, ctrlA, capsB,
                altB, leftCaps, leftAlt, rightCaps, aliasBackslash, disabledD };

            Check("neutral overview offers no eligible favorite chord",
                FavoriteKeys.EligibleOnChord(mappings, Keys.A, false, false, false, false, false).Count == 0
                && !FavoriteKeys.HasFavoriteOnChord(mappings, Keys.A, false, false, false, false, false), "");
            Check("modifier selection is exact: Caps only selects Caps+A, never Caps+Alt+A or Ctrl+A",
                FavoriteKeys.EligibleOnChord(mappings, Keys.A, true, false, false, false, false).Count == 2
                && FavoriteKeys.EligibleOnChord(mappings, Keys.A, true, false, true, false, false).Count == 1
                && FavoriteKeys.EligibleOnChord(mappings, Keys.A, true, true, false, false, false).Count == 0, "");
            Check("actionless marked rows cannot be favorited",
                FavoriteKeys.EligibleOnChord(mappings, Keys.B, true, false, false, false, false).Count == 0
                && FavoriteKeys.EligibleOnChord(mappings, Keys.E, true, false, false, false, false).Count == 0, "");
            Check("disabled actionable control still qualifies for pinning",
                FavoriteKeys.EligibleOnChord(mappings, Keys.D, true, false, false, false, false).Count == 1, "");
            Check("OEM aliases select the same favorite chord",
                FavoriteKeys.EligibleOnChord(mappings, Keys.OemPipe, true, false, false, false, false).Count == 1
                && FavoriteKeys.EligibleOnChord(mappings, Keys.OemBackslash, true, false, false, false, false).Count == 1, "");
            Check("mouse zones select only their own chord",
                FavoriteKeys.EligibleOnChord(mappings, (Keys)MouseKeys.Left, true, false, false, false, false).Count == 1
                && FavoriteKeys.EligibleOnChord(mappings, (Keys)MouseKeys.Left, true, false, true, false, false).Count == 1
                && FavoriteKeys.EligibleOnChord(mappings, (Keys)MouseKeys.Left, true, false, true, false, true).Count == 0
                && FavoriteKeys.EligibleOnChord(mappings, (Keys)MouseKeys.Right, true, false, false, false, false).Count == 1, "");

            bool now;
            Check("toggle refuses neutral, mismatched modifiers and actionless chords without changing flags",
                !FavoriteKeys.ToggleChord(mappings, Keys.A, false, false, false, false, false, out now)
                && !FavoriteKeys.ToggleChord(mappings, Keys.A, true, true, false, false, false, out now)
                && !FavoriteKeys.ToggleChord(mappings, Keys.B, true, false, false, false, false, out now)
                && !capsA.Favorite && !capsB.Favorite, "");
            Check("toggle favorites only the exact Caps+A records, covering duplicates but not sibling chords",
                FavoriteKeys.ToggleChord(mappings, Keys.A, true, false, false, false, false, out now)
                && now && capsA.Favorite && capsADuplicate.Favorite && !altA.Favorite && !ctrlA.Favorite, "");
            altA.Favorite = true;
            Check("another chord on the same physical key keeps its own favorite state",
                FavoriteKeys.ToggleChord(mappings, Keys.A, true, false, false, false, false, out now)
                && !now && !capsA.Favorite && !capsADuplicate.Favorite && altA.Favorite, "");
            Check("unfavoriting Caps+Alt+A leaves Caps+A and mouse favorites untouched",
                FavoriteKeys.ToggleChord(mappings, Keys.A, true, false, true, false, false, out now)
                && !now && !altA.Favorite && !capsB.Favorite, "");
            Check("mouse left Caps is distinct from mouse left Caps+Alt and mouse right",
                FavoriteKeys.ToggleChord(mappings, (Keys)MouseKeys.Left, true, false, false, false, false, out now)
                && now && leftCaps.Favorite && !leftAlt.Favorite && !rightCaps.Favorite, "");
            Check("mouse Caps+Alt can be pinned independently",
                FavoriteKeys.ToggleChord(mappings, (Keys)MouseKeys.Left, true, false, true, false, false, out now)
                && now && leftAlt.Favorite && leftCaps.Favorite, "");
            Check("disabled Caps+D and OEM alias can be pinned",
                FavoriteKeys.ToggleChord(mappings, Keys.D, true, false, false, false, false, out now) && now && disabledD.Favorite
                && FavoriteKeys.ToggleChord(mappings, Keys.OemBackslash, true, false, false, false, false, out now)
                && now && aliasBackslash.Favorite, "");
            capsA.Favorite = true;
            Check("any favorite among duplicate chord records toggles the whole marked chord off",
                FavoriteKeys.ToggleChord(mappings, Keys.A, true, false, false, false, false, out now)
                && !now && !capsA.Favorite && !capsADuplicate.Favorite && leftCaps.Favorite, "");

            KeyMapping clone = disabledD.Clone();
            clone.Favorite = false;
            KeyMapping badAlias = new KeyMapping { Key = (int)Keys.LControlKey, Action = "input.keys", Favorite = true };
            KeyMapping badAction = new KeyMapping { Key = (int)MouseKeys.Right, Action = ActionCatalog.None, Favorite = true };
            List<KeyMapping> cleaning = new List<KeyMapping> { capsA, altA, disabledD, badAlias, badAction };
            capsA.Favorite = false;
            altA.Favorite = true;
            int kept = FavoriteKeys.Normalize(cleaning);
            Check("normalization keeps stars only on actionable main-key records",
                kept == 2 && altA.Favorite && disabledD.Favorite && !badAlias.Favorite && !badAction.Favorite, "kept=" + kept);
            Check("cloning a shortcut carries its own favorite flag and stays independent",
                disabledD.Favorite && !clone.Favorite && disabledD.Clone().Favorite && !badAction.Favorite, "");

            AppSettings settings = ConfigStore.CreateDefault();
            KeyMapping favCapsA = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Param = "fav-caps-a", Favorite = true };
            KeyMapping normalAltA = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Param = "normal-alt-a", Alt = true };
            KeyMapping favAltA = new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Param = "fav-alt-a", Alt = true, Favorite = true };
            KeyMapping favMouseLeft = new KeyMapping { Key = (int)MouseKeys.Left, Action = "input.keys", Param = "fav-mouse-left", Favorite = true };
            KeyMapping favPlugin = new KeyMapping { Key = (int)Keys.C, Action = "plugin.not-currently-loaded", Param = "fav-plugin", Favorite = true };
            KeyMapping invalidFavorite = new KeyMapping { Key = (int)Keys.D, Action = ActionCatalog.None, Param = "bad-favorite", Favorite = true };
            settings.Mappings.Add(favCapsA);
            settings.Mappings.Add(normalAltA);
            settings.Mappings.Add(favAltA);
            settings.Mappings.Add(favMouseLeft);
            settings.Mappings.Add(favPlugin);
            settings.Mappings.Add(invalidFavorite);
            ShortcutPreset child = new ShortcutPreset();
            child.Name = "Favorites self-test";
            child.Mappings.Add(new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Param = "fav-caps-a", Favorite = true });
            child.Mappings.Add(new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Param = "child-alt-a", Alt = true });
            settings.Presets = new List<ShortcutPreset>();
            settings.Presets.Add(child);

            string path = Path.Combine(ConfigStore.ConfigDirectory, "selftest-favorites.json");
            try
            {
                ConfigStore.Export(settings, path);
                AppSettings restored = ConfigStore.Import(path);
                bool flagsByRecord = true;
                foreach (KeyMapping m in restored.Mappings)
                {
                    if (m.Param == "fav-caps-a" && !m.Favorite) flagsByRecord = false;
                    if (m.Param == "fav-alt-a" && !m.Favorite) flagsByRecord = false;
                    if (m.Param == "fav-mouse-left" && !m.Favorite) flagsByRecord = false;
                    if (m.Param == "fav-plugin" && !m.Favorite) flagsByRecord = false;
                    if (m.Param == "normal-alt-a" && m.Favorite) flagsByRecord = false;
                    if (m.Param == "bad-favorite" && m.Favorite) flagsByRecord = false;
                }
                Check("favorite flags survive export/import on their own shortcut records",
                    restored.ConfigVersion == 8 && flagsByRecord
                    && FavoriteKeys.CountProtected(restored.Mappings) == 4, "count=" + FavoriteKeys.CountProtected(restored.Mappings));
                Check("imported favorite flags still belong to exact chords, not whole keys",
                    restored.Mappings.Find(delegate(KeyMapping m) { return m.Param == "fav-alt-a"; }).Favorite
                    && !restored.Mappings.Find(delegate(KeyMapping m) { return m.Param == "normal-alt-a"; }).Favorite, "");
                Check("preset import keeps its own record flags and clears actionless ones",
                    restored.Presets.Count == 1 && restored.Presets[0].Mappings.Count == 2
                    && restored.Presets[0].Mappings[0].Favorite && !restored.Presets[0].Mappings[1].Favorite, "");
            }
            finally { try { File.Delete(path); } catch { } }

            ShortcutPreset original = new ShortcutPreset();
            original.Mappings.Add(new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Favorite = true });
            original.Mappings.Add(new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Alt = true });
            ShortcutPreset copy = original.Clone();
            copy.Mappings[0].Favorite = false;
            copy.Mappings[1].Favorite = true;
            Check("cloning a preset copies its favorite records into independent mappings",
                original.Mappings[0].Favorite && !original.Mappings[1].Favorite
                && !copy.Mappings[0].Favorite && copy.Mappings[1].Favorite
                && !ReferenceEquals(original.Mappings[0], copy.Mappings[0]), "");

            KeyMapping seedFavorite = new KeyMapping { Key = (int)Keys.F, Action = "input.keys", Param = "seed-favorite", Note = "收藏", Favorite = true };
            KeyMapping seedOrdinary = new KeyMapping { Key = (int)Keys.G, Action = "input.keys", Param = "seed-ordinary" };
            KeyMapping seedDisabledFavorite = new KeyMapping { Key = (int)Keys.H, Action = "input.keys", Param = "seed-disabled", Enabled = false, Favorite = true };
            List<KeyMapping> seedSource = new List<KeyMapping> { seedFavorite, seedOrdinary, seedDisabledFavorite };
            ShortcutPreset seeded = ShortcutPreset.CreateFromFavorites(seedSource);
            seeded.Mappings[0].Param = "changed-copy";
            Check("a new preset copies only starred global shortcuts, still starred and independent",
                seeded.Mappings.Count == 2
                && seeded.Mappings[0].Favorite && seeded.Mappings[0].Param == "changed-copy"
                && seeded.Mappings[1].Favorite && !seeded.Mappings[1].Enabled && seeded.Mappings[1].Key == (int)Keys.H
                && seedFavorite.Favorite && seedFavorite.Param == "seed-favorite"
                && !ReferenceEquals(seeded.Mappings[0], seedFavorite) && !ReferenceEquals(seeded.Mappings[1], seedDisabledFavorite),
                "count=" + seeded.Mappings.Count);
            Check("a new preset starts empty when the global list has no favorites",
                seeded.Mappings.Count == 2
                && ShortcutPreset.CreateFromFavorites(new List<KeyMapping> { seedOrdinary }).Mappings.Count == 0
                && ShortcutPreset.CreateFromFavorites(null).Mappings.Count == 0, "");

            List<KeyMapping> rowSource = new List<KeyMapping>();
            rowSource.Add(new KeyMapping { Key = (int)Keys.A, Action = "input.keys", Param = "a", Note = "收藏动作", Favorite = true });
            List<KeyMapping> rowClipboard = MappingClipboard.Copy(rowSource);
            Check("copying a favorite shortcut strips the lock from the clipboard copy",
                rowClipboard.Count == 1 && !rowClipboard[0].Favorite && rowSource[0].Favorite
                && rowClipboard[0].Action == "input.keys" && rowClipboard[0].Note == "收藏动作", "");
            List<KeyMapping> rowList = new List<KeyMapping>(rowSource);
            List<KeyMapping> rowPasted = MappingClipboard.PasteInto(rowList, 1, rowClipboard);
            rowClipboard[0].Favorite = true;
            List<KeyMapping> manualList = new List<KeyMapping>();
            List<KeyMapping> manualPasted = MappingClipboard.PasteInto(manualList, 0, rowClipboard);
            Check("pasted copies are ordinary records and never inherit a favorite lock",
                rowPasted.Count == 1 && !rowPasted[0].Favorite && rowList.Count == 2 && rowList[0].Favorite
                && manualPasted.Count == 1 && !manualPasted[0].Favorite, "");
            KeyMapping relocated = rowSource[0].Clone();
            relocated.KeyCode = Keys.D;
            relocated.Ctrl = true;
            relocated.Favorite = false;
            Check("a copied favorite moved to an ordinary key/chord is no longer protected",
                !FavoriteKeys.IsProtected(relocated) && FavoriteKeys.IsActionable(relocated), "");
        }

        private static GraphicsPath PolygonPath(PointF[] points)
        {
            GraphicsPath path = new GraphicsPath();
            path.AddPolygon(points);
            return path;
        }

        private static void TestFavoriteVisuals()
        {
            bool ok = true;
            string detail = "";
            try
            {
                for (int mode = 0; mode < 2; mode++)
                {
                    Theme.Apply(mode == 1);
                    using (Bitmap bitmap = new Bitmap(180, 96, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(bitmap))
                    using (GraphicsPath face = Theme.Rounded(new RectangleF(12f, 10f, 140f, 68f), 12f))
                    {
                        g.Clear(Color.Transparent);
                        foreach (FavoriteVisualState state in Enum.GetValues(typeof(FavoriteVisualState)))
                            FavoriteVisual.Draw(g, face, new RectangleF(12f, 10f, 140f, 68f), state);
                        FavoriteVisual.Draw(g, face, new RectangleF(12f, 10f, 140f, 68f), FavoriteVisualState.HoverHint);
                        FavoriteVisual.DrawBurst(g, new RectangleF(12f, 10f, 140f, 68f), 0f);
                        FavoriteVisual.DrawBurst(g, new RectangleF(12f, 10f, 140f, 68f), 0.5f);
                        FavoriteVisual.DrawBurst(g, new RectangleF(12f, 10f, 140f, 68f), 1f);
                        FavoriteVisual.DrawSmallStar(g, 22f, 22f, 7f, FavoriteVisual.StarFill);
                        if (bitmap.GetPixel(22, 22).A == 0) { ok = false; detail = "star pixel is transparent, mode=" + mode; }
                    }

                    // A wide regular cap (space bar / Shift length) must keep its solid
                    // star at the top-right rounded corner. The inset is tied to the
                    // short side, not proportional to width: the old width-based inset
                    // put this star about 53 px farther left, around the bar's middle.
                    RectangleF wide = new RectangleF(8f, 8f, 380f, 60f);
                    using (Bitmap wideBitmap = new Bitmap(400, 80, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics wideGraphics = Graphics.FromImage(wideBitmap))
                    using (GraphicsPath wideFace = Theme.Rounded(wide, 12f))
                    {
                        wideGraphics.Clear(Color.Transparent);
                        FavoriteVisual.Draw(wideGraphics, wideFace, wide, FavoriteVisualState.Resting);
                        float expectedInset = Math.Max(Theme.SF(8f), Math.Min(wide.Width, wide.Height) * 0.165f);
                        int expectedX = (int)Math.Round(wide.Right - expectedInset);
                        int expectedY = (int)Math.Round(wide.Top + expectedInset);
                        Color cornerStar = wideBitmap.GetPixel(expectedX, expectedY);
                        int oldWidthBasedInsetX = (int)Math.Round(wide.Right - Math.Max(Theme.SF(8f), wide.Width * 0.165f));
                        Color middleArea = wideBitmap.GetPixel(oldWidthBasedInsetX, expectedY);
                        if (cornerStar.A < 220 || cornerStar.R <= cornerStar.B || middleArea.A >= 160)
                        {
                            ok = false;
                            detail = "wide cap star is not at the top-right corner, mode=" + mode
                                + " expected=" + cornerStar + " middle=" + middleArea + " at=" + expectedX + "," + expectedY;
                        }
                    }

                    // Actual irregular mouse buttons: flat top beside the wheel, then a
                    // long sloping outer shoulder. The mirrored pair must place each
                    // star on its interior top corner and keep all decoration clipped.
                    PointF[] leftPoints = new PointF[] { new PointF(30f, 20f), new PointF(150f, 20f),
                        new PointF(150f, 86f), new PointF(32f, 86f), new PointF(20f, 74f),
                        new PointF(20f, 48f), new PointF(28f, 30f) };
                    PointF[] rightPoints = new PointF[] { new PointF(168f, 20f), new PointF(288f, 20f),
                        new PointF(290f, 30f), new PointF(298f, 48f), new PointF(298f, 74f),
                        new PointF(286f, 86f), new PointF(168f, 86f) };
                    RectangleF leftFace = new RectangleF(20f, 20f, 130f, 66f);
                    RectangleF rightFace = new RectangleF(168f, 20f, 130f, 66f);
                    using (Bitmap mouseBitmap = new Bitmap(320, 104, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics mouse = Graphics.FromImage(mouseBitmap))
                    using (GraphicsPath leftButton = PolygonPath(leftPoints))
                    using (GraphicsPath rightButton = PolygonPath(rightPoints))
                    {
                        foreach (FavoriteVisualState state in Enum.GetValues(typeof(FavoriteVisualState)))
                        {
                            FavoriteVisual.DrawIrregular(mouse, leftButton, leftFace, state, true);
                            FavoriteVisual.DrawIrregular(mouse, rightButton, rightFace, state, false);
                        }
                        for (int p = 0; p < 3; p++)
                        {
                            FavoriteVisual.DrawIrregularBurst(mouse, leftButton, leftFace, true, p * 0.5f);
                            FavoriteVisual.DrawIrregularBurst(mouse, rightButton, rightFace, false, p * 0.5f);
                        }

                    }
                    using (Bitmap anchorBitmap = new Bitmap(320, 104, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics mouse = Graphics.FromImage(anchorBitmap))
                    using (GraphicsPath leftButton = PolygonPath(leftPoints))
                    using (GraphicsPath rightButton = PolygonPath(rightPoints))
                    {
                        mouse.Clear(Color.Transparent);
                        FavoriteVisual.DrawIrregular(mouse, leftButton, leftFace, FavoriteVisualState.Resting, true);
                        Color leftStar = anchorBitmap.GetPixel(138, 32);
                        if (leftStar.A < 220 || leftStar.R <= leftStar.B)
                        {
                            ok = false; detail = "left irregular anchor has no solid warm star, mode=" + mode + " pixel=" + leftStar;
                        }
                        mouse.Clear(Color.Transparent);
                        FavoriteVisual.DrawIrregular(mouse, rightButton, rightFace, FavoriteVisualState.Resting, false);
                        Color rightStar = anchorBitmap.GetPixel(180, 32);
                        Color outsideShoulder = anchorBitmap.GetPixel(295, 25);
                        if (rightStar.A < 220 || rightStar.R <= rightStar.B)
                        {
                            ok = false; detail = "right irregular anchor has no solid warm star, mode=" + mode + " pixel=" + rightStar;
                        }
                        if (outsideShoulder.A != 0)
                        {
                            ok = false; detail = "right irregular shoulder spilled glow outside contour, mode=" + mode + " pixel=" + outsideShoulder;
                        }
                        mouse.Clear(Color.Transparent);
                        FavoriteVisual.DrawIrregular(mouse, rightButton, rightFace, FavoriteVisualState.HoverHint, false);
                        if (anchorBitmap.GetPixel(295, 25).A != 0)
                        {
                            ok = false; detail = "right irregular Alt hint spilled outside contour, mode=" + mode;
                        }
                    }
                }
            }
            catch (Exception ex) { ok = false; detail = ex.GetType().Name + ": " + ex.Message; }
            finally { Theme.Apply(false); }
            Check("favorite painter renders every state and reveal in light and dark themes", ok, detail);
            try
            {
                Theme.Apply(true);
                Check("V1 dark palette: muted brass resting, champagne only when engaged",
                    FavoriteVisual.RestLine == Color.FromArgb(194, 163, 110)
                    && FavoriteVisual.EngagedLine == Color.FromArgb(240, 209, 142)
                    && FavoriteVisual.StarFill == Color.FromArgb(210, 178, 116)
                    && FavoriteVisual.StarFacet == Color.FromArgb(241, 224, 180)
                    && FavoriteVisual.EngagedStar == Color.FromArgb(231, 200, 131)
                    && FavoriteVisual.EngagedFacet == Color.FromArgb(255, 241, 200)
                    && FavoriteVisual.HintColor == Color.FromArgb(215, 183, 122)
                    && FavoriteVisual.Glow == Color.FromArgb(214, 163, 92)
                    && FavoriteVisual.Tint == Color.FromArgb(214, 163, 92)
                    && FavoriteVisual.EngagedGlow == Color.FromArgb(240, 194, 110)
                    && FavoriteVisual.Ink == Color.FromArgb(38, 31, 21), "");
                Theme.Apply(false);
                Check("V1 light palette: luminous honey line/star and peach-apricot wash",
                    FavoriteVisual.RestLine == Color.FromArgb(221, 160, 51)
                    && FavoriteVisual.EngagedLine == Color.FromArgb(242, 163, 24)
                    && FavoriteVisual.StarFill == Color.FromArgb(255, 190, 61)
                    && FavoriteVisual.StarFacet == Color.FromArgb(255, 240, 176)
                    && FavoriteVisual.EngagedStar == Color.FromArgb(255, 202, 74)
                    && FavoriteVisual.EngagedFacet == Color.FromArgb(255, 248, 211)
                    && FavoriteVisual.HintColor == Color.FromArgb(217, 152, 39)
                    && FavoriteVisual.Glow == Color.FromArgb(255, 181, 46)
                    && FavoriteVisual.Tint == Color.FromArgb(255, 173, 92)
                    && FavoriteVisual.EngagedGlow == Color.FromArgb(255, 173, 36)
                    && FavoriteVisual.Ink == Color.FromArgb(166, 102, 13), "");

                RectangleF probeFace = new RectangleF(20f, 16f, 160f, 72f);
                using (Bitmap back = new Bitmap(200, 110, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (Bitmap front = new Bitmap(200, 110, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (Graphics gb = Graphics.FromImage(back))
                using (Graphics gf = Graphics.FromImage(front))
                using (GraphicsPath probePath = Theme.Rounded(probeFace, 10f))
                {
                    gb.Clear(Color.Transparent);
                    gf.Clear(Color.Transparent);
                    FavoriteVisual.DrawBackdrop(gb, probePath, probeFace, FavoriteVisualState.Resting);
                    FavoriteVisual.DrawForeground(gf, probePath, probeFace, FavoriteVisualState.Resting);
                    // The wash is translucent and never paints the opaque star; the foreground
                    // carries the solid marker. This is what lets labels sit above the wash.
                    Color washed = back.GetPixel(100, 58);
                    Color starArea = back.GetPixel(168, 28);
                    Color fgTextArea = front.GetPixel(100, 52);
                    Color fgStar = front.GetPixel(168, 28);
                    Check("V1 split painter: translucent wash underneath, opaque foreground marker only",
                        washed.A >= 50 && washed.A <= 70 && starArea.A >= 50 && starArea.A <= 80
                        && fgTextArea.A == 0 && fgStar.A >= 220,
                        "wash=" + washed.A + "/" + starArea.A + " front=" + fgTextArea.A + "/" + fgStar.A);
                }

                Theme.Apply(true);
                using (Bitmap back = new Bitmap(200, 110, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (Graphics gb = Graphics.FromImage(back))
                using (GraphicsPath probePath = Theme.Rounded(probeFace, 10f))
                {
                    gb.Clear(Color.Transparent);
                    FavoriteVisual.DrawBackdrop(gb, probePath, probeFace, FavoriteVisualState.Resting);
                    Color washed = back.GetPixel(100, 58);
                    Color starArea = back.GetPixel(168, 28);
                    Check("V1 dark resting wash stays near 9 percent and does not paint the star",
                        washed.A >= 18 && washed.A <= 26 && starArea.A >= 18 && starArea.A <= 26, "alpha=" + washed.A + "/" + starArea.A);
                }
                Check("V1 palette and split-layer probes execute", true, "");
            }
            catch (Exception ex) { Check("V1 palette and split-layer probes execute", false, ex.GetType().Name + ": " + ex.Message); }
            finally { Theme.Apply(false); }
            try
            {
                Cursor sparkle = FavoriteVisual.SparkleCursor;
                Check("favorite sparkle cursor can be created", sparkle != null && sparkle.Handle != IntPtr.Zero, "");
            }
            catch (Exception ex) { Check("favorite sparkle cursor can be created", false, ex.GetType().Name + ": " + ex.Message); }
        }

        private static void TestInterfaceTheme()
        {
            try
            {
                Theme.Apply(true);
                bool dark = Theme.Background.R == 12 && Theme.Background.G == 24 && Theme.Background.B == 33
                    && Theme.SidebarTop.R == 7 && Theme.SidebarTop.G == 18 && Theme.SidebarTop.B == 25
                    && Theme.Surface.R == 19 && Theme.Surface.G == 37 && Theme.Surface.B == 50
                    && Theme.SurfaceAlt.R == 29 && Theme.SurfaceAlt.G == 54 && Theme.SurfaceAlt.B == 70
                    && Theme.Field.R == 11 && Theme.Field.G == 24 && Theme.Field.B == 34
                    && Theme.TextPrimary.R == 242 && Theme.TextPrimary.G == 248 && Theme.TextPrimary.B == 247
                    && Theme.TextSecondary.R == 168 && Theme.TextSecondary.G == 193 && Theme.TextSecondary.B == 202
                    && Theme.TextTertiary.R == 122 && Theme.TextTertiary.G == 152 && Theme.TextTertiary.B == 165
                    && Theme.Accent.R == 78 && Theme.Accent.G == 217 && Theme.Accent.B == 196
                    && Theme.OnAccent.R == 5 && Theme.OnAccent.G == 43 && Theme.OnAccent.B == 41
                    && Theme.AccentSoft.R == 22 && Theme.AccentSoft.G == 61 && Theme.AccentSoft.B == 64
                    && Theme.NavActive.R == 23 && Theme.NavActive.G == 61 && Theme.NavActive.B == 64
                    && Theme.NavActiveIcon.R == 78 && Theme.NavActiveIcon.G == 217 && Theme.NavActiveIcon.B == 196
                    && Theme.Row.R == 21 && Theme.Row.G == 43 && Theme.Row.B == 56
                    && Theme.RowSelected.R == 23 && Theme.RowSelected.G == 59 && Theme.RowSelected.B == 62
                    && Theme.RowSelectedBorder.R == 46 && Theme.RowSelectedBorder.G == 117 && Theme.RowSelectedBorder.B == 109
                    && Theme.ToggleKnob.R == 243 && Theme.ToggleKnob.G == 251 && Theme.ToggleKnob.B == 249
                    && Theme.KeyBoundEdge.R == 73 && Theme.KeyBoundEdge.G == 189 && Theme.KeyBoundEdge.B == 178
                    && Theme.KeyBoundText.R == 209 && Theme.KeyBoundText.G == 245 && Theme.KeyBoundText.B == 239
                    && Theme.KeyBoundAction.R == 114 && Theme.KeyBoundAction.G == 227 && Theme.KeyBoundAction.B == 210
                    && Theme.Success.R == 98 && Theme.Success.G == 214 && Theme.Success.B == 162
                    && Theme.Warning.R == 242 && Theme.Warning.G == 198 && Theme.Warning.B == 108
                    && Theme.Danger.R == 255 && Theme.Danger.G == 143 && Theme.Danger.B == 159
                    && Theme.DangerSoft.R == 58 && Theme.DangerSoft.G == 32 && Theme.DangerSoft.B == 40
                    && Theme.SuccessSoft.R == 22 && Theme.SuccessSoft.G == 51 && Theme.SuccessSoft.B == 44
                    && Theme.WarningSoft.R == 58 && Theme.WarningSoft.G == 51 && Theme.WarningSoft.B == 32;
                Check("Tidal Obsidian palette: layered blue-ink surfaces, porcelain ink and sea-glass focus", dark, "");
                Check("bound key painter keeps name, action and edge on the dark calibrated roles",
                    KeyVisual.EdgeColor(false, true, false, false) == Theme.KeyBoundEdge
                    && KeyVisual.TextColor(false, true, false, false) == Theme.KeyBoundText
                    && KeyVisual.ActionColor(false, true, false, false) == Theme.KeyBoundAction, "");

                Label tokenLabel = Theme.MakeLine("palette token probe", Theme.Caption, Theme.TextPrimary, 0, 0, 180);
                Theme.Apply(false);
                Check("theme switch follows existing labels through the expanded role table",
                    tokenLabel.ForeColor.R == 18 && tokenLabel.ForeColor.G == 39 && tokenLabel.ForeColor.B == 48, "");
                tokenLabel.Dispose();
                bool light = Theme.Background.R == 234 && Theme.Background.G == 242 && Theme.Background.B == 244
                    && Theme.SidebarTop.R == 215 && Theme.SidebarTop.G == 231 && Theme.SidebarTop.B == 236
                    && Theme.Surface.R == 255 && Theme.Surface.G == 255 && Theme.Surface.B == 255
                    && Theme.SurfaceAlt.R == 227 && Theme.SurfaceAlt.G == 239 && Theme.SurfaceAlt.B == 242
                    && Theme.Field.R == 255 && Theme.Field.G == 255 && Theme.Field.B == 255
                    && Theme.TextPrimary.R == 18 && Theme.TextPrimary.G == 39 && Theme.TextPrimary.B == 48
                    && Theme.TextSecondary.R == 72 && Theme.TextSecondary.G == 99 && Theme.TextSecondary.B == 110
                    && Theme.TextTertiary.R == 113 && Theme.TextTertiary.G == 139 && Theme.TextTertiary.B == 150
                    && Theme.Accent.R == 8 && Theme.Accent.G == 127 && Theme.Accent.B == 117
                    && Theme.OnAccent.R == 255 && Theme.OnAccent.G == 255 && Theme.OnAccent.B == 255
                    && Theme.AccentSoft.R == 216 && Theme.AccentSoft.G == 241 && Theme.AccentSoft.B == 237
                    && Theme.NavActive.R == 8 && Theme.NavActive.G == 127 && Theme.NavActive.B == 117
                    && Theme.NavActiveText.R == 255 && Theme.NavActiveText.G == 255 && Theme.NavActiveText.B == 255
                    && Theme.Row.R == 247 && Theme.Row.G == 250 && Theme.Row.B == 251
                    && Theme.RowSelected.R == 223 && Theme.RowSelected.G == 242 && Theme.RowSelected.B == 238
                    && Theme.RowSelectedBorder.R == 117 && Theme.RowSelectedBorder.G == 197 && Theme.RowSelectedBorder.B == 186
                    && Theme.ToggleKnob.R == 255 && Theme.ToggleKnob.G == 255 && Theme.ToggleKnob.B == 255
                    && Theme.KeyBoundEdge.R == 85 && Theme.KeyBoundEdge.G == 183 && Theme.KeyBoundEdge.B == 171
                    && Theme.KeyBoundText.R == 11 && Theme.KeyBoundText.G == 94 && Theme.KeyBoundText.B == 91
                    && Theme.KeyBoundAction.R == 10 && Theme.KeyBoundAction.G == 129 && Theme.KeyBoundAction.B == 119
                    && Theme.Success.R == 10 && Theme.Success.G == 124 && Theme.Success.B == 89
                    && Theme.Warning.R == 152 && Theme.Warning.G == 91 && Theme.Warning.B == 8
                    && Theme.Danger.R == 185 && Theme.Danger.G == 56 && Theme.Danger.B == 72
                    && Theme.DangerSoft.R == 252 && Theme.DangerSoft.G == 235 && Theme.DangerSoft.B == 237
                    && Theme.SuccessSoft.R == 225 && Theme.SuccessSoft.G == 244 && Theme.SuccessSoft.B == 234
                    && Theme.WarningSoft.R == 255 && Theme.WarningSoft.G == 243 && Theme.WarningSoft.B == 217;
                Check("Morning Porcelain palette: mist surfaces, ink-teal copy and deep-pine focus", light, "");
                Check("bound key painter keeps name, action and edge on the light calibrated roles",
                    KeyVisual.EdgeColor(false, true, false, false) == Theme.KeyBoundEdge
                    && KeyVisual.TextColor(false, true, false, false) == Theme.KeyBoundText
                    && KeyVisual.ActionColor(false, true, false, false) == Theme.KeyBoundAction, "");
            }
            catch (Exception ex) { Check("Tidal Layers palette probes execute", false, ex.GetType().Name + ": " + ex.Message); }
            finally { Theme.Apply(false); }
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
