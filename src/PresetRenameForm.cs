using System;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Small themed prompt for renaming a shortcut preset. Names are display labels
    /// only: confirming changes neither the preset's programs nor its shortcuts.
    /// </summary>
    internal sealed class PresetRenameForm : MotionForm
    {
        public const int MaxNameLength = 60;

        private readonly MTextBox _nameBox;
        private readonly Label _error;

        /// <summary>Trimmed non-empty name after a successful OK.</summary>
        public string ResultName { get; private set; }

        public PresetRenameForm(string currentName)
        {
            ResultName = "";
            Text = "重命名预设";
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Body;
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            DoubleBuffered = true;
            ClientSize = new Size(Theme.S(500), Theme.S(232));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            int top = Theme.DialogHeader(this, "重命名预设",
                "起一个容易辨认的名字；不会改动绑定或快捷键。");
            int pad = Theme.S(24);
            int boxTop = top;

            _nameBox = new MTextBox();
            _nameBox.Cue = "例如：写作工作区";
            _nameBox.Text = currentName == null ? "" : currentName;
            _nameBox.Inner.MaxLength = MaxNameLength;
            _nameBox.SetBounds(pad, boxTop, ClientSize.Width - pad * 2, Theme.S(Theme.CtrlHeight));
            _nameBox.InnerKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    Accept();
                }
            };
            Controls.Add(_nameBox);

            _error = Theme.MakeLabel("", Theme.Caption, Theme.Danger, pad, _nameBox.Bottom + Theme.S(6),
                ClientSize.Width - pad * 2, Theme.LineHeight(Theme.Caption));
            _error.Visible = false;
            Controls.Add(_error);

            int buttonHeight = Theme.S(Theme.CtrlHeight);
            int buttonWidth = Theme.S(92);
            int buttonTop = ClientSize.Height - Theme.S(20) - buttonHeight;
            int right = ClientSize.Width - pad;
            MButton save = new MButton();
            save.Text = "保存";
            save.Kind = MButtonKind.Primary;
            save.SetBounds(right - buttonWidth, buttonTop, buttonWidth, buttonHeight);
            save.Click += delegate { Accept(); };
            Controls.Add(save);

            MButton cancel = new MButton();
            cancel.Text = "取消";
            cancel.Kind = MButtonKind.Secondary;
            cancel.SetBounds(right - buttonWidth * 2 - Theme.S(10), buttonTop, buttonWidth, buttonHeight);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = null;
            CancelButton = null;
            Native.SetDarkTitleBar(Handle, Theme.IsDark);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!IsDisposed) _nameBox.FocusInner();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void Accept()
        {
            string name = _nameBox.Text == null ? "" : _nameBox.Text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (name.Length == 0)
            {
                _error.Text = "名称不能为空，请输入一个名字。";
                _error.Visible = true;
                _nameBox.FocusInner();
                return;
            }
            if (name.Length > MaxNameLength) name = name.Substring(0, MaxNameLength).Trim();
            ResultName = name;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
