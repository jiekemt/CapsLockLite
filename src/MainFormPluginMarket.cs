using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed partial class MainForm
    {
        private PluginMarketService _pluginMarketService;
        private PluginMarketView _pluginMarketView;
        private MarketCatalogResult _pluginMarketCatalog;
        private string _pluginMarketQuery = "";
        private MarketSortField _pluginMarketSortField = MarketSortField.ListedAt;
        private bool _pluginMarketSortDescending = true;
        private bool _pluginMarketShowInstalledOnly;
        private bool _pluginMarketOpen;
        private bool _pluginMarketLoading;
        private bool _pluginMarketBusy;
        private System.Windows.Forms.Timer _marketAutoUpdateTimer;
        private bool _marketAutoUpdateAttempted;
        private bool _marketAutoUpdateRunning;
        private Queue<MarketPluginInfo> _marketAutoUpdateQueue;
        private int _marketAutoUpdateSuccess;
        private int _marketAutoUpdateFailed;

        private PluginMarketService MarketService
        {
            get
            {
                if (_pluginMarketService == null)
                    _pluginMarketService = new PluginMarketService(PluginMarketService.DefaultDataDirectory);
                return _pluginMarketService;
            }
        }

        private void DisposePluginMarketResources()
        {
            if (_marketAutoUpdateTimer != null)
            {
                try { _marketAutoUpdateTimer.Stop(); _marketAutoUpdateTimer.Dispose(); } catch { }
                _marketAutoUpdateTimer = null;
            }
            _marketAutoUpdateQueue = null;
            _marketAutoUpdateRunning = false;
            _pluginMarketService = null;
        }

        private void ClosePluginSecondary()
        {
            if (_pluginMarketOpen) ClosePluginMarket();
            else ClosePluginSettings();
        }

        /// <summary>Called by BuildPluginsPage after a theme/DPI rebuild to restore the market view.</summary>
        private void RestorePluginMarketAfterBuild()
        {
            if (!_pluginMarketOpen || _pluginSettingsScroll == null) return;
            _pluginSettingsTitle.Text = "插件市场";
            _pluginSettingsSubtitle.Text = "来自 GitHub 的已审核插件";
            AttachPluginMarketView();
            SetPluginListVisible(false);
            _pluginSettingsHost.Visible = true;
        }

        private void OpenPluginMarket()
        {
            if (_pluginMarketOpen) return;
            if (_pluginSettingsOpen) ClosePluginSettings();
            if (_pluginSettingsScroll == null) return;
            _pluginMarketOpen = true;
            _pluginSettingsTitle.Text = "插件市场";
            _pluginSettingsSubtitle.Text = "来自 GitHub 的已审核插件";
            AttachPluginMarketView();
            SetPluginListVisible(false);
            _pluginSettingsHost.Visible = true;
            _pluginSettingsHost.BringToFront();
            LayoutPluginSettingsView();
            if (_pluginSettingsBack != null) _pluginSettingsBack.Focus();
            if (!_pluginMarketLoading && !_pluginMarketBusy && !_marketAutoUpdateRunning)
                RequestMarketCatalog(false);
        }

        private void ClosePluginMarket()
        {
            if (!_pluginMarketOpen) return;
            _pluginMarketOpen = false;
            if (_pluginMarketView != null)
            {
                if (_pluginSettingsScroll != null) _pluginSettingsScroll.SetView(null);
                _pluginMarketView.Dispose();
                _pluginMarketView = null;
            }
            if (_pluginSettingsHost != null) _pluginSettingsHost.Visible = false;
            SetPluginListVisible(true);
            if (_pluginList != null) _pluginList.Focus();
        }

        private void AttachPluginMarketView()
        {
            if (_pluginSettingsScroll == null) return;
            if (_pluginMarketView != null)
            {
                _pluginSettingsScroll.SetView(null);
                _pluginMarketView.Dispose();
                _pluginMarketView = null;
            }
            PluginMarketView view = new PluginMarketView();
            view.Query = _pluginMarketQuery;
            view.SortField = _pluginMarketSortField;
            view.SortDescending = _pluginMarketSortDescending;
            view.ShowInstalledOnly = _pluginMarketShowInstalledOnly;
            view.FilterChanged += delegate
            {
                _pluginMarketQuery = view.Query;
                _pluginMarketSortField = view.SortField;
                _pluginMarketSortDescending = view.SortDescending;
                _pluginMarketShowInstalledOnly = view.ShowInstalledOnly;
            };
            view.PageChanged += delegate
            {
                // Web-style paging returns to the top of the results so a click on
                // the pager never leaves the user looking at the previous page's tail.
                if (_pluginSettingsScroll != null) _pluginSettingsScroll.ScrollToTop();
            };
            view.RefreshRequested += delegate { RequestMarketCatalog(true); };
            view.InstallRequested += delegate(object sender, MarketPluginEventArgs args)
            {
                if (args != null) OnMarketInstallRequested(args.Info);
            };
            view.OpenUrlRequested += delegate(string url) { OpenExternalLink(url); };
            view.SetBusy(_pluginMarketBusy);
            _pluginMarketView = view;
            if (_pluginMarketCatalog != null) view.SetCatalog(_pluginMarketCatalog);
            else
            {
                view.SetLoading(_pluginMarketLoading);
            }
            _pluginSettingsScroll.SetView(view);
        }

        private void RequestMarketCatalog(bool forceRefresh)
        {
            if (_pluginMarketLoading || _pluginMarketBusy || _marketAutoUpdateRunning) return;
            _pluginMarketLoading = true;
            if (_pluginMarketView != null) _pluginMarketView.SetLoading(true);
            PluginMarketService service = MarketService;
            // Stale-while-revalidate: on first open show the last saved catalog at once,
            // then let the worker refresh it in the background. The rows stay visible and
            // the refresh button shows 刷新中… until the fresh result arrives.
            if (!forceRefresh && _pluginMarketCatalog == null)
            {
                MarketCatalogResult cached = service.LoadCatalogCached();
                if (cached != null && cached.Success && _pluginMarketView != null)
                {
                    _pluginMarketCatalog = cached;
                    _pluginMarketView.SetCatalog(cached);
                    _pluginMarketView.SetLoading(true);
                    // Icons already cached on disk are applied right away; missing ones
                    // download in parallel and keep the same list interactive.
                    RequestMarketIcons(cached.Plugins);
                }
            }
            Thread worker = new Thread(delegate()
            {
                MarketCatalogResult result = null;
                string error = null;
                try { result = service.LoadCatalog(forceRefresh); }
                catch (Exception ex) { error = ex.Message; }
                PostToUi(delegate { OnMarketCatalogLoaded(result, error); });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.PluginMarket";
            worker.Start();
        }

        private void OnMarketCatalogLoaded(MarketCatalogResult result, string error)
        {
            if (IsDisposed) return;
            _pluginMarketLoading = false;
            if (result == null)
            {
                result = new MarketCatalogResult();
                result.Success = false;
                result.Error = error ?? "读取插件市场失败。";
            }
            if (result.Success)
            {
                _pluginMarketCatalog = result;
            }
            if (_pluginMarketOpen && _pluginMarketView != null)
            {
                _pluginMarketView.SetLoading(false);
                if (result.Success) _pluginMarketView.SetCatalog(result);
                else if (_pluginMarketCatalog != null)
                {
                    _pluginMarketView.SetCatalog(_pluginMarketCatalog);
                    _pluginMarketView.SetNotice("刷新失败，显示缓存：" + result.Error
                        + (string.IsNullOrEmpty(result.Warning) ? "" : "；" + result.Warning), true);
                }
                else _pluginMarketView.SetCatalog(result);
                _pluginMarketView.SetBusy(_pluginMarketBusy);
            }
            if (result.Success)
            {
                if (!string.IsNullOrEmpty(result.Warning) && _pluginMarketOpen)
                    ShowStatus(result.Warning, MInfoSeverity.Warning);
                RequestMarketIcons(result.Plugins);
                QueueAutoUpdatesFromCatalog(result.Plugins);
            }
            else if (!result.Success && !string.IsNullOrEmpty(result.Error))
            {
                ConfigStore.Log("读取插件市场失败：" + result.Error);
            }
        }

        private void RequestMarketIcons(List<MarketPluginInfo> plugins)
        {
            if (plugins == null || plugins.Count == 0) return;
            List<MarketPluginInfo> withIcons = new List<MarketPluginInfo>();
            HashSet<string> uniqueHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plugins.Count; i++)
            {
                MarketPluginInfo info = plugins[i];
                if (info == null || info.Manifest == null || !info.Manifest.HasIcon || string.IsNullOrEmpty(info.IconUrl)) continue;
                // Download each content-addressed icon once, even if several rows share it.
                if (uniqueHashes.Add(info.Manifest.IconSha256 ?? "")) withIcons.Add(info);
            }
            if (withIcons.Count == 0) return;
            PluginMarketService service = MarketService;
            int nextIndex = -1;
            object gate = new object();
            int workerCount = Math.Min(4, withIcons.Count);
            for (int w = 0; w < workerCount; w++)
            {
                Thread worker = new Thread(delegate()
                {
                    while (true)
                    {
                        int index;
                        lock (gate)
                        {
                            nextIndex++;
                            index = nextIndex;
                        }
                        if (index >= withIcons.Count) return;
                        MarketPluginInfo info = withIcons[index];
                        string iconError;
                        byte[] bytes = service.GetIconBytes(info, out iconError);
                        if (bytes == null || bytes.Length == 0) continue;
                        string hash = info.Manifest.IconSha256;
                        byte[] payload = bytes;
                        PostToUi(delegate
                        {
                            if (_pluginMarketOpen && _pluginMarketView != null) _pluginMarketView.SetIcon(hash, payload);
                        });
                    }
                });
                worker.IsBackground = true;
                worker.Name = "CapsLockLite.PluginMarketIcons." + w.ToString(System.Globalization.CultureInfo.InvariantCulture);
                worker.Start();
            }
        }

        private static bool CanMarketInstall(MarketInstallState state)
        {
            return state == MarketInstallState.Available || state == MarketInstallState.UpdateAvailable
                || state == MarketInstallState.Reinstall || state == MarketInstallState.LocalConflict;
        }

        private void OnMarketInstallRequested(MarketPluginInfo info)
        {
            if (info == null || info.Manifest == null || _pluginMarketBusy || _pluginMarketLoading
                || _marketAutoUpdateRunning || !CanMarketInstall(info.State)) return;
            bool isUpdate = info.State == MarketInstallState.UpdateAvailable || info.State == MarketInstallState.Reinstall;
            string title = info.State == MarketInstallState.LocalConflict ? "替换安装插件"
                : (isUpdate ? "更新市场插件" : "安装市场插件");
            string confirmText = info.State == MarketInstallState.LocalConflict ? "替换并信任"
                : (isUpdate ? "更新并信任" : "安装并信任");
            string question = "插件：" + info.Entry.Name + "\r\n"
                + "仓库：" + info.Entry.Repo + "\r\n"
                + "版本：" + info.ReleaseTag + "\r\n"
                + "插件 Id：" + info.Manifest.Id + "\r\n"
                + "源码 SHA-256：" + info.Manifest.SourceSha256 + "\r\n"
                + "最低宿主版本：" + info.Manifest.MinHostVersion + "\r\n\r\n";
            if (info.State == MarketInstallState.LocalConflict)
                question += "本机已经存在同 Id 的手动安装插件。继续会替换它的源文件，但保留插件数据目录和设置。\r\n\r\n";
            else if (isUpdate)
                question += "更新会替换现有插件源文件并重新加载，插件数据目录和设置会保留。\r\n\r\n";
            question += "插件会与 CapsLock Lite 同进程、以当前用户权限运行，没有沙箱。"
                + "只应安装你信任的插件。是否" + (isUpdate ? "更新" : "安装") + "并信任此版本？";
            if (!MDialog.Confirm(this, title, question, confirmText, "取消", MDialogKind.Warning)) return;
            StartMarketInstall(info, false);
        }

        private void StartMarketInstall(MarketPluginInfo info, bool autoUpdate)
        {
            if (_pluginMarketBusy || info == null || info.Manifest == null) return;
            _pluginMarketBusy = true;
            info.State = MarketInstallState.Downloading;
            info.ActionNote = autoUpdate ? "自动更新中…" : "";
            if (_pluginMarketView != null)
            {
                _pluginMarketView.SetBusy(true);
                _pluginMarketView.RefreshStates();
            }
            ShowStatus((autoUpdate ? "正在自动更新插件：" : "正在下载插件：") + info.Entry.Name, MInfoSeverity.Info);
            PluginMarketService service = MarketService;
            Thread worker = new Thread(delegate()
            {
                string error = null;
                string sourcePath = null;
                try { sourcePath = service.DownloadSource(info, out error); }
                catch (Exception ex) { error = ex.Message; }
                string downloaded = sourcePath;
                string failure = error;
                PostToUi(delegate()
                {
                    if (IsDisposed)
                    {
                        if (downloaded != null) service.DiscardDownload(downloaded);
                        return;
                    }
                    if (downloaded == null)
                    {
                        FinishMarketInstall(info, autoUpdate, false, failure ?? "下载失败。");
                        return;
                    }
                    ApplyMarketSource(info, downloaded, autoUpdate);
                });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.PluginMarketDownload";
            worker.Start();
        }

        private void ApplyMarketSource(MarketPluginInfo info, string sourcePath, bool autoUpdate)
        {
            info.State = MarketInstallState.Installing;
            info.ActionNote = autoUpdate ? "自动更新中…" : "";
            if (_pluginMarketView != null) _pluginMarketView.RefreshStates();
            PluginImportResult prepared = null;
            string error = null;
            bool installed = false;
            PauseEngine();
            try
            {
                prepared = PluginRuntime.PrepareMarketImport(sourcePath, info.Manifest.SourceSha256);
                if (prepared == null || !prepared.Imported)
                {
                    error = prepared != null && !string.IsNullOrEmpty(prepared.Error)
                        ? prepared.Error : "插件源码未能通过编译检查。";
                }
                else
                {
                    bool applied = PluginRuntime.ApplyMarketImport(prepared, info.Manifest.Id,
                        info.Manifest.Version, out error);
                    if (applied)
                    {
                        MarketService.RecordInstalled(info);
                        installed = true;
                    }
                    else if (string.IsNullOrEmpty(error)) error = "插件安装失败。";
                }
            }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                try { MarketService.DiscardDownload(sourcePath); } catch { }
                ResumeEngine();
            }
            FinishMarketInstall(info, autoUpdate, installed, error);
        }

        private void FinishMarketInstall(MarketPluginInfo info, bool autoUpdate, bool installed, string error)
        {
            _pluginMarketBusy = false;
            if (installed)
            {
                if (autoUpdate) _marketAutoUpdateSuccess++;
                RefreshPlugins();
                RefreshList();
                RefreshMarketStates();
                if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
                string verb = autoUpdate ? "已自动更新市场插件：" : "插件已安装或更新：";
                ShowStatus(verb + info.Entry.Name, MInfoSeverity.Success);
                ConfigStore.Log(verb + info.Entry.Name + " (" + info.Entry.FullName + " @ " + info.ReleaseTag + ")");
                if (autoUpdate) ContinueAutoUpdateQueue();
                return;
            }
            RefreshMarketStates();
            if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
            ConfigStore.Log("市场插件操作失败：" + info.Entry.Name + " - " + (error ?? "未知错误"));
            if (autoUpdate)
            {
                _marketAutoUpdateFailed++;
                ContinueAutoUpdateQueue();
                return;
            }
            ShowStatus("插件市场操作失败：" + info.Entry.Name, MInfoSeverity.Error);
            MDialog.Tell(this, "插件市场",
                "未能安装或更新“" + info.Entry.Name + "”。\r\n\r\n"
                + (string.IsNullOrEmpty(error) ? "未知错误。" : error)
                + "\r\n\r\n已保留原有插件（如果存在）。", MDialogKind.Warning);
        }

        private void RefreshMarketStates()
        {
            if (_pluginMarketCatalog != null && _pluginMarketCatalog.Plugins != null)
            {
                MarketService.RefreshStates(_pluginMarketCatalog.Plugins, PluginRuntime.SnapshotPlugins());
            }
            if (_pluginMarketView != null) _pluginMarketView.RefreshStates();
        }

        /// <summary>Called from MainFormShown after startup work completes.</summary>
        private void ScheduleMarketAutoUpdateCheck()
        {
            if (!_settings.AutoUpdateMarketPlugins || _marketAutoUpdateAttempted) return;
            if (_marketAutoUpdateTimer == null)
            {
                _marketAutoUpdateTimer = new System.Windows.Forms.Timer();
                _marketAutoUpdateTimer.Interval = 5000;
                _marketAutoUpdateTimer.Tick += delegate
                {
                    _marketAutoUpdateTimer.Stop();
                    if (!_settings.AutoUpdateMarketPlugins) return;
                    if (_pluginMarketLoading || _pluginMarketBusy || _marketAutoUpdateRunning)
                    {
                        _marketAutoUpdateTimer.Start();
                        return;
                    }
                    _marketAutoUpdateAttempted = true;
                    StartMarketAutoUpdateCheck();
                };
            }
            _marketAutoUpdateTimer.Stop();
            _marketAutoUpdateTimer.Start();
        }

        private void StartMarketAutoUpdateCheck()
        {
            if (!_settings.AutoUpdateMarketPlugins) return;
            PluginMarketService service = MarketService;
            Thread worker = new Thread(delegate()
            {
                MarketCatalogResult result = null;
                string error = null;
                try { result = service.CheckInstalledUpdates(false); }
                catch (Exception ex) { error = ex.Message; }
                PostToUi(delegate { OnMarketAutoUpdateChecked(result, error); });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.PluginMarketAutoUpdate";
            worker.Start();
        }

        private void OnMarketAutoUpdateChecked(MarketCatalogResult result, string error)
        {
            if (IsDisposed) return;
            if (error != null || result == null || !result.Success)
            {
                ConfigStore.Log("市场插件自动更新检查失败：" + (error ?? (result != null ? result.Error : "未知错误")));
                return;
            }
            if (!_settings.AutoUpdateMarketPlugins) return;
            if (!string.IsNullOrEmpty(result.Warning)) ConfigStore.Log("市场插件自动更新检查提示：" + result.Warning);
            if (result.Plugins == null || result.Plugins.Count == 0) return;
            if (_pluginMarketLoading || _pluginMarketBusy)
            {
                _marketAutoUpdateAttempted = false;
                ScheduleMarketAutoUpdateCheck();
                return;
            }
            _marketAutoUpdateQueue = new Queue<MarketPluginInfo>(result.Plugins);
            _marketAutoUpdateRunning = true;
            _marketAutoUpdateSuccess = 0;
            _marketAutoUpdateFailed = 0;
            ShowStatus("正在自动更新 " + result.Plugins.Count + " 个市场插件…", MInfoSeverity.Info);
            ContinueAutoUpdateQueue();
        }

        private void QueueAutoUpdatesFromCatalog(List<MarketPluginInfo> plugins)
        {
            if (!_settings.AutoUpdateMarketPlugins || plugins == null || _marketAutoUpdateRunning
                || _pluginMarketBusy || _pluginMarketLoading) return;
            List<MarketPluginInfo> updates = new List<MarketPluginInfo>();
            for (int i = 0; i < plugins.Count; i++)
            {
                MarketPluginInfo info = plugins[i];
                if (info == null || info.Manifest == null || info.State != MarketInstallState.UpdateAvailable) continue;
                MarketInstallRecord record = MarketService.GetInstallRecord(info.Manifest.Id);
                if (record == null || !string.Equals(record.Repo, info.Entry.FullName, StringComparison.OrdinalIgnoreCase)) continue;
                updates.Add(info);
            }
            if (updates.Count == 0) return;
            _marketAutoUpdateQueue = new Queue<MarketPluginInfo>(updates);
            _marketAutoUpdateRunning = true;
            _marketAutoUpdateSuccess = 0;
            _marketAutoUpdateFailed = 0;
            ShowStatus("正在自动更新 " + updates.Count + " 个市场插件…", MInfoSeverity.Info);
            ContinueAutoUpdateQueue();
        }

        private void ContinueAutoUpdateQueue()
        {
            if (!_settings.AutoUpdateMarketPlugins)
            {
                _marketAutoUpdateQueue = null;
                _marketAutoUpdateRunning = false;
                if (_pluginMarketView != null) _pluginMarketView.SetBusy(_pluginMarketBusy);
                return;
            }
            if (_marketAutoUpdateQueue == null)
            {
                _marketAutoUpdateRunning = false;
                return;
            }
            if (_pluginMarketBusy || _pluginMarketLoading) return;
            while (_marketAutoUpdateQueue.Count > 0)
            {
                MarketPluginInfo info = _marketAutoUpdateQueue.Dequeue();
                MarketService.RefreshStates(new List<MarketPluginInfo> { info }, PluginRuntime.SnapshotPlugins());
                if (info.State != MarketInstallState.UpdateAvailable) continue;
                StartMarketInstall(info, true);
                return;
            }
            _marketAutoUpdateRunning = false;
            if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
            RefreshMarketStates();
            if (_marketAutoUpdateSuccess > 0 || _marketAutoUpdateFailed > 0)
            {
                string message = "市场插件自动更新完成：成功 " + _marketAutoUpdateSuccess
                    + " 个，失败 " + _marketAutoUpdateFailed + " 个";
                if (_marketAutoUpdateFailed > 0) message += "（详见错误日志）";
                ShowStatus(message, _marketAutoUpdateFailed == 0 ? MInfoSeverity.Success : MInfoSeverity.Warning);
            }
        }
    }
}
