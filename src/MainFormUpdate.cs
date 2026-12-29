using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed partial class MainForm
    {
        private MFooterVersionLabel _versionLabel;
        private MUpdateBadge _updateBadge;
        private MButton _updateCheckButton;
        private MComboBox _updateFrequencyCombo;
        private ToolTip _updateToolTip;
        private System.Windows.Forms.Timer _autoUpdateTimer;
        private UpdateRelease _updateRelease;
        private bool _updateAvailable;
        private bool _updateChecking;
        private bool _updateBusy;
        private int _updatePercent;
        private bool _autoUpdateCheckAttempted;

        // ---- sidebar widgets ----------------------------------------------

        private void BuildUpdateSidebarControls()
        {
            _versionLabel = new MFooterVersionLabel();
            _versionLabel.Text = AppInfo.VersionText;
            _versionLabel.Name = "versionLabel";
            _versionLabel.AccessibleName = "当前版本 " + AppInfo.VersionText;
            _sidebar.Controls.Add(_versionLabel);

            _updateBadge = new MUpdateBadge();
            _updateBadge.Visible = false;
            _updateBadge.AccessibleName = "发现新版本";
            _updateBadge.Click += delegate { UpdateBadgeClicked(); };
            _sidebar.Controls.Add(_updateBadge);

            if (_updateToolTip != null) { try { _updateToolTip.RemoveAll(); } catch { } }
            else _updateToolTip = new ToolTip();
            RefreshUpdateUi();
        }

        /// <summary>Developer screenshot hook: shows the sidebar as if v1.32.0 were available.</summary>
        internal void DemoUpdateState()
        {
            if (_autoUpdateTimer != null) _autoUpdateTimer.Stop();
            _autoUpdateCheckAttempted = true;
            _updateChecking = false;
            _updateBusy = false;
            UpdateRelease release = new UpdateRelease();
            release.Tag = "v1.32.0";
            release.VersionText = "1.32.0";
            release.Name = "CapsLock Lite 1.32.0";
            release.Notes = "## CapsLock Lite 1.32.0\n\n- 侧栏与关于页更新提示\n- 支持作者链接";
            release.Summary = "自动更新、新版关于页与更新提示";
            release.HtmlUrl = UpdateService.GitHubReleasePage + "v1.32.0";
            UpdateSource source = new UpdateSource();
            source.Id = UpdateSourceIds.Gitee;
            source.ZipName = "CapsLockLite-v1.32.0-win64.zip";
            source.ZipUrl = "https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.32.0/CapsLockLite-v1.32.0-win64.zip";
            source.SumsUrl = "https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.32.0/SHA256SUMS.txt";
            release.Sources.Add(source);
            _updateRelease = release;
            _updateAvailable = true;
            RefreshUpdateUi();
        }

        private void DisposeUpdateResources()
        {
            if (_autoUpdateTimer != null)
            {
                try { _autoUpdateTimer.Stop(); _autoUpdateTimer.Dispose(); } catch { }
                _autoUpdateTimer = null;
            }
            if (_updateToolTip != null)
            {
                try { _updateToolTip.Dispose(); } catch { }
                _updateToolTip = null;
            }
            if (_aboutToolTip != null)
            {
                try { _aboutToolTip.Dispose(); } catch { }
                _aboutToolTip = null;
            }
        }

        /// <summary>Single refresh point for every update-related widget state.</summary>
        private void RefreshUpdateUi()
        {
            bool hasUpdate = _updateAvailable && _updateRelease != null;
            string versionText = hasUpdate ? _updateRelease.VersionText : "";
            string progressSuffix = _updatePercent > 0 && _updatePercent < 100 ? " " + _updatePercent.ToString() + "%" : "";

            if (_updateBadge != null)
            {
                _updateBadge.Visible = hasUpdate;
                if (hasUpdate)
                {
                    _updateBadge.SetState(versionText, _updateBusy, _updatePercent);
                    if (_updateToolTip != null)
                    {
                        string tip = _updateBusy
                            ? (_updatePercent > 0 && _updatePercent < 100
                                ? "正在下载新版本 v" + versionText + "：" + _updatePercent.ToString() + "%"
                                : "正在下载新版本 v" + versionText)
                            : "发现新版本 v" + versionText + "，点击下载并安装";
                        _updateToolTip.SetToolTip(_updateBadge, tip);
                    }
                }
                else
                {
                    _updateBadge.SetState("", false, 0);
                    if (_updateToolTip != null) _updateToolTip.SetToolTip(_updateBadge, "");
                }
            }

            if (_updateCheckButton != null)
            {
                if (_updateChecking)
                {
                    _updateCheckButton.Text = "正在检查…";
                    _updateCheckButton.Enabled = false;
                }
                else if (_updateBusy)
                {
                    _updateCheckButton.Text = "正在更新" + progressSuffix + "…";
                    _updateCheckButton.Enabled = false;
                }
                else
                {
                    _updateCheckButton.Text = "检查更新";
                    _updateCheckButton.Enabled = true;
                }
                _updateCheckButton.AccessibleName = _updateCheckButton.Text;
                if (_updateToolTip != null)
                    _updateToolTip.SetToolTip(_updateCheckButton,
                        _updateCheckButton.Enabled ? "立即检查新版本，结果显示在通知栏" : _updateCheckButton.Text);
            }

            if (_aboutUpdatePill != null)
            {
                string pillText;
                MInfoSeverity pillSeverity;
                if (_updateChecking)
                {
                    pillText = "正在检查更新…";
                    pillSeverity = MInfoSeverity.Info;
                }
                else if (_updateBusy)
                {
                    pillText = "正在更新" + progressSuffix + "…";
                    pillSeverity = MInfoSeverity.Info;
                }
                else if (hasUpdate)
                {
                    pillText = "发现新版本 v" + versionText;
                    pillSeverity = MInfoSeverity.Success;
                }
                else
                {
                    pillText = "已是最新版本 " + AppInfo.VersionText;
                    pillSeverity = MInfoSeverity.Success;
                }
                _aboutUpdatePill.SetStatus(pillText, pillSeverity);
                PositionAboutUpdatePill();
            }

            if (_aboutNoticeTitle != null && _aboutNoticeDetail != null && _aboutUpdateInstallButton != null)
            {
                if (hasUpdate)
                {
                    _aboutNoticeTitle.Text = "发现新版本 v" + versionText;
                    // Hand-authored summary from the release's update.json asset only;
                    // never synthesised from the Release body.
                    string summary = (_updateRelease.Summary ?? "").Trim();
                    if (string.IsNullOrEmpty(summary)) summary = "点击右侧按钮下载并安装此版本。";
                    _aboutNoticeDetail.Text = summary;
                    if (_aboutToolTip != null) _aboutToolTip.SetToolTip(_aboutNoticeDetail, summary);
                    if (_aboutNoticeDot != null) _aboutNoticeDot.Visible = true;
                    if (_aboutNoticeInfo != null) _aboutNoticeInfo.Visible = false;
                    _aboutUpdateInstallButton.Visible = true;
                    _aboutUpdateInstallButton.Enabled = !_updateBusy && !_updateChecking;
                    _aboutUpdateInstallButton.Text = _updateBusy
                        ? "正在下载" + progressSuffix + "…"
                        : "更新到 v" + versionText;
                }
                else
                {
                    _aboutNoticeTitle.Text = "有新版本时会在这里提示";
                    _aboutNoticeDetail.Text = "侧栏版本号右侧也会出现绿色气泡，点击即可更新。";
                    if (_aboutNoticeDot != null) _aboutNoticeDot.Visible = false;
                    if (_aboutNoticeInfo != null) _aboutNoticeInfo.Visible = true;
                    _aboutUpdateInstallButton.Visible = false;
                    if (_aboutToolTip != null) _aboutToolTip.SetToolTip(_aboutNoticeDetail, "");
                }
                LayoutAboutNoticeWell();
            }

            if (_sidebar != null && _shellReady) PositionSidebarFooter();
        }

        // ---- settings row --------------------------------------------------

        private static int UpdateFrequencyIndex(string value)
        {
            string normalized = UpdateFrequency.Normalize(value);
            if (normalized == UpdateFrequency.Weekly) return 1;
            if (normalized == UpdateFrequency.Never) return 2;
            return 0;
        }

        private static string UpdateFrequencyFromIndex(int index)
        {
            if (index == 1) return UpdateFrequency.Weekly;
            if (index == 2) return UpdateFrequency.Never;
            return UpdateFrequency.Every;
        }

        private void SyncUpdateFrequencyControl()
        {
            if (_updateFrequencyCombo != null)
                _updateFrequencyCombo.SelectedIndex = UpdateFrequencyIndex(_settings.UpdateFrequency);
        }

        private void OnUpdateFrequencyChanged()
        {
            if (_autoUpdateTimer != null) _autoUpdateTimer.Stop();
            if (_autoUpdateCheckAttempted) return;
            if (!UpdateService.ShouldCheckNow(_settings.UpdateFrequency, _settings.LastUpdateCheckUnix, UpdateService.UnixNow())) return;
            ScheduleUpdateCheckTimer();
        }

        // ---- checking ------------------------------------------------------

        private void ScheduleStartupUpdateCheck()
        {
            SelfUpdater.CleanupStaleTemporary();
            if (_autoUpdateCheckAttempted) return;
            if (!UpdateService.ShouldCheckNow(_settings.UpdateFrequency, _settings.LastUpdateCheckUnix, UpdateService.UnixNow())) return;
            ScheduleUpdateCheckTimer();
        }

        private void ScheduleUpdateCheckTimer()
        {
            if (_autoUpdateTimer == null)
            {
                _autoUpdateTimer = new System.Windows.Forms.Timer();
                _autoUpdateTimer.Interval = 2000;
                _autoUpdateTimer.Tick += delegate
                {
                    _autoUpdateTimer.Stop();
                    if (IsDisposed || _updateChecking || _updateBusy) return;
                    StartUpdateCheck(false);
                };
            }
            _autoUpdateTimer.Stop();
            _autoUpdateTimer.Start();
        }

        private void UpdateBadgeClicked()
        {
            if (_updateChecking || _updateBusy) return;
            if (_updateAvailable && _updateRelease != null) BeginUpdateInstall();
        }

        private void StartUpdateCheck(bool manual)
        {
            if (IsDisposed || _updateChecking || _updateBusy) return;
            if (!manual) _autoUpdateCheckAttempted = true;
            _updateChecking = true;
            RefreshUpdateUi();
            if (manual) ShowStatus("正在检查更新…", MInfoSeverity.Info);
            Thread worker = new Thread(delegate()
            {
                UpdateCheckResult result = null;
                string error = null;
                try { result = UpdateService.CheckLatest(); }
                catch (Exception ex) { error = ex.Message; }
                PostToUi(delegate { OnUpdateCheckFinished(result, error, manual); });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.UpdateCheck";
            worker.Start();
        }

        private void OnUpdateCheckFinished(UpdateCheckResult result, string error, bool manual)
        {
            _updateChecking = false;
            if (IsDisposed) return;
            string failure = error;
            if (failure == null && (result == null || !result.Success))
                failure = result == null ? "未知错误" : result.Error;
            if (failure != null)
            {
                RefreshUpdateUi();
                if (manual)
                {
                    ShowStatus("检查更新失败：" + failure, MInfoSeverity.Error);
                }
                else
                {
                    try { ConfigStore.Log("自动检查更新失败：" + failure); } catch { }
                }
                return;
            }

            if (!string.IsNullOrEmpty(result.PartialError))
            {
                try { ConfigStore.Log("更新检查部分失败：" + result.PartialError); } catch { }
            }
            _settings.LastUpdateCheckUnix = UpdateService.UnixNow();
            SaveQuiet();
            if (result.UpdateAvailable && result.Release != null)
            {
                _updateRelease = result.Release;
                _updateAvailable = true;
                RefreshUpdateUi();
                ShowStatus("发现新版本 v" + result.Release.VersionText + "，可在关于页或侧栏气泡中更新", MInfoSeverity.Success);
            }
            else
            {
                _updateRelease = null;
                _updateAvailable = false;
                RefreshUpdateUi();
                if (manual)
                {
                    ShowStatus("当前已是最新版本（v" + AppInfo.Version + "）", MInfoSeverity.Info);
                }
            }
        }

        // ---- download & apply ---------------------------------------------

        private static string TrimNotes(string notes, int maxChars)
        {
            if (string.IsNullOrEmpty(notes)) return "";
            string text = notes.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (text.Length > maxChars)
            {
                text = text.Substring(0, maxChars).TrimEnd();
                text += "\n…（完整说明见发布页）";
            }
            return text;
        }

        private void OpenReleasePage(UpdateRelease release)
        {
            string url = null;
            if (release != null && !string.IsNullOrEmpty(release.Tag))
                url = UpdateService.GiteeReleasePage + Uri.EscapeDataString(release.Tag);
            if (string.IsNullOrEmpty(url) && release != null) url = release.HtmlUrl;
            if (string.IsNullOrEmpty(url)) url = "https://gitee.com/jiekemt/CapsLockLite/releases";
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = url;
                info.UseShellExecute = true;
                Process.Start(info);
            }
            catch (Exception ex) { ShowStatus("无法打开发布页：" + ex.Message, MInfoSeverity.Error); }
        }

        private void BeginUpdateInstall()
        {
            if (_updateChecking || _updateBusy || !_updateAvailable || _updateRelease == null) return;
            string targetDir = Path.GetDirectoryName(Application.ExecutablePath);
            string writeError;
            if (!SelfUpdater.CanWriteInstallDirectory(targetDir, out writeError))
            {
                string message = "发现新版本 v" + _updateRelease.VersionText + "，但当前安装目录无法写入：\r\n"
                    + (writeError ?? "未知原因")
                    + "\r\n\r\n是否打开发布页手动下载并解压？";
                if (MDialog.Confirm(this, "需要手动更新", message, "打开发布页", "取消", MDialogKind.Info))
                    OpenReleasePage(_updateRelease);
                return;
            }
            string notes = TrimNotes(_updateRelease.Notes, 800);
            string confirm = "发现新版本 v" + _updateRelease.VersionText + "（当前版本 v" + AppInfo.Version + "）。"
                + (notes.Length > 0 ? "\r\n\r\n更新说明：\r\n" + notes : "")
                + "\r\n\r\n将下载安装包并校验 SHA-256，完成后程序会自动退出、替换安装目录中的主程序与分发包内全部随包文件并重新启动。"
                + "本机配置与已导入插件不受影响。\r\n\r\n是否继续？";
            if (!MDialog.Confirm(this, "更新到 v" + _updateRelease.VersionText, confirm, "下载并更新", "取消", MDialogKind.Question))
                return;
            UpdateRelease release = _updateRelease;
            _updateBusy = true;
            _updatePercent = 0;
            RefreshUpdateUi();
            ShowStatus("正在下载更新…", MInfoSeverity.Info);
            Thread worker = new Thread(delegate()
            {
                UpdateStageResult stage = null;
                string error = null;
                try
                {
                    stage = UpdateService.DownloadAndStage(release, delegate(int percent)
                    {
                        if (percent < 0) return;
                        PostToUi(delegate
                        {
                            if (!_updateBusy) return;
                            _updatePercent = percent;
                            RefreshUpdateUi();
                        });
                    });
                }
                catch (Exception ex) { error = ex.Message; }
                PostToUi(delegate { OnUpdateDownloadFinished(release, stage, error); });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.UpdateDownload";
            worker.Start();
        }

        private void OnUpdateDownloadFinished(UpdateRelease release, UpdateStageResult stage, string error)
        {
            if (IsDisposed) return;
            _updateBusy = false;
            _updatePercent = 0;
            RefreshUpdateUi();
            if (error != null || stage == null || !stage.Success)
            {
                string detail = error ?? (stage != null ? stage.Error : "未知错误");
                ShowStatus("下载更新失败：" + detail, MInfoSeverity.Error);
                MDialog.Tell(this, "更新失败",
                    "无法下载或校验新版本：\r\n\r\n" + detail + "\r\n\r\n可以稍后重试，或打开发布页手动下载。",
                    MDialogKind.Warning);
                return;
            }
            string ask = "新版本 v" + release.VersionText + " 已下载并校验完成。\r\n\r\n程序将退出并自动替换安装目录 "
                + System.IO.Path.GetDirectoryName(Application.ExecutablePath)
                + " 中分发包内的全部随包文件（包括主程序、README、PLUGIN.md、示例插件、interception.dll 与校验文件等）。"
                + "\r\n\r\n本机配置与已导入插件不受影响。是否现在重启并完成更新？";
            if (!MDialog.Confirm(this, "重启并完成更新", ask, "立即更新", "稍后", MDialogKind.Question))
            {
                ShowStatus("更新包已下载并校验，可稍后再次点击「更新到 v" + release.VersionText + "」或侧栏气泡更新。", MInfoSeverity.Info);
                return;
            }
            string launchError;
            if (!SelfUpdater.Launch(stage, release.VersionText, out launchError))
            {
                ShowStatus("无法启动更新：" + launchError, MInfoSeverity.Error);
                MDialog.Tell(this, "更新失败", launchError, MDialogKind.Warning);
                return;
            }
            // Exit without waiting for a possibly pending startup-task elevation;
            // the helper only needs this process to disappear.
            _exiting = true;
            StopRunningMacros();
            ReleaseAllHolds();
            if (_tray != null) _tray.Visible = false;
            Close();
        }
    }
}
