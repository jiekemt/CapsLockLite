using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed partial class MainForm
    {
        private sealed class SettingRow
        {
            public Control Right;
            public Label Title;
            public Label Desc;
            public int Y;
            public int Height;
        }

        private readonly List<SettingRow> _rowInfos = new List<SettingRow>();
        private int _aboutHeight = 430;
        private int _rowHeight = 64;
        private int _dataHeight = 218;
        // Content height of the two plain cards. Measured while building instead of
        // hardcoding "two rows": the behavior card gained a third row and a fixed
        // multiple would have clipped it without any warning.
        private int _appearanceHeight;
        private int _behaviorHeight;

        // Safe distances: every vertical gap is explicit so nothing can overlap.
        private const int RowPadTop = 10;
        private const int RowPadBottom = 12;
        private const int LabelGap = 2;
        private const int BlockGap = 14;

        // ---- settings page --------------------------------------------------
        private Panel BuildSettingsPage()
        {
            Panel page = new Panel();
            page.BackColor = Theme.Background;
            _rowInfos.Clear();

            // Row height follows the text that must fit inside it, plus padding.
            int titleH = Theme.LineHeight(Theme.BodyStrong) + 2;
            int descH = Theme.LineHeight(Theme.Caption) + 2;
            _rowHeight = Theme.S(RowPadTop) + titleH + Theme.S(LabelGap)
                + descH + Theme.S(RowPadBottom);

            _segments = new MSegmented();
            _segments.Items.Add("外观");
            _segments.Items.Add("行为");
            _segments.Items.Add("启动与数据");
            _segments.SelectedIndex = _settingsSection;
            _segments.SelectedIndexChanged += delegate
            {
                SwitchSettingsSection(_segments.SelectedIndex);
            };
            page.Controls.Add(_segments);

            _settingsHost = new Panel();
            _settingsHost.BackColor = Theme.Background;
            page.Controls.Add(_settingsHost);

            _cardAppearance = BuildAppearanceCard();
            _cardBehavior = BuildBehaviorCard();
            _cardData = BuildDataCard();
            _settingsHost.Controls.Add(_cardAppearance);
            _settingsHost.Controls.Add(_cardBehavior);
            _settingsHost.Controls.Add(_cardData);

            RebuildSettingsSection();
            return page;
        }

        private MCard NewCard()
        {
            MCard card = new MCard();
            card.BackColor = Color.Transparent;
            return card;
        }

        /// <summary>
        /// Adds a settings row: title, optional description and a right-aligned
        /// control. Every element is placed from the previous one's Bottom so the
        /// row can never overlap its separator or the next block.
        /// </summary>
        private int AddRow(MCard card, string title, string desc, Control right, int y)
        {
            int padX = Theme.S(18);
            int titleY = y + Theme.S(RowPadTop);

            Label titleLabel = Theme.MakeLine(title, Theme.BodyStrong, Theme.TextPrimary,
                padX, titleY, Theme.S(300));
            card.Controls.Add(titleLabel);

            Label descLabel = null;
            if (!string.IsNullOrEmpty(desc))
            {
                descLabel = Theme.MakeLine(desc, Theme.Caption, Theme.TextTertiary,
                    padX, titleLabel.Bottom + Theme.S(LabelGap), Theme.S(430));
                card.Controls.Add(descLabel);
            }

            if (right != null) card.Controls.Add(right);
            // Also remember label-only rows (the theme chooser's heading): their
            // text still has to reflow to the card width after a resize.
            SettingRow rowInfo = new SettingRow();
            rowInfo.Right = right;
            rowInfo.Title = titleLabel;
            rowInfo.Desc = descLabel;
            rowInfo.Y = y;
            rowInfo.Height = _rowHeight;
            _rowInfos.Add(rowInfo);

            // Separator is painted by the card itself, so no sibling window can
            // ever erase it.
            card.AddSeparator(y + _rowHeight);
            return y + _rowHeight;
        }

        private MCard BuildAppearanceCard()
        {
            MCard card = NewCard();
            int y = 0;

            y = AddRow(card, "主题", "六套完整配色，点选后立即应用；按 Ctrl+D 也可依次切换。", null, y);

            _themePicker = new MThemePicker();
            _themePicker.SelectedId = Theme.NormalizeId(_settings.ThemeId, _settings.DarkMode);
            _themePicker.Location = new Point(Theme.S(18), y + Theme.S(10));
            _themePicker.Size = new Size(Theme.S(600), Theme.S(MThemePicker.LogicalHeight));
            _themePicker.ThemeSelected += delegate
            {
                if (_syncing) return;
                SelectTheme(_themePicker.SelectedId);
            };
            card.Controls.Add(_themePicker);
            y = _themePicker.Bottom + Theme.S(10);

            _reduceMotionToggle = new MToggle();
            _reduceMotionToggle.Size = new Size(Theme.S(40), Theme.S(20));
            _reduceMotionToggle.Checked = _settings.ReduceMotion;
            _reduceMotionToggle.CheckedChanged += delegate
            {
                if (_syncing) return;
                _settings.ReduceMotion = _reduceMotionToggle.Checked;
                Motion.ReduceMotion = _reduceMotionToggle.Checked;
                SaveQuiet();
                ShowStatus(_settings.ReduceMotion ? "已减少界面动画" : "已恢复界面动画", MInfoSeverity.Info);
            };
            y = AddRow(card, "减少动画", "减少或关闭界面过渡动画，遵循系统设置。", _reduceMotionToggle, y);

            _appearanceHeight = y;
            return card;
        }

        private MCard BuildBehaviorCard()
        {
            MCard card = NewCard();
            int y = 0;

            _tapCombo = new MComboBox();
            _tapCombo.Items.Add("切换大小写");
            _tapCombo.Items.Add("发送 Esc");
            _tapCombo.Items.Add("切换输入法（Win + Space）");
            _tapCombo.Items.Add("不操作");
            // Wide enough for the longest option at the current DPI: the field
            // ellipsises, but a clipped "切换输入法（Win +…" reads as a bug.
            int tapWidth = Theme.S(150);
            for (int i = 0; i < _tapCombo.Items.Count; i++)
            {
                int needed = Theme.Measure(_tapCombo.Items[i], Theme.Body).Width + Theme.S(44);
                if (needed > tapWidth) tapWidth = needed;
            }
            _tapCombo.Width = tapWidth;
            _tapCombo.SelectedIndexChanged += delegate
            {
                if (_syncing) return;
                if (_tapCombo.SelectedIndex == 1) _settings.TapAction = "esc";
                else if (_tapCombo.SelectedIndex == 2) _settings.TapAction = "ime";
                else if (_tapCombo.SelectedIndex == 3) _settings.TapAction = "none";
                else _settings.TapAction = "caps";
                SaveQuiet();
                ShowStatus("双击 Caps Lock 的行为已更新", MInfoSeverity.Info);
            };
            y = AddRow(card, "双击 Caps Lock", "连续轻按两次 Caps Lock 时执行的动作；单次轻按不执行。切换输入法发送系统默认的 Win + Space。", _tapCombo, y);

            Panel numericHost = new Panel();
            numericHost.BackColor = Color.Transparent;
            numericHost.Size = new Size(Theme.S(140), Theme.S(32));

            _longPress = new MNumberBox();
            _longPress.Minimum = 50;
            _longPress.Maximum = 2000;
            _longPress.Increment = 50;
            _longPress.SetBounds(0, 0, Theme.S(84), Theme.S(28));
            _longPress.ValueChanged += delegate
            {
                if (_syncing) return;
                _settings.LongPressMs = _longPress.Value;
                SaveQuiet();
            };
            numericHost.Controls.Add(_longPress);

            Label unit = Theme.MakeLine("毫秒", Theme.Caption, Theme.TextTertiary,
                Theme.S(92), Theme.S(6), Theme.S(44));
            numericHost.Controls.Add(unit);

            y = AddRow(card, "双击判定", "两次轻按 Caps Lock 的间隔不超过该时长时触发双击动作；超时只算单次。", numericHost, y);

            // Wheel sensitivity: how many units one wheel-shortcut action needs.
            // Windows counts a standard notch as 120; smaller values make a wheel that
            // sends finer steps fire once per physical notch.
            // Same footprint as the double-tap row above, so both numbers sit on the
            // same right edge; a wider host would push its contents further left.
            Panel wheelHost = new Panel();
            wheelHost.BackColor = Color.Transparent;
            wheelHost.Size = new Size(Theme.S(140), Theme.S(32));

            _wheelStep = new MNumberBox();
            _wheelStep.Minimum = 40;
            _wheelStep.Maximum = 1200;
            _wheelStep.Increment = 40;
            _wheelStep.SetBounds(0, 0, Theme.S(84), Theme.S(28));
            _wheelStep.ValueChanged += delegate
            {
                if (_syncing) return;
                _settings.WheelStep = _wheelStep.Value;
                SaveQuiet();
            };
            wheelHost.Controls.Add(_wheelStep);

            Label wheelUnit = Theme.MakeLine("单位", Theme.Caption, Theme.TextTertiary,
                Theme.S(92), Theme.S(6), Theme.S(44));
            wheelHost.Controls.Add(wheelUnit);

            y = AddRow(card, "滚轮灵敏度",
                "滚轮快捷键每累计多少单位触发一次。"
                + "Windows 标准滚轮一格是 120，所以 120 = 滚一格动一次；"
                + "如果触发次数与实际滚动不符，可调低数值（常见高分辨率鼠标为40单位一格）。",
                wheelHost, y);

            _inputBackend = new MComboBox();
            _inputBackend.Items.Add("自动（有驱动时优先）");
            _inputBackend.Items.Add("系统注入（SendInput）");
            _inputBackend.Items.Add("驱动注入（Interception）");
            int backendWidth = Theme.S(190);
            for (int i = 0; i < _inputBackend.Items.Count; i++)
            {
                int needed = Theme.Measure(_inputBackend.Items[i], Theme.Body).Width + Theme.S(44);
                if (needed > backendWidth) backendWidth = needed;
            }
            _inputBackend.Width = backendWidth;
            _inputBackend.SelectedIndexChanged += delegate
            {
                if (_syncing) return;
                if (_inputBackend.SelectedIndex == 1) _settings.InputBackend = InputPipeline.BackendSystem;
                else if (_inputBackend.SelectedIndex == 2) _settings.InputBackend = InputPipeline.BackendDriver;
                else _settings.InputBackend = InputPipeline.BackendAuto;
                // Holding keys is released through the old sink first: Apply only
                // swaps it once the engine is idle.
                RestartEngine();
                SaveQuiet();
                if (InputPipeline.UsingDriver)
                    ShowStatus("注入方式：驱动（" + InputPipeline.BackendName + "）", MInfoSeverity.Success);
                else if (_settings.InputBackend == InputPipeline.BackendDriver)
                    ShowStatus("驱动注入不可用，已回退到系统注入：" + InputPipeline.LastError,
                        MInfoSeverity.Warning);
                else if (_settings.InputBackend == InputPipeline.BackendSystem)
                    ShowStatus("注入方式：系统注入（SendInput）", MInfoSeverity.Info);
                else
                    ShowStatus("注入方式：自动（当前为 " + InputPipeline.BackendName + "）", MInfoSeverity.Info);
            };
            y = AddRow(card, "注入方式",
                "驱动注入能让只认原始设备的游戏收到按键（需另装驱动）。", _inputBackend, y);

            // The driver installer is never shipped (PACKAGING.md): this row downloads
            // the pinned upstream release and runs its installer elevated on demand.
            _driverButton = new MButton();
            _driverButton.Kind = MButtonKind.Secondary;
            _driverButton.Width = Theme.S(112);
            _driverButton.Click += delegate { DriverButtonClicked(); };
            y = AddRow(card, "注入驱动", DriverRowText(), _driverButton, y);
            _driverDesc = FindRowDescription(_driverButton);
            RefreshDriverRow();

            _behaviorHeight = y;
            return card;
        }

        /// <summary>State line shown in the 「注入驱动」 row while idle.</summary>
        private static string DriverRowText()
        {
            string detail;
            DriverInstaller.GetState(out detail);
            return detail;
        }

        private Label FindRowDescription(Control right)
        {
            for (int i = _rowInfos.Count - 1; i >= 0; i--)
                if (_rowInfos[i].Right == right) return _rowInfos[i].Desc;
            return null;
        }

        /// <summary>
        /// Re-reads the driver state after an install/uninstall. Once the driver files
        /// exist the button offers removal, not a reinstall: the only reason to run the
        /// installer again would be to fix a broken install, and the removal plus the
        /// reboot covers that too.
        /// </summary>
        private void RefreshDriverRow()
        {
            if (_driverButton == null) return;
            string detail;
            DriverInstallState state = DriverInstaller.GetState(out detail);
            _driverButton.Text = state == DriverInstallState.Missing ? "安装驱动…" : "卸载驱动…";
            _driverButton.Enabled = !_driverInstallBusy;
            if (_driverDesc != null) _driverDesc.Text = detail;
            if (_driverButton.Parent != null) _driverButton.Parent.Invalidate();
        }

        private void DriverButtonClicked()
        {
            if (_driverInstallBusy) return;
            string detail;
            DriverInstallState state = DriverInstaller.GetState(out detail);
            if (state == DriverInstallState.Missing) InstallDriver();
            else UninstallDriver();
        }

        private void InstallDriver()
        {
            if (_driverInstallBusy) return;

            string message = "将从 GitHub 下载 Interception 驱动安装包（约 380 KB），"
                + "校验 SHA-256 后以管理员权限运行安装程序。安装包只留在系统临时目录，"
                + "装完即删除；发布包内不含驱动安装文件。\r\n\r\n"
                + "装完需要重启电脑，驱动注入才会生效。继续吗？";
            if (!MDialog.Confirm(this, "安装注入驱动", message, "下载并安装", "取消"))
                return;

            BeginDriverChange("正在安装…", "正在下载并安装驱动，请保持窗口打开。",
                "正在下载 Interception 驱动安装包…");

            // The download blocks for a few seconds and the elevated installer must be
            // waited on, so neither may run on the UI thread.
            Thread worker = new Thread(delegate()
            {
                string error = DriverInstaller.Install(delegate(string stage)
                {
                    if (stage == null) return;
                    PostToUi(delegate { ShowStatus(stage, MInfoSeverity.Info); });
                });
                PostToUi(delegate { DriverInstallFinished(error); });
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void UninstallDriver()
        {
            if (_driverInstallBusy) return;

            string message = "将重新下载 Interception 安装包（约 380 KB），校验 SHA-256 后"
                + "以管理员权限运行 install-interception.exe /uninstall，"
                + "并把注入方式切回「自动」（系统注入）。\r\n\r\n"
                + "卸载后需要重启电脑，驱动才会被彻底移除。继续吗？";
            if (!MDialog.Confirm(this, "卸载注入驱动", message, "下载并卸载", "取消"))
                return;

            // Keep hooks running during download; pause only right before the
            // elevated installer runs on the verified, extracted package.
            StopRunningMacros();
            BeginDriverChange("正在卸载…", "正在下载并卸载驱动，请保持窗口打开。",
                "正在下载 Interception 安装包…");

            Thread worker = new Thread(delegate()
            {
                string error = DriverInstaller.Uninstall(delegate(string stage)
                {
                    if (stage == null) return;
                    PostToUi(delegate { ShowStatus(stage, MInfoSeverity.Info); });
                }, delegate
                {
                    if (InvokeRequired)
                        Invoke(new Action(delegate { StopRunningMacros(); PauseEngine(); }));
                    else { StopRunningMacros(); PauseEngine(); }
                });
                PostToUi(delegate { DriverUninstallFinished(error); });
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void BeginDriverChange(string buttonText, string desc, string status)
        {
            _driverInstallBusy = true;
            _driverButton.Enabled = false;
            _driverButton.Text = buttonText;
            _driverButton.Parent.Invalidate();
            if (_driverDesc != null) _driverDesc.Text = desc;
            ShowStatus(status, MInfoSeverity.Info);
        }

        /// <summary>Marshals a worker-thread callback to the UI thread (window may be closing).</summary>
        private void PostToUi(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(action); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void DriverInstallFinished(string error)
        {
            _driverInstallBusy = false;
            RefreshDriverRow();

            if (!string.IsNullOrEmpty(error))
            {
                ShowStatus("驱动安装失败：" + error, MInfoSeverity.Error);
                MDialog.Tell(this, "安装注入驱动",
                    "安装没有完成。\r\n\r\n" + error, MDialogKind.Warning);
                return;
            }

            if (!DriverInstaller.DriverFilesPresent())
            {
                ShowStatus("安装程序已结束，但没有检测到驱动文件；请查看 DRIVER-SETUP.md 排查。",
                    MInfoSeverity.Warning);
                return;
            }

            ShowStatus("驱动已安装，重启电脑后生效。", MInfoSeverity.Success);
            MDialog.Tell(this, "安装注入驱动",
                "Interception 驱动已安装。\r\n\r\n"
                + "重启电脑后，在「注入方式」里选「驱动注入（Interception）」，"
                + "或保持「自动」——检测到驱动时会优先使用它。", MDialogKind.Info);
        }

        private void DriverUninstallFinished(string error)
        {
            _driverInstallBusy = false;

            if (!string.IsNullOrEmpty(error))
            {
                RefreshDriverRow();
                RestartEngine();
                ShowStatus("驱动卸载失败：" + error, MInfoSeverity.Error);
                MDialog.Tell(this, "卸载注入驱动",
                    "卸载没有完成。\r\n\r\n" + error, MDialogKind.Warning);
                return;
            }

            // The loaded context keeps answering until the reboot; drop it so the probe
            // and the pipeline can see the removal now instead of after a restart.
            InterceptionSink.ResetProbe();

            bool switched = _settings.InputBackend == InputPipeline.BackendDriver;
            if (switched)
            {
                _settings.InputBackend = InputPipeline.BackendAuto;
                _syncing = true;
                try { _inputBackend.SelectedIndex = 0; }
                finally { _syncing = false; }
            }
            RestartEngine();
            if (switched) SaveQuiet();
            RefreshDriverRow();

            if (DriverInstaller.DriverFilesPresent())
            {
                ShowStatus("卸载程序已结束，但驱动文件仍存在；重启电脑后再看。", MInfoSeverity.Warning);
                MDialog.Tell(this, "卸载注入驱动",
                    "卸载程序已结束，但系统里仍能找到驱动文件。\r\n\r\n"
                    + "重启电脑后再看；若仍然存在，请手动运行 install-interception.exe /uninstall。",
                    MDialogKind.Warning);
                return;
            }

            ShowStatus("驱动已卸载，重启电脑后彻底移除。", MInfoSeverity.Success);
            MDialog.Tell(this, "卸载注入驱动",
                "Interception 驱动已卸载。\r\n\r\n"
                + "重启电脑后驱动会被彻底移除。"
                + (switched
                    ? "在此之前注入方式已切回「自动」（系统注入）。"
                    : "在此之前注入方式保持不变。"),
                MDialogKind.Info);
        }

        private MCard BuildDataCard()
        {
            MCard card = NewCard();
            int y = 0;

            _startupToggle = new MToggle();
            _startupToggle.Size = new Size(Theme.S(40), Theme.S(20));
            _startupToggle.CheckedChanged += delegate
            {
                if (_syncing || _startupOpBusy) return;
                bool enabled = _startupToggle.Checked;
                bool previous = _settings.RunAtStartup;
                AppSettings operationSettings = _settings;
                _settings.RunAtStartup = enabled;
                // Persist the user's intent before a slow/elevated operation. If the
                // app exits while the worker is waiting, the next launch still knows
                // what state was requested; a confirmed failure rolls it back below.
                SaveQuiet();
                RunStartupOnBackground(delegate
                {
                    bool applied = StartupManager.Apply(enabled, _settings.StartMinimized);
                    if (!applied) throw new InvalidOperationException(StartupManager.LastError ?? "未知错误");
                }, delegate(string error)
                {
                    if (!string.IsNullOrEmpty(error))
                    {
                        // A reload/import may have replaced settings while this worker
                        // ran. Never roll its choices back to this older operation's state.
                        if (ReferenceEquals(_settings, operationSettings))
                        {
                            _settings.RunAtStartup = previous;
                            _syncing = true;
                            try { _startupToggle.Checked = previous; }
                            finally { _syncing = false; }
                            SaveQuiet();
                        }
                        ShowStatus("无法" + (enabled ? "创建" : "关闭") + "计划任务开机启动：" + error, MInfoSeverity.Error);
                        return;
                    }
                    SaveQuiet();
                });
            };
            y = AddRow(card, "开机自动启动", "登录 Windows 后由计划任务自动运行，只影响当前用户，使用普通权限。", _startupToggle, y);

            _minimizedToggle = new MToggle();
            _minimizedToggle.Size = new Size(Theme.S(40), Theme.S(20));
            _minimizedToggle.CheckedChanged += delegate
            {
                if (_syncing || _startupOpBusy) return;
                bool next = _minimizedToggle.Checked;
                bool previous = _settings.StartMinimized;
                if (next == previous) return;
                if (_settings.RunAtStartup)
                {
                    AppSettings operationSettings = _settings;
                    _settings.StartMinimized = next;
                    SaveQuiet();
                    RunStartupOnBackground(delegate
                    {
                        if (!StartupManager.Apply(true, next))
                            throw new InvalidOperationException(StartupManager.LastError ?? "未知错误");
                    }, delegate(string error)
                    {
                        if (!string.IsNullOrEmpty(error))
                        {
                            if (ReferenceEquals(_settings, operationSettings))
                            {
                                _settings.StartMinimized = previous;
                                _syncing = true;
                                try { _minimizedToggle.Checked = previous; }
                                finally { _syncing = false; }
                                SaveQuiet();
                            }
                            ShowStatus("无法更新计划任务的启动参数：" + error, MInfoSeverity.Error);
                        }
                        else SaveQuiet();
                    });
                    return;
                }
                _settings.StartMinimized = next;
                SaveQuiet();
            };
            y = AddRow(card, "启动时最小化", "启动后只显示托盘图标，不弹出窗口。", _minimizedToggle, y);

            _macroLogToggle = new MToggle();
            _macroLogToggle.Size = new Size(Theme.S(40), Theme.S(20));
            _macroLogToggle.CheckedChanged += delegate
            {
                if (_syncing) return;
                _settings.MacroRunLog = _macroLogToggle.Checked;
                SaveQuiet();
            };
            y = AddRow(card, "记录宏运行日志", "将宏运行的耗时、慢步骤和点击统计写入日志；默认关闭。", _macroLogToggle, y);

            Label pathTitle = Theme.MakeLine("配置文件", Theme.BodyStrong, Theme.TextPrimary,
                Theme.S(18), y + Theme.S(RowPadTop), Theme.S(300));
            card.Controls.Add(pathTitle);

            _configPath = Theme.MakeLine(PathDisplay.Friendly(ConfigStore.DisplayConfigPath),
                Theme.Caption, Theme.TextTertiary, Theme.S(18),
                pathTitle.Bottom + Theme.S(LabelGap), Theme.S(430));
            card.Controls.Add(_configPath);

            ToolTip tip = new ToolTip();
            tip.SetToolTip(_configPath, ConfigStore.ConfigPath);

            // Buttons start below the path line with a guaranteed gap.
            int buttonY = _configPath.Bottom + Theme.S(BlockGap);
            MButton open = new MButton();
            open.Text = "配置文件…";
            open.Kind = MButtonKind.Secondary;
            open.SetBounds(Theme.S(18), buttonY, Theme.S(100), Theme.S(30));
            open.Click += delegate { OpenConfigFolder(); };
            card.Controls.Add(open);

            MButton export = new MButton();
            export.Text = "导出…";
            export.Kind = MButtonKind.Secondary;
            export.SetBounds(Theme.S(126), buttonY, Theme.S(72), Theme.S(30));
            export.Click += delegate { ExportSettings(); };
            card.Controls.Add(export);

            MButton import = new MButton();
            import.Text = "导入…";
            import.Kind = MButtonKind.Secondary;
            import.SetBounds(Theme.S(206), buttonY, Theme.S(72), Theme.S(30));
            import.Click += delegate { ImportSettings(); };
            card.Controls.Add(import);

            MButton copy = new MButton();
            copy.Text = "复制路径";
            copy.Kind = MButtonKind.Subtle;
            copy.SetBounds(Theme.S(286), buttonY, Theme.S(88), Theme.S(30));
            copy.Click += delegate
            {
                try { Clipboard.SetText(ConfigStore.ConfigPath); ShowStatus("路径已复制", MInfoSeverity.Success); }
                catch { ShowStatus("复制失败", MInfoSeverity.Error); }
            };
            card.Controls.Add(copy);

            // Card height comes from the last element, never a magic number.
            _dataHeight = copy.Bottom + Theme.S(16);
            return card;
        }

        private void RebuildSettingsSection()
        {
            if (_settingsHost == null) return;
            _cardAppearance.Visible = _settingsSection == 0;
            _cardBehavior.Visible = _settingsSection == 1;
            _cardData.Visible = _settingsSection == 2;
            LayoutSettingsPage();
        }

        /// <summary>Switches the card under the segment tabs.</summary>
        private void SwitchSettingsSection(int section)
        {
            if (section < 0) section = 0;
            if (section == _settingsSection) return;
            _settingsSection = section;
            RebuildSettingsSection();
        }

        private int CardHeightFor(int section)
        {
            // Measured while building, plus the config block for section 2. The
            // fallbacks only apply if a card is asked about before it was built.
            if (section == 2) return _dataHeight;
            if (section == 1) return _behaviorHeight > 0 ? _behaviorHeight : _rowHeight * 3;
            return _appearanceHeight > 0 ? _appearanceHeight : _rowHeight * 2;
        }

        private void LayoutSettingsPage()
        {
            if (_pageSettings == null || _segments == null) return;
            int w = _pageSettings.ClientSize.Width;
            int h = _pageSettings.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            int segWidth = Math.Min(Theme.S(360), Math.Max(Theme.S(240), w / 2));
            _segments.SetBounds(0, 0, segWidth, Theme.S(34));
            _settingsHost.SetBounds(0, Theme.S(46), w, Math.Max(Theme.S(80), h - Theme.S(46)));

            MCard card = _settingsSection == 0 ? _cardAppearance
                : _settingsSection == 1 ? _cardBehavior : _cardData;
            if (card == null) return;

            int cardHeight = CardHeightFor(_settingsSection);
            card.SetBounds(0, 0, w, Math.Min(cardHeight, _settingsHost.ClientSize.Height));

            int padX = Theme.S(18);
            foreach (SettingRow row in _rowInfos)
            {
                // Right control keeps a fixed margin from the card edge; text gets
                // the remaining width so it can never run underneath it.
                int textWidth = Math.Max(Theme.S(80), card.ClientSize.Width - padX * 2);
                if (row.Right != null)
                {
                    int x = card.ClientSize.Width - padX - row.Right.Width;
                    row.Right.Location = new Point(
                        Math.Max(padX + Theme.S(80), x),
                        row.Y + row.Height / 2 - row.Right.Height / 2);
                    textWidth = Math.Max(Theme.S(80), row.Right.Left - padX - Theme.S(16));
                }
                if (row.Title != null) row.Title.Width = textWidth;
                if (row.Desc != null) row.Desc.Width = textWidth;
            }

            if (_themePicker != null)
                _themePicker.SetBounds(padX, _themePicker.Top,
                    Math.Max(Theme.S(200), card.ClientSize.Width - padX * 2), Theme.S(MThemePicker.LogicalHeight));

            if (_configPath != null)
                _configPath.Width = Math.Max(Theme.S(120), card.ClientSize.Width - padX * 2);
        }

        private void SyncControlsFromSettings()
        {
            _syncing = true;
            try
            {
                if (_themePicker != null) _themePicker.SelectedId = Theme.NormalizeId(_settings.ThemeId, _settings.DarkMode);
                if (_reduceMotionToggle != null) _reduceMotionToggle.Checked = _settings.ReduceMotion;
                Motion.ReduceMotion = _settings.ReduceMotion;
                if (_startupToggle != null) _startupToggle.Checked = _settings.RunAtStartup;
                if (_minimizedToggle != null) _minimizedToggle.Checked = _settings.StartMinimized;
                if (_macroLogToggle != null) _macroLogToggle.Checked = _settings.MacroRunLog;
                if (_tapCombo != null)
                {
                    if (_settings.TapAction == "esc") _tapCombo.SelectedIndex = 1;
                    else if (_settings.TapAction == "ime") _tapCombo.SelectedIndex = 2;
                    else if (_settings.TapAction == "none") _tapCombo.SelectedIndex = 3;
                    else _tapCombo.SelectedIndex = 0;
                }
                if (_inputBackend != null)
                {
                    if (_settings.InputBackend == InputPipeline.BackendSystem) _inputBackend.SelectedIndex = 1;
                    else if (_settings.InputBackend == InputPipeline.BackendDriver) _inputBackend.SelectedIndex = 2;
                    else _inputBackend.SelectedIndex = 0;
                }
                if (_longPress != null)
                {
                    int value = _settings.LongPressMs;
                    if (value < _longPress.Minimum) value = _longPress.Minimum;
                    if (value > _longPress.Maximum) value = _longPress.Maximum;
                    _longPress.Value = value;
                }
                if (_wheelStep != null)
                {
                    int value = _settings.WheelStep;
                    if (value < _wheelStep.Minimum) value = _wheelStep.Minimum;
                    if (value > _wheelStep.Maximum) value = _wheelStep.Maximum;
                    _wheelStep.Value = value;
                }
                if (_configPath != null)
                    _configPath.Text = PathDisplay.Friendly(ConfigStore.DisplayConfigPath);
            }
            finally { _syncing = false; }
        }

        // ---- about page -----------------------------------------------------
        private Panel BuildAboutPage()
        {
            Panel page = new Panel();
            page.BackColor = Theme.Background;

            _cardAbout = NewCard();
            page.Controls.Add(_cardAbout);

            int pad = Theme.S(20);
            int contentWidth = Theme.S(560);
            int y = Theme.S(14);

            MLogo logo = new MLogo();
            logo.Size = new Size(Theme.S(48), Theme.S(48));
            logo.Location = new Point(pad, y);
            _cardAbout.Controls.Add(logo);

            Label name = Theme.MakeLine("CapsLock Lite",
                new Font("Microsoft YaHei UI", 15f, FontStyle.Bold), Theme.TextPrimary,
                pad + Theme.S(62), y - Theme.S(4), Theme.S(320));
            _cardAbout.Controls.Add(name);

            Label version = Theme.MakeLine(AppInfo.AboutVersion + " · 受 Capslock+ 启发的独立实现",
                Theme.Caption, Theme.TextTertiary,
                pad + Theme.S(62), name.Bottom + Theme.S(1), contentWidth - Theme.S(62));
            _cardAbout.Controls.Add(version);

            y = Math.Max(logo.Bottom, version.Bottom) + Theme.S(12);

            Label intro = Theme.MakeBlock(
                "把 Caps Lock 当作组合键前缀：双击切换大小写，按住构成组合键调用任意动作。"
                + "支持图形化交互；支持海量插件；支持自定义宏。",
                Theme.Body, Theme.TextSecondary, pad, y, contentWidth);
            _cardAbout.Controls.Add(intro);
            y += intro.Height + Theme.S(10);

            Label featuresTitle = Theme.MakeLine("快捷操作", Theme.Subtitle, Theme.TextPrimary,
                pad, y, Theme.S(200));
            _cardAbout.Controls.Add(featuresTitle);
            y += featuresTitle.Height + Theme.S(6);

            // Two aligned columns: a key label and its meaning, no manual spacing.
            string[,] shortcuts = new string[,]
            {
                { "Ctrl + N", "新增快捷键",   "Esc",      "清空筛选" },
                { "Ctrl + F", "搜索",         "Ctrl + D", "切换下一套主题" },
                { "Enter",    "编辑选中",     "Space",    "启用 / 停用" },
                { "Del",      "删除选中",     "F5",       "重新加载配置" },
                { "Ctrl/Shift", "点选 / 连选", "Ctrl + A", "全选" },
                { "按住拖动",   "调整顺序",     "拖动多选", "整块移动" }
            };

            int rowHeight = Math.Max(Theme.S(23), Theme.LineHeight(Theme.Body));
            int colWidth = contentWidth / 2;
            int keyWidth = Theme.S(92);
            for (int row = 0; row < 6; row++)
            {
                for (int col = 0; col < 2; col++)
                {
                    string keyText = shortcuts[row, col * 2];
                    if (keyText.Length == 0) continue;
                    int x = pad + col * colWidth;
                    Label keyLabel = Theme.MakeLine(keyText, Theme.BodyStrong,
                        Theme.Accent, x, y, keyWidth);
                    _cardAbout.Controls.Add(keyLabel);

                    Label descLabel = Theme.MakeLine(shortcuts[row, col * 2 + 1], Theme.Body,
                        Theme.TextSecondary, x + keyWidth, y, colWidth - keyWidth - Theme.S(8));
                    _cardAbout.Controls.Add(descLabel);
                }
                y += rowHeight;
            }
            y += Theme.S(10);

            Label limitTitle = Theme.MakeLine("兼容性提示", Theme.Subtitle, Theme.TextPrimary,
                pad, y, Theme.S(200));
            _cardAbout.Controls.Add(limitTitle);
            y += limitTitle.Height + Theme.S(6);

            Label limits = Theme.MakeBlock(
                "• 以管理员身份运行的程序可能无法接收模拟按键。\r\n" +
                "• 低层键盘钩子可能被杀毒软件误报，请加入白名单。\r\n" +
                "• 若同时运行原版 Capslock+，请先退出其中一个。",
                Theme.Caption, Theme.TextSecondary, pad, y, contentWidth);
            _cardAbout.Controls.Add(limits);
            y += limits.Height + Theme.S(8);

            LinkLabel docs = new LinkLabel();
            docs.Text = "Capslock+ 官方说明";
            docs.Font = Theme.Body;
            docs.LinkColor = Theme.Accent;
            docs.ActiveLinkColor = Theme.AccentPressed;
            docs.LinkBehavior = LinkBehavior.HoverUnderline;
            docs.AutoSize = true;
            docs.Location = new Point(pad, y);
            docs.LinkClicked += delegate { OpenHelp(); };
            _cardAbout.Controls.Add(docs);

            LinkLabel configLink = new LinkLabel();
            configLink.Text = "打开配置文件";
            configLink.Font = Theme.Body;
            configLink.LinkColor = Theme.Accent;
            configLink.ActiveLinkColor = Theme.AccentPressed;
            configLink.LinkBehavior = LinkBehavior.HoverUnderline;
            configLink.AutoSize = true;
            configLink.Location = new Point(pad + docs.Width + Theme.S(24), y);
            configLink.LinkClicked += delegate { OpenConfigFolder(); };
            _cardAbout.Controls.Add(configLink);

            y += Math.Max(Theme.S(22), Theme.LineHeight(Theme.Body)) + Theme.S(6);

            Label disclaimer = Theme.MakeBlock(
                "本程序为独立实现，与 Capslock+ 作者无关联；代码与图标均为DeepSeek原创。",
                Theme.Caption, Theme.TextTertiary, pad, y, contentWidth);
            _cardAbout.Controls.Add(disclaimer);
            y += disclaimer.Height + Theme.S(10);

            _aboutHeight = y;
            return page;
        }

        private void LayoutAboutPage()
        {
            if (_pageAbout == null || _cardAbout == null) return;
            int w = _pageAbout.ClientSize.Width;
            int h = _pageAbout.ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            _cardAbout.SetBounds(0, 0, Math.Min(w, Theme.S(600)), Math.Min(_aboutHeight, h));
        }
    }
}
