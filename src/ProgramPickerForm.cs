using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Picks one or more programs a shortcut preset is bound to. Lists the windows
    /// the user already has open (that is the shortest path: the programs they mean
    /// are usually running), keeps already-bound-but-not-running choices visible,
    /// and still offers 浏览… for a single program file anywhere else.
    /// </summary>
    internal sealed class ProgramPickerForm : MotionForm
    {
        private readonly AppSettings _settings;
        private readonly string _excludePresetId;
        private readonly MSearchBox _search;
        private readonly MListView _list;
        private readonly Label _status;
        private List<MListItem> _allRows = new List<MListItem>();
        // Chosen process names survive search-filter changes (including choices
        // currently hidden by the query). Names are normalized, case-insensitive.
        private readonly HashSet<string> _selectedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _visibleProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _syncingSelection;

        /// <summary>First chosen process; kept for callers/tests using one target.</summary>
        public string ProcessName { get; private set; }
        /// <summary>All chosen processes in list order, then hidden selected ones sorted.</summary>
        public List<string> ProcessNames { get; private set; }

        public ProgramPickerForm(AppSettings settings, string excludePresetId, IEnumerable<string> selectedProcesses = null)
        {
            _settings = settings;
            _excludePresetId = excludePresetId;
            ProcessName = "";
            ProcessNames = new List<string>();
            if (selectedProcesses != null)
            {
                foreach (string selected in selectedProcesses)
                {
                    string normalized = ConfigStore.NormalizeProcessName(selected);
                    if (normalized.Length > 0) _selectedProcesses.Add(normalized);
                }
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
            Text = "绑定程序";
            ClientSize = new Size(Theme.S(600), Theme.S(520));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            int top = Theme.DialogHeader(this, "绑定程序",
                "选择打开时自动切换到这套快捷键的程序。按住 Ctrl 或 Shift 可多选。");

            _search = new MSearchBox();
            _search.CueText = "搜索程序…";
            _search.SearchTextChanged += delegate { ApplyFilter(); };
            _search.SetBounds(Theme.S(24), top, ClientSize.Width - Theme.S(48), Theme.S(Theme.CtrlHeight));
            Controls.Add(_search);

            MCard listCard = new MCard();
            listCard.Padding = new Padding(1);
            listCard.Radius = Theme.RadiusCard;
            listCard.SetBounds(Theme.S(24), top + Theme.S(Theme.CtrlHeight) + Theme.S(10),
                ClientSize.Width - Theme.S(48), ClientSize.Height - top - Theme.S(Theme.CtrlHeight) - Theme.S(112));
            Controls.Add(listCard);

            _list = new MListView();
            _list.RowHeight = Theme.S(46);
            _list.EmptyText = "没有匹配的程序\r\n用「浏览…」添加程序文件";
            _list.MultiSelect = true;
            _list.ItemActivated += delegate { AcceptSelected(); };
            _list.SelectionChanged += delegate
            {
                if (_syncingSelection) return;
                SyncSelectionFromList();
                UpdateSelectionStatus();
            };
            listCard.Controls.Add(_list);
            _list.SetBounds(1, 1, listCard.ClientSize.Width - 2, listCard.ClientSize.Height - 2);
            Theme.ClipToRounded(_list, Theme.RadiusCard - 1);

            // Buttons are sized from their own text: a fixed width clips "浏览…"
            // as soon as the system font renders wider than the design assumed.
            int gap = Theme.S(8);
            int buttonPad = Theme.S(30);
            int browseWidth = Math.Max(Theme.S(88),
                Theme.Measure("浏览…", Theme.BodyStrong).Width + buttonPad);
            int cancelWidth = Math.Max(Theme.S(88),
                Theme.Measure("取消", Theme.BodyStrong).Width + buttonPad);
            int okWidth = Math.Max(Theme.S(88),
                Theme.Measure("绑定", Theme.BodyStrong).Width + buttonPad);
            int buttonTop = ClientSize.Height - Theme.S(62);
            int buttonHeight = Theme.S(34);
            int right = ClientSize.Width - Theme.S(24);
            int okLeft = right - okWidth;
            int cancelLeft = okLeft - gap - cancelWidth;
            int browseLeft = cancelLeft - gap - browseWidth;

            _status = Theme.MakeLabel("", Theme.Caption, Theme.TextTertiary,
                Theme.S(24), buttonTop, Math.Max(Theme.S(120), browseLeft - Theme.S(12) - Theme.S(24)), Theme.S(20));
            Controls.Add(_status);

            MButton browse = new MButton();
            browse.Text = "浏览…";
            browse.Kind = MButtonKind.Subtle;
            browse.SetBounds(browseLeft, buttonTop, browseWidth, buttonHeight);
            browse.Click += delegate { Browse(); };
            Controls.Add(browse);

            MButton cancel = new MButton();
            cancel.Text = "取消";
            cancel.Kind = MButtonKind.Secondary;
            cancel.SetBounds(cancelLeft, buttonTop, cancelWidth, buttonHeight);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            MButton ok = new MButton();
            ok.Text = "绑定";
            ok.Kind = MButtonKind.Primary;
            ok.SetBounds(okLeft, buttonTop, okWidth, buttonHeight);
            ok.Click += delegate { AcceptSelected(); };
            Controls.Add(ok);

            LoadPrograms();
            Native.SetDarkTitleBar(Handle, Theme.IsDark);
        }

        private void LoadPrograms()
        {
            List<string> names = new List<string>();
            HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string self = ConfigStore.NormalizeProcessName(Process.GetCurrentProcess().ProcessName);
            try
            {
                Process[] processes = Process.GetProcesses();
                for (int i = 0; i < processes.Length; i++)
                {
                    Process process = processes[i];
                    try
                    {
                        if (process.MainWindowHandle == IntPtr.Zero) continue;
                        string name = ConfigStore.NormalizeProcessName(process.ProcessName);
                        if (name.Length == 0) continue;
                        if (string.Equals(name, self, StringComparison.OrdinalIgnoreCase)) continue;
                        if (running.Add(name)) names.Add(name);
                    }
                    catch { }
                    finally { process.Dispose(); }
                }
            }
            catch { }

            // Existing bindings must stay visible and removable even when their
            // program is not running at the moment. Other non-running programs
            // enter the list only when explicitly added through Browse….
            foreach (string boundName in _selectedProcesses)
            {
                if (!running.Contains(boundName)) names.Add(boundName);
            }
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            _allRows = new List<MListItem>();
            for (int i = 0; i < names.Count; i++)
            {
                string process = names[i];
                if (process.Length == 0) continue;
                bool isRunning = running.Contains(process);
                ShortcutPreset bound = ShortcutSets.FindByProcess(_settings, process);
                string hint = bound == null
                    ? (isRunning ? "未绑定" : "当前预设")
                    : (string.Equals(bound.Id, _excludePresetId, StringComparison.Ordinal)
                        ? "当前预设"
                        : "已绑定「" + bound.Name + "」");
                _allRows.Add(new ChoiceListItem(process, isRunning ? "运行中" : "未运行",
                    process + ".exe", hint, "", process));
            }
            ApplyFilter();
        }

        private void SyncSelectionFromList()
        {
            // Only rows touched by the current filter are re-read; choices hidden
            // by a search stay selected and are returned when the user confirms.
            foreach (string process in _visibleProcesses) _selectedProcesses.Remove(process);
            foreach (MListItem item in _list.SelectedItems)
            {
                ChoiceListItem row = item as ChoiceListItem;
                string process = row == null ? null : row.Tag as string;
                if (!string.IsNullOrEmpty(process)) _selectedProcesses.Add(process);
            }
        }

        private void UpdateSelectionStatus()
        {
            if (_visibleProcesses.Count == 0)
            {
                _status.Text = "没有匹配的程序";
                return;
            }
            if (_selectedProcesses.Count > 0)
                _status.Text = "已选 " + _selectedProcesses.Count + " 个 · Ctrl / Shift 可多选";
            else
                _status.Text = "共 " + _visibleProcesses.Count + " 个 · 按住 Ctrl 或 Shift 可多选";
        }

        private void ApplyFilter()
        {
            string query = _search == null ? "" : _search.Text.Trim();
            List<MListItem> rows = new List<MListItem>();
            HashSet<string> visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _allRows.Count; i++)
            {
                ChoiceListItem row = _allRows[i] as ChoiceListItem;
                if (row == null) continue;
                if (query.Length > 0 && row.Key.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                rows.Add(row);
                string process = row.Tag as string;
                if (!string.IsNullOrEmpty(process)) visible.Add(process);
            }
            _visibleProcesses = visible;
            _syncingSelection = true;
            try
            {
                _list.SetItems(rows);
                List<int> selectedIndices = new List<int>();
                for (int i = 0; i < rows.Count; i++)
                {
                    ChoiceListItem row = rows[i] as ChoiceListItem;
                    string process = row == null ? null : row.Tag as string;
                    if (!string.IsNullOrEmpty(process) && _selectedProcesses.Contains(process)) selectedIndices.Add(i);
                }
                // With multi-selection, an unbound preset starts with nothing
                // selected. Do not pre-select an arbitrary running program: the
                // user chooses the rows (including a program just added by Browse…)
                // before pressing Bind.
                if (selectedIndices.Count > 0)
                    _list.ApplySelection(selectedIndices, selectedIndices[0]);
            }
            finally { _syncingSelection = false; }
            SyncSelectionFromList();
            UpdateSelectionStatus();
        }

        private void AcceptSelected()
        {
            SyncSelectionFromList();
            if (_selectedProcesses.Count == 0)
            {
                _status.Text = "至少选择一个程序 · 按住 Ctrl 单击可多选";
                return;
            }
            // Visible rows contribute in display order; choices hidden by the
            // current search still belong to the selection and follow sorted.
            List<string> ordered = new List<string>();
            foreach (MListItem item in _list.SelectedItems)
            {
                ChoiceListItem row = item as ChoiceListItem;
                string process = row == null ? null : row.Tag as string;
                if (!string.IsNullOrEmpty(process) && !ordered.Contains(process)) ordered.Add(process);
            }
            List<string> hidden = new List<string>();
            foreach (string process in _selectedProcesses)
            {
                if (!ordered.Contains(process)) hidden.Add(process);
            }
            hidden.Sort(StringComparer.CurrentCultureIgnoreCase);
            ordered.AddRange(hidden);
            if (ordered.Count == 0) return;
            ProcessNames = ordered;
            ProcessName = ordered[0];
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Browse()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择程序";
                dialog.Filter = "程序|*.exe|所有文件|*.*";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                AddBrowsedProgram(dialog.FileName);
            }
        }

        /// <summary>
        /// Adds a file picked in Browse… as a row in this picker and marks that row
        /// selected, but keeps the dialog open. Nothing is bound until the user
        /// presses 绑定; existing choices are kept so they can be reviewed, changed
        /// or cancelled. Choosing the same executable again only re-selects its row.
        /// </summary>
        private void AddBrowsedProgram(string executable)
        {
            string process = ConfigStore.NormalizeProcessName(executable);
            if (process.Length == 0) return;
            SyncSelectionFromList();

            ChoiceListItem target = null;
            for (int i = 0; i < _allRows.Count; i++)
            {
                ChoiceListItem row = _allRows[i] as ChoiceListItem;
                if (row == null) continue;
                string existing = row.Tag as string;
                if (string.Equals(existing, process, StringComparison.OrdinalIgnoreCase))
                {
                    target = row;
                    process = existing;
                    break;
                }
            }
            if (target == null)
            {
                ShortcutPreset bound = ShortcutSets.FindByProcess(_settings, process);
                string hint = bound == null
                    ? "未绑定"
                    : (string.Equals(bound.Id, _excludePresetId, StringComparison.Ordinal)
                        ? "当前预设"
                        : "已绑定「" + bound.Name + "」");
                target = new ChoiceListItem(process, "手动添加", process + ".exe", hint, "", process);
                int insertAt = _allRows.Count;
                for (int i = 0; i < _allRows.Count; i++)
                {
                    ChoiceListItem other = _allRows[i] as ChoiceListItem;
                    string otherName = other == null ? null : other.Tag as string;
                    if (otherName != null
                        && string.Compare(otherName, process, StringComparison.CurrentCultureIgnoreCase) > 0)
                    {
                        insertAt = i;
                        break;
                    }
                }
                _allRows.Insert(insertAt, target);
            }
            _selectedProcesses.Add(process);
            // A search must not hide the program the user just picked; clearing it
            // re-runs the real filter and preserves all previous choices.
            if (!string.IsNullOrEmpty(_search.Text)) _search.Text = "";
            else ApplyFilter();
            _list.EnsureVisible(_allRows.IndexOf(target));
            _list.Focus();
        }
    }
}
