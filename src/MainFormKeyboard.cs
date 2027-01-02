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
        private const string KeysHintFull = "Ctrl/Shift 多选 · 点亮修饰键后 Alt+点击 收藏 · 拖动主键搬运 · 双击编辑 · 右键更多";
        private const string KeysHintMedium = "点亮修饰键后 Alt+点击 收藏 · 拖动排序 · 双击编辑 · 右键更多";
        private const string KeysHintShort = "Alt+点击收藏 · 右键更多";


        private Panel _keyboardHost;
        private MKeyboardView _keyboard;
        private MKeyboardHeader _keyboardHeader;

        private float _keyboardProgress = 1f;
        private MotionHandle _keyboardAnim;
        private bool _keyboardExpanded = true;

        private MMousePad _mousePad;
        private bool _mouseExpanded = true;
        private float _mouseProgress = 1f; // spring openness: 0 = docked rail, 1 = full card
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
            _keyboard.FavoriteToggleRequested += delegate(Keys key) { ToggleFavoriteKey(key); };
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
            // Keyboard and mouse now share one anatomy: a rounded raised card with
            // its title row inside and its content inset from every edge.
            _keyboard.Controls.Add(_keyboardHeader);
            _keyboardHeader.BringToFront();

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
            _mousePad.FavoriteToggleRequested += delegate(Keys key) { ToggleFavoriteKey(key); };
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
                // The logical target is authoritative; the event payload only
                // reflects the visual state and can be stale during a reversal.
                ToggleMouse();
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

        /// <summary>Height of the complete keyboard card (chrome plus caps), capped so the list keeps room.</summary>
        private int KeyboardContentHeight(int pageWidth, int pageHeight, int headerTop)
        {
            int padX = MKeyboardView.CardPaddingX;
            int naturalKeys = (int)Math.Round(Math.Max(1, pageWidth - padX * 2)
                * (double)KeyboardLayout.TotalHeight / KeyboardLayout.TotalWidth);
            int natural = MKeyboardView.CardContentTop + naturalKeys + MKeyboardView.CardPaddingBottom;
            int reserved = Theme.S(110);
            int available = pageHeight - headerTop - Theme.S(12) - reserved;
            int minimum = MKeyboardView.CardContentTop + Theme.S(80) + MKeyboardView.CardPaddingBottom;
            int height = Math.Min(natural, Math.Max(minimum, available));
            return Math.Max(MKeyboardView.CollapsedCardHeight, height);
        }

        /// <summary>
        /// Positions the single raised keyboard card and its embedded header, and
        /// returns the section bottom. Folding animates the whole card from its
        /// full height down to a compact title bar; rows are revealed top-down
        /// inside the padded viewport instead of spilling over the list below.
        /// </summary>
        private int LayoutKeyboard(int headerTop, int width, int fullHeight)
        {
            if (_keyboardHeader == null || _keyboardHost == null || _keyboard == null) return headerTop;

            int padX = MKeyboardView.CardPaddingX;
            int collapsed = MKeyboardView.CollapsedCardHeight;
            if (fullHeight < collapsed) fullHeight = collapsed;
            float frame = CardFoldMotion.Frame(_keyboardProgress);
            int visible = (int)Math.Round(collapsed + (fullHeight - collapsed) * frame);
            if (visible < collapsed) visible = collapsed;
            int settleLimit = collapsed + (int)Math.Ceiling((fullHeight - collapsed) * CardFoldMotion.MaxVisualOvershoot);
            if (visible > settleLimit) visible = settleLimit;

            // The title is a child of the board so its transparent surface is the
            // card itself (no island of page background above the rounded frame).
            _keyboardHeader.SetBounds(padX, MKeyboardView.CardPaddingTop,
                Math.Max(1, width - padX * 2), MKeyboardView.CardHeaderHeight);

            // Full-size geometry is kept so the caps stay at their final size while
            // the card unfolds. Rows are revealed from the top down inside the
            // padded viewport (not slid underneath the title), and the control's
            // own window clips painting at the rounded card edge.
            _keyboard.LayoutHeight = fullHeight;
            // Trailing content: caps keep their final geometry and descend by
            // a small amount toward the bottom fold while the frame leads.
            // The cached fold frame translates on whole pixels; use the same
            // step for live frames so the two paths never disagree by a pixel.
            _keyboard.VerticalOffset = (float)Math.Round(CardFoldMotion.KeyboardTrailDown(
                _keyboardProgress, Theme.SF(CardFoldMotion.KeyboardTrailLogical)));
            _keyboard.RevealHeight = visible;
            _keyboard.SetBounds(0, 0, width, visible);
            _keyboardHost.SetBounds(0, headerTop, width, visible);
            _keyboardHeader.ChevronProgress = frame;
            return headerTop + visible;
        }

        // ---- collapse / expand ------------------------------------------------
        /// <summary>
        /// Both surfaces share one real-time damped spring. Retargeting carries
        /// the current position and velocity into the new handle, so clicking
        /// mid-flight turns smoothly instead of jumping to an endpoint.
        /// </summary>
        private void ToggleMouse()
        {
            _mouseExpanded = !_mouseExpanded;
            AnimateMouseTo(_mouseExpanded ? 1f : 0f);
        }

        private void AnimateMouseTo(float target)
        {
            float initialVelocity = 0f;
            if (_mouseAnim != null)
            {
                if (!_mouseAnim.Cancelled) initialVelocity = _mouseAnim.SpringVelocity;
                _mouseAnim.Cancel();
                _mouseAnim = null;
            }
            if (_mousePad != null)
            {
                _mousePad.CancelDragForFold();
                _mousePad.FoldInteractive = false;
            }
            MotionHandle handle = Motion.AnimateSpring(_mouseProgress, target, initialVelocity,
                CardFoldSpring.DefaultOmega, CardFoldSpring.DefaultDamping,
                ApplyMouseProgress,
                delegate
                {
                    _mouseAnim = null;
                    ApplyMouseProgress(target, 0f);
                });
            if (!handle.Cancelled) _mouseAnim = handle;
        }

        private void ApplyMouseProgress(float progress, float springVelocity)
        {
            if (IsDisposed) return;
            _mouseProgress = progress;
            // A hidden card must not keep a filter that has no visible source.
            // Clear only when the fold has actually settled at the dock.
            if (!_mouseExpanded && _mouseAnim == null && MouseKeys.IsMouseKey(_selectedKey))
            {
                _selectedKey = Keys.None;
                _selectedKeys.Clear();
                RefreshList();
            }
            if (_mousePad != null)
            {
                _mousePad.Openness = CardFoldMotion.Frame(progress);
                _mousePad.FoldEnergy = CardFoldMotion.Energy(springVelocity);
                _mousePad.FoldInteractive = _mouseAnim == null && _mouseExpanded && _mouseProgress >= 0.9999f;
            }
            if (_shellReady) LayoutKeysAnimationFrame();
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
            AnimateKeyboardTo(_keyboardExpanded ? 1f : 0f);
        }

        private void AnimateKeyboardTo(float target)
        {
            float initialVelocity = 0f;
            if (_keyboardAnim != null)
            {
                if (!_keyboardAnim.Cancelled) initialVelocity = _keyboardAnim.SpringVelocity;
                _keyboardAnim.Cancel();
                _keyboardAnim = null;
            }
            bool willAnimate = Motion.AnimationsEnabled &&
                (Math.Abs(target - _keyboardProgress) >= 0.00005f || Math.Abs(initialVelocity) >= 0.0005f);
            if (_keyboard != null)
            {
                _keyboard.CancelDrag();
                _keyboard.FoldInteractive = false;
                if (willAnimate) _keyboard.BeginFoldTransition();
            }
            MotionHandle handle = Motion.AnimateSpring(_keyboardProgress, target, initialVelocity,
                CardFoldSpring.DefaultOmega, CardFoldSpring.DefaultDamping,
                ApplyKeyboardProgress,
                delegate
                {
                    _keyboardAnim = null;
                    ApplyKeyboardProgress(target, 0f);
                    if (_keyboard != null) _keyboard.EndFoldTransition();
                });
            if (!handle.Cancelled) _keyboardAnim = handle;
        }

        private void ApplyKeyboardProgress(float progress, float springVelocity)
        {
            if (IsDisposed) return;
            _keyboardProgress = progress;
            float shown = CardFoldMotion.Frame(progress);
            if (_keyboard != null)
            {
                _keyboard.FoldEnergy = CardFoldMotion.Energy(springVelocity);
                _keyboard.FoldVeil = CardFoldMotion.KeyboardVeil(progress);
                _keyboard.FoldInteractive = _keyboardAnim == null && _keyboardExpanded && progress >= 0.9999f;
            }
            if (_keyboardHeader != null)
            {
                _keyboardHeader.ChevronProgress = shown;
                _keyboardHeader.Invalidate();
            }
            if (_shellReady) LayoutKeysAnimationFrame();
        }

        private void DisposeKeyboardAnimation()
        {
            if (_keyboardAnim != null)
            {
                _keyboardAnim.Cancel();
                _keyboardAnim = null;
            }
            if (_keyboard != null) _keyboard.EndFoldTransition();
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

        private bool IsProtectedMapping(KeyMapping mapping)
        {
            return FavoriteKeys.IsProtected(mapping);
        }

        private bool AnyProtected(IEnumerable<KeyMapping> mappings)
        {
            return FavoriteKeys.AnyProtected(mappings);
        }

        private void ShowFavoriteProtected(string action, KeyMapping mapping)
        {
            string name = mapping == null ? "这条快捷键" : mapping.TriggerText;
            ShowStatus("已收藏组合「" + name + "」不能" + action
                + "；对该键的修改会同步到其他预设；取消收藏可停止同步", MInfoSeverity.Warning);
        }

        private void ShowFavoriteProtectedRows(string action)
        {
            ShowStatus("选中的内容包含已收藏的快捷键，不能" + action
                + "；请取消收藏再试", MInfoSeverity.Warning);
        }

        private void ShowFavoriteDestinationProtected(string action, Keys key)
        {
            ShowStatus("要新增到的组合（主键 " + KeyText.FormatKey(key & Keys.KeyCode)
                + "，沿用当前选中的修饰键）已收藏，不能" + action
                + "；请先取消收藏，或换一个普通组合", MInfoSeverity.Warning);
        }

        private bool FavoriteOnCurrentChord(Keys key)
        {
            return FavoriteKeys.HasFavoriteOnChord(MappingList, key, _filterCaps, _filterCtrl,
                _filterAlt, _filterShift, _filterWin);
        }

        /// <summary>The chord "新增到" would create always carries Caps plus the other selected chips.</summary>
        private bool FavoriteAtDraftTarget(Keys key)
        {
            return FavoriteKeys.HasFavoriteOnChord(MappingList, key, true, _filterCtrl,
                _filterAlt, _filterShift, _filterWin);
        }

        /// <summary>
        /// The only place a favourite is added or removed. Both the keyboard and
        /// the mouse card raise this after Alt+left-click. Eligibility is the exact
        /// chord marked for that main key, never a physical key on its own.
        /// </summary>
        private void ToggleFavoriteKey(Keys rawKey)
        {
            int canonical = FavoriteKeys.CanonicalKey(rawKey);
            if (canonical == 0) return;
            List<KeyMapping> mappings = MappingList;
            List<KeyMapping> chord = FavoriteKeys.EligibleOnChord(mappings, (Keys)canonical,
                _filterCaps, _filterCtrl, _filterAlt, _filterShift, _filterWin);
            if (chord.Count == 0)
            {
                if (!HasKeyboardFilter)
                    ShowStatus("先点亮修饰键，再尝试收藏吧", MInfoSeverity.Info);
                else
                    ShowStatus("当前选中的修饰键下，主键 " + KeyText.FormatKey((Keys)canonical)
                        + " 没有可收藏的动作", MInfoSeverity.Info);
                return;
            }
            bool before = false;
            foreach (KeyMapping mapping in chord) if (mapping.Favorite) { before = true; break; }
            // Snapshot first: the old record flags are part of every mapping clone, so
            // undo/redo restores the star and the shortcut as one coherent state.
            MappingSnapshot snapshot = CaptureMappings(before ? "取消收藏组合键" : "收藏组合键");
            bool now;
            if (!FavoriteKeys.ToggleChord(mappings, (Keys)canonical, _filterCaps, _filterCtrl,
                _filterAlt, _filterShift, _filterWin, out now)) return;
            PushMappingUndo(snapshot);
            SaveQuiet();
            RefreshList();
            string name = chord[0].TriggerText;
            ShowStatus((now ? "已收藏组合 " : "已取消收藏组合 ") + name
                + (now ? " · 触发键已锁定；对该键的修改会同步到其他预设；按住 Alt 点击再可取消收藏" : ""),
                now ? MInfoSeverity.Success : MInfoSeverity.Info);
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

            ShowKeyMappingChooser(onKey);
        }

        /// <summary>Lets the user pick one mapping when a key carries several shortcuts.</summary>
        private void ShowKeyMappingChooser(List<KeyMapping> onKey)
        {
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
            if (FavoriteAtDraftTarget(_selectedKey))
            {
                ShowFavoriteDestinationProtected("新增快捷键", _selectedKey);
                return;
            }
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
            // Only the selected chord moves. A favourite on another chord of the same
            // main key is unrelated; a favourite inside this moving/overwritten batch
            // refuses the whole operation before anything is altered.
            if (AnyProtected(moving))
            {
                ShowFavoriteProtectedRows("移动搬运");
                return;
            }

            List<KeyMapping> occupied = MappingsOnKey(to);
            if (AnyProtected(occupied))
            {
                ShowFavoriteProtectedRows("覆盖或移入");
                return;
            }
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
            if (_selectedKey == Keys.None || !HasKeyboardFilter) return;
            List<KeyMapping> onKey = MappingsOnSelectedKey();
            if (onKey.Count == 0) return;
            if (onKey.Count == 1) { EditMapping(onKey[0]); return; }
            ShowKeyMappingChooser(onKey);
        }

        /// <summary>Space on the selected key: flip every shortcut on that chord.</summary>
        private void ToggleSelectedKeyMappings()
        {
            if (IsMultiKeySelection) { ShowMultiKeyDeleteOnly(); return; }
            if (_selectedKey == Keys.None || !HasKeyboardFilter || _selectedKeys.Count != 1) return;
            List<KeyMapping> mappings = MappingsOnSelectedKey();
            if (mappings.Count == 0) return;
            bool allEnabled = true;
            for (int i = 0; i < mappings.Count; i++)
                if (!mappings[i].Enabled) { allEnabled = false; break; }
            SetEnabledTransactional(mappings, !allEnabled, allEnabled ? "停用快捷键" : "启用快捷键");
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
            foreach (KeyMapping mapping in source)
            {
                KeyMapping clip = mapping.Clone();
                clip.Favorite = false;
                _keyClipboard.Add(clip);
            }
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
            if (AnyProtected(source))
            {
                ShowFavoriteProtectedRows("剪切");
                return;
            }
            _keyClipboard = new List<KeyMapping>();
            PushMappingUndo("剪切快捷键");
            foreach (KeyMapping mapping in source)
            {
                KeyMapping clip = mapping.Clone();
                clip.Favorite = false;
                _keyClipboard.Add(clip);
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
            DeletePlan plan = PlanDeletion(source);
            string message = _selectedKeys.Count == 1
                ? "确定要删除 " + KeyText.FormatKey(_selectedKey) + " 上的 " + source.Count + " 条快捷键吗？"
                : "确定要删除 " + _selectedKeys.Count + " 个主键上的 " + source.Count + " 条快捷键吗？";
            message += FavoriteDeleteNotice(plan);
            if (!MDialog.Confirm(this, "删除快捷键", message)) return;
            ExecuteDeletion(plan, "删除快捷键");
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
            if (AnyProtected(occupied))
            {
                ShowFavoriteProtectedRows("粘贴覆盖");
                return;
            }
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
                copy.Favorite = false;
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
            if (AnyProtected(source))
            {
                ShowFavoriteProtectedRows("剪切");
                return;
            }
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
            // Row paste only appends copies beside the existing rows; it never replaces a
            // mapping. A copy of a favourite row therefore stays on that same protected
            // main key (and is protected too), while an ordinary copy stays ordinary.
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
                menu.AddItem("复制", "Ctrl+C", delegate { }, false);
                menu.AddItem("剪切", "Ctrl+X", delegate { }, false);
                menu.AddItem("粘贴", "Ctrl+V", delegate { }, false);
                menu.AddSeparator();
                menu.AddItem("删除选中的 " + _selectedKeys.Count + " 个主键上的 " + onKeys.Count + " 条快捷键…",
                    "Del", delegate { DeleteKeyBindings(); }, onKeys.Count > 0);
                menu.AddSeparator();
                menu.AddItem("新增到…", "Ctrl+N", delegate { }, false);
                menu.ShowAt(Cursor.Position);
                return;
            }
            string keyName = _selectedKey == Keys.None ? "键位" : KeyText.FormatKey(_selectedKey);
            bool draftLocked = FavoriteAtDraftTarget(_selectedKey);
            bool hasConcreteKey = HasKeyboardFilter && _selectedKeys.Count == 1 && _selectedKey != Keys.None;
            List<KeyMapping> chord = hasConcreteKey ? MappingsOnKey(_selectedKey) : new List<KeyMapping>();
            if (chord.Count > 0)
            {
                // Same action order as the shortcut-list context menu:
                // edit/toggle, clipboard, delete, then create.
                bool chordLocked = AnyProtected(chord);
                bool allEnabled = true;
                for (int i = 0; i < chord.Count; i++)
                    if (!chord[i].Enabled) { allEnabled = false; break; }
                menu.AddItem("编辑…", "Enter", delegate { EditSelectedKeyMapping(); });
                menu.AddItem(allEnabled ? "停用" : "启用", "Space",
                    delegate { ToggleSelectedKeyMappings(); });
                menu.AddSeparator();
                menu.AddItem("复制", "Ctrl+C", delegate { CopyKeyBindings(); });
                menu.AddItem("剪切", "Ctrl+X", delegate { CutKeyBindings(); }, !chordLocked);
                menu.AddItem("粘贴到 " + keyName, "Ctrl+V", delegate { PasteKeyBindings(); },
                    HasKeyClipboard && !chordLocked);
                menu.AddSeparator();
                menu.AddItem("删除", "Del", delegate { DeleteKeyBindings(); });
                if (chordLocked)
                {
                    menu.AddSeparator();
                    menu.AddItem("已收藏 · 编辑会同步到其他预设", "", delegate { }, false);
                }
                menu.AddSeparator();
                menu.AddItem("新增到 " + keyName, "Ctrl+N", delegate { AddMappingForKey(); }, !draftLocked);
            }
            else
            {
                menu.AddItem("新增到 " + keyName, "Ctrl+N", delegate { AddMappingForKey(); }, !draftLocked);
                if (hasConcreteKey)
                {
                    menu.AddSeparator();
                    menu.AddItem("复制", "Ctrl+C", delegate { CopyKeyBindings(); }, false);
                    menu.AddItem("剪切", "Ctrl+X", delegate { CutKeyBindings(); }, false);
                    menu.AddItem("粘贴到 " + keyName, "Ctrl+V", delegate { PasteKeyBindings(); },
                        HasKeyClipboard);
                }
            }
            menu.ShowAt(Cursor.Position);
        }
    }
}
