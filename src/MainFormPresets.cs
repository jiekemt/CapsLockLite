using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    // Shortcut presets: the global list (settings.Mappings) plus one list per
    // bound program. This part owns the page-level selector, the preset actions
    // and the "which list am I editing" answer that every other shortcut method
    // asks for through MappingList.
    internal sealed partial class MainForm
    {
        private const string PresetGlobalName = "全局（所有程序）";

        private ShortcutPreset _activePreset;
        private MButton _presetButton;
        private MButton _presetNewButton;
        private Label _presetHint;
        private Timer _presetWatch;

        // The selector menu is opened only by a right click on the display box.
        // It closes through the shared popup filter, owner deactivation or an action.
        private MPopupMenu _presetMenu;

        /// <summary>
        /// The list edits apply to: the preset the user is looking at, or the
        /// global list when 全局 is selected. The engine picks its own list per
        /// foreground program; this property is only about the editor.
        /// </summary>
        private List<KeyMapping> MappingList
        {
            get
            {
                if (_activePreset == null) return _settings.Mappings;
                if (_activePreset.Mappings == null) _activePreset.Mappings = new List<KeyMapping>();
                return _activePreset.Mappings;
            }
        }

        private void ReplaceMappingList(List<KeyMapping> replacement)
        {
            List<KeyMapping> target = MappingList;
            target.Clear();
            if (replacement != null) target.AddRange(replacement);
        }

        /// <summary>Bound count across the global list and every preset.</summary>
        private int BoundCountFor(Macro macro)
        {
            int bound = 0;
            List<List<KeyMapping>> lists = ShortcutSets.All(_settings);
            for (int i = 0; i < lists.Count; i++) bound += MacroLibrary.BoundCount(lists[i], macro);
            return bound;
        }

        // ---- preset bar ------------------------------------------------------
        // Hosted by the content header (top right) so the page body starts with
        // the search row, exactly like every other page.
        private void BuildPresetBar(Control host)
        {
            _presetButton = new MButton();
            _presetButton.Kind = MButtonKind.Secondary;
            _presetButton.Text = "预设：全局";
            _presetButton.Click += delegate
            {
                // A mouse click (or Enter/Space on the focused button) is the
                // primary action: cycle presets. Only the right-click gesture opens
                // the selector menu; hovering it never expands anything.
                CyclePresetFromButton();
            };
            _presetButton.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                // Right-click: the press dismisses the old menu via the shared
                // right-press filter, so that press never reaches MButton. Reopen on
                // the release directly. Clicks never come here because Click cycles.
                if (e.Button != MouseButtons.Right || !_presetButton.ClientRectangle.Contains(e.Location)) return;
                ShowPresetMenu();
            };
            host.Controls.Add(_presetButton);

            _presetNewButton = new MButton();
            _presetNewButton.Kind = MButtonKind.Subtle;
            _presetNewButton.Text = "新建预设";
            _presetNewButton.Click += delegate { CreatePreset(); };
            host.Controls.Add(_presetNewButton);

            _presetHint = Theme.MakeLabel("", Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(300),
                Theme.LineHeight(Theme.Caption));
            _presetHint.AutoEllipsis = true;
            host.Controls.Add(_presetHint);

            // A slow foreground watcher makes the feature visible: the hint tells
            // which preset the app in front would use right now.
            _presetWatch = new Timer();
            _presetWatch.Interval = 1500;
            _presetWatch.Tick += delegate { UpdatePresetHint(); };
            _presetWatch.Start();

            FormClosed += delegate
            {
                if (_presetWatch != null) _presetWatch.Dispose();
            };

            UpdatePresetBar();
        }

        /// <summary>
        /// Lays the selector out in the content header, right aligned: 预设 button,
        /// 新建预设 next to it, foreground hint underneath. The layout gives the
        /// title/subtitle a smaller width on this page (LayoutContent reserves it).
        /// </summary>
        private void LayoutPresetBar(int width, int pad)
        {
            if (_presetButton == null || _presetButton.IsDisposed) return;
            int ctrl = Theme.S(Theme.CtrlHeight);
            int buttonWidth = Theme.S(200);
            int newWidth = Theme.S(88);
            int right = Math.Max(pad, width - pad);
            int rowY = Theme.S(26);
            _presetNewButton.SetBounds(right - newWidth, rowY, newWidth, ctrl);
            _presetButton.SetBounds(right - newWidth - Theme.S(8) - buttonWidth, rowY, buttonWidth, ctrl);
            int hintWidth = Theme.S(300);
            // Never hand a label a hard-coded height: anything shorter than the
            // measured line clips the descenders of g/p/q/y (CapsLockLite.exe).
            _presetHint.SetBounds(right - hintWidth, rowY + ctrl + Theme.S(6), hintWidth,
                Theme.LineHeight(Theme.Caption));
            _presetHint.TextAlign = ContentAlignment.MiddleRight;
            UpdatePresetBar();
        }

        /// <summary>The selector is a shortcuts-page control; other pages reclaim the space.</summary>
        private void UpdatePresetBarVisibility()
        {
            bool visible = _currentPage == "keys";
            if (_presetButton != null) _presetButton.Visible = visible;
            if (_presetNewButton != null) _presetNewButton.Visible = visible;
            if (_presetHint != null) _presetHint.Visible = visible;
            if (!visible && _presetMenu != null && !_presetMenu.IsDisposed) _presetMenu.Close();
        }

        private void UpdatePresetBar()
        {
            if (_presetButton == null) return;
            _presetButton.Text = _activePreset == null
                ? "预设：全局"
                : "预设：" + (_activePreset.Name.Length > 0 ? _activePreset.Name : "未命名");
            UpdatePresetHint();
        }

        private void UpdatePresetHint()
        {
            if (_presetHint == null || _presetButton == null || _presetButton.IsDisposed) return;
            string foreground = ForegroundApp.CurrentProcessName();
            string text;
            if (foreground.Length == 0)
            {
                text = _activePreset != null && !_activePreset.Bound
                    ? "这个预设还没绑定程序"
                    : "识别前台程序，自动切换到对应预设";
            }
            else
            {
                ShortcutPreset match = ShortcutSets.FindByProcess(_settings, foreground);
                text = "前台 " + foreground + ".exe · 使用" + (match == null ? "全局快捷键" : "预设「" + match.Name + "」");
            }
            if (_presetHint.Text != text) _presetHint.Text = text;
        }

        // ---- preset menu / actions ------------------------------------------
        /// <summary>
        /// Primary action of the preset box: advance 全局 → configured presets in
        /// menu order → 全局. Clicking never opens the popup and never schedules one.
        /// </summary>
        private void CyclePresetFromButton()
        {
            List<ShortcutPreset> cycle = new List<ShortcutPreset>();
            if (_settings != null && _settings.Presets != null)
            {
                for (int i = 0; i < _settings.Presets.Count; i++)
                {
                    if (_settings.Presets[i] != null) cycle.Add(_settings.Presets[i]);
                }
            }

            ShortcutPreset next = null;
            if (cycle.Count > 0)
            {
                int current = cycle.IndexOf(_activePreset);
                if (current < 0) next = cycle[0];
                else if (current + 1 < cycle.Count) next = cycle[current + 1];
                // Last preset advances to null, i.e. the global list.
            }
            SelectPreset(next);
        }

        /// <summary>
        /// Opens the selector only from an explicit right click. The shared popup
        /// filter closes an open selector on the next outside press; clicking the
        /// selector with the left button closes it there and delivers the same
        /// completed click to the button, which cycles once without reopening.
        /// </summary>
        private void ShowPresetMenu()
        {
            if (_presetMenu != null && !_presetMenu.IsDisposed) return;
            List<ShortcutPreset> presets = _settings.Presets;
            if (presets == null) return;

            MPopupMenu menu = new MPopupMenu();
            menu.AddItem(PresetGlobalName, "默认", _activePreset == null,
                delegate { SelectPreset(null); });
            if (presets.Count > 0) menu.AddSeparator();
            for (int i = 0; i < presets.Count; i++)
            {
                ShortcutPreset preset = presets[i];
                if (preset == null) continue;
                ShortcutPreset captured = preset;
                string name = preset.Name.Length > 0 ? preset.Name : "未命名预设";
                if (!preset.Bound) name += "（未绑定程序）";
                menu.AddItem(name, PresetBindingSummary(preset),
                    ReferenceEquals(preset, _activePreset), delegate { SelectPreset(captured); });
            }

            menu.AddSeparator();
            //menu.AddItem("新建预设（复制全局快捷键）", "", delegate { CreatePreset(); });
            if (_activePreset != null)
            {
                menu.AddItem("重命名预设…", "", delegate { RenamePreset(_activePreset); });
                menu.AddItem("绑定程序…", "", delegate { BindPreset(_activePreset); });
                menu.AddItem("删除预设", "", delegate { DeletePreset(_activePreset); });
            }
            menu.FormClosed += delegate
            {
                if (ReferenceEquals(_presetMenu, menu)) _presetMenu = null;
            };
            _presetMenu = menu;
            menu.ShowBelow(_presetButton, false);
        }

        private void SelectPreset(ShortcutPreset preset)
        {
            if (ReferenceEquals(preset, _activePreset))
            {
                UpdatePresetBar();
                return;
            }
            _activePreset = preset;
            // Undo snapshots point at the previous preset's rows; keeping them
            // would let 撤回 restore rows the user is not looking at.
            ClearMappingHistory();
            _selectedKey = Keys.None;
            _selectedKeys.Clear();
            RefreshList();
            RefreshKeyboard();
            UpdatePresetBar();
            if (preset != null && !preset.Bound)
                ShowStatus("这个预设还没绑定程序，点「预设」菜单里的「绑定程序…」选择一个或多个程序", MInfoSeverity.Info);
        }

        /// <summary>Compact right-hand label for a preset row in the drop-down.</summary>
        private static string PresetBindingSummary(ShortcutPreset preset)
        {
            if (preset == null || preset.Processes == null || preset.Processes.Count == 0) return "";
            string first = preset.Processes[0] + ".exe";
            return preset.Processes.Count == 1 ? first : first + " 等 " + preset.Processes.Count + " 个";
        }

        private static int IndexOfProcess(IList<string> processes, string wanted)
        {
            if (processes == null || wanted == null) return -1;
            for (int i = 0; i < processes.Count; i++)
            {
                if (string.Equals(processes[i], wanted, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        /// <summary>
        /// Renames the preset without changing its bindings, shortcuts or id.
        /// Names only identify a preset in the selector/menu; duplicates are allowed.
        /// </summary>
        private void RenamePreset(ShortcutPreset preset)
        {
            if (preset == null || _settings.Presets == null
                || !_settings.Presets.Contains(preset)) return;
            using (PresetRenameForm form = new PresetRenameForm(preset.Name))
            {
                if (form.ShowDialog(this) != DialogResult.OK) return;
                string name = form.ResultName;
                if (string.IsNullOrEmpty(name) || name == preset.Name) return;
                preset.Name = name;
            }
            SaveAndApply();
            UpdatePresetBar();
            ShowStatus("已重命名预设为「" + preset.Name + "」", MInfoSeverity.Success);
        }

        private void CreatePreset()
        {
            if (_settings.Presets == null) _settings.Presets = new List<ShortcutPreset>();
            if (_settings.Presets.Count >= 50)
            {
                ShowStatus("预设最多 50 个，请先删除不用的预设", MInfoSeverity.Warning);
                return;
            }

            ShortcutPreset preset = new ShortcutPreset();
            preset.Name = "新预设";
            // Rule: a new preset starts as a copy of the global shortcuts and with
            // no program bound, so the user chooses which apps share it.
            for (int i = 0; i < _settings.Mappings.Count; i++)
            {
                KeyMapping mapping = _settings.Mappings[i];
                if (mapping != null) preset.Mappings.Add(mapping.Clone());
            }
            // Clone above copied each global shortcut together with its own Favorite
            // flag. Those records now belong to the preset, so pin changes there never
            // affect the global list or any other preset.
            _settings.Presets.Add(preset);
            _activePreset = preset;
            ClearMappingHistory();
            _selectedKey = Keys.None;
            _selectedKeys.Clear();

            using (ProgramPickerForm picker = new ProgramPickerForm(_settings, preset.Id))
            {
                if (picker.ShowDialog(this) == DialogResult.OK && picker.ProcessNames.Count > 0)
                {
                    preset.Processes = new List<string>(picker.ProcessNames);
                    preset.Process = preset.Processes[0];
                    preset.Name = preset.Processes[0];
                }
            }
            SaveAndApply();
            RefreshList();
            RefreshKeyboard();
            UpdatePresetBar();
            if (preset.Bound)
                ShowStatus("已新建预设「" + preset.Name + "」，快捷键复制自全局；打开绑定程序时自动切换",
                    MInfoSeverity.Success);
            else
                ShowStatus("已新建预设，快捷键复制自全局；还没有绑定程序，可随时在预设菜单里绑定",
                    MInfoSeverity.Info);
        }

        private void BindPreset(ShortcutPreset preset)
        {
            if (preset == null) return;
            using (ProgramPickerForm picker = new ProgramPickerForm(_settings, preset.Id, preset.Processes))
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                // Keep existing bindings in their order; newly chosen processes
                // follow in the picker's display order.
                List<string> ordered = new List<string>();
                if (preset.Processes != null)
                {
                    for (int i = 0; i < preset.Processes.Count; i++)
                    {
                        if (IndexOfProcess(picker.ProcessNames, preset.Processes[i]) >= 0
                            && IndexOfProcess(ordered, preset.Processes[i]) < 0) ordered.Add(preset.Processes[i]);
                    }
                }
                for (int i = 0; i < picker.ProcessNames.Count; i++)
                {
                    string process = picker.ProcessNames[i];
                    if (IndexOfProcess(ordered, process) < 0) ordered.Add(process);
                }
                ApplyPresetProcesses(preset, ordered);
            }
        }

        /// <summary>Removes one program from a preset without touching its other bindings.</summary>
        private static void RemovePresetBinding(ShortcutPreset preset, string process)
        {
            if (preset == null || preset.Processes == null) return;
            List<string> remaining = new List<string>();
            for (int i = 0; i < preset.Processes.Count; i++)
            {
                if (!string.Equals(preset.Processes[i], process, StringComparison.OrdinalIgnoreCase))
                    remaining.Add(preset.Processes[i]);
            }
            preset.Processes = remaining;
            preset.Process = remaining.Count > 0 ? remaining[0] : "";
        }

        private void ApplyPresetProcesses(ShortcutPreset preset, IList<string> processes)
        {
            if (preset == null || processes == null) return;
            List<string> chosen = new List<string>();
            for (int i = 0; i < processes.Count; i++)
            {
                string process = ConfigStore.NormalizeProcessName(processes[i]);
                if (process.Length > 0 && IndexOfProcess(chosen, process) < 0) chosen.Add(process);
            }
            if (chosen.Count == 0) return;

            // A program still belongs to at most one preset. Gather every cross-preset
            // conflict first; cancelling one confirmation leaves all presets untouched.
            string conflicts = "";
            for (int i = 0; i < chosen.Count; i++)
            {
                ShortcutPreset owner = ShortcutSets.FindByProcess(_settings, chosen[i]);
                if (owner == null || ReferenceEquals(owner, preset)) continue;
                conflicts += "· " + chosen[i] + ".exe  →  预设「" + owner.Name + "」\r\n";
            }
            if (conflicts.Length > 0)
            {
                string ask = "以下程序已经绑定在其他预设上：\r\n\r\n" + conflicts + "\r\n"
                    + "要把这些程序改绑到「" + preset.Name + "」吗？原预设的快捷键会保留，只是不再绑定这些程序。";
                if (!MDialog.Confirm(this, "更换绑定程序", ask, "改绑", "取消")) return;
                for (int i = 0; i < chosen.Count; i++)
                {
                    ShortcutPreset owner = ShortcutSets.FindByProcess(_settings, chosen[i]);
                    if (owner != null && !ReferenceEquals(owner, preset)) RemovePresetBinding(owner, chosen[i]);
                }
            }

            List<string> previous = preset.Processes == null ? new List<string>() : new List<string>(preset.Processes);
            string oldFirst = previous.Count > 0 ? previous[0] : "";
            bool wasBound = previous.Count > 0;
            bool defaultName = !wasBound
                || string.Equals(preset.Name, oldFirst, StringComparison.OrdinalIgnoreCase)
                || preset.Name == "新预设" || preset.Name == "未命名预设";
            preset.Processes = chosen;
            preset.Process = chosen[0];
            if (defaultName)
            {
                // Adding another program to an auto-named preset keeps its existing
                // name while the old first program is still bound. Removing/replacing
                // that program lets the name follow the new first one.
                bool keepOldAutoName = wasBound
                    && string.Equals(preset.Name, oldFirst, StringComparison.OrdinalIgnoreCase)
                    && IndexOfProcess(chosen, oldFirst) >= 0;
                if (!keepOldAutoName) preset.Name = chosen[0];
            }

            SaveAndApply();
            RefreshList();
            UpdatePresetBar();
            if (chosen.Count == 1)
                ShowStatus((wasBound ? "已更新绑定：" : "已绑定：") + chosen[0] + ".exe", MInfoSeverity.Success);
            else
                ShowStatus((wasBound ? "已更新绑定：" : "已绑定：") + "共 " + chosen.Count + " 个程序", MInfoSeverity.Success);
        }

        private void DeletePreset(ShortcutPreset preset)
        {
            if (preset == null || _settings.Presets == null) return;
            string name = preset.Name.Length > 0 ? preset.Name : "未命名预设";
            int localFavorites = FavoriteKeys.CountProtected(preset.Mappings);
            string message = "确定要删除预设「" + name + "」吗？\r\n\r\n"
                + "本次删除包含 " + preset.Mappings.Count + " 条快捷键。";
            if (localFavorites > 0)
                message += "\r\n\r\n其中有 " + localFavorites + " 条收藏键；这次删除不会同步。";
            if (!MDialog.Confirm(this, "删除预设", message, "删除", "取消", MDialogKind.Warning)) return;
            if (!FavoriteLinks.RemovePresetLocally(_settings, preset)) return;
            if (ReferenceEquals(preset, _activePreset))
            {
                _activePreset = null;
                ClearMappingHistory();
            }
            SaveAndApply();
            RefreshList();
            RefreshKeyboard();
            UpdatePresetBar();
            ShowStatus("已删除预设「" + name + "」", MInfoSeverity.Info);
        }

        /// <summary>
        /// Import replaces the whole settings object, presets included. The
        /// selector has to fall back to 全局 or it would keep pointing at a preset
        /// object that is no longer in the new configuration.
        /// </summary>
        private void ResetPresetState()
        {
            _activePreset = null;
            if (_presetButton != null) UpdatePresetBar();
        }
    }
}
