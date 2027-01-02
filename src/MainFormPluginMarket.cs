using System;
using System.Drawing;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed partial class MainForm
    {
        private PluginMarketService _pluginMarketService;
        private PluginMarketView _pluginMarketView;
        private PluginPopupWindow _pluginMarketWindow;

        /// <summary>Owner for dialogs raised from the market: the popup while it is open.</summary>
        private Form MarketDialogOwner
        {
            get
            {
                return _pluginMarketWindow != null && !_pluginMarketWindow.IsDisposed
                    ? (Form)_pluginMarketWindow : this;
            }
        }
        private MarketCatalogResult _pluginMarketCatalog;
        private string _pluginMarketQuery = "";
        private MarketSortField _pluginMarketSortField = MarketSortField.ListedAt;
        private bool _pluginMarketSortDescending = true;
        private bool _pluginMarketShowInstalledOnly;
        private bool _pluginMarketOpen;
        private bool _pluginMarketLoading;
        private bool _pluginMarketBusy;
        private bool _pluginMarketRefreshPending;
        private System.Windows.Forms.Timer _marketAutoUpdateTimer;
        private bool _marketAutoUpdateAttempted;
        private enum MarketBatchMode { None, Automatic, ManualAll }
        private MarketBatchMode _marketBatchMode;
        private Queue<MarketPluginInfo> _marketBatchQueue;
        private int _marketBatchSuccess;
        private int _marketBatchFailed;
        private List<string> _marketBatchErrors;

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
            _marketBatchQueue = null;
            _marketBatchMode = MarketBatchMode.None;
            _marketBatchErrors = null;
            _pluginMarketService = null;
        }

        private void OpenPluginMarket()
        {
            if (_pluginMarketOpen) return;
            if (_pluginSettingsOpen) ClosePluginSettings();
            if (_pluginList == null) return;
            // The market is its own owned popup window: the plugin page (list and
            // toolbar) is left untouched and the popup is created and shown fresh,
            // instead of swapping views inside the already visible page.
            PluginPopupWindow window = new PluginPopupWindow(this, "插件市场", "官方定时同步的已审核插件");
            ApplyPluginPopupSize(window, _settings.MarketWindowWidth, _settings.MarketWindowHeight);
            _pluginMarketWindow = window;
            _pluginMarketOpen = true;
            _pluginMarketRefreshPending = false;
            try
            {
                AttachPluginMarketView(window.ScrollHost);
                if (!_pluginMarketLoading)
                {
                    if (!_pluginMarketBusy && _marketBatchMode == MarketBatchMode.None) RequestMarketCatalog();
                    else _pluginMarketRefreshPending = true;
                }
                window.ShowDialog(this);
            }
            finally
            {
                _pluginMarketRefreshPending = false;
                RememberPluginPopupSize(window, true);
                _pluginMarketOpen = false;
                _pluginMarketWindow = null;
                PluginMarketView view = _pluginMarketView;
                _pluginMarketView = null;
                if (view != null)
                {
                    if (!window.IsDisposed) window.ScrollHost.SetView(null);
                    view.Dispose();
                }
                if (!window.IsDisposed) window.Dispose();
                if (_pluginList != null && !_pluginList.IsDisposed) _pluginList.Focus();
            }
        }

        private void ClosePluginMarket()
        {
            if (!_pluginMarketOpen) return;
            PluginPopupWindow window = _pluginMarketWindow;
            if (window != null && !window.IsDisposed)
            {
                window.Close();
                return;
            }
            _pluginMarketOpen = false;
        }

        private void AttachPluginMarketView(MScrollPanel scroll)
        {
            if (scroll == null) return;
            if (_pluginMarketView != null)
            {
                scroll.SetView(null);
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
                if (_pluginMarketWindow != null && !_pluginMarketWindow.IsDisposed)
                    _pluginMarketWindow.ScrollHost.ScrollToTop();
            };
            view.UpdateAllRequested += delegate { OnMarketUpdateAllRequested(); };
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
            scroll.SetView(view);
        }

        private void RequestMarketCatalog()
        {
            if (_pluginMarketLoading || _pluginMarketBusy || _marketBatchMode != MarketBatchMode.None) return;
            _pluginMarketLoading = true;
            if (_pluginMarketView != null) _pluginMarketView.SetLoading(true);
            PluginMarketService service = MarketService;
            // Stale-while-revalidate: show the last saved catalog at once, then let the
            // worker confirm the registry against the network in the background. Every
            // time the market opens it performs this refresh; there is no manual button.
            if (_pluginMarketCatalog == null)
            {
                MarketCatalogResult cached = service.LoadCatalogCached();
                if (cached != null && cached.Success && _pluginMarketView != null)
                {
                    _pluginMarketCatalog = cached;
                    _pluginMarketView.SetCatalog(cached);
                    _pluginMarketView.SetLoading(true);
                }
            }
            Thread worker = new Thread(delegate()
            {
                MarketCatalogResult result = null;
                string error = null;
                try { result = service.LoadCatalog(true); }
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
                if (result.Refreshed && _pluginMarketOpen && _pluginMarketWindow != null
                    && !_pluginMarketWindow.IsDisposed)
                    _pluginMarketWindow.ShowToast("市场清单已刷新", MInfoSeverity.Success);
                if (!string.IsNullOrEmpty(result.Warning) && _pluginMarketOpen)
                    ShowStatus(result.Warning, MInfoSeverity.Warning);
                QueueAutoUpdatesFromCatalog(result.Plugins);
            }
            else if (!result.Success && !string.IsNullOrEmpty(result.Error))
            {
                ConfigStore.Log("读取插件市场失败：" + result.Error);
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
                || _marketBatchMode != MarketBatchMode.None || !CanMarketInstall(info.State)) return;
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
            foreach (PluginStatus local in PluginRuntime.SnapshotPlugins())
            {
                if (local == null || !local.IsLoaded) continue;
                if (string.Equals(local.Id, info.Manifest.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (!PluginNameRules.SameName(local.Name, info.Entry.Name)) continue;
                question += "注意：本机已有同名插件「" + local.Name + "」（插件 Id：" + local.Id
                    + "）。安装后将共存，请按插件 Id 区分。\r\n\r\n";
                break;
            }
            if (info.State == MarketInstallState.LocalConflict)
                question += "本机已经存在同 Id 的手动安装插件。继续会替换它的源文件，但保留插件数据目录和设置。\r\n\r\n";
            else if (isUpdate)
                question += "更新会替换现有插件源文件并重新加载，插件数据目录和设置会保留。\r\n\r\n";
            question += "插件会与 CapsLock Lite 同进程、以当前用户权限运行，没有沙箱。"
                + "只应安装你信任的插件。是否" + (isUpdate ? "更新" : "安装") + "并信任此版本？";
            if (!MDialog.Confirm(MarketDialogOwner, title, question, confirmText, "取消", MDialogKind.Warning)) return;
            StartMarketInstall(info, MarketBatchMode.None);
        }

        private void StartMarketInstall(MarketPluginInfo info, MarketBatchMode mode)
        {
            if (_pluginMarketBusy || info == null || info.Manifest == null) return;
            bool batch = mode != MarketBatchMode.None;
            bool autoUpdate = mode == MarketBatchMode.Automatic;
            _pluginMarketBusy = true;
            info.State = MarketInstallState.Downloading;
            info.ActionNote = autoUpdate ? "自动更新中…" : (batch ? "更新中…" : "");
            if (_pluginMarketView != null)
            {
                _pluginMarketView.SetBusy(true);
                _pluginMarketView.RefreshStates();
            }
            ShowStatus((autoUpdate ? "正在自动更新插件：" : (batch ? "正在更新插件：" : "正在下载插件："))
                + info.Entry.Name, MInfoSeverity.Info);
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
                        FinishMarketInstall(info, mode, false, failure ?? "下载失败。");
                        return;
                    }
                    ApplyMarketSource(info, downloaded, mode);
                });
            });
            worker.IsBackground = true;
            worker.Name = "CapsLockLite.PluginMarketDownload";
            worker.Start();
        }

        private void ApplyMarketSource(MarketPluginInfo info, string sourcePath, MarketBatchMode mode)
        {
            info.State = MarketInstallState.Installing;
            info.ActionNote = mode == MarketBatchMode.Automatic ? "自动更新中…"
                : (mode == MarketBatchMode.ManualAll ? "更新中…" : "");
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
            FinishMarketInstall(info, mode, installed, error);
        }

        private void FinishMarketInstall(MarketPluginInfo info, MarketBatchMode mode, bool installed, string error)
        {
            bool autoUpdate = mode == MarketBatchMode.Automatic;
            bool manualBatch = mode == MarketBatchMode.ManualAll;
            bool batch = mode != MarketBatchMode.None;
            _pluginMarketBusy = false;
            if (installed)
            {
                if (batch) _marketBatchSuccess++;
                RefreshPlugins();
                RefreshList();
                RefreshMarketStates();
                if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
                string verb = autoUpdate ? "已自动更新市场插件："
                    : (manualBatch ? "已更新市场插件：" : "插件已安装或更新：");
                ShowStatus(verb + info.Entry.Name, MInfoSeverity.Success);
                ConfigStore.Log(verb + info.Entry.Name + " (" + info.Entry.FullName + " @ " + info.ReleaseTag + ")");
                if (batch) ContinueMarketBatch();
                else RequestDeferredMarketRefresh();
                return;
            }
            RefreshMarketStates();
            if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
            ConfigStore.Log("市场插件操作失败：" + info.Entry.Name + " - " + (error ?? "未知错误"));
            if (batch)
            {
                _marketBatchFailed++;
                if (manualBatch)
                {
                    string name = info.Entry != null ? info.Entry.Name
                        : (info.Manifest != null ? info.Manifest.Id : "插件");
                    if (_marketBatchErrors != null)
                        _marketBatchErrors.Add(name + "：" + (string.IsNullOrEmpty(error) ? "未知错误" : error));
                }
                ContinueMarketBatch();
                return;
            }
            RequestDeferredMarketRefresh();
            ShowStatus("插件市场操作失败：" + info.Entry.Name, MInfoSeverity.Error);
            MDialog.Tell(MarketDialogOwner, "插件市场",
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

        /// <summary>One confirmation for the whole batch, then sequential update-and-trust.</summary>
        private void OnMarketUpdateAllRequested()
        {
            if (_pluginMarketBusy || _pluginMarketLoading || _marketBatchMode != MarketBatchMode.None
                || _pluginMarketCatalog == null || _pluginMarketCatalog.Plugins == null) return;
            MarketService.RefreshStates(_pluginMarketCatalog.Plugins, PluginRuntime.SnapshotPlugins());
            if (_pluginMarketView != null) _pluginMarketView.RefreshStates();
            List<MarketPluginInfo> updates = PluginMarketView.CollectPendingUpdates(_pluginMarketCatalog.Plugins);
            if (updates.Count == 0) return;

            StringBuilder list = new StringBuilder();
            int shown = Math.Min(updates.Count, 10);
            for (int i = 0; i < shown; i++)
            {
                MarketPluginInfo info = updates[i];
                MarketInstallRecord record = MarketService.GetInstallRecord(info.Manifest.Id);
                string current = record != null && !string.IsNullOrEmpty(record.Version) ? record.Version : "?";
                string name = info.Entry != null ? info.Entry.Name
                    : (!string.IsNullOrEmpty(info.Manifest.Name) ? info.Manifest.Name : info.Manifest.Id);
                list.Append("· ").Append(name).Append("  v").Append(current)
                    .Append(" → v").Append(info.Manifest.Version).Append("\r\n");
            }
            if (updates.Count > shown)
                list.Append("……另有 ").Append(updates.Count - shown).Append(" 个插件\r\n");

            string question = "将更新并信任以下 " + updates.Count + " 个插件：\r\n\r\n"
                + list.ToString() + "\r\n"
                + "更新会替换现有插件源文件并重新加载，插件数据目录和设置会保留。\r\n\r\n"
                + "插件会与 CapsLock Lite 同进程、以当前用户权限运行，没有沙箱。只应安装你信任的插件。"
                + "是否更新并信任这 " + updates.Count + " 个插件？";
            if (!MDialog.Confirm(MarketDialogOwner, "更新全部插件", question,
                "全部更新并信任", "取消", MDialogKind.Warning)) return;
            StartMarketBatch(updates, MarketBatchMode.ManualAll);
        }

        private void StartMarketBatch(List<MarketPluginInfo> updates, MarketBatchMode mode)
        {
            if (mode == MarketBatchMode.None || updates == null || updates.Count == 0) return;
            if (_marketBatchMode != MarketBatchMode.None || _pluginMarketBusy || _pluginMarketLoading) return;
            _marketBatchMode = mode;
            _marketBatchQueue = new Queue<MarketPluginInfo>(updates);
            _marketBatchSuccess = 0;
            _marketBatchFailed = 0;
            _marketBatchErrors = mode == MarketBatchMode.ManualAll ? new List<string>() : null;
            ShowStatus((mode == MarketBatchMode.Automatic ? "正在自动更新 " : "正在更新 ")
                + updates.Count + " 个市场插件…", MInfoSeverity.Info);
            ContinueMarketBatch();
        }

        private void ContinueMarketBatch()
        {
            if (_marketBatchMode == MarketBatchMode.None)
            {
                if (_pluginMarketView != null) _pluginMarketView.SetBusy(_pluginMarketBusy);
                return;
            }
            if (_marketBatchMode == MarketBatchMode.Automatic && !_settings.AutoUpdateMarketPlugins)
            {
                CancelMarketBatch();
                return;
            }
            if (_marketBatchQueue == null)
            {
                FinishMarketBatch();
                return;
            }
            if (_pluginMarketBusy || _pluginMarketLoading) return;
            while (_marketBatchQueue.Count > 0)
            {
                MarketPluginInfo info = _marketBatchQueue.Dequeue();
                MarketService.RefreshStates(new List<MarketPluginInfo> { info }, PluginRuntime.SnapshotPlugins());
                if (info.State != MarketInstallState.UpdateAvailable) continue;
                StartMarketInstall(info, _marketBatchMode);
                return;
            }
            FinishMarketBatch();
        }

        private void CancelMarketBatch()
        {
            _marketBatchMode = MarketBatchMode.None;
            _marketBatchQueue = null;
            _marketBatchErrors = null;
            if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
            RefreshMarketStates();
            RequestDeferredMarketRefresh();
        }

        private void FinishMarketBatch()
        {
            MarketBatchMode mode = _marketBatchMode;
            List<string> errors = _marketBatchErrors;
            _marketBatchMode = MarketBatchMode.None;
            _marketBatchQueue = null;
            _marketBatchErrors = null;
            if (_pluginMarketView != null) _pluginMarketView.SetBusy(false);
            RefreshMarketStates();

            if (mode == MarketBatchMode.Automatic)
            {
                if (_marketBatchSuccess > 0 || _marketBatchFailed > 0)
                {
                    string message = "市场插件自动更新完成：成功 " + _marketBatchSuccess
                        + " 个，失败 " + _marketBatchFailed + " 个";
                    if (_marketBatchFailed > 0) message += "（详见错误日志）";
                    ShowStatus(message, _marketBatchFailed == 0 ? MInfoSeverity.Success : MInfoSeverity.Warning);
                }
                RequestDeferredMarketRefresh();
                return;
            }
            if (mode != MarketBatchMode.ManualAll) return;

            string result = _marketBatchFailed == 0
                ? "已更新并信任 " + _marketBatchSuccess + " 个插件"
                : "已更新 " + _marketBatchSuccess + " 个插件，" + _marketBatchFailed + " 个失败";
            ShowStatus(result, _marketBatchFailed == 0 ? MInfoSeverity.Success : MInfoSeverity.Warning);
            if (_pluginMarketWindow != null && !_pluginMarketWindow.IsDisposed)
                _pluginMarketWindow.ShowToast(result, _marketBatchFailed == 0 ? MInfoSeverity.Success : MInfoSeverity.Warning);
            if (_marketBatchFailed > 0)
            {
                string detail = "以下插件未能更新：\r\n\r\n";
                if (errors != null && errors.Count > 0) detail += string.Join("\r\n", errors.ToArray()) + "\r\n\r\n";
                detail += "已保留原有插件（如果存在）。";
                MDialog.Tell(MarketDialogOwner, "更新全部插件", detail, MDialogKind.Warning);
            }
            RequestDeferredMarketRefresh();
        }

        private void RequestDeferredMarketRefresh()
        {
            if (!_pluginMarketRefreshPending || !_pluginMarketOpen) return;
            if (_pluginMarketLoading || _pluginMarketBusy || _marketBatchMode != MarketBatchMode.None) return;
            _pluginMarketRefreshPending = false;
            RequestMarketCatalog();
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
                    if (_pluginMarketLoading || _pluginMarketBusy || _marketBatchMode != MarketBatchMode.None)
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
            if (_pluginMarketLoading || _pluginMarketBusy || _marketBatchMode != MarketBatchMode.None)
            {
                _marketAutoUpdateAttempted = false;
                ScheduleMarketAutoUpdateCheck();
                return;
            }
            StartMarketBatch(result.Plugins, MarketBatchMode.Automatic);
        }

        private void QueueAutoUpdatesFromCatalog(List<MarketPluginInfo> plugins)
        {
            if (!_settings.AutoUpdateMarketPlugins || plugins == null || _marketBatchMode != MarketBatchMode.None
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
            StartMarketBatch(updates, MarketBatchMode.Automatic);
        }
        // ---- shared plugin popup sizing -------------------------------------
        private const int PluginPopupDefaultWidth = 1080;
        private const int PluginPopupDefaultHeight = 760;

        /// <summary>
        /// Restores a remembered popup client size (or the larger default on first use),
        /// clamped to the current monitor's working area so a size saved on a bigger
        /// desktop can never open a window partially off-screen.
        /// </summary>
        private void ApplyPluginPopupSize(PluginPopupWindow window, int savedWidth, int savedHeight)
        {
            if (window == null) return;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int width = savedWidth, height = savedHeight;
            if (width < 480 || height < 320)
            {
                width = Theme.S(PluginPopupDefaultWidth);
                height = Theme.S(PluginPopupDefaultHeight);
            }
            int maxWidth = Math.Max(Theme.S(520), area.Width - Theme.S(40));
            int maxHeight = Math.Max(Theme.S(360), area.Height - Theme.S(110));
            width = Math.Max(Theme.S(520), Math.Min(width, maxWidth));
            height = Math.Max(Theme.S(360), Math.Min(height, maxHeight));
            window.ClientSize = new Size(width, height);
        }

        /// <summary>Persists the popup's last normal client size when it changed.</summary>
        private void RememberPluginPopupSize(PluginPopupWindow window, bool market)
        {
            if (window == null || window.IsDisposed) return;
            Size size = window.NormalClientSize;
            if (size.Width <= 0 || size.Height <= 0) return;
            bool changed;
            if (market)
            {
                changed = _settings.MarketWindowWidth != size.Width || _settings.MarketWindowHeight != size.Height;
                _settings.MarketWindowWidth = size.Width;
                _settings.MarketWindowHeight = size.Height;
            }
            else
            {
                changed = _settings.PluginSettingsWindowWidth != size.Width || _settings.PluginSettingsWindowHeight != size.Height;
                _settings.PluginSettingsWindowWidth = size.Width;
                _settings.PluginSettingsWindowHeight = size.Height;
            }
            if (changed) SaveQuiet();
        }
    }
}
