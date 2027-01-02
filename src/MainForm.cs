using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed partial class MainForm : Form, IAppHost
    {
        // Rail proportions follow the approved studio boards: 244 logical px at
        // the 1680 px reference window, growing gently on wider desktops and
        // never collapsing below the original comfortable minimum on small ones.
        private const int SidebarMinWidth = 220;
        private const int SidebarMaxWidth = 320;
        private const int SidebarReferenceWidth = 244;
        private const float SidebarReferenceWindow = 1680f;
        private int _sidebarLogicalWidth = SidebarMinWidth;

        private AppSettings _settings;
        private HotkeyManager _engine;
        private ActionExecutor _executor;
        private UiHost _uiHost;
        private DispatcherThread _inputThread;
        private bool _exiting;
        private bool _syncing;
        private bool _balloonShown;
        private int _uiDpi = 96;
        private bool _dpiRebuildScheduled;
        private bool _windowSizeReady;
        private Timer _windowSaveTimer;
        private readonly bool _startMinimized;
        private readonly string _initialPage;
        private readonly string _demo;
        private Icon _appIcon;
        // True once the "start in tray" first-show suppression has been used.
        private bool _initialShowHandled;
        // True once the window has actually been on screen in this process.
        private bool _everShown;
        // True once the hotkey engine / executor have been created.
        private bool _runtimeStarted;

        // shell
        private Panel _sidebar;
        private Panel _divider;
        private Panel _content;
        private Label _titleLabel;
        private Label _subtitleLabel;
        private Label _statusLabel;
        private MLogo _logo;
        private Label _brandName;
        private Label _tagline;
        private Label _enableLabel;
        private MToggle _enableToggle;
        private MInfoBar _infoBar;
        private Timer _infoTimer;
        private MNavItem _navKeys;
        private MNavItem _navSettings;
        private MNavItem _navAbout;
        private float _navIndicatorY;
        private float _navIndicatorH;
        private bool _navIndicatorVisible;
        private MotionHandle _navIndicatorAnim;
        private readonly RoundedSurfaceCache _navPillCache = new RoundedSurfaceCache();
        private string _currentPage = "keys";
        // True once LayoutShell has sized the shell; page switches before that
        // (the initial one in the constructor) must not lay out against the
        // placeholder 150x150 panel sizes.
        private bool _shellReady;

        // pages
        private Panel _pageHost;
        private Panel _pageKeys;
        private Panel _pageSettings;
        private Panel _pageAbout;

        // keys page
        private MSearchBox _search;
        private MButton _addButton;
        private MIconButton _moreButton;
        private MCard _listCard;
        private MListView _list;
        // Whether the current row selection was made by the user (click, arrow
        // keys) rather than picked by RefreshList on its own. The board never takes
        // keyboard focus, so without this distinction the auto-selected first row
        // silently answers Ctrl+C/X/V meant for the chord selected on the board.
        private bool _listSelectionFromUser;
        private bool _listRefilling;
        private Label _countLabel;
        private Label _hintLabel;

        // settings page
        private MSegmented _segments;
        private MScrollPanel _settingsHost;
        private Panel _settingsCanvas;
        private MCard _cardAppearance;
        private MCard _cardBehavior;
        private MCard _cardData;
        private MThemePicker _themePicker;
        private MToggle _reduceMotionToggle;
        private MToggle _startupToggle;
        private MToggle _minimizedToggle;
        private MToggle _macroLogToggle;
        private MToggle _marketAutoUpdateToggle;
        private MComboBox _tapCombo;
        private MComboBox _inputBackend;
        // Driver install row: the app downloads and runs the Interception installer
        // on demand, so the row owns a button plus a state line.
        private MButton _driverButton;
        private Label _driverDesc;
        private bool _driverInstallBusy;
        private MNumberBox _longPress;
        private MNumberBox _wheelStep;
        private Label _configPath;
        private int _settingsSection;

        private NotifyIcon _tray;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _trayToggleItem;

        private const string HelpUrl = "https://capslox.com/capslock-plus/";
        private const int DefaultClientWidth = 1200;
        private const int DefaultClientHeight = 800;

        public MainForm(bool startMinimized, string initialPage, string demo, bool forceShow = false)
        {
            Theme.SetDpi(DeviceDpi);
            _uiDpi = Theme.Dpi;
            // Config first, so the plugin subsystem knows whether the user has
            // opted in. Plugins are not loaded at all while disabled.
            _settings = ConfigStore.LoadOrCreate();
            Theme.ApplyTheme(Theme.NormalizeId(_settings.ThemeId, _settings.DarkMode));
            _settings.ThemeId = Theme.CurrentId;
            _settings.DarkMode = Theme.IsDark;
            PluginRuntime.Initialize();
            ConfigStore.Normalize(_settings);

            _startMinimized = Program.ShouldStartMinimized(startMinimized, _settings.StartMinimized, forceShow);
            _initialPage = string.IsNullOrEmpty(initialPage) ? "keys" : initialPage;
            _demo = demo ?? "";

            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.Body;
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;
            ClientSize = StartupClientSize();
            MinimumSize = new Size(Theme.S(960), Theme.S(680));
            StartPosition = FormStartPosition.CenterScreen;
            Text = "CapsLock Lite";
            KeyPreview = true;
            DoubleBuffered = true;
            _appIcon = LoadAppIcon();
            Icon = _appIcon;

            AllowDrop = true;
            DragEnter += HandlePluginDragEnter;
            DragDrop += HandlePluginDragDrop;

            BuildShell();
            CreateTray();

            _infoTimer = new Timer();
            _infoTimer.Interval = 4200;
            _infoTimer.Tick += delegate
            {
                _infoTimer.Stop();
                if (_infoBar != null) _infoBar.Dismiss();
            };

            SwitchPage(_initialPage);
            RefreshList();
            SyncControlsFromSettings();

            Resize += delegate { LayoutShell(); ScheduleWindowSizeSave(); };
            Shown += MainFormShown;
            Shown += delegate
            {
                string notice = ConfigStore.LastLoadNotice;
                if (!string.IsNullOrEmpty(notice))
                    BeginInvoke(new Action(delegate { ShowStatus(notice, MInfoSeverity.Warning); }));
            };
            FormClosing += MainFormClosing;
            LayoutShell();
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (icon != null) return icon;
            }
            catch { }
            return SystemIcons.Application;
        }

        // ---- shell ---------------------------------------------------------
        private void BuildShell()
        {
            _sidebar = new BufferedPanel();
            _sidebar.BackColor = Theme.Sidebar;
            _sidebar.Paint += PaintSidebarIndicator;
            Controls.Add(_sidebar);

            // The logo doubles as the master switch. It is the one global state
            // that belongs to the whole app rather than to a page, and a greyscale
            // logo reads as "paused" without adding a second control to the rail.
            _logo = new MLogo();
            _logo.Location = new Point(Theme.S(22), Theme.S(22));
            _logo.Size = new Size(Theme.S(48), Theme.S(48));
            _logo.Cursor = Cursors.Hand;
            _logo.AccessibleName = "启用或暂停全部快捷键";
            _logo.Click += delegate { SetEnabled(!_settings.Enabled); };
            _sidebar.Controls.Add(_logo);

            _brandName = Theme.MakeLabel("CapsLock Lite", new Font("Microsoft YaHei UI", 13.5f, FontStyle.Bold),
                Theme.TitleBarText, Theme.S(70), Theme.S(20), Theme.S(140), Theme.S(24));
            _brandName.AutoSize = true;
            _sidebar.Controls.Add(_brandName);

            _tagline = Theme.MakeLabel("键盘效率增强", Theme.Caption, Theme.TextSecondary,
                Theme.S(71), Theme.S(44), Theme.S(140), Theme.S(18));
            _tagline.AutoSize = true;
            _sidebar.Controls.Add(_tagline);
            _divider = new Panel();
            _divider.BackColor = Theme.Stroke;
            _sidebar.Controls.Add(_divider);
            _navKeys = MakeNav("快捷键", "\uE765", Theme.S(88));
            _navSettings = MakeNav("基本设置", "\uE713", Theme.S(132));
            _navMacros = MakeNav("宏动作", "\uE943", Theme.S(176));
            _navPlugins = MakeNav("插件", "\uE71D", Theme.S(220));
            _navAbout = MakeNav("帮助与关于", "\uE946", Theme.S(264));
            _navKeys.Click += delegate { SwitchPage("keys"); };
            _navSettings.Click += delegate { SwitchPage("settings"); };
            _navMacros.Click += delegate { SwitchPage("macros"); };
            _navPlugins.Click += delegate { SwitchPage("plugins"); };
            _navAbout.Click += delegate { SwitchPage("about"); };
            _sidebar.Controls.Add(_navKeys);
            _sidebar.Controls.Add(_navSettings);
            _sidebar.Controls.Add(_navMacros);
            _sidebar.Controls.Add(_navPlugins);
            _sidebar.Controls.Add(_navAbout);

            _statusLabel = Theme.MakeLabel("● 运行中", Theme.Caption, Theme.Success,
                Theme.S(71), Theme.S(64), Theme.S(160), Theme.S(20));
            _sidebar.Controls.Add(_statusLabel);

            BuildUpdateSidebarControls();

            _enableLabel = Theme.MakeLabel("快捷键已启用", Theme.Caption, Theme.TextSecondary,
                Theme.S(24), 0, Theme.S(110), Theme.S(20));
            _enableLabel.Name = "enableLabel";
            _sidebar.Controls.Add(_enableLabel);

            _enableToggle = new MToggle();
            _enableToggle.Checked = _settings.Enabled;
            _enableToggle.AccessibleName = "快捷键已启用";
            _enableToggle.CheckedChanged += delegate
            {
                if (_syncing) return;
                SetEnabled(_enableToggle.Checked);
            };
            _sidebar.Controls.Add(_enableToggle);

            _content = new Panel();
            _content.BackColor = Theme.Background;
            Controls.Add(_content);

            _titleLabel = Theme.MakeLabel("快捷键", Theme.Display, Theme.TextPrimary,
                0, 0, Theme.S(520), Theme.S(38));
            _content.Controls.Add(_titleLabel);

            _subtitleLabel = Theme.MakeLabel("", Theme.Caption, Theme.TextSecondary,
                0, 0, Theme.S(520), Theme.S(20));
            _content.Controls.Add(_subtitleLabel);

            _pageHost = new Panel();
            _pageHost.BackColor = Theme.Background;
            _content.Controls.Add(_pageHost);

            _pageKeys = BuildKeysPage();
            _pageSettings = BuildSettingsPage();
            _pageMacros = BuildMacrosPage();
            _pagePlugins = BuildPluginsPage();
            _pageAbout = BuildAboutPage();
            _pageHost.Controls.Add(_pageKeys);
            _pageHost.Controls.Add(_pageSettings);
            _pageHost.Controls.Add(_pageMacros);
            _pageHost.Controls.Add(_pagePlugins);
            _pageHost.Controls.Add(_pageAbout);

            _infoBar = new MInfoBar();
            _content.Controls.Add(_infoBar);

            AttachDropTargets(this);
        }

        private MNavItem MakeNav(string text, string glyph, int y)
        {
            MNavItem item = new MNavItem();
            item.Text = text;
            item.Glyph = glyph;
            item.ShowSelectionIndicator = false;
            item.Location = new Point(Theme.S(12), y);
            item.Size = new Size(Theme.S(SidebarMinWidth - 24), Theme.S(40));
            return item;
        }

                private void LayoutShell()
            {
                if (_sidebar != null && _content != null)
                {
                    float num = ((_uiDpi > 0) ? ((float)_uiDpi / 96f) : 1f);
                    float num2 = (float)base.ClientSize.Width / num;
                    int val = (int)Math.Round(num2 * 244f / 1680f);
                    _sidebarLogicalWidth = Math.Max(220, Math.Min(320, val));
                    int num3 = Theme.S(_sidebarLogicalWidth);
                    _sidebar.Bounds = new Rectangle(0, 0, num3, base.ClientSize.Height);
                    _content.Bounds = new Rectangle(num3 + 1, 0, Math.Max(Theme.S(200), base.ClientSize.Width - num3 - 1), base.ClientSize.Height);
                    if (_divider != null)
                    {
                        _divider.SetBounds(num3 - 1, 0, 1, base.ClientSize.Height);
                        _divider.BringToFront();
                    }
                    PositionSidebarFooter();
                    LayoutContent();
                    _shellReady = true;
                }
            }

                private void PositionSidebarFooter()
            {
                int num = base.ClientSize.Height;
                int sidebarLogicalWidth = _sidebarLogicalWidth;
                float num2 = (float)sidebarLogicalWidth / 244f;
                int num3 = Theme.S(sidebarLogicalWidth);
                int num4 = Theme.S((int)Math.Round(28f * num2));
                int num5 = Theme.S((int)Math.Round(24f * num2));
                int num6 = Theme.S(Math.Max(44, Math.Min(60, (int)Math.Round(46f * num2))));
                int logical = (int)Math.Round(14f * num2);
                int num7 = num3 - Theme.S(logical);
                if (_logo != null && _brandName != null && _tagline != null)
                {
                    _brandName.Top = Theme.S(18);
                    _tagline.Top = _brandName.Bottom + Theme.S(2);
                    int num8 = _tagline.Bottom + Theme.S(4);
                    int num9 = ((_statusLabel != null) ? (num8 + _statusLabel.Height) : _tagline.Bottom);
                    int num10 = (_brandName.Top + num9 - num6) / 2;
                    MLogo.FitTile(_logo, num5, num10, num6);
                    // Text alignment uses the visible tile's edge, not the extra
                    // control padding reserved for the soft cast shadow.
                    int logoRight = num5 + num6;
                    int num11 = Theme.S((int)Math.Round(78f * num2));
                    int num12 = Theme.S(7);
                    int num13 = Theme.S(10);
                    if (num11 < logoRight + num13)
                    {
                        num11 = logoRight + num13;
                    }
                    int num14 = Math.Max(_brandName.PreferredWidth, _tagline.PreferredWidth);
                    if (_statusLabel != null)
                    {
                        num14 = Math.Max(num14, _statusLabel.PreferredWidth);
                    }
                    int num15 = num11 + num14 - num7;
                    if (num15 > 0)
                    {
                        num11 = Math.Max(logoRight + num12, num11 - num15);
                    }
                    _brandName.Left = num11;
                    _tagline.Left = num11;
                }
                int num16 = num - Theme.S(36);
                if (_enableLabel != null && _enableToggle != null)
                {
                    _enableToggle.Size = new Size(Theme.S(44), Theme.S(24));
                    int num17 = Math.Max(Theme.S(24), _enableToggle.Height);
                    int num18 = num16 - Theme.S(16) - num17;
                    int num19 = _enableToggle.Width;
                    int num20 = Math.Max(Theme.S(60), num3 - num4 * 2 - num19 - Theme.S(8));
                    _enableLabel.SetBounds(num4, num18 + (num17 - _enableLabel.Height) / 2, num20, num17);
                    _enableToggle.Location = new Point(num3 - num4 - num19, num18 + (num17 - _enableToggle.Height) / 2);
                }
                if (_statusLabel != null && _tagline != null)
                {
                    _statusLabel.Location = new Point(_tagline.Left, _tagline.Bottom + Theme.S(4));
                }
                int num21 = Theme.S(104);
                if (_statusLabel != null)
                {
                    num21 = Math.Max(num21, _statusLabel.Bottom + Theme.S(14));
                }
                int logical2 = Math.Max(42, Math.Min(50, (int)Math.Round(48f * num2)));
                int num22 = Theme.S(logical2);
                int num23 = Theme.S(logical);
                int num24 = num22 + Theme.S(4);
                MNavItem[] array = new MNavItem[5] { _navKeys, _navSettings, _navMacros, _navPlugins, _navAbout };
                for (int i = 0; i < array.Length; i++)
                {
                    if (array[i] != null)
                    {
                        array[i].SetBounds(num23, num21 + i * num24, num3 - num23 * 2, num22);
                    }
                }
                SnapNavIndicator();
                if (_versionLabel != null)
                {
                    // One 24px footer row for both the version text and the update pill.
                    // Both paint their text with the same TextRenderer flags and
                    // vertical centre inside an equal-height rectangle, so their ink
                    // centres match at every DPI (previously the pill straddled a
                    // 20px Label's baseline and looked visibly off-centre).
                    int footerRowH = Theme.S(24);
                    int footerRowTop = num16 - Theme.S(2);
                    int versionW = _versionLabel.PreferredTextWidth + Theme.S(2);
                    _versionLabel.SetBounds(num4, footerRowTop, versionW, footerRowH);
                    if (_updateBadge != null && _updateBadge.Visible)
                    {
                        int badgeLeft = _versionLabel.Right + Theme.S(8);
                        int maxWidth = num3 - num4 - badgeLeft;
                        if (maxWidth <= 0)
                        {
                            _updateBadge.Visible = false;
                        }
                        else
                        {
                            _updateBadge.FitToWidth(maxWidth);
                            int badgeWidth = Math.Min(_updateBadge.PreferredBadgeWidth, maxWidth);
                            _updateBadge.SetBounds(badgeLeft, footerRowTop,
                                Math.Max(Theme.S(1), badgeWidth), footerRowH);
                        }
                    }
                }
            }

        private MNavItem NavForPage(string page)
        {
            if (page == "settings") return _navSettings;
            if (page == "macros") return _navMacros;
            if (page == "plugins") return _navPlugins;
            if (page == "about") return _navAbout;
            return _navKeys;
        }

        private Panel PageFor(string page)
        {
            if (page == "settings") return _pageSettings;
            if (page == "macros") return _pageMacros;
            if (page == "plugins") return _pagePlugins;
            if (page == "about") return _pageAbout;
            return _pageKeys;
        }

        private void PaintSidebarIndicator(object sender, PaintEventArgs e)
        {
            if (_sidebar == null) return;
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            // The rail is its own depth layer: a quiet top-to-bottom ink wash,
            // slightly deeper than the main canvas in both themes.
            RectangleF rail = new RectangleF(0f, 0f, _sidebar.Width, _sidebar.Height);
            if (rail.Width > 0f && rail.Height > 0f)
            {
                using (LinearGradientBrush wash = new LinearGradientBrush(
                    new PointF(0f, 0f), new PointF(0f, rail.Height), Theme.SidebarTop, Theme.SidebarBottom))
                    g.FillRectangle(wash, rail);
            }
            if (!_navIndicatorVisible || _navKeys == null || _navIndicatorH <= 0f) return;
            // Keep the sliding pill's geometry identical to the one a standalone
            // MNavItem paints, and blit the supersampled bitmap 1:1. Each transparent
            // nav item repaints this parent surface into its own window; rounded
            // corners therefore stay clean instead of acquiring a second AA fringe.
            Rectangle navBounds = new Rectangle(_navKeys.Left,
                (int)Math.Round(_navIndicatorY), _navKeys.Width,
                Math.Max(1, (int)Math.Round(_navIndicatorH)));
            Rectangle pill = MNavItem.SelectionPillBounds(navBounds);
            _navPillCache.Draw(g, pill, Theme.SF(Theme.RadiusNav),
                Theme.NavActive, Theme.NavActiveBorder, 1f);
            int barW = Math.Max(1, Theme.S(3));
            int barH = Math.Min(pill.Height, Math.Max(1, Theme.S(20)));
            Rectangle bar = new Rectangle(pill.Left + Theme.S(6), pill.Top + (pill.Height - barH) / 2, barW, barH);
            Theme.FillRound(g, bar, Theme.SF(1.5f), Theme.NavIndicator);
        }

        private void SnapNavIndicator()
        {
            if (_navIndicatorAnim != null)
            {
                _navIndicatorAnim.Cancel();
                _navIndicatorAnim = null;
            }
            MNavItem selected = NavForPage(_currentPage);
            if (selected == null)
            {
                _navIndicatorVisible = false;
            }
            else
            {
                _navIndicatorVisible = true;
                _navIndicatorY = selected.Top;
                _navIndicatorH = selected.Height;
            }
            if (_sidebar != null) _sidebar.Invalidate(true);
        }

        private void AnimateNavIndicator(MNavItem target)
        {
            if (target == null) return;
            float toY = target.Top;
            float toH = target.Height;
            if (_navIndicatorAnim != null)
            {
                _navIndicatorAnim.Cancel();
                _navIndicatorAnim = null;
            }
            if (!_navIndicatorVisible || _sidebar == null || !IsHandleCreated ||
                (Math.Abs(toY - _navIndicatorY) < 0.5f && Math.Abs(toH - _navIndicatorH) < 0.5f))
            {
                _navIndicatorVisible = true;
                _navIndicatorY = toY;
                _navIndicatorH = toH;
                if (_sidebar != null) _sidebar.Invalidate(true);
                return;
            }
            float fromY = _navIndicatorY;
            float fromH = _navIndicatorH;
            _navIndicatorVisible = true;
            MotionHandle handle = Motion.Animate(0f, 1f, 180, MotionEase.Standard,
                delegate(float t)
                {
                    float oldY = _navIndicatorY;
                    float oldH = _navIndicatorH;
                    _navIndicatorY = fromY + (toY - fromY) * t;
                    _navIndicatorH = fromH + (toH - fromH) * t;
                    InvalidateNavIndicator(oldY, oldH, _navIndicatorY, _navIndicatorH);
                },
                delegate
                {
                    float oldY = _navIndicatorY;
                    float oldH = _navIndicatorH;
                    _navIndicatorY = toY;
                    _navIndicatorH = toH;
                    _navIndicatorAnim = null;
                    InvalidateNavIndicator(oldY, oldH, toY, toH);
                });
            if (!handle.Cancelled) _navIndicatorAnim = handle;
        }

        private Rectangle NavIndicatorBand(float y, float height)
        {
            if (_navKeys == null) return Rectangle.Empty;
            Rectangle navBounds = new Rectangle(_navKeys.Left,
                (int)Math.Round(y), _navKeys.Width,
                Math.Max(1, (int)Math.Round(height)));
            return MNavItem.SelectionPillBounds(navBounds);
        }

        /// <summary>
        /// The sliding pill is the only thing that changes during navigation motion.
        /// Invalidate its old/new bands, plus the few transparent nav items over
        /// them (they paint the parent background into their own windows). Do not
        /// rebuild the rail gradient and every unrelated child on each frame.
        /// </summary>
        private void InvalidateNavIndicator(float oldY, float oldH, float newY, float newH)
        {
            if (_sidebar == null || _navKeys == null) return;
            Rectangle band = Rectangle.Union(
                NavIndicatorBand(oldY, oldH), NavIndicatorBand(newY, newH));
            if (band.Width <= 0 || band.Height <= 0) return;
            band.Inflate(4, 4);
            _sidebar.Invalidate(band);
            foreach (Control child in _sidebar.Controls)
            {
                if (child.Visible && child.Bounds.IntersectsWith(band)) child.Invalidate();
            }
        }

                private void LayoutContent()
            {
                if (_content != null)
                {
                    int num = _content.ClientSize.Width;
                    int num2 = _content.ClientSize.Height;
                    int num3 = Theme.S(40);
                    int num4 = Math.Max(Theme.S(120), num - num3 * 2 - Theme.S(150) - ((_currentPage == "keys") ? Theme.S(330) : 0));
                    int num5 = Theme.S(22);
                    int num6 = Math.Max(Theme.S(38), Theme.BlockHeight(_titleLabel.Text, Theme.Display, num4));
                    Theme.SetOpticalBounds(_titleLabel, num3, num5, num4, num6);
                    int num7 = num5 + num6 + Theme.S(2);
                    int num8 = Math.Max(Theme.S(18), Theme.BlockHeight(_subtitleLabel.Text, Theme.Caption, num4));
                    Theme.SetOpticalBounds(_subtitleLabel, num3, num7, num4, num8);
                    LayoutPresetBar(num, num3);
                    int num9 = Math.Max(Theme.S(96), num7 + num8 + Theme.S(12));
                    Rectangle bounds = new Rectangle(num3, num9, Math.Max(Theme.S(200), num - num3 * 2), Math.Max(Theme.S(120), num2 - num9 - Theme.S(46)));
                    _pageHost.Bounds = bounds;
                    Rectangle bounds2 = new Rectangle(0, 0, bounds.Width, bounds.Height);
                    _pageKeys.Bounds = bounds2;
                    _pageSettings.Bounds = bounds2;
                    _pageMacros.Bounds = bounds2;
                    _pagePlugins.Bounds = bounds2;
                    _pageAbout.Bounds = bounds2;
                    _infoBar.SetBounds(num3, num2 - Theme.S(40), Math.Max(Theme.S(120), num - num3 * 2), Theme.S(40));
                    LayoutKeysPage();
                    LayoutSettingsPage();
                    LayoutMacrosPage();
                    LayoutPluginsPage();
                    LayoutAboutPage();
                }
            }

        // ---- keys page -----------------------------------------------------
        private Panel BuildKeysPage()
        {
            Panel page = new Panel();
            page.BackColor = Theme.Background;

            // Lives in the content header (top right), not inside the page body.
            BuildPresetBar(_content);

            _addButton = new MButton();
            _addButton.Text = "新增";
            _addButton.Kind = MButtonKind.Primary;
            _addButton.Click += delegate { AddMapping(); };
            page.Controls.Add(_addButton);

            _search = new MSearchBox();
            _search.CueText = "搜索快捷键、功能或分类…";
            _search.SearchTextChanged += delegate { RefreshList(); };
            page.Controls.Add(_search);

            _moreButton = new MIconButton();
            _moreButton.Glyph = "\uE712";
            _moreButton.Click += delegate { ShowMoreMenu(); };
            page.Controls.Add(_moreButton);

            BuildKeyboardParts(page);

            _listCard = new MCard();
            _listCard.Padding = new Padding(1);
            // The shortcut list joins the same rounded surface system as the
            // keyboard, mouse and settings cards. The full-bleed list child is
            // clipped to a matching inner round so its square window cannot
            // paint over the card's corners.
            _listCard.Radius = Theme.RadiusCard;
            page.Controls.Add(_listCard);

            _list = new MListView();
            _list.HeaderHeight = Theme.S(38);
            _list.MultiSelect = true;
            _list.AllowEmptyKeyCommands = true;
            _list.AllowReorder = true;
            _list.EmptyText = "这个筛选下没有快捷键\r\n在主键标明状态下双击，可快速添加快捷键";
            _list.HeaderPainter = delegate(Graphics g, Rectangle r)
            {
                Theme.Prepare(g);
                using (SolidBrush b = new SolidBrush(Theme.Surface))
                    g.FillRectangle(b, r);
                TextRenderer.DrawText(g, "快捷键", Theme.CaptionStrong,
                    new Rectangle(Theme.S(18), r.Y, Theme.S(200), r.Height), Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "功能", Theme.CaptionStrong,
                    new Rectangle(Theme.S(248), r.Y, Theme.S(240), r.Height), Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "类型", Theme.CaptionStrong,
                    new Rectangle(r.Right - Theme.S(150), r.Y, Theme.S(60), r.Height), Theme.TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
            };
            _list.SelectionChanged += delegate
            {
                // A selection the user made unlocks the row clipboard; the one
                // RefreshList picks by itself does not (see _listSelectionFromUser).
                if (!_listRefilling) _listSelectionFromUser = _list.SelectedCount > 0;
                UpdateListCount();
            };
            _list.ItemActivated += delegate { EditSelected(); };
            _list.ItemToggleRequested += delegate { ToggleSelected(); };
            _list.ItemDeleteRequested += delegate { DeleteSelected(); };
            _list.ItemContextRequested += delegate { ShowListMenu(); };
            _list.EmptyContextRequested += delegate { ShowEmptyListMenu(); };
            _list.ItemsReordered += delegate(object sender, MListReorderEventArgs e) { ReorderMappings(e); };
            _listCard.Controls.Add(_list);
            Theme.ClipToRounded(_list, Theme.RadiusCard - 1);

            _countLabel = Theme.MakeLabel("共 0 个快捷键", Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(200), Theme.S(18));
            page.Controls.Add(_countLabel);

            _hintLabel = Theme.MakeLabel(KeysHintFull, Theme.Caption, Theme.TextTertiary,
                0, 0, Theme.S(400), Theme.S(18));
            _hintLabel.TextAlign = ContentAlignment.MiddleRight;
            _hintLabel.AutoEllipsis = true;
            page.Controls.Add(_hintLabel);

            return page;
        }

        private void LayoutKeysPage()
        {
            if (_pageKeys == null || _search == null) return;
            int w = _pageKeys.ClientSize.Width;
            int h = _pageKeys.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            int ctrl = Theme.S(Theme.CtrlHeight);
            int addW = Theme.S(76);
            int moreW = Theme.S(Theme.CtrlHeight);
            int gap = Theme.S(8);

            int searchW = Math.Max(Theme.S(120), w - addW - moreW - gap * 2);
            _addButton.SetBounds(0, 0, addW, ctrl);
            _search.SetBounds(addW + gap, 0, searchW, ctrl);
            _moreButton.SetBounds(addW + gap + searchW + gap, 0, moreW, ctrl);

            // Keyboard first: it is the primary surface of this page.
            int headerTop = ctrl + Theme.S(14);
            int boardHeight = KeyboardContentHeight(w, h, headerTop);
            int sectionBottom = LayoutKeyboard(headerTop, w, boardHeight);
            LayoutKeysBelowKeyboard(w, h, boardHeight, sectionBottom);

            int footer = Theme.S(22);

            _countLabel.SetBounds(0, h - footer, Math.Max(Theme.S(80), w / 2), footer);
            int hintWidth = Math.Max(Theme.S(80), w - w / 2);
            _hintLabel.SetBounds(w / 2, h - footer, hintWidth, footer);
            // Pick the longest hint that actually fits, instead of ellipsising.
            UpdateKeysHint();
        }

        /// <summary>
        /// Lays out only the parts that move with the keyboard or mouse fold. The
        /// animation timer must not rerun the toolbar, footer and text measurement.
        /// </summary>
        private void LayoutKeysAnimationFrame()
        {
            if (_pageKeys == null) return;
            int w = _pageKeys.ClientSize.Width;
            int h = _pageKeys.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            int headerTop = Theme.S(Theme.CtrlHeight) + Theme.S(14);
            int boardHeight = KeyboardContentHeight(w, h, headerTop);
            int sectionBottom = LayoutKeyboard(headerTop, w, boardHeight);
            LayoutKeysBelowKeyboard(w, h, boardHeight, sectionBottom);
        }

        private void LayoutKeysBelowKeyboard(int w, int h, int boardHeight, int sectionBottom)
        {
            int footer = Theme.S(22);
            // The small gap under the board grows with the board instead of snapping
            // between two fixed values at the very end of a collapse.
            float listGapProgress = CardFoldMotion.Clamp01(_keyboardProgress);
            int listTop = sectionBottom + (int)Math.Round(Theme.S(8) + (Theme.S(12) - Theme.S(8)) * listGapProgress);
            int listHeight = Math.Max(Theme.S(70), h - listTop - footer - Theme.S(6));

            // The keyboard and mouse are siblings anchored to the page's outer
            // right edge; the mouse width is still four key units so its badges
            // match the caps above.
            int mouseGap = Theme.S(12);
            int keyPadX = MKeyboardView.CardPaddingX;
            float keyUnit = Math.Min(
                Math.Max(1f, w - keyPadX * 2) / KeyboardLayout.TotalWidth,
                Math.Max(1f, boardHeight - MKeyboardView.CardContentTop - MKeyboardView.CardPaddingBottom)
                    / KeyboardLayout.TotalHeight);
            int railWidth = Theme.S(30);
            int openWidth = Math.Max(Theme.S(120), (int)Math.Round(keyUnit * 4f));
            // One continuous card between its full width and the 30px docked
            // rail. The open overshoot is the same gentle spring settle as the
            // keyboard; closing is clamped at the rail and never passes zero.
            float mouseFrame = CardFoldMotion.Frame(_mouseProgress);
            int mouseWidth = (int)Math.Round(railWidth + (openWidth - railWidth) * mouseFrame);
            if (mouseWidth < railWidth) mouseWidth = railWidth;
            int mouseSettleLimit = openWidth + (int)Math.Ceiling((openWidth - railWidth)
                * (CardFoldMotion.MaxVisualOvershoot - 1f));
            if (mouseWidth > mouseSettleLimit) mouseWidth = mouseSettleLimit;
            bool showMouse = _mousePad != null && w >= Theme.S(860);
            if (_mousePad != null)
            {
                if (_mousePad.Visible != showMouse) _mousePad.Visible = showMouse;
                if (showMouse)
                {
                    // The card is exactly four key units wide when open, so the
                    // badge uses the board's key unit for a 1:1 match. During the
                    // fold its full-size artwork trails toward the right dock;
                    // changing only width and that lag never squashes the mouse.
                    _mousePad.BadgeUnit = keyUnit;
                    _mousePad.RailWidth = railWidth;
                    _mousePad.ExpandedWidth = openWidth;
                    _mousePad.ContentFollow = CardFoldMotion.Follow(_mouseProgress);
                    _mousePad.TrailOffset = CardFoldMotion.MouseTrailRight(
                        _mouseProgress, openWidth, railWidth, mouseWidth);
                    Rectangle mouseBounds = new Rectangle(w - mouseWidth, listTop, mouseWidth, listHeight);
                    if (_mousePad.Bounds != mouseBounds) _mousePad.Bounds = mouseBounds;
                }
            }
            int listWidth = showMouse
                ? Math.Max(Theme.S(260), w - mouseWidth - mouseGap)
                : w;
            Rectangle listCardBounds = new Rectangle(0, listTop, listWidth, listHeight);
            if (_listCard.Bounds != listCardBounds) _listCard.Bounds = listCardBounds;
            if (_list != null)
            {
                Rectangle listBounds = new Rectangle(1, 1,
                    Math.Max(1, _listCard.ClientSize.Width - 2),
                    Math.Max(1, _listCard.ClientSize.Height - 2));
                if (_list.Bounds != listBounds) _list.Bounds = listBounds;
            }
        }

        private void RefreshList()
        {
            if (_list == null) return;
            string query = _search == null ? "" : _search.Text.Trim();
            bool keyFilter = _selectedKeys.Count > 0;

            // Remember what was selected by identity, not row index: filtering,
            // editing and reordering all change the row positions underneath.
            HashSet<string> keep = new HashSet<string>();
            MappingListItem leadRow = _list.SelectedItem as MappingListItem;
            string leadId = leadRow == null ? null : leadRow.Mapping.Id;
            foreach (MListItem item in _list.SelectedItems)
            {
                MappingListItem selectedRow = item as MappingListItem;
                if (selectedRow != null) keep.Add(selectedRow.Mapping.Id);
            }

            List<MListItem> rows = new List<MListItem>();
            List<KeyMapping> mappings = MappingList;
            HashSet<string> shadowed = MappingConflicts.FindShadowed(mappings);
            foreach (KeyMapping mapping in mappings)
            {
                if (mapping == null) continue;
                if (!KeyboardFilter.Matches(mapping, _filterCaps, _filterCtrl,
                    _filterAlt, _filterShift, _filterWin)) continue;
                if (keyFilter && !IsSelectedMappingKey(mapping.Key)) continue;
                if (query.Length > 0)
                {
                    bool match = mapping.TriggerText.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                        || mapping.ActionText.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0
                        || mapping.Action.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match) continue;
                }
                rows.Add(new MappingListItem(mapping, shadowed.Contains(mapping.Id), IsProtectedMapping(mapping)));
            }
            // Selection changes raised while refilling are ours, not the user's:
            // keep them from marking the selection as user-made.
            _listRefilling = true;
            try
            {
                _list.SetItems(rows);

                List<int> restore = new List<int>();
                int lead = -1;
                for (int i = 0; i < rows.Count; i++)
                {
                    MappingListItem row = rows[i] as MappingListItem;
                    if (row == null) continue;
                    if (keep.Contains(row.Mapping.Id)) restore.Add(i);
                    if (leadId != null && row.Mapping.Id == leadId) lead = i;
                }
                if (restore.Count > 0)
                {
                    if (lead < 0) lead = restore[0];
                    _list.ApplySelection(restore, lead);
                }
                else
                {
                    // Filtering, refreshing or returning to the page must leave
                    // the list neutral rather than selecting the first row.
                    _listSelectionFromUser = false;
                }
            }
            finally
            {
                _listRefilling = false;
            }

            UpdateListCount();
            // Board highlight and header summary follow every list refresh, so
            // edit / toggle / delete / reload / import stay in sync in one place.
            RefreshKeyboard();
            UpdateKeyboardSummary(rows.Count);
        }

        /// <summary>
        /// Footer counter: plain total, or "已选 N 条" once several rows are
        /// picked. Kept in one place so every refresh and click agrees.
        /// </summary>
        private void UpdateListCount()
        {
            if (_countLabel == null || _list == null) return;
            int total = _list.Items.Count;
            int picked = _list.SelectedCount;
            _countLabel.Text = picked > 1
                ? "已选 " + picked + " 条 · 共 " + total + " 个快捷键"
                : "共 " + total + " 个快捷键";
        }

        private MappingListItem SelectedRow
        {
            get { return _list == null ? null : _list.SelectedItem as MappingListItem; }
        }

        /// <summary>Every selected row, in list order (never null).</summary>
        private List<MappingListItem> SelectedRows
        {
            get
            {
                List<MappingListItem> rows = new List<MappingListItem>();
                if (_list == null) return rows;
                foreach (MListItem item in _list.SelectedItems)
                {
                    MappingListItem row = item as MappingListItem;
                    if (row != null) rows.Add(row);
                }
                return rows;
            }
        }

        private void EditSelected()
        {
            List<MappingListItem> rows = SelectedRows;
            if (rows.Count == 0)
            {
                if (_currentPage == "keys") EditSelectedKeyMapping();
                return;
            }
            if (rows.Count > 1)
            {
                ShowStatus("已选中 " + rows.Count + " 条；编辑一次只处理一条", MInfoSeverity.Info);
                return;
            }
            EditMapping(rows[0].Mapping);
        }

        private void ToggleSelected()
        {
            List<MappingListItem> rows = SelectedRows;
            if (rows.Count == 0)
            {
                if (_currentPage == "keys") ToggleSelectedKeyMappings();
                return;
            }

            // A switch click (or Space) points at one row: flip only that one and
            // leave the rest of a multi-row selection alone.
            int hotspot = _list.ToggleHotspotIndex;
            if (hotspot >= 0 && hotspot < _list.Items.Count)
            {
                MappingListItem one = _list.Items[hotspot] as MappingListItem;
                if (one != null)
                {
                    ToggleRow(one);
                    return;
                }
            }
            if (rows.Count == 1)
            {
                ToggleRow(rows[0]);
                return;
            }
            bool allEnabled = true;
            foreach (MappingListItem row in rows)
            {
                if (!row.Mapping.Enabled) { allEnabled = false; break; }
            }
            SetRowsEnabled(rows, !allEnabled);
        }

        private void SetRowsEnabled(List<MappingListItem> rows, bool enabled)
        {
            if (rows == null || rows.Count == 0) return;
            List<KeyMapping> selected = new List<KeyMapping>();
            foreach (MappingListItem row in rows) if (row != null && row.Mapping != null) selected.Add(row.Mapping);
            SetEnabledTransactional(selected, enabled, enabled ? "启用快捷键" : "停用快捷键");
        }

        /// <summary>
        /// Right-click on a shortcut row: one row gets the full menu, a multi-row
        /// selection gets the batch actions. Same themed popup as the key menu.
        /// </summary>
        private void ShowListMenu()
        {
            List<MappingListItem> rows = SelectedRows;
            if (rows.Count == 0) return;

            MPopupMenu menu = new MPopupMenu();
            if (rows.Count == 1)
            {
                MappingListItem row = rows[0];
                bool locked = IsProtectedMapping(row.Mapping);
                menu.AddItem("编辑…", "Enter", delegate { EditMapping(row.Mapping); });
                menu.AddItem(row.Mapping.Enabled ? "停用" : "启用", "Space",
                    delegate { ToggleRow(row); });
                menu.AddSeparator();
                menu.AddItem("复制", "Ctrl+C", delegate { CopySelectedRows(); });
                menu.AddItem("剪切", "Ctrl+X", delegate { CutSelectedRows(); }, !locked);
                menu.AddItem("粘贴", "Ctrl+V", delegate { PasteRows(); }, HasRowClipboard);
                menu.AddSeparator();
                menu.AddItem("删除", "Del", delegate { DeleteRow(row); });
                if (locked)
                {
                    menu.AddSeparator();
                    menu.AddItem("已收藏 · 编辑会同步到其他预设", "", delegate { }, false);
                }
            }
            else
            {
                List<KeyMapping> selectedMappings = new List<KeyMapping>();
                foreach (MappingListItem item in rows) if (item != null && item.Mapping != null) selectedMappings.Add(item.Mapping);
                bool anyLocked = AnyProtected(selectedMappings);
                menu.AddItem("启用选中 (" + rows.Count + ")", "", delegate { SetRowsEnabled(SelectedRows, true); });
                menu.AddItem("停用选中 (" + rows.Count + ")", "", delegate { SetRowsEnabled(SelectedRows, false); });
                menu.AddSeparator();
                menu.AddItem("复制选中 (" + rows.Count + ")", "Ctrl+C", delegate { CopySelectedRows(); });
                menu.AddItem("剪切选中 (" + rows.Count + ")", "Ctrl+X", delegate { CutSelectedRows(); }, !anyLocked);
                menu.AddItem("粘贴", "Ctrl+V", delegate { PasteRows(); }, HasRowClipboard);
                menu.AddSeparator();
                menu.AddItem("删除选中 (" + rows.Count + ")", "Del", delegate { DeleteSelected(); });
                if (anyLocked)
                {
                    menu.AddSeparator();
                    menu.AddItem("含已收藏项 · 启停和删除会同步收藏副本；剪切仍被锁定", "", delegate { }, false);
                }
            }
            menu.AddSeparator();
            if (_list.Items.Count > 1)
                menu.AddItem("全选", "Ctrl+A", delegate { _list.SelectAll(); });
            menu.AddItem("新增快捷键…", "Ctrl+N", delegate { AddMapping(); });
            menu.ShowAt(Cursor.Position);
        }

        /// <summary>
        /// Right-click on the blank part of the shortcut list: the same commands
        /// that make sense without a row, so the empty area is not a dead end.
        /// </summary>
        private void ShowEmptyListMenu()
        {
            MPopupMenu menu = new MPopupMenu();
            menu.AddItem("新增快捷键…", "Ctrl+N", delegate { AddMapping(); });
            if (_list.Items.Count > 0)
                menu.AddItem("全选", "Ctrl+A", delegate { _list.SelectAll(); });
            // Paste needs no selection: the rows land at the end of the list.
            menu.AddItem("粘贴", "Ctrl+V", delegate { PasteRows(); }, HasRowClipboard);
            menu.AddSeparator();
            menu.AddItem("搜索快捷键…", "", delegate { _search.Inner.Focus(); });
            menu.AddItem("刷新列表", "F5", delegate { RefreshList(); ShowStatus("列表已刷新", MInfoSeverity.Info); });
            menu.ShowAt(Cursor.Position);
        }

        private void ToggleRow(MappingListItem row)
        {
            if (row == null) return;
            KeyMapping mapping = row.Mapping;
            List<KeyMapping> one = new List<KeyMapping>(); one.Add(mapping);
            SetEnabledTransactional(one, !mapping.Enabled, mapping.Enabled ? "停用快捷键" : "启用快捷键");
        }

        private void DeleteSelected()
        {
            List<MappingListItem> rows = SelectedRows;
            if (rows.Count == 0)
            {
                if (_currentPage == "keys") DeleteKeyBindings();
                return;
            }
            if (rows.Count == 1)
            {
                DeleteRow(rows[0]);
                return;
            }
            List<KeyMapping> deleting = new List<KeyMapping>();
            foreach (MappingListItem row in rows) if (row != null && row.Mapping != null) deleting.Add(row.Mapping);
            DeletePlan plan = PlanDeletion(deleting);
            string message = "确定要删除选中的 " + rows.Count + " 条快捷键吗？" + FavoriteDeleteNotice(plan);
            if (!MDialog.Confirm(this, "删除快捷键", message, "删除", "取消", MDialogKind.Warning)) return;
            ExecuteDeletion(plan, "删除快捷键");
        }

        private void DeleteRow(MappingListItem row)
        {
            if (row == null) return;
            KeyMapping mapping = row.Mapping;
            List<KeyMapping> one = new List<KeyMapping>(); one.Add(mapping);
            DeletePlan plan = PlanDeletion(one);
            string confirm = "确定要删除快捷键 " + mapping.TriggerText + " 吗？";
            if (plan.Targets.Count > 0) confirm += FavoriteDeleteNotice(plan);
            else if (mapping.Favorite) confirm += "\r\n\r\n此收藏组合在其他预设里没有同组收藏副本，只删除当前这一条。";
            if (!MDialog.Confirm(this, "删除快捷键", confirm, "删除", "取消", MDialogKind.Warning)) return;
            ExecuteDeletion(plan, "删除快捷键");
        }

        /// <summary>
        /// The list already moved the rows; mirror the same block move onto the
        /// mapping order so the saved order matches what is on screen. Rows that
        /// the current filter hides stay where they are relative to their anchors.
        /// </summary>
        private void ReorderMappings(MListReorderEventArgs args)
        {
            if (args == null || args.Count <= 0) return;
            List<MappingListItem> rows = new List<MappingListItem>();
            foreach (MListItem item in _list.Items)
            {
                MappingListItem row = item as MappingListItem;
                if (row != null) rows.Add(row);
            }
            if (args.To < 0 || args.To + args.Count > rows.Count) return;

            List<KeyMapping> block = new List<KeyMapping>();
            for (int i = 0; i < args.Count; i++)
            {
                KeyMapping mapping = rows[args.To + i].Mapping;
                if (mapping != null && !block.Contains(mapping)) block.Add(mapping);
            }
            if (block.Count == 0) return;
            // Favourites may be reordered locally. This only changes MappingList;
            // no target preset order or payload is touched by a local row drag.
            int nextRow = args.To + args.Count;
            KeyMapping anchor = nextRow < rows.Count ? rows[nextRow].Mapping : null;

            PushMappingUndo("调整快捷键顺序");
            List<KeyMapping> mappings = MappingList;
            foreach (KeyMapping mapping in block) mappings.Remove(mapping);
            int insertAt = anchor == null ? mappings.Count : mappings.IndexOf(anchor);
            if (insertAt < 0) insertAt = mappings.Count;
            mappings.InsertRange(insertAt, block);

            SaveAndApply();
            RefreshList();
            ShowStatus("已调整 " + block.Count + " 条快捷键的顺序", MInfoSeverity.Success);
        }

        private void AddMapping()
        {
            KeyMapping draft = new KeyMapping();
            draft.Caps = true;
            draft.KeyCode = Keys.None;
            draft.Action = "input.keys";
            // Leave the combination empty so the editor opens with no modifier
            // chip checked and no key captured: the user picks their own.
            draft.Param = "";
            draft.Note = "";
            AddMappingWithDraft(draft);
        }

        /// <summary>
        /// Shared by the list page and the keyboard preview: both hand over a
        /// prefilled draft so the editor opens on the key and layer the user is
        /// looking at instead of an empty one.
        /// </summary>
        private void AddMappingWithDraft(KeyMapping draft)
        {
            // Snapshot before the dialog so an undo also re-enables a shortcut that
            // this edit had to disable because of a conflict.
            MappingSnapshot before = CaptureMappings("新增快捷键");
            // The editor is a normal dialog: pausing the hotkey engine here made the
            // app's own shortcuts dead while it was open, which is unnecessary.
            using (MappingEditorForm dialog = new MappingEditorForm(draft, true))
            {
                DialogResult result = dialog.ShowDialog(this);
                if (result != DialogResult.OK || dialog.Result == null) return;

                KeyMapping candidate = dialog.Result;
                KeyMapping favoriteCollision = FindFavoriteCollision(candidate, null);
                if (favoriteCollision != null)
                {
                    ShowStatus("组合「" + favoriteCollision.TriggerText
                        + "」已收藏，不能向它的组合新增或覆盖快捷键；请先取消该收藏或换一个普通组合", MInfoSeverity.Warning);
                    return;
                }
                KeyMapping conflict = FindConflict(candidate, null);
                if (conflict != null && IsProtectedMapping(conflict))
                {
                    ShowFavoriteProtected("停用冲突快捷键", conflict);
                    return;
                }
                if (conflict != null)
                {
                    string message = "快捷键 " + candidate.TriggerText + " 已被“" + conflict.ActionText + "”使用。\r\n\r\n是否停用原来的快捷键并继续？";
                    if (!MDialog.Confirm(this, "快捷键冲突", message, "停用原快捷键", "取消")) return;
                    conflict.Enabled = false;
                }
                PushMappingUndo(before);
                MappingList.Add(candidate);
                SaveAndApply();
                RefreshList();
                ShowStatus("已新增：" + candidate.TriggerText, MInfoSeverity.Success);
            }
        }

        private void EditMapping(KeyMapping mapping)
        {
            if (mapping == null) return;
            bool favorite = IsProtectedMapping(mapping);
            MappingSnapshot before = CaptureMappings("编辑快捷键");
            using (MappingEditorForm dialog = new MappingEditorForm(mapping, false))
            {
                DialogResult result = dialog.ShowDialog(this);
                if (result != DialogResult.OK || dialog.Result == null) return;

                KeyMapping candidate = dialog.Result;
                if (favorite)
                {
                    // Trigger chips and main key were read-only; the service guard
                    // also rejects a forged candidate without touching any list,
                    // file, undo stack or redo stack.
                    candidate.Favorite = true;
                    EditFavoriteTransactional(mapping, candidate, before);
                    return;
                }
                KeyMapping favoriteCollision = FindFavoriteCollision(candidate, mapping.Id);
                if (favoriteCollision != null)
                {
                    ShowStatus("组合「" + favoriteCollision.TriggerText
                        + "」已收藏，不能把快捷键改绑到该组合或覆盖它；请先取消该收藏或换一个普通组合", MInfoSeverity.Warning);
                    return;
                }
                KeyMapping conflict = FindConflict(candidate, mapping.Id);
                if (conflict != null && IsProtectedMapping(conflict))
                {
                    ShowFavoriteProtected("停用冲突快捷键", conflict);
                    return;
                }
                if (conflict != null)
                {
                    string message = "快捷键 " + candidate.TriggerText + " 已被“" + conflict.ActionText + "”使用。\r\n\r\n是否停用原来的快捷键并继续？";
                    if (!MDialog.Confirm(this, "快捷键冲突", message, "停用原快捷键", "取消")) return;
                    conflict.Enabled = false;
                }
                PushMappingUndo(before);
                // Copy the whole candidate: copying fields one by one is how the
                // note (and, earlier, the macro restore flag) stopped being saved.
                mapping.CopyFrom(candidate);
                SaveAndApply();
                RefreshList();
                ShowStatus("已更新：" + mapping.TriggerText, MInfoSeverity.Success);
            }
        }

        private KeyMapping FindConflict(KeyMapping candidate, string ignoreId)
        {
            foreach (KeyMapping m in MappingList)
            {
                if (m == null || !m.Enabled) continue;
                // A mapping without a main key can never trigger, so it cannot be
                // the conflict partner either.
                if (m.Key == 0) continue;
                if (ignoreId != null && m.Id == ignoreId) continue;
                if (m.Caps != candidate.Caps || m.Ctrl != candidate.Ctrl || m.Alt != candidate.Alt
                    || m.Shift != candidate.Shift || m.Win != candidate.Win) continue;
                if ((m.Key & (int)Keys.KeyCode) == (candidate.Key & (int)Keys.KeyCode)) return m;
            }
            return null;
        }

        /// <summary>
        /// An existing favourite record occupying the same main key and exact chord.
        /// Adding a duplicate onto it or rebinding another shortcut onto it would
        /// alter a protected combination, so both paths refuse before any save.
        /// </summary>
        private KeyMapping FindFavoriteCollision(KeyMapping candidate, string ignoreId)
        {
            if (candidate == null) return null;
            foreach (KeyMapping m in MappingList)
            {
                if (m == null || !m.Favorite) continue;
                if (ignoreId != null && m.Id == ignoreId) continue;
                if (!FavoriteKeys.MatchesMainKey(m, candidate.Key)) continue;
                if (m.Caps != candidate.Caps || m.Ctrl != candidate.Ctrl || m.Alt != candidate.Alt
                    || m.Shift != candidate.Shift || m.Win != candidate.Win) continue;
                return m;
            }
            return null;
        }

        private void ShowMoreMenu()
        {
            MPopupMenu menu = new MPopupMenu();
            menu.AddItem("新增快捷键…", "Ctrl+N", delegate { AddMapping(); });
            menu.AddSeparator();
            menu.AddItem(_keyboardExpanded ? "收起键盘" : "展开键盘", "", delegate { ToggleKeyboard(); });
            menu.AddItem("恢复默认预设", "", delegate { ResetDefaults(); });
            menu.AddSeparator();
            menu.AddItem("撤回", "Ctrl+Z", delegate { UndoMappings(); });
            menu.AddItem("重做", "Ctrl+Y", delegate { RedoMappings(); });
            menu.AddSeparator();
            menu.AddItem("导入配置…", "", delegate { ImportSettings(); });
            menu.AddItem("导出配置…", "", delegate { ExportSettings(); });
            menu.AddItem("配置文件…", "", delegate { OpenConfigFolder(); });
            menu.ShowBelow(_moreButton, true);
        }

        private void ResetDefaults()
        {
            int pinned = FavoriteKeys.CountProtected(MappingList);
            if (pinned > 0)
            {
                ShowStatus("当前快捷键含 " + pinned + " 条已收藏快捷键，不能恢复默认（会整批覆盖）；请先取消这些收藏",
                    MInfoSeverity.Warning);
                return;
            }
            if (!MDialog.Confirm(this, "恢复默认", "恢复为默认快捷键？当前的自定义会被覆盖。",
                "恢复", "取消", MDialogKind.Warning)) return;
            PushMappingUndo("恢复默认快捷键");
            ReplaceMappingList(ActionCatalog.CreateDefaultMappings());
            SaveAndApply();
            RefreshList();
            ShowStatus("已恢复默认快捷键", MInfoSeverity.Success);
        }

        // ---- pages ---------------------------------------------------------
        /// <summary>
        /// Forces one surface and all of its visible descendants through a full
        /// invalidate/erase/paint cycle synchronously. Page and tab switches change
        /// several native child windows at once; without this commit the compositor
        /// can present a frame where the new view is only partly painted and stale
        /// controls from the previous view remain visible.
        /// </summary>
        private static void CommitSurfaceFrame(Control surface)
        {
            if (surface == null || surface.IsDisposed) return;
            surface.PerformLayout();
            if (surface.IsHandleCreated) Native.RedrawWindowNow(surface.Handle);
        }

        private void SwitchPage(string page)
        {
            if (page != "settings" && page != "about" && page != "plugins" && page != "macros") page = "keys";
            bool batch = _content != null && !_content.IsDisposed;
            if (batch) _content.SuspendLayout();
            try
            {
            if (page != "settings" && page != "about" && page != "plugins" && page != "macros") page = "keys";
            _currentPage = page;
            _pageKeys.Visible = page == "keys";
            _pageSettings.Visible = page == "settings";
            _pageMacros.Visible = page == "macros";
            _pagePlugins.Visible = page == "plugins";
            _pageAbout.Visible = page == "about";
            _navKeys.Selected = page == "keys";
            _navSettings.Selected = page == "settings";
            _navMacros.Selected = page == "macros";
            _navPlugins.Selected = page == "plugins";
            _navAbout.Selected = page == "about";

            if (page == "keys")
            {
                _titleLabel.Text = "快捷键";
                _subtitleLabel.Text = "点选键位筛选列表，点选修饰键进入主键标明状态；默认全局预设，支持根据程序自动切换预设。";
                // Coming back from another page used to leave focus on the sidebar,
                // which killed Del/Enter/arrows until the user clicked a row. The
                // list is the page's working surface, so hand it the keyboard.
                if (_list != null) _list.Focus();
            }
            else if (page == "settings")
            {
                _titleLabel.Text = "设置";
                _subtitleLabel.Text = "外观、行为与启动选项。";
            }
            else if (page == "macros")
            {
                _titleLabel.Text = "宏动作";
                _subtitleLabel.Text = "把多个动作组合成宏动作。宏动作分为标准宏和高阶宏，其中高阶宏可以根据按键状态执行更为复杂的脚本。";
                RefreshMacros();
            }
            else if (page == "plugins")
            {
                _titleLabel.Text = "插件";
                _subtitleLabel.Text = "支持 .cs 与 .zip：直接拖进窗口导入，动作立即可用。";
                RefreshPlugins();
            }
            else
            {
                _titleLabel.Text = "关于";
                _subtitleLabel.Text = "版本信息、软件更新与支持作者。";
            }

            // The header selector belongs to the shortcuts page only; the title
            // width reserve depends on it, so re-run the content layout once the
            // shell has real dimensions.
                UpdatePresetBarVisibility();
                if (_shellReady) LayoutContent();
                if (_shellReady) AnimateNavIndicator(NavForPage(page));
            }
            finally
            {
                if (batch)
                {
                    _content.ResumeLayout(false);
                    if (_shellReady) CommitSurfaceFrame(_content);
                }
            }
        }

        // ---- engine / config plumbing --------------------------------------
        private void SetEnabled(bool enabled)
        {
            if (_syncing) return;
            _settings.Enabled = enabled;
            if (!enabled) StopRunningMacros();
            if (_engine != null)
            {
                _engine.UpdateSettings(_settings);
                if (enabled) _engine.Start();
                else _engine.Stop();
            }
            SaveQuiet();
            UpdateStatusUi();
            ShowStatus(enabled ? "快捷键已启用" : "快捷键已暂停",
                enabled ? MInfoSeverity.Success : MInfoSeverity.Info);
        }

        private bool SaveAndApply()
        {
            bool ok = SaveQuiet();
            // Many controls mutate the in-memory configuration before saving. Keep
            // the live hotkeys/status consistent with that state even when the disk
            // write failed; otherwise the UI would show a change that the engine never
            // received (and a later successful save would unexpectedly activate it).
            RestartEngine();
            UpdateStatusUi();
            return ok;
        }

        private bool SaveQuiet()
        {
            try { ConfigStore.Save(_settings); return true; }
            catch (Exception ex)
            {
                ConfigStore.Log("保存配置失败：" + ex);
                ShowStatus("保存失败：" + ex.Message, MInfoSeverity.Error);
                return false;
            }
        }

        private void RestartEngine()
        {
            StopRunningMacros();
            if (_engine == null) return;
            _engine.UpdateSettings(_settings);
            _engine.Stop();
            // Keys held by the previous backend have been released through it by
            // Stop(); only now is it safe to switch the sink.
            RunOnInputAndWait(delegate { InputPipeline.Apply(_settings); });
            if (_settings.Enabled) _engine.Start();
            UpdateStatusUi();
        }

        /// <summary>Stops standard and high-order macros on the input thread (never blocks on a wedged UI).</summary>
        private void StopRunningMacros()
        {
            MacroRunner runner = _macroRunner;
            if (runner == null) return;
            runner.RequestStop();
            DispatcherThread input = _inputThread;
            if (input != null && !input.IsOwnThread && input.IsReady)
                input.Send(delegate { if (runner.IsRunning) runner.Stop(); }, 3000);
        }

        private void UpdateStatusUi()
        {
            bool running = _engine != null && _engine.IsRunning;
            bool enabled = _settings != null && _settings.Enabled;

            // Nowhere left to reflect the state but the logo: dim the mark while the
            // service is paused so the rail still reads as "off" without a switch.
            if (_logo != null) _logo.Dimmed = !enabled;
            if (_enableToggle != null && _enableToggle.Checked != enabled)
            {
                bool wasSyncing = _syncing;
                _syncing = true;
                try { _enableToggle.Checked = enabled; }
                finally { _syncing = wasSyncing; }
            }

            if (_engine == null)
            {
                _statusLabel.Text = "● 正在启动";
                _statusLabel.ForeColor = Theme.TextTertiary;
            }
            else if (running)
            {
                _statusLabel.Text = "● 运行中";
                _statusLabel.ForeColor = Theme.Success;
            }
            else if (enabled)
            {
                _statusLabel.Text = "● 启动失败";
                _statusLabel.ForeColor = Theme.Danger;
            }
            else
            {
                _statusLabel.Text = "● 已暂停";
                _statusLabel.ForeColor = Theme.Warning;
            }
            if (_tray != null) _tray.Text = "CapsLock Lite - " + _statusLabel.Text.Replace("● ", "");
            if (_trayToggleItem != null) _trayToggleItem.Text = enabled ? "暂停快捷键" : "启用快捷键";
        }

        private void PauseEngine() { if (_engine != null) _engine.PauseForDialog(); }
        private void ResumeEngine() { if (_engine != null) _engine.ResumeAfterDialog(); UpdateStatusUi(); }

        // ---- IAppHost ------------------------------------------------------
        public void ShowStatus(string message, bool error)
        {
            ShowStatus(message, error ? MInfoSeverity.Error : MInfoSeverity.Success);
        }

        public void ShowStatus(string message, MInfoSeverity severity)
        {
            if (string.IsNullOrEmpty(message) || _infoBar == null || IsDisposed) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string, MInfoSeverity>(ShowStatus),
                        new object[] { message, severity });
                }
                catch { }
                return;
            }
            _infoBar.ShowToast(message, severity);
            _infoTimer.Stop();
            _infoTimer.Start();
        }

        public void OpenCalculator()
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = "calc.exe";
                info.UseShellExecute = true;
                Process.Start(info);
            }
            catch (Exception ex)
            {
                try
                {
                    ProcessStartInfo uri = new ProcessStartInfo();
                    uri.FileName = "ms-calculator:";
                    uri.UseShellExecute = true;
                    Process.Start(uri);
                }
                catch
                {
                    ShowStatus("无法打开计算器：" + ex.Message, MInfoSeverity.Error);
                }
            }
        }

        public void OpenHelp()
        {
            try { Process.Start(HelpUrl); }
            catch (Exception ex) { ShowStatus("打开文档失败：" + ex.Message, MInfoSeverity.Error); }
        }

        public void ShowEscapeResult(string escaped, string original)
        {
            using (EscapeResultForm dialog = new EscapeResultForm(escaped, original))
                dialog.ShowDialog(this);
        }

        public void ReloadFromDisk()
        {
            _settings = ConfigStore.LoadOrCreate();
            string loadNotice = ConfigStore.LastLoadNotice;
            PauseEngine();
            try
            {
                ConfigStore.Normalize(_settings);
                if (_engine != null) _engine.UpdateSettings(_settings);
            }
            finally { ResumeEngine(); }
            SyncStartup();
            MacroLibrary.RefreshCatalog(_settings.Macros);
            SyncControlsFromSettings();
            // The reload replaces every preset object too; the selector must not
            // keep pointing at a list that is no longer part of the settings.
            ResetPresetState();
            RestartEngine();
            RefreshList();
            // The reload replaces every mapping object, so old undo snapshots would
            // resurrect entries that no longer exist in the file.
            ClearMappingHistory();
            if (_currentPage == "macros") RefreshMacros();
            if (_currentPage == "plugins") RefreshPlugins();
            ShowStatus(loadNotice ?? "配置已重新加载", loadNotice != null ? MInfoSeverity.Warning : MInfoSeverity.Success);
        }

        private bool _startupOpBusy;
        private System.Threading.Thread _startupWorker;

        private sealed class StartupOperation
        {
            public Action Work;
            public Action<string> Completed;
        }

        private readonly Queue<StartupOperation> _startupOperations = new Queue<StartupOperation>();

        private void SetStartupTogglesEnabled(bool enabled)
        {
            if (_startupToggle != null) _startupToggle.Enabled = enabled;
            if (_minimizedToggle != null) _minimizedToggle.Enabled = enabled;
        }

        private void RunStartupOnBackground(Action workOnThread, Action<string> afterOnUi)
        {
            if (workOnThread == null || IsDisposed || Disposing) return;
            // Enrollment and cleanup may arrive while a UAC prompt or task update is
            // still in flight (for example, importing a config). Serialize them in
            // arrival order instead of silently dropping the later request.
            _startupOperations.Enqueue(new StartupOperation { Work = workOnThread, Completed = afterOnUi });
            StartNextStartupOperation();
        }

        private void StartNextStartupOperation()
        {
            if (_startupOpBusy || _startupOperations.Count == 0) return;
            StartupOperation operation = _startupOperations.Dequeue();
            _startupOpBusy = true;
            SetStartupTogglesEnabled(false);
            System.Threading.Thread worker = new System.Threading.Thread(delegate()
            {
                string caughtError = null;
                try { operation.Work(); }
                catch (Exception ex) { caughtError = ex.Message; ConfigStore.Log("后台自启操作异常：" + ex); }
                PostToUi(delegate
                {
                    _startupOpBusy = false;
                    if (IsDisposed || Disposing) return;
                    SetStartupTogglesEnabled(true);
                    SyncControlsFromSettings();
                    try { if (operation.Completed != null) operation.Completed(caughtError); }
                    finally { StartNextStartupOperation(); }
                });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.Startup";
            _startupWorker = worker;
            worker.Start();
        }

        /// <summary>
        /// A Windows shutdown/taskbar exit can arrive while a startup task update or
        /// its UAC helper is still running. Let the current worker finish and pump
        /// queued latest-intent operations before tearing down configuration/hooks.
        /// The bound prevents an abandoned elevation prompt hanging exit forever.
        /// </summary>
        private void DrainStartupOperationsOnExit(int timeoutMs)
        {
            if (!_startupOpBusy && _startupOperations.Count == 0) return;
            long deadline = Native.NowMs() + Math.Max(0, timeoutMs);
            while ((_startupOpBusy || _startupOperations.Count > 0) && Native.NowMs() < deadline)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
            if (_startupOpBusy || _startupOperations.Count > 0)
                ConfigStore.Log("退出时开机启动操作仍未完成，已等待超时；请求的启动设置已保存，下次启动会重新同步。");
        }

        private void SyncStartup(bool adoptExisting = true)
        {
            if (IsDisposed || Disposing) return;
            bool wantStartup = _settings.RunAtStartup;
            bool minimized = _settings.StartMinimized;
            string errorBox = null;
            bool adoptFound = false, applyFailed = false;
            RunStartupOnBackground(delegate
            {
                if (wantStartup)
                {
                    if (!StartupManager.Apply(true, minimized))
                        applyFailed = true;
                    return;
                }
                if (adoptExisting && StartupManager.IsLiveForThisExecutable())
                {
                    adoptFound = true;
                    return;
                }
                string error;
                if (!StartupManager.RemoveLegacyOnly(out error) && !string.IsNullOrEmpty(error))
                    errorBox = "无法清理旧版开机启动项：" + error;
            }, delegate
            {
                if (applyFailed)
                {
                    _settings.RunAtStartup = false;
                    SaveQuiet();
                    _syncing = true;
                    try { if (_startupToggle != null) _startupToggle.Checked = false; }
                    finally { _syncing = false; }
                    ShowStatus("无法创建计划任务开机启动，已自动关闭该选项：" + StartupManager.LastError, MInfoSeverity.Error);
                }
                else if (adoptFound)
                {
                    _settings.RunAtStartup = true;
                    SaveQuiet();
                    _syncing = true;
                    try { if (_startupToggle != null) _startupToggle.Checked = true; }
                    finally { _syncing = false; }
                }
                if (!string.IsNullOrEmpty(errorBox)) ShowStatus(errorBox, MInfoSeverity.Error);
            });
        }

        private void ExportSettings()
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "导出配置";
                dialog.Filter = "JSON 配置|*.json|所有文件|*.*";
                dialog.FileName = "CapsLockLite-settings.json";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ConfigStore.Export(_settings, dialog.FileName);
                    ShowStatus("已导出到 " + dialog.FileName, MInfoSeverity.Success);
                }
                catch (Exception ex) { ShowStatus("导出失败：" + ex.Message, MInfoSeverity.Error); }
            }
        }

        private void ImportSettings()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "导入配置";
                dialog.Filter = "JSON 配置|*.json|所有文件|*.*";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    AppSettings imported = ConfigStore.Import(dialog.FileName);
                    int launchActions = 0;
                    int pluginActions = 0;
                    int mappingCount = 0;
                    int favoriteCount = 0;
                    int presetCount = imported.Presets == null ? 0 : imported.Presets.Count;
                    List<List<KeyMapping>> importedLists = ShortcutSets.All(imported);
                    for (int l = 0; l < importedLists.Count; l++)
                    {
                        List<KeyMapping> list = importedLists[l];
                        mappingCount += list.Count;
                        favoriteCount += FavoriteKeys.CountProtected(list);
                        foreach (KeyMapping mapping in list)
                        {
                            if (mapping == null || mapping.Action == null) continue;
                            if (mapping.Action.StartsWith("launch.", StringComparison.OrdinalIgnoreCase))
                                launchActions++;
                            if (ActionCatalog.IsPluginActionId(mapping.Action))
                                pluginActions++;
                        }
                    }

                    string summary = "将导入 " + mappingCount + " 条快捷键"
                        + (favoriteCount > 0 ? "、" + favoriteCount + " 条已收藏快捷键（保留只读保护）" : "")
                        + (presetCount > 0 ? "，以及 " + presetCount + " 个程序预设（含绑定程序）" : "")
                        + "。\r\n\r\n"
                        + "其中会调用外部程序或网址的动作：" + launchActions + " 条\r\n"
                        + "依赖插件的动作：" + pluginActions + " 条\r\n\r\n"
                        + "为避免配置本身成为执行入口，导入后快捷键会保持暂停，"
                        + "开机启动会被关闭；插件动作要等你确认信任后才会执行。\r\n\r\n"
                        + "是否继续导入？";
                    if (!MDialog.Confirm(this, "导入配置", summary, "导入", "取消", MDialogKind.Warning)) return;

                    imported.Enabled = false;
                    imported.RunAtStartup = false;

                    AppSettings previous = _settings;
                    try
                    {
                        ConfigStore.Save(imported);
                    }
                    catch
                    {
                        _settings = previous;
                        throw;
                    }
                    _settings = imported;
                    MacroLibrary.RefreshCatalog(_settings.Macros);
                    // The selector points at a preset from the previous settings;
                    // fall back to 全局 before the list is rebuilt.
                    ResetPresetState();
                    // Undo history belongs to the previous configuration, not to the
                    // imported one; mixing them would let 撤回 restore foreign rows.
                    ClearMappingHistory();
                    if (_engine != null) _engine.UpdateSettings(_settings);
                    SyncControlsFromSettings();
                    RestartEngine();
                    RefreshList();
                    if (_currentPage == "macros") RefreshMacros();
                    if (_currentPage == "plugins") RefreshPlugins();
                    string startupError = null;
                    RunStartupOnBackground(delegate
                    {
                        // Imported config promises startup stays off; do not let
                        // auto-adoption immediately turn it back on.
                        bool removed = StartupManager.Apply(false, imported.StartMinimized);
                        if (!removed && !string.IsNullOrEmpty(StartupManager.LastError))
                            startupError = StartupManager.LastError;
                        if (startupError == null)
                        {
                            string legacyErr;
                            if (!StartupManager.RemoveLegacyOnly(out legacyErr) && !string.IsNullOrEmpty(legacyErr))
                                startupError = legacyErr;
                        }
                    }, delegate
                    {
                        if (!string.IsNullOrEmpty(startupError))
                            ShowStatus("配置已导入，但计划任务/旧启动项未能关闭：" + startupError, MInfoSeverity.Error);
                        else
                            ShowStatus("配置已导入并暂停；请检查快捷键后再启用。", MInfoSeverity.Warning);
                    });
                }
                catch (Exception ex) { ShowStatus("导入失败：" + ex.Message, MInfoSeverity.Error); }
            }
        }

        private void OpenConfigFolder()
        {
            using (ConfigFolderForm dialog = new ConfigFolderForm(ConfigStore.EnsureDirectory()))
            {
                // The Caps layer keeps working while this window is open: opening a
                // configuration page must not take the user's shortcuts away.
                dialog.ShowDialog(this);
                if (dialog.Changed) ReloadFromDisk();
            }
        }

        /// <summary>Selects one of the six named themes and applies it immediately.</summary>
        private void SelectTheme(string id)
        {
            string canonical = Theme.NormalizeId(id, false);
            if (_settings.ThemeId == canonical && Theme.CurrentId == canonical) return;
            _settings.ThemeId = canonical;
            _settings.DarkMode = Theme.IsDarkId(canonical);
            SaveQuiet();
            ApplyTheme();
        }

        // Backward-compatible helper for the two original demo hooks.
        private void ToggleDarkMode(bool dark)
        {
            SelectTheme(dark ? ThemeIds.Obsidian : ThemeIds.Porcelain);
        }

        // ---- theme / dpi rebuild --------------------------------------------
        private void ApplyTheme()
        {
            if (IsDisposed) return;
            string id = Theme.NormalizeId(_settings.ThemeId, _settings.DarkMode);
            _settings.ThemeId = id;
            _settings.DarkMode = Theme.IsDarkId(id);
            Theme.ApplyTheme(id);
            if (_themePicker != null) _themePicker.SelectedId = Theme.CurrentId;
            RefreshThemeUi();
            ShowStatus("已切换到主题 · " + Theme.CurrentName, MInfoSeverity.Info);
        }

        private static void ApplyThemeAware(Control root)
        {
            if (root == null) return;
            foreach (Control child in root.Controls)
            {
                IThemeAware aware = child as IThemeAware;
                if (aware != null) aware.ApplyPalette();
                if (child.HasChildren) ApplyThemeAware(child);
            }
        }

                private void RefreshThemeUi()
            {
                if (!base.IsDisposed)
                {
                    BackColor = Theme.Background;
                    ForeColor = Theme.TextPrimary;
                    if (_sidebar != null)
                    {
                        _sidebar.BackColor = Theme.Sidebar;
                        _sidebar.Invalidate(invalidateChildren: true);
                    }
                    if (_divider != null)
                    {
                        _divider.BackColor = Theme.Stroke;
                    }
                    if (_content != null)
                    {
                        _content.BackColor = Theme.Background;
                    }
                    if (_pageHost != null)
                    {
                        _pageHost.BackColor = Theme.Background;
                    }
                    if (_pageKeys != null)
                    {
                        _pageKeys.BackColor = Theme.Background;
                    }
                    if (_pageSettings != null)
                    {
                        _pageSettings.BackColor = Theme.Background;
                    }
                    if (_pageMacros != null)
                    {
                        _pageMacros.BackColor = Theme.Background;
                    }
                    if (_pagePlugins != null)
                    {
                        _pagePlugins.BackColor = Theme.Background;
                    }
                    if (_pageAbout != null)
                    {
                        _pageAbout.BackColor = Theme.Background;
                        RefreshAboutTheme();
                    }
                    if (_keyboardHost != null)
                    {
                        _keyboardHost.BackColor = Theme.Background;
                    }
                    if (_keyboard != null)
                    {
                        _keyboard.BackColor = Theme.Surface;
                        _keyboard.Invalidate(invalidateChildren: true);
                    }
                    if (_keyboardHeader != null)
                    {
                        _keyboardHeader.Invalidate();
                    }
                    if (_settingsHost != null)
                    {
                        _settingsHost.BackColor = Theme.Background;
                    }
                    if (_settingsCanvas != null)
                    {
                        _settingsCanvas.BackColor = Theme.Background;
                    }
                    ApplyThemeAware(this);
                    Theme.RefreshLabelColors();
                    // The caption is native: follow the chosen theme's light/dark state
                    // immediately, not only after the next rebuild or restart.
                    Native.SetDarkTitleBar(base.Handle, Theme.IsDark);
                    PluginRuntime.NotifyThemeChanged();
                    if (_trayMenu != null)
                    {
                        _trayMenu.BackColor = Theme.Surface;
                        _trayMenu.ForeColor = Theme.TextPrimary;
                    }
                    UpdateStatusUi();
                    Invalidate(invalidateChildren: true);
                }
            }

        /// <summary>
        /// Disposes and rebuilds the whole control tree. Palette and DPI are
        /// static theme state, so every self-drawn control has to be recreated
        /// with freshly measured sizes after either one changes.
        /// </summary>
                private void RebuildUi()
            {
                if (!base.IsDisposed)
                {
                    string currentPage = _currentPage;
                    int settingsSection = _settingsSection;
                    if (_navIndicatorAnim != null)
                    {
                        _navIndicatorAnim.Cancel();
                        _navIndicatorAnim = null;
                    }
                    Theme.ApplyTheme(_settings.ThemeId);
                    _settings.DarkMode = Theme.IsDark;
                    SuspendLayout();
                    BackColor = Theme.Background;
                    ForeColor = Theme.TextPrimary;
                    while (base.Controls.Count > 0)
                    {
                        Control control = base.Controls[0];
                        base.Controls.RemoveAt(0);
                        control.Dispose();
                    }
                    _statusLabel = null;
                    _logo = null;
                    _tagline = null;
                    _search = null;
                    _list = null;
                    _infoBar = null;
                    _sidebar = null;
                    _divider = null;
                    _content = null;
                    _enableLabel = null;
                    _enableToggle = null;
                    _shellReady = false;
                    BuildShell();
                    LayoutShell();
                    _settingsSection = settingsSection;
                    RebuildSettingsSection();
                    SwitchPage(currentPage);
                    RefreshList();
                    SyncControlsFromSettings();
                    UpdateStatusUi();
                    if (_trayMenu != null)
                    {
                        _trayMenu.BackColor = Theme.Surface;
                        _trayMenu.ForeColor = Theme.TextPrimary;
                    }
                    LayoutShell();
                    ResumeLayout(performLayout: true);
                    Native.SetDarkTitleBar(base.Handle, Theme.IsDark);
                    Native.SetRoundedCorners(base.Handle, round: true);
                }
            }

        // ---- shortcuts ------------------------------------------------------
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (CloseShortcutFilter.IsCloseChord(keyData))
            {
                Close();
                return true;
            }
            if ((keyData & Keys.Control) == Keys.Control)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key == Keys.N)
                {
                    if (_currentPage == "macros") NewMacro();
                    else AddMappingForKey();
                    return true;
                }
                if (key == Keys.D && _currentPage == "macros"
                    && _macroList != null && _macroList.Focused)
                {
                    DuplicateSelectedMacros();
                    return true;
                }
                if (key == Keys.E)
                {
                    if (_currentPage == "macros") EditSelectedMacro();
                    else EditSelectedKeyMapping();
                    return true;
                }
                if (key == Keys.R)
                {
                    if (_currentPage == "macros") RunSelectedMacro();
                    return true;
                }
                if (key == Keys.X || key == Keys.C || key == Keys.V)
                {
                    // Two clipboards live on this page: rows the user selected
                    // themselves win, and otherwise the chord selected on the board
                    // wins over the row the list merely picked by itself. That
                    // auto-selected row is the old bug: the board is pointer-driven
                    // and never takes keyboard focus, so after a cap is clicked the
                    // list keeps focus and its first row stays selected -- letting it
                    // own Ctrl+C left the key clipboard empty and pasting said
                    // "剪贴板是空的". With no chord selected the row clipboard still
                    // works on the auto-selected row. Typing into the search box keeps
                    // normal text editing.
                    bool typing = _search != null && _search.ContainsFocus;
                    if (_currentPage == "keys" && !typing)
                    {
                        bool rows = _list != null && _list.Focused && _list.SelectedCount > 0;
                        if (rows && _listSelectionFromUser)
                        {
                            if (key == Keys.X) CutSelectedRows();
                            else if (key == Keys.C) CopySelectedRows();
                            else PasteRows();
                            return true;
                        }
                        if (HasKeyboardFilter && _selectedKeys.Count > 0)
                        {
                            if (key == Keys.X) CutKeyBindings();
                            else if (key == Keys.C) CopyKeyBindings();
                            else PasteKeyBindings();
                            return true;
                        }
                        if (rows)
                        {
                            if (key == Keys.X) CutSelectedRows();
                            else if (key == Keys.C) CopySelectedRows();
                            else PasteRows();
                            return true;
                        }
                        if (key == Keys.V && _list != null && _list.Focused)
                        {
                            PasteRows();
                            return true;
                        }
                    }
                }
                if (key == Keys.Z || key == Keys.Y)
                {
                    // Undo covers every shortcut edit on the page, including the
                    // keyboard and clipboard commands, so it is handled here rather
                    // than by the list (which only knows about its own rows).
                    bool typing = _search != null && _search.ContainsFocus;
                    if (_currentPage == "keys" && !typing)
                    {
                        if (key == Keys.Y || (keyData & Keys.Shift) == Keys.Shift) RedoMappings();
                        else UndoMappings();
                        return true;
                    }
                }
            }
            if ((keyData == Keys.Enter || keyData == Keys.Space) && _currentPage == "keys"
                && ActiveControl == null && (_search == null || !_search.ContainsFocus)
                && HasKeyboardFilter && _selectedKeys.Count == 1 && _selectedKey != Keys.None)
            {
                // A keycap click clears focus from the list (the board is
                // pointer-driven). The shortcut printed beside the context-menu
                // command must still work in that neutral-focus state.
                List<KeyMapping> onKey = MappingsOnSelectedKey();
                if (onKey.Count > 0)
                {
                    if (keyData == Keys.Enter) EditSelectedKeyMapping();
                    else ToggleSelectedKeyMappings();
                    return true;
                }
            }
            if (keyData == Keys.Delete)
            {
                // Del is a page-level command like Ctrl+X/C/V: it works even when
                // focus moved off the list, and with no row selected it removes the
                // shortcuts on the selected chord.
                bool typing = _search != null && _search.ContainsFocus;
                if (_currentPage == "keys" && !typing)
                {
                    // With several main keys picked on the board, deletion is
                    // the only keyboard action the user still has; it must win
                    // over any row that happened to stay selected in the list.
                    if (IsMultiKeySelection)
                    {
                        DeleteKeyBindings();
                        return true;
                    }
                    if (_list != null && _list.SelectedCount > 0)
                    {
                        DeleteSelected();
                        return true;
                    }
                    if (HasKeyboardBindingSelection)
                    {
                        DeleteKeyBindings();
                        return true;
                    }
                }
            }
            if (keyData == Keys.F5)
            {
                if (_currentPage == "macros") { RefreshMacros(); ShowStatus("列表已刷新", MInfoSeverity.Info); return true; }
                ReloadFromDisk();
                return true;
            }
            if (keyData == Keys.Escape && _currentPage == "macros")
            {
                if (_macroSearch != null && _macroSearch.Text.Length > 0)
                {
                    _macroSearch.Text = "";
                    RefreshMacros();
                    return true;
                }
            }
            if (keyData == Keys.Escape)
            {
                // Esc cancels a key drag before unwinding anything else.
                if (_keyboard != null && _keyboard.IsDragging)
                {
                    _keyboard.CancelDrag();
                    return true;
                }
                // Esc unwinds the filters first, then the search box.
                if (_selectedKeys.Count > 0 || _selectedKey != Keys.None)
                {
                    ClearKeyboardSelection();
                    return true;
                }
                if (HasKeyboardFilter)
                {
                    ClearKeyboardFilter();
                    return true;
                }
                if (_search != null && _search.Text.Length > 0)
                {
                    _search.Text = "";
                    RefreshList();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- lifecycle ------------------------------------------------------
        /// <summary>
        /// The very first show is skipped when the app starts in the tray. The
        /// window handle, hotkey engine and tray icon are all created, but the
        /// window is never mapped, so nothing flashes on screen and disappears
        /// again a moment later.
        /// </summary>
        protected override void SetVisibleCore(bool value)
        {
            if (value && _startMinimized && !_initialShowHandled
                && string.IsNullOrEmpty(_demo))
            {
                _initialShowHandled = true;
                if (!IsHandleCreated) CreateControl();
                EnsureRuntime();
                base.SetVisibleCore(false);
                ShowTrayBalloon();
                return;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            EnsureRuntime();
        }

        /// <summary>
        /// Creates the hotkey engine, the executor and the startup wiring exactly
        /// once. Form.Load does not run when the first show is suppressed, so
        /// this is also called from SetVisibleCore.
        /// </summary>
        private void EnsureRuntime()
        {
            if (_runtimeStarted) return;
            _runtimeStarted = true;

            _engine = new HotkeyManager(_settings, Handle);
            // These callbacks come from the hook thread now, so everything they touch
            // is handed to the executor's own thread first.
            _engine.ActionTriggered += delegate(KeyMapping mapping)
            {
                ActionExecutor executor = _executor;
                if (executor != null) executor.Enqueue(mapping);
            };
            _engine.HoldStarted += delegate(KeyMapping mapping)
            {
                ActionExecutor executor = _executor;
                if (executor != null) executor.Post(delegate { executor.BeginKeyHold(mapping); }, false);
            };
            _engine.HoldRepeated += delegate(KeyMapping mapping)
            {
                ActionExecutor executor = _executor;
                if (executor != null) executor.Post(delegate { executor.RepeatKeyHold(mapping); }, false);
            };
            _engine.HoldEnded += delegate(KeyMapping mapping)
            {
                ActionExecutor executor = _executor;
                if (executor != null) executor.Post(delegate { executor.EndKeyHold(mapping); }, false);
            };
            _engine.HighOrderPressed += delegate(KeyMapping mapping, long token)
            {
                MacroRunner runner = _macroRunner;
                if (runner == null || _executor == null) return;
                // Decide on the hook thread whether to accept or reject. A busy macro
                // rejects here and now — nothing is queued to start later.
                string error;
                if (!runner.TryScheduleHighOrder(mapping.Action, token,
                    delegate(string started)
                {
                    RunOnUi(delegate
                    {
                        if (_currentPage == "macros") RefreshMacros();
                        else ShowStatus("正在运行高阶宏“" + started + "”", MInfoSeverity.Info);
                    });
                },
                    delegate(string failed)
                    {
                        RunOnUi(delegate { ShowStatus(failed, MInfoSeverity.Error); });
                    }, out error))
                {
                    if (!string.IsNullOrEmpty(error))
                        RunOnUi(delegate { ShowStatus(error, MInfoSeverity.Error); });
                }
            };
            _engine.HighOrderReleased += delegate(long token)
            {
                // This callback is on the low-level hook thread. Do not queue it behind
                // the input step that may be sleeping for a long Hold: notify the runner
                // directly so it can wake and abort that step immediately.
                MacroRunner runner = _macroRunner;
                if (runner != null) runner.RequestHighOrderRelease(token);
            };
            _engine.HighOrderCanceled += delegate
            {
                // Cancel signals immediately from this thread so a sleeping Hold wakes
                // without queueing behind it on the input thread.
                MacroRunner runner = _macroRunner;
                if (runner != null) runner.RequestStop();
            };
            _engine.UiPost = delegate(Action work)
            {
                if (IsDisposed) return;
                if (InvokeRequired) BeginInvoke(work);
                else work();
            };
            _engine.StatusChanged += delegate(string message, MInfoSeverity severity)
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                    BeginInvoke(new Action<string, MInfoSeverity>(ShowStatus),
                        new object[] { message, severity });
                else
                    ShowStatus(message, severity);
            };
            // Injection and macro scheduling get their own thread as well: the actions
            // send input, wait for delivery and pace the steps, none of which should
            // ever depend on the window being responsive.
            _uiHost = new UiHost(this, this);
            _inputThread = new DispatcherThread("CapsLockLite.Input");
            DispatcherThread input = _inputThread;
            ActionExecutor createdExecutor = null;
            MacroRunner createdRunner = null;
            bool inputBuilt = false;
            try
            {
                inputBuilt = input.Send(delegate
                {
                    createdExecutor = new ActionExecutor(_uiHost, input.Anchor);
                    createdRunner = new MacroRunner(createdExecutor, _uiHost,
                        delegate { return _settings.Macros; },
                        delegate { return _settings.MacroRunLog; });
                    createdRunner.StateChanged += delegate { OnMacroStateChanged(); };
                    createdExecutor.MacroStartHook = StartMacroFromAction;
                    // A deferred mouse action wakes the macro runner the moment it is done,
                    // so a click step costs no extra timer tick.
                    createdExecutor.Idle += delegate
                    {
                        MacroRunner current = createdRunner;
                        if (current != null) current.Wake();
                    };
                });
            }
            catch (Exception ex) { ConfigStore.Log("初始化输入线程异常：" + ex); }
            if (!inputBuilt || createdExecutor == null || createdRunner == null)
            {
                // Never leave an apparently running application whose input worker
                // fields are null: every hotkey and macro would silently do nothing.
                _executor = null;
                _macroRunner = null;
                _runtimeStarted = false;
                ConfigStore.Log("输入线程初始化失败，快捷键运行时未启动。");
                throw new InvalidOperationException("输入线程初始化失败，快捷键运行时未启动。请重启程序后重试。");
            }
            _executor = createdExecutor;
            _macroRunner = createdRunner;
            if (_engine != null)
                _engine.HighOrderHoldProbe = delegate { return createdRunner.IsHighOrderHolding; };

            MacroLibrary.RefreshCatalog(_settings.Macros);
            SyncStartup();
            RunOnInputAndWait(delegate { InputPipeline.Apply(_settings); });
            if (_settings.Enabled) _engine.Start();
            UpdateStatusUi();
        }

                protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Native.SetDarkTitleBar(base.Handle, Theme.IsDark);
                Native.SetRoundedCorners(base.Handle, round: true);
                if (_engine != null)
                {
                    _engine.UpdateOwner(base.Handle);
                }
            }

        /// <summary>
        /// The constructor runs before the window exists, so DeviceDpi there is
        /// usually the primary monitor's. Re-check once the window sits on its
        /// real monitor and rebuild at the correct scale if they differ.
        /// </summary>
        /// <summary>Runs work on the input thread (injection + macro scheduling).</summary>
        private void RunOnInput(Action work)
        {
            if (work == null) return;
            DispatcherThread input = _inputThread;
            if (input == null || input.IsOwnThread) work();
            else input.Post(work);
        }

        /// <summary>Runs work on the input thread and waits for it (state switches).</summary>
        private void RunOnInputAndWait(Action work)
        {
            if (work == null) return;
            DispatcherThread input = _inputThread;
            if (input == null || input.IsOwnThread) work();
            else input.Send(work);
        }

        /// <summary>Runs work on the UI thread from anywhere.</summary>
        private void RunOnUi(Action work)
        {
            if (work == null || IsDisposed) return;
            if (InvokeRequired) BeginInvoke(work);
            else work();
        }

        private void EnsureDpi()
        {
            int dpi = DeviceDpi;
            if (dpi <= 0 || dpi == _uiDpi) return;
            _uiDpi = dpi;
            Theme.SetDpi(dpi);
            // The window was laid out with the wrong scale, so its current client
            // size carries no meaning; restore the design size at the new scale.
            ClientSize = StartupClientSize();
            MinimumSize = new Size(Theme.S(960), Theme.S(680));
            RebuildUi();
        }

        /// <summary>
        /// WM_DPICHANGED is the only reliable signal that the window moved to a
        /// monitor with a different scale; the manifest asks for PerMonitorV2 so
        /// the system sends it. Windows supplies the suggested window rect in
        /// physical pixels for the new DPI, which we apply before re-measuring.
        /// </summary>
        private void OnDpiChanged(IntPtr wParam, IntPtr lParam)
        {
            int dpi = (int)(wParam.ToInt64() & 0xFFFF);
            if (dpi <= 0) dpi = DeviceDpi;

            // Only a normal window takes the suggested rect; a maximized or
            // minimized window is resized by the system and would end up in a
            // contradictory state if we forced a restored rectangle onto it.
            if (lParam != IntPtr.Zero && WindowState == FormWindowState.Normal)
            {
                Native.RECT suggested = (Native.RECT)Marshal.PtrToStructure(
                    lParam, typeof(Native.RECT));
                if (suggested.Width > 0 && suggested.Height > 0)
                {
                    Native.SetWindowPos(Handle, IntPtr.Zero, suggested.Left, suggested.Top,
                        suggested.Width, suggested.Height,
                        Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                }
            }

            if (dpi == _uiDpi) return;
            ConfigStore.Log("DPI 变化：" + _uiDpi + " → " + dpi);
            _uiDpi = dpi;
            Theme.SetDpi(dpi);
            MinimumSize = new Size(Theme.S(960), Theme.S(680));
            ScheduleDpiRebuild();
        }

        /// <summary>
        /// Rebuilding inside WndProc would dispose the very controls whose
        /// messages are still being dispatched, so defer one message-loop pass.
        /// </summary>
        private void ScheduleDpiRebuild()
        {
            if (_dpiRebuildScheduled || IsDisposed || !IsHandleCreated) return;
            _dpiRebuildScheduled = true;
            BeginInvoke(new Action(delegate
            {
                _dpiRebuildScheduled = false;
                if (IsDisposed) return;
                RebuildUi();
            }));
        }

        

        

                private void MainFormShown(object sender, EventArgs e)
            {
                _everShown = true;
                EnsureDpi();
                if (_settings.WindowMaximized && string.IsNullOrEmpty(_demo))
                {
                    base.WindowState = FormWindowState.Maximized;
                }
                HandleDemo();
                ScheduleStartupUpdateCheck();
                ScheduleMarketAutoUpdateCheck();
                _windowSizeReady = string.IsNullOrEmpty(_demo);
            }

        // ---- window size -----------------------------------------------------
        /// <summary>
        /// Room for the board by default; on a small desktop the window shrinks
        /// instead of opening larger than the work area. A size the user left
        /// behind wins over both.
        /// </summary>
                private Size StartupClientSize()
            {
                Rectangle workingArea = Screen.PrimaryScreen.WorkingArea;
                int num = _settings.WindowWidth;
                int num2 = _settings.WindowHeight;
                if (num <= 0 || num2 <= 0)
                {
                    num = Math.Min(Theme.S(1200), (int)Math.Round((double)workingArea.Width * 0.82));
                    num2 = Math.Min(Theme.S(800), (int)Math.Round((double)workingArea.Height * 0.82));
                }
                int val = Math.Max(Theme.S(640), workingArea.Width - Theme.S(24));
                int val2 = Math.Max(Theme.S(480), workingArea.Height - Theme.S(24));
                num = Math.Max(Theme.S(720), Math.Min(num, val));
                num2 = Math.Max(Theme.S(500), Math.Min(num2, val2));
                return new Size(num, num2);
            }

        private void ScheduleWindowSizeSave()
        {
            if (!_windowSizeReady || IsDisposed) return;
            if (_windowSaveTimer == null)
            {
                _windowSaveTimer = new Timer();
                _windowSaveTimer.Interval = 700;
                _windowSaveTimer.Tick += delegate
                {
                    _windowSaveTimer.Stop();
                    CaptureWindowState();
                };
            }
            _windowSaveTimer.Stop();
            _windowSaveTimer.Start();
        }

        /// <summary>Stores the size the user left the window at (not the zoomed one).</summary>
                private void CaptureWindowState()
            {
                if (_windowSizeReady && !base.IsDisposed && base.WindowState != FormWindowState.Minimized)
                {
                    bool flag = base.WindowState == FormWindowState.Maximized;
                    bool flag2 = _settings.WindowMaximized != flag;
                    _settings.WindowMaximized = flag;
                    if (!flag && (_settings.WindowWidth != base.ClientSize.Width || _settings.WindowHeight != base.ClientSize.Height))
                    {
                        _settings.WindowWidth = base.ClientSize.Width;
                        _settings.WindowHeight = base.ClientSize.Height;
                        flag2 = true;
                    }
                    if (flag2)
                    {
                        SaveQuiet();
                    }
                }
            }

        private void HandleDemo()
        {
            if (string.IsNullOrEmpty(_demo)) return;
            // Demo hooks are developer-only and are never reachable from the
            // release command line. The old "import:" demo could silently
            // compile and run a plugin from an argument, so it is not kept.
            if (_demo == "editor") BeginInvoke(new Action(AddMapping));
            else if (_demo == "editortext") BeginInvoke(new Action(delegate { DemoEditor("input.text", "示例文本"); }));
            else if (_demo == "editorpath") BeginInvoke(new Action(delegate { DemoEditor("launch.program", "C:\\Windows\\notepad.exe"); }));
            else if (_demo == "config") BeginInvoke(new Action(OpenConfigFolder));
            else if (_demo == "textfile") BeginInvoke(new Action(delegate
            {
                using (TextFileForm dialog = new TextFileForm(ConfigStore.ConfigPath, true))
                    dialog.ShowDialog(this);
            }));
            else if (_demo == "escape") BeginInvoke(new Action(delegate
            {
                ShowEscapeResult("第一行\\n第二行\\t制表符", "第一行" + Environment.NewLine + "第二行	制表符");
            }));
            else if (_demo == "actionpicker") BeginInvoke(new Action(delegate
            {
                using (ActionPickerForm picker = new ActionPickerForm(null, true))
                    picker.ShowDialog(this);
            }));
            else if (_demo == "min") BeginInvoke(new Action(delegate
            {
                Size = MinimumSize;
            }));
            else if (_demo == "keycaps") BeginInvoke(new Action(delegate
            {
                _filterCaps = true;
                RefreshList();
            }));
            else if (_demo == "keycombo") BeginInvoke(new Action(delegate
            {
                _filterCaps = true;
                _filterAlt = true;
                RefreshList();
            }));
            else if (_demo == "keykey") BeginInvoke(new Action(delegate
            {
                _selectedKey = Keys.E;
                _selectedKeys.Clear();
                _selectedKeys.Add(Keys.E);
                RefreshList();
            }));
            else if (_demo == "keycollapsed") BeginInvoke(new Action(delegate
            {
                _keyboardProgress = 0f;
                _keyboardExpanded = false;
                if (_keyboard != null) { _keyboard.FoldEnergy = 0f; _keyboard.FoldVeil = 0f; _keyboard.FoldInteractive = false; }
                LayoutContent();
            }));
            else if (_demo == "keymid") BeginInvoke(new Action(delegate
            {
                _keyboardProgress = 0.55f;
                if (_keyboard != null) { _keyboard.FoldEnergy = 0f; _keyboard.FoldVeil = CardFoldMotion.KeyboardVeil(0.55f); _keyboard.FoldInteractive = false; }
                LayoutContent();
            }));
            else if (_demo == "mousecollapsed") BeginInvoke(new Action(delegate
            {
                _mouseProgress = 0f;
                _mouseExpanded = false;
                if (_mousePad != null)
                {
                    _mousePad.Openness = 0f;
                    _mousePad.FoldEnergy = 0f;
                    _mousePad.FoldInteractive = false;
                }
                LayoutContent();
            }));
            else if (_demo == "mousemid") BeginInvoke(new Action(delegate
            {
                _mouseProgress = 0.45f;
                _mouseExpanded = true;
                if (_mousePad != null)
                {
                    _mousePad.Openness = 0.45f;
                    _mousePad.FoldEnergy = 0f;
                    _mousePad.FoldInteractive = false;
                }
                LayoutContent();
            }));
            else if (_demo == "mousetoggle") BeginInvoke(new Action(delegate
            {
                ToggleMouse();
            }));
            else if (_demo == "keymenu") BeginInvoke(new Action(ShowMoreMenu));
            else if (_demo == "keytoggle") BeginInvoke(new Action(ToggleKeyboard));
            else if (_demo == "keylarge") BeginInvoke(new Action(delegate
            {
                ClientSize = new Size(Theme.S(1280), Theme.S(820));
            }));
            else if (_demo == "keyfocus") BeginInvoke(new Action(delegate
            {
                Activate();
                Timer focusTimer = new Timer();
                focusTimer.Interval = 500;
                focusTimer.Tick += delegate(object sender, EventArgs args)
                {
                    focusTimer.Stop();
                    focusTimer.Dispose();
                    if (_keyboard != null) _keyboard.Focus();
                };
                focusTimer.Start();
            }));
            else if (_demo == "keysmall") BeginInvoke(new Action(delegate
            {
                Size = MinimumSize;
                _filterCaps = true;
                RefreshList();
            }));
            else if (_demo == "darklive") BeginInvoke(new Action(delegate { ToggleDarkMode(true); }));
            else if (_demo == "plugins") BeginInvoke(new Action(delegate { SwitchPage("plugins"); }));
            else if (_demo.StartsWith("plugin-settings", StringComparison.OrdinalIgnoreCase))
            {
                BeginInvoke(new Action(delegate
                {
                    string pluginId = _demo.IndexOf(':') >= 0
                        ? _demo.Substring(_demo.IndexOf(':') + 1)
                        : "com.capslocklite.crosshair";
                    SwitchPage("plugins");
                    SelectPluginById(pluginId);
                    OpenPluginSettings();
                }));
            }
            else if (_demo == "plugin-editor") BeginInvoke(new Action(delegate
            {
                DemoEditor("plugin.com.capslocklite.screenshot.fullscreen", "");
            }));
            else if (_demo == "dpi150") BeginInvoke(new Action(delegate { DemoDpi(144); }));
            else if (_demo == "settings") BeginInvoke(new Action(delegate { SwitchPage("settings"); }));
            else if (_demo == "settings1")
                BeginInvoke(new Action(delegate { SwitchPage("settings"); _segments.SelectedIndex = 1; }));
            else if (_demo == "settings2")
                BeginInvoke(new Action(delegate { SwitchPage("settings"); _segments.SelectedIndex = 2; }));
            else if (_demo == "about") BeginInvoke(new Action(delegate { SwitchPage("about"); }));
            else if (_demo == "update") BeginInvoke(new Action(delegate { SwitchPage("keys"); DemoUpdateState(); }));
            else if (_demo == "update-settings") BeginInvoke(new Action(delegate
            {
                SwitchPage("settings");
                _segments.SelectedIndex = 1;
                DemoUpdateState();
            }));
            else if (_demo == "update-narrow") BeginInvoke(new Action(delegate
            {
                ClientSize = new Size(Theme.S(960), Theme.S(680));
                SwitchPage("keys");
                DemoUpdateState();
            }));
            else if (_demo == "update-check")
            {
                // Developer-only: runs the real manual check from the About page.
                _autoUpdateCheckAttempted = true;
                BeginInvoke(new Action(delegate
                {
                    SwitchPage("about");
                    StartUpdateCheck(true);
                }));
            }
            else if (_demo == "about-update")
                BeginInvoke(new Action(delegate { SwitchPage("about"); DemoUpdateState(); }));
            else if (_demo == "about-narrow")
            {
                BeginInvoke(new Action(delegate
                {
                    ClientSize = new Size(Theme.S(960), Theme.S(680));
                    SwitchPage("about");
                    DemoUpdateState();
                }));
            }
            else if (_demo == "about-dark")
            {
                // Developer-only screenshot hook: apply a dark palette in memory
                // without saving it to the user's configuration.
                BeginInvoke(new Action(delegate
                {
                    // In-memory only: never SaveQuiet(), so the real config keeps its theme.
                    _settings.ThemeId = ThemeIds.Graphite;
                    _settings.DarkMode = true;
                    RebuildUi();
                    SwitchPage("about");
                    DemoUpdateState();
                }));
            }
            else if (_demo == "about-dpi150")
            {
                BeginInvoke(new Action(delegate
                {
                    DemoDpi(144);
                    SwitchPage("about");
                    DemoUpdateState();
                }));
            }
        }

        /// <summary>
        /// Screenshot/diagnostic hook: rebuild the UI at another scale without
        /// touching display settings. Exercises exactly the path a real
        /// WM_DPICHANGED takes, including the measured re-layout.
        /// </summary>
        private void DemoDpi(int dpi)
        {
            _uiDpi = dpi;
            Theme.SetDpi(dpi);
            ClientSize = StartupClientSize();
            MinimumSize = new Size(Theme.S(960), Theme.S(680));
            RebuildUi();
            ShowStatus("已按 " + dpi + " DPI 重建界面", MInfoSeverity.Info);
        }

        private void DemoEditor(string action, string param)
        {
            KeyMapping draft = new KeyMapping();
            draft.Caps = true;
            draft.KeyCode = Keys.K;
            draft.Action = action;
            draft.Param = param;
            using (MappingEditorForm dialog = new MappingEditorForm(draft, true))
                dialog.ShowDialog(this);
        }

        private void MainFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_exiting && e.CloseReason != CloseReason.WindowsShutDown
                && e.CloseReason != CloseReason.TaskManagerClosing)
            {
                e.Cancel = true;
                HideToTray();
            }
        }

        private void HideToTray()
        {
            // A hidden window leaves the taskbar on its own. Toggling
            // ShowInTaskbar here would recreate the window handle, and a
            // maximized window is mapped again by that recreation: it reappears
            // with a broken layout and the next close cannot get rid of it.
            Hide();
            ShowTrayBalloon();
        }

        /// <summary>One-time hint that the app keeps running in the tray.</summary>
        private void ShowTrayBalloon()
        {
            if (_balloonShown) return;
            _balloonShown = true;
            try
            {
                _tray.BalloonTipTitle = "CapsLock Lite 正在后台运行";
                _tray.BalloonTipText = "按住 Caps Lock 再按 E / D / S / F 即可移动光标。";
                _tray.BalloonTipIcon = ToolTipIcon.Info;
                _tray.ShowBalloonTip(3000);
            }
            catch { }
        }

        /// <summary>Brings the window back from the tray; also a built-in action.</summary>
        public void ShowMainWindow()
        {
            // A window coming back from the tray must look exactly like it was
            // left, including maximized, before it becomes visible.
            if (!_everShown && _settings.WindowMaximized && WindowState == FormWindowState.Normal)
                WindowState = FormWindowState.Maximized;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized)
            {
                // Restore through the native title-bar path so the original
                // normal bounds are not inflated by WinForms frame bookkeeping.
                Native.ShowWindow(Handle, _settings.WindowMaximized ? Native.SW_MAXIMIZE : Native.SW_RESTORE);
            }
            Activate();
            BringToFront();
        }

        /// <summary>Releases every held key on the input thread.</summary>
        private void ReleaseAllHolds()
        {
            PointerPin.Release();
            ModifierGuard.ReleaseAll("退出程序");
            ActionExecutor executor = _executor;
            if (executor == null) return;
            RunOnInputAndWait(delegate { executor.EndKeyHold(null); });
        }

        private void ExitApplication()
        {
            _exiting = true;
            DrainStartupOperationsOnExit(120000);
            StopRunningMacros();
            ReleaseAllHolds();
            if (_tray != null) _tray.Visible = false;
            Close();
        }

        /// <summary>
        /// Closing a plugin's assembly is impossible in .NET, so a removed
        /// plugin can only be fully gone after the process restarts. Spawn the
        /// replacement first (it waits for this pid) and then close normally so
        /// Dispose still tears the engine and plugins down.
        /// </summary>
        internal void StartPluginRestart()
        {
            _exiting = true;
            DrainStartupOperationsOnExit(120000);
            StopRunningMacros();
            ReleaseAllHolds();
            if (_tray != null) _tray.Visible = false;
            ShowStatus("插件已卸载，正在重启 CapsLock Lite…", MInfoSeverity.Info);
            Program.RestartApplication();
            Close();
        }

        private void CreateTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Renderer = new MMenuRenderer();
            _trayMenu.ShowImageMargin = false;
            _trayMenu.Font = Theme.Body;
            _trayMenu.BackColor = Theme.Surface;
            _trayMenu.ForeColor = Theme.TextPrimary;

            ToolStripMenuItem open = new ToolStripMenuItem("打开设置");
            open.Font = Theme.BodyStrong;
            open.Click += delegate { ShowMainWindow(); };
            _trayMenu.Items.Add(open);
            _trayMenu.Items.Add(new ToolStripSeparator());

            _trayToggleItem = new ToolStripMenuItem("暂停快捷键");
            _trayToggleItem.Click += delegate { SetEnabled(!_settings.Enabled); };
            _trayMenu.Items.Add(_trayToggleItem);

            ToolStripMenuItem reload = new ToolStripMenuItem("重新加载配置");
            reload.Click += delegate { ReloadFromDisk(); };
            _trayMenu.Items.Add(reload);
            _trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate { ExitApplication(); };
            _trayMenu.Items.Add(exit);

            _tray = new NotifyIcon();
            _tray.Icon = _appIcon;
            _tray.Text = "CapsLock Lite";
            _tray.Visible = true;
            _tray.ContextMenuStrip = _trayMenu;
            _tray.DoubleClick += delegate { ShowMainWindow(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED for fades and drag repaint
                return cp;
            }
        }

                protected override void WndProc(ref Message m)
            {
                if (Native.WM_ACTIVATE_INSTANCE != 0 && m.Msg == Native.WM_ACTIVATE_INSTANCE)
                {
                    if (!_exiting)
                    {
                        ShowMainWindow();
                    }
                    return;
                }
                if (m.Msg == 786 && _engine != null)
                {
                    int id = m.WParam.ToInt32();
                    if (_engine.HandleHotkeyMessage(id))
                    {
                        return;
                    }
                }
                if (m.Msg == 736 && !_exiting)
                {
                    base.WndProc(ref m);
                    OnDpiChanged(m.WParam, m.LParam);
                }
                else
                {
                    base.WndProc(ref m);
                }
            }

                protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    DisposeUpdateResources();
                    DisposePluginMarketResources();
                    if (_navIndicatorAnim != null)
                    {
                        _navIndicatorAnim.Cancel();
                        _navIndicatorAnim = null;
                    }
                    _navPillCache.Dispose();
                    DisposeKeyboardAnimation();
                    DisposeMouseAnimation();
                    if (_windowSaveTimer != null)
                    {
                        _windowSaveTimer.Dispose();
                        _windowSaveTimer = null;
                    }
                    if (_infoTimer != null)
                    {
                        _infoTimer.Dispose();
                        _infoTimer = null;
                    }
                    if (_tray != null)
                    {
                        _tray.Visible = false;
                        _tray.Dispose();
                        _tray = null;
                    }
                    PointerPin.Release();
                    ConfigStore.FlushLog(1500);
                    DispatcherThread inputThread = _inputThread;
                    _inputThread = null;
                    if (inputThread != null)
                    {
                        MacroRunner runner = _macroRunner;
                        ActionExecutor executor = _executor;
                        _macroRunner = null;
                        _executor = null;
                        inputThread.Send(delegate
                        {
                            if (runner != null)
                            {
                                runner.Dispose();
                            }
                            if (executor != null)
                            {
                                executor.Dispose();
                            }
                        });
                        inputThread.Dispose();
                    }
                    else
                    {
                        if (_macroRunner != null)
                        {
                            _macroRunner.Dispose();
                            _macroRunner = null;
                        }
                        if (_executor != null)
                        {
                            _executor.Dispose();
                            _executor = null;
                        }
                    }
                    if (_engine != null)
                    {
                        _engine.Dispose();
                        _engine = null;
                    }
                    // Flush debounced settings text while plugin instances are still alive.
                    if (_pluginMarketOpen)
                    {
                        try { ClosePluginMarket(); }
                        catch (Exception ex) { ConfigStore.Log("退出时关闭插件市场失败：" + ex.Message); }
                    }
                    if (_pluginSettingsOpen)
                    {
                        try { ClosePluginSettings(); }
                        catch (Exception ex) { ConfigStore.Log("退出时关闭插件设置失败：" + ex.Message); }
                    }
                    PluginRuntime.Shutdown();
                }
                base.Dispose(disposing);
            }
    }

    /// <summary>Loads the original application logo from the embedded resources.</summary>
    internal sealed class MLogo : Control
    {
        // Padding around the keycap gives the soft cast shadow room to spread.
        internal const int ShadowPadXLogical = 3;
        internal const int ShadowPadTopLogical = 1;
        internal const int ShadowPadBottomLogical = 8;

        private readonly Image _light;
        private readonly Image _dark;
        private Image _lightDim;
        private Image _darkDim;
        private bool _dimmed;

        /// <summary>True while the service is paused; the mark is painted greyscale.</summary>
        public bool Dimmed
        {
            get { return _dimmed; }
            set
            {
                if (_dimmed == value) return;
                _dimmed = value;
                Invalidate();
            }
        }

        public MLogo()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.S(38), Theme.S(38));
            _light = Load("CapsLockLite.logo.png");
            _dark = Load("CapsLockLite.logo-dark.png");
        }

        private static Image Load(string name)
        {
            try
            {
                using (Stream stream = typeof(MLogo).Assembly.GetManifestResourceStream(name))
                {
                    if (stream == null) return null;
                    using (Image image = Image.FromStream(stream))
                        return new Bitmap(image);
                }
            }
            catch { return null; }
        }

        private bool _hover;
        private bool _pressed;

        /// <summary>
        /// Places the control so the visible keycap occupies exactly (x, y, tileSize);
        /// the extra room around it is reserved for the soft cast shadow.
        /// </summary>
        public static void FitTile(Control logo, int x, int y, int tileSize)
        {
            if (logo == null) return;
            logo.SetBounds(x - Theme.S(ShadowPadXLogical), y - Theme.S(ShadowPadTopLogical),
                tileSize + Theme.S(ShadowPadXLogical) * 2,
                tileSize + Theme.S(ShadowPadTopLogical) + Theme.S(ShadowPadBottomLogical));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            float padX = Theme.SF(ShadowPadXLogical);
            float padTop = Theme.SF(ShadowPadTopLogical);
            float padBottom = Theme.SF(ShadowPadBottomLogical);
            // Pressing pushes the cap down and drops the cast shadow.
            float lift = _pressed ? Theme.SF(2f) : 0f;
            RectangleF resting = new RectangleF(padX, padTop,
                Math.Max(1f, Width - padX * 2f), Math.Max(1f, Height - padTop - padBottom));
            RectangleF tile = new RectangleF(resting.X, resting.Y + lift, resting.Width, resting.Height);
            // Radius scales with the keycap so it keeps the soft silhouette at every
            // rail width (about 9 logical px at 44 px).
            float radius = Math.Max(Theme.SF(9f), tile.Width * 0.205f);
            bool dark = Theme.IsDark;

            // A soft gradient shadow under the cap: this is what makes the mark read
            // as a physical key instead of a flat icon, without a hard second edge.
            if (!_pressed) DrawKeyShadow(g, resting, dark);

            Image image = Theme.IsDark && _dark != null ? _dark : _light;
            GraphicsState state = g.Save();
            using (GraphicsPath path = Theme.Rounded(tile, radius))
            {
                g.SetClip(path);
                if (image != null)
                {
                    if (_dimmed) image = DimImage(image, dark);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image, tile);
                }
                else
                {
                    using (SolidBrush fill = new SolidBrush(_dimmed ? Theme.TextTertiary : Theme.TextPrimary))
                        g.FillRectangle(fill, tile);
                }

                // Top gloss plus a whisper of hover light give the cap curvature.
                float glossHeight = tile.Height * 0.55f;
                using (LinearGradientBrush gloss = new LinearGradientBrush(
                    new PointF(tile.X, tile.Y), new PointF(tile.X, tile.Bottom),
                    Color.FromArgb(_pressed ? 22 : 62, Color.White), Color.FromArgb(0, Color.White)))
                {
                    ColorBlend blends = new ColorBlend(3);
                    blends.Colors = new Color[]
                    {
                        Color.FromArgb(_pressed ? 22 : 62, Color.White),
                        Color.FromArgb(0, Color.White),
                        Color.FromArgb(0, Color.White)
                    };
                    blends.Positions = new float[] { 0f, glossHeight / tile.Height, 1f };
                    gloss.InterpolationColors = blends;
                    g.FillRectangle(gloss, tile);
                }
                if (_hover && !_pressed)
                {
                    using (SolidBrush hover = new SolidBrush(Color.FromArgb(16, Color.White)))
                        g.FillRectangle(hover, tile);
                }
                if (_pressed)
                {
                    using (SolidBrush sunk = new SolidBrush(Color.FromArgb(34, Color.Black)))
                        g.FillRectangle(sunk, tile);
                }
            }
            g.Restore(state);

            // Rim light on the top edge sells the bevel in both themes.
            Theme.StrokeRound(g, new RectangleF(tile.X + Theme.SF(0.5f), tile.Y + Theme.SF(0.5f),
                tile.Width - Theme.SF(1f), tile.Height - Theme.SF(1f)), radius,
                Color.FromArgb(dark ? 60 : 34, Color.White), 1f);

            if (image == null)
            {
                using (Font f = new Font("Segoe UI", 13f, FontStyle.Bold, GraphicsUnit.Point))
                    TextRenderer.DrawText(g, "C+", f, Rectangle.Round(tile), Theme.Background,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        /// <summary>
        /// Soft contact shadow painted into the padding under the keycap. A wide
        /// ambient pool and a tighter contact pool both fade to nothing by the canvas
        /// edge, so the shade spreads out instead of ending in a hard line.
        /// </summary>
        private static void DrawKeyShadow(Graphics g, RectangleF tile, bool dark)
        {
            float cx = tile.X + tile.Width / 2f + Theme.SF(0.8f);
            float bottom = tile.Bottom;
            int ambientAlpha = dark ? 54 : 30;
            int contactAlpha = dark ? 48 : 34;
            DrawSoftShadow(g, new RectangleF(cx - tile.Width * 0.54f, bottom - Theme.SF(4f),
                tile.Width * 1.08f, Theme.SF(12f)), ambientAlpha, 0.40f);
            DrawSoftShadow(g, new RectangleF(cx - tile.Width * 0.42f, bottom - Theme.SF(2.5f),
                tile.Width * 0.84f, Theme.SF(7f)), contactAlpha, 0.38f);
        }

        private static void DrawSoftShadow(Graphics g, RectangleF bounds, int alpha, float centerY)
        {
            if (alpha <= 0 || bounds.Width <= 0f || bounds.Height <= 0f) return;
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(bounds);
                using (PathGradientBrush brush = new PathGradientBrush(path))
                {
                    brush.CenterPoint = new PointF(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height * centerY);
                    brush.CenterColor = Color.FromArgb(alpha, Color.Black);
                    brush.SurroundColors = new Color[] { Color.FromArgb(0, Color.Black) };
                    g.FillPath(brush, path);
                }
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed) { _pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        /// <summary>Greyscale copy of the mark, cached per theme and size.</summary>
        private Image DimImage(Image source, bool dark)
        {
            Image cached = dark ? _darkDim : _lightDim;
            if (cached != null && cached.Width == source.Width && cached.Height == source.Height)
                return cached;

            Bitmap result = new Bitmap(source.Width, source.Height);
            using (Graphics g = Graphics.FromImage(result))
            using (ImageAttributes attributes = new ImageAttributes())
            {
                // Luminance matrix plus a little transparency: the mark keeps its
                // silhouette in both themes but stops competing with live content.
                ColorMatrix matrix = new ColorMatrix(new float[][]
                {
                    new float[] { 0.299f, 0.299f, 0.299f, 0f, 0f },
                    new float[] { 0.587f, 0.587f, 0.587f, 0f, 0f },
                    new float[] { 0.114f, 0.114f, 0.114f, 0f, 0f },
                    new float[] { 0f, 0f, 0f, 0.55f, 0f },
                    new float[] { 0f, 0f, 0f, 0f, 1f }
                });
                attributes.SetColorMatrix(matrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height),
                    0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
            }

            if (dark) _darkDim = result; else _lightDim = result;
            return result;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // The logo bitmaps are per instance and every theme/DPI change
                // rebuilds the control tree, so they have to be released here.
                if (_light != null) _light.Dispose();
                if (_dark != null) _dark.Dispose();
                if (_lightDim != null) _lightDim.Dispose();
                if (_darkDim != null) _darkDim.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
