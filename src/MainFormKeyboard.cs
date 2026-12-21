using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// The keyboard section of the shortcut page. The board is part of the page
    /// itself now: the modifier keys are the filter (their selected state is drawn
    /// on the cap as a diagonal mask), the selected key narrows the list below,
    /// and the whole section folds away with an animated collapse.
    /// </summary>
    internal sealed partial class MainForm
    {
        private const string KeysHintFull = "Ctrl/Shift 多选 · 拖动主键搬运 · 拖动排序 · 双击编辑 · 右键更多";
        private const string KeysHintMedium = "拖动排序 · 双击编辑 · 右键更多";
        private const string KeysHintShort = "双击编辑 · 右键更多";

        private const int KeyboardFrames = 20;
        private const int MouseExpandMs = 260;
        private const int MouseCollapseMs = 220;
        private const int MouseRailMs = 140;

        private Panel _keyboardHost;
        private MKeyboardView _keyboard;
        private MKeyboardHeader _keyboardHeader;

        private float _keyboardProgress = 1f;
        private MotionHandle _keyboardAnim;
        private bool _keyboardExpanded = true;

        private MMousePad _mousePad;
        private bool _mousePadCollapsed;
        private float _mouseProgress;      // 0 = open card, 1 = card fully collapsed (zero width)
        private float _mouseRailProgress;  // 0 = rail hidden, 1 = rail fully extended
        private MotionHandle _mouseAnim;

        private bool _filterCaps;
        private bool _filterCtrl;
        private bool _filterAlt;
        private bool _filterShift;
        private bool _filterWin;
        private Keys _selectedKey = Keys.None;
        private readonly List<Keys> _selectedKeys = new List<Keys>();

        // ---- construction ----------------------------------------------------
        private void BuildKeyboardParts(Control page)
        {
            _keyboardHeader = new MKeyboardHeader();
            _keyboardHeader.Toggled += delegate { ToggleKeyboard(); };
            page.Controls.Add(_keyboardHeader);

            // Buffered so resizing the clipping host every animation frame never
            // flashes the background between the old and new keyboard height.
            _keyboardHost = new BufferedPanel();
            _keyboardHost.BackColor = Theme.Background;
            page.Controls.Add(_keyboardHost);

            _keyboard = new MKeyboardView();
            _keyboard.ModifierToggleRequested += delegate(KeyModifier modifier)
            {
                ToggleKeyboardFilter(modifier);
            };
            _keyboard.SelectionChanged += delegate { OnKeyboardSelectionChanged(); };
            _keyboard.KeyActivated += delegate { ActivateSelectedKey(); };
            _keyboard.KeyContextRequested += delegate { ShowKeyboardMenu(); };
            _keyboard.KeyDragDropped += delegate(Keys from, Keys to) { MoveKeyBindings(from, to); };
            // A cap dragged past the board edge can land on a mouse zone.
            _keyboard.ExternalDropTarget = delegate(Point screen)
            {
                return _mousePad != null && _mousePad.Visible
                    ? _mousePad.ZoneAtScreen(screen) : Keys.None;
            };
            _keyboard.KeyDragDroppedExternal += delegate(Keys from, Keys to) { MoveKeyBindings(from, to); };
            _keyboard.ExternalTargetChanged += delegate(Keys key)
            {
                if (_mousePad != null) _mousePad.SetDropTarget(key);
            };
            _keyboard.DragPointerMoved += delegate(DragGhostCard card, Point screen, bool outside)
            {
                if (_mousePad != null && _mousePad.Visible)
                    _mousePad.SetExternalDrag(card, screen, outside);
            };
            _keyboard.DragFinished += delegate
            {
                if (_mousePad != null) _mousePad.SetExternalDrag(null, Point.Empty, false);
            };
            _keyboardHost.Controls.Add(_keyboard);

            _mousePad = new MMousePad();
            // ... and a zone dragged past the card edge can land on a keycap.
            _mousePad.ExternalDropTarget = delegate(Point screen)
            {
                return _keyboard == null ? Keys.None : _keyboard.KeyAtScreen(screen);
            };
            _mousePad.ZoneDropped += delegate(Keys from, Keys to) { MoveKeyBindings(from, to); };
            _mousePad.ExternalTargetChanged += delegate(Keys key)
            {
                if (_keyboard != null) _keyboard.SetExternalDropKey(key);
            };
            _mousePad.DragPointerMoved += delegate(DragGhostCard card, Point screen, bool outside)
            {
                if (_keyboard != null) _keyboard.SetExternalDrag(card, screen, outside);
            };
            _mousePad.DragFinished += delegate
            {
                if (_keyboard != null) _keyboard.SetExternalDrag(null, Point.Empty, false);
            };
            _mousePad.ZoneClicked += delegate(Keys key) { SelectMouseZone(key, true); };
            _mousePad.ZoneContextRequested += delegate(Keys key)
            {
                SelectMouseZone(key, false);
                ShowKeyboardMenu();
            };
            _mousePad.ZoneActivated += delegate(Keys key)
            {
                SelectMouseZone(key, false);
                ActivateSelectedKey();
            };
            _mousePad.CollapseRequested += delegate(bool collapse)
            {
                StartMouseAnimation(collapse ? 1f : 0f);
            };
            page.Controls.Add(_mousePad);
        }

        /// <summary>
        /// Selects a mouse zone. A plain click toggles like a keycap; the context
        /// menu and the double-click path force the selection because they act on
        /// the zone the user just pointed at.
        /// </summary>
        private void SelectMouseZone(Keys key, bool toggle)
        {
            if (key == Keys.None) return;
            if (_keyboard != null) _keyboard.SetSelectedKey(Keys.None);
            _selectedKeys.Clear();
            _selectedKey = toggle && _selectedKey == key ? Keys.None : key;
            if (_selectedKey != Keys.None) _selectedKeys.Add(_selectedKey);
            RefreshList();
        }

        /// <summary>Height the board wants at this page width, capped so the list keeps room.</summary>
        private int KeyboardContentHeight(int pageWidth, int pageHeight, int headerTop)
        {
            int natural = (int)Math.Round(pageWidth
                * (double)KeyboardLayout.TotalHeight / KeyboardLayout.TotalWidth);
            int reserved = Theme.S(110);
            int available = pageHeight - headerTop - Theme.S(28) - Theme.S(12) - reserved;
            int height = Math.Min(natural, Math.Max(Theme.S(80), available));
            return Math.Max(Theme.S(60), height);
        }

        /// <summary>Positions header, clipped host and board; returns the section bottom.</summary>
        private int LayoutKeyboard(int headerTop, int width, int fullHeight)
        {
            if (_keyboardHeader == null || _keyboardHost == null || _keyboard == null) return headerTop;

            _keyboardHeader.SetBounds(0, headerTop, width, Theme.S(28));

            int visible = (int)Math.Round(fullHeight * _keyboardProgress);
            if (visible < 0) visible = 0;
            int hostTop = headerTop + Theme.S(28) + Theme.S(4);

            // The board keeps its full layout height but its window is only as tall
            // as the visible slice, so Windows clips the keycaps to the board's own
            // client area instead of relying on a parent window region. A parent
            // clip can lag behind during a resize and leak a row of numpad keys
            // over the list/mouse card below; self-clipping cannot.
            _keyboard.LayoutHeight = fullHeight;
            _keyboard.VerticalOffset = visible - fullHeight;
            _keyboard.RevealHeight = visible;
            _keyboard.SetBounds(0, 0, width, visible);
            _keyboardHost.SetBounds(0, hostTop, width, visible);
            _keyboardHeader.ChevronProgress = _keyboardProgress;
            return hostTop + visible;
        }

        // ---- collapse / expand ------------------------------------------------
        /// <summary>
        /// Collapse the mouse card to nothing, then let the 30px rail slide out;
        /// expanding runs the same sequence backwards. An interrupted toggle
        /// reverses from whichever stage the animation is currently in.
        /// </summary>
        private void StartMouseAnimation(float target)
        {
            if (_mouseAnim != null) { _mouseAnim.Cancel(); _mouseAnim = null; }
            if (target >= 0.5f) AnimateMouseCollapse();
            else AnimateMouseExpand();
        }

        private void AnimateMouseCollapse()
        {
            if (_mouseProgress < 0.999f)
            {
                float from = _mouseProgress;
                MotionHandle handle = Motion.Animate(from, 1f, MouseCollapseMs,
                    MotionEase.Soft,
                    ApplyMouseProgress,
                    delegate
                    {
                        ApplyMouseProgress(1f);
                        _mouseAnim = null;
                        AnimateMouseRail(true);
                    });
                if (!handle.Cancelled) _mouseAnim = handle;
                return;
            }
            if (_mouseRailProgress < 0.999f) AnimateMouseRail(true);
        }

        private void AnimateMouseExpand()
        {
            if (_mouseRailProgress > 0.001f)
            {
                AnimateMouseRail(false);
                return;
            }
            AnimateMouseCardExpand();
        }

        private void AnimateMouseCardExpand()
        {
            float from = _mouseProgress;
            if (from <= 0.001f)
            {
                ApplyMouseProgress(0f);
                return;
            }
            MotionHandle handle = Motion.Animate(from, 0f, MouseExpandMs,
                MotionEase.Soft,
                ApplyMouseProgress,
                delegate { ApplyMouseProgress(0f); _mouseAnim = null; });
            if (!handle.Cancelled) _mouseAnim = handle;
        }

        private void AnimateMouseRail(bool show)
        {
            float to = show ? 1f : 0f;
            float from = _mouseRailProgress;
            if (Math.Abs(to - from) < 0.0001f)
            {
                ApplyMouseRailProgress(to);
                if (!show) AnimateMouseCardExpand();
                return;
            }
            MotionHandle handle = Motion.Animate(from, to, MouseRailMs,
                MotionEase.Soft,
                ApplyMouseRailProgress,
                delegate
                {
                    ApplyMouseRailProgress(to);
                    _mouseAnim = null;
                    if (!show) AnimateMouseCardExpand();
                });
            if (!handle.Cancelled) _mouseAnim = handle;
        }

        private void ApplyMouseProgress(float progress)
        {
            if (IsDisposed) return;
            _mouseProgress = progress;
            bool collapsed = _mouseProgress >= 0.999f;
            if (collapsed != _mousePadCollapsed)
            {
                _mousePadCollapsed = collapsed;
                // A hidden card must not keep a filter that has no visible source.
                if (collapsed && MouseKeys.IsMouseKey(_selectedKey))
                {
                    _selectedKey = Keys.None;
                    _selectedKeys.Clear();
                    RefreshList();
                }
            }
            if (_mousePad != null) _mousePad.CollapseProgress = _mouseProgress;
            if (_shellReady) LayoutKeysPage();
        }

        private void ApplyMouseRailProgress(float progress)
        {
            if (IsDisposed) return;
            _mouseRailProgress = progress;
            if (_mousePad != null) _mousePad.RailProgress = _mouseRailProgress;
            if (_shellReady) LayoutKeysPage();
        }

        private void DisposeMouseAnimation()
        {
            if (_mouseAnim != null)
            {
                _mouseAnim.Cancel();
                _mouseAnim = null;
            }
        }

        // ---- keyboard collapse / expand ---------------------------------------
        private void ToggleKeyboard()
        {
            _keyboardExpanded = !_keyboardExpanded;
            float target = _keyboardExpanded ? 1f : 0f;
            if (_keyboardAnim != null) { _keyboardAnim.Cancel(); _keyboardAnim = null; }
            float from = _keyboardProgress;
            if (Math.Abs(target - from) < 0.0001f)
            {
                ApplyKeyboardProgress(target);
                return;
            }
            MotionHandle handle = Motion.AnimateFrames(from, target, KeyboardFrames,
                MotionEase.Soft,
                ApplyKeyboardProgress,
                delegate { ApplyKeyboardProgress(target); _keyboardAnim = null; });
            if (!handle.Cancelled) _keyboardAnim = handle;
        }

        private void ApplyKeyboardProgress(float progress)
        {
            if (IsDisposed) return;
            _keyboardProgress = progress;
            if (_keyboardHeader != null)
            {
                _keyboardHeader.ChevronProgress = _keyboardProgress;
                _keyboardHeader.Invalidate();
            }
            if (_shellReady) LayoutKeysPage();
        }

        private void DisposeKeyboardAnimation()
        {
            if (_keyboardAnim != null)
            {
                _keyboardAnim.Cancel();
                _keyboardAnim = null;
            }
        }

        // ---- filter ----------------------------------------------------------
        private bool HasKeyboardFilter
        {
            get { return _filterCaps || _filterCtrl || _filterAlt || _filterShift || _filterWin; }
        }

        private bool IsMultiKeySelection
        {
            get { return _selectedKeys.Count > 1; }
        }

        private bool HasKeyboardBindingSelection
        {
            get { return HasKeyboardFilter && _selectedKeys.Count > 0; }
        }

        private void ShowMultiKeyDeleteOnly()
        {
            ShowStatus("多选主键时只能删除快捷键", MInfoSeverity.Info);
        }

        private void ToggleKeyboardFilter(KeyModifier modifier)
        {
            switch (modifier)
            {
                case KeyModifier.Caps: _filterCaps = !_filterCaps; break;
                case KeyModifier.Ctrl: _filterCtrl = !_filterCtrl; break;
                case KeyModifier.Alt: _filterAlt = !_filterAlt; break;
                case KeyModifier.Shift: _filterShift = !_filterShift; break;
                case KeyModifier.Win: _filterWin = !_filterWin; break;
                default: return;
            }
            // Clicking a modifier is a new selection on the board, so the main key
            // picked before lets go — the same hand-off as clicking another key.
            // Keeping it made the two clicks behave differently for no reason.
            _selectedKey = Keys.None;
            _selectedKeys.Clear();
            if (_keyboard != null) _keyboard.SetSelectedKey(Keys.None);
            RefreshList();
        }

        private void ClearKeyboardFilter()
        {
            if (!HasKeyboardFilter) return;
            _filterCaps = false;
            _filterCtrl = false;
            _filterAlt = false;
            _filterShift = false;
            _filterWin = false;
            RefreshList();
        }

        private string KeyboardFilterText()
        {
            List<string> parts = new List<string>();
            if (_filterCaps) parts.Add("Caps Lock");
            if (_filterCtrl) parts.Add("Ctrl");
            if (_filterAlt) parts.Add("Alt");
            if (_filterShift) parts.Add("Shift");
            if (_filterWin) parts.Add("Win");
            if (parts.Count == 0) return "未选择修饰键";
            return string.Join(" + ", parts.ToArray());
        }

        private void OnKeyboardSelectionChanged()
        {
            if (_keyboard == null) return;
            IList<Keys> keys = _keyboard.SelectedKeys;
            bool same = keys.Count == _selectedKeys.Count;
            if (same)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    if (keys[i] != _selectedKeys[i]) { same = false; break; }
                }
            }
            if (same) return;
            _selectedKeys.Clear();
            for (int i = 0; i < keys.Count; i++) _selectedKeys.Add(keys[i]);
            _selectedKey = _selectedKeys.Count > 0 ? _selectedKeys[0] : Keys.None;
            RefreshList();
        }

        /// <summary>Pushes the current data/filter into the board; never refreshes the list.</summary>
        private void RefreshKeyboard()
        {
            if (_keyboard != null)
            {
                _keyboard.SetMappings(MappingList);
                _keyboard.SetFilter(_filterCaps, _filterCtrl, _filterAlt, _filterShift, _filterWin);
                _keyboard.SetSelectedKeys(_selectedKeys);
            }
            if (_mousePad != null)
            {
                _mousePad.SetMappings(MappingList);
                _mousePad.SetFilter(_filterCaps, _filterCtrl, _filterAlt, _filterShift, _filterWin);
                _mousePad.SelectedKey = _selectedKeys.Count == 1 ? _selectedKeys[0] : Keys.None;
            }
        }

        private void UpdateKeyboardSummary(int visibleCount)
        {
            if (_keyboardHeader == null) return;
            // While nothing is selected the board stays neutral on purpose, so the
            // header has to say how to mark it instead of showing a count.
            string text = HasKeyboardFilter
                ? KeyboardFilterText() + " · " + visibleCount + " 条"
                : "点选修饰键以标明主键";
            if (_selectedKeys.Count > 1) text += " · 主键 " + _selectedKeys.Count + " 个";
            else if (_selectedKey != Keys.None) text += " · 主键 " + KeyText.FormatKey(_selectedKey);
            _keyboardHeader.Summary = text;
            _keyboardHeader.ChevronProgress = _keyboardProgress;
            UpdateKeysHint();
        }

        /// <summary>
        /// Footer hint. The list supports multi-select and drag reordering, both
        /// surfaces open the editor on a double-click and both have a right-click
        /// menu, so one hint fits every state; only its width decides the form.
        /// </summary>
        private void UpdateKeysHint()
        {
            if (_hintLabel == null) return;
            int width = _hintLabel.Width > 0 ? _hintLabel.Width : Theme.S(400);
            if (Theme.Measure(KeysHintFull, Theme.Caption).Width <= width)
                _hintLabel.Text = KeysHintFull;
            else if (Theme.Measure(KeysHintMedium, Theme.Caption).Width <= width)
                _hintLabel.Text = KeysHintMedium;
            else
                _hintLabel.Text = KeysHintShort;
        }

        private void ClearKeyboardSelection()
        {
            if (_selectedKeys.Count == 0 && _selectedKey == Keys.None)
            {
                if (_keyboard != null) _keyboard.ClearSelection();
                return;
            }
            _selectedKey = Keys.None;
            _selectedKeys.Clear();
            if (_keyboard != null) _keyboard.SetSelectedKey(Keys.None);
            RefreshList();
        }

        // ---- editing ---------------------------------------------------------
        private MappingListItem KeyboardSelectedRow
        {
            get { return _list == null ? null : _list.SelectedItem as MappingListItem; }
        }

        /// <summary>All mappings on the selected key inside the current filter, in list order.</summary>
        private List<KeyMapping> MappingsOnSelectedKey()
        {
            return MappingsOnKey(_selectedKey);
        }

        /// <summary>All mappings on every selected main key inside the current filter.</summary>
        private List<KeyMapping> MappingsOnSelectedKeys()
        {
            List<KeyMapping> found = new List<KeyMapping>();
            for (int i = 0; i < _selectedKeys.Count; i++) found.AddRange(MappingsOnKey(_selectedKeys[i]));
            return found;
        }

        /// <summary>
        /// The only mapping on the selected key inside the current filter, or null
        /// when the key is empty or carries several combos.
        /// </summary>
        private KeyMapping SingleSelectedKeyMapping()
        {
            // Without a chord there is no "the" shortcut on this key: the neutral
            // overview only narrows the list, editing waits for a modifier.
            if (!HasKeyboardFilter) return null;
            if (IsMultiKeySelection) return null;
            List<KeyMapping> found = MappingsOnSelectedKey();
            return found.Count == 1 ? found[0] : null;
        }

        /// <summary>
        /// Double-click / Enter on a cap: open the editor for the shortcut sitting on
        /// that key. A key with several combos first asks which one to edit, so a
        /// double-click never guesses. An empty key in a chord starts a new shortcut
        /// on it, which is the fastest way to bind a key that carries nothing yet.
        /// </summary>
        private void ActivateSelectedKey()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            if (_selectedKey == Keys.None || !HasKeyboardFilter) return;
            List<KeyMapping> onKey = MappingsOnSelectedKey();
            if (onKey.Count == 0)
            {
                AddMappingForKey();
                return;
            }

            if (onKey.Count == 1)
            {
                EditMapping(onKey[0]);
                return;
            }

            MPopupMenu menu = new MPopupMenu();
            for (int i = 0; i < onKey.Count; i++)
            {
                KeyMapping mapping = onKey[i];
                menu.AddItem(mapping.TriggerText, mapping.ActionText,
                    delegate { EditMapping(mapping); });
            }
            menu.AddSeparator();
            menu.AddItem("新增到此主键…", "Ctrl+N", delegate { AddMappingForKey(); });
            menu.ShowAt(Cursor.Position);
        }

        private void AddMappingForKey()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            KeyMapping draft = new KeyMapping();
            // Only the Caps layer can be saved, so Caps is always pre-checked;
            // the modifier filters still pre-check the other chips.
            draft.Caps = true;
            draft.Ctrl = _filterCtrl;
            draft.Alt = _filterAlt;
            draft.Shift = _filterShift;
            draft.Win = _filterWin;
            draft.KeyCode = _selectedKey;
            draft.Action = "input.keys";
            // The trigger's modifier chips are pre-checked above, but the key
            // combination this action sends stays empty for the user to pick.
            draft.Param = "";
            draft.Note = "";
            AddMappingWithDraft(draft);
        }

        /// <summary>
        /// Drag-and-drop on the board: every shortcut sitting on <paramref name="from"/>
        /// inside the current chord moves onto <paramref name="to"/>. Kept as a plain
        /// model edit so the list, the board and the saved file stay one story.
        /// </summary>
        private void MoveKeyBindings(Keys from, Keys to)
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            if (from == Keys.None || to == Keys.None || from == to) return;

            List<KeyMapping> moving = MappingsOnKey(from);
            if (moving.Count == 0) return;

            List<KeyMapping> occupied = MappingsOnKey(to);
            if (occupied.Count > 0)
            {
                string message = "主键 " + KeyText.FormatKey(to) + " 已有 " + occupied.Count
                    + " 条相同组合，移动后将覆盖它们。是否继续？";
                if (!MDialog.Confirm(this, "移动快捷键", message)) return;
            }
            PushMappingUndo("移动快捷键");
            List<KeyMapping> mappings = MappingList;
            foreach (KeyMapping existing in occupied) mappings.Remove(existing);

            foreach (KeyMapping mapping in moving) mapping.KeyCode = to;

            _selectedKey = to;
            _selectedKeys.Clear();
            _selectedKeys.Add(to);
            SaveAndApply();
            RefreshList();
            ShowStatus("已把 " + moving.Count + " 条快捷键从 " + KeyText.FormatKey(from)
                + " 移到 " + KeyText.FormatKey(to), MInfoSeverity.Success);
        }

        /// <summary>Filtered mappings on one key; used by the drag handler.</summary>
        private List<KeyMapping> MappingsOnKey(Keys key)
        {
            List<KeyMapping> found = new List<KeyMapping>();
            if (key == Keys.None) return found;
            foreach (KeyMapping mapping in MappingList)
            {
                if (mapping == null) continue;
                if ((mapping.Key & (int)Keys.KeyCode) != ((int)key & (int)Keys.KeyCode)) continue;
                if (!KeyboardFilter.Matches(mapping, _filterCaps, _filterCtrl,
                    _filterAlt, _filterShift, _filterWin)) continue;
                found.Add(mapping);
            }
            return found;
        }

        /// <summary>True when the mapping key is one of the currently selected main keys.</summary>
        private bool IsSelectedMappingKey(int key)
        {
            int code = key & (int)Keys.KeyCode;
            for (int i = 0; i < _selectedKeys.Count; i++)
            {
                if (((int)_selectedKeys[i] & (int)Keys.KeyCode) == code) return true;
            }
            return false;
        }

        /// <summary>Enter / double-click on the board: edit the combo sitting on that key.</summary>
        private void EditSelectedKeyMapping()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            KeyMapping single = SingleSelectedKeyMapping();
            if (single != null)
            {
                EditMapping(single);
                return;
            }
            MappingListItem row = KeyboardSelectedRow;
            if (row != null) EditMapping(row.Mapping);
        }

        // Bindings copied from a key travel through here. Cut/copy/paste are just
        // model edits, so the clipboard survives page switches and list rebuilds.
        private List<KeyMapping> _keyClipboard;

        /// <summary>True when there is a chord key to read from or write to.</summary>
        private bool HasBindingTarget
        {
            get { return HasKeyboardFilter && _selectedKeys.Count == 1 && _selectedKey != Keys.None; }
        }

        private bool HasKeyClipboard
        {
            get { return _keyClipboard != null && _keyClipboard.Count > 0; }
        }

        /// <summary>Copies every shortcut on the selected key into the in-app clipboard.</summary>
        private void CopyKeyBindings()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            if (!HasBindingTarget)
            {
                ShowStatus("先在键盘上选一个主键，再复制", MInfoSeverity.Info);
                return;
            }
            List<KeyMapping> source = MappingsOnKey(_selectedKey);
            if (source.Count == 0)
            {
                ShowStatus(KeyText.FormatKey(_selectedKey) + " 上没有可复制的快捷键", MInfoSeverity.Info);
                return;
            }
            _keyClipboard = new List<KeyMapping>();
            foreach (KeyMapping mapping in source) _keyClipboard.Add(mapping.Clone());
            ShowStatus("已复制 " + source.Count + " 条快捷键（" + KeyText.FormatKey(_selectedKey) + "）",
                MInfoSeverity.Success);
        }

        /// <summary>Copies and removes the selected key's shortcuts.</summary>
        private void CutKeyBindings()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            if (!HasBindingTarget)
            {
                ShowStatus("先在键盘上选一个主键，再剪切", MInfoSeverity.Info);
                return;
            }
            List<KeyMapping> source = MappingsOnKey(_selectedKey);
            if (source.Count == 0)
            {
                ShowStatus(KeyText.FormatKey(_selectedKey) + " 上没有可剪切的快捷键", MInfoSeverity.Info);
                return;
            }
            _keyClipboard = new List<KeyMapping>();
            PushMappingUndo("剪切快捷键");
            foreach (KeyMapping mapping in source)
            {
                _keyClipboard.Add(mapping.Clone());
                MappingList.Remove(mapping);
            }
            Keys from = _selectedKey;
            SaveAndApply();
            RefreshList();
            ShowStatus("已剪切 " + source.Count + " 条快捷键（" + KeyText.FormatKey(from) + "）",
                MInfoSeverity.Success);
        }

        /// <summary>Deletes every shortcut on the selected chord; used by the Del command.</summary>
        private void DeleteKeyBindings()
        {
            if (!HasKeyboardBindingSelection)
            {
                ShowStatus("先在键盘上选一个主键，再删除", MInfoSeverity.Info);
                return;
            }
            List<KeyMapping> source = MappingsOnSelectedKeys();
            if (source.Count == 0)
            {
                if (_selectedKeys.Count == 1)
                    ShowStatus(KeyText.FormatKey(_selectedKey) + " 上没有可删除的快捷键", MInfoSeverity.Info);
                else
                    ShowStatus("选中的主键上没有可删除的快捷键", MInfoSeverity.Info);
                return;
            }
            string message = _selectedKeys.Count == 1
                ? "确定要删除 " + KeyText.FormatKey(_selectedKey) + " 上的 " + source.Count + " 条快捷键吗？"
                : "确定要删除 " + _selectedKeys.Count + " 个主键上的 " + source.Count + " 条快捷键吗？";
            if (!MDialog.Confirm(this, "删除快捷键", message)) return;

            PushMappingUndo("删除快捷键");
            foreach (KeyMapping mapping in source) MappingList.Remove(mapping);
            SaveAndApply();
            RefreshList();
            if (_selectedKeys.Count == 1)
                ShowStatus("已删除 " + source.Count + " 条快捷键（" + KeyText.FormatKey(_selectedKey) + "）",
                    MInfoSeverity.Info);
            else
                ShowStatus("已删除 " + _selectedKeys.Count + " 个主键上的 " + source.Count + " 条快捷键",
                    MInfoSeverity.Info);
        }

        /// <summary>Writes the clipboard onto the selected key, asking before overwriting.</summary>
        private void PasteKeyBindings()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            if (!HasKeyClipboard)
            {
                ShowStatus("剪贴板是空的", MInfoSeverity.Info);
                return;
            }
            if (!HasBindingTarget)
            {
                ShowStatus("先在键盘上选一个目标主键，再粘贴", MInfoSeverity.Info);
                return;
            }
            if (!_filterCaps)
            {
                ShowStatus("粘贴目标需要 Caps Lock 组合键", MInfoSeverity.Info);
                return;
            }

            Keys to = _selectedKey;
            List<KeyMapping> occupied = MappingsOnKey(to);
            if (occupied.Count > 0)
            {
                string message = "主键 " + KeyText.FormatKey(to) + " 已有 " + occupied.Count
                    + " 条相同组合，粘贴后将覆盖它们。是否继续？";
                if (!MDialog.Confirm(this, "粘贴快捷键", message)) return;
            }
            PushMappingUndo("粘贴快捷键");
            List<KeyMapping> mappings = MappingList;
            foreach (KeyMapping existing in occupied) mappings.Remove(existing);

            int pasted = 0;
            KeyMapping lastPasted = null;
            // The clipboard roams across chords: paste always lands in the chord
            // that is selected right now (Caps is the required prefix, the other
            // toggles come from the filter), not in the chord that was copied.
            foreach (KeyMapping clipboard in _keyClipboard)
            {
                KeyMapping copy = clipboard.Clone();
                copy.Id = Guid.NewGuid().ToString("N");
                copy.KeyCode = to;
                copy.Caps = true;
                copy.Ctrl = _filterCtrl;
                copy.Alt = _filterAlt;
                copy.Shift = _filterShift;
                copy.Win = _filterWin;
                mappings.Add(copy);
                lastPasted = copy;
                pasted++;
            }
            SaveAndApply();
            RefreshList();
            string target = lastPasted != null ? lastPasted.TriggerText : KeyText.FormatKey(to);
            ShowStatus("已把 " + pasted + " 条快捷键粘贴到 " + target, MInfoSeverity.Success);
        }

        // ---- row clipboard (list entries, not a chord) ----------------------

        private List<KeyMapping> _rowClipboard;
        // Where a cut block came from, so "cut then paste" puts the rows back where
        // they were instead of at the end. -1 means "paste after the selection".
        private int _rowPasteIndex = -1;

        private bool HasRowClipboard
        {
            get { return _rowClipboard != null && _rowClipboard.Count > 0; }
        }

        /// <summary>Copies every selected row so it can be pasted back as new rows.</summary>
        private void CopySelectedRows()
        {
            List<MappingListItem> rows = SelectedRows;
            if (rows.Count == 0)
            {
                ShowStatus("先选中要复制的快捷键", MInfoSeverity.Info);
                return;
            }
            List<KeyMapping> source = new List<KeyMapping>();
            foreach (MappingListItem row in rows) source.Add(row.Mapping);
            _rowClipboard = MappingClipboard.Copy(source);
            _rowPasteIndex = -1;
            ShowStatus("已复制 " + _rowClipboard.Count + " 条快捷键", MInfoSeverity.Success);
        }

        /// <summary>Copies the selected rows and removes them; undo brings them back.</summary>
        private void CutSelectedRows()
        {
            List<MappingListItem> rows = SelectedRows;
            if (rows.Count == 0)
            {
                ShowStatus("先选中要剪切的快捷键", MInfoSeverity.Info);
                return;
            }
            List<KeyMapping> source = new List<KeyMapping>();
            foreach (MappingListItem row in rows) source.Add(row.Mapping);
            PushMappingUndo("剪切快捷键");
            _rowClipboard = MappingClipboard.Copy(source);
            _rowPasteIndex = MappingClipboard.InsertIndex(MappingList, source[0]) - 1;
            foreach (KeyMapping mapping in source) MappingList.Remove(mapping);
            SaveAndApply();
            RefreshList();
            // RefreshList keeps a selection around; drop it so the next paste uses the
            // cut position rather than landing after an unrelated first row.
            if (_list != null)
            {
                _list.ClearSelection();
                UpdateListCount();
            }
            ShowStatus("已剪切 " + source.Count + " 条快捷键", MInfoSeverity.Success);
        }

        /// <summary>
        /// Pastes the row clipboard as new rows right after the last selected row (or
        /// at the end when nothing is selected). The pasted rows stay selected, and a
        /// duplicate chord is reported instead of silently shadowing the original.
        /// </summary>
        private void PasteRows()
        {
            if (!HasRowClipboard)
            {
                ShowStatus("剪贴板是空的", MInfoSeverity.Info);
                return;
            }
            // A selected row is an explicit paste target; without one, a cut block
            // returns to the place it was cut from.
            List<MappingListItem> rows = SelectedRows;
            KeyMapping anchor = rows.Count == 0 ? null : rows[rows.Count - 1].Mapping;
            int index;
            if (anchor != null) index = MappingClipboard.InsertIndex(MappingList, anchor);
            else if (_rowPasteIndex >= 0) index = Math.Min(_rowPasteIndex, MappingList.Count);
            else index = MappingList.Count;

            PushMappingUndo("粘贴快捷键");
            List<KeyMapping> pasted = MappingClipboard.PasteInto(MappingList, index, _rowClipboard);
            _rowPasteIndex = index + pasted.Count;
            SaveAndApply();
            RefreshList();
            int visible = SelectMappings(pasted);

            // Count duplicated chords even when the pasted row ends up in front of its
            // original: order decides which one fires, not whether they collide.
            int duplicated = 0;
            if (pasted.Count > 0)
            {
                HashSet<string> pastedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyMapping mapping in pasted) pastedIds.Add(mapping.Id);
                HashSet<string> others = new HashSet<string>(StringComparer.Ordinal);
                foreach (KeyMapping mapping in MappingList)
                {
                    if (mapping == null || pastedIds.Contains(mapping.Id)) continue;
                    if (!mapping.Enabled || mapping.Key == 0) continue;
                    others.Add(MappingConflicts.Signature(mapping));
                }
                foreach (KeyMapping mapping in pasted)
                {
                    if (mapping == null || !mapping.Enabled || mapping.Key == 0) continue;
                    if (others.Contains(MappingConflicts.Signature(mapping))) duplicated++;
                }
            }

            string message = "已粘贴 " + pasted.Count + " 条快捷键";
            if (visible == 0) message += "（被当前筛选隐藏，清空搜索即可看到）";
            if (duplicated > 0)
                message += "；其中 " + duplicated + " 条组合与已有快捷键重复，只有靠前的会触发";
            ShowStatus(message, duplicated > 0 ? MInfoSeverity.Warning : MInfoSeverity.Success);
        }

        /// <summary>
        /// Selects the rows of the given mappings when the current filter shows them.
        /// Returns how many were visible, so the caller can tell a hidden paste from a
        /// visible one.
        /// </summary>
        private int SelectMappings(List<KeyMapping> mappings)
        {
            if (_list == null || mappings == null || mappings.Count == 0) return 0;
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyMapping mapping in mappings)
            {
                if (mapping != null) ids.Add(mapping.Id);
            }
            List<int> indices = new List<int>();
            for (int i = 0; i < _list.Items.Count; i++)
            {
                MappingListItem row = _list.Items[i] as MappingListItem;
                if (row == null || !ids.Contains(row.Mapping.Id)) continue;
                indices.Add(i);
            }
            if (indices.Count == 0) return 0;
            _list.ApplySelection(indices, indices[0]);
            _list.EnsureVisible(indices[0]);
            UpdateListCount();
            return indices.Count;
        }

        private void ShowKeyboardMenu()
        {
            MPopupMenu menu = new MPopupMenu();
            if (IsMultiKeySelection)
            {
                List<KeyMapping> onKeys = MappingsOnSelectedKeys();
                menu.AddItem("新增到…", "Ctrl+N", delegate { }, false);
                menu.AddSeparator();
                menu.AddItem("删除选中的 " + _selectedKeys.Count + " 个主键上的 " + onKeys.Count + " 条快捷键…",
                    "Del", delegate { DeleteKeyBindings(); }, onKeys.Count > 0);
                menu.AddSeparator();
                menu.AddItem("剪切", "Ctrl+X", delegate { }, false);
                menu.AddItem("复制", "Ctrl+C", delegate { }, false);
                menu.AddItem("粘贴", "Ctrl+V", delegate { }, false);
                menu.ShowAt(Cursor.Position);
                return;
            }
            string keyName = _selectedKey == Keys.None ? "键位" : KeyText.FormatKey(_selectedKey);
            menu.AddItem("新增到 " + keyName, "Ctrl+N", delegate { AddMappingForKey(); });

            MappingListItem row = KeyboardSelectedRow;
            // Row actions only make sense for a concrete chord: in the neutral
            // overview the key is just the target of "新增到".
            if (row != null && HasKeyboardFilter)
            {
                menu.AddSeparator();
                menu.AddItem("编辑…", "Enter", delegate { EditMapping(row.Mapping); });
                menu.AddItem(row.Mapping.Enabled ? "停用" : "启用", "Space",
                    delegate { ToggleRow(row); });
                menu.AddItem("删除", "Del", delegate { DeleteRow(row); });
            }

            // Clipboard works per key, so it stays available even when the filter
            // narrowed the list down to nothing.
            if (HasBindingTarget)
            {
                menu.AddSeparator();
                bool hasSource = MappingsOnKey(_selectedKey).Count > 0;
                menu.AddItem("剪切", "Ctrl+X", delegate { CutKeyBindings(); }, hasSource);
                menu.AddItem("复制", "Ctrl+C", delegate { CopyKeyBindings(); }, hasSource);
                menu.AddItem("粘贴到 " + keyName, "Ctrl+V", delegate { PasteKeyBindings(); },
                    HasKeyClipboard);
            }
            menu.ShowAt(Cursor.Position);
        }
    }
}
