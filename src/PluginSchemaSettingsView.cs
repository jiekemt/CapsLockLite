using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static class PluginSettingsSchemaRules
    {
        public static bool Validate(PluginSettingsSchema schema, out string error) { return Validate(schema, null, out error); }
        public static bool Validate(PluginSettingsSchema schema, object owner, out string error)
        {
            error = null;
            if (schema == null) { error = "设置描述为空。"; return false; }
            if (schema.Sections == null) { error = "Sections 不能为空。"; return false; }
            if (schema.Actions == null) schema.Actions = new List<PluginSettingAction>();
            if (schema.PreviewHeight < 0 || schema.PreviewHeight > 800) { error = "PreviewHeight 超出 0–800 的范围。"; return false; }
            HashSet<string> keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int s = 0; s < schema.Sections.Count; s++)
            {
                PluginSettingsSection section = schema.Sections[s];
                if (section == null) { error = "第 " + (s + 1) + " 个分组为空。"; return false; }
                if (section.Fields == null) { error = "分组「" + section.Title + "」的 Fields 不能为空。"; return false; }
                for (int f = 0; f < section.Fields.Count; f++)
                {
                    PluginSettingField field = section.Fields[f];
                    if (field == null) { error = "第 " + (f + 1) + " 个设置项为空。"; return false; }
                    if (string.IsNullOrWhiteSpace(field.Key)) { error = "设置项的 Key 不能为空。"; return false; }
                    if (!keys.Add(field.Key)) { error = "设置项的 Key 重复：" + field.Key; return false; }
                    if (string.IsNullOrWhiteSpace(field.Label)) { error = "设置项 " + field.Key + " 缺少 Label。"; return false; }
                    if (!Enum.IsDefined(typeof(PluginSettingKind), field.Kind)) { error = "设置项 " + field.Key + " 的 Kind 无效。"; return false; }
                    if (field.Editor != PluginSettingEditor.Automatic && field.Kind != PluginSettingKind.Choice) { error = "设置项 " + field.Key + " 只有 Choice 可以使用 Editor。"; return false; }
                    if (field.Editor == PluginSettingEditor.Segmented && field.Kind == PluginSettingKind.Choice && field.Options != null && field.Options.Count > 8) { error = "分段选择 " + field.Key + " 最多 8 项，更多选项请用下拉。"; return false; }
                    if (field.Kind == PluginSettingKind.Number || field.Kind == PluginSettingKind.Slider)
                    {
                        if (field.Minimum > field.Maximum) { error = "数值项 " + field.Key + " 的 Minimum 大于 Maximum。"; return false; }
                        if (field.Increment < 1) { error = "数值项 " + field.Key + " 的 Increment 必须大于 0。"; return false; }
                    }
                    if (field.Kind == PluginSettingKind.Choice)
                    {
                        if (field.Options == null || field.Options.Count == 0) { error = "选项项 " + field.Key + " 缺少 Options。"; return false; }
                        HashSet<string> values = new HashSet<string>(StringComparer.Ordinal);
                        for (int o = 0; o < field.Options.Count; o++)
                        {
                            PluginSettingOption option = field.Options[o];
                            if (option == null) { error = "选项项 " + field.Key + " 含空选项。"; return false; }
                            if (option.Value == null) option.Value = "";
                            if (string.IsNullOrWhiteSpace(option.Label)) option.Label = option.Value;
                            if (!values.Add(option.Value)) { error = "选项项 " + field.Key + " 的 Value 重复：" + option.Value; return false; }
                        }
                    }
                    if (field.Kind == PluginSettingKind.Color)
                    {
                        Color initial; if (!PluginColor.TryParse(field.DefaultValue, out initial)) { error = "颜色项 " + field.Key + " 需要 #RRGGBB 格式的 DefaultValue。"; return false; }
                        if (field.Options != null) for (int o = 0; o < field.Options.Count; o++)
                        {
                            PluginSettingOption option = field.Options[o]; Color oc;
                            if (option == null || !PluginColor.TryParse(option.Value, out oc)) { error = "颜色项 " + field.Key + " 的色样必须是 #RRGGBB。"; return false; }
                            if (string.IsNullOrWhiteSpace(option.Label)) option.Label = PluginColor.Hex(oc);
                        }
                    }
                }
            }
            HashSet<string> actionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < schema.Actions.Count; i++)
            {
                PluginSettingAction action = schema.Actions[i];
                if (action == null) { error = "动作列表含空项。"; return false; }
                if (string.IsNullOrWhiteSpace(action.Id)) { error = "动作 Id 不能为空。"; return false; }
                if (!actionIds.Add(action.Id)) { error = "动作 Id 重复：" + action.Id; return false; }
                if (string.IsNullOrWhiteSpace(action.Label)) { error = "动作 " + action.Id + " 缺少 Label。"; return false; }
                if (!Enum.IsDefined(typeof(PluginSettingActionStyle), action.Style)) { error = "动作 " + action.Id + " 的 Style 无效。"; return false; }
            }
            if (owner != null)
            {
                IPluginSettingsSchemaController controller = owner as IPluginSettingsSchemaController;
                if ((!schema.UseHostStorage || schema.Actions.Count > 0) && controller == null)
                    { error = "此设置页需要插件实现 IPluginSettingsSchemaController。"; return false; }
                if (schema.PreviewHeight > 0 && !(owner is IPluginSettingsPreview))
                    { error = "声明了预览区间的插件必须实现 IPluginSettingsPreview。"; return false; }
            }
            return true;
        }
    }

    internal sealed class PluginSchemaSettingsView : Panel, IThemeAware
    {
        private sealed class FieldNode
        {
            public PluginSettingField Field; public Label Title, Desc, Unit;
            public Control Editor; public MSlider Slider; public MColorField ColorField; public MSegmented Segmented;
            public int EditorHeight, EditorWidth; public string Value; public int Index;
        }
        private sealed class SectionNode
        {
            public MCard Card; public Label Title, Desc; public readonly List<FieldNode> Fields = new List<FieldNode>();
        }
        private sealed class ActionNode { public PluginSettingAction Action; public MButton Button; }

        private readonly List<SectionNode> _sections = new List<SectionNode>();
        private readonly List<ActionNode> _actions = new List<ActionNode>();
        private readonly PluginSettingsContext _context;
        private readonly object _owner; private readonly IPluginSettingsSchemaController _controller; private readonly IPluginSettingsPreview _preview;
        private readonly PluginSettingsSchema _schema;
        private readonly Label _intro, _empty;
        private readonly MCard _previewCard; private readonly Label _previewTitle; private readonly PluginPreviewViewport _previewView;
        private bool _layingOut, _updating;
        private bool _disposedView;
        private readonly Timer _textSaveTimer;
        private readonly List<FieldNode> _pendingText = new List<FieldNode>();
        private const int TextMaxLength = 65536;
        public event EventHandler RefreshRequested;
        public int FieldCount { get { int n = 0; foreach (SectionNode s in _sections) n += s.Fields.Count; return n; } }

        public PluginSchemaSettingsView(PluginSettingsSchema schema, PluginSettingsContext context) : this(schema, context, null) { }
        public PluginSchemaSettingsView(PluginSettingsSchema schema, PluginSettingsContext context, object owner)
        {
            _schema = schema; _context = context; _owner = owner;
            _controller = owner as IPluginSettingsSchemaController; _preview = owner as IPluginSettingsPreview;
            _textSaveTimer = new Timer { Interval = 400 };
            _textSaveTimer.Tick += delegate { FlushPendingText(); };
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Background;
            if (!string.IsNullOrWhiteSpace(schema.Description))
            {
                _intro = Theme.MakeBlock(schema.Description, Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(200)); Controls.Add(_intro);
            }
            if (schema.PreviewHeight > 0 && _preview != null)
            {
                _previewCard = new MCard(); Controls.Add(_previewCard);
                if (!string.IsNullOrWhiteSpace(schema.PreviewTitle)) { _previewTitle = Theme.MakeLine(schema.PreviewTitle, Theme.Subtitle, Theme.TextPrimary, 0, 0, Theme.S(200)); _previewCard.Controls.Add(_previewTitle); }
                _previewView = new PluginPreviewViewport(_preview, context.Palette, owner); _previewCard.Controls.Add(_previewView);
            }
            for (int s = 0; s < schema.Sections.Count; s++) _sections.Add(BuildSection(schema.Sections[s], s));
            if (_sections.Count == 0)
            {
                _empty = Theme.MakeBlock("此插件没有需要调整的选项。", Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(200)); Controls.Add(_empty);
            }
            if (schema.Actions.Count > 0)
            {
                for (int i = 0; i < schema.Actions.Count; i++)
                {
                    ActionNode an = new ActionNode(); an.Action = schema.Actions[i];
                    MButton button = new MButton(); button.Text = an.Action.Label; button.Kind = an.Action.Style == PluginSettingActionStyle.Primary ? MButtonKind.Primary : (an.Action.Style == PluginSettingActionStyle.Danger ? MButtonKind.Danger : MButtonKind.Secondary);
                    int bw = Math.Max(Theme.S(100), Theme.Measure(button.Text, Theme.BodyStrong).Width + Theme.S(38)); button.Size = new Size(bw, Theme.S(Theme.CtrlHeight));
                    PluginSettingAction captured = an.Action; button.Click += delegate { RunAction(captured); }; an.Button = button; _actions.Add(an); Controls.Add(button);
                }
            }
        }

        public void ApplyPalette() { BackColor = Theme.Background; if (_previewView != null) _previewView.ApplyPalette(); Invalidate(true); }

        private SectionNode BuildSection(PluginSettingsSection source, int sectionIndex)
        {
            SectionNode node = new SectionNode(); node.Card = new MCard(); Controls.Add(node.Card);
            if (!string.IsNullOrWhiteSpace(source.Title)) { node.Title = Theme.MakeLine(source.Title, Theme.Subtitle, Theme.TextPrimary, 0, 0, Theme.S(200)); node.Card.Controls.Add(node.Title); }
            if (!string.IsNullOrWhiteSpace(source.Description)) { node.Desc = Theme.MakeBlock(source.Description, Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(200)); node.Card.Controls.Add(node.Desc); }
            for (int i = 0; i < source.Fields.Count; i++)
            {
                PluginSettingField field = source.Fields[i]; FieldNode fn = new FieldNode(); fn.Field = field; fn.Index = i;
                fn.Value = ReadInitial(field);
                fn.Title = Theme.MakeLine(field.Label, Theme.BodyStrong, Theme.TextPrimary, 0, 0, Theme.S(160)); node.Card.Controls.Add(fn.Title);
                if (!string.IsNullOrWhiteSpace(field.Description)) { fn.Desc = Theme.MakeBlock(field.Description, Theme.Caption, Theme.TextSecondary, 0, 0, Theme.S(160)); node.Card.Controls.Add(fn.Desc); }
                fn.Editor = BuildEditor(field, fn); node.Card.Controls.Add(fn.Editor);
                if (fn.Unit != null) node.Card.Controls.Add(fn.Unit);
                node.Fields.Add(fn);
            }
            return node;
        }

        private string Normalize(PluginSettingField f, string raw)
        {
            if (raw == null) raw = "";
            switch (f.Kind)
            {
                case PluginSettingKind.Toggle: return ParseToggle(raw) ? "1" : "0";
                case PluginSettingKind.Number:
                case PluginSettingKind.Slider:
                    int n; if (!int.TryParse(raw, out n)) n = f.Minimum; if (n < f.Minimum) n = f.Minimum; if (n > f.Maximum) n = f.Maximum;
                    if (f.Kind == PluginSettingKind.Slider && f.Increment > 1) { int steps = (int)Math.Round((n - f.Minimum) / (double)f.Increment); n = f.Minimum + steps * f.Increment; if (n > f.Maximum) n = f.Maximum; }
                    return n.ToString(CultureInfo.InvariantCulture);
                case PluginSettingKind.Color: Color c; if (PluginColor.TryParse(raw, out c)) return PluginColor.Hex(c); Color d; PluginColor.TryParse(f.DefaultValue, out d); return PluginColor.Hex(d);
                case PluginSettingKind.Choice:
                    for (int i = 0; i < f.Options.Count; i++) if (string.Equals(f.Options[i].Value, raw, StringComparison.Ordinal)) return f.Options[i].Value;
                    for (int i = 0; i < f.Options.Count; i++) if (string.Equals(f.Options[i].Value, f.DefaultValue, StringComparison.Ordinal)) return f.Options[i].Value;
                    return f.Options.Count == 0 ? "" : f.Options[0].Value;
                default: return raw;
            }
        }
        private string ReadInitial(PluginSettingField f)
        {
            string fallback = Normalize(f, f.DefaultValue == null ? "" : f.DefaultValue);
            if (!_schema.UseHostStorage) return fallback;
            return Normalize(f, _context.Get(f.Key, fallback));
        }
        private static bool ParseToggle(string raw) { if (string.IsNullOrEmpty(raw)) return false; string v = raw.Trim(); return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "on", StringComparison.OrdinalIgnoreCase); }

        private Control BuildEditor(PluginSettingField field, FieldNode node)
        {
            switch (field.Kind)
            {
                case PluginSettingKind.Toggle:
                {
                    MToggle c = new MToggle(); c.Checked = node.Value == "1"; c.CheckedChanged += delegate { Submit(node, c.Checked ? "1" : "0"); };
                    node.EditorWidth = Theme.S(40); node.EditorHeight = Theme.S(20); return c;
                }
                case PluginSettingKind.Text:
                {
                    MTextBox c = new MTextBox(); if (!string.IsNullOrEmpty(field.Placeholder)) c.Cue = field.Placeholder; c.Inner.MaxLength = TextMaxLength; c.Text = node.Value; c.TextChanged += delegate { QueueTextSubmit(node); };
                    node.EditorHeight = Theme.S(Theme.CtrlHeight); return c;
                }
                case PluginSettingKind.MultilineText:
                {
                    MTextArea c = new MTextArea(); c.Inner.MaxLength = TextMaxLength; c.Text = node.Value; c.TextChanged += delegate { QueueTextSubmit(node); }; node.EditorHeight = Theme.S(92); return c;
                }
                case PluginSettingKind.Choice:
                {
                    if (field.Editor == PluginSettingEditor.Segmented)
                    {
                        MSegmented seg = new MSegmented(); seg.Height = Theme.S(34); int segIndex = 0;
                        for (int i = 0; i < field.Options.Count; i++) { PluginSettingOption option = field.Options[i]; seg.Items.Add(string.IsNullOrEmpty(option.Label) ? option.Value : option.Label); if (option.Value == node.Value) segIndex = i; }
                        seg.SelectedIndex = segIndex; seg.SelectedIndexChanged += delegate { if (seg.SelectedIndex >= 0 && seg.SelectedIndex < field.Options.Count) Submit(node, field.Options[seg.SelectedIndex].Value); };
                        node.Segmented = seg; node.EditorHeight = Theme.S(34); return seg;
                    }
                    MComboBox c = new MComboBox(); int selected = 0;
                    for (int i = 0; i < field.Options.Count; i++) { PluginSettingOption option = field.Options[i]; c.Items.Add(string.IsNullOrEmpty(option.Label) ? option.Value : option.Label); if (option.Value == node.Value) selected = i; }
                    c.SelectedIndex = selected; c.SelectedIndexChanged += delegate { if (c.SelectedIndex >= 0 && c.SelectedIndex < field.Options.Count) Submit(node, field.Options[c.SelectedIndex].Value); };
                    node.EditorHeight = Theme.S(Theme.CtrlHeight); return c;
                }
                case PluginSettingKind.Slider:
                {
                    MSlider c = new MSlider(); c.Minimum = field.Minimum; c.Maximum = field.Maximum; c.Increment = Math.Max(1, field.Increment); c.Unit = field.Unit; c.Value = int.Parse(node.Value, CultureInfo.InvariantCulture); c.ValueChanged += delegate { Submit(node, c.Value.ToString(CultureInfo.InvariantCulture)); };
                    node.Slider = c; node.EditorHeight = Theme.S(Theme.CtrlHeight); return c;
                }
                case PluginSettingKind.Color:
                {
                    MColorField c = new MColorField(); if (field.Options != null) for (int i = 0; i < field.Options.Count; i++) c.AddPreset(field.Options[i].Value, field.Options[i].Label);
                    Color initial; PluginColor.TryParse(node.Value, out initial); c.Value = initial; c.ValueChanged += delegate { Submit(node, c.HexValue); };
                    node.ColorField = c; node.EditorHeight = Theme.S(Theme.CtrlHeight); return c;
                }
                case PluginSettingKind.Number:
                {
                    MNumberBox c = new MNumberBox(); c.Minimum = field.Minimum; c.Maximum = field.Maximum; c.Increment = Math.Max(1, field.Increment); c.Height = Theme.S(Theme.CtrlHeight); c.Value = int.Parse(node.Value, CultureInfo.InvariantCulture); c.ValueChanged += delegate { Submit(node, c.Value.ToString(CultureInfo.InvariantCulture)); };
                    node.EditorWidth = Theme.S(146); node.EditorHeight = Theme.S(Theme.CtrlHeight);
                    if (!string.IsNullOrEmpty(field.Unit)) node.Unit = Theme.MakeLine(field.Unit, Theme.Caption, Theme.TextSecondary, 0, 0, Theme.S(80));
                    return c;
                }
                default: throw new InvalidOperationException("Unsupported plugin setting kind.");
            }
        }

        private void ShowEditorValue(FieldNode node, string value)
        {
            PluginSettingField field = node.Field;
            if (node.Editor is MToggle) ((MToggle)node.Editor).Checked = value == "1";
            else if (node.Editor is MTextBox) ((MTextBox)node.Editor).Text = value;
            else if (node.Editor is MTextArea) ((MTextArea)node.Editor).Text = value;
            else if (node.Editor is MNumberBox) ((MNumberBox)node.Editor).Value = int.Parse(value, CultureInfo.InvariantCulture);
            else if (node.Editor is MSlider) ((MSlider)node.Editor).Value = int.Parse(value, CultureInfo.InvariantCulture);
            else if (node.Editor is MColorField) { Color c; if (PluginColor.TryParse(value, out c)) ((MColorField)node.Editor).Value = c; }
            else if (node.Editor is MComboBox || node.Editor is MSegmented)
            {
                int selected = 0; for (int i = 0; i < field.Options.Count; i++) if (field.Options[i].Value == value) selected = i;
                if (node.Editor is MComboBox) ((MComboBox)node.Editor).SelectedIndex = selected; else ((MSegmented)node.Editor).SelectedIndex = selected;
            }
        }

        private void Submit(FieldNode node, string proposed)
        {
            if (_updating || _disposedView) return;
            string old = node.Value, canonical = proposed;
            try
            {
                if (!_schema.UseHostStorage)
                {
                    if (_controller == null) throw new InvalidOperationException("插件未实现设置控制器。");
                    canonical = _controller.ApplySetting(node.Field.Key, proposed);
                    if (canonical == null) throw new InvalidOperationException("插件没有返回规范化后的值。");
                    canonical = Normalize(node.Field, canonical);
                }
                else
                {
                    canonical = Normalize(node.Field, proposed);
                    _context.Set(node.Field.Key, canonical);
                    if (!_context.Save())
                    {
                        _context.Rollback();
                        throw new InvalidOperationException("插件设置写入失败，已恢复原值。");
                    }
                }
            }
            catch (Exception ex)
            {
                _updating = true; try { ShowEditorValue(node, old); } finally { _updating = false; }
                _context.Error((string.IsNullOrEmpty(ex.Message) ? "设置未能应用。" : ex.Message));
                return;
            }
            node.Value = canonical;
            if (canonical != proposed) { _updating = true; try { ShowEditorValue(node, canonical); } finally { _updating = false; } }
            if (_previewView != null) _previewView.RefreshPreview();
        }

        private void QueueTextSubmit(FieldNode node)
        {
            if (_updating || _disposedView) return;
            if (!_pendingText.Contains(node)) _pendingText.Add(node);
            _textSaveTimer.Stop(); _textSaveTimer.Start();
        }

        internal void FlushPendingText()
        {
            _textSaveTimer.Stop();
            if (_pendingText.Count == 0) return;
            List<FieldNode> batch = new List<FieldNode>(_pendingText);
            _pendingText.Clear();
            foreach (FieldNode node in batch)
            {
                if (node == null || node.Editor == null || node.Editor.IsDisposed) continue;
                string text = node.Editor is MTextBox ? ((MTextBox)node.Editor).Text : (node.Editor is MTextArea ? ((MTextArea)node.Editor).Text : null);
                if (text != null && !string.Equals(text, node.Value, StringComparison.Ordinal)) Submit(node, text);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposedView)
            {
                FlushPendingText();
                _disposedView = true;
                if (_textSaveTimer != null) _textSaveTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private void RunAction(PluginSettingAction action)
        {
            if (_controller == null) { _context.Error("插件未实现设置控制器。"); return; }
            if (action.Style == PluginSettingActionStyle.Danger || action.RequiresConfirmation)
            {
                string msg = string.IsNullOrWhiteSpace(action.ConfirmationText) ? ("确定要执行「" + action.Label + "」吗？") : action.ConfirmationText;
                if (!MDialog.Confirm(FindForm(), action.Label, msg, action.Label, "取消", action.Style == PluginSettingActionStyle.Danger ? MDialogKind.Warning : MDialogKind.Question)) return;
            }
            // Apply the user's latest typed value before the action reads settings.
            FlushPendingText();
            try { _controller.RunSettingAction(action.Id); }
            catch (Exception ex) { _context.Error((string.IsNullOrEmpty(ex.Message) ? "插件动作执行失败。" : ex.Message)); return; }
            EventHandler h = RefreshRequested; if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (!_layingOut) LayoutNow(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); LayoutNow(); }

        private void LayoutNow()
        {
            if (_layingOut || Width <= 0) return;
            _layingOut = true;
            try
            {
                int w = Width, padX = Theme.S(26), padTop = Theme.S(18), y = Theme.S(8), innerW = Math.Max(Theme.S(120), w - padX * 2);
                if (_intro != null) { int h = Theme.BlockHeight(_intro.Text, _intro.Font, innerW); _intro.SetBounds(padX, y, innerW, h); y = _intro.Bottom + Theme.S(12); }
                if (_previewCard != null)
                {
                    int py = padTop; if (_previewTitle != null) { int th = Theme.LineHeight(Theme.Subtitle) + Theme.S(1); _previewTitle.SetBounds(padX, py, innerW, th); py += th + Theme.S(8); }
                    int ph = Theme.S(_schema.PreviewHeight); _previewView.SetBounds(padX, py, innerW, ph); int cardH = py + ph + Theme.S(22);
                    _previewCard.SetBounds(0, y, w, cardH); y += cardH + Theme.S(14);
                }
                if (_empty != null) { int h = Theme.BlockHeight(_empty.Text, _empty.Font, innerW); _empty.SetBounds(padX, y, innerW, h); y = _empty.Bottom + Theme.S(12); }
                for (int s = 0; s < _sections.Count; s++)
                {
                    SectionNode sn = _sections[s]; int cardTop = y, innerTop = padTop;
                    if (sn.Title != null) { int h = Theme.LineHeight(Theme.Subtitle) + Theme.S(1); sn.Title.SetBounds(padX, innerTop, innerW, h); innerTop += h + Theme.S(2); }
                    if (sn.Desc != null) { int h = Theme.BlockHeight(sn.Desc.Text, sn.Desc.Font, innerW); sn.Desc.SetBounds(padX, innerTop, innerW, h); innerTop += h + Theme.S(2); }
                    if (sn.Title != null || sn.Desc != null) innerTop += Theme.S(12);
                    for (int f = 0; f < sn.Fields.Count; f++)
                    {
                        FieldNode fn = sn.Fields[f]; int gap = Theme.S(24), rowTop = innerTop; bool stacked = w < Theme.S(620);
                        int wideEditorW = Math.Max(Theme.S(120), Math.Min(Theme.S(330), innerW * 34 / 100)); int editorW, editorH = fn.EditorHeight;
                        if (fn.Field.Kind == PluginSettingKind.Toggle || fn.Field.Kind == PluginSettingKind.Number) editorW = fn.EditorWidth;
                        else if (fn.Field.Editor == PluginSettingEditor.Segmented) editorW = Math.Min(innerW, Math.Max(Theme.S(220), wideEditorW));
                        else editorW = stacked ? innerW : wideEditorW;
                        int unitGap = fn.Unit == null ? 0 : Theme.S(8), unitW = fn.Unit == null ? 0 : Theme.Measure(fn.Unit.Text, fn.Unit.Font).Width + Theme.S(2), rightGroupW = editorW + unitGap + unitW;
                        int titleH = Theme.LineHeight(Theme.BodyStrong) + Theme.S(1);
                        int descW = stacked ? innerW : Math.Max(Theme.S(100), innerW - rightGroupW - gap);
                        int descH = fn.Desc == null ? 0 : Theme.BlockHeight(fn.Desc.Text, fn.Desc.Font, descW);
                        int leftH = titleH + (fn.Desc == null ? 0 : Theme.S(3) + descH);
                        if (!stacked)
                        {
                            int leftW = Math.Max(Theme.S(120), innerW - rightGroupW - gap), rowH = Math.Max(leftH, editorH) + Theme.S(26), labelY = rowTop + (rowH - leftH) / 2;
                            fn.Title.SetBounds(padX, labelY, leftW, titleH); if (fn.Desc != null) fn.Desc.SetBounds(padX, labelY + titleH + Theme.S(3), descW, descH);
                            int ex = w - padX - rightGroupW, ey = rowTop + (rowH - editorH) / 2;
                            fn.Editor.SetBounds(ex, ey, editorW, editorH); if (fn.Unit != null) fn.Unit.SetBounds(ex + editorW + unitGap, ey + (editorH - fn.Unit.PreferredHeight) / 2, unitW, fn.Unit.PreferredHeight); innerTop = rowTop + rowH;
                        }
                        else
                        {
                            fn.Title.SetBounds(padX, rowTop + Theme.S(8), innerW, titleH); int cy = rowTop + Theme.S(8) + titleH;
                            if (fn.Desc != null) { fn.Desc.SetBounds(padX, cy + Theme.S(3), innerW, descH); cy += Theme.S(3) + descH; }
                            cy += Theme.S(8); fn.Editor.SetBounds(padX, cy, editorW, editorH);
                            if (fn.Unit != null) fn.Unit.SetBounds(padX + editorW + unitGap, cy + (editorH - fn.Unit.PreferredHeight) / 2, unitW, fn.Unit.PreferredHeight);
                            innerTop = cy + editorH + Theme.S(14);
                        }
                    }
                    int cardH = innerTop + Theme.S(12); sn.Card.SetBounds(0, cardTop, w, cardH); y = cardTop + cardH + Theme.S(14);
                }
                if (_actions.Count > 0)
                {
                    int x = w - padX; y += Theme.S(4);
                    for (int i = _actions.Count - 1; i >= 0; i--) { ActionNode an = _actions[i]; x -= an.Button.Width; an.Button.Location = new Point(x, y); x -= Theme.S(10); }
                    y += Theme.S(Theme.CtrlHeight) + Theme.S(8);
                }
                int wanted = Math.Max(Theme.S(80), y + Theme.S(4)); if (Height != wanted) Height = wanted;
            }
            finally { _layingOut = false; }
        }
    }
}
