using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Large selectable phase card used by the high-order macro editor.</summary>
    internal sealed class MacroPhaseCard : Control, IThemeAware
    {
        private readonly string _number;
        private readonly string _title;
        private readonly string _description;
        private int _stepCount;
        private bool _selected;
        private bool _hover;

        public int PhaseIndex { get; private set; }

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        public int StepCount
        {
            get { return _stepCount; }
            set { if (_stepCount != value) { _stepCount = value; Invalidate(); } }
        }

        public MacroPhaseCard(int phaseIndex, string number, string title, string description)
        {
            PhaseIndex = phaseIndex;
            _number = number;
            _title = title;
            _description = description;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Background;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public void ApplyPalette() { Invalidate(); }

        /// <summary>
        /// Height needed by the card for this width. The one-line caption used to
        /// ellipsize as soon as its DPI-scaled text was wider than the card; growing
        /// the card keeps the whole explanation readable instead.
        /// </summary>
        public int MeasureHeight(int width)
        {
            int textW = Math.Max(1, width - Theme.S(20) - Theme.S(18));
            int textH = Theme.BlockHeight(_description, Theme.Caption, textW);
            return Math.Max(Theme.S(92), Theme.S(57) + textH + Theme.S(8));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Enter || key == Keys.Space) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Theme.SF(Theme.RadiusCard);
            Theme.FillRound(g, r, radius, _selected ? Theme.AccentSoft : (_hover ? Theme.SurfaceHover : Theme.Surface));
            Theme.StrokeRound(g, r, radius, _selected ? Theme.Accent : Theme.Stroke, _selected ? 1.5f : 1f);
            if (Focused && ShowFocusCues)
                Theme.StrokeRound(g, new RectangleF(Theme.SF(3f), Theme.SF(3f), Width - Theme.SF(6f), Height - Theme.SF(6f)),
                    Math.Max(1f, radius - 1f), Theme.Alpha(Theme.Accent, 90), 1f);

            int left = Theme.S(20);
            int right = Width - Theme.S(18);
            int top = Theme.S(10);
            int rowHeight = Theme.S(36);
            TextRenderer.DrawText(g, _number, Theme.CaptionStrong,
                new Rectangle(left, top, Theme.S(28), rowHeight),
                _selected ? Theme.Accent : Theme.TextTertiary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, _title, Theme.Title,
                new Rectangle(left + Theme.S(34), top, Theme.S(180), rowHeight),
                Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, _stepCount + " 个步骤", Theme.CaptionStrong,
                new Rectangle(right - Theme.S(110), top, Theme.S(110), rowHeight),
                _selected ? Theme.Accent : Theme.TextTertiary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix);

            int lineY = Theme.S(53);
            using (Pen line = new Pen(_selected ? Theme.AccentBorder : Theme.Stroke))
                g.DrawLine(line, left, lineY, right, lineY);

            int descTop = Theme.S(57);
            TextRenderer.DrawText(g, _description, Theme.Caption,
                new Rectangle(left, descTop, Math.Max(1, right - left),
                    Math.Max(1, Height - descTop - Theme.S(8))),
                _selected ? Theme.TextSecondary : Theme.TextTertiary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak |
                TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (_selected) using (SolidBrush dot = new SolidBrush(Theme.Accent))
                g.FillEllipse(dot, right - Theme.S(6), Theme.S(68), Theme.S(6), Theme.S(6));
        }
    }

    /// <summary>
    /// Unified macro editor. Standard macros use one flat step list; high-order
    /// macros reuse the same list across 按下 / 按住 / 抬起 phases. The list owns
    /// the visual order, so every switch or drag is written back before saving.
    /// </summary>
    internal sealed class MacroEditorForm : MotionForm
    {
        private static List<MacroStep> _clipboard = new List<MacroStep>();
        private const int StepHistoryLimit = 50;
        private const int PhasePress = 0;
        private const int PhaseHold = 1;
        private const int PhaseRelease = 2;

        private sealed class StepSnapshot
        {
            public List<MacroStep> Steps;
            public string Label;
        }

        private readonly List<StepSnapshot> _stepUndo = new List<StepSnapshot>();
        private readonly List<StepSnapshot> _stepRedo = new List<StepSnapshot>();
        private readonly Macro _draft;
        private readonly Macro _original;
        private readonly IList<Macro> _allMacros;
        private readonly bool _isHighOrder;
        private int _activePhase;
        private readonly List<MacroPhaseCard> _phaseCards = new List<MacroPhaseCard>();

        private Label _nameLabel, _noteLabel, _restoreLabel, _stepsTitle;
        private Label _stepCount, _stepHint, _footerHint;
        private MTextBox _nameBox, _noteBox;
        private MToggle _restoreToggle;
        private MListView _steps;
        private MCard _infoCard, _stepsCard;
        private MButton _addAction, _cancel, _save;
        private int _separatorY;

        public Macro Result { get; private set; }

        public MacroEditorForm(Macro macro, IList<Macro> allMacros)
            : this(macro, allMacros, macro == null)
        {
        }

        public MacroEditorForm(Macro macro, IList<Macro> allMacros, bool isNew)
        {
            _original = macro;
            _draft = macro == null ? new Macro() : macro.Clone();
            _allMacros = allMacros ?? new List<Macro>();
            _isHighOrder = _draft.IsHighOrder;
            if (_isHighOrder)
            {
                if (PhaseSteps(PhasePress).Count > 0) _activePhase = PhasePress;
                else if (PhaseSteps(PhaseHold).Count > 0) _activePhase = PhaseHold;
                else if (PhaseSteps(PhaseRelease).Count > 0) _activePhase = PhaseRelease;
            }

            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Body;
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            string kind = _isHighOrder ? "高阶宏" : "标准宏";
            Text = (isNew ? "新建" : "编辑") + kind;
            ClientSize = new Size(Theme.S(1350), Theme.S(960));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            int top = Theme.DialogHeader(this, Text, _isHighOrder
                ? "利用一次按键的三种状态依次执行三段脚本。脚本内容为空则不执行任何操作。"
                : "按顺序执行；每一步可设执行结束等待延迟与执行次数，列表可拖动排序。");
            int pad = Theme.S(Theme.PagePadding);
            int width = ClientSize.Width - pad * 2;

            _infoCard = new MCard();
            Controls.Add(_infoCard);
            _nameLabel = Theme.MakeLabel("名称", Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(64), Theme.S(28));
            _infoCard.Controls.Add(_nameLabel);
            _nameBox = new MTextBox();
            _nameBox.AutoSelectOnFocus = false;
            _nameBox.Cue = _isHighOrder ? "例如：音量快调" : "例如：一键整理窗口";
            _nameBox.Text = _draft.Name;
            _infoCard.Controls.Add(_nameBox);
            _noteLabel = Theme.MakeLabel("备注", Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(64), Theme.S(28));
            _infoCard.Controls.Add(_noteLabel);
            _noteBox = new MTextBox();
            _noteBox.Cue = "可选，写清楚这个宏做什么";
            _noteBox.Text = _draft.Note;
            _infoCard.Controls.Add(_noteBox);

            if (_isHighOrder)
            {
                AddPhaseCard(PhasePress, "01", "按下", "立即执行序列（无法打断）");
                AddPhaseCard(PhaseHold, "02", "按住", "按下达450ms且“按下”结束时触发，期间重复执行序列");
                AddPhaseCard(PhaseRelease, "03", "抬起", "立即打断“按住”，然后执行序列（无法打断）");
            }

            _stepsCard = new MCard();
            _stepsCard.Padding = new Padding(1);
            _stepsCard.Radius = Theme.RadiusCard;
            Controls.Add(_stepsCard);
            // Measure with the title font from the beginning. Changing Font on a
            // label that was sized for BodyStrong leaves too little height for
            // the CJK descenders at 125% scaling and clips the lower strokes.
            _stepsTitle = Theme.MakeLabel("", Theme.Title, Theme.TextPrimary, Theme.S(22), Theme.S(12), Theme.S(620), 0);
            _stepsCard.Controls.Add(_stepsTitle);
            _addAction = MakeButton("＋ 添加动作…", MButtonKind.Primary, delegate { AddStepFromCatalog(); });
            _stepsCard.Controls.Add(_addAction);

            _steps = new MListView();
            _steps.RowHeight = Theme.S(54);
            _steps.HeaderHeight = Theme.S(34);
            _steps.MultiSelect = true;
            _steps.AllowReorder = true;
            _steps.HeaderPainter = PaintStepsHeader;
            _steps.ItemActivated += delegate { EditSelectedStep(); };
            _steps.ItemDeleteRequested += delegate { RemoveSteps(); };
            _steps.ItemContextRequested += delegate { ShowStepMenu(); };
            _steps.EmptyContextRequested += delegate { ShowStepMenu(); };
            _steps.SelectionChanged += delegate { UpdateButtons(); };
            _steps.ItemsReordered += delegate
            {
                PushStepUndo("调整步骤顺序");
                int lead = _steps.SelectedIndex;
                SyncStepsFromList();
                RefreshSteps(lead);
            };
            _stepsCard.Controls.Add(_steps);
            Theme.ClipToRounded(_steps, Theme.RadiusCard - 1);

            _stepHint = Theme.MakeBlock("从「添加动作…」选择原生动作、插件动作或标准宏；不能在本阶段嵌套高阶宏。",
                Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(720));
            _stepsCard.Controls.Add(_stepHint);
            _stepCount = Theme.MakeLabel("", Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(220), Theme.S(22));
            _stepCount.TextAlign = ContentAlignment.MiddleRight;
            _stepsCard.Controls.Add(_stepCount);

            _restoreToggle = new MToggle();
            _restoreToggle.Checked = _draft.RestoreCursor;
            Controls.Add(_restoreToggle);
            _restoreLabel = Theme.MakeLabel("执行后返回鼠标原位置", Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(260), Theme.S(32));
            _restoreLabel.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(_restoreLabel);
            _cancel = MakeButton("取消", MButtonKind.Secondary, delegate { DialogResult = DialogResult.Cancel; Close(); });
            _save = MakeButton("保存" + kind, MButtonKind.Primary, delegate { SaveAndClose(); });
            Controls.Add(_cancel);
            Controls.Add(_save);
            _footerHint = Theme.MakeLabel("保存后，在「快捷键」中为这个" + kind + "选择触发键。",
                Theme.Caption, Theme.TextTertiary, 0, 0, width, Theme.S(22));
            Controls.Add(_footerHint);
            AcceptButton = null;
            CancelButton = null;
            Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen line = new Pen(Theme.Stroke))
                    e.Graphics.DrawLine(line, pad, _separatorY, ClientSize.Width - pad, _separatorY);
            };

            LayoutEditor(top, pad, width);
            UpdatePhaseCards();
            RefreshSteps(-1);
            // Open with a blank selection in both editors. The first row is not
            // an implicit editing target; the user chooses a step explicitly.
            _steps.ClearSelection();
        }

        private MButton MakeButton(string text, MButtonKind kind, EventHandler click)
        {
            MButton button = new MButton();
            button.Text = text;
            button.Kind = kind;
            button.Font = Theme.BodyStrong;
            button.Click += click;
            return button;
        }

        private void AddPhaseCard(int phase, string number, string title, string description)
        {
            MacroPhaseCard card = new MacroPhaseCard(phase, number, title, description);
            card.Click += delegate(object sender, EventArgs e) { SelectPhase(((MacroPhaseCard)sender).PhaseIndex); };
            _phaseCards.Add(card);
            Controls.Add(card);
        }

        private void LayoutEditor(int top, int pad, int width)
        {
            int y = top;
            const int infoH = 108;
            _infoCard.SetBounds(pad, y, width, Theme.S(infoH));
            _nameLabel.SetBounds(Theme.S(18), Theme.S(20), Theme.S(64), Theme.S(28));
            _nameBox.SetBounds(Theme.S(86), Theme.S(12), width - Theme.S(112), Theme.S(35));
            _noteLabel.SetBounds(Theme.S(18), Theme.S(66), Theme.S(64), Theme.S(28));
            _noteBox.SetBounds(Theme.S(86), Theme.S(58), width - Theme.S(112), Theme.S(35));
            y += Theme.S(infoH) + Theme.S(12);

            if (_isHighOrder)
            {
                int gap = Theme.S(8);
                int cardWidth = (width - gap * 2) / 3;
                int phaseHeight = Theme.S(92);
                for (int i = 0; i < _phaseCards.Count; i++)
                    phaseHeight = Math.Max(phaseHeight, _phaseCards[i].MeasureHeight(cardWidth));
                for (int i = 0; i < _phaseCards.Count; i++)
                    _phaseCards[i].SetBounds(pad + i * (cardWidth + gap), y, cardWidth, phaseHeight);
                y += phaseHeight + Theme.S(12);
            }

            int footerBottom = ClientSize.Height - pad;
            _footerHint.SetBounds(pad, footerBottom - Theme.S(20), width, Theme.S(22));
            int buttonH = Theme.S(38);
            int buttonY = footerBottom - Theme.S(22) - Theme.S(10) - buttonH;
            _separatorY = buttonY - Theme.S(18);
            int cardBottom = _separatorY - Theme.S(14);
            int cardHeight = Math.Max(Theme.S(160), cardBottom - y);
            _stepsCard.SetBounds(pad, y, width, cardHeight);
            _stepsTitle.SetBounds(Theme.S(22), Theme.S(12), Theme.S(620), Theme.LineHeight(Theme.Title));
            _addAction.SetBounds(width - Theme.S(22) - Theme.S(126), Theme.S(13), Theme.S(126), Theme.S(36));
            // No subtitle: the list starts just below the title / add button.
            int listY = Math.Max(_stepsTitle.Bottom, _addAction.Bottom) + Theme.S(10);
            int hintWidth = Math.Max(Theme.S(160), width - Theme.S(22) * 2 - Theme.S(240) - Theme.S(12));
            int hintH = Theme.BlockHeight(_stepHint.Text, _stepHint.Font, hintWidth);
            int hintTop = cardHeight - Theme.S(9) - hintH;
            _steps.SetBounds(1, listY, Math.Max(1, width - 2),
                Math.Max(Theme.S(60), hintTop - Theme.S(6) - listY));
            _stepHint.SetBounds(Theme.S(22), hintTop, hintWidth, hintH);
            int countLineH = Theme.LineHeight(Theme.Caption);
            _stepCount.SetBounds(width - Theme.S(240), hintTop + hintH - countLineH,
                Theme.S(218), countLineH);

            _restoreToggle.SetBounds(pad, buttonY + (buttonH - Theme.S(20)) / 2, Theme.S(40), Theme.S(20));
            _restoreLabel.SetBounds(pad + Theme.S(50), buttonY, Theme.S(300), buttonH);
            int saveW = Theme.S(126);
            int cancelW = Theme.S(86);
            _save.SetBounds(ClientSize.Width - pad - saveW, buttonY, saveW, buttonH);
            _cancel.SetBounds(ClientSize.Width - pad - saveW - Theme.S(8) - cancelW, buttonY, cancelW, buttonH);
        }

        private void PaintStepsHeader(Graphics g, Rectangle r)
        {
            Theme.Prepare(g);
            using (SolidBrush b = new SolidBrush(Theme.Surface)) g.FillRectangle(b, r);
            TextRenderer.DrawText(g, "#", Theme.CaptionStrong, new Rectangle(Theme.S(18), r.Y, Theme.S(40), r.Height),
                Theme.TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Right |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "动作", Theme.CaptionStrong, new Rectangle(Theme.S(74), r.Y, Theme.S(220), r.Height),
                Theme.TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "参数", Theme.CaptionStrong, new Rectangle(r.Right - Theme.S(266), r.Y, Theme.S(120), r.Height),
                Theme.TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "延迟", Theme.CaptionStrong, new Rectangle(r.Right - Theme.S(134), r.Y, Theme.S(60), r.Height),
                Theme.TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Right |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "次数", Theme.CaptionStrong, new Rectangle(r.Right - Theme.S(60), r.Y, Theme.S(44), r.Height),
                Theme.TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Right |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        private List<MacroStep> PhaseSteps(int phase)
        {
            if (!_isHighOrder) return _draft.Steps;
            if (phase == PhasePress) return _draft.PressSteps;
            if (phase == PhaseHold) return _draft.HoldSteps;
            return _draft.ReleaseSteps;
        }

        private List<MacroStep> ActiveSteps { get { return PhaseSteps(_isHighOrder ? _activePhase : PhasePress); } }

        private void SelectPhase(int phase)
        {
            if (!_isHighOrder || phase == _activePhase) return;
            _activePhase = phase;
            _stepUndo.Clear();
            _stepRedo.Clear();
            UpdatePhaseCards();
            RefreshSteps(-1);
            // Each phase gets a fresh list: do not carry the previous phase's
            // row index into this one or treat its first row as selected.
            _steps.ClearSelection();
        }

        private void UpdatePhaseCards()
        {
            if (!_isHighOrder) return;
            _stepsTitle.Text = _activePhase == PhasePress ? "按下 · 步骤序列" : _activePhase == PhaseHold ? "按住 · 步骤序列" : "抬起 · 步骤序列";
            for (int i = 0; i < _phaseCards.Count; i++)
            {
                MacroPhaseCard card = _phaseCards[i];
                card.Selected = card.PhaseIndex == _activePhase;
                card.StepCount = PhaseSteps(card.PhaseIndex).Count;
            }
        }

        private void SyncStepsFromList()
        {
            List<MacroStep> ordered = new List<MacroStep>();
            foreach (MListItem item in _steps.Items)
            {
                MacroStepListItem row = item as MacroStepListItem;
                if (row != null && row.Step != null) ordered.Add(row.Step);
            }
            List<MacroStep> current = ActiveSteps;
            List<MacroStep> sorted = MacroLibrary.ApplyStepOrder(current, ordered);
            if (!_isHighOrder) _draft.Steps = sorted;
            else if (_activePhase == PhasePress) _draft.PressSteps = sorted;
            else if (_activePhase == PhaseHold) _draft.HoldSteps = sorted;
            else _draft.ReleaseSteps = sorted;
        }

        private List<MacroStep> CloneSteps()
        {
            List<MacroStep> copy = new List<MacroStep>();
            List<MacroStep> source = ActiveSteps;
            if (source != null) for (int i = 0; i < source.Count; i++) if (source[i] != null) copy.Add(source[i].Clone());
            return copy;
        }

        private void PushStepUndo(string label)
        {
            StepSnapshot snapshot = new StepSnapshot();
            snapshot.Steps = CloneSteps();
            snapshot.Label = label;
            PushStepUndo(snapshot);
        }

        private void PushStepUndo(StepSnapshot snapshot)
        {
            if (snapshot == null) return;
            _stepUndo.Add(snapshot);
            if (_stepUndo.Count > StepHistoryLimit) _stepUndo.RemoveAt(0);
            _stepRedo.Clear();
        }

        private void UndoSteps()
        {
            if (_stepUndo.Count == 0) return;
            StepSnapshot snapshot = _stepUndo[_stepUndo.Count - 1];
            _stepUndo.RemoveAt(_stepUndo.Count - 1);
            StepSnapshot redo = new StepSnapshot();
            redo.Steps = CloneSteps();
            redo.Label = snapshot.Label;
            _stepRedo.Add(redo);
            if (_stepRedo.Count > StepHistoryLimit) _stepRedo.RemoveAt(0);
            ApplySteps(snapshot.Steps);
        }

        private void RedoSteps()
        {
            if (_stepRedo.Count == 0) return;
            StepSnapshot snapshot = _stepRedo[_stepRedo.Count - 1];
            _stepRedo.RemoveAt(_stepRedo.Count - 1);
            StepSnapshot undo = new StepSnapshot();
            undo.Steps = CloneSteps();
            undo.Label = snapshot.Label;
            _stepUndo.Add(undo);
            if (_stepUndo.Count > StepHistoryLimit) _stepUndo.RemoveAt(0);
            ApplySteps(snapshot.Steps);
        }

        private void ApplySteps(List<MacroStep> steps)
        {
            List<MacroStep> copy = new List<MacroStep>();
            for (int i = 0; i < steps.Count; i++) if (steps[i] != null) copy.Add(steps[i].Clone());
            if (!_isHighOrder) _draft.Steps = copy;
            else if (_activePhase == PhasePress) _draft.PressSteps = copy;
            else if (_activePhase == PhaseHold) _draft.HoldSteps = copy;
            else _draft.ReleaseSteps = copy;
            RefreshSteps(-1);
        }

        private void RefreshSteps(int selectIndex)
        {
            if (!_isHighOrder)
            {
                _stepsTitle.Text = "步骤序列";
            }
            else
            {
                // Counts in all three phase cards follow every add, delete, paste or undo.
                UpdatePhaseCards();
            }
            List<MListItem> rows = new List<MListItem>();
            List<MacroStep> source = ActiveSteps;
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    MacroStep step = source[i];
                    if (step == null) continue;
                    ActionDef def = ActionCatalog.Get(step.Action);
                    MacroStepListItem row = new MacroStepListItem(step, def.Missing, def);
                    row.StepNumber = i + 1;
                    rows.Add(row);
                }
            }
            _steps.EmptyText = ( _isHighOrder ? "这个阶段还没有步骤\r\n" : "还没有步骤\r\n") + "点“添加动作…”，从动作库里挑一个";
            int lead = selectIndex >= 0 && selectIndex < rows.Count ? selectIndex
                : rows.Count == 0 ? -1 : Math.Min(Math.Max(0, _steps.SelectedIndex), rows.Count - 1);
            _steps.SetItems(rows);
            if (lead >= 0) _steps.SelectedIndex = lead;
            UpdateStepCount();
            UpdateButtons();
        }

        private void UpdateStepCount()
        {
            if (_stepCount == null) return;
            List<MacroStep> steps = ActiveSteps;
            int count = steps == null ? 0 : steps.Count;
            if (_isHighOrder)
            {
                _stepCount.Text = count + " 个步骤";
                return;
            }
            int total = 0;
            for (int i = 0; i < count; i++) total += Math.Max(1, steps[i].Count);
            _stepCount.Text = count + " 个步骤 · " + total + " 次执行";
        }

        private void UpdateButtons()
        {
            // Add lives in the card header; edit/delete are available from the
            // row click, Enter/Delete and context menu, matching the reference.
        }

        private void ShowStepMenu()
        {
            bool any = _steps.SelectedCount > 0;
            bool single = _steps.SelectedCount == 1;
            MPopupMenu menu = new MPopupMenu();
            menu.AddItem("添加动作…", "Ctrl+N", delegate { AddStepFromCatalog(); });
            menu.AddItem("编辑步骤…", "Enter", delegate { EditSelectedStep(); }, single);
            menu.AddItem("粘贴", "Ctrl+V", delegate { PasteSteps(); }, _clipboard.Count > 0);
            if (any)
            {
                menu.AddSeparator();
                menu.AddItem("剪切", "Ctrl+X", delegate { CutSteps(); });
                menu.AddItem("复制", "Ctrl+C", delegate { CopySteps(); });
                menu.AddItem("删除", "Delete", delegate { RemoveSteps(); });
                menu.AddSeparator();
            }
            menu.AddItem("全选", "Ctrl+A", delegate { _steps.SelectAll(); });
            menu.AddSeparator();
            menu.AddItem("撤回", "Ctrl+Z", delegate { UndoSteps(); }, _stepUndo.Count > 0);
            menu.AddItem("重做", "Ctrl+Y", delegate { RedoSteps(); }, _stepRedo.Count > 0);
            menu.ShowAt(Cursor.Position);
        }

        private int InsertIndex()
        {
            List<MacroStep> source = ActiveSteps;
            if (_steps.SelectedCount == 0) return source.Count;
            int max = -1;
            foreach (MListItem item in _steps.SelectedItems)
            {
                int index = _steps.Items.IndexOf(item);
                if (index > max) max = index;
            }
            return max < 0 ? source.Count : Math.Min(max + 1, source.Count);
        }

        private void AddStepFromCatalog()
        {
            ActionPickerForm picker = new ActionPickerForm(null, false);
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedAction == null) return;
            ActionDef def = picker.SelectedAction;
            if (string.Equals(def.Id, _draft.ActionId, StringComparison.OrdinalIgnoreCase))
            {
                MDialog.Tell(this, "不能嵌套自己", "宏不能在自身内部再调用自己。", MDialogKind.Warning);
                return;
            }
            MacroStep step = new MacroStep();
            step.Action = def.Id;
            step.Param = ActionCatalog.NormalizeParam(def.Id, ActionCatalog.DefaultParamFor(def));
            step.DelayMs = 50;
            step.Count = 1;
            StepSnapshot before = new StepSnapshot();
            before.Steps = CloneSteps();
            before.Label = "添加步骤";
            if (!EditStepDialog(step, def, true)) return;
            PushStepUndo(before);
            int at = InsertIndex();
            ActiveSteps.Insert(at, step);
            RefreshSteps(at);
        }

        private void EditSelectedStep()
        {
            MacroStepListItem row = _steps.SelectedItem as MacroStepListItem;
            if (row == null) return;
            int index = ActiveSteps.IndexOf(row.Step);
            if (index < 0) return;
            ActionDef def = ActionCatalog.Get(row.Step.Action);
            StepSnapshot before = new StepSnapshot();
            before.Steps = CloneSteps();
            before.Label = "编辑步骤";
            if (!EditStepDialog(row.Step, def, false)) return;
            PushStepUndo(before);
            RefreshSteps(index);
        }

        private bool EditStepDialog(MacroStep step, ActionDef def, bool isNew)
        {
            MacroStepForm form = new MacroStepForm(step, def, isNew);
            return form.ShowDialog(this) == DialogResult.OK;
        }

        private void CutSteps()
        {
            CopySteps();
            RemoveSteps("剪切步骤");
        }

        private void CopySteps()
        {
            List<MacroStep> picked = SelectedSteps();
            if (picked.Count == 0) return;
            _clipboard = new List<MacroStep>();
            for (int i = 0; i < picked.Count; i++) _clipboard.Add(picked[i].Clone());
        }

        private void PasteSteps()
        {
            if (_clipboard.Count == 0) return;
            PushStepUndo("粘贴步骤");
            int at = InsertIndex();
            for (int i = 0; i < _clipboard.Count; i++) ActiveSteps.Insert(at + i, _clipboard[i].Clone());
            RefreshSteps(at);
        }

        private void RemoveSteps() { RemoveSteps("删除步骤"); }

        private void RemoveSteps(string label)
        {
            List<MacroStep> picked = SelectedSteps();
            if (picked.Count == 0) return;
            if (picked.Count > 1 && !MDialog.Confirm(this, "删除步骤",
                "确定要删除选中的 " + picked.Count + " 个步骤吗？", "删除", "取消", MDialogKind.Warning)) return;
            PushStepUndo(label);
            List<MacroStep> source = ActiveSteps;
            int first = source.IndexOf(picked[0]);
            for (int i = 0; i < picked.Count; i++) source.Remove(picked[i]);
            RefreshSteps(Math.Min(first, source.Count - 1));
        }

        private List<MacroStep> SelectedSteps()
        {
            List<MacroStep> list = new List<MacroStep>();
            foreach (MListItem item in _steps.SelectedItems)
            {
                MacroStepListItem row = item as MacroStepListItem;
                if (row != null) list.Add(row.Step);
            }
            return list;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool ctrl = (keyData & Keys.Control) == Keys.Control;
            bool shift = (keyData & Keys.Shift) == Keys.Shift;
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            if (_nameBox != null && _nameBox.ContainsFocus) return base.ProcessCmdKey(ref msg, keyData);
            if (_noteBox != null && _noteBox.ContainsFocus) return base.ProcessCmdKey(ref msg, keyData);
            if (ctrl && key == Keys.Z) { if (shift) RedoSteps(); else UndoSteps(); return true; }
            if (ctrl && key == Keys.Y) { RedoSteps(); return true; }
            if (ctrl && key == Keys.S) { SaveAndClose(); return true; }
            if (ctrl && key == Keys.N) { AddStepFromCatalog(); return true; }
            if (ctrl && key == Keys.X) { CutSteps(); return true; }
            if (ctrl && key == Keys.C) { CopySteps(); return true; }
            if (ctrl && key == Keys.V) { PasteSteps(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void SaveAndClose()
        {
            string name = _nameBox.Text == null ? "" : _nameBox.Text.Trim();
            if (name.Length == 0)
            {
                MDialog.Tell(this, "还差一个名字", "给这个宏起个名字，方便在动作列表里找到它。", MDialogKind.Warning);
                _nameBox.FocusInner();
                return;
            }
            if (MacroLibrary.NameExists(_allMacros, name, _draft.Id))
            {
                MDialog.Tell(this, "名字重复", "已经有另一个宏叫“" + name + "”，换一个名字。", MDialogKind.Warning);
                _nameBox.FocusInner();
                return;
            }
            SyncStepsFromList();
            if (_draft.StepCount == 0)
            {
                MDialog.Tell(this, "还没有步骤", _isHighOrder ? "至少给一个阶段添加动作再保存。" : "至少添加一个动作再保存。", MDialogKind.Warning);
                return;
            }
            _draft.RestoreCursor = _restoreToggle.Checked;
            _draft.Name = name;
            _draft.Note = _noteBox.Text == null ? "" : _noteBox.Text.Trim();
            List<Macro> probe = new List<Macro>();
            for (int i = 0; i < _allMacros.Count; i++)
            {
                Macro m = _allMacros[i];
                if (m == null) continue;
                probe.Add(string.Equals(m.Id, _draft.Id, StringComparison.OrdinalIgnoreCase) ? _draft : m);
            }
            if (_original == null) probe.Add(_draft);
            string error = MacroLibrary.ValidateNesting(probe, _draft);
            if (error != null)
            {
                MDialog.Tell(this, "宏结构有问题", error, MDialogKind.Warning);
                return;
            }
            Result = _draft;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
