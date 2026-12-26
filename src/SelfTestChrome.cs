using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static partial class SelfTest
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

        private static int ReadTitleBarDarkMode(IntPtr hwnd)
        {
            int value;
            int result = DwmGetWindowAttribute(hwnd, 20, out value, sizeof(int));
            if (result != 0) result = DwmGetWindowAttribute(hwnd, 19, out value, sizeof(int));
            return result == 0 ? value : -1;
        }

        /// <summary>
        /// Guards the shared MotionForm handle-created hook: all themed dialogs
        /// ask DWM for a dark or light title bar from the active palette. Testing
        /// the base class directly also protects future dialogs that inherit it.
        /// </summary>
        private static void TestWindowTitleBarTheme()
        {
            string previousTheme = Theme.CurrentId;
            try
            {
                Theme.ApplyTheme(ThemeIds.Obsidian);
                using (MotionForm dark = new MotionForm())
                {
                    int attr = ReadTitleBarDarkMode(dark.Handle);
                    Check("title bar theme: a dark palette asks DWM for the dark caption",
                        Theme.IsDark && attr == 1, "theme=" + Theme.CurrentId + " attribute=" + attr);
                }
                Theme.ApplyTheme(ThemeIds.Oat);
                using (MotionForm light = new MotionForm())
                {
                    int attr = ReadTitleBarDarkMode(light.Handle);
                    Check("title bar theme: a light palette asks DWM for the light caption",
                        !Theme.IsDark && attr == 0, "theme=" + Theme.CurrentId + " attribute=" + attr);
                }
            }
            finally
            {
                Theme.ApplyTheme(previousTheme);
            }
            Type[] editors = { typeof(MacroEditorForm), typeof(LegacyMacroEditorForm), typeof(MacroStepForm), typeof(MacroPickerForm) };
            bool allCovered = true;
            foreach (Type type in editors) if (!type.IsSubclassOf(typeof(MotionForm))) allCovered = false;
            Check("title bar theme: standard, high-order and nested macro editors share MotionForm chrome",
                allCovered, "one or more macro dialogs bypass MotionForm");
        }
    }
}
