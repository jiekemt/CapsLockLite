using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed class MarketPluginEventArgs : EventArgs
    {
        public MarketPluginInfo Info { get; private set; }
        public MarketPluginEventArgs(MarketPluginInfo info) { Info = info; }
    }

    /// <summary>Marketplace secondary page: reviewed links, search and inline row actions.</summary>
    internal sealed class PluginMarketView : Panel, IThemeAware
    {
        private readonly MCard _infoCard;
        private readonly Label _infoTitle;
        private readonly Label _infoDesc;
        private readonly MButton _repoButton;
        private readonly MButton _refreshButton;
        private readonly MButton _filterButton;
        private readonly MSearchBox _searchBox;
        private readonly Label _banner;
        private readonly MCard _listCard;
        private readonly Label _emptyLabel;
        internal const int PageSize = 10;
        private readonly List<MarketRowView> _rows = new List<MarketRowView>();
        private readonly List<MarketPluginInfo> _filtered = new List<MarketPluginInfo>();
        private readonly MButton _pagerPrev;
        private readonly MButton _pagerNext;
        private readonly Label _pagerSummary;
        private readonly List<MButton> _pageButtons = new List<MButton>();
        private readonly List<Label> _pageGaps = new List<Label>();
        private readonly List<Control> _pagerLayoutItems = new List<Control>();
        private readonly Dictionary<string, Image> _iconImages =
            new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        private List<MarketPluginInfo> _plugins = new List<MarketPluginInfo>();
        private bool _pagerVisible;
        private int _page = 1;
        private string _query = "";
        private MarketSortField _sortField = MarketSortField.ListedAt;
        private bool _sortDescending = true;
        private bool _showInstalledOnly;
        private bool _settingFilter;
        private string _notice = "";
        private bool _noticeError;
        private bool _loading;
        private bool _busy;
        private bool _catalogFailed;
        private bool _layingOut;

        public event EventHandler RefreshRequested;
        public event EventHandler<MarketPluginEventArgs> InstallRequested;
        public event Action<string> OpenUrlRequested;
        public event EventHandler FilterChanged;
        public event EventHandler PageChanged;

        public string Query
        {
            get { return _query; }
            set
            {
                _query = value ?? "";
                _settingFilter = true;
                try
                {
                    if (_searchBox != null && _searchBox.Text != _query) _searchBox.Text = _query;
                }
                finally { _settingFilter = false; }
                ApplyFilter(true);
            }
        }

        public MarketSortField SortField
        {
            get { return _sortField; }
            set { _sortField = value; ApplyFilter(true); }
        }

        public bool SortDescending
        {
            get { return _sortDescending; }
            set { _sortDescending = value; ApplyFilter(true); }
        }

        public bool ShowInstalledOnly
        {
            get { return _showInstalledOnly; }
            set
            {
                if (_showInstalledOnly == value) return;
                _showInstalledOnly = value;
                ApplyFilter(true);
            }
        }

        internal int CurrentPage { get { return _page; } }
        internal int FilteredCount { get { return _filtered.Count; } }

        public PluginMarketView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Background;

            _infoCard = new MCard();
            _infoCard.Radius = Theme.RadiusCard;
            _infoCard.Padding = new Padding(1);
            Controls.Add(_infoCard);

            _infoTitle = Theme.MakeLine("为市场开发并贡献插件", Theme.Subtitle, Theme.TextPrimary,
                0, 0, Theme.S(300));
            _infoCard.Controls.Add(_infoTitle);

            _infoDesc = Theme.MakeBlock(
                "按照约定向仓库提交 Pull Request，通过审核后即可上架插件市场。",
                Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(300));
            _infoCard.Controls.Add(_infoDesc);

            _repoButton = new MButton();
            _repoButton.Text = "前往仓库";
            _repoButton.Kind = MButtonKind.Secondary;
            _repoButton.Font = Theme.BodyStrong;
            _repoButton.Click += delegate { RaiseOpenUrl(PluginMarketService.MarketRepoUrl); };
            _infoCard.Controls.Add(_repoButton);

            _searchBox = new MSearchBox();
            _searchBox.CueText = "搜索市场插件名称、作者或描述…";
            _searchBox.SearchTextChanged += delegate
            {
                if (_settingFilter) return;
                _query = (_searchBox.Text ?? "").Trim();
                ApplyFilter(true);
                RaiseFilterChanged();
            };
            Controls.Add(_searchBox);

            _refreshButton = new MButton();
            _refreshButton.Text = "刷新";
            _refreshButton.Kind = MButtonKind.Primary;
            _refreshButton.Font = Theme.BodyStrong;
            _refreshButton.Click += delegate { RaiseRefreshRequested(); };
            Controls.Add(_refreshButton);

            _filterButton = new MButton();
            _filterButton.Text = "筛选 ▾";
            _filterButton.Kind = MButtonKind.Secondary;
            _filterButton.Font = Theme.BodyStrong;
            _filterButton.Click += delegate { ShowSortMenu(); };
            Controls.Add(_filterButton);

            _banner = Theme.MakeBlock("", Theme.Caption, Theme.Warning, 0, 0, Theme.S(200));
            _banner.Visible = false;
            Controls.Add(_banner);

            _listCard = new MCard();
            _listCard.Radius = Theme.RadiusCard;
            _listCard.Padding = new Padding(1);
            _listCard.BackColor = Color.Transparent;
            Controls.Add(_listCard);

            _emptyLabel = Theme.MakeBlock("", Theme.Body, Theme.TextSecondary, 0, 0, Theme.S(300));
            Controls.Add(_emptyLabel);

            // Fixed pager widgets: moving between pages updates text/visibility in
            // place instead of disposing the button that raised the click event.
            _pagerPrev = new MButton();
            _pagerPrev.Text = "上一页";
            _pagerPrev.Kind = MButtonKind.Secondary;
            _pagerPrev.Font = Theme.BodyStrong;
            _pagerPrev.AccessibleName = "上一页";
            _pagerPrev.Visible = false;
            _pagerPrev.Click += delegate { GoToPage(_page - 1); };
            Controls.Add(_pagerPrev);

            _pagerNext = new MButton();
            _pagerNext.Text = "下一页";
            _pagerNext.Kind = MButtonKind.Secondary;
            _pagerNext.Font = Theme.BodyStrong;
            _pagerNext.AccessibleName = "下一页";
            _pagerNext.Visible = false;
            _pagerNext.Click += delegate { GoToPage(_page + 1); };
            Controls.Add(_pagerNext);

            for (int i = 0; i < 7; i++)
            {
                MButton button = new MButton();
                button.Font = Theme.BodyStrong;
                button.Visible = false;
                button.Click += delegate(object sender, EventArgs args)
                {
                    MButton source = sender as MButton;
                    if (source != null && source.Tag is int) GoToPage((int)source.Tag);
                };
                Controls.Add(button);
                _pageButtons.Add(button);
            }
            for (int i = 0; i < 3; i++)
            {
                Label gap = Theme.MakeLine("…", Theme.Body, Theme.TextTertiary, 0, 0, Theme.S(22));
                gap.TextAlign = ContentAlignment.MiddleCenter;
                gap.Visible = false;
                Controls.Add(gap);
                _pageGaps.Add(gap);
            }
            _pagerSummary = Theme.MakeLine("", Theme.Caption, Theme.TextSecondary, 0, 0, Theme.S(160));
            _pagerSummary.TextAlign = ContentAlignment.MiddleRight;
            _pagerSummary.Visible = false;
            Controls.Add(_pagerSummary);

            RefreshButtonState();
        }

        private void RaiseRefreshRequested()
        {
            EventHandler handler = RefreshRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void RaiseOpenUrl(string url)
        {
            Action<string> handler = OpenUrlRequested;
            if (handler != null) handler(url);
        }

        private void RaiseFilterChanged()
        {
            EventHandler handler = FilterChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void ShowSortMenu()
        {
            MPopupMenu menu = new MPopupMenu();
            menu.AddItem("显示全部", "", !_showInstalledOnly, delegate { SetShowInstalledOnly(false); });
            menu.AddItem("显示已安装插件", "", _showInstalledOnly, delegate { SetShowInstalledOnly(true); });
            menu.AddSeparator();
            menu.AddItem("按更新时间排序", "", _sortField == MarketSortField.UpdatedAt,
                delegate { SetSort(MarketSortField.UpdatedAt, _sortDescending); });
            menu.AddItem("按 Star 数量排序", "", _sortField == MarketSortField.Stars,
                delegate { SetSort(MarketSortField.Stars, _sortDescending); });
            menu.AddItem("按收录时间排序", "", _sortField == MarketSortField.ListedAt,
                delegate { SetSort(MarketSortField.ListedAt, _sortDescending); });
            menu.AddSeparator();
            menu.AddItem("升序", "", !_sortDescending, delegate { SetSort(_sortField, false); });
            menu.AddItem("降序", "", _sortDescending, delegate { SetSort(_sortField, true); });
            menu.ShowBelow(_filterButton, true);
        }

        private void SetShowInstalledOnly(bool showInstalledOnly)
        {
            if (_showInstalledOnly == showInstalledOnly) return;
            _showInstalledOnly = showInstalledOnly;
            ApplyFilter(true);
            RaiseFilterChanged();
        }

        private void SetSort(MarketSortField field, bool descending)
        {
            if (_sortField == field && _sortDescending == descending) return;
            _sortField = field;
            _sortDescending = descending;
            ApplyFilter(true);
            RaiseFilterChanged();
        }

        private void RaiseInstallRequested(MarketPluginInfo info)
        {
            EventHandler<MarketPluginEventArgs> handler = InstallRequested;
            if (handler != null) handler(this, new MarketPluginEventArgs(info));
        }

        public void SetLoading(bool loading)
        {
            _loading = loading;
            RefreshButtonState();
            UpdateEmptyState();
            LayoutNow();
        }

        private void RefreshButtonState()
        {
            if (_refreshButton == null) return;
            _refreshButton.Enabled = !_loading && !_busy;
            _refreshButton.Text = _loading ? "刷新中…" : "刷新";
            _refreshButton.Invalidate();
        }

        public void SetBusy(bool busy)
        {
            _busy = busy;
            RefreshButtonState();
            for (int i = 0; i < _rows.Count; i++) _rows[i].SetInteractionEnabled(!_busy);
        }

        public void SetNotice(string text, bool error)
        {
            _notice = text ?? "";
            _noticeError = error;
            ApplyNotice();
            LayoutNow();
        }

        private void ApplyNotice()
        {
            _banner.Text = _notice;
            _banner.ForeColor = _noticeError ? Theme.Danger : Theme.Warning;
            _banner.Visible = _notice.Length > 0;
        }

        public void SetCatalog(MarketCatalogResult catalog)
        {
            _loading = false;
            _catalogFailed = catalog != null && !catalog.Success;
            _plugins = catalog != null && catalog.Success && catalog.Plugins != null
                ? catalog.Plugins : new List<MarketPluginInfo>();
            string notice = "";
            bool error = false;
            if (catalog != null && !catalog.Success)
            {
                notice = "加载失败：" + (catalog.Error ?? "未知错误");
                error = true;
            }
            else if (catalog != null && !string.IsNullOrEmpty(catalog.Warning))
            {
                notice = catalog.Warning;
                error = false;
            }
            _notice = notice;
            _noticeError = error;
            ApplyNotice();
            // Preserve the current page across cache-first refreshes, clamped to the
            // new result count; filters/sort/search explicitly reset it to page one.
            ApplyFilter(false);
            RefreshButtonState();
        }

        private Image IconFor(MarketPluginInfo info)
        {
            if (info == null || info.Manifest == null || !info.Manifest.HasIcon) return null;
            Image image;
            return _iconImages.TryGetValue(info.Manifest.IconSha256, out image) ? image : null;
        }

        internal static int PageCount(int itemCount, int pageSize)
        {
            if (itemCount <= 0) return 1;
            if (pageSize <= 0) pageSize = 1;
            return (itemCount + pageSize - 1) / pageSize;
        }

        internal static int ClampPage(int page, int pageCount)
        {
            if (pageCount < 1) pageCount = 1;
            if (page <= 1) return 1;
            if (page >= pageCount) return pageCount;
            return page;
        }

        /// <summary>
        /// Page numbers a web-style pager shows for a result set: up to five
        /// numbered buttons plus ellipsis gaps (returned as -1). Keeps the first
        /// and last page visible so a long catalogue stays navigable.
        /// </summary>
        internal static List<int> PaginationEntries(int page, int pageCount)
        {
            if (pageCount < 1) pageCount = 1;
            page = ClampPage(page, pageCount);
            List<int> entries = new List<int>();
            if (pageCount <= 7)
            {
                for (int p = 1; p <= pageCount; p++) entries.Add(p);
                return entries;
            }
            SortedSet<int> pages = new SortedSet<int>();
            pages.Add(1);
            pages.Add(pageCount);
            for (int p = page - 1; p <= page + 1; p++)
            {
                if (p >= 1 && p <= pageCount) pages.Add(p);
            }
            if (page <= 3)
            {
                pages.Add(2);
                pages.Add(3);
            }
            if (page >= pageCount - 2)
            {
                pages.Add(pageCount - 2);
                pages.Add(pageCount - 1);
            }
            int previous = -1;
            foreach (int p in pages)
            {
                if (previous >= 0 && p > previous + 1) entries.Add(-1);
                entries.Add(p);
                previous = p;
            }
            return entries;
        }

        private bool PageRowsMatch()
        {
            int start = (_page - 1) * PageSize;
            if (start < 0) start = 0;
            int count = Math.Min(PageSize, Math.Max(0, _filtered.Count - start));
            if (_rows.Count != count) return false;
            for (int i = 0; i < count; i++)
            {
                if (!object.ReferenceEquals(_rows[i].Info, _filtered[start + i])) return false;
            }
            return true;
        }

        private void RebuildPageRows()
        {
            _listCard.SuspendLayout();
            try
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    _listCard.Controls.Remove(_rows[i]);
                    _rows[i].Dispose();
                }
                _rows.Clear();
                int start = Math.Max(0, (_page - 1) * PageSize);
                int end = Math.Min(_filtered.Count, start + PageSize);
                for (int i = start; i < end; i++)
                {
                    MarketPluginInfo info = _filtered[i];
                    if (info == null) continue;
                    MarketRowView row = new MarketRowView(info,
                        delegate(string url) { RaiseOpenUrl(url); },
                        delegate(MarketPluginInfo item) { RaiseInstallRequested(item); });
                    row.SetInteractionEnabled(!_busy);
                    row.MatchesFilter = true;
                    row.IconImage = IconFor(info);
                    _listCard.Controls.Add(row);
                    _rows.Add(row);
                }
            }
            finally { _listCard.ResumeLayout(false); }
        }

        private void ApplyFilter(bool resetPage)
        {
            if (_rows == null) return;
            string query = (_query ?? "").Trim();
            List<MarketPluginInfo> sorted = new List<MarketPluginInfo>();
            for (int i = 0; i < _plugins.Count; i++)
            {
                MarketPluginInfo info = _plugins[i];
                if (MatchesFilter(info, query, _showInstalledOnly)) sorted.Add(info);
            }
            sorted.Sort(delegate(MarketPluginInfo left, MarketPluginInfo right)
            {
                return PluginMarketService.CompareForSort(left, right, _sortField, _sortDescending);
            });
            _filtered.Clear();
            _filtered.AddRange(sorted);
            int pages = PageCount(_filtered.Count, PageSize);
            if (resetPage) _page = 1;
            _page = ClampPage(_page, pages);
            if (PageRowsMatch())
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    _rows[i].MatchesFilter = true;
                    _rows[i].RefreshState();
                }
            }
            else
            {
                RebuildPageRows();
            }
            UpdatePager(pages);
            UpdateEmptyState();
            LayoutNow();
        }

        private void UpdatePager(int pages)
        {
            _pagerVisible = pages > 1;
            _pagerPrev.Visible = _pagerVisible;
            _pagerNext.Visible = _pagerVisible;
            _pagerSummary.Visible = _pagerVisible;
            _pagerLayoutItems.Clear();
            int buttonIndex = 0;
            int gapIndex = 0;
            if (_pagerVisible)
            {
                _pagerPrev.Enabled = _page > 1;
                _pagerNext.Enabled = _page < pages;
                _pagerPrev.AccessibleName = _page > 1 ? "上一页，第 " + (_page - 1) + " 页" : "上一页";
                _pagerNext.AccessibleName = _page < pages ? "下一页，第 " + (_page + 1) + " 页" : "下一页";
                _pagerSummary.Text = "第 " + _page + " / " + pages + " 页 · 共 " + _filtered.Count + " 个插件";
                List<int> entries = PaginationEntries(_page, pages);
                for (int i = 0; i < entries.Count; i++)
                {
                    int entry = entries[i];
                    if (entry < 0)
                    {
                        if (gapIndex < _pageGaps.Count)
                        {
                            Label gap = _pageGaps[gapIndex++];
                            gap.Visible = true;
                            _pagerLayoutItems.Add(gap);
                        }
                        continue;
                    }
                    if (buttonIndex >= _pageButtons.Count) continue;
                    MButton button = _pageButtons[buttonIndex++];
                    button.Tag = entry;
                    button.Text = entry.ToString(CultureInfo.InvariantCulture);
                    button.Kind = entry == _page ? MButtonKind.Primary : MButtonKind.Secondary;
                    button.AccessibleName = entry == _page ? "第 " + entry + " 页（当前页）" : "第 " + entry + " 页";
                    button.Visible = true;
                    button.Invalidate();
                    _pagerLayoutItems.Add(button);
                }
            }
            for (int i = buttonIndex; i < _pageButtons.Count; i++)
            {
                _pageButtons[i].Visible = false;
                _pageButtons[i].Tag = null;
            }
            for (int i = gapIndex; i < _pageGaps.Count; i++) _pageGaps[i].Visible = false;
        }

        private void GoToPage(int page)
        {
            int pages = PageCount(_filtered.Count, PageSize);
            page = ClampPage(page, pages);
            if (page == _page) return;
            _page = page;
            ApplyFilter(false);
            EventHandler handler = PageChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        /// <summary>
        /// Whether a market row represents a plugin that is already installed locally.
        /// LocalConflict covers the existing manually installed plugins; Reinstall,
        /// LocalNewer and UpdateAvailable still have a real installed copy; transient
        /// Downloading/Installing rows stay visible so the action can finish.
        /// </summary>
        internal static bool IsInstalledForFilter(MarketPluginInfo info)
        {
            if (info == null) return false;
            if (info.InstalledLocally) return true;
            switch (info.State)
            {
                case MarketInstallState.Installed:
                case MarketInstallState.UpdateAvailable:
                case MarketInstallState.Reinstall:
                case MarketInstallState.LocalNewer:
                case MarketInstallState.LocalConflict:
                case MarketInstallState.Downloading:
                case MarketInstallState.Installing:
                    return true;
                default:
                    return false;
            }
        }

        internal static bool MatchesFilter(MarketPluginInfo info, string query, bool showInstalledOnly)
        {
            if (info == null || info.Entry == null) return false;
            if (showInstalledOnly && !IsInstalledForFilter(info)) return false;
            string trimmed = (query ?? "").Trim();
            return trimmed.Length == 0 || Matches(info, trimmed);
        }

        private static bool Matches(MarketPluginInfo info, string query)
        {
            if (info == null || info.Entry == null) return false;
            if (Contains(info.Entry.Name, query) || Contains(info.Entry.Repo, query)
                || Contains(info.RepoDescription, query)) return true;
            if (info.Manifest != null)
            {
                if (Contains(info.Manifest.Id, query) || Contains(info.Manifest.Name, query)
                    || Contains(info.Manifest.Author, query) || Contains(info.Manifest.Description, query))
                    return true;
            }
            return false;
        }

        private static bool Contains(string text, string query)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private int VisibleRowCount()
        {
            return _filtered.Count;
        }

        private void UpdateEmptyState()
        {
            int visible = VisibleRowCount();
            bool showEmpty = visible == 0;
            _emptyLabel.Visible = showEmpty;
            _listCard.Visible = !showEmpty;
            if (!showEmpty) return;
            if (_loading && _plugins.Count == 0) _emptyLabel.Text = "正在读取插件市场…";
            else if (_catalogFailed) _emptyLabel.Text = "暂无可显示的插件。";
            else if (_plugins.Count == 0) _emptyLabel.Text = "市场还没有收录插件。";
            else if (_showInstalledOnly && (_query ?? "").Trim().Length > 0) _emptyLabel.Text = "没有匹配的已安装插件。";
            else if (_showInstalledOnly) _emptyLabel.Text = "当前没有已安装的插件。";
            else _emptyLabel.Text = "没有匹配的插件。";
        }

        public void RefreshStates()
        {
            // Installing/uninstalling changes whether a row belongs to the installed-only
            // view; apply the filter over every plugin, then reuse or rebuild the current
            // page's rows as needed. Preserve the current page where possible.
            ApplyFilter(false);
            Invalidate(true);
        }

        public void SetIcon(string iconSha256, byte[] bytes)
        {
            if (string.IsNullOrEmpty(iconSha256) || bytes == null || bytes.Length == 0) return;
            Image image = null;
            lock (_iconImages)
            {
                if (_iconImages.ContainsKey(iconSha256)) return;
                try
                {
                    using (MemoryStream stream = new MemoryStream(bytes))
                    using (Image source = Image.FromStream(stream))
                    {
                        Bitmap bitmap = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
                        using (Graphics graphics = Graphics.FromImage(bitmap))
                        {
                            graphics.Clear(Color.Transparent);
                            graphics.DrawImage(source, 0, 0, source.Width, source.Height);
                        }
                        image = bitmap;
                    }
                }
                catch (Exception ex)
                {
                    ConfigStore.Log("插件市场图标解码失败：" + iconSha256 + " - " + ex.Message);
                    return;
                }
                _iconImages[iconSha256] = image;
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                MarketPluginInfo info = _rows[i].Info;
                if (info != null && info.Manifest != null
                    && string.Equals(info.Manifest.IconSha256, iconSha256, StringComparison.OrdinalIgnoreCase))
                {
                    _rows[i].IconImage = image;
                    _rows[i].Invalidate();
                }
            }
        }

        public void ApplyPalette()
        {
            BackColor = Theme.Background;
            _listCard.BackColor = Color.Transparent;
            ApplyNotice();
            for (int i = 0; i < _rows.Count; i++) _rows[i].RefreshState();
            LayoutNow();
            Invalidate(true);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutNow();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            LayoutNow();
        }

        private void LayoutNow()
        {
            if (_layingOut || Width <= 0) return;
            _layingOut = true;
            try
            {
                int w = Width;
                int padX = Theme.S(26);
                int top = Theme.S(8);
                int innerW = Math.Max(Theme.S(120), w - padX * 2);
                int innerPad = Theme.S(20);
                int ctrlH = Theme.S(Theme.CtrlHeight);
                int gap = Theme.S(8);

                int y = top;
                int cardInnerW = Math.Max(Theme.S(120), innerW - innerPad * 2);
                int titleH = Theme.LineHeight(Theme.Subtitle) + Theme.S(1);
                int repoW = Math.Max(Theme.S(100), Theme.Measure(_repoButton.Text, Theme.BodyStrong).Width + Theme.S(34));
                int textW = Math.Max(Theme.S(120), cardInnerW - repoW - Theme.S(16));
                _infoTitle.SetBounds(innerPad, Theme.S(16), textW, titleH);
                int descY = Theme.S(16) + titleH + Theme.S(6);
                int descH = Theme.BlockHeight(_infoDesc.Text, _infoDesc.Font, textW);
                _infoDesc.SetBounds(innerPad, descY, textW, descH);
                int cardH = Math.Max(descY + descH + Theme.S(16), Theme.S(16) + ctrlH + Theme.S(16));
                _repoButton.SetBounds(innerW - innerPad - repoW, (cardH - ctrlH) / 2, repoW, ctrlH);
                _infoCard.SetBounds(padX, y, innerW, cardH);
                y += cardH + Theme.S(12);

                int refreshW = Math.Max(Theme.S(80), Theme.Measure("刷新中…", Theme.BodyStrong).Width + Theme.S(34));
                int filterW = Math.Max(Theme.S(88), Theme.Measure("筛选 ▾", Theme.BodyStrong).Width + Theme.S(34));
                int rowRight = padX + innerW;
                _filterButton.SetBounds(rowRight - filterW, y, filterW, ctrlH);
                _refreshButton.SetBounds(_filterButton.Left - gap - refreshW, y, refreshW, ctrlH);
                int searchW = Math.Max(Theme.S(120), _refreshButton.Left - gap - padX);
                _searchBox.SetBounds(padX, y, searchW, ctrlH);
                y += ctrlH + Theme.S(8);

                if (_notice.Length > 0)
                {
                    int noticeH = Math.Max(Theme.S(18), Theme.BlockHeight(_notice, Theme.Caption, innerW));
                    _banner.SetBounds(padX, y, innerW, noticeH);
                    _banner.Visible = true;
                    y += noticeH + Theme.S(8);
                }
                else
                {
                    _banner.Visible = false;
                }

                int pageRows = _rows.Count;
                if (pageRows > 0)
                {
                    _listCard.Visible = true;
                    _emptyLabel.Visible = false;
                    int rowH = Theme.S(86);
                    int rowPad = Theme.S(6);
                    for (int i = 0; i < _rows.Count; i++)
                    {
                        _rows[i].SetBounds(Theme.S(4), rowPad + i * rowH, Math.Max(Theme.S(100), innerW - Theme.S(8)), rowH);
                    }
                    int listH = rowPad * 2 + pageRows * rowH;
                    _listCard.SetBounds(padX, y, innerW, listH);
                    _listCard.Invalidate(true);
                    y += listH + Theme.S(8);

                    if (_pagerVisible)
                    {
                        int pagerH = Theme.S(Theme.CtrlHeight);
                        int prevW = Math.Max(Theme.S(72), Theme.Measure("上一页", Theme.BodyStrong).Width + Theme.S(24));
                        int nextW = Math.Max(Theme.S(72), Theme.Measure("下一页", Theme.BodyStrong).Width + Theme.S(24));
                        _pagerPrev.SetBounds(padX, y, prevW, pagerH);
                        int x = _pagerPrev.Right + gap;
                        int pages = PageCount(_filtered.Count, PageSize);
                        int numberW = Math.Max(Theme.S(34), Theme.Measure(pages.ToString(CultureInfo.InvariantCulture), Theme.BodyStrong).Width + Theme.S(16));
                        for (int i = 0; i < _pagerLayoutItems.Count; i++)
                        {
                            Control item = _pagerLayoutItems[i];
                            MButton pageButton = item as MButton;
                            if (pageButton != null)
                            {
                                pageButton.SetBounds(x, y, numberW, pagerH);
                                x += numberW + Theme.S(6);
                            }
                            else
                            {
                                int gapW = Theme.S(22);
                                item.SetBounds(x, y + Math.Max(0, (pagerH - item.Height) / 2), gapW, item.Height);
                                x += gapW + Theme.S(6);
                            }
                        }
                        _pagerNext.SetBounds(x, y, nextW, pagerH);
                        int summaryW = Math.Min(innerW, Math.Max(Theme.S(100),
                            Theme.Measure(_pagerSummary.Text, Theme.Caption).Width + Theme.S(4)));
                        int summaryX = rowRight - summaryW;
                        if (summaryX >= _pagerNext.Right + gap)
                        {
                            _pagerSummary.SetBounds(summaryX, y, summaryW, pagerH);
                        }
                        else
                        {
                            // Narrow windows: put the count summary on its own row
                            // instead of letting it collide with the page buttons.
                            int summaryH = Math.Max(Theme.S(18), Theme.LineHeight(Theme.Caption));
                            _pagerSummary.SetBounds(padX, y + pagerH + gap, innerW, summaryH);
                            y += summaryH + gap;
                        }
                        y += pagerH + Theme.S(10);
                    }
                    else
                    {
                        y += Theme.S(2);
                    }
                }
                else
                {
                    _listCard.Visible = false;
                    _emptyLabel.Visible = true;
                    int emptyH = Math.Max(Theme.S(56), Theme.BlockHeight(_emptyLabel.Text, _emptyLabel.Font, innerW));
                    _emptyLabel.SetBounds(padX, y + Theme.S(10), innerW, emptyH);
                    y += Theme.S(10) + emptyH + Theme.S(12);
                }

                int wanted = Math.Max(Theme.S(80), y + Theme.S(4));
                if (Height != wanted) Height = wanted;
            }
            finally { _layingOut = false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_iconImages)
                {
                    foreach (Image image in _iconImages.Values)
                    {
                        try { image.Dispose(); } catch { }
                    }
                    _iconImages.Clear();
                }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>One self-painted marketplace row with real focusable action buttons.</summary>
    internal sealed class MarketRowView : Control
    {
        private readonly Action<string> _openUrl;
        private readonly Action<MarketPluginInfo> _install;
        private readonly MButton _githubButton;
        private readonly MButton _actionButton;
        private bool _hover;
        private bool _interactionEnabled = true;
        private Rectangle _starRect;
        private Image _roundedIcon;
        private Image _roundedIconSource;
        private int _roundedIconSize;
        private float _roundedIconRadius;
        private float _roundedIconBorderWidth;
        private Color _roundedIconBorderColor;

        public MarketPluginInfo Info { get; private set; }
        public Image IconImage { get; set; }
        public bool MatchesFilter { get; set; }

        public MarketRowView(MarketPluginInfo info, Action<string> openUrl, Action<MarketPluginInfo> install)
        {
            Info = info;
            _openUrl = openUrl;
            _install = install;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;

            _githubButton = new MButton();
            _githubButton.Kind = MButtonKind.Secondary;
            _githubButton.Text = "GitHub";
            _githubButton.Font = Theme.BodyStrong;
            _githubButton.AccessibleName = "打开插件 GitHub 仓库";
            _githubButton.Click += delegate
            {
                if (Info != null && Info.Entry != null && _openUrl != null) _openUrl(Info.Entry.Repo);
            };
            Controls.Add(_githubButton);

            _actionButton = new MButton();
            _actionButton.Font = Theme.BodyStrong;
            _actionButton.Click += delegate
            {
                if (Info != null && _install != null) _install(Info);
            };
            Controls.Add(_actionButton);
            RefreshState();
        }

        public void SetInteractionEnabled(bool enabled)
        {
            _interactionEnabled = enabled;
            RefreshState();
        }

        public void RefreshState()
        {
            if (Info == null) return;
            string text;
            bool actionable = true;
            MButtonKind kind = MButtonKind.Primary;
            switch (Info.State)
            {
                case MarketInstallState.Available: text = "安装"; break;
                case MarketInstallState.UpdateAvailable: text = "更新"; break;
                case MarketInstallState.Reinstall: text = "重新安装"; kind = MButtonKind.Secondary; break;
                case MarketInstallState.LocalConflict: text = "替换安装"; break;
                case MarketInstallState.Installed: text = "已安装"; actionable = false; kind = MButtonKind.Secondary; break;
                case MarketInstallState.LocalNewer: text = "保持本地"; actionable = false; kind = MButtonKind.Secondary; break;
                case MarketInstallState.HostTooOld: text = "需要新版"; actionable = false; kind = MButtonKind.Secondary; break;
                case MarketInstallState.NoRelease: text = "暂无发布"; actionable = false; kind = MButtonKind.Secondary; break;
                case MarketInstallState.Conflict: text = "冲突"; actionable = false; kind = MButtonKind.Secondary; break;
                case MarketInstallState.Downloading: text = "下载中…"; actionable = false; kind = MButtonKind.Secondary; break;
                case MarketInstallState.Installing: text = "安装中…"; actionable = false; kind = MButtonKind.Secondary; break;
                default: text = "不可用"; actionable = false; kind = MButtonKind.Secondary; break;
            }
            _actionButton.Text = text;
            _actionButton.Kind = kind;
            _actionButton.Enabled = actionable && _interactionEnabled;
            _actionButton.AccessibleName = (Info.Entry == null ? "插件" : Info.Entry.Name) + " " + text;
            _actionButton.Invalidate();
            LayoutControls();
            Invalidate();
        }

        private void LayoutControls()
        {
            if (_actionButton == null || _githubButton == null) return;
            int ctrlH = Theme.S(Theme.CtrlHeight);
            string actionText = _actionButton.Text ?? "";
            int actionW = Math.Max(Theme.S(78), Theme.Measure(actionText, Theme.BodyStrong).Width + Theme.S(28));
            int githubW = Math.Max(Theme.S(68), Theme.Measure("GitHub", Theme.BodyStrong).Width + Theme.S(24));
            int gap = Theme.S(8);
            int right = Width - Theme.S(16);
            int y = Math.Max(0, (Height - ctrlH) / 2);
            _actionButton.SetBounds(right - actionW, y, actionW, ctrlH);
            _githubButton.SetBounds(_actionButton.Left - gap - githubW, y, githubW, ctrlH);
            int starW = Theme.S(76);
            _starRect = new Rectangle(_githubButton.Left - gap - starW, y, starW, ctrlH);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutControls();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            if (_hover)
            {
                RectangleF hover = new RectangleF(Theme.SF(4), Theme.SF(2),
                    Math.Max(1f, Width - Theme.SF(8)), Math.Max(1f, Height - Theme.SF(4)));
                Theme.FillRound(g, hover, Theme.SF(Theme.RadiusRow), Theme.RowHover);
            }
            int iconSize = Theme.S(48);
            Rectangle iconRect = new Rectangle(Theme.S(16), (Height - iconSize) / 2, iconSize, iconSize);
            DrawIcon(g, iconRect);

            int textX = iconRect.Right + Theme.S(14);
            int textRight = Math.Max(textX + Theme.S(40), _starRect.Left - Theme.S(10));
            int textW = Math.Max(Theme.S(40), textRight - textX);
            string name = Info != null && Info.Entry != null ? Info.Entry.Name : "";
            Theme.DrawText(g, name, Theme.BodyStrong,
                new Rectangle(textX, Theme.S(9), textW, Theme.S(22)), Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.PreserveGraphicsClipping);

            string meta;
            Color metaColor = Theme.TextTertiary;
            if (Info != null && Info.Manifest != null)
            {
                meta = "v" + Info.Manifest.Version + "  ·  " + Info.Manifest.Author;
            }
            else if (Info != null && !string.IsNullOrEmpty(Info.Error))
            {
                meta = Info.Error;
                metaColor = Theme.Warning;
            }
            else
            {
                meta = Info != null ? Info.Entry.Repo : "";
            }
            Theme.DrawText(g, meta, Theme.Caption,
                new Rectangle(textX, Theme.S(31), textW, Theme.S(18)), metaColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.PreserveGraphicsClipping);

            string description = "";
            if (Info != null)
            {
                if (!string.IsNullOrEmpty(Info.ActionNote) && Info.State != MarketInstallState.Installed
                    && Info.State != MarketInstallState.UpdateAvailable && Info.State != MarketInstallState.Available)
                    description = Info.ActionNote;
                if (Info.Manifest != null && !string.IsNullOrEmpty(Info.Manifest.Description))
                    description = description.Length > 0 ? description + "  ·  " + Info.Manifest.Description : Info.Manifest.Description;
                else if (description.Length == 0 && !string.IsNullOrEmpty(Info.RepoDescription)) description = Info.RepoDescription;
            }
            Theme.DrawText(g, description, Theme.Caption,
                new Rectangle(textX, Theme.S(51), textW, Theme.S(20)), Theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
                | TextFormatFlags.PreserveGraphicsClipping);

            string stars = Info != null && Info.Stars.HasValue
                ? "★ " + Info.Stars.Value.ToString(CultureInfo.InvariantCulture) : "★ —";
            Theme.DrawText(g, stars, Theme.Caption, _starRect,
                Info != null && Info.Stars.HasValue ? Theme.TextSecondary : Theme.TextTertiary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                | TextFormatFlags.PreserveGraphicsClipping);
        }

        private void DrawIcon(Graphics g, Rectangle rect)
        {
            float radius = Theme.SF(Theme.RadiusControl);
            // Match the UI stroke to the display DPI and keep it thick enough that a
            // 1-pixel curved ring cannot dissolve into isolated blended pixels at 45°.
            float borderWidth = Math.Max(1.5f, Theme.SF(1f));
            RectangleF r = new RectangleF(rect.X, rect.Y, rect.Width, rect.Height);
            if (IconImage != null)
            {
                Image rounded = GetRoundedIcon(Math.Min(rect.Width, rect.Height), radius, borderWidth, Theme.Stroke);
                if (rounded != null)
                {
                    // The rounded icon AND its border are rendered together at 4x and
                    // downsampled into one bitmap. Blit it 1:1 with no interpolation,
                    // pixel offset or runtime path clip, so straight edges and corners
                    // share exactly the same antialiased outline.
                    GraphicsState state = g.Save();
                    try
                    {
                        g.CompositingMode = CompositingMode.SourceOver;
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.None;
                        g.SmoothingMode = SmoothingMode.None;
                        g.DrawImage(rounded, new Rectangle(rect.X, rect.Y, rounded.Width, rounded.Height),
                            0, 0, rounded.Width, rounded.Height, GraphicsUnit.Pixel);
                    }
                    finally { g.Restore(state); }
                    return;
                }
            }
            Theme.FillRound(g, r, radius, Theme.AccentSoft);
            Theme.StrokeRound(g, r, radius, Theme.Alpha(Theme.Accent, 80), borderWidth);
            string text = PluginMarketService.FallbackIconText(
                Info != null && Info.Entry != null ? Info.Entry.Name : "",
                Info != null && Info.Manifest != null ? Info.Manifest.Id : "");
            Theme.DrawText(g, text, Theme.Title, rect, Theme.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                | TextFormatFlags.PreserveGraphicsClipping);
        }

        /// <summary>
        /// Renders the source icon with its rounded alpha mask AND the border stroke
        /// together on a 4x supersampled canvas, then downsamples that single canvas
        /// to the exact physical pixel size. The result is cached per row until image,
        /// size, radius, border color or border width change.
        /// </summary>
        private Image GetRoundedIcon(int size, float radius, float borderWidth, Color borderColor)
        {
            Image source = IconImage;
            if (source == null || size <= 0) return null;
            if (_roundedIcon != null && object.ReferenceEquals(_roundedIconSource, source)
                && _roundedIconSize == size && Math.Abs(_roundedIconRadius - radius) < 0.01f
                && Math.Abs(_roundedIconBorderWidth - borderWidth) < 0.01f
                && _roundedIconBorderColor.ToArgb() == borderColor.ToArgb())
                return _roundedIcon;

            DisposeRoundedIcon();
            const int Scale = 4;
            int hi = size * Scale;
            float hiRadius = Math.Max(0f, Math.Min(hi / 2f, radius * Scale));
            float borderHi = Math.Max(0f, borderWidth * Scale);
            try
            {
                using (Bitmap high = new Bitmap(hi, hi, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics hg = Graphics.FromImage(high))
                    using (GraphicsPath outer = Theme.Rounded(new RectangleF(0, 0, hi, hi), hiRadius))
                    {
                        hg.Clear(Color.Transparent);
                        hg.SetClip(outer, CombineMode.Intersect);
                        hg.CompositingMode = CompositingMode.SourceCopy;
                        hg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        hg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        hg.SmoothingMode = SmoothingMode.AntiAlias;
                        using (ImageAttributes attributes = new ImageAttributes())
                        {
                            attributes.SetWrapMode(WrapMode.TileFlipXY);
                            hg.DrawImage(source, new Rectangle(0, 0, hi, hi), 0, 0,
                                source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                        }
                        if (borderHi > 0.01f && borderColor.A > 0)
                        {
                            // SourceOver so the translucent theme stroke blends over the
                            // icon inside the same supersampled canvas. Clipped to the outer
                            // shape so the ring never spills outside the rounded corner.
                            hg.CompositingMode = CompositingMode.SourceOver;
                            hg.CompositingQuality = CompositingQuality.HighQuality;
                            hg.SmoothingMode = SmoothingMode.AntiAlias;
                            hg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            float inset = borderHi / 2f;
                            RectangleF ringRect = new RectangleF(inset, inset, hi - borderHi, hi - borderHi);
                            float ringRadius = Math.Max(1f, hiRadius - inset);
                            using (GraphicsPath ring = Theme.Rounded(ringRect, ringRadius))
                            using (Pen pen = new Pen(borderColor, borderHi))
                            {
                                pen.Alignment = PenAlignment.Center;
                                pen.LineJoin = LineJoin.Round;
                                hg.DrawPath(pen, ring);
                            }
                        }
                    }
                    Bitmap rounded = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
                    using (Graphics rg = Graphics.FromImage(rounded))
                    {
                        rg.Clear(Color.Transparent);
                        rg.CompositingMode = CompositingMode.SourceCopy;
                        rg.CompositingQuality = CompositingQuality.HighQuality;
                        rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        rg.SmoothingMode = SmoothingMode.HighQuality;
                        using (ImageAttributes attributes = new ImageAttributes())
                        {
                            attributes.SetWrapMode(WrapMode.TileFlipXY);
                            rg.DrawImage(high, new Rectangle(0, 0, size, size), 0, 0, hi, hi,
                                GraphicsUnit.Pixel, attributes);
                        }
                    }
                    _roundedIcon = rounded;
                    _roundedIconSource = source;
                    _roundedIconSize = size;
                    _roundedIconRadius = radius;
                    _roundedIconBorderWidth = borderWidth;
                    _roundedIconBorderColor = borderColor;
                    return _roundedIcon;
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("插件市场图标圆角渲染失败：" + ex.Message);
                return null;
            }
        }

        private void DisposeRoundedIcon()
        {
            if (_roundedIcon != null)
            {
                try { _roundedIcon.Dispose(); } catch { }
                _roundedIcon = null;
            }
            _roundedIconSource = null;
            _roundedIconSize = 0;
            _roundedIconRadius = 0f;
            _roundedIconBorderWidth = 0f;
            _roundedIconBorderColor = Color.Empty;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeRoundedIcon();
            base.Dispose(disposing);
        }
    }
}
