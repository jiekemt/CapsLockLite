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
            public MCard Card;
            public Control Right;
            public Label Title;
            public Label Desc;
            public int Y;
            public int Height;
        }

        private readonly List<SettingRow> _rowInfos = new List<SettingRow>();
        private readonly List<Control> _dataButtons = new List<Control>();
        private Label _pathTitle;
        private int _rowHeight = 64;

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
            _dataButtons.Clear();
            _pathTitle = null;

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

            // A scroll host keeps every wrapped settings description reachable even
            // at the minimum window size; the cards live on one canvas inside it.
            _settingsHost = new MScrollPanel();
            _settingsHost.BackColor = Theme.Background;
            page.Controls.Add(_settingsHost);
            _settingsCanvas = new Panel();
            _settingsCanvas.BackColor = Theme.Background;

            _cardAppearance = BuildAppearanceCard();
            _cardBehavior = BuildBehaviorCard();
            _cardData = BuildDataCard();
            _settingsCanvas.Controls.Add(_cardAppearance);
            _settingsCanvas.Controls.Add(_cardBehavior);
            _settingsCanvas.Controls.Add(_cardData);
            _settingsHost.SetView(_settingsCanvas);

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
                // Descriptions wrap and each row is re-measured in LayoutSettingsPage;
                // long explanations used to be cut off after one line with an ellipsis.
                descLabel = Theme.MakeBlock(desc, Theme.Caption, Theme.TextTertiary,
                    padX, titleLabel.Bottom + Theme.S(LabelGap), Theme.S(430));
                card.Controls.Add(descLabel);
            }

            if (right != null) card.Controls.Add(right);
            // Also remember label-only rows (the theme chooser's heading): their
            // text still has to reflow to the card width after a resize.
            SettingRow rowInfo = new SettingRow();
            rowInfo.Card = card;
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
            ReflowSettingsIfVisible();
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
            ReflowSettingsIfVisible();
            ShowStatus(status, MInfoSeverity.Info);
        }

        /// <summary>
        /// Driver-state descriptions change length while the settings page may be
        /// open. Re-flow only once the page has real dimensions; during construction
        /// the first LayoutContent pass will do this instead.
        /// </summary>
        private void ReflowSettingsIfVisible()
        {
            if (_pageSettings != null && _pageSettings.ClientSize.Width > 0 && _shellReady)
                LayoutSettingsPage();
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

            _marketAutoUpdateToggle = new MToggle();
            _marketAutoUpdateToggle.Size = new Size(Theme.S(40), Theme.S(20));
            _marketAutoUpdateToggle.CheckedChanged += delegate
            {
                if (_syncing) return;
                bool requested = _marketAutoUpdateToggle.Checked;
                if (requested && !_settings.AutoUpdateMarketPlugins)
                {
                    string warning = "开启后，CapsLock Lite 会自动下载、校验并信任你已通过插件市场安装的插件新版本，不再逐次确认。\r\n\r\n"
                        + "它不会自动安装新插件，也不会修改手动导入的插件；但新版本代码仍以当前用户权限运行且没有沙箱。\r\n\r\n是否开启自动更新？";
                    if (!MDialog.Confirm(this, "自动更新市场插件", warning, "开启自动更新", "取消", MDialogKind.Warning))
                    {
                        _syncing = true;
                        try { _marketAutoUpdateToggle.Checked = false; }
                        finally { _syncing = false; }
                        return;
                    }
                }
                _settings.AutoUpdateMarketPlugins = requested;
                if (!requested) _marketAutoUpdateQueue = null;
                SaveQuiet();
                if (requested)
                {
                    _marketAutoUpdateAttempted = false;
                    ScheduleMarketAutoUpdateCheck();
                }
            };
            y = AddRow(card, "自动更新市场插件", "仅自动更新从插件市场安装且受信任的插件；开启后无需逐次确认即可信任新版本，不自动安装新插件，也不修改手动导入的插件。", _marketAutoUpdateToggle, y);

            _pathTitle = Theme.MakeLine("配置文件", Theme.BodyStrong, Theme.TextPrimary,
                Theme.S(18), y + Theme.S(RowPadTop), Theme.S(300));
            card.Controls.Add(_pathTitle);

            _configPath = Theme.MakeLine(PathDisplay.Friendly(ConfigStore.DisplayConfigPath),
                Theme.Caption, Theme.TextTertiary, Theme.S(18),
                _pathTitle.Bottom + Theme.S(LabelGap), Theme.S(430));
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
            _dataButtons.Add(open);

            MButton export = new MButton();
            export.Text = "导出…";
            export.Kind = MButtonKind.Secondary;
            export.SetBounds(Theme.S(126), buttonY, Theme.S(72), Theme.S(30));
            export.Click += delegate { ExportSettings(); };
            card.Controls.Add(export);
            _dataButtons.Add(export);

            MButton import = new MButton();
            import.Text = "导入…";
            import.Kind = MButtonKind.Secondary;
            import.SetBounds(Theme.S(206), buttonY, Theme.S(72), Theme.S(30));
            import.Click += delegate { ImportSettings(); };
            card.Controls.Add(import);
            _dataButtons.Add(import);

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
            _dataButtons.Add(copy);

            // The real height comes from LayoutSettingsPage after the rows wrap.
            return card;
        }

        private void RebuildSettingsSection()
        {
            if (_settingsHost == null) return;
            _settingsHost.SuspendLayout();
            try
            {
                _cardAppearance.Visible = _settingsSection == 0;
                _cardBehavior.Visible = _settingsSection == 1;
                _cardData.Visible = _settingsSection == 2;
                LayoutSettingsPage();
            }
            finally
            {
                _settingsHost.ResumeLayout(false);
                if (_settingsCanvas != null) CommitSurfaceFrame(_settingsCanvas);
                CommitSurfaceFrame(_settingsHost);
            }
        }

        /// <summary>Switches the card under the segment tabs.</summary>
        private void SwitchSettingsSection(int section)
        {
            if (section < 0) section = 0;
            if (section == _settingsSection) return;
            _settingsSection = section;
            if (_settingsHost != null) _settingsHost.ScrollToTop();
            RebuildSettingsSection();
        }

        private void LayoutSettingsPage()
        {
            if (_pageSettings == null || _segments == null) return;
            int w = _pageSettings.ClientSize.Width;
            int h = _pageSettings.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            int segWidth = Math.Min(Theme.S(360), Math.Max(Theme.S(240), w / 2));
            _segments.SetBounds(0, 0, segWidth, Theme.S(34));
            int hostTop = Theme.S(46);
            int hostH = Math.Max(Theme.S(80), h - hostTop);
            _settingsHost.SetBounds(0, hostTop, w, hostH);

            MCard card = _settingsSection == 0 ? _cardAppearance
                : _settingsSection == 1 ? _cardBehavior : _cardData;
            if (card == null || _settingsCanvas == null) return;

            // Rows wrap their descriptions, so positions and heights come from a
            // fresh measurement against the real card width on every layout pass.
            ReflowSettingsCards(w);
            // If the card is taller than the viewport, the scroll host will take a
            // gutter from the right. Reflow at that narrower width so line wraps and
            // the scroll extent are measured against the same space.
            int viewW = w;
            if (card.Height > hostH)
            {
                viewW = Math.Max(Theme.S(240), w - Theme.S(MScrollPanel.GutterLogical));
                ReflowSettingsCards(viewW);
            }
            _settingsCanvas.Size = new Size(viewW, card.Height);
        }

        /// <summary>
        /// Lays out one settings row: a single-line title, a wrapped description and
        /// an optional right-hand control. Returns the row's bottom via
        /// <paramref name="y"/> and records the divider that belongs under it.
        /// </summary>
        private void LayoutSettingsRow(SettingRow row, int cardWidth, ref int y, List<int> separators)
        {
            if (row == null || row.Title == null) return;
            int padX = Theme.S(18);
            int textWidth = Math.Max(Theme.S(80), cardWidth - padX * 2);
            bool hasRight = row.Right != null;
            int rightX = padX;
            if (hasRight)
            {
                rightX = Math.Max(padX + Theme.S(80), cardWidth - padX - row.Right.Width);
                textWidth = Math.Max(Theme.S(80), rightX - padX - Theme.S(16));
            }

            int titleTop = y + Theme.S(RowPadTop);
            row.Title.SetBounds(padX, titleTop, textWidth, Theme.LineHeight(row.Title.Font) + 2);
            int rowHeight = Theme.S(RowPadTop) + row.Title.Height + Theme.S(RowPadBottom);
            if (row.Desc != null)
            {
                Theme.FitBlock(row.Desc, textWidth);
                row.Desc.Location = new Point(padX, row.Title.Bottom + Theme.S(LabelGap));
                rowHeight = row.Desc.Bottom + Theme.S(RowPadBottom) - y;
            }
            if (hasRight)
            {
                rowHeight = Math.Max(rowHeight, row.Right.Height + Theme.S(RowPadTop) + Theme.S(RowPadBottom));
                row.Right.Location = new Point(rightX, y + rowHeight / 2 - row.Right.Height / 2);
            }
            row.Y = y;
            row.Height = rowHeight;
            y += rowHeight;
            if (separators != null) separators.Add(y);
        }

        private List<SettingRow> RowsFor(MCard card)
        {
            List<SettingRow> rows = new List<SettingRow>();
            for (int i = 0; i < _rowInfos.Count; i++)
                if (ReferenceEquals(_rowInfos[i].Card, card)) rows.Add(_rowInfos[i]);
            return rows;
        }

        private void ReflowAppearanceCard(int width)
        {
            if (_cardAppearance == null) return;
            int padX = Theme.S(18);
            List<SettingRow> rows = RowsFor(_cardAppearance);
            List<int> separators = new List<int>();
            int y = 0;
            if (rows.Count > 0) LayoutSettingsRow(rows[0], width, ref y, separators);
            if (_themePicker != null)
            {
                _themePicker.SetBounds(padX, y + Theme.S(10),
                    Math.Max(Theme.S(200), width - padX * 2), Theme.S(MThemePicker.LogicalHeight));
                y = _themePicker.Bottom + Theme.S(10);
            }
            for (int i = 1; i < rows.Count; i++) LayoutSettingsRow(rows[i], width, ref y, separators);
            _cardAppearance.ReplaceSeparators(separators);
            _cardAppearance.SetBounds(0, 0, width, Math.Max(Theme.S(40), y));
        }

        private void ReflowBehaviorCard(int width)
        {
            if (_cardBehavior == null) return;
            List<int> separators = new List<int>();
            int y = 0;
            foreach (SettingRow row in _rowInfos)
                if (ReferenceEquals(row.Card, _cardBehavior)) LayoutSettingsRow(row, width, ref y, separators);
            _cardBehavior.ReplaceSeparators(separators);
            _cardBehavior.SetBounds(0, 0, width, Math.Max(Theme.S(40), y));
        }

        private void ReflowDataCard(int width)
        {
            if (_cardData == null) return;
            int padX = Theme.S(18);
            List<int> separators = new List<int>();
            int y = 0;
            foreach (SettingRow row in _rowInfos)
                if (ReferenceEquals(row.Card, _cardData)) LayoutSettingsRow(row, width, ref y, separators);
            if (_pathTitle != null)
            {
                _pathTitle.SetBounds(padX, y + Theme.S(RowPadTop),
                    Math.Max(Theme.S(120), width - padX * 2), Theme.LineHeight(_pathTitle.Font) + 2);
                y = _pathTitle.Bottom + Theme.S(LabelGap);
            }
            if (_configPath != null)
            {
                _configPath.SetBounds(padX, y, Math.Max(Theme.S(120), width - padX * 2),
                    Theme.LineHeight(_configPath.Font) + 2);
                y = _configPath.Bottom + Theme.S(BlockGap);
            }
            int buttonH = 0;
            for (int i = 0; i < _dataButtons.Count; i++)
            {
                Control button = _dataButtons[i];
                button.Location = new Point(button.Left, y);
                buttonH = Math.Max(buttonH, button.Height);
            }
            y += buttonH + Theme.S(16);
            _cardData.ReplaceSeparators(separators);
            _cardData.SetBounds(0, 0, width, Math.Max(Theme.S(40), y));
        }

        private void ReflowSettingsCards(int width)
        {
            ReflowAppearanceCard(width);
            ReflowBehaviorCard(width);
            ReflowDataCard(width);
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
                if (_marketAutoUpdateToggle != null) _marketAutoUpdateToggle.Checked = _settings.AutoUpdateMarketPlugins;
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
                SyncUpdateFrequencyControl();
            }
            finally { _syncing = false; }
        }
    }
}
