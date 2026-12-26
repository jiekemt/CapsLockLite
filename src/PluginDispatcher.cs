using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Runs plugin actions on one dedicated STA thread with a message loop.
    /// One work item is scheduled per BeginInvoke so a modal dialog opened by
    /// one plugin action still lets other queued actions run via its message loop.
    /// </summary>
    internal sealed class PluginDispatcher : IDisposable
    {
        private sealed class WorkItem
        {
            public Action Action;
            public bool Cancelled;
        }

        private readonly object _gate = new object();
        private readonly Queue<WorkItem> _queue = new Queue<WorkItem>();
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private const int MaxQueueLength = 64;
        private readonly Thread _thread;
        private volatile Control _anchor;
        private volatile bool _disposed;

        public PluginDispatcher()
        {
            _thread = new Thread(Run);
            _thread.IsBackground = true;
            _thread.Name = "CapsLockLite.PluginUI";
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _ready.WaitOne(5000);
        }

        public bool IsAlive
        {
            get { return !_disposed && _thread != null && _thread.IsAlive && _anchor != null; }
        }

        private void Run()
        {
            try
            {
                Control anchor = new Control();
                IntPtr handle = anchor.Handle;
                GC.KeepAlive(handle);
                _anchor = anchor;
                _ready.Set();
                Application.Run(new ApplicationContext());
            }
            catch (Exception ex)
            {
                ConfigStore.Log("插件 UI 线程启动失败：" + ex);
                _ready.Set();
            }
            finally
            {
                lock (_gate)
                {
                    foreach (WorkItem item in _queue) item.Cancelled = true;
                    _queue.Clear();
                }
            }
        }

        /// <summary>Queues an action. Returns false when the thread is gone.</summary>
        public bool Post(Action action)
        {
            if (action == null) return false;
            WorkItem item = new WorkItem { Action = action };
            lock (_gate)
            {
                if (_disposed || _queue.Count >= MaxQueueLength) return false;
                _queue.Enqueue(item);
            }

            Control anchor = _anchor;
            if (anchor == null || _disposed)
            {
                CancelWork(item);
                return false;
            }
            try
            {
                anchor.BeginInvoke(new Action(delegate { PumpOne(); }));
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("提交插件动作失败（已撤销该任务）：" + ex.Message);
                CancelWork(item);
                return false;
            }
        }

        private void CancelWork(WorkItem item)
        {
            lock (_gate)
            {
                item.Cancelled = true;
                List<WorkItem> keep = new List<WorkItem>(_queue.Count);
                foreach (WorkItem queued in _queue)
                    if (!ReferenceEquals(queued, item)) keep.Add(queued);
                _queue.Clear();
                foreach (WorkItem queued in keep) _queue.Enqueue(queued);
            }
        }

        private void PumpOne()
        {
            Action action = null;
            lock (_gate)
            {
                while (_queue.Count > 0)
                {
                    WorkItem next = _queue.Dequeue();
                    if (!next.Cancelled && !_disposed) { action = next.Action; break; }
                }
            }
            if (action == null) return;
            try { action(); }
            catch (Exception ex) { ConfigStore.Log("插件动作失败：" + ex); }
        }

        public void Dispose()
        {
            bool first;
            lock (_gate)
            {
                first = !_disposed;
                _disposed = true;
                foreach (WorkItem item in _queue) item.Cancelled = true;
                _queue.Clear();
            }
            if (!first) return;

            Control anchor = _anchor;
            if (anchor != null)
            {
                try { anchor.BeginInvoke(new Action(delegate { Application.ExitThread(); })); }
                catch { }
            }

            bool exited = true;
            if (_thread != null && _thread.IsAlive && Thread.CurrentThread != _thread)
            {
                try { exited = _thread.Join(2000); }
                catch { }
            }

            try { if (_ready != null) _ready.Dispose(); } catch { }
            if (exited && anchor != null)
            {
                try { anchor.Dispose(); } catch { }
            }
        }
    }
}