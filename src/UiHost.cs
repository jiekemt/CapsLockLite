using System;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Wraps the main window as an <see cref="IAppHost"/> so that callers living on the
    /// input thread (actions, macros) can report status, open the window or show a
    /// dialog without touching the UI thread directly. Every call is marshalled; when
    /// it already runs on the UI thread it is invoked inline so dialogs stay modal to
    /// the caller.
    /// </summary>
    internal sealed class UiHost : IAppHost
    {
        private readonly IAppHost _inner;
        private readonly Control _target;

        public UiHost(IAppHost inner, Control target)
        {
            if (inner == null) throw new ArgumentNullException("inner");
            _inner = inner;
            _target = target;
        }

        private void Post(Action work)
        {
            if (work == null) return;
            Control target = _target;
            if (target == null || target.IsDisposed || !target.IsHandleCreated)
            {
                ConfigStore.Log("UiHost.Post 丢弃任务：窗口句柄不可用（绝不跨线程内联执行）。");
                return;
            }
            if (!target.InvokeRequired)
            {
                work();
                return;
            }
            try { target.BeginInvoke(work); }
            catch (Exception ex) { ConfigStore.Log("UiHost.Post 投递失败，已丢弃：" + ex.Message); }
        }

        private void Send(Action work)
        {
            if (work == null) return;
            Control target = _target;
            if (target == null || target.IsDisposed || !target.IsHandleCreated)
            {
                ConfigStore.Log("UiHost.Send 丢弃任务：窗口句柄不可用（绝不跨线程内联执行）。");
                return;
            }
            if (!target.InvokeRequired)
            {
                work();
                return;
            }
            try
            {
                IAsyncResult ar = target.BeginInvoke(work);
                if (!ar.AsyncWaitHandle.WaitOne(10000))
                {
                    ConfigStore.Log("UiHost.Send 等待界面响应超时（10s），已返回。");
                    return;
                }
                // Observe completion so an exception from the UI work is recorded instead of
                // being silently discarded (BeginInvoke alone does not rethrow on the caller).
                target.EndInvoke(ar);
            }
            catch (Exception ex) { ConfigStore.Log("UiHost.Send 调用失败：" + ex.Message); }
        }

        public void ShowStatus(string message, MInfoSeverity severity)
        {
            Post(delegate { _inner.ShowStatus(message, severity); });
        }

        public void ShowStatus(string message, bool error)
        {
            Post(delegate { _inner.ShowStatus(message, error); });
        }

        public void ShowEscapeResult(string escaped, string original)
        {
            // A dialog is modal to its caller: marshal synchronously so the action
            // finishes only after the user closed it.
            Send(delegate { _inner.ShowEscapeResult(escaped, original); });
        }

        public void OpenHelp()
        {
            Send(delegate { _inner.OpenHelp(); });
        }

        public void OpenCalculator()
        {
            Post(delegate { _inner.OpenCalculator(); });
        }

        public void ShowMainWindow()
        {
            Post(delegate { _inner.ShowMainWindow(); });
        }

        public void ReloadFromDisk()
        {
            Send(delegate { _inner.ReloadFromDisk(); });
        }
    }
}
