using System;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Ctrl+W closes the currently active top-level window, matching the way a
    /// browser closes its active tab. MainForm keeps its existing close path
    /// (hide to tray); dialogs and owned popups simply close.
    /// </summary>
    internal sealed class CloseShortcutFilter : IMessageFilter
    {
        private const int WM_KEYDOWN = 0x0100;
        private const int VK_W = 0x57;

        public bool PreFilterMessage(ref Message m)
        {
            return HandleMessage(ref m);
        }

        internal static bool IsCloseChord(Keys keyData)
        {
            return (keyData & Keys.KeyCode) == Keys.W
                && (keyData & Keys.Control) == Keys.Control
                && (keyData & Keys.Alt) != Keys.Alt;
        }

        internal static bool HandleMessage(ref Message m)
        {
            if (m.Msg != WM_KEYDOWN || m.WParam.ToInt64() != VK_W) return false;
            long lp = m.LParam.ToInt64();
            // Ignore auto-repeat: after closing a dialog, held Ctrl+W must not
            // cascade through the owner window underneath.
            if ((lp & 0x40000000L) != 0) return false;
            Keys mods = Control.ModifierKeys;
            if ((mods & Keys.Control) != Keys.Control || (mods & Keys.Alt) == Keys.Alt) return false;

            Form target = Form.ActiveForm;
            if (target == null || target.IsDisposed || target.Disposing)
            {
                Control source = Control.FromHandle(m.HWnd);
                target = source == null ? null : source.FindForm();
            }
            if (target == null || target.IsDisposed || target.Disposing) return false;
            try
            {
                target.Close();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
