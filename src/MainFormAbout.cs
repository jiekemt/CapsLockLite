using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Public project pages linked from the About page.</summary>
    internal static class AboutLinks
    {
        public const string GitHubRepo = "https://github.com/jiekemt/CapsLockLite";
        public const string GiteeRepo = "https://gitee.com/jiekemt/CapsLockLite";
        public const string BilibiliSpace = "https://space.bilibili.com/452346563";
    }

    internal sealed partial class MainForm
    {
        private const string AboutIntroText =
            "把 Caps Lock 当作组合键前缀：双击切换大小写，按住构成组合键调用任意动作。支持图形化交互、插件与自定义宏。";
        private const int AboutShortcutRows = 10;

        private sealed class AboutShortcutItem
        {
            public Label Key;
            public Label Desc;
            public int Column;
            public int Row;
        }

        // about page --------------------------------------------------------
        private MScrollPanel _aboutScroll;
        private Panel _aboutCanvas;
        private MCard _aboutHeroCard;
        private MLogo _aboutHeroLogo;
        private Label _aboutHeroName;
        private Label _aboutHeroVersion;
        private Label _aboutHeroIntro;
        private Panel _aboutHeroDivider;
        private MCard _aboutUpdateCard;
        private Label _aboutUpdateTitle;
        private MUpdateStatusPill _aboutUpdatePill;
        private Label _aboutFreqTitle, _aboutFreqDesc, _aboutCheckTitle, _aboutCheckDesc;
        private Panel _aboutUpdateDivider1, _aboutUpdateDivider2, _aboutUpdateDivider3;
        private MWellPanel _aboutNoticeWell;
        private Label _aboutNoticeDot, _aboutNoticeInfo, _aboutNoticeTitle, _aboutNoticeDetail;
        private MButton _aboutUpdateInstallButton;
        private MCard _aboutSupportCard;
        private Label _aboutSupportTitle, _aboutSupportDesc;
        private MLinkRow _aboutLinkGithub, _aboutLinkGitee, _aboutLinkBilibili;
        private MCard _aboutShortcutsCard;
        private Label _aboutShortcutsTitle;
        private readonly List<AboutShortcutItem> _aboutShortcuts = new List<AboutShortcutItem>();
        private MCard _aboutCompatCard;
        private Label _aboutCompatTitle, _aboutCompatBullets, _aboutCompatDisclaimer;
        private Panel _aboutCompatDivider;
        private ToolTip _aboutToolTip;

        private static Label AboutLine(string text, Font font, Color color)
        {
            return Theme.MakeLine(text, font, color, 0, 0, Theme.S(320));
        }

        private static Label AboutBlock(string text, Font font, Color color)
        {
            return Theme.MakeBlock(text, font, color, 0, 0, Theme.S(400));
        }

        private static int AboutTitleHeight(Font font)
        {
            return Theme.LineHeight(font) + 2;
        }

        private Panel BuildAboutPage()
        {
            Panel page = new Panel();
            page.BackColor = Theme.Background;

            _aboutScroll = new MScrollPanel();
            page.Controls.Add(_aboutScroll);
            _aboutCanvas = new Panel();
            _aboutCanvas.BackColor = Theme.Background;

            // ---- hero card ------------------------------------------------
            _aboutHeroCard = NewCard();
            _aboutCanvas.Controls.Add(_aboutHeroCard);
            _aboutHeroLogo = new MLogo();
            _aboutHeroCard.Controls.Add(_aboutHeroLogo);
            _aboutHeroName = AboutLine("CapsLock Lite", Theme.Title, Theme.TextPrimary);
            _aboutHeroCard.Controls.Add(_aboutHeroName);
            _aboutHeroVersion = AboutLine(AppInfo.AboutVersion + " · 受 Capslock+ 启发的独立实现", Theme.Caption, Theme.TextTertiary);
            _aboutHeroCard.Controls.Add(_aboutHeroVersion);
            _aboutHeroIntro = AboutBlock(AboutIntroText, Theme.Body, Theme.TextSecondary);
            _aboutHeroCard.Controls.Add(_aboutHeroIntro);
            _aboutHeroDivider = new Panel();
            _aboutHeroDivider.BackColor = Theme.Stroke;
            _aboutHeroCard.Controls.Add(_aboutHeroDivider);

            // ---- update card ----------------------------------------------
            _aboutUpdateCard = NewCard();
            _aboutCanvas.Controls.Add(_aboutUpdateCard);
            _aboutUpdateTitle = AboutLine("软件更新", Theme.Subtitle, Theme.TextPrimary);
            _aboutUpdateCard.Controls.Add(_aboutUpdateTitle);
            _aboutUpdatePill = new MUpdateStatusPill();
            _aboutUpdateCard.Controls.Add(_aboutUpdatePill);

            _aboutUpdateDivider1 = MakeAboutDivider();
            _aboutUpdateDivider2 = MakeAboutDivider();
            _aboutUpdateDivider3 = MakeAboutDivider();
            _aboutUpdateCard.Controls.Add(_aboutUpdateDivider1);
            _aboutUpdateCard.Controls.Add(_aboutUpdateDivider2);
            _aboutUpdateCard.Controls.Add(_aboutUpdateDivider3);

            _aboutFreqTitle = AboutLine("检查更新频率", Theme.BodyStrong, Theme.TextPrimary);
            _aboutFreqDesc = AboutLine("后台自动检查新版本的频率；「从不」只关闭自动检查。", Theme.Caption, Theme.TextTertiary);
            _aboutUpdateCard.Controls.Add(_aboutFreqTitle);
            _aboutUpdateCard.Controls.Add(_aboutFreqDesc);

            _updateFrequencyCombo = new MComboBox();
            _updateFrequencyCombo.Items.Add("每次启动");
            _updateFrequencyCombo.Items.Add("每 7 天");
            _updateFrequencyCombo.Items.Add("从不");
            int comboWidth = Theme.S(128);
            for (int i = 0; i < _updateFrequencyCombo.Items.Count; i++)
            {
                int needed = Theme.Measure(_updateFrequencyCombo.Items[i], Theme.Body).Width + Theme.S(44);
                if (needed > comboWidth) comboWidth = needed;
            }
            _updateFrequencyCombo.Size = new Size(comboWidth, _updateFrequencyCombo.Height);
            _updateFrequencyCombo.SelectedIndex = UpdateFrequencyIndex(_settings.UpdateFrequency);
            _updateFrequencyCombo.SelectedIndexChanged += delegate
            {
                if (_syncing) return;
                _settings.UpdateFrequency = UpdateFrequencyFromIndex(_updateFrequencyCombo.SelectedIndex);
                SaveQuiet();
                OnUpdateFrequencyChanged();
            };
            _aboutUpdateCard.Controls.Add(_updateFrequencyCombo);

            _aboutCheckTitle = AboutLine("检查更新", Theme.BodyStrong, Theme.TextPrimary);
            _aboutCheckDesc = AboutLine("立即向 Gitee 和 GitHub 查询新版本，结果显示在通知栏。", Theme.Caption, Theme.TextTertiary);
            _aboutUpdateCard.Controls.Add(_aboutCheckTitle);
            _aboutUpdateCard.Controls.Add(_aboutCheckDesc);
            _updateCheckButton = new MButton();
            _updateCheckButton.Kind = MButtonKind.Secondary;
            _updateCheckButton.Size = new Size(Theme.S(112), Theme.S(34));
            _updateCheckButton.Click += delegate { StartUpdateCheck(true); };
            _aboutUpdateCard.Controls.Add(_updateCheckButton);

            _aboutNoticeWell = new MWellPanel();
            _aboutUpdateCard.Controls.Add(_aboutNoticeWell);
            _aboutNoticeDot = AboutLine("●", Theme.Caption, Theme.Success);
            _aboutNoticeDot.TextAlign = ContentAlignment.MiddleCenter;
            _aboutNoticeDot.AccessibleName = "有新版本";
            _aboutNoticeWell.Controls.Add(_aboutNoticeDot);
            _aboutNoticeInfo = new Label();
            _aboutNoticeInfo.Text = "\uE946";
            _aboutNoticeInfo.Font = new Font("Segoe MDL2 Assets", 16f, FontStyle.Regular, GraphicsUnit.Point);
            _aboutNoticeInfo.ForeColor = Theme.Accent;
            _aboutNoticeInfo.BackColor = Color.Transparent;
            _aboutNoticeInfo.AutoSize = false;
            _aboutNoticeInfo.TextAlign = ContentAlignment.MiddleCenter;
            _aboutNoticeInfo.UseMnemonic = false;
            _aboutNoticeWell.Controls.Add(_aboutNoticeInfo);
            _aboutNoticeTitle = AboutLine("", Theme.BodyStrong, Theme.TextPrimary);
            _aboutNoticeDetail = AboutBlock("", Theme.Caption, Theme.TextTertiary);
            _aboutNoticeWell.Controls.Add(_aboutNoticeTitle);
            _aboutNoticeWell.Controls.Add(_aboutNoticeDetail);
            _aboutUpdateInstallButton = new MButton();
            _aboutUpdateInstallButton.Kind = MButtonKind.Primary;
            _aboutUpdateInstallButton.Size = new Size(Theme.S(150), Theme.S(36));
            _aboutUpdateInstallButton.Click += delegate { BeginUpdateInstall(); };
            _aboutNoticeWell.Controls.Add(_aboutUpdateInstallButton);

            // ---- support card ---------------------------------------------
            _aboutSupportCard = NewCard();
            _aboutCanvas.Controls.Add(_aboutSupportCard);
            _aboutSupportTitle = AboutLine("支持作者", Theme.Subtitle, Theme.TextPrimary);
            _aboutSupportCard.Controls.Add(_aboutSupportTitle);
            _aboutSupportDesc = AboutBlock(
                "如果 CapsLock Lite 对你有帮助，欢迎到 GitHub 或 Gitee 点个 Star，也可以在哔哩哔哩关注我。",
                Theme.Caption, Theme.TextSecondary);
            _aboutSupportCard.Controls.Add(_aboutSupportDesc);
            _aboutToolTip = new ToolTip();
            _aboutToolTip.SetToolTip(_aboutUpdateInstallButton, "下载并校验 SHA-256 后自动重启；配置与已导入插件不受影响。");
            _aboutLinkGithub = AddAboutLinkRow(_aboutSupportCard, BrandMark.GitHub, "GitHub",
                "jiekemt/CapsLockLite · 源码与问题反馈", AboutLinks.GitHubRepo);
            _aboutLinkGitee = AddAboutLinkRow(_aboutSupportCard, BrandMark.Gitee, "Gitee",
                "jiekemt/CapsLockLite · 国内镜像与发布", AboutLinks.GiteeRepo);
            _aboutLinkBilibili = AddAboutLinkRow(_aboutSupportCard, BrandMark.Bilibili, "哔哩哔哩",
                "space.bilibili.com/452346563 · 作者空间", AboutLinks.BilibiliSpace);

            // ---- shortcuts card -------------------------------------------
            _aboutShortcutsCard = NewCard();
            _aboutCanvas.Controls.Add(_aboutShortcutsCard);
            _aboutShortcutsTitle = AboutLine("快捷操作", Theme.Subtitle, Theme.TextPrimary);
            _aboutShortcutsCard.Controls.Add(_aboutShortcutsTitle);
            string[,] shortcuts = new string[,]
            {
                { "Ctrl + N", "新增快捷键", "左键双击", "编辑选中项" },
                { "Enter", "编辑选中", "Ctrl + E", "编辑选中" },
                { "Ctrl + Z", "撤销", "Ctrl + Y", "重做（Ctrl+Shift+Z）" },
                { "Ctrl + C", "复制选中", "Ctrl + X", "剪切选中" },
                { "Ctrl + V", "粘贴", "Del", "删除选中" },
                { "Space", "启用 / 停用", "Alt + 点击", "收藏 / 取消收藏" },
                { "Ctrl + D", "复制宏副本", "Ctrl + R", "运行选中宏" },
                { "Ctrl/Shift", "点选 / 连选", "Ctrl + A", "全选" },
                { "按住拖动", "调整顺序", "拖动多选", "整块移动" },
                { "Ctrl + W", "关闭页面", "F5", "重新加载配置" }
            };
            _aboutShortcuts.Clear();
            for (int row = 0; row < AboutShortcutRows; row++)
            {
                for (int col = 0; col < 2; col++)
                {
                    AboutShortcutItem item = new AboutShortcutItem();
                    item.Column = col;
                    item.Row = row;
                    item.Key = AboutLine(shortcuts[row, col * 2], Theme.BodyStrong, Theme.Accent);
                    item.Desc = AboutLine(shortcuts[row, col * 2 + 1], Theme.Body, Theme.TextSecondary);
                    _aboutShortcutsCard.Controls.Add(item.Key);
                    _aboutShortcutsCard.Controls.Add(item.Desc);
                    _aboutShortcuts.Add(item);
                }
            }

            // ---- compatibility card ---------------------------------------
            _aboutCompatCard = NewCard();
            _aboutCanvas.Controls.Add(_aboutCompatCard);
            _aboutCompatTitle = AboutLine("兼容性提示", Theme.Subtitle, Theme.TextPrimary);
            _aboutCompatCard.Controls.Add(_aboutCompatTitle);
            _aboutCompatBullets = AboutBlock(
                "• 以管理员身份运行的程序可能无法接收模拟按键。\r\n" +
                "• 低层键盘钩子可能被杀毒软件误报，请加入白名单。\r\n" +
                "• 若同时运行原版 Capslock+，请先退出其中一个。",
                Theme.Caption, Theme.TextSecondary);
            _aboutCompatCard.Controls.Add(_aboutCompatBullets);
            _aboutCompatDivider = MakeAboutDivider();
            _aboutCompatCard.Controls.Add(_aboutCompatDivider);
            _aboutCompatDisclaimer = AboutBlock(
                "本程序为独立实现，与 Capslock+ 作者无关联；代码与图标均为 DeepSeek 原创。",
                Theme.Caption, Theme.TextTertiary);
            _aboutCompatCard.Controls.Add(_aboutCompatDisclaimer);

            _aboutScroll.SetView(_aboutCanvas);
            RefreshUpdateUi();
            return page;
        }

        private Panel MakeAboutDivider()
        {
            Panel line = new Panel();
            line.BackColor = Theme.Stroke;
            line.Height = Theme.S(1);
            return line;
        }

        /// <summary>
        /// Re-applies the colours that are stored directly on the About page's plain
        /// Panels and on its hand-built MDL2 glyph label. Cards, the scroll panel and
        /// token labels refresh themselves, but these controls bypassed that path; a
        /// theme switch used to leave the canvas gaps and dividers in the old palette
        /// until the window was rebuilt by a restart.
        /// </summary>
        private void RefreshAboutTheme()
        {
            if (_aboutCanvas != null) _aboutCanvas.BackColor = Theme.Background;
            if (_aboutHeroDivider != null) _aboutHeroDivider.BackColor = Theme.Stroke;
            if (_aboutUpdateDivider1 != null) _aboutUpdateDivider1.BackColor = Theme.Stroke;
            if (_aboutUpdateDivider2 != null) _aboutUpdateDivider2.BackColor = Theme.Stroke;
            if (_aboutUpdateDivider3 != null) _aboutUpdateDivider3.BackColor = Theme.Stroke;
            if (_aboutCompatDivider != null) _aboutCompatDivider.BackColor = Theme.Stroke;
            if (_aboutNoticeInfo != null) _aboutNoticeInfo.ForeColor = Theme.Accent;
            if (_aboutScroll != null) _aboutScroll.BackColor = Theme.Background;
        }

        private MLinkRow AddAboutLinkRow(MCard card, BrandMark mark, string title, string subtitle, string url)
        {
            MLinkRow row = new MLinkRow();
            row.Configure(mark, title, subtitle, url);
            row.Click += delegate { OpenExternalLink(url); };
            card.Controls.Add(row);
            if (_aboutToolTip != null) _aboutToolTip.SetToolTip(row, url);
            return row;
        }

        private void OpenExternalLink(string url)
        {
            Uri uri;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri)
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                ShowStatus("无法打开链接：地址无效", MInfoSeverity.Error);
                return;
            }
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = uri.AbsoluteUri;
                info.UseShellExecute = true;
                Process.Start(info);
            }
            catch (Exception ex)
            {
                ShowStatus("无法打开链接：" + ex.Message, MInfoSeverity.Error);
            }
        }

        // ---- about layout --------------------------------------------------

        private void LayoutAboutPage()
        {
            if (_pageAbout == null || _aboutScroll == null || _aboutCanvas == null) return;
            int viewportW = _pageAbout.ClientSize.Width;
            int viewportH = _pageAbout.ClientSize.Height;
            if (viewportW <= 0 || viewportH <= 0) return;
            _aboutScroll.SetBounds(0, 0, viewportW, viewportH);
            int gutter = Theme.S(MScrollPanel.GutterLogical);
            int width = viewportW;
            int total = 0;
            for (int pass = 0; pass < 3; pass++)
            {
                total = LayoutAboutContent(width);
                int next = Math.Max(Theme.S(320), viewportW - (total > viewportH ? gutter : 0));
                if (next == width) break;
                width = next;
            }
            total = LayoutAboutContent(width);
            if (_aboutCanvas.Width != width || _aboutCanvas.Height != total)
                _aboutCanvas.Size = new Size(Math.Max(1, width), Math.Max(1, total));
        }

        private int LayoutAboutContent(int width)
        {
            int gap = Theme.S(20);
            int rightW = Theme.S(560);
            int leftW = width - gap - rightW;
            bool twoCol = leftW >= Theme.S(620);
            int y = 0;
            if (twoCol)
            {
                y = LayoutAboutHero(0, y, width) + gap;
                int updateH = MeasureAboutUpdateCard(leftW);
                int supportH = MeasureAboutSupportCard(rightW);
                int row2 = Math.Max(updateH, supportH);
                LayoutAboutUpdateCard(0, y, leftW, row2);
                LayoutAboutSupportCard(leftW + gap, y, rightW, row2);
                y += row2 + gap;
                int shortcutsH = MeasureAboutShortcutsCard();
                int compatH = MeasureAboutCompatCard(rightW);
                int row3 = Math.Max(shortcutsH, compatH);
                LayoutAboutShortcutsCard(0, y, leftW, row3);
                LayoutAboutCompatCard(leftW + gap, y, rightW, row3);
                y += row3;
            }
            else
            {
                y = LayoutAboutHero(0, y, width) + gap;
                int updateH = MeasureAboutUpdateCard(width);
                LayoutAboutUpdateCard(0, y, width, updateH);
                y += updateH + gap;
                int supportH = MeasureAboutSupportCard(width);
                LayoutAboutSupportCard(0, y, width, supportH);
                y += supportH + gap;
                int shortcutsH = MeasureAboutShortcutsCard();
                LayoutAboutShortcutsCard(0, y, width, shortcutsH);
                y += shortcutsH + gap;
                int compatH = MeasureAboutCompatCard(width);
                LayoutAboutCompatCard(0, y, width, compatH);
                y += compatH;
            }
            return y + Theme.S(24);
        }

        private int LayoutAboutHero(int x, int y, int width)
        {
            int padX = Theme.S(24), padY = Theme.S(28);
            int logoSize = Theme.S(56);
            int nameH = _aboutHeroName.Height;
            int verH = _aboutHeroVersion.Height;
            int gap = Theme.S(4);
            int identityH = Math.Max(logoSize, nameH + gap + verH);
            int nameW = Theme.Measure(_aboutHeroName.Text, Theme.Title).Width;
            int verW = Theme.Measure(_aboutHeroVersion.Text, Theme.Caption).Width;
            int identityW = logoSize + Theme.S(16) + Math.Max(nameW, verW);
            int innerW = Math.Max(Theme.S(80), width - padX * 2);
            int introGap = Theme.S(28);
            int introW = innerW - identityW - introGap * 2;
            bool sideBySide = introW >= Theme.S(360);
            int textWForMeasure = sideBySide ? introW : innerW;
            int introH = Theme.BlockHeight(_aboutHeroIntro.Text, Theme.Body, textWForMeasure);
            int contentH = sideBySide ? Math.Max(identityH, introH) : identityH + Theme.S(18) + introH;
            int cardH = contentH + padY * 2;
            _aboutHeroCard.SetBounds(x, y, width, cardH);
            int logoX = padX;
            int textX = padX + logoSize + Theme.S(16);
            int blockH = nameH + gap + verH;
            if (sideBySide)
            {
                int centerY = padY + contentH / 2;
                MLogo.FitTile(_aboutHeroLogo, logoX, centerY - logoSize / 2, logoSize);
                int blockTop = centerY - blockH / 2;
                int textW = Math.Max(Theme.S(120), identityW - logoSize - Theme.S(16));
                _aboutHeroName.SetBounds(textX, blockTop, textW, nameH);
                _aboutHeroVersion.SetBounds(textX, blockTop + nameH + gap, textW, verH);
                _aboutHeroDivider.Visible = true;
                int divX = padX + identityW + introGap;
                _aboutHeroDivider.SetBounds(divX, padY, Theme.S(1), Math.Max(Theme.S(1), contentH));
                _aboutHeroIntro.SetBounds(padX + identityW + introGap * 2, centerY - introH / 2, introW, introH);
            }
            else
            {
                int top = padY;
                MLogo.FitTile(_aboutHeroLogo, logoX, top + (identityH - logoSize) / 2, logoSize);
                int blockTop = top + (identityH - blockH) / 2;
                int textW = Math.Max(Theme.S(120), innerW - logoSize - Theme.S(16));
                _aboutHeroName.SetBounds(textX, blockTop, textW, nameH);
                _aboutHeroVersion.SetBounds(textX, blockTop + nameH + gap, textW, verH);
                _aboutHeroDivider.Visible = false;
                _aboutHeroIntro.SetBounds(padX, top + identityH + Theme.S(18), innerW, introH);
            }
            return cardH;
        }

        private int AboutUpdateHeaderHeight()
        {
            return Theme.S(18) + Math.Max(Theme.S(MUpdateStatusPill.LogicalHeight), AboutTitleHeight(Theme.Subtitle)) + Theme.S(16);
        }

        /// <summary>Width available to the notice text inside an update card.</summary>
        private int AboutNoticeTextWidth(int cardWidth)
        {
            int innerW = Math.Max(Theme.S(120), cardWidth - Theme.S(48));
            bool showButton = _aboutUpdateInstallButton != null && _aboutUpdateInstallButton.Visible;
            int textRightReserve = showButton ? Theme.S(150) + Theme.S(18) : 0;
            return Math.Max(Theme.S(80), innerW - Theme.S(56) - textRightReserve - Theme.S(16));
        }

        /// <summary>
        /// Height of the notice well for the current summary. The release summary
        /// wraps, so the well (and the card around it) must grow instead of clipping
        /// the explanation to a single ellipsized line.
        /// </summary>
        private int AboutNoticeWellHeight(int cardWidth)
        {
            int textW = AboutNoticeTextWidth(cardWidth);
            int detailH = Theme.BlockHeight(
                _aboutNoticeDetail == null ? "" : _aboutNoticeDetail.Text ?? "", Theme.Caption, textW);
            int blockH = AboutTitleHeight(Theme.BodyStrong) + Theme.S(3) + detailH;
            return blockH + Theme.S(8) * 2;
        }

        private int AboutUpdateRowHeight(int controlHeight, int titleH, int descH)
        {
            int contentH = titleH + Theme.S(2) + descH;
            return Math.Max(contentH, controlHeight) + Theme.S(26);
        }

        private int MeasureAboutUpdateCard(int width)
        {
            if (_aboutUpdateCard == null) return Theme.S(320);
            int headerH = AboutUpdateHeaderHeight();
            int row1H = AboutUpdateRowHeight(_updateFrequencyCombo.Height, _aboutFreqTitle.Height, _aboutFreqDesc.Height);
            int row2H = AboutUpdateRowHeight(_updateCheckButton.Height, _aboutCheckTitle.Height, _aboutCheckDesc.Height);
            return headerH + row1H + row2H + Theme.S(14) + AboutNoticeWellHeight(width) + Theme.S(14);
        }

        private void PositionAboutUpdatePill()
        {
            if (_aboutUpdatePill == null || _aboutUpdateCard == null || _aboutUpdateCard.Width <= 0) return;
            int padX = Theme.S(24);
            int headerH = AboutUpdateHeaderHeight();
            int pillH = Theme.S(MUpdateStatusPill.LogicalHeight);
            int maxWidth = Math.Max(Theme.S(40), _aboutUpdateCard.Width - padX * 2 - Theme.S(120));
            int pillW = Math.Min(Math.Max(Theme.S(40), _aboutUpdatePill.PreferredWidth), maxWidth);
            _aboutUpdatePill.SetBounds(_aboutUpdateCard.Width - padX - pillW, (headerH - pillH) / 2, pillW, pillH);
        }

        private void LayoutUpdateRow(int x, int y, int width, int rowH, Label title, Label desc, Control control)
        {
            int titleH = title.Height;
            int descH = desc.Height;
            int contentH = titleH + Theme.S(2) + descH;
            int top = y + (rowH - contentH) / 2;
            int controlW = control.Width;
            int textW = Math.Max(Theme.S(80), width - controlW - Theme.S(16));
            title.SetBounds(x, top, textW, titleH);
            desc.SetBounds(x, top + titleH + Theme.S(2), textW, descH);
            control.SetBounds(x + width - controlW, y + (rowH - control.Height) / 2, controlW, control.Height);
        }

        /// <summary>
        /// Lays out the notice well's children. Kept separate from the card layout
        /// because the primary update button is toggled by RefreshUpdateUi after the
        /// page layout has already run; without this the notice labels keep the wide
        /// bounds they had while no update was available and paint over the button.
        /// </summary>
        private void LayoutAboutNoticeWell()
        {
            if (_aboutNoticeWell == null || _aboutNoticeTitle == null || _aboutNoticeDetail == null) return;
            int ww = _aboutNoticeWell.Width;
            int wh = _aboutNoticeWell.Height;
            if (ww <= 0 || wh <= 0) return;
            int titleH = AboutTitleHeight(Theme.BodyStrong);
            int lineGap = Theme.S(3);
            int textLeft = Theme.S(56);
            // ww is the well's inner width; the helper derives the same width from
            // the card width used by AboutNoticeWellHeight.
            int textW = AboutNoticeTextWidth(ww + Theme.S(48));
            Theme.FitBlock(_aboutNoticeDetail, textW);
            int detailH = _aboutNoticeDetail.Height;
            int blockH = titleH + lineGap + detailH;
            int blockTop = Math.Max(0, (wh - blockH) / 2);
            _aboutNoticeTitle.SetBounds(textLeft, blockTop, textW, titleH);
            _aboutNoticeDetail.SetBounds(textLeft, blockTop + titleH + lineGap, textW, detailH);
            // Icons sit in their own left column and are centred vertically in the
            // whole well (not on the title line), with the info glyph enlarged so it
            // reads as a proper status icon next to the two-line text block.
            int iconBox = Theme.S(32);
            int iconTop = (wh - iconBox) / 2;
            _aboutNoticeDot.SetBounds(Theme.S(14), (wh - _aboutNoticeDot.Height) / 2, iconBox, _aboutNoticeDot.Height);
            _aboutNoticeInfo.SetBounds(Theme.S(14), iconTop, iconBox, iconBox);
            if (_aboutUpdateInstallButton != null)
            {
                int btnW = Theme.S(150);
                int btnH = Theme.S(36);
                bool showButton = _aboutUpdateInstallButton.Visible;
                _aboutUpdateInstallButton.SetBounds(ww - Theme.S(16) - btnW, (wh - btnH) / 2, btnW, btnH);
                if (showButton) _aboutUpdateInstallButton.BringToFront();
            }
        }

        private void LayoutAboutUpdateCard(int x, int y, int width, int height)
        {
            _aboutUpdateCard.SetBounds(x, y, width, height);
            int padX = Theme.S(24);
            int headerH = AboutUpdateHeaderHeight();
            int titleH = AboutTitleHeight(Theme.Subtitle);
            int innerW = Math.Max(Theme.S(120), width - padX * 2);
            _aboutUpdateTitle.SetBounds(padX, (headerH - titleH) / 2, Math.Min(Theme.S(300), innerW), titleH);
            PositionAboutUpdatePill();
            int row1H = AboutUpdateRowHeight(_updateFrequencyCombo.Height, _aboutFreqTitle.Height, _aboutFreqDesc.Height);
            int row2H = AboutUpdateRowHeight(_updateCheckButton.Height, _aboutCheckTitle.Height, _aboutCheckDesc.Height);
            _aboutUpdateDivider1.SetBounds(padX, headerH, innerW, Theme.S(1));
            _aboutUpdateDivider2.SetBounds(padX, headerH + row1H, innerW, Theme.S(1));
            _aboutUpdateDivider3.SetBounds(padX, headerH + row1H + row2H, innerW, Theme.S(1));
            LayoutUpdateRow(padX, headerH, innerW, row1H, _aboutFreqTitle, _aboutFreqDesc, _updateFrequencyCombo);
            LayoutUpdateRow(padX, headerH + row1H, innerW, row2H, _aboutCheckTitle, _aboutCheckDesc, _updateCheckButton);

            int wy = headerH + row1H + row2H + Theme.S(14);
            int ww = innerW;
            int wh = AboutNoticeWellHeight(width);
            _aboutNoticeWell.SetBounds(padX, wy, ww, wh);
            LayoutAboutNoticeWell();

        }

        private int MeasureAboutSupportCard(int width)
        {
            if (_aboutSupportCard == null) return Theme.S(300);
            int padX = Theme.S(24);
            int headerH = Theme.S(18) + AboutTitleHeight(Theme.Subtitle) + Theme.S(16);
            int textW = Math.Max(Theme.S(120), width - padX * 2);
            int descH = Theme.BlockHeight(_aboutSupportDesc.Text, Theme.Caption, textW);
            return headerH + descH + Theme.S(14) + Theme.S(60) * 3 + Theme.S(10) * 2 + Theme.S(22);
        }

        private void LayoutAboutSupportCard(int x, int y, int width, int height)
        {
            _aboutSupportCard.SetBounds(x, y, width, height);
            int padX = Theme.S(24);
            int titleH = AboutTitleHeight(Theme.Subtitle);
            int headerH = Theme.S(18) + titleH + Theme.S(16);
            int textW = Math.Max(Theme.S(120), width - padX * 2);
            _aboutSupportTitle.SetBounds(padX, Theme.S(18), Math.Min(Theme.S(300), textW), titleH);
            int descH = Theme.BlockHeight(_aboutSupportDesc.Text, Theme.Caption, textW);
            _aboutSupportDesc.SetBounds(padX, headerH, textW, descH);
            int ry = headerH + descH + Theme.S(14);
            int rowH = Theme.S(60), rowGap = Theme.S(10);
            _aboutLinkGithub.SetBounds(padX, ry, textW, rowH);
            _aboutLinkGitee.SetBounds(padX, ry + rowH + rowGap, textW, rowH);
            _aboutLinkBilibili.SetBounds(padX, ry + (rowH + rowGap) * 2, textW, rowH);
        }

        private int MeasureAboutShortcutsCard()
        {
            int rowStep = Math.Max(Theme.S(29), Theme.LineHeight(Theme.Body) + Theme.S(4));
            return Theme.S(18) + AboutTitleHeight(Theme.Subtitle) + Theme.S(14)
                + rowStep * AboutShortcutRows + Theme.S(18);
        }

        private void LayoutAboutShortcutsCard(int x, int y, int width, int height)
        {
            _aboutShortcutsCard.SetBounds(x, y, width, height);
            int padX = Theme.S(24);
            int titleH = AboutTitleHeight(Theme.Subtitle);
            int innerW = Math.Max(Theme.S(120), width - padX * 2);
            _aboutShortcutsTitle.SetBounds(padX, Theme.S(18), Math.Min(Theme.S(300), innerW), titleH);
            int colW = Math.Max(Theme.S(160), innerW / 2);
            int keyW = Theme.S(118);
            int rowStep = Math.Max(Theme.S(29), Theme.LineHeight(Theme.Body) + Theme.S(4));
            int rowsTop = Theme.S(18) + titleH + Theme.S(14);
            for (int i = 0; i < _aboutShortcuts.Count; i++)
            {
                AboutShortcutItem item = _aboutShortcuts[i];
                int cx = padX + item.Column * colW;
                int cy = rowsTop + item.Row * rowStep;
                item.Key.SetBounds(cx, cy, keyW, item.Key.Height);
                item.Desc.SetBounds(cx + keyW, cy, Math.Max(Theme.S(60), colW - keyW - Theme.S(12)), item.Desc.Height);
            }
        }

        private int MeasureAboutCompatCard(int width)
        {
            if (_aboutCompatCard == null) return Theme.S(220);
            int padX = Theme.S(24);
            int titleH = AboutTitleHeight(Theme.Subtitle);
            int textW = Math.Max(Theme.S(120), width - padX * 2);
            int bulletsH = Theme.BlockHeight(_aboutCompatBullets.Text, Theme.Caption, textW);
            int discH = Theme.BlockHeight(_aboutCompatDisclaimer.Text, Theme.Caption, textW);
            return Theme.S(18) + titleH + Theme.S(12) + bulletsH + Theme.S(18) + Theme.S(1) + Theme.S(16) + discH + Theme.S(22);
        }

        private void LayoutAboutCompatCard(int x, int y, int width, int height)
        {
            _aboutCompatCard.SetBounds(x, y, width, height);
            int padX = Theme.S(24);
            int titleH = AboutTitleHeight(Theme.Subtitle);
            int textW = Math.Max(Theme.S(120), width - padX * 2);
            _aboutCompatTitle.SetBounds(padX, Theme.S(18), Math.Min(Theme.S(300), textW), titleH);
            int bulletsH = Theme.BlockHeight(_aboutCompatBullets.Text, Theme.Caption, textW);
            _aboutCompatBullets.SetBounds(padX, Theme.S(18) + titleH + Theme.S(12), textW, bulletsH);
            int discH = Theme.BlockHeight(_aboutCompatDisclaimer.Text, Theme.Caption, textW);
            int discTop = height - Theme.S(22) - discH;
            _aboutCompatDisclaimer.SetBounds(padX, discTop, textW, discH);
            int divY = discTop - Theme.S(16) - Theme.S(1);
            _aboutCompatDivider.SetBounds(padX, divY, textW, Theme.S(1));
        }

    }
}
