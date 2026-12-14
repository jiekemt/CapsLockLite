using System;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Clicking a surface that cannot take focus (the form background, a page
    /// panel, a card, a label, a custom painted button) must still drop focus
    /// from the active input. WinForms only moves focus to selectable controls,
    /// so without this the previously focused text or number box keeps its
    /// caret and selection. Whether a click target can take focus cannot be
    /// judged from Control.CanFocus (plain panels report true there), so this
    /// filter lets the click run and clears the old focus only when the click
    /// did not move focus to the target itself.
    /// </summary>
    internal sealed class BlankClickFocusFilter : IMessageFilter
    {
        private const int WM_LBUTTONDOWN = 0x0201;

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WM_LBUTTONDOWN) return false;
            try
            {
                Control target = Control.FromHandle(m.HWnd);
                if (target == null) return false;
                Form form = target.FindForm();
                if (form == null || !form.IsHandleCreated) return false;
                IntPtr focusHandle = Native.GetFocus();
                if (focusHandle == IntPtr.Zero) return false;
                Control focused = Control.FromHandle(focusHandle);
                if (focused == null || focused.FindForm() != form) return false;
                // Clicks on the focused control itself (its text or its chrome)
                // and on a wrapper that owns it must leave focus untouched.
                if (target == focused || focused.Contains(target) || target.Contains(focused)) return false;

                // Let the click dispatch first: a focusable target takes focus in
                // its own handler and then the old focus is already gone.
                form.BeginInvoke((Action)(() =>
                {
                    try
                    {
                        if (form.IsDisposed || !form.IsHandleCreated) return;
                        if (Native.GetFocus() != focusHandle) return;
                        form.ActiveControl = null;
                        if (Native.GetFocus() == focusHandle) form.Focus();
                    }
                    catch (Exception)
                    {
                        // Never let focus bookkeeping interfere with the click itself.
                    }
                }));
            }
            catch (Exception)
            {
                // Never let focus bookkeeping interfere with the click itself.
            }
            return false;
        }
    }
}
