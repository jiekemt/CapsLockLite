using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed partial class MainForm
    {
        private const string PluginHintFull = "Ctrl/Shift 多选 · 拖动排序 · 双击设置 · 右键详情";
        private const string PluginHintMedium = "Ctrl/Shift 多选 · 拖动排序 · 双击设置";
        private const string PluginHintShort = "双击进设置页";

        private MNavItem _navPlugins;
        private Panel _pagePlugins;
        private MListView _pluginList;
        private MCard _pluginListCard;
        private MButton _pluginMarketButton;
        private MSearchBox _pluginSearchBox;
        private string _pluginSearchQuery = "";
        private int _pluginTotalCount;
        private Label _pluginCountLabel;
        private Label _pluginHintLabel;
        private MButton _pluginReloadButton;
        private MButton _pluginOpenButton;
        private ToolTip _pluginTip;

        // Second-level page provided by one plugin.
        private Panel _pluginSettingsHost;
        private MScrollPanel _pluginSettingsScroll;
        private MButton _pluginSettingsBack;
        private Label _pluginSettingsTitle;
        private Label _pluginSettingsSubtitle;
        private IPluginSettingsPage _pluginSettingsPage;
        private IPluginSettingsContext _pluginSettingsContext;
        private Control _pluginSettingsView;
        private string _pluginSettingsPluginId = "";
        private bool _pluginSettingsOpen;

        private Panel BuildPluginsPage()
        {
            Panel page = new Panel();
            page.BackColor = Theme.Background;

            // The page is rebuilt on theme/DPI changes; the previous plugin view
            // belonged to the old control tree and is gone.
            IDisposable stalePage = _pluginSettingsPage as IDisposable;
            if (stalePage != null)
            {
                try { stalePage.Dispose(); }
                catch { }
            }
            _pluginSettingsPage = null;
            _pluginSettingsContext = null;
            _pluginSettingsView = null;
            _pluginSettingsPluginId = "";
            _pluginSettingsOpen = false;
            _pluginMarketView = null;

            if (_pluginTip != null)
            {
                _pluginTip.Dispose();
                _pluginTip = null;
            }

            _pluginTip = new ToolTip();

            // Only page-level maintenance lives on the toolbar. Import, trust,
            // settings and unload remain available from their context actions
            // (and drag/drop, double-click or Delete) without six look-alike buttons.
            _pluginReloadButton = MakePluginButton("重新加载", MButtonKind.Secondary,
                delegate { ReloadPlugins(true); });
            _pluginOpenButton = MakePluginButton("打开目录", MButtonKind.Secondary,
                delegate { OpenPluginFolder(); });
            page.Controls.Add(_pluginReloadButton);
            page.Controls.Add(_pluginOpenButton);

            _pluginMarketButton = MakePluginButton("插件市场", MButtonKind.Primary,
                delegate { OpenPluginMarket(); });
            page.Controls.Add(_pluginMarketButton);

            _pluginSearchBox = new MSearchBox();
            _pluginSearchBox.CueText = "搜索插件名称、ID 或作者…";
            _pluginSearchBox.Text = _pluginSearchQuery;
            _pluginSearchBox.SearchTextChanged += delegate
            {
                _pluginSearchQuery = (_pluginSearchBox.Text ?? "").Trim();
                RefreshPlugins();
            };
            page.Controls.Add(_pluginSearchBox);

            _pluginListCard = new MCard();
            _pluginListCard.Padding = new Padding(1);
            // Same rounded raised surface as the shortcut list: the full-bleed list
            // child is clipped to the concentric inner radius instead of using
            // square corners of its own.
            _pluginListCard.Radius = Theme.RadiusCard;
            page.Controls.Add(_pluginListCard);

            _pluginList = new MListView();
            _pluginList.RowHeight = Theme.S(58);
            _pluginList.HeaderHeight = Theme.S(38);
            _pluginList.MultiSelect = true;
            _pluginList.AllowReorder = true;
            _pluginList.EmptyText = "还没有插件\r\n从插件市场安装，或把 .cs / .zip 拖进窗口导入";
            _pluginList.HeaderPainter = delegate(Graphics g, Rectangle r)
            {
                Theme.Prepare(g);
                using (SolidBrush b = new SolidBrush(Theme.Surface))
                    g.FillRectangle(b, r);
                TextRenderer.DrawText(g, "插件", Theme.CaptionStrong,
                    new Rectangle(Theme.S(18), r.Y, Theme.S(200), r.Height), Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "动作", Theme.CaptionStrong,
                    new Rectangle(r.Right - Theme.S(168), r.Y, Theme.S(70), r.Height), Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "状态", Theme.CaptionStrong,
                    new Rectangle(r.Right - Theme.S(80), r.Y, Theme.S(60), r.Height), Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
            };
            _pluginList.ItemActivated += delegate { OpenPluginSettings(); };
            _pluginList.SelectionChanged += delegate { UpdatePluginButtons(); UpdatePluginCount(); };
            _pluginList.ItemContextRequested += delegate { ShowPluginMenu(); };
            _pluginList.EmptyContextRequested += delegate { ShowEmptyPluginMenu(); };
            _pluginList.ItemDeleteRequested += delegate { RemovePlugin(); };
            _pluginList.ItemsReordered += delegate(object sender, MListReorderEventArgs e) { ReorderPlugins(e); };
            _pluginListCard.Controls.Add(_pluginList);
            Theme.ClipToRounded(_pluginList, Theme.RadiusCard - 1);

            _pluginCountLabel = Theme.MakeLabel("共 0 个插件", Theme.Caption, Theme.TextTertiary,
                0, 0, Theme.S(200), Theme.S(18));
            page.Controls.Add(_pluginCountLabel);

            _pluginHintLabel = Theme.MakeLabel(PluginHintFull, Theme.Caption, Theme.TextTertiary,
                0, 0, Theme.S(320), Theme.S(18));
            _pluginHintLabel.TextAlign = ContentAlignment.MiddleRight;
            _pluginHintLabel.AutoEllipsis = true;
            page.Controls.Add(_pluginHintLabel);

            // ---- second-level settings page (hidden until a plugin is opened) ----
            _pluginSettingsHost = new Panel();
            _pluginSettingsHost.BackColor = Theme.Background;
            _pluginSettingsHost.Visible = false;
            page.Controls.Add(_pluginSettingsHost);

            _pluginSettingsBack = MakePluginButton("← 返回", MButtonKind.Secondary,
                delegate { ClosePluginSecondary(); });
            _pluginSettingsHost.Controls.Add(_pluginSettingsBack);

            _pluginSettingsTitle = Theme.MakeLabel("", Theme.Subtitle, Theme.TextPrimary,
                0, 0, Theme.S(300), Theme.S(24));
            _pluginSettingsHost.Controls.Add(_pluginSettingsTitle);

            _pluginSettingsSubtitle = Theme.MakeLabel("", Theme.Caption, Theme.TextTertiary,
                0, 0, Theme.S(400), Theme.S(18));
            _pluginSettingsHost.Controls.Add(_pluginSettingsSubtitle);

            _pluginSettingsScroll = new MScrollPanel();
            _pluginSettingsHost.Controls.Add(_pluginSettingsScroll);

            if (_pluginMarketOpen) RestorePluginMarketAfterBuild();

            return page;
        }

        private MButton MakePluginButton(string text, MButtonKind kind, EventHandler click)
        {
            MButton button = new MButton();
            button.Text = text;
            button.Kind = kind;
            button.Font = Theme.BodyStrong;
            button.Click += click;
            return button;
        }

        private void LayoutPluginsPage()
        {
            if (_pagePlugins == null || _pluginList == null) return;
            int w = _pagePlugins.ClientSize.Width;
            int h = _pagePlugins.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            int ctrl = Theme.S(Theme.CtrlHeight);
            int gap = Theme.S(8);
            int right = w;

            int openW = Theme.S(84);
            int reloadW = Theme.S(84);

            _pluginOpenButton.SetBounds(right - openW, 0, openW, ctrl);
            right -= openW + gap;
            _pluginReloadButton.SetBounds(right - reloadW, 0, reloadW, ctrl);
            right -= reloadW + gap;

            int marketW = Math.Max(Theme.S(96), Theme.Measure("插件市场", Theme.BodyStrong).Width + Theme.S(30));
            _pluginMarketButton.SetBounds(0, 0, marketW, ctrl);
            int searchLeft = marketW + gap;
            int searchW = right - searchLeft;
            if (searchW < Theme.S(72))
            {
                _pluginSearchBox.Visible = false;
            }
            else
            {
                _pluginSearchBox.Visible = true;
                _pluginSearchBox.SetBounds(searchLeft, 0, searchW, ctrl);
            }

            int footer = Theme.S(22);
            int cardTop = ctrl + Theme.S(12);
            _pluginListCard.SetBounds(0, cardTop, w,
                Math.Max(Theme.S(80), h - cardTop - footer - Theme.S(8)));
            _pluginList.SetBounds(1, 1,
                Math.Max(1, _pluginListCard.ClientSize.Width - 2),
                Math.Max(1, _pluginListCard.ClientSize.Height - 2));

            _pluginCountLabel.SetBounds(0, h - footer, Math.Max(Theme.S(80), w / 2), footer);
            int hintWidth = Math.Max(Theme.S(80), w - w / 2);
            _pluginHintLabel.SetBounds(w / 2, h - footer, hintWidth, footer);
            if (Theme.Measure(PluginHintFull, Theme.Caption).Width <= hintWidth)
                _pluginHintLabel.Text = PluginHintFull;
            else if (Theme.Measure(PluginHintMedium, Theme.Caption).Width <= hintWidth)
                _pluginHintLabel.Text = PluginHintMedium;
            else
                _pluginHintLabel.Text = PluginHintShort;

            if (_pluginSettingsHost != null)
            {
                _pluginSettingsHost.SetBounds(0, 0, w, h);
                _pluginSettingsBack.SetBounds(0, Theme.S(4), Theme.S(88), ctrl);
                LayoutPluginSettingsHeader();
                _pluginSettingsScroll.SetBounds(0, Theme.S(58), w,
                    Math.Max(Theme.S(80), h - Theme.S(58)));
                LayoutPluginSettingsView();
            }
        }

        private void LayoutPluginSettingsHeader()
        {
            if (_pluginSettingsTitle == null || _pluginSettingsSubtitle == null) return;
            int hostWidth = _pluginSettingsHost != null && _pluginSettingsHost.Width > 0
                ? _pluginSettingsHost.Width
                : (_pagePlugins != null ? _pagePlugins.ClientSize.Width : 0);
            int titleLeft = Theme.S(100);
            int titleWidth = Math.Max(Theme.S(120), hostWidth - titleLeft);
            Theme.SetOpticalBounds(_pluginSettingsTitle, titleLeft, Theme.S(0), titleWidth, Theme.S(26));
            Theme.SetOpticalBounds(_pluginSettingsSubtitle, titleLeft, Theme.S(28), titleWidth,
                Theme.LineHeight(Theme.Caption));
        }

        private void LayoutPluginSettingsView()
        {
            if (_pluginSettingsView == null || _pluginSettingsScroll == null) return;
            // Width is owned by the scroll host; only make sure the plugin view has
            // a usable height when it forgot to set one.
            if (_pluginSettingsView.Height <= 0)
                _pluginSettingsView.Height = Theme.S(420);
        }

        private PluginStatus SelectedPlugin
        {
            get
            {
                if (_pluginList == null) return null;
                PluginListItem item = _pluginList.SelectedItem as PluginListItem;
                return item == null ? null : item.Plugin;
            }
        }

        /// <summary>Every selected plugin, in list order (never null).</summary>
        private List<PluginStatus> SelectedPlugins
        {
            get
            {
                List<PluginStatus> plugins = new List<PluginStatus>();
                if (_pluginList == null) return plugins;
                foreach (MListItem item in _pluginList.SelectedItems)
                {
                    PluginListItem row = item as PluginListItem;
                    if (row != null && row.Plugin != null) plugins.Add(row.Plugin);
                }
                return plugins;
            }
        }

        /// <summary>
        /// Plugin files in the order the user arranged them. Unknown files keep
        /// the loader's (path-sorted) order after the known ones, so importing or
        /// renaming a plugin never shuffles the rows the user already placed.
        /// </summary>
        /// <summary>
        /// Stable identity used for display ordering. Loaded plugins are identified by
        /// their plugin Id (unique in the host), never by their source file name: every
        /// market package is installed as plugin.cs inside its own id folder. Plugins
        /// that are not loaded (untrusted, compile error, duplicate Id) use their file
        /// path so that two broken candidates named plugin.cs still both remain visible.
        /// </summary>
        internal static string PluginOrderKey(PluginStatus plugin)
        {
            if (plugin == null) return "";
            if (plugin.IsLoaded && !string.IsNullOrEmpty(plugin.Id)) return plugin.Id;
            string path = plugin.FilePath ?? "";
            if (path.Length == 0) return string.IsNullOrEmpty(plugin.FileName) ? "" : "file:" + plugin.FileName;
            try
            {
                string root = Path.GetFullPath(PluginRuntime.PluginDirectory).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(path);
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) path = full.Substring(root.Length);
                else path = full;
            }
            catch { }
            return "file:" + path.Replace('\\', '/').ToLowerInvariant();
        }

        /// <summary>
        /// Orders plugins for display without using the file name as a unique key.
        /// New saved order entries are PluginOrderKey values (plugin Ids); entries
        /// saved by older builds are bare file names and are still honoured as a
        /// compatibility fallback. Every plugin is appended exactly once.
        /// </summary>
        internal static List<PluginStatus> OrderPluginsForDisplay(IList<PluginStatus> plugins, IList<string> wanted)
        {
            List<PluginStatus> ordered = new List<PluginStatus>();
            if (plugins == null) return ordered;
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (wanted != null)
            {
                for (int i = 0; i < wanted.Count; i++)
                {
                    string name = wanted[i];
                    if (string.IsNullOrEmpty(name)) continue;
                    for (int j = 0; j < plugins.Count; j++)
                    {
                        PluginStatus plugin = plugins[j];
                        if (plugin == null) continue;
                        string key = PluginOrderKey(plugin);
                        if (key.Length == 0 || used.Contains(key)) continue;
                        bool matches = string.Equals(key, name, StringComparison.OrdinalIgnoreCase)
                            || (!string.IsNullOrEmpty(plugin.FileName)
                                && string.Equals(plugin.FileName, name, StringComparison.OrdinalIgnoreCase));
                        if (!matches) continue;
                        ordered.Add(plugin);
                        used.Add(key);
                        break;
                    }
                }
            }
            for (int i = 0; i < plugins.Count; i++)
            {
                PluginStatus plugin = plugins[i];
                if (plugin == null) continue;
                string key = PluginOrderKey(plugin);
                if (used.Add(key)) ordered.Add(plugin);
            }
            return ordered;
        }

        private List<PluginStatus> OrderedPlugins()
        {
            return OrderPluginsForDisplay(PluginRuntime.Plugins, _settings == null ? null : _settings.PluginOrder);
        }

        private void RefreshPlugins()
        {
            if (_pluginList == null) return;

            // Keep the selection across reload/import/delete/reorder by file path.
            HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PluginStatus leadPlugin = SelectedPlugin;
            string leadPath = leadPlugin == null ? null : leadPlugin.FilePath;
            foreach (MListItem item in _pluginList.SelectedItems)
            {
                PluginListItem row = item as PluginListItem;
                if (row != null && row.Plugin != null) keep.Add(row.Plugin.FilePath);
            }

            List<PluginStatus> ordered = OrderedPlugins();
            _pluginTotalCount = ordered.Count;
            List<PluginStatus> visible = new List<PluginStatus>();
            string query = (_pluginSearchQuery ?? "").Trim();
            for (int i = 0; i < ordered.Count; i++)
            {
                if (query.Length == 0 || PluginMatchesQuery(ordered[i], query)) visible.Add(ordered[i]);
            }
            List<MListItem> rows = new List<MListItem>();
            Dictionary<string, int> loadedNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < visible.Count; i++)
            {
                PluginStatus plugin = visible[i];
                if (plugin == null || !plugin.IsLoaded) continue;
                string nameKey = PluginNameRules.NormalizeKey(plugin.Name);
                if (nameKey.Length == 0) continue;
                int count;
                loadedNameCounts.TryGetValue(nameKey, out count);
                loadedNameCounts[nameKey] = count + 1;
            }
            for (int i = 0; i < visible.Count; i++)
            {
                PluginStatus plugin = visible[i];
                bool sameName = false;
                if (plugin != null && plugin.IsLoaded)
                {
                    string nameKey = PluginNameRules.NormalizeKey(plugin.Name);
                    int count;
                    sameName = nameKey.Length > 0
                        && loadedNameCounts.TryGetValue(nameKey, out count) && count > 1;
                }
                rows.Add(new PluginListItem(plugin, sameName));
            }
            _pluginList.SetItems(rows);

            List<int> restore = new List<int>();
            int lead = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                PluginListItem row = rows[i] as PluginListItem;
                if (row == null || row.Plugin == null) continue;
                if (keep.Contains(row.Plugin.FilePath)) restore.Add(i);
                if (leadPath != null && row.Plugin.FilePath == leadPath) lead = i;
            }
            if (restore.Count > 0)
            {
                if (lead < 0) lead = restore[0];
                _pluginList.ApplySelection(restore, lead);
            }

            UpdatePluginCount();
            UpdatePluginButtons();
        }

        private static bool HasSameNameLoadedPlugins()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (PluginStatus plugin in PluginRuntime.SnapshotPlugins())
            {
                if (plugin == null || !plugin.IsLoaded) continue;
                string key = PluginNameRules.NormalizeKey(plugin.Name);
                if (key.Length == 0) continue;
                if (!seen.Add(key)) return true;
            }
            return false;
        }

        private static bool PluginMatchesQuery(PluginStatus plugin, string query)
        {
            if (plugin == null) return false;
            if (ContainsQuery(plugin.Name, query) || ContainsQuery(plugin.Id, query)
                || ContainsQuery(plugin.Author, query) || ContainsQuery(plugin.Description, query)
                || ContainsQuery(plugin.Version, query) || ContainsQuery(plugin.FileName, query)
                || ContainsQuery(plugin.Error, query)) return true;
            if (plugin.Actions != null)
            {
                for (int i = 0; i < plugin.Actions.Count; i++)
                {
                    ActionDef action = plugin.Actions[i];
                    if (action == null) continue;
                    if (ContainsQuery(action.Name, query) || ContainsQuery(action.Description, query)
                        || ContainsQuery(action.Id, query)) return true;
                }
            }
            return false;
        }

        private static bool ContainsQuery(string text, string query)
        {
            return !string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(query)
                && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void UpdatePluginButtons()
        {
            if (_pluginReloadButton == null) return;
            _pluginReloadButton.Enabled = true;
            if (_pluginOpenButton != null) _pluginOpenButton.Enabled = true;
        }

        /// <summary>
        /// The list already moved the rows; store that exact order so a reload
        /// puts every plugin back where the user left it.
        /// </summary>
        /// <summary>
        /// Footer counter: plugin total, or "已选 N 条" once several rows are
        /// picked. One place so every refresh and click agrees.
        /// </summary>
        private void UpdatePluginCount()
        {
            if (_pluginCountLabel == null) return;
            int visible = _pluginList == null ? 0 : _pluginList.Items.Count;
            int total = _pluginTotalCount;
            int picked = _pluginList == null ? 0 : _pluginList.SelectedCount;
            if (picked > 1)
                _pluginCountLabel.Text = "已选 " + picked + " 条 · 共 " + total + " 个插件";
            else if (!string.IsNullOrEmpty((_pluginSearchQuery ?? "").Trim()))
                _pluginCountLabel.Text = "匹配 " + visible + " 条 · 共 " + total + " 个插件";
            else
                _pluginCountLabel.Text = "共 " + total + " 个插件";
        }

        /// <summary>
        /// Row menu for the plugin list: details and (when the plugin has one)
        /// its settings page for a single row, trust and remove for the whole
        /// selection. Double-click / Enter opens the settings page instead.
        /// </summary>
        private void ShowPluginMenu()
        {
            if (_pluginSettingsOpen || _pluginMarketOpen) return;
            List<PluginStatus> selected = SelectedPlugins;
            if (selected.Count == 0) return;

            int n = selected.Count;
            MPopupMenu menu = new MPopupMenu();
            if (n == 1)
            {
                menu.AddItem("插件详情…", "", delegate { ShowPluginDetails(); });
                if (selected[0].HasSettings)
                    menu.AddItem("插件设置…", "Enter", delegate { OpenPluginSettings(); });
            }

            bool anyTrustable = false;
            bool anyTrusted = false;
            for (int i = 0; i < selected.Count; i++)
            {
                PluginStatus candidate = selected[i];
                if (candidate == null) continue;
                if (candidate.FileExists && !candidate.IsLoaded && !candidate.Trusted) anyTrustable = true;
                if (candidate.Trusted) anyTrusted = true;
            }

            // Trust stays visible even when there is nothing left to trust, so the
            // menu keeps the same three actions the page documents.
            menu.AddItem(n == 1 ? "信任此插件…" : "信任选中 (" + n + ")…", "",
                delegate { TrustSelectedPlugin(); }, anyTrustable);
            menu.AddItem(n == 1 ? "取消信任…" : "取消信任选中 (" + n + ")…", "",
                delegate { UntrustSelectedPlugins(); }, anyTrusted);

            menu.AddItem(n == 1 ? "卸载插件…" : "卸载选中 (" + n + ")…", "Delete",
                delegate { RemovePlugin(); });
            menu.ShowAt(Cursor.Position);
        }

        /// <summary>
        /// Right-click on the blank part of the plugin list: page-level commands
        /// only, so an empty list still has a way forward.
        /// </summary>
        private void ShowEmptyPluginMenu()
        {
            if (_pluginSettingsOpen || _pluginMarketOpen) return;

            MPopupMenu menu = new MPopupMenu();
            menu.AddItem("打开插件市场", "", delegate { OpenPluginMarket(); }, true);
            menu.AddItem("导入插件…", "", delegate { ImportPlugins(); }, true);
            menu.AddItem("重新加载插件", "F5", delegate { ReloadPlugins(true); }, true);
            menu.AddItem("打开插件目录", "", delegate { OpenPluginFolder(); }, true);
            if (_pluginList.Items.Count > 0)
            {
                menu.AddSeparator();
                menu.AddItem("全选", "Ctrl+A", delegate { _pluginList.SelectAll(); }, true);
            }
            menu.ShowAt(Cursor.Position);
        }

        private void ReorderPlugins(MListReorderEventArgs args)
        {
            if (args == null || args.Count <= 0) return;
            List<string> order = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MListItem item in _pluginList.Items)
            {
                PluginListItem row = item as PluginListItem;
                if (row == null || row.Plugin == null) continue;
                string key = PluginOrderKey(row.Plugin);
                if (key.Length > 0 && seen.Add(key)) order.Add(key);
            }
            _settings.PluginOrder = order;
            SaveQuiet();
            RefreshPlugins();
            ShowStatus("已调整 " + args.Count + " 个插件的顺序", MInfoSeverity.Success);
        }

        private void TrustSelectedPlugin()
        {
            List<PluginStatus> targets = new List<PluginStatus>();
            List<PluginStatus> selected = SelectedPlugins;
            for (int i = 0; i < selected.Count; i++)
            {
                PluginStatus candidate = selected[i];
                if (candidate != null && candidate.FileExists && !candidate.IsLoaded && !candidate.Trusted)
                    targets.Add(candidate);
            }
            if (targets.Count == 0) return;

            // Remember the reviewed content hashes. Loading may migrate the source
            // into its plugin folder and delete the staged path, so hashing that old
            // path after TrustFiles would report a loaded plugin as failed.
            List<string> targetHashes = new List<string>();
            for (int i = 0; i < targets.Count; i++)
            {
                try { targetHashes.Add(PluginRuntime.ComputeHash(targets[i].FilePath)); }
                catch (Exception ex)
                {
                    ShowStatus("读取插件失败：" + ex.Message, MInfoSeverity.Error);
                    return;
                }
            }

            string question;
            if (targets.Count == 1)
            {
                PluginStatus plugin = targets[0];
                string hash = targetHashes[0];
                question = "信任后，这个文件会在本进程中编译并以当前用户权限运行。\r\n\r\n"
                    + "文件：" + plugin.FilePath + "\r\n"
                    + "SHA-256：" + hash + "\r\n\r\n"
                    + "只在你已阅读源码并确认来源时继续。是否信任？";
            }
            else
            {
                StringBuilder names = new StringBuilder();
                for (int i = 0; i < targets.Count && i < 8; i++)
                    names.AppendLine("· " + targets[i].FileName);
                if (targets.Count > 8) names.AppendLine("… 共 " + targets.Count + " 个文件");
                question = "信任后，这 " + targets.Count + " 个文件会在本进程中编译并以当前用户权限运行。\r\n\r\n"
                    + names.ToString() + "\r\n"
                    + "只在你已阅读源码并确认来源时继续。是否信任？";
            }

            if (!MDialog.Confirm(this, "信任插件", question, "信任", "取消", MDialogKind.Warning)) return;

            bool all = true;
            PauseEngine();
            try
            {
                List<string> paths = new List<string>();
                for (int i = 0; i < targets.Count; i++) paths.Add(targets[i].FilePath);
                all = PluginRuntime.TrustFiles(paths);
            }
            finally { ResumeEngine(); }

            bool allLoaded = all;
            if (all)
            {
                HashSet<PluginStatus> claimed = new HashSet<PluginStatus>();
                for (int i = 0; i < targets.Count; i++)
                {
                    string targetHash = targetHashes[i];
                    bool foundLoaded = false;
                    foreach (PluginStatus status in PluginRuntime.Plugins)
                    {
                        if (status != null && status.IsLoaded && !claimed.Contains(status)
                            && string.Equals(status.Hash, targetHash, StringComparison.OrdinalIgnoreCase))
                        {
                            // One loaded instance accounts for one selected file. Two
                            // identical sources may hash the same while only one loads.
                            claimed.Add(status);
                            foundLoaded = true;
                            break;
                        }
                    }
                    if (!foundLoaded) { allLoaded = false; break; }
                }
            }
            RefreshPlugins();
            RefreshList();
            bool sameName = HasSameNameLoadedPlugins();
            string message = targets.Count == 1
                ? (allLoaded ? "插件已信任并重新加载。" : (all ? "插件已信任但未能加载，请查看插件列表中的错误原因。" : "插件信任失败，请查看日志。"))
                : (allLoaded ? "已信任并加载 " + targets.Count + " 个插件。" : "部分插件信任或加载失败，请查看插件列表中的错误原因。");
            if (sameName && allLoaded) message += " 存在同名插件，请按插件 Id 区分。";
            ShowStatus(message, allLoaded && !sameName ? MInfoSeverity.Success : (all ? MInfoSeverity.Warning : MInfoSeverity.Error));
        }

        /// <summary>
        /// Drops the trust record of the selected plugins. The files stay on disk
        /// but stop loading until the user trusts them again.
        /// </summary>
        private void UntrustSelectedPlugins()
        {
            List<PluginStatus> targets = new List<PluginStatus>();
            List<PluginStatus> selected = SelectedPlugins;
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i] != null && selected[i].Trusted) targets.Add(selected[i]);
            }
            if (targets.Count == 0) return;

            string question;
            if (targets.Count == 1)
            {
                PluginStatus plugin = targets[0];
                question = "取消信任后，“" + plugin.Name + "”的动作会立即卸载，"
                    + "已绑定它的快捷键会显示为“插件动作未加载”。\r\n\r\n"
                    + "插件文件仍保留在磁盘上，再次使用需要重新信任。是否继续？";
            }
            else
            {
                StringBuilder names = new StringBuilder();
                for (int i = 0; i < targets.Count && i < 8; i++)
                    names.AppendLine("· " + targets[i].Name);
                if (targets.Count > 8) names.AppendLine("… 共 " + targets.Count + " 个插件");
                question = "取消信任这 " + targets.Count + " 个插件？\r\n\r\n"
                    + names.ToString() + "\r\n"
                    + "它们的动作会立即卸载，文件仍保留在磁盘上，再次使用需要重新信任。";
            }
            if (!MDialog.Confirm(this, "取消信任", question, "取消信任", "返回", MDialogKind.Warning)) return;

            bool all = true;
            PauseEngine();
            try
            {
                HashSet<string> hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < targets.Count; i++)
                {
                    if (!string.IsNullOrEmpty(targets[i].Hash)) hashes.Add(targets[i].Hash);
                    try { if (File.Exists(targets[i].FilePath)) hashes.Add(PluginRuntime.ComputeHash(targets[i].FilePath)); } catch { }
                }
                all = PluginRuntime.UntrustHashes(hashes);
            }
            finally { ResumeEngine(); }

            RefreshPlugins();
            RefreshList();
            string message = targets.Count == 1
                ? (all ? "已取消信任；该插件不会再加载。" : "取消信任失败，请查看日志。")
                : (all ? "已取消信任 " + targets.Count + " 个插件。" : "部分插件取消信任失败，请查看日志。");
            ShowStatus(message, all ? MInfoSeverity.Success : MInfoSeverity.Error);
        }

        private void ImportPlugins()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "导入插件";
                dialog.Filter = "插件文件|*.cs;*.zip|C# 插件源文件|*.cs|插件压缩包|*.zip|所有文件|*.*";
                dialog.Multiselect = true;
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                ImportPluginPaths(dialog.FileNames);
            }
        }

        /// <summary>
        /// Shared by the import dialog and by drag &amp; drop. Import only
        /// compiles and inspects the candidate; the user must explicitly trust
        /// the staged source before any plugin code is instantiated.
        /// </summary>
        private void ImportPluginPaths(string[] paths)
        {
            if (paths == null || paths.Length == 0) return;
            if (_pluginSettingsOpen) ClosePluginSettings();
            if (_pluginMarketOpen) ClosePluginMarket();

            IList<PluginImportResult> results;
            PauseEngine();
            try { results = PluginRuntime.ImportPaths(paths); }
            finally { ResumeEngine(); }

            int staged = 0;
            int failed = 0;
            StringBuilder details = new StringBuilder();
            StringBuilder trustList = new StringBuilder();

            for (int i = 0; i < results.Count; i++)
            {
                PluginImportResult result = results[i];
                if (result.Imported)
                {
                    staged++;
                    if (staged <= 6)
                    {
                        trustList.AppendLine("· " + result.DisplayName);
                        trustList.AppendLine("  SHA-256 " + result.Hash);
                    }
                }
                else
                {
                    failed++;
                    details.AppendLine("· " + result.DisplayName + "：" + result.Error);
                    ConfigStore.Log("导入插件失败：" + result.DisplayName + " - " + result.Error);
                }
            }

            if (staged > 6) trustList.AppendLine("……其余 " + (staged - 6) + " 个文件未展开");

            if (staged == 0)
            {
                ShowStatus("没有识别到可用插件", MInfoSeverity.Error);
                string text = "下面这些文件没有通过插件识别，未做任何改动：\r\n\r\n" + details.ToString().TrimEnd();
                if (text.Length > 1200) text = text.Substring(0, 1200) + "…";
                MDialog.Tell(this, "导入插件", text, MDialogKind.Warning);
                return;
            }

            string prompt = "即将信任并启用 " + staged + " 个插件文件。\r\n\r\n"
                + trustList.ToString()
                + "\r\n插件代码是本机代码，会以当前用户权限运行，没有沙箱。"
                + "只应信任你已阅读并确认来源的文件。\r\n\r\n是否信任这些文件？";
            if (!MDialog.Confirm(this, "确认信任插件", prompt, "信任并启用", "取消", MDialogKind.Warning))
            {
                PluginRuntime.DiscardImports(results);
                ShowStatus("已取消导入，未信任任何文件。", MInfoSeverity.Info);
                return;
            }

            bool trusted = true;
            PauseEngine();
            try { trusted = PluginRuntime.TrustImports(results); }
            finally { ResumeEngine(); }

            RefreshPlugins();
            RefreshList();
            SwitchPage("plugins");

            if (!trusted)
            {
                ShowStatus("插件信任库保存失败，未加载这些文件；请检查目录权限。", MInfoSeverity.Error);
                return;
            }

            int loaded = 0;
            StringBuilder loadErrors = new StringBuilder();
            for (int i = 0; i < results.Count; i++)
            {
                PluginImportResult result = results[i];
                if (result == null || !result.Imported || !result.Trusted) continue;
                if (result.Loaded) loaded++;
                else loadErrors.AppendLine("· " + result.DisplayName + "：" + result.Error);
            }

            if (loaded == staged && failed == 0)
            {
                bool sameName = HasSameNameLoadedPlugins();
                string message = "已信任并加载 " + loaded + " 个插件，现在可以在快捷键里绑定";
                if (sameName) message += "；存在同名插件，请按插件 Id 区分";
                ShowStatus(message, sameName ? MInfoSeverity.Warning : MInfoSeverity.Success);
            }
            else if (loaded > 0)
            {
                ShowStatus("已加载 " + loaded + " 个插件；" + (staged - loaded + failed) + " 个未成功",
                    MInfoSeverity.Warning);
                string detail = "部分插件未能加载：\r\n\r\n" + loadErrors.ToString();
                if (failed > 0) detail += "\r\n另有 " + failed + " 个文件未通过导入识别。";
                if (detail.Length > 1200) detail = detail.Substring(0, 1200) + "…";
                MDialog.Tell(this, "部分插件未加载", detail.TrimEnd(), MDialogKind.Warning);
            }
            else
            {
                ShowStatus("插件已写入信任库但未能加载，请查看插件列表中的错误原因。", MInfoSeverity.Error);
                string detail = "以下插件已信任但加载失败（文件已放入对应插件目录，可修正后重新加载或卸载）：\r\n\r\n"
                    + loadErrors.ToString();
                if (detail.Length > 1200) detail = detail.Substring(0, 1200) + "…";
                MDialog.Tell(this, "插件加载失败", detail.TrimEnd(), MDialogKind.Warning);
            }
        }

        /// <summary>
        /// Own-drawn child controls each have their own window, so a drop lands on
        /// the child under the cursor. Every control must accept files itself.
        /// </summary>
        private void AttachDropTargets(Control root)
        {
            if (root == null) return;
            foreach (Control child in root.Controls)
            {
                child.AllowDrop = true;
                child.DragEnter += HandlePluginDragEnter;
                child.DragDrop += HandlePluginDragDrop;
                AttachDropTargets(child);
            }
        }

        private static bool IsPluginFileDrop(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return false;
            string[] files = data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return false;
            for (int i = 0; i < files.Length; i++)
            {
                string extension = Path.GetExtension(files[i]);
                if (string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extension, ".zip", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void HandlePluginDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = IsPluginFileDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void HandlePluginDragDrop(object sender, DragEventArgs e)
        {
            if (!IsPluginFileDrop(e.Data)) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            ImportPluginPaths(files);
        }

        private void ReloadPlugins(bool showStatus)
        {
            if (_pluginSettingsOpen) ClosePluginSettings();
            if (_pluginMarketOpen) ClosePluginMarket();

            PauseEngine();
            try { PluginRuntime.Reload(); }
            finally { ResumeEngine(); }
            RefreshPlugins();
            RefreshList();

            if (!showStatus) return;

            int loaded = 0;
            int failed = 0;
            for (int i = 0; i < PluginRuntime.Plugins.Count; i++)
            {
                if (PluginRuntime.Plugins[i].IsLoaded) loaded++;
                else failed++;
            }
            string message = "已重新加载：" + loaded + " 个插件可用";
            if (failed > 0) message += "，" + failed + " 个失败或未信任";
            if (loaded > 0)
                message += "；旧插件的后台线程可能仍在本次进程中，必要时请重启";
            ShowStatus(message, failed > 0 ? MInfoSeverity.Warning : MInfoSeverity.Success);
        }

        private void RemovePlugin()
        {
            if (_pluginSettingsOpen) ClosePluginSettings();
            if (_pluginMarketOpen) ClosePluginMarket();

            List<PluginStatus> selected = SelectedPlugins;
            if (selected.Count == 0) return;

            bool wasLoaded = false;
            for (int i = 0; i < selected.Count; i++)
            {
                if (selected[i] != null && selected[i].IsLoaded) { wasLoaded = true; break; }
            }

            string question;
            if (selected.Count == 1)
            {
                PluginStatus single = selected[0];
                question = "确定卸载插件“" + single.Name + "”？\r\n\r\n"
                    + "源文件和它的数据目录（settings.json 与插件自己写的配置文件）都会被删除；"
                    + "已经绑定它的快捷键会显示为“插件动作未加载”。";
            }
            else
            {
                StringBuilder names = new StringBuilder();
                for (int i = 0; i < selected.Count && i < 8; i++)
                    names.AppendLine("· " + selected[i].Name);
                if (selected.Count > 8) names.AppendLine("… 共 " + selected.Count + " 个插件");
                question = "确定卸载选中的 " + selected.Count + " 个插件？\r\n\r\n"
                    + names.ToString() + "\r\n"
                    + "它们的源文件和数据目录都会被删除；已经绑定它们的快捷键会显示为“插件动作未加载”。";
            }
            if (wasLoaded)
                question += "\r\n\r\n其中有插件当前已加载。为保证它的后台线程/钩子停止，"
                    + "卸载完成后程序会自动重启，无需手动重新打开。";
            if (!MDialog.Confirm(this, "卸载插件", question, "卸载", "取消", MDialogKind.Warning)) return;

            StopRunningMacros();

            HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < selected.Count; i++)
            {
                PluginStatus plugin = selected[i];
                if (plugin == null) continue;
                if (!string.IsNullOrEmpty(plugin.Hash)) hashSet.Add(plugin.Hash);
                try { if (File.Exists(plugin.FilePath)) hashSet.Add(PluginRuntime.ComputeHash(plugin.FilePath)); } catch { }
            }
            List<string> hashes = new List<string>(hashSet);
            bool hadTrusted = false;
            for (int i = 0; i < hashes.Count; i++)
                if (PluginRuntime.IsHashTrusted(hashes[i])) { hadTrusted = true; break; }

            // Revoke trust and unload before touching files; UntrustHashes reloads once.
            bool untrusted = false;
            PauseEngine();
            try { untrusted = PluginRuntime.UntrustHashes(hashes); }
            finally { ResumeEngine(); }
            if (!untrusted)
            {
                ShowStatus("取消插件信任失败，未删除任何文件，请查看日志。", MInfoSeverity.Error);
                RefreshPlugins();
                RefreshList();
                return;
            }

            int removed = 0;
            int cleaned = 0;
            string failure = null;
            for (int i = 0; i < selected.Count; i++)
            {
                PluginStatus plugin = selected[i];
                try
                {
                    if (File.Exists(plugin.FilePath)) File.Delete(plugin.FilePath);
                    removed++;
                }
                catch (Exception ex)
                {
                    if (failure == null) failure = ex.Message;
                    continue;
                }

                // Leftover settings.json / ini made a reinstall inherit the old
                // configuration, which looked like the uninstall had failed.
                if (RemovePluginData(plugin)) cleaned++;
            }

            if (removed == 0)
            {
                ShowStatus("卸载失败：" + (failure == null ? "插件文件不存在。" : failure),
                    MInfoSeverity.Error);
                return;
            }

            // UntrustHashes may have reloaded while the files still existed (or
            // skipped reloading when no record changed). Re-scan after deletion so
            // untrusted/error rows cannot linger as ghost plugins, and so an active
            // instance is really unloaded before we decide whether a restart is needed.
            PluginRuntime.Reload();
            for (int i = 0; i < selected.Count; i++)
            {
                PluginStatus plugin = selected[i];
                if (plugin == null || string.IsNullOrEmpty(plugin.Id)) continue;
                try
                {
                    if (string.IsNullOrEmpty(plugin.FilePath) || !File.Exists(plugin.FilePath))
                        MarketService.RemoveInstallRecord(plugin.Id);
                }
                catch { }
            }
            RefreshPlugins();
            RefreshList();

            if (wasLoaded)
            {
                // A managed assembly cannot be unloaded. Restarting is the only
                // way to guarantee that code from the removed plugin stops
                // running, and doing it automatically spares the user a manual
                // relaunch.
                StartPluginRestart();
                return;
            }

            string message = selected.Count == 1
                ? "已卸载：" + selected[0].Name
                : "已卸载 " + removed + " 个插件";
            if (cleaned > 0) message += "，并清除了 " + cleaned + " 个数据目录";
            if (hadTrusted) message += "，并清除了信任记录";
            if (failure != null) message += "；部分文件无法删除：" + failure;
            ShowStatus(message, failure == null ? MInfoSeverity.Success : MInfoSeverity.Warning);
        }

        /// <summary>
        /// Deletes the plugin's own folder, but only when it really is
        /// "plugins\&lt;id&gt;". A plugin loaded from a custom folder must never be
        /// removed recursively.
        /// </summary>
        private static bool RemovePluginData(PluginStatus plugin)
        {
            string folder = plugin.DataDirectory;
            if (string.IsNullOrEmpty(folder)) return false;
            try
            {
                string full = Path.GetFullPath(folder).TrimEnd('\\');
                string root = Path.GetFullPath(PluginRuntime.PluginDirectory).TrimEnd('\\');
                if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return false;
                if (!full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return false;
                string leaf = Path.GetFileName(full);
                if (!string.Equals(leaf, plugin.Id, StringComparison.OrdinalIgnoreCase)) return false;
                if (!Directory.Exists(full)) return false;
                FileAttributes attributes = File.GetAttributes(full);
                if ((attributes & FileAttributes.ReparsePoint) != 0) return false;
                Directory.Delete(full, true);
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("删除插件数据目录失败：" + folder + " - " + ex.Message);
                return false;
            }
        }

        private void OpenPluginFolder()
        {
            try
            {
                Directory.CreateDirectory(PluginRuntime.PluginDirectory);
                Process.Start(PluginRuntime.PluginDirectory);
            }
            catch (Exception ex)
            {
                ShowStatus("打开插件目录失败：" + ex.Message, MInfoSeverity.Error);
            }
        }

        /// <summary>
        /// Opens the optional second-level page a plugin provides through
        /// <see cref="IPluginWithSettings"/>. The plugin builds its own view; the
        /// host only supplies the frame, storage and theme hints.
        /// </summary>
        private void OpenPluginSettings()
        {
            PluginStatus plugin = SelectedPlugin;
            if (plugin == null || _pluginSettingsOpen || _pluginMarketOpen) return;

            IPluginWithSettingsSchema schemaProvider = plugin.Instance as IPluginWithSettingsSchema;
            IPluginWithSettings legacyProvider = plugin.Instance as IPluginWithSettings;
            if (schemaProvider == null && legacyProvider == null)
            {
                ShowStatus("该插件没有提供设置页。", MInfoSeverity.Info);
                return;
            }

            IPluginSettingsPage page = null;
            Control view = null;
            bool handedOff = false;
            string pageTitle = null;
            string subtitle = plugin.Name;
            PluginSettingsStore store = new PluginSettingsStore(plugin.Id);
            PluginSettingsContext context = new PluginSettingsContext(plugin.Id, store, this,
                delegate(string message) { ShowStatus(message, MInfoSeverity.Info); },
                delegate(string message) { ShowStatus(message, MInfoSeverity.Error); });

            try
            {
                if (schemaProvider != null)
                {
                    // Preferred path: the plugin supplies only field descriptions;
                    // every pixel and every stored value is handled by the host.
                    PluginSettingsSchema schema = schemaProvider.CreateSettingsSchema();
                    if (schema == null)
                    {
                        ShowStatus("该插件没有提供设置页。", MInfoSeverity.Info);
                        return;
                    }
                    string error;
                    if (!PluginSettingsSchemaRules.Validate(schema, plugin.Instance, out error))
                    {
                        ShowStatus("插件设置描述无效：" + error, MInfoSeverity.Error);
                        return;
                    }
                    view = new PluginSchemaSettingsView(schema, context, plugin.Instance);
                    pageTitle = schema.Title;
                    subtitle = plugin.Name + " · 由 CapsLockLite 统一绘制 · 随当前主题";
                }
                else
                {
                    page = legacyProvider.CreateSettingsPage();
                    if (page == null)
                    {
                        ShowStatus("该插件没有提供设置页。", MInfoSeverity.Info);
                        return;
                    }
                    view = page.CreateView(context);
                    pageTitle = page.Title;
                    subtitle = plugin.Name + " · 插件自绘设置页（旧接口）";
                }
                // The view is now owned by this method and will be handed to the
                // host below; finally must only dispose it on failure/early exit.
                handedOff = true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("打开插件设置失败：" + plugin.Id + " - " + ex);
                ShowStatus("打开插件设置失败：" + ex.Message, MInfoSeverity.Error);
            }
            finally
            {
                if (!handedOff)
                {
                    try { if (view != null) view.Dispose(); } catch { }
                    IDisposable d = page as IDisposable;
                    if (d != null) { try { d.Dispose(); } catch { } }
                }
            }

            if (view == null)
            {
                ShowStatus("插件没有返回设置界面。", MInfoSeverity.Error);
                return;
            }

            PluginSchemaSettingsView hostedView = view as PluginSchemaSettingsView;
            if (hostedView != null)
            {
                string refreshId = plugin.Id;
                hostedView.RefreshRequested += delegate
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed || !_pluginSettingsOpen || _pluginSettingsPluginId != refreshId) return;
                            ClosePluginSettings(false);
                            PluginStatus refreshed = SelectedPlugin;
                            if (refreshed != null && refreshed.Id == refreshId) OpenPluginSettings();
                            RefreshPluginPageFrame();
                        });
                    }
                    catch (InvalidOperationException) { }
                };
            }

            _pluginSettingsPluginId = plugin.Id;
            _pluginSettingsPage = page;
            _pluginSettingsContext = context;
            _pluginSettingsView = view;

            _pluginSettingsTitle.Text = string.IsNullOrEmpty(pageTitle) ? plugin.Name : pageTitle;
            _pluginSettingsSubtitle.Text = subtitle;
            LayoutPluginSettingsHeader();

            _pluginSettingsScroll.SetView(view);

            if (_pagePlugins != null) _pagePlugins.SuspendLayout();
            try
            {
                _pluginSettingsOpen = true;
                SetPluginListVisible(false);
                _pluginSettingsHost.Visible = true;
                _pluginSettingsHost.BringToFront();
                LayoutPluginSettingsView();
                UpdatePluginButtons();
            }
            finally
            {
                if (_pagePlugins != null) _pagePlugins.ResumeLayout(false);
                RefreshPluginPageFrame();
            }
            _pluginSettingsBack.Focus();
            ShowStatus("正在编辑「" + plugin.Name + "」的设置", MInfoSeverity.Info);
        }

        private void ClosePluginSettings()
        {
            ClosePluginSettings(true);
        }

        private void ClosePluginSettings(bool commitFrame)
        {
            SavePluginSettings();

            if (_pluginSettingsView != null)
            {
                _pluginSettingsScroll.SetView(null);
                _pluginSettingsView.Dispose();
                _pluginSettingsView = null;
            }

            IDisposable disposable = _pluginSettingsPage as IDisposable;
            if (disposable != null)
            {
                try { disposable.Dispose(); }
                catch { }
            }

            _pluginSettingsPage = null;
            _pluginSettingsContext = null;
            _pluginSettingsPluginId = "";
            _pluginSettingsOpen = false;

            if (_pagePlugins != null) _pagePlugins.SuspendLayout();
            try
            {
                if (_pluginSettingsHost != null) _pluginSettingsHost.Visible = false;
                SetPluginListVisible(true);
                UpdatePluginButtons();
            }
            finally
            {
                if (_pagePlugins != null) _pagePlugins.ResumeLayout(false);
                if (commitFrame) RefreshPluginPageFrame();
            }
        }

        /// <summary>
        /// Shows or hides the whole plugin-list surface and its second-level host in
        /// one synchronous paint transaction. Without forcing every descendant to
        /// repaint together, the newly shown scroll view can reach the screen before
        /// the opaque host background and header labels have painted, leaving one
        /// or more stale frames of the previous list underneath (visible tearing).
        /// </summary>
        private void RefreshPluginPageFrame()
        {
            CommitSurfaceFrame(_pagePlugins);
        }

        private void SavePluginSettings()
        {
            if (_pluginSettingsContext == null) return;

            // Only write when the page actually changed something; opening and
            // closing a page must not create empty settings files.
            PluginSettingsContext concrete = _pluginSettingsContext as PluginSettingsContext;
            if (concrete != null && !concrete.HasChanges) return;

            try { if (!_pluginSettingsContext.Save() && concrete != null) concrete.Rollback(); }
            catch (Exception ex) { ConfigStore.Log("保存插件设置失败：" + ex.Message); }
        }

        private void SelectPluginById(string id)
        {
            if (_pluginList == null) return;
            for (int i = 0; i < _pluginList.Items.Count; i++)
            {
                PluginListItem item = _pluginList.Items[i] as PluginListItem;
                if (item != null
                    && string.Equals(item.Plugin.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    _pluginList.SelectedIndex = i;
                    return;
                }
            }
        }

        private void SetPluginListVisible(bool visible)
        {
            if (_pluginListCard != null) _pluginListCard.Visible = visible;
            if (_pluginCountLabel != null) _pluginCountLabel.Visible = visible;
            if (_pluginHintLabel != null) _pluginHintLabel.Visible = visible;
            if (_pluginMarketButton != null) _pluginMarketButton.Visible = visible;
            if (_pluginSearchBox != null) _pluginSearchBox.Visible = visible;
            if (_pluginReloadButton != null) _pluginReloadButton.Visible = visible;
            if (_pluginOpenButton != null) _pluginOpenButton.Visible = visible;
        }

        private void ShowPluginDetails()
        {
            PluginStatus plugin = SelectedPlugin;
            if (plugin == null) return;

            StringBuilder body = new StringBuilder();
            body.AppendLine("标识：" + plugin.Id);
            body.AppendLine("版本：" + plugin.Version);
            body.AppendLine("作者：" + (plugin.Author.Length > 0 ? plugin.Author : "（未填写）"));
            body.AppendLine("文件：" + plugin.FilePath);
            body.AppendLine("信任：" + (plugin.Trusted ? "是" : "否"));
            if (!string.IsNullOrEmpty(plugin.Hash)) body.AppendLine("SHA-256：" + plugin.Hash);
            body.AppendLine();
            body.AppendLine("说明：");
            body.AppendLine(plugin.Description.Length > 0 ? plugin.Description : "（未填写）");
            body.AppendLine("设置页：" + (plugin.HasSettings ? "由插件提供（双击此插件，或右键选择“插件设置…”进入）" : "无"));
            List<PluginStatus> sameName = PluginRuntime.FindSameNamePlugins(plugin);
            if (sameName.Count > 0)
            {
                body.AppendLine();
                body.AppendLine("同名插件（名称相同、插件 Id 不同，可共存）：");
                for (int i = 0; i < sameName.Count; i++)
                    body.AppendLine("  · " + sameName[i].Name + "    [" + sameName[i].Id + "]");
                body.AppendLine("动作和数据目录按插件 Id 区分，重名插件不会互相覆盖。");
            }

            if (!plugin.Trusted)
            {
                body.AppendLine();
                body.AppendLine("该文件尚未信任，不会被加载或执行。");
                body.AppendLine("请先阅读源码并确认来源，再右键此插件选择“信任此插件…”。");
            }
            else if (plugin.IsLoaded)
            {
                body.AppendLine();
                body.AppendLine("动作（" + plugin.ActionCount + " 个）：");
                for (int i = 0; i < plugin.Actions.Count; i++)
                {
                    ActionDef def = plugin.Actions[i];
                    body.AppendLine("  · " + def.Category + " · " + def.Name + "    [" + def.Id + "]");
                }
            }
            else
            {
                body.AppendLine();
                body.AppendLine("加载失败：");
                body.AppendLine(plugin.Error);
            }

            string subtitle = plugin.IsLoaded
                ? "动作已经可以在快捷键编辑器的“执行动作”中选择。"
                : "该插件当前不可用，原因见下方。";

            using (TextReportForm dialog = new TextReportForm(
                plugin.Name + "  ·  插件详情", subtitle, body.ToString()))
            {
                dialog.ShowDialog(this);
            }
        }
    }

    /// <summary>
    /// Keyboard rule for the plugin settings sub-page: Backspace acts like its
    /// "← 返回" button, unless focus is in a field that edits or captures text.
    /// </summary>
    internal static class PluginSettingsKeyboard
    {
        /// <summary>The WinForms control that currently owns keyboard focus.</summary>
        public static Control FocusedControl()
        {
            IntPtr handle = Native.GetFocus();
            return handle == IntPtr.Zero ? null : Control.FromHandle(handle);
        }

        public static bool ShouldReturnFromPluginSettings(Keys keyData, string currentPage, bool settingsOpen, Control focused)
        {
            if (keyData != Keys.Back) return false;
            if (!settingsOpen || !string.Equals(currentPage, "plugins", StringComparison.Ordinal)) return false;
            return !AcceptsTextInput(focused);
        }

        /// <summary>
        /// True when Backspace belongs to the focused control. Besides the native
        /// editors this covers the host's custom text/number/key-capture controls.
        /// Read-only text does not consume Backspace because it cannot edit it.
        /// </summary>
        public static bool AcceptsTextInput(Control focused)
        {
            if (focused == null) return false;
            TextBoxBase text = focused as TextBoxBase;
            if (text != null) return !text.ReadOnly;
            UpDownBase upDown = focused as UpDownBase;
            if (upDown != null) return !upDown.ReadOnly;
            ComboBox combo = focused as ComboBox;
            if (combo != null) return combo.DropDownStyle != ComboBoxStyle.DropDownList;
            MTextBox box = focused as MTextBox;
            if (box != null) return !box.ReadOnlyField;
            MTextArea area = focused as MTextArea;
            if (area != null) return !area.ReadOnlyField;
            return focused is MNumberBox || focused is MKeyCapture || focused is MKeyComboField;
        }
    }
}
