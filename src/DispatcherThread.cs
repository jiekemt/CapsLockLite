using System;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// An STA thread with its own WinForms message loop and an anchor control that
    /// work can be marshalled onto. Two of them exist: one owns the low-level hooks
    /// (a hook callback runs on the thread that installed the hook, and the system
    /// waits for it, so it must never be the UI thread), one owns input injection and
    /// macro scheduling (so that a busy UI can neither delay a stroke nor a step).
    /// </summary>
    internal sealed class DispatcherThread : IDisposable
    {
        private readonly string _name;
        private readonly Thread _thread;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private Control _anchor;
        private volatile bool _disposed;

        public DispatcherThread(string name)
        {
            _name = string.IsNullOrEmpty(name) ? "CapsLockLite.Worker" : name;
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Name = _name;
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.WaitOne(5000);
        }

        /// <summary>The anchor control, created on (and owned by) that thread.</summary>
        public Control Anchor
        {
            get { return _anchor; }
        }

        /// <summary>True when the thread created its anchor and pumps messages.</summary>
        public bool IsReady
        {
            get { return _anchor != null; }
        }

        public bool IsOwnThread
        {
            get { return Thread.CurrentThread == _thread; }
        }

        private void Run()
        {
            try
            {
                _anchor = new Control();
                IntPtr handle = _anchor.Handle;   // force handle creation on this thread
                GC.KeepAlive(handle);
                _ready.Set();
                while (!_disposed)
                {
                    try
                    {
                        Application.Run(new ApplicationContext());
                    }
                    catch (Exception ex)
                    {
                        ConfigStore.Log("工作线程（" + _name + "）消息循环异常，重新进入消息循环：" + ex);
                    }
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("工作线程启动失败（" + _name + "）：" + ex);
            }
            finally
            {
                _ready.Set();
            }
        }

        /// <summary>Queues work on this worker's thread; never runs it inline on failure.</summary>
        public bool Post(Action work)
        {
            if (work == null) return false;
            Control anchor = _anchor;
            if (_disposed || anchor == null || anchor.IsDisposed || !anchor.IsHandleCreated)
            {
                ConfigStore.Log("工作线程（" + _name + "）不可用，Post 任务丢弃（不跨线程内联执行）。");
                return false;
            }
            try
            {
                anchor.BeginInvoke(work);
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("提交工作线程（" + _name + "）任务失败，已丢弃：" + ex.Message);
                return false;
            }
        }

        /// <summary>Runs work on this worker's thread with a bounded wait; never falls back inline cross-thread.</summary>
        public bool Send(Action work, int timeoutMs = 10000)
        {
            if (work == null) return false;
            if (IsOwnThread)
            {
                work();
                return true;
            }
            Control anchor = _anchor;
            if (_disposed || anchor == null || anchor.IsDisposed || !anchor.IsHandleCreated)
            {
                ConfigStore.Log("工作线程（" + _name + "）不可用，Send 任务丢弃（不跨线程内联执行）。");
                return false;
            }
            try
            {
                IAsyncResult ar = anchor.BeginInvoke(work);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs < 1 ? 10000 : timeoutMs))
                {
                    ConfigStore.Log("等待工作线程（" + _name + "）超时，已放弃等待（未内联执行）。");
                    return false;
                }
                anchor.EndInvoke(ar);
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("工作线程调用失败（" + _name + "）：" + ex.Message);
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Control anchor = _anchor;
            if (anchor != null)
            {
                try { anchor.BeginInvoke(new Action(delegate { Application.ExitThread(); })); }
                catch { }
            }
            _ready.Set();
            if (_thread.IsAlive && !IsOwnThread)
            {
                try { _thread.Join(2000); }
                catch { }
            }
            // _ready and the anchor are owned by the worker thread. It can still be
            // unwinding after Join times out; disposing either here makes its finally
            // block throw ObjectDisposedException / race a cross-thread Control.Dispose.
            // This is a process-lifetime, background dispatcher: let its thread clean up.
        }
    }
}
