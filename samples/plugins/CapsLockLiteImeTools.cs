// CapsLock Lite 输入法工具插件（com.capslocklite.ime.tools）
// 版本：2.1.4
//
// 合并「切换指定输入法」与「输入法中英指示器」：
// - switch：按快捷键「选项」里选择的目标输入法，按固定顺序发送 Win+Space 步进切换；
// - toggle：开关鼠标指针旁的中英状态浮层。
// 指示器只按 Windows 当前输入语言（键盘布局 HKL 的语言族）判定中/英。
// 另含距光标距离（0–150 px）、尺寸 80–200%（步进 5%）、五套样式、六套独立配色。
// 仅使用 C# 5 语法；编译引用：System / System.Core / System.Drawing /
// System.Windows.Forms / CapsLockLite.exe。单个 .cs 文件，无外部资源依赖。
//
// 设计说明：配色与宿主主题完全解耦。受控预览只让底板/说明字使用宿主主题；
// 指示器本体、悬浮层始终由 ImePalette 解析出的固定令牌绘制，换肤不重绘悬浮层。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using CapsLockLite;

namespace CapsLockLite.Plugins.ImeIndicator
{
    // ---------------------------------------------------------------------
    // Metadata
    // ---------------------------------------------------------------------

    internal static class ImeIndicatorDefaults
    {
        public const string Style = "ink";
        public const int IndicatorAngle = 67;
        public const int MinIndicatorAngle = 0;
        public const int MaxIndicatorAngle = 360;
        public const int IndicatorAngleStep = 1;
        public const string Palette = "cinnabar";
        public const int Size = 125;
        public const int Opacity = 100;
        public const bool Animate = true;
        public const bool Easing = true;
        public const int RefreshRate = 60;
        public const bool HideWithCursor = true;
        public const bool Enabled = false;
        public const string CustomZhColor = "#B5442F";

        public const string FixedEnFillHex = "#FAF7F1";
        public const string FixedEnTextHex = "#202327";
        public const string FixedEnStrokeHex = "#A59C8B";

        public const int MinSize = 80;
        public const int MaxSize = 200;
        public const int SizeStep = 5;
        public const int MinOpacity = 60;
        public const int MaxOpacity = 100;
        public const int OpacityStep = 5;
        public const int Gap = 32;
        public const int MinGap = 0;
        public const int MaxGap = 150;
        public const int GapStep = 1;
        public const int ShadowAngle = 45;
        public const int MinShadowAngle = 0;
        public const int MaxShadowAngle = 360;
        public const int ShadowAngleStep = 15;
        public const int ShadowDistance = 0;
        public const int MinShadowDistance = 0;
        public const int MaxShadowDistance = 24;
        public const int ShadowDistanceStep = 1;

    }

    internal sealed class IndicatorStyle
    {
        public string Id;
        public string Name;
        public float Width;
        public float Height;
        public float PadX;
        public float PadY;
        public int DurationMs;
    }

    internal static class StyleCatalog
    {
        private static readonly IndicatorStyle[] _all = new IndicatorStyle[]
        {
            new IndicatorStyle { Id = "ink", Name = "墨印", Width = 30f, Height = 30f, PadX = 10f, PadY = 10f, DurationMs = 230 },
            new IndicatorStyle { Id = "capsule", Name = "胶囊", Width = 62f, Height = 28f, PadX = 10f, PadY = 10f, DurationMs = 240 },
            new IndicatorStyle { Id = "flip", Name = "翻牌", Width = 36f, Height = 36f, PadX = 10f, PadY = 10f, DurationMs = 300 },
            new IndicatorStyle { Id = "ripple", Name = "涟漪", Width = 32f, Height = 32f, PadX = 22f, PadY = 22f, DurationMs = 320 },
            new IndicatorStyle { Id = "bookmark", Name = "书签", Width = 28f, Height = 40f, PadX = 10f, PadY = 10f, DurationMs = 240 }
        };

        public static IndicatorStyle[] All { get { IndicatorStyle[] copy = new IndicatorStyle[_all.Length]; Array.Copy(_all, copy, _all.Length); return copy; } }
        public static string DefaultId { get { return ImeIndicatorDefaults.Style; } }

        public static IndicatorStyle Find(string id)
        {
            string key = Normalize(id);
            for (int i = 0; i < _all.Length; i++)
            {
                if (string.Equals(_all[i].Id, key, StringComparison.OrdinalIgnoreCase)) return _all[i];
            }
            return _all[0];
        }

        public static bool IsValid(string id)
        {
            string key = (id ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < _all.Length; i++)
            {
                if (_all[i].Id == key) return true;
            }
            return false;
        }

        public static string Normalize(string id)
        {
            string key = (id ?? "").Trim().ToLowerInvariant();
            return IsValid(key) ? key : DefaultId;
        }
    }

    // ---------------------------------------------------------------------
    // Colours, independent of the host theme
    // ---------------------------------------------------------------------

    internal static class ImeColor
    {
        public static Color FromHex(string hex)
        {
            string value;
            Color color;
            if (!TryParseHex(hex, out value, out color)) throw new ArgumentException("颜色必须是六位 #RRGGBB。");
            return color;
        }

        public static bool TryParseHex(string text, out string canonical, out Color color)
        {
            canonical = null;
            color = Color.Empty;
            if (text == null) return false;
            string raw = text.Trim();
            if (raw.StartsWith("#", StringComparison.Ordinal)) raw = raw.Substring(1);
            if (raw.Length != 6) return false;
            int value;
            if (!int.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)) return false;
            color = Color.FromArgb((value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
            canonical = "#" + raw.ToUpperInvariant();
            return true;
        }

        public static bool TryNormalizeHex(string text, out string canonical)
        {
            Color ignored;
            return TryParseHex(text, out canonical, out ignored);
        }

        private static double LinearChannel(int value)
        {
            double c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        public static double RelativeLuminance(Color color)
        {
            return 0.2126 * LinearChannel(color.R) + 0.7152 * LinearChannel(color.G) + 0.0722 * LinearChannel(color.B);
        }

        public static double ContrastRatio(Color a, Color b)
        {
            double la = RelativeLuminance(a);
            double lb = RelativeLuminance(b);
            double hi = Math.Max(la, lb);
            double lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        /// <summary>Pure black or pure white, whichever has the greater WCAG contrast.</summary>
        public static Color AutoInk(Color fill)
        {
            Color white = Color.FromArgb(255, 255, 255);
            Color black = Color.FromArgb(0, 0, 0);
            return ContrastRatio(fill, white) >= ContrastRatio(fill, black) ? white : black;
        }

        public static Color Mix(Color a, Color b, float t)
        {
            if (t <= 0f) return Color.FromArgb(255, a.R, a.G, a.B);
            if (t >= 1f) return Color.FromArgb(255, b.R, b.G, b.B);
            return Color.FromArgb(255,
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color WithAlpha(Color c, float alpha)
        {
            if (alpha < 0f) alpha = 0f;
            if (alpha > 1f) alpha = 1f;
            return Color.FromArgb((int)Math.Round(alpha * 255f), c.R, c.G, c.B);
        }

    }

    internal sealed class PalettePreset
    {
        public string Id;
        public string Name;
        public string Hex;
    }

    internal sealed class ImePalette
    {
        public string Id;
        public string Name;
        public string Hex;
        public bool IsCustom;
        public Color ZhFill;
        public Color ZhText;
        public Color EnFill;
        public Color EnText;
        public Color EnStroke;
    }

    internal static class PaletteCatalog
    {
        private static readonly PalettePreset[] _presets = new PalettePreset[]
        {
            new PalettePreset { Id = "cinnabar", Name = "朱砂", Hex = "#B5442F" },
            new PalettePreset { Id = "celadon", Name = "青瓷", Hex = "#2E7D74" },
            new PalettePreset { Id = "indigo", Name = "靛蓝", Hex = "#355C9A" },
            new PalettePreset { Id = "amber", Name = "琥珀", Hex = "#C6882B" },
            new PalettePreset { Id = "mulberry", Name = "莓紫", Hex = "#A14E78" },
            new PalettePreset { Id = "mono", Name = "墨白", Hex = "#282A2E" }
        };

        public const string CustomId = "custom";

        public static PalettePreset[] Presets { get { PalettePreset[] copy = new PalettePreset[_presets.Length]; Array.Copy(_presets, copy, _presets.Length); return copy; } }

        public static bool IsValid(string id)
        {
            string key = (id ?? "").Trim().ToLowerInvariant();
            if (key == CustomId) return true;
            for (int i = 0; i < _presets.Length; i++)
            {
                if (_presets[i].Id == key) return true;
            }
            return false;
        }

        public static string Normalize(string id)
        {
            string key = (id ?? "").Trim().ToLowerInvariant();
            if (key == CustomId) return CustomId;
            for (int i = 0; i < _presets.Length; i++)
            {
                if (_presets[i].Id == key) return key;
            }
            return ImeIndicatorDefaults.Palette;
        }

        public static PalettePreset FindPreset(string id)
        {
            string key = (id ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < _presets.Length; i++)
            {
                if (_presets[i].Id == key) return _presets[i];
            }
            return _presets[0];
        }

        public static ImePalette Resolve(string paletteId, string customZhHex)
        {
            string id = Normalize(paletteId);
            string fillHex;
            string name;
            bool custom = (id == CustomId);
            if (custom)
            {
                string normalized;
                if (!ImeColor.TryNormalizeHex(customZhHex, out normalized)) normalized = ImeIndicatorDefaults.CustomZhColor;
                fillHex = normalized;
                name = "自定义";
            }
            else
            {
                PalettePreset preset = FindPreset(id);
                fillHex = preset.Hex;
                name = preset.Name;
            }
            Color zhFill = ImeColor.FromHex(fillHex);
            ImePalette p = new ImePalette();
            p.Id = id;
            p.Name = name;
            p.Hex = fillHex;
            p.IsCustom = custom;
            p.ZhFill = zhFill;
            p.ZhText = ImeColor.AutoInk(zhFill);
            p.EnFill = ImeColor.FromHex(ImeIndicatorDefaults.FixedEnFillHex);
            p.EnText = ImeColor.FromHex(ImeIndicatorDefaults.FixedEnTextHex);
            p.EnStroke = ImeColor.FromHex(ImeIndicatorDefaults.FixedEnStrokeHex);
            return p;
        }
    }

    // ---------------------------------------------------------------------
    // Input methods: TSF enumeration, target switching, role mapping
    // ---------------------------------------------------------------------

    internal sealed class InputProfile
    {
        public uint ProfileType;
        public ushort LangId;
        public Guid Clsid;
        public Guid GuidProfile;
        public long Hkl;
        public string Name;
        private string _value;

        public bool IsLayout { get { return ProfileType == 2; } }

        /// <summary>Stable value used by the Select parameter ("value|label").</summary>
        public string Value
        {
            get
            {
                if (_value == null)
                {
                    _value = ProfileType.ToString(CultureInfo.InvariantCulture)
                        + ";" + LangId.ToString("X4", CultureInfo.InvariantCulture)
                        + ";" + Clsid.ToString("D")
                        + ";" + GuidProfile.ToString("D")
                        + ";" + Hkl.ToString("X", CultureInfo.InvariantCulture);
                }
                return _value;
            }
        }

        public static InputProfile FromNative(TF_INPUTPROCESSORPROFILE raw, string name)
        {
            InputProfile p = new InputProfile();
            p.ProfileType = raw.dwProfileType;
            p.LangId = raw.langid;
            p.Clsid = raw.clsid;
            p.GuidProfile = raw.guidProfile;
            p.Hkl = raw.hkl.ToInt64();
            if (p.ProfileType == 2 && p.Hkl == 0) p.Hkl = raw.hklSubstitute.ToInt64();
            p.Name = name;
            return p;
        }
    }

    /// <summary>
    /// Snapshot of the input methods Windows currently offers to Win+Space. TSF
    /// profiles and keyboard layouts are both included.
    /// </summary>
    internal sealed class InputCatalog
    {
        public InputProfile[] Profiles;
        public string Error;

        public static InputCatalog Empty(string error)
        {
            InputCatalog c = new InputCatalog();
            c.Profiles = new InputProfile[0];
            c.Error = error;
            return c;
        }

        public static InputCatalog FromProfiles(List<InputProfile> profiles)
        {
            InputCatalog c = new InputCatalog();
            c.Profiles = profiles == null ? new InputProfile[0] : profiles.ToArray();
            return c;
        }

        public static InputCatalog Enumerate()
        {
            try
            {
                return FromProfiles(TsfInput.GetEnabledProfiles());
            }
            catch (Exception ex)
            {
                return Empty(ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    internal static class TsfInput
    {
        private static readonly Guid CLSID_TfInputProcessorProfiles =
            new Guid("33c53a50-f456-4884-b049-85fd643ecfed");
        private static readonly Guid GUID_TFCAT_TIP_KEYBOARD =
            new Guid("34745c63-b2f0-4784-8b67-5e12c8701a31");

        private const uint TF_IPP_FLAG_ENABLED = 0x00000002;
        private const uint TF_PROFILETYPE_INPUTPROCESSOR = 1;
        private const uint TF_PROFILETYPE_KEYBOARDLAYOUT = 2;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_SPACE = 0x20;

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk, wScan;
            public uint dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        // 64-bit Windows INPUT is 40 bytes; the union starts at offset 8.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct INPUT
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public KEYBDINPUT ki;
        }

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint tid);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

        [ThreadStatic] private static object _comObject;
        [ThreadStatic] private static ITfInputProcessorProfileMgr _manager;
        [ThreadStatic] private static ITfInputProcessorProfiles _profileService;

        private static void EnsureCom()
        {
            if (_manager != null && _profileService != null) return;
            object com = Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_TfInputProcessorProfiles));
            ITfInputProcessorProfileMgr manager = (ITfInputProcessorProfileMgr)com;
            ITfInputProcessorProfiles profiles = (ITfInputProcessorProfiles)com;
            _comObject = com;
            _manager = manager;
            _profileService = profiles;
        }

        private static string GetDescription(TF_INPUTPROCESSORPROFILE raw)
        {
            try
            {
                Guid clsid = raw.clsid;
                Guid guid = raw.guidProfile;
                ushort lang = raw.langid;
                string desc;
                int hr = _profileService.GetLanguageProfileDescription(ref clsid, lang, ref guid, out desc);
                if (hr == 0 && !string.IsNullOrEmpty(desc)) return desc.Trim();
            }
            catch { }
            string fallback = "输入法 " + raw.clsid.ToString("N");
            if (fallback.Length > 16) fallback = fallback.Substring(0, 16);
            return fallback;
        }

        private static string GetKeyboardLayoutName(TF_INPUTPROCESSORPROFILE raw)
        {
            long hklValue = raw.hkl.ToInt64();
            if (hklValue == 0) hklValue = raw.hklSubstitute.ToInt64();
            uint hkl = unchecked((uint)hklValue);
            string fullId = hkl.ToString("X8", CultureInfo.InvariantCulture);

            string name = ReadKeyboardLayoutName(fullId);
            if (name != null) return name;

            // For Chinese layouts the high word of the TSF HKL is not part of
            // the registry key; the short key (e.g. 00000804) is.
            string shortId = (hkl & 0xFFFF).ToString("X8", CultureInfo.InvariantCulture);
            if (shortId != fullId)
            {
                name = ReadKeyboardLayoutName(shortId);
                if (name != null) return name;
            }
            return "键盘布局 " + fullId;
        }

        private static string ReadKeyboardLayoutName(string layoutId)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts\" + layoutId, false))
                {
                    if (key == null) return null;

                    string display = key.GetValue("Layout Display Name") as string;
                    if (!string.IsNullOrEmpty(display))
                    {
                        display = display.Trim();
                        if (display.Length > 0 && display[0] != '@') return display;

                        try
                        {
                            StringBuilder buffer = new StringBuilder(512);
                            int hr = SHLoadIndirectString(display, buffer, buffer.Capacity, IntPtr.Zero);
                            if (hr == 0)
                            {
                                string resolved = buffer.ToString().Trim();
                                if (resolved.Length > 0) return resolved;
                            }
                        }
                        catch { }
                    }

                    string text = key.GetValue("Layout Text") as string;
                    if (!string.IsNullOrEmpty(text)) return text.Trim();
                }
            }
            catch { }
            return null;
        }

        /// <summary>Enumerates currently enabled TSF input methods and reachable keyboard layouts.</summary>
        public static List<InputProfile> GetEnabledProfiles()
        {
            EnsureCom();
            IEnumTfInputProcessorProfiles enumerator;
            int hr = _manager.EnumProfiles(0, out enumerator);
            if (hr != 0 || enumerator == null)
                throw new COMException("TSF EnumProfiles 失败", hr);

            List<InputProfile> list = new List<InputProfile>();
            List<InputProfile> keyboardLayouts = new List<InputProfile>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> nameCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            try
            {
                while (true)
                {
                    TF_INPUTPROCESSORPROFILE raw;
                    uint fetched;
                    hr = enumerator.Next(1, out raw, out fetched);
                    if (hr != 0 && hr != 1)
                        throw new COMException("TSF EnumProfiles.Next 失败", hr);
                    if (fetched == 0) break;

                    if (raw.catid != GUID_TFCAT_TIP_KEYBOARD) continue;
                    if (raw.langid == 0) continue;

                    string desc;
                    if (raw.dwProfileType == TF_PROFILETYPE_INPUTPROCESSOR)
                    {
                        if ((raw.dwFlags & TF_IPP_FLAG_ENABLED) == 0) continue;
                        desc = GetDescription(raw);
                    }
                    else if (raw.dwProfileType == TF_PROFILETYPE_KEYBOARDLAYOUT)
                    {
                        // Only layouts Win+Space can reach are useful here; ACTIVE
                        // without ENABLED entries are stale leftovers.
                        if ((raw.dwFlags & TF_IPP_FLAG_ENABLED) == 0) continue;
                        desc = GetKeyboardLayoutName(raw);
                    }
                    else continue;

                    InputProfile p = InputProfile.FromNative(raw, desc);
                    if (!seen.Add(p.Value)) continue;
                    if (p.ProfileType == TF_PROFILETYPE_KEYBOARDLAYOUT) keyboardLayouts.Add(p);
                    else list.Add(p);

                    int count;
                    nameCount.TryGetValue(desc, out count);
                    nameCount[desc] = count + 1;
                }
            }
            finally
            {
                try { Marshal.ReleaseComObject(enumerator); } catch { }
            }
            list.AddRange(keyboardLayouts);

            // Different input methods with the same display name get a short id.
            for (int i = 0; i < list.Count; i++)
            {
                int count;
                if (nameCount.TryGetValue(list[i].Name, out count) && count > 1)
                {
                    string shortId;
                    if (list[i].ProfileType == TF_PROFILETYPE_KEYBOARDLAYOUT)
                        shortId = unchecked((uint)list[i].Hkl).ToString("X8", CultureInfo.InvariantCulture);
                    else
                    {
                        shortId = list[i].Clsid.ToString("N");
                        if (shortId.Length > 8) shortId = shortId.Substring(0, 8);
                    }
                    list[i].Name = list[i].Name + " [" + shortId + "]";
                }
            }
            return list;
        }

        internal delegate bool WinSpaceSender(out int error);

        internal static bool TryGetWindowLayout(IntPtr window, out long hkl, out uint threadId, out string error)
        {
            hkl = 0;
            threadId = 0;
            error = null;
            if (window == IntPtr.Zero)
            {
                error = "没有窗口。";
                return false;
            }
            uint pid;
            threadId = GetWindowThreadProcessId(window, out pid);
            if (threadId == 0)
            {
                error = "读不到窗口所属线程。";
                return false;
            }
            long value = GetKeyboardLayout(threadId).ToInt64();
            if (value == 0)
            {
                error = "读不到窗口的输入法布局。";
                return false;
            }
            hkl = value;
            return true;
        }

        private static INPUT Key(ushort vk, bool keyUp)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.ki.wVk = vk;
            if (keyUp) input.ki.dwFlags = KEYEVENTF_KEYUP;
            return input;
        }

        internal static bool SendWinSpace(out int error)
        {
            error = 0;
            INPUT[] inputs = new INPUT[]
            {
                Key(VK_LWIN, false), Key(VK_SPACE, false),
                Key(VK_SPACE, true), Key(VK_LWIN, true)
            };
            uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT)));
            if (sent == (uint)inputs.Length) return true;

            error = Marshal.GetLastWin32Error();
            if (error == 0) error = unchecked((int)0x80004005);
            // If only some events were accepted, release the keys explicitly.
            INPUT[] releases = new INPUT[] { Key(VK_SPACE, true), Key(VK_LWIN, true) };
            SendInput((uint)releases.Length, releases, Marshal.SizeOf(typeof(INPUT)));
            return false;
        }
    }

    // ---------- Deterministic Win+Space switching ----------

    internal delegate bool TryWindowLayoutDelegate(IntPtr window, out long hkl, out string error);

    /// <summary>
    /// Replaceable operations for <see cref="TipCycleSwitcher"/>. Production uses the Win32
    /// helpers; unit tests substitute a scripted catalog cycle and layout reader.
    /// </summary>
    internal sealed class SwitchEnvironment
    {
        public Func<IntPtr> GetForeground;
        public TryWindowLayoutDelegate TryGetLayout;
        public TsfInput.WinSpaceSender SendWinSpace;
        public Action<int> Sleep;

        public static SwitchEnvironment CreateDefault()
        {
            SwitchEnvironment env = new SwitchEnvironment();
            env.GetForeground = delegate { return NativeMethods.GetForegroundWindow(); };
            env.TryGetLayout = delegate(IntPtr hwnd, out long hkl, out string error)
            {
                uint threadId;
                return TsfInput.TryGetWindowLayout(hwnd, out hkl, out threadId, out error);
            };
            env.SendWinSpace = delegate(out int error) { return TsfInput.SendWinSpace(out error); };
            env.Sleep = delegate(int ms) { if (ms > 0) Thread.Sleep(ms); };
            return env;
        }
    }

    /// <summary>
    /// Deterministic switcher: uses only the ordered TSF catalog and the foreground
    /// thread's keyboard layout:
    /// Win+Space cycles the catalog order top-to-bottom and wraps around, and entering
    /// a language group from another language lands on that group's first item. We detect
    /// the group boundary by the language part of HKL, then step by index within the group.
    /// </summary>
    internal static class TipCycleSwitcher
    {
        // Discovery: after each Win+Space, poll HKL every PollIntervalMs for up to
        // DiscoverWaitMs waiting for a change. Same-layout steps never change HKL, so
        // they fall through to the next press at this fixed interval.
        internal const int DiscoverWaitMs = 60;
        internal const int PollIntervalMs = 5;
        internal const int BurstGapMs = 35;
        internal const int VerifyWaitMs = 120;

        internal static string SwitchTo(InputCatalog catalog, InputProfile target, SwitchEnvironment env, out bool alreadyTarget)
        {
            alreadyTarget = false;
            if (catalog == null || catalog.Profiles == null || catalog.Profiles.Length == 0)
                return "没有读到可用的输入法列表。";
            if (target == null) return "没有选择目标输入法。";
            if (env == null || env.GetForeground == null || env.TryGetLayout == null || env.SendWinSpace == null || env.Sleep == null)
                return "切换环境不完整。";
            int n = catalog.Profiles.Length;
            int targetIndex = -1;
            bool anyLayout = false;
            HashSet<int> langs = new HashSet<int>();
            for (int i = 0; i < n; i++)
            {
                InputProfile p = catalog.Profiles[i];
                if (p == null) continue;
                langs.Add((int)p.LangId);
                if (p.IsLayout) anyLayout = true;
                if (targetIndex < 0 && IsSameProfile(p, target)) targetIndex = i;
            }
            if (targetIndex < 0)
                return "目标输入法不在当前输入法列表中，请重新读取输入法列表后再试。";
            if (langs.Count == 1 && !anyLayout)
                return "当前只有一种输入语言，且其中的输入法共用一个键盘布局，无法确定当前位置，不能可靠切换。";

            IntPtr fg = env.GetForeground();
            if (fg == IntPtr.Zero) return "没有找到前台窗口。";
            long hkl;
            string error;
            if (!ReadLayout(env, fg, out hkl, out error)) return error;
            int targetLang = (int)target.LangId;
            if (target.IsLayout && target.Hkl != 0 && hkl == target.Hkl)
            {
                alreadyTarget = true;
                return null;
            }

            // Fast path (no table): when the target is the ONLY profile of its language family
            // (one Chinese input with many English inputs, one English input with many Chinese
            // inputs, or the single Chinese + single English pair), just check whether the
            // current language family already matches the target. Same family -> already there;
            // otherwise send Win+Space until the foreground language family reaches the target.
            // Targets in a multi-input family still use the anchor + count table below.
            int targetFamily = LanguageKindOfLangId(target.LangId);
            int familyCount = 0;
            int langCount = 0;
            for (int i = 0; i < n; i++)
            {
                InputProfile p = catalog.Profiles[i];
                if (p == null) continue;
                if (p.LangId == target.LangId) langCount++;
                if (targetFamily != 0 && LanguageKindOfLangId(p.LangId) == targetFamily) familyCount++;
            }
            bool targetIsOnlyInFamily = targetFamily != 0 ? familyCount == 1 : langCount == 1;
            if (targetIsOnlyInFamily)
            {
                bool sameFamily = targetFamily != 0
                    ? LanguageKindOfHkl(hkl) == targetFamily
                    : (int)(hkl & 0xFFFF) == targetLang;
                if (sameFamily)
                {
                    alreadyTarget = true;
                    return null;
                }
                int fastBudget = (n < 2 ? 2 : n) + 1;
                for (int attempt = 0; attempt < fastBudget; attempt++)
                {
                    if (!SendOne(env, out error)) return error;
                    long now = hkl;
                    int waited = 0;
                    while (waited < DiscoverWaitMs)
                    {
                        env.Sleep(PollIntervalMs);
                        waited += PollIntervalMs;
                        string readError;
                        if (!env.TryGetLayout(fg, out now, out readError))
                        {
                            error = string.IsNullOrEmpty(readError) ? "读取输入法布局失败。" : readError;
                            return error;
                        }
                        bool reached = targetFamily != 0
                            ? LanguageKindOfHkl(now) == targetFamily
                            : (int)(now & 0xFFFF) == targetLang;
                        if (reached)
                        {
                            bool layoutOk = !target.IsLayout || target.Hkl == 0 || now == target.Hkl;
                            if (layoutOk) return null;
                            return "切换后当前键盘布局与目标不一致，请重试。";
                        }
                    }
                    hkl = now;
                }
                return "按 Win+Space 后没有切换到目标语言，已停止切换。";
            }

            // Phase 1: fixed-interval discovery until the first HKL change. That change gives a
            // known anchor: a language change lands on the new group's first item, while a
            // same-language HKL change lands on a specific layout item.
            int budget = (n < 2 ? 2 : n) + 1;
            int anchor = -1;
            for (int attempt = 0; attempt < budget; attempt++)
            {
                long before = hkl;
                if (!SendOne(env, out error)) return error;
                long now = before;
                int waited = 0;
                bool changed = false;
                while (waited < DiscoverWaitMs)
                {
                    env.Sleep(PollIntervalMs);
                    waited += PollIntervalMs;
                    string readError;
                    if (!env.TryGetLayout(fg, out now, out readError))
                    {
                        error = string.IsNullOrEmpty(readError) ? "读取输入法布局失败。" : readError;
                        return error;
                    }
                    if (now != before) { changed = true; break; }
                }
                if (!changed) continue;
                hkl = now;
                anchor = FindAnchorIndex(catalog, before, now);
                if (anchor < 0)
                    return "检测到输入法布局变化，但无法在输入法列表里定位当前位置，请重新读取输入法列表后再试。";
                break;
            }
            if (anchor < 0)
                return "按 Win+Space 后没有检测到输入语言或键盘布局变化，无法确定当前位置，已停止切换。";

            // Phase 2: from the known anchor the rest of the cycle is deterministic. Send the
            // remaining steps back-to-back at a short fixed gap; no per-step confirmation wait.
            int remaining = (targetIndex - anchor + n) % n;
            for (int i = 0; i < remaining; i++)
            {
                // Always leave the fixed gap before EVERY burst press: the first burst press must
                // not be sent immediately after the press that produced the anchor (that race can
                // drop the chord). The gap also separates each subsequent press.
                env.Sleep(BurstGapMs);
                if (!SendOne(env, out error)) return error;
            }

            // Settle/verify: the final state must show the target language (and exact HKL for a
            // layout target). Waiting here only reports success/failure; no more keys are sent.
            long finalHkl = hkl;
            int verifyWaited = 0;
            while (true)
            {
                string readError;
                if (!env.TryGetLayout(fg, out finalHkl, out readError))
                {
                    error = string.IsNullOrEmpty(readError) ? "读取输入法布局失败。" : readError;
                    return error;
                }
                bool langOk = (int)(finalHkl & 0xFFFF) == targetLang;
                bool layoutOk = !target.IsLayout || target.Hkl == 0 || finalHkl == target.Hkl;
                if (langOk && layoutOk) return null;
                if (verifyWaited >= VerifyWaitMs) break;
                env.Sleep(PollIntervalMs);
                verifyWaited += PollIntervalMs;
            }
            return "切换后当前语言或键盘布局与目标不一致，请重试。";
        }

        private static int FindAnchorIndex(InputCatalog catalog, long beforeHkl, long afterHkl)
        {
            int beforeLang = (int)(beforeHkl & 0xFFFF);
            int afterLang = (int)(afterHkl & 0xFFFF);
            if (afterLang != beforeLang)
            {
                // Entering another language always lands on that language group's first item.
                for (int i = 0; i < catalog.Profiles.Length; i++)
                {
                    InputProfile p = catalog.Profiles[i];
                    if (p != null && (int)p.LangId == afterLang) return i;
                }
                return -1;
            }
            // Same language, different HKL: the state changed to a specific layout item.
            for (int i = 0; i < catalog.Profiles.Length; i++)
            {
                InputProfile p = catalog.Profiles[i];
                if (p != null && p.IsLayout && p.Hkl == afterHkl) return i;
            }
            return -1;
        }

        private static bool SendOne(SwitchEnvironment env, out string error)
        {
            error = null;
            int sendError;
            bool sent;
            try { sent = env.SendWinSpace(out sendError); }
            catch (Exception ex) { error = "发送 Win+Space 失败：" + ex.Message; return false; }
            if (!sent)
            {
                error = "发送 Win+Space 失败（Win32 错误 " + sendError.ToString(CultureInfo.InvariantCulture) + "）。";
                return false;
            }
            return true;
        }

        private static bool ReadLayout(SwitchEnvironment env, IntPtr fg, out long hkl, out string error)
        {
            hkl = 0;
            error = null;
            long value;
            string readError;
            bool ok;
            try { ok = env.TryGetLayout(fg, out value, out readError); }
            catch (Exception ex) { error = "读取输入法布局失败：" + ex.Message; return false; }
            if (!ok) { error = string.IsNullOrEmpty(readError) ? "读取输入法布局失败。" : readError; return false; }
            if (value == 0) { error = "读不到输入法布局。"; return false; }
            hkl = value;
            return true;
        }

        private static int LanguageKindOfLangId(ushort langId)
        {
            int primary = ((int)langId) & 0x03FF;
            if (primary == 0x04) return 1; // Chinese family
            if (primary == 0x09) return 2; // English family
            return 0;
        }

        private static int LanguageKindOfHkl(long hkl)
        {
            return LanguageKindOfLangId((ushort)(hkl & 0xFFFF));
        }

        private static bool IsSameProfile(InputProfile a, InputProfile b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a.ProfileType != b.ProfileType || a.LangId != b.LangId || a.Hkl != b.Hkl) return false;
            if (a.IsLayout) return true;
            return a.GuidProfile == b.GuidProfile;
        }
    }

    // ---------- TSF COM declarations ----------

    [StructLayout(LayoutKind.Sequential)]
    internal struct TF_INPUTPROCESSORPROFILE
    {
        public uint dwProfileType;
        public ushort langid;
        public Guid clsid;
        public Guid guidProfile;
        public Guid catid;
        public IntPtr hklSubstitute;
        public uint dwCaps;
        public IntPtr hkl;
        public uint dwFlags;
    }

    [ComImport, Guid("71c6e74d-0f28-11d8-a82a-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumTfInputProcessorProfiles
    {
        [PreserveSig] int Clone(out IEnumTfInputProcessorProfiles ppEnum);
        [PreserveSig] int Next(uint ulCount, out TF_INPUTPROCESSORPROFILE pProfile, out uint pcFetch);
        [PreserveSig] int Reset();
        [PreserveSig] int Skip(uint ulCount);
    }

    [ComImport, Guid("1f02b6c5-7842-4ee6-8a0b-9a24183a95ca"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ITfInputProcessorProfiles
    {
        [PreserveSig] int Register(ref Guid rclsid);
        [PreserveSig] int Unregister(ref Guid rclsid);
        [PreserveSig] int AddLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, IntPtr pchDesc, uint cchDesc, IntPtr pchIconFile, uint cchFile, uint uIconIndex);
        [PreserveSig] int RemoveLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile);
        [PreserveSig] int EnumInputProcessorInfo(out IntPtr ppEnum);
        [PreserveSig] int GetDefaultLanguageProfile(ushort langid, ref Guid catid, out Guid pclsid, out Guid pguidProfile);
        [PreserveSig] int SetDefaultLanguageProfile(ushort langid, ref Guid rclsid, ref Guid guidProfiles);
        [PreserveSig] int ActivateLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guidProfiles);
        [PreserveSig] int GetActiveLanguageProfile(ref Guid rclsid, out ushort plangid, out Guid pguidProfile);
        [PreserveSig] int GetLanguageProfileDescription(ref Guid rclsid, ushort langid, ref Guid guidProfile, [MarshalAs(UnmanagedType.BStr)] out string pbstrProfile);
        [PreserveSig] int GetCurrentLanguage(out ushort plangid);
        [PreserveSig] int ChangeCurrentLanguage(ushort langid);
        [PreserveSig] int GetLanguageList(out IntPtr ppLangId, out uint pulCount);
        [PreserveSig] int EnumLanguageProfiles(ushort langid, out IntPtr ppEnum);
        [PreserveSig] int EnableLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, int fEnable);
        [PreserveSig] int IsEnabledLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, out int pfEnable);
        [PreserveSig] int EnableLanguageProfileByDefault(ref Guid rclsid, ushort langid, ref Guid guidProfile, int fEnable);
        [PreserveSig] int SubstituteKeyboardLayout(ref Guid rclsid, ushort langid, ref Guid guidProfile, IntPtr hKL);
    }

    [ComImport, Guid("71c6e74c-0f28-11d8-a82a-00065b84435c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ITfInputProcessorProfileMgr
    {
        [PreserveSig] int ActivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
        [PreserveSig] int DeactivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
        [PreserveSig] int GetProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, out TF_INPUTPROCESSORPROFILE pProfile);
        [PreserveSig] int EnumProfiles(ushort langid, out IEnumTfInputProcessorProfiles ppEnum);
        [PreserveSig] int ReleaseInputProcessor(ref Guid rclsid, uint dwFlags);
        [PreserveSig] int RegisterProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, IntPtr pchDesc, uint cchDesc, IntPtr pchIconFile, uint cchFile, uint uIconIndex, IntPtr hklsubstitute, uint dwPreferredLayout, int bEnabledByDefault, uint dwFlags);
        [PreserveSig] int UnregisterProfile(ref Guid rclsid, ushort langid, ref Guid guidProfile, uint dwFlags);
        [PreserveSig] int GetActiveProfile(ref Guid catid, out TF_INPUTPROCESSORPROFILE pProfile);
    }

    // ---------------------------------------------------------------------
    // Configuration + simple INI store
    // ---------------------------------------------------------------------

    /// <summary>
    /// Selectable frame-rate caps. All rates are paced on DWM composition
    /// (DwmFlush), so updates align with the display's vertical refresh; the
    /// chosen rate only limits how many compositions produce a new frame.
    /// </summary>
    internal static class RefreshRateCatalog
    {
        public static readonly int[] Values = new int[] { 60, 75, 90, 120, 144, 165, 240, 360 };

        public static bool IsValid(int hz)
        {
            for (int i = 0; i < Values.Length; i++) if (Values[i] == hz) return true;
            return false;
        }

        public static int Normalize(int hz)
        {
            return IsValid(hz) ? hz : ImeIndicatorDefaults.RefreshRate;
        }

    }

    internal sealed class IndicatorConfig
    {
        public string Style;
        public int Size;
        public int Opacity;
        public bool Animate;
        public bool Easing;
        public int RefreshRate;
        public bool HideWithCursor;
        public string Palette;
        public string CustomZhColor;
        public bool Enabled;
        public int IndicatorAngle;
        public int Gap;
        public int ShadowAngle;
        public int ShadowDistance;

        public IndicatorConfig()
        {
            Style = ImeIndicatorDefaults.Style;
            IndicatorAngle = ImeIndicatorDefaults.IndicatorAngle;
            Size = ImeIndicatorDefaults.Size;
            Opacity = ImeIndicatorDefaults.Opacity;
            Animate = ImeIndicatorDefaults.Animate;
            Easing = ImeIndicatorDefaults.Easing;
            RefreshRate = ImeIndicatorDefaults.RefreshRate;
            HideWithCursor = ImeIndicatorDefaults.HideWithCursor;
            Palette = ImeIndicatorDefaults.Palette;
            CustomZhColor = ImeIndicatorDefaults.CustomZhColor;
            Enabled = ImeIndicatorDefaults.Enabled;
            Gap = ImeIndicatorDefaults.Gap;
            ShadowAngle = ImeIndicatorDefaults.ShadowAngle;
            ShadowDistance = ImeIndicatorDefaults.ShadowDistance;
        }

        public IndicatorConfig Clone()
        {
            IndicatorConfig c = new IndicatorConfig();
            c.Style = Style;
            c.IndicatorAngle = IndicatorAngle;
            c.Size = Size;
            c.Opacity = Opacity;
            c.Animate = Animate;
            c.Easing = Easing;
            c.RefreshRate = RefreshRate;
            c.HideWithCursor = HideWithCursor;
            c.Palette = Palette;
            c.CustomZhColor = CustomZhColor;
            c.Enabled = Enabled;
            c.Gap = Gap;
            c.ShadowAngle = ShadowAngle;
            c.ShadowDistance = ShadowDistance;
            return c;
        }
    }

    internal static class IndicatorConfigStore
    {
        public static int NormalizeSize(int value)
        {
            if (value < ImeIndicatorDefaults.MinSize) value = ImeIndicatorDefaults.MinSize;
            if (value > ImeIndicatorDefaults.MaxSize) value = ImeIndicatorDefaults.MaxSize;
            // Snap to the slider's 5% step.
            int offset = value - ImeIndicatorDefaults.MinSize;
            int steps = (int)Math.Round(offset / (double)ImeIndicatorDefaults.SizeStep, MidpointRounding.AwayFromZero);
            int snapped = ImeIndicatorDefaults.MinSize + steps * ImeIndicatorDefaults.SizeStep;
            if (snapped < ImeIndicatorDefaults.MinSize) snapped = ImeIndicatorDefaults.MinSize;
            if (snapped > ImeIndicatorDefaults.MaxSize) snapped = ImeIndicatorDefaults.MaxSize;
            return snapped;
        }

        public static int NormalizeRefreshRate(int value)
        {
            return RefreshRateCatalog.Normalize(value);
        }

        public static int NormalizeOpacity(int value)
        {
            if (value < ImeIndicatorDefaults.MinOpacity) value = ImeIndicatorDefaults.MinOpacity;
            if (value > ImeIndicatorDefaults.MaxOpacity) value = ImeIndicatorDefaults.MaxOpacity;
            int offset = value - ImeIndicatorDefaults.MinOpacity;
            int steps = (int)Math.Round(offset / (double)ImeIndicatorDefaults.OpacityStep, MidpointRounding.AwayFromZero);
            int snapped = ImeIndicatorDefaults.MinOpacity + steps * ImeIndicatorDefaults.OpacityStep;
            if (snapped < ImeIndicatorDefaults.MinOpacity) snapped = ImeIndicatorDefaults.MinOpacity;
            if (snapped > ImeIndicatorDefaults.MaxOpacity) snapped = ImeIndicatorDefaults.MaxOpacity;
            return snapped;
        }

        public static int NormalizeGap(int value)
        {
            if (value < ImeIndicatorDefaults.MinGap) value = ImeIndicatorDefaults.MinGap;
            if (value > ImeIndicatorDefaults.MaxGap) value = ImeIndicatorDefaults.MaxGap;
            int offset = value - ImeIndicatorDefaults.MinGap;
            int steps = (int)Math.Round(offset / (double)ImeIndicatorDefaults.GapStep, MidpointRounding.AwayFromZero);
            int snapped = ImeIndicatorDefaults.MinGap + steps * ImeIndicatorDefaults.GapStep;
            if (snapped < ImeIndicatorDefaults.MinGap) snapped = ImeIndicatorDefaults.MinGap;
            if (snapped > ImeIndicatorDefaults.MaxGap) snapped = ImeIndicatorDefaults.MaxGap;
            return snapped;
        }

        public static int NormalizeIndicatorAngle(int value)
        {
            if (value < ImeIndicatorDefaults.MinIndicatorAngle) value = ImeIndicatorDefaults.MinIndicatorAngle;
            if (value > ImeIndicatorDefaults.MaxIndicatorAngle) value = ImeIndicatorDefaults.MaxIndicatorAngle;
            return value;
        }

        public static int NormalizeShadowAngle(int value)
        {
            if (value < ImeIndicatorDefaults.MinShadowAngle) value = ImeIndicatorDefaults.MinShadowAngle;
            if (value > ImeIndicatorDefaults.MaxShadowAngle) value = ImeIndicatorDefaults.MaxShadowAngle;
            int offset = value - ImeIndicatorDefaults.MinShadowAngle;
            int steps = (int)Math.Round(offset / (double)ImeIndicatorDefaults.ShadowAngleStep, MidpointRounding.AwayFromZero);
            int snapped = ImeIndicatorDefaults.MinShadowAngle + steps * ImeIndicatorDefaults.ShadowAngleStep;
            if (snapped < ImeIndicatorDefaults.MinShadowAngle) snapped = ImeIndicatorDefaults.MinShadowAngle;
            if (snapped > ImeIndicatorDefaults.MaxShadowAngle) snapped = ImeIndicatorDefaults.MaxShadowAngle;
            return snapped;
        }

        public static int NormalizeShadowDistance(int value)
        {
            if (value < ImeIndicatorDefaults.MinShadowDistance) value = ImeIndicatorDefaults.MinShadowDistance;
            if (value > ImeIndicatorDefaults.MaxShadowDistance) value = ImeIndicatorDefaults.MaxShadowDistance;
            return value;
        }

        private static bool ParseBool(string text, bool fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            string key = text.Trim().ToLowerInvariant();
            if (key == "1" || key == "true" || key == "yes" || key == "on") return true;
            if (key == "0" || key == "false" || key == "no" || key == "off") return false;
            return fallback;
        }

        private static int ParseInt(string text, int fallback)
        {
            int value;
            if (!int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return fallback;
            return value;
        }

        public static IndicatorConfig Load(string path)
        {
            IndicatorConfig cfg = new IndicatorConfig();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return cfg;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch { return cfg; }
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line == null) continue;
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith(";", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string value = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "style": cfg.Style = StyleCatalog.Normalize(value); break;
                    case "indicatorangle": cfg.IndicatorAngle = NormalizeIndicatorAngle(ParseInt(value, cfg.IndicatorAngle)); break;
                    case "size": cfg.Size = NormalizeSize(ParseInt(value, cfg.Size)); break;
                    case "opacity": cfg.Opacity = NormalizeOpacity(ParseInt(value, cfg.Opacity)); break;
                    case "animate": cfg.Animate = ParseBool(value, cfg.Animate); break;
                    case "easing": cfg.Easing = ParseBool(value, cfg.Easing); break;
                    case "refreshrate": cfg.RefreshRate = NormalizeRefreshRate(ParseInt(value, cfg.RefreshRate)); break;
                    case "hidewithcursor": cfg.HideWithCursor = ParseBool(value, cfg.HideWithCursor); break;
                    case "palette": cfg.Palette = PaletteCatalog.Normalize(value); break;
                    case "customzhcolor":
                        {
                            string hex;
                            if (ImeColor.TryNormalizeHex(value, out hex)) cfg.CustomZhColor = hex;
                            break;
                        }
                    case "enabled": cfg.Enabled = ParseBool(value, cfg.Enabled); break;
                    case "gap": cfg.Gap = NormalizeGap(ParseInt(value, cfg.Gap)); break;
                    case "shadowangle": cfg.ShadowAngle = NormalizeShadowAngle(ParseInt(value, cfg.ShadowAngle)); break;
                    case "shadowdistance": cfg.ShadowDistance = NormalizeShadowDistance(ParseInt(value, cfg.ShadowDistance)); break;
                    default: break;
                }
            }
            return cfg;
        }

        public static void Save(string path, IndicatorConfig cfg)
        {
            if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("插件数据目录不可用。");
            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) throw new DirectoryNotFoundException("插件数据目录不存在：" + directory);
            string temp = path + ".tmp";
            StringBuilder sb = new StringBuilder();
            sb.Append("style=").Append(StyleCatalog.Normalize(cfg.Style)).Append('\n');
            sb.Append("indicatorAngle=").Append(NormalizeIndicatorAngle(cfg.IndicatorAngle).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("size=").Append(NormalizeSize(cfg.Size).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("opacity=").Append(NormalizeOpacity(cfg.Opacity).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("animate=").Append(cfg.Animate ? "1" : "0").Append('\n');
            sb.Append("easing=").Append(cfg.Easing ? "1" : "0").Append('\n');
            sb.Append("refreshRate=").Append(NormalizeRefreshRate(cfg.RefreshRate).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("hideWithCursor=").Append(cfg.HideWithCursor ? "1" : "0").Append('\n');
            sb.Append("palette=").Append(PaletteCatalog.Normalize(cfg.Palette)).Append('\n');
            string color;
            if (!ImeColor.TryNormalizeHex(cfg.CustomZhColor, out color)) color = ImeIndicatorDefaults.CustomZhColor;
            sb.Append("customZhColor=").Append(color).Append('\n');
            sb.Append("enabled=").Append(cfg.Enabled ? "1" : "0").Append('\n');
            sb.Append("gap=").Append(NormalizeGap(cfg.Gap).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("shadowAngle=").Append(NormalizeShadowAngle(cfg.ShadowAngle).ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("shadowDistance=").Append(NormalizeShadowDistance(cfg.ShadowDistance).ToString(CultureInfo.InvariantCulture)).Append('\n');
            try
            {
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(temp, path, null); }
                    catch
                    {
                        // Some file systems do not implement Replace; fall back to
                        // delete + move inside the plugin's own folder.
                        File.Delete(path);
                        File.Move(temp, path);
                    }
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                throw;
            }
        }
    }

    internal static class PluginLog
    {
        private static readonly object _lock = new object();
        private static string _logPath;

        public static void Init(string dataDirectory)
        {
            try { _logPath = string.IsNullOrEmpty(dataDirectory) ? null : Path.Combine(dataDirectory, "ime-indicator.log"); }
            catch { _logPath = null; }
        }

        public static void Error(string message)
        {
            string path = _logPath;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                lock (_lock)
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) return;
                    if (File.Exists(path))
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(path);
                            if (fi.Length > 256 * 1024) File.Delete(path);
                        }
                        catch { }
                    }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + (message ?? "") + "\n";
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------
    // Plugin entry, one action, settings schema + controller + preview
    // ---------------------------------------------------------------------

    public sealed class ImeToolsPlugin : IPlugin, IPluginHosted, IPluginWithSettingsSchema,
        IPluginSettingsSchemaController, IPluginSettingsPreview, IPluginLifecycle
    {
        private readonly object _sync = new object();
        private IndicatorConfig _config = new IndicatorConfig();
        private string _iniPath;
        private IndicatorService _service;
        private InputCatalog _catalog;
        private bool _shutdown;

        public string Id { get { return "com.capslocklite.ime.tools"; } }
        public string Name { get { return "输入法工具"; } }
        public string Version { get { return "2.1.4"; } }
        public string Author { get { return "CapsLock Lite 社区"; } }
        public string Description { get { return "合并输入法切换与中英指示器：一个动作按「选项」目标输入法切换，另一个开关鼠标旁的中英指示器；中英只看 Windows 当前输入语言（中文输入法显示「中」，英文键盘布局显示「英」），可调整距光标距离与外观。"; } }

        public IPluginAction[] CreateActions()
        {
            InputCatalog catalog;
            lock (_sync)
            {
                if (_catalog == null) RefreshCatalogLocked();
                catalog = _catalog;
            }
            return new IPluginAction[]
            {
                new SwitchImeAction(this, catalog),
                new ToggleIndicatorAction(this)
            };
        }

        public void Initialize(PluginHostInfo host)
        {
            if (host == null) return;
            InitializeCore(host.DataDirectory);
        }

        private static string FindLegacyIni(string dataDirectory)
        {
            try
            {
                string parent = Path.GetDirectoryName(dataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrEmpty(parent))
                {
                    string sibling = Path.Combine(parent, "com.capslocklite.ime.indicator", "ime-indicator.ini");
                    if (File.Exists(sibling)) return sibling;
                }
            }
            catch { }
            try
            {
                // The real host data directory lives at
                // %APPDATA%\CapsLockLite\plugins\<plugin id>, so its sibling is
                // already covered above. Only fall back to the known app-data
                // folder for data directories inside that same plugins root; a
                // test or portable directory must never import real user settings.
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string pluginsRoot = Path.Combine(appData, "CapsLockLite", "plugins");
                string dir = Path.GetFullPath(dataDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string root = Path.GetFullPath(pluginsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (dir.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    string fallback = Path.Combine(root, "com.capslocklite.ime.indicator", "ime-indicator.ini");
                    if (File.Exists(fallback) && !string.Equals(Path.GetFullPath(fallback), Path.GetFullPath(Path.Combine(dir, "ime-indicator.ini")), StringComparison.OrdinalIgnoreCase))
                        return fallback;
                }
            }
            catch { }
            return null;
        }

        private void RefreshCatalogLocked()
        {
            _catalog = InputCatalog.Enumerate();
            if (!string.IsNullOrEmpty(_catalog.Error)) PluginLog.Error("读取输入法列表失败：" + _catalog.Error);
        }

        internal void InitializeCore(string dataDirectory)
        {
            if (string.IsNullOrEmpty(dataDirectory)) throw new InvalidOperationException("插件数据目录不可用。");
            lock (_sync)
            {
                if (_service != null) return;
                Directory.CreateDirectory(dataDirectory);
                _iniPath = Path.Combine(dataDirectory, "ime-tools.ini");
                PluginLog.Init(dataDirectory);
                IndicatorConfig loaded;
                if (File.Exists(_iniPath))
                {
                    loaded = IndicatorConfigStore.Load(_iniPath);
                }
                else
                {
                    loaded = new IndicatorConfig();
                    string legacy = FindLegacyIni(dataDirectory);
                    if (legacy != null)
                    {
                        loaded = IndicatorConfigStore.Load(legacy);
                        try { IndicatorConfigStore.Save(_iniPath, loaded); }
                        catch (Exception ex) { PluginLog.Error("迁移旧指示器配置失败：" + ex.Message); }
                    }
                }
                _config = loaded;
                RefreshCatalogLocked();
                _service = new IndicatorService();
                _service.UpdateConfig(_config.Clone());
                if (_config.Enabled)
                {
                    string error;
                    if (!_service.TrySetEnabled(true, out error)) PluginLog.Error("启动中英指示器失败：" + error);
                }
            }
        }

        public PluginSettingsSchema CreateSettingsSchema()
        {
            IndicatorConfig cfg;
            lock (_sync)
            {
                cfg = _config.Clone();
            }

            PluginSettingsSchema schema = new PluginSettingsSchema();
            schema.Title = "输入法工具";
            schema.Description = "「切换指定输入法」在快捷键的「选项」下拉框里选择目标；「开关中英指示器」显示在鼠标旁，中英只看 Windows 当前输入语言（中文输入法显示「中」，英文键盘布局显示「英」）。下面只调整指示器外观；配色只属于指示器，不随软件主题改变。";
            schema.UseHostStorage = false;
            schema.PreviewTitle = "外观预览（中 / 英）";
            schema.PreviewHeight = 188;

            // ---- card 1: style + size ----
            PluginSettingsSection styleSection = new PluginSettingsSection();
            styleSection.Title = "样式与尺寸";

            PluginSettingField styleField = new PluginSettingField();
            styleField.Key = "style";
            styleField.Label = "显示样式";
            styleField.Description = "默认墨印。五套样式的切换动画见设计图；这里选择后立即应用。";
            styleField.Kind = PluginSettingKind.Choice;
            styleField.Editor = PluginSettingEditor.Segmented;
            styleField.DefaultValue = StyleCatalog.Normalize(cfg.Style);
            IndicatorStyle[] styles = StyleCatalog.All;
            for (int i = 0; i < styles.Length; i++)
                styleField.Options.Add(new PluginSettingOption { Value = styles[i].Id, Label = styles[i].Name });

            PluginSettingField sizeField = new PluginSettingField();
            sizeField.Key = "size";
            sizeField.Label = "显示尺寸";
            sizeField.Description = "按显示器 DPI 等比缩放；靠近指针的净空不随尺寸放大。";
            sizeField.Kind = PluginSettingKind.Slider;
            sizeField.Minimum = ImeIndicatorDefaults.MinSize;
            sizeField.Maximum = ImeIndicatorDefaults.MaxSize;
            sizeField.Increment = ImeIndicatorDefaults.SizeStep;
            sizeField.Unit = "%";
            sizeField.DefaultValue = IndicatorConfigStore.NormalizeSize(cfg.Size).ToString(CultureInfo.InvariantCulture);

            PluginSettingField angleField = new PluginSettingField();
            angleField.Key = "indicatorAngle";
            angleField.Label = "指示器方位";
            angleField.Description = "0° 在光标右侧（默认），90° 在下方，180° 在左侧，270° 在上方，按屏幕坐标顺时针增加；360° 与 0° 相同。可停在任意角度；靠边放不下时自动翻到反方向，仍放不下则留在工作区内。";
            angleField.Kind = PluginSettingKind.Slider;
            angleField.Minimum = ImeIndicatorDefaults.MinIndicatorAngle;
            angleField.Maximum = ImeIndicatorDefaults.MaxIndicatorAngle;
            angleField.Increment = ImeIndicatorDefaults.IndicatorAngleStep;
            angleField.Unit = "°";
            angleField.DefaultValue = IndicatorConfigStore.NormalizeIndicatorAngle(cfg.IndicatorAngle).ToString(CultureInfo.InvariantCulture);

            PluginSettingField gapField = new PluginSettingField();
            gapField.Key = "gap";
            gapField.Label = "距光标距离";
            gapField.Description = "在默认避让净空之外额外增加的间距，水平和垂直同时生效；按显示器 DPI 缩放，0 为当前贴放位置。";
            gapField.Kind = PluginSettingKind.Slider;
            gapField.Minimum = ImeIndicatorDefaults.MinGap;
            gapField.Maximum = ImeIndicatorDefaults.MaxGap;
            gapField.Increment = ImeIndicatorDefaults.GapStep;
            gapField.Unit = "px";
            gapField.DefaultValue = IndicatorConfigStore.NormalizeGap(cfg.Gap).ToString(CultureInfo.InvariantCulture);

            PluginSettingField shadowAngleField = new PluginSettingField();
            shadowAngleField.Key = "shadowAngle";
            shadowAngleField.Label = "投影角度";
            shadowAngleField.Description = "投影相对指示器的方向：0° 向右、90° 向下、180° 向左、270° 向上，按屏幕坐标顺时针增加。";
            shadowAngleField.Kind = PluginSettingKind.Slider;
            shadowAngleField.Minimum = ImeIndicatorDefaults.MinShadowAngle;
            shadowAngleField.Maximum = ImeIndicatorDefaults.MaxShadowAngle;
            shadowAngleField.Increment = ImeIndicatorDefaults.ShadowAngleStep;
            shadowAngleField.Unit = "°";
            shadowAngleField.DefaultValue = IndicatorConfigStore.NormalizeShadowAngle(cfg.ShadowAngle).ToString(CultureInfo.InvariantCulture);

            PluginSettingField shadowDistanceField = new PluginSettingField();
            shadowDistanceField.Key = "shadowDistance";
            shadowDistanceField.Label = "投影距离";
            shadowDistanceField.Description = "投影偏移的远近，随指示器尺寸和屏幕 DPI 缩放；0 关闭投影。";
            shadowDistanceField.Kind = PluginSettingKind.Slider;
            shadowDistanceField.Minimum = ImeIndicatorDefaults.MinShadowDistance;
            shadowDistanceField.Maximum = ImeIndicatorDefaults.MaxShadowDistance;
            shadowDistanceField.Increment = ImeIndicatorDefaults.ShadowDistanceStep;
            shadowDistanceField.Unit = "px";
            shadowDistanceField.DefaultValue = IndicatorConfigStore.NormalizeShadowDistance(cfg.ShadowDistance).ToString(CultureInfo.InvariantCulture);

            styleSection.Fields.Add(styleField);
            styleSection.Fields.Add(sizeField);
            styleSection.Fields.Add(angleField);
            styleSection.Fields.Add(gapField);
            styleSection.Fields.Add(shadowAngleField);
            styleSection.Fields.Add(shadowDistanceField);
            schema.Sections.Add(styleSection);

            // ---- card 2: palette + custom Chinese colour ----
            PluginSettingsSection paletteSection = new PluginSettingsSection();
            paletteSection.Title = "配色";
            paletteSection.Description = "指示器的颜色不读取软件主题。英文态永远是固定的暖白中性面；中文态取所选方案的强调色。";

            PluginSettingField paletteField = new PluginSettingField();
            paletteField.Key = "palette";
            paletteField.Label = "配色方案";
            paletteField.Description = "六套预设任选其一；选「自定义」时使用下面的中文颜色。只改颜色值不会自动切换预设。";
            paletteField.Kind = PluginSettingKind.Choice;
            paletteField.DefaultValue = PaletteCatalog.Normalize(cfg.Palette);
            PalettePreset[] presets = PaletteCatalog.Presets;
            for (int i = 0; i < presets.Length; i++)
                paletteField.Options.Add(new PluginSettingOption { Value = presets[i].Id, Label = presets[i].Name });
            paletteField.Options.Add(new PluginSettingOption { Value = PaletteCatalog.CustomId, Label = "自定义" });

            PluginSettingField colorField = new PluginSettingField();
            colorField.Key = "customZhColor";
            colorField.Label = "自定义中文色";
            colorField.Description = "只影响配色方案为「自定义」时的中文强调面；字色自动取纯黑或纯白。修改后请确认上方方案已切到「自定义」。";
            colorField.Kind = PluginSettingKind.Color;
            string normalizedColor;
            if (!ImeColor.TryNormalizeHex(cfg.CustomZhColor, out normalizedColor)) normalizedColor = ImeIndicatorDefaults.CustomZhColor;
            colorField.DefaultValue = normalizedColor;
            for (int i = 0; i < presets.Length; i++)
                colorField.Options.Add(new PluginSettingOption { Value = presets[i].Hex, Label = presets[i].Name });

            paletteSection.Fields.Add(paletteField);
            paletteSection.Fields.Add(colorField);
            schema.Sections.Add(paletteSection);

            // ---- card 3: opacity + animation ----
            PluginSettingsSection displaySection = new PluginSettingsSection();
            displaySection.Title = "显示";
            displaySection.Description = "因权限限制，指示器无法在系统层级界面（如开始菜单、磁贴、任务栏弹层）之上置顶。";

            PluginSettingField opacityField = new PluginSettingField();
            opacityField.Key = "opacity";
            opacityField.Label = "不透明度";
            opacityField.Description = "只影响鼠标旁的悬浮层；数值越低越淡，仍会保留完整的换字动画。";
            opacityField.Kind = PluginSettingKind.Slider;
            opacityField.Minimum = ImeIndicatorDefaults.MinOpacity;
            opacityField.Maximum = ImeIndicatorDefaults.MaxOpacity;
            opacityField.Increment = ImeIndicatorDefaults.OpacityStep;
            opacityField.Unit = "%";
            opacityField.DefaultValue = IndicatorConfigStore.NormalizeOpacity(cfg.Opacity).ToString(CultureInfo.InvariantCulture);

            PluginSettingField animateField = new PluginSettingField();
            animateField.Key = "animate";
            animateField.Label = "过渡动画";
            animateField.Description = "开启时换字播放平滑变形；关闭后直接切到目标语言，指针跟随仍然平滑。";
            animateField.Kind = PluginSettingKind.Toggle;
            animateField.DefaultValue = cfg.Animate ? "1" : "0";

            PluginSettingField easingField = new PluginSettingField();
            easingField.Key = "easing";
            easingField.Label = "中英指示器缓动";
            easingField.Description = "开启时指示器以很轻的缓动跟随光标（时间常数约 16ms），靠边换位也更柔和；关闭后位置跟随不等待刷新节拍，立即钉在光标旁，没有延迟和阻尼。";
            easingField.Kind = PluginSettingKind.Toggle;
            easingField.DefaultValue = cfg.Easing ? "1" : "0";

            PluginSettingField refreshField = new PluginSettingField();
            refreshField.Key = "refreshRate";
            refreshField.Label = "高刷屏适配";
            refreshField.Description = "按所选刷新率节流指示器跟随与换字动画，由桌面窗口管理器（DWM）的垂直同步驱动，使更新与屏幕合成对齐，减少重复帧和跳帧。所选刷新率高于显示器或系统合成频率时不会更流畅，只会增加少量占用。";
            refreshField.Kind = PluginSettingKind.Choice;
            refreshField.DefaultValue = IndicatorConfigStore.NormalizeRefreshRate(cfg.RefreshRate).ToString(CultureInfo.InvariantCulture);
            int[] refreshRates = RefreshRateCatalog.Values;
            for (int i = 0; i < refreshRates.Length; i++)
            {
                refreshField.Options.Add(new PluginSettingOption
                {
                    Value = refreshRates[i].ToString(CultureInfo.InvariantCulture),
                    Label = refreshRates[i].ToString(CultureInfo.InvariantCulture) + " Hz" + (refreshRates[i] == 60 ? "（标准）" : string.Empty)
                });
            }

            PluginSettingField cursorHideField = new PluginSettingField();
            cursorHideField.Key = "hideWithCursor";
            cursorHideField.Label = "鼠标隐藏时同步隐藏";
            cursorHideField.Description = "鼠标指针被系统或程序隐藏时（例如全屏视频自动隐藏指针）让指示器淡出，指针重新出现后淡入。Windows 的“打字时隐藏指针”、触摸/手写输入等也会触发。";
            cursorHideField.Kind = PluginSettingKind.Toggle;
            cursorHideField.DefaultValue = cfg.HideWithCursor ? "1" : "0";

            displaySection.Fields.Add(opacityField);
            displaySection.Fields.Add(animateField);
            displaySection.Fields.Add(easingField);
            displaySection.Fields.Add(refreshField);
            displaySection.Fields.Add(cursorHideField);
            schema.Sections.Add(displaySection);

            return schema;
        }

        public string ApplySetting(string key, string value)
        {
            if (key == null) throw new ArgumentException("设置项不能为空。");
            lock (_sync)
            {
                if (_shutdown) throw new InvalidOperationException("插件已停止。");
                if (_service == null || string.IsNullOrEmpty(_iniPath)) throw new InvalidOperationException("插件尚未初始化。");
                string name = key.Trim();
                IndicatorConfig next = _config.Clone();
                string canonical;
                switch (name.ToLowerInvariant())
                {
                    case "style":
                        {
                            string styleId = (value ?? "").Trim().ToLowerInvariant();
                            if (!StyleCatalog.IsValid(styleId)) throw new ArgumentException("未知的样式。");
                            next.Style = styleId;
                            canonical = styleId;
                            break;
                        }
                    case "indicatorangle":
                        {
                            int angle;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out angle))
                                throw new ArgumentException("指示器方位必须是 0 到 360 之间的整数角度。");
                            angle = IndicatorConfigStore.NormalizeIndicatorAngle(angle);
                            next.IndicatorAngle = angle;
                            canonical = angle.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "gap":
                        {
                            int gap;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out gap))
                                throw new ArgumentException("距光标距离必须是 0 到 150 之间的整数（步进 1）。");
                            gap = IndicatorConfigStore.NormalizeGap(gap);
                            next.Gap = gap;
                            canonical = gap.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "shadowangle":
                        {
                            int angle;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out angle))
                                throw new ArgumentException("投影角度必须是 0 到 360 之间的整数（步进 15°）。");
                            angle = IndicatorConfigStore.NormalizeShadowAngle(angle);
                            next.ShadowAngle = angle;
                            canonical = angle.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "shadowdistance":
                        {
                            int distance;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out distance))
                                throw new ArgumentException("投影距离必须是 0 到 24 之间的整数像素。");
                            distance = IndicatorConfigStore.NormalizeShadowDistance(distance);
                            next.ShadowDistance = distance;
                            canonical = distance.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "size":
                        {
                            int size;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
                                throw new ArgumentException("显示尺寸必须是 80 到 200 之间的整数（步进 5%）。");
                            size = IndicatorConfigStore.NormalizeSize(size);
                            next.Size = size;
                            canonical = size.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "opacity":
                        {
                            int opacity;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out opacity))
                                throw new ArgumentException("不透明度必须是 60 到 100 之间的整数。");
                            opacity = IndicatorConfigStore.NormalizeOpacity(opacity);
                            next.Opacity = opacity;
                            canonical = opacity.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "animate":
                        {
                            string raw = (value ?? "").Trim().ToLowerInvariant();
                            bool enabled;
                            if (raw == "1" || raw == "true" || raw == "on") enabled = true;
                            else if (raw == "0" || raw == "false" || raw == "off") enabled = false;
                            else throw new ArgumentException("过渡动画只能取开启或关闭。");
                            next.Animate = enabled;
                            canonical = enabled ? "1" : "0";
                            break;
                        }
                    case "easing":
                        {
                            string raw = (value ?? "").Trim().ToLowerInvariant();
                            bool enabled;
                            if (raw == "1" || raw == "true" || raw == "on") enabled = true;
                            else if (raw == "0" || raw == "false" || raw == "off") enabled = false;
                            else throw new ArgumentException("中英指示器缓动只能取开启或关闭。");
                            next.Easing = enabled;
                            canonical = enabled ? "1" : "0";
                            break;
                        }
                    case "refreshrate":
                        {
                            int rate;
                            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rate) || !RefreshRateCatalog.IsValid(rate))
                                throw new ArgumentException("高刷屏适配只支持 60、75、90、120、144、165、240、360 Hz。");
                            next.RefreshRate = rate;
                            canonical = rate.ToString(CultureInfo.InvariantCulture);
                            break;
                        }
                    case "hidewithcursor":
                        {
                            string raw = (value ?? "").Trim().ToLowerInvariant();
                            bool hide;
                            if (raw == "1" || raw == "true" || raw == "on") hide = true;
                            else if (raw == "0" || raw == "false" || raw == "off") hide = false;
                            else throw new ArgumentException("鼠标隐藏时同步隐藏只能取开启或关闭。");
                            next.HideWithCursor = hide;
                            canonical = hide ? "1" : "0";
                            break;
                        }
                    case "palette":
                        {
                            string paletteId = (value ?? "").Trim().ToLowerInvariant();
                            if (!PaletteCatalog.IsValid(paletteId)) throw new ArgumentException("未知的配色方案。");
                            next.Palette = paletteId;
                            canonical = paletteId;
                            break;
                        }
                    case "customzhcolor":
                        {
                            string hex;
                            if (!ImeColor.TryNormalizeHex(value, out hex)) throw new ArgumentException("自定义中文色必须是六位 #RRGGBB。");
                            next.CustomZhColor = hex;
                            canonical = hex;
                            break;
                        }
                    default:
                        throw new ArgumentException("未知的设置项：" + key);
                }
                try { IndicatorConfigStore.Save(_iniPath, next); }
                catch (Exception ex) { throw new InvalidOperationException("保存输入法工具配置失败：" + ex.Message, ex); }
                _config = next;
                _service.UpdateConfig(next);
                return canonical;
            }
        }

        public void RunSettingAction(string actionId)
        {
            throw new NotSupportedException("此插件没有设置页按钮动作。");
        }

        public void PaintPreview(Graphics g, Rectangle bounds, PluginThemePalette palette)
        {
            IndicatorConfig cfg;
            lock (_sync) { cfg = _config.Clone(); }
            ImePalette ime = PaletteCatalog.Resolve(cfg.Palette, cfg.CustomZhColor);
            PreviewPainter.Draw(g, bounds, palette, cfg, ime);
        }

        internal void ToggleFromAction(PluginContext context)
        {
            if (context == null) return;
            lock (_sync)
            {
                if (_shutdown || _service == null)
                {
                    context.Error("输入法工具尚未完成初始化。");
                    return;
                }
                bool oldEnabled = _config.Enabled;
                bool nextEnabled = !oldEnabled;
                string error;
                // Start/stop first; if persisting fails, roll the service back so
                // memory, disk and the visible indicator agree.
                if (!_service.TrySetEnabled(nextEnabled, out error))
                {
                    context.Error("无法" + (nextEnabled ? "开启" : "关闭") + "中英指示器：" + (error ?? "未知错误"));
                    return;
                }
                IndicatorConfig next = _config.Clone();
                next.Enabled = nextEnabled;
                try { IndicatorConfigStore.Save(_iniPath, next); }
                catch (Exception ex)
                {
                    string ignored;
                    _service.TrySetEnabled(oldEnabled, out ignored);
                    context.Error("无法保存中英指示器开关状态：" + ex.Message);
                    return;
                }
                _config = next;
                _service.UpdateConfig(next);
                if (nextEnabled)
                    context.Report("中英指示器已开启。");
                else
                    context.Report("中英指示器已关闭。");
            }
        }

        internal void SwitchFromAction(PluginContext context, string param)
        {
            if (context == null) return;
            InputCatalog catalog;
            lock (_sync)
            {
                if (_shutdown) { context.Error("输入法工具尚未完成初始化。"); return; }
                catalog = _catalog ?? InputCatalog.Empty("尚未读取输入法列表。");
            }
            InputProfile selected = null;
            string wanted = param ?? string.Empty;
            for (int i = 0; i < catalog.Profiles.Length; i++)
            {
                if (string.Equals(catalog.Profiles[i].Value, wanted, StringComparison.Ordinal))
                {
                    selected = catalog.Profiles[i];
                    break;
                }
            }
            if (selected == null)
            {
                if (catalog.Profiles.Length == 0)
                {
                    context.Error("没有读到可用的输入法。请确认 Windows 已启用输入法，然后到「插件」页重新加载，或在设置页点「重新读取输入法列表」。"
                        + (string.IsNullOrEmpty(catalog.Error) ? string.Empty : " 枚举失败：" + catalog.Error));
                }
                else
                {
                    context.Error("还没有为这个快捷键选择目标输入法：请编辑快捷键，在「选项」下拉框中选择。");
                }
                return;
            }
            try
            {
                // Deterministic Win+Space stepping (see TipCycleSwitcher): works for both
                // input-method targets and keyboard-layout targets regardless of indicator state.
                bool alreadyTarget = false;
                IndicatorService service;
                lock (_sync) { service = _service; }
                string failure = TipCycleSwitcher.SwitchTo(catalog, selected, SwitchEnvironment.CreateDefault(), out alreadyTarget);
                if (service != null) service.WakeWatcher();
                if (failure != null)
                {
                    context.Error(failure);
                    return;
                }
                if (alreadyTarget) return;
                context.Report("已切换到 " + selected.Name);
            }
            catch (Exception ex)
            {
                context.Error("切换输入法失败：" + ex.Message);
            }
        }

        public void Shutdown()
        {
            IndicatorService service;
            lock (_sync)
            {
                if (_shutdown) return;
                _shutdown = true;
                service = _service;
            }
            if (service != null) service.Shutdown();
        }
    }

    internal sealed class SwitchImeAction : IPluginAction, IPluginParamChoices
    {
        private readonly ImeToolsPlugin _owner;
        private readonly InputProfile[] _profiles;
        private readonly string[] _choices;
        private readonly string _defaultParam;

        public SwitchImeAction(ImeToolsPlugin owner, InputCatalog catalog)
        {
            _owner = owner;
            _profiles = catalog == null || catalog.Profiles == null ? new InputProfile[0] : catalog.Profiles;
            _choices = new string[_profiles.Length];
            for (int i = 0; i < _profiles.Length; i++)
                _choices[i] = _profiles[i].Value + "|" + SafeLabel(_profiles[i].Name);
            _defaultParam = _profiles.Length > 0 ? _profiles[0].Value : string.Empty;
        }

        private static string SafeLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return "未命名输入法";
            string s = name.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length == 0 ? "未命名输入法" : s;
        }

        public string Id { get { return "switch"; } }
        public string Category { get { return "输入法"; } }
        public string Name { get { return "切换指定输入法"; } }
        public string Description { get { return "按固定顺序发送 Win+Space，步进到「选项」下拉框选定的输入法或键盘布局；已在目标键盘布局时不做操作。"; } }
        public ActionParamKind ParamKind { get { return ActionParamKind.Select; } }
        public string DefaultParam { get { return _defaultParam; } }
        public bool Repeatable { get { return false; } }
        public string[] ParamChoices { get { return (string[])_choices.Clone(); } }
        public void Execute(PluginContext context)
        {
            if (context == null) return;
            _owner.SwitchFromAction(context, context.Param);
        }
    }

    internal sealed class ToggleIndicatorAction : IPluginAction
    {
        private readonly ImeToolsPlugin _owner;
        public ToggleIndicatorAction(ImeToolsPlugin owner) { _owner = owner; }
        public string Id { get { return "toggle"; } }
        public string Category { get { return "输入法"; } }
        public string Name { get { return "开关中英指示器"; } }
        public string Description { get { return "开启或关闭鼠标指针旁的输入法中英状态指示器；样式、尺寸与独立配色在插件设置页调整。"; } }
        public ActionParamKind ParamKind { get { return ActionParamKind.None; } }
        public string DefaultParam { get { return ""; } }
        public bool Repeatable { get { return false; } }
        public void Execute(PluginContext context) { _owner.ToggleFromAction(context); }
    }

    // ---------------------------------------------------------------------
    // Animation + drawing helpers
    // ---------------------------------------------------------------------

    internal static class Anim
    {
        public static float Clamp01(float t) { return t < 0f ? 0f : (t > 1f ? 1f : t); }
        public static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        public static float Smooth(float t) { t = Clamp01(t); return t * t * (3f - 2f * t); }
        public static float EaseInOutCubic(float t)
        {
            t = Clamp01(t);
            return t < 0.5f ? 4f * t * t * t : 1f - (float)Math.Pow(-2f * t + 2f, 3) / 2f;
        }
        public static float EaseOutCubic(float t) { t = Clamp01(t); return 1f - (float)Math.Pow(1f - t, 3); }
        public static float EaseInCubic(float t) { t = Clamp01(t); return t * t * t; }
    }

    internal static class Gfx
    {
        private static readonly Color ShadowColor = Color.FromArgb(10, 11, 13);

        public static GraphicsPath RoundPath(float x, float y, float w, float h, float r)
        {
            GraphicsPath path = new GraphicsPath();
            if (w <= 0f || h <= 0f) return path;
            float maxR = Math.Min(w, h) / 2f;
            if (r > maxR) r = maxR;
            if (r <= 0.01f)
            {
                path.AddRectangle(new RectangleF(x, y, w, h));
                path.CloseFigure();
                return path;
            }
            float d = r * 2f;
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, float x, float y, float w, float h, float r, Color color)
        {
            if (w <= 0f || h <= 0f || color.A == 0) return;
            using (GraphicsPath path = RoundPath(x, y, w, h, r))
            using (SolidBrush brush = new SolidBrush(color)) { g.FillPath(brush, path); }
        }

        public static void StrokeRound(Graphics g, float x, float y, float w, float h, float r, Color color, float width)
        {
            if (w <= 0f || h <= 0f || width <= 0f || color.A == 0) return;
            using (GraphicsPath path = RoundPath(x, y, w, h, r))
            using (Pen pen = new Pen(color, width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        public static void FillEllipse(Graphics g, float cx, float cy, float rx, float ry, Color color)
        {
            if (rx <= 0f || ry <= 0f || color.A == 0) return;
            using (SolidBrush brush = new SolidBrush(color)) g.FillEllipse(brush, cx - rx, cy - ry, rx * 2f, ry * 2f);
        }

        public static void StrokeEllipse(Graphics g, float cx, float cy, float rx, float ry, Color color, float width)
        {
            if (rx <= 0f || ry <= 0f || width <= 0f || color.A == 0) return;
            using (Pen pen = new Pen(color, width)) g.DrawEllipse(pen, cx - rx, cy - ry, rx * 2f, ry * 2f);
        }

        public static void ShadowEllipse(Graphics g, float cx, float cy, float rx, float ry, float strength, float dx, float dy)
        {
            if (strength <= 0f) return;
            for (int i = 6; i >= 1; i--)
            {
                float grow = 0.36f * i;
                float a = 0.055f * strength;
                FillEllipse(g, cx + dx, cy + dy, rx + grow, ry + grow, ImeColor.WithAlpha(ShadowColor, a));
            }
        }

        public static void ShadowRoundRect(Graphics g, float x, float y, float w, float h, float r, float strength, float dx, float dy)
        {
            if (strength <= 0f) return;
            for (int i = 6; i >= 1; i--)
            {
                float grow = 0.34f * i;
                float a = 0.055f * strength;
                FillRound(g, x + dx - grow, y + dy - grow, w + grow * 2f, h + grow * 2f, r + grow,
                    ImeColor.WithAlpha(ShadowColor, a));
            }
        }

        public static void ShadowPolygon(Graphics g, PointF[] pts, float strength, float dx, float dy)
        {
            if (strength <= 0f || pts == null || pts.Length < 3) return;
            float minx = pts[0].X, maxx = pts[0].X, miny = pts[0].Y, maxy = pts[0].Y;
            for (int i = 1; i < pts.Length; i++)
            {
                if (pts[i].X < minx) minx = pts[i].X;
                if (pts[i].X > maxx) maxx = pts[i].X;
                if (pts[i].Y < miny) miny = pts[i].Y;
                if (pts[i].Y > maxy) maxy = pts[i].Y;
            }
            float cx = (minx + maxx) / 2f;
            float cy = (miny + maxy) / 2f;
            for (int layer = 6; layer >= 1; layer--)
            {
                float grow = 1f + 0.022f * layer;
                PointF[] expanded = new PointF[pts.Length];
                for (int i = 0; i < pts.Length; i++)
                    expanded[i] = new PointF(cx + (pts[i].X - cx) * grow + dx, cy + (pts[i].Y - cy) * grow + dy);
                using (SolidBrush b = new SolidBrush(ImeColor.WithAlpha(ShadowColor, 0.055f * strength)))
                    g.FillPolygon(b, expanded);
            }
        }

        public static void FillPolygon(Graphics g, PointF[] pts, Color color)
        {
            if (pts == null || pts.Length < 3 || color.A == 0) return;
            using (SolidBrush b = new SolidBrush(color)) g.FillPolygon(b, pts);
        }

        public static void StrokePolygon(Graphics g, PointF[] pts, Color color, float width)
        {
            if (pts == null || pts.Length < 3 || color.A == 0 || width <= 0f) return;
            using (Pen p = new Pen(color, width))
            {
                p.LineJoin = LineJoin.Round;
                g.DrawPolygon(p, pts);
            }
        }
    }

    internal static class StyleRenderer
    {
        private static readonly object FontLock = new object();
        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();
        private static readonly StringFormat CenterFormat = CreateCenterFormat();
        private static readonly Color ShadowDark = Color.FromArgb(8, 10, 12);

        private static StringFormat CreateCenterFormat()
        {
            StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            sf.FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
            return sf;
        }

        private static Font GetFont(string family, float pixelSize)
        {
            string key = family + "|" + pixelSize.ToString("R", CultureInfo.InvariantCulture);
            lock (FontLock)
            {
                Font f;
                if (Fonts.TryGetValue(key, out f)) return f;
                try { f = new Font(family, pixelSize, FontStyle.Bold, GraphicsUnit.Pixel); }
                catch
                {
                    try { f = new Font("Segoe UI", pixelSize, FontStyle.Bold, GraphicsUnit.Pixel); }
                    catch
                    {
                        f = new Font(FontFamily.GenericSansSerif, pixelSize, FontStyle.Bold, GraphicsUnit.Pixel);
                    }
                }
                Fonts[key] = f;
                return f;
            }
        }

        private static float EnAmount(bool fromZh, bool toZh, float p)
        {
            return Anim.Lerp(fromZh ? 0f : 1f, toZh ? 0f : 1f, Anim.Smooth(p));
        }

        /// <summary>Draw the language glyph in logical body coordinates.</summary>
        public static void DrawGlyph(Graphics g, bool zh, float cx, float cy, float alpha, float dx, float dy,
            float scale, float fontScale, Color? colourOverride, ImePalette pal)
        {
            alpha = Anim.Clamp01(alpha);
            if (alpha <= 0.012f) return;
            string text = zh ? "中" : "EN";
            string family = zh ? "Microsoft YaHei" : "Segoe UI";
            float size = (zh ? 14.6f : 10.8f) * fontScale;
            Font font = GetFont(family, size);
            Color color = colourOverride.HasValue ? colourOverride.Value : (zh ? pal.ZhText : pal.EnText);
            using (SolidBrush brush = new SolidBrush(ImeColor.WithAlpha(color, alpha)))
            {
                GraphicsState st = g.Save();
                try
                {
                    g.TranslateTransform(cx + dx, cy + dy);
                    if (Math.Abs(scale - 1f) > 0.002f) g.ScaleTransform(scale, scale);
                    g.DrawString(text, font, brush, 0f, 0f, CenterFormat);
                }
                finally { g.Restore(st); }
            }
        }

        /// <summary>
        /// Draws one indicator in logical coordinates with the body's top-left at
        /// (0, 0). The caller sets the graphics transform for zoom and placement.
        /// Only ImePalette supplies visible indicator colours; no host theme token
        /// is read here.
        /// </summary>
        public static void Draw(Graphics g, string styleId, bool fromZh, bool toZh, float p, ImePalette pal)
        {
            Draw(g, styleId, fromZh, toZh, p, pal, ImeIndicatorDefaults.ShadowAngle, ImeIndicatorDefaults.ShadowDistance);
        }

        private struct ShadowOffset { public float Dx; public float Dy; public float Strength; }

        /// <summary>Extra transparent room around the body so any shadow angle fits.</summary>
        public static float ShadowPadding(int distance)
        {
            int d = IndicatorConfigStore.NormalizeShadowDistance(distance);
            return d <= 0 ? 0f : d + 4f;
        }

        private static ShadowOffset ResolveShadow(int angle, int distance)
        {
            ShadowOffset s = new ShadowOffset();
            int a = IndicatorConfigStore.NormalizeShadowAngle(angle);
            int d = IndicatorConfigStore.NormalizeShadowDistance(distance);
            if (d == 0) return s;
            s.Strength = 1f;
            double rad = a * Math.PI / 180.0;
            s.Dx = (float)(Math.Cos(rad) * d);
            s.Dy = (float)(Math.Sin(rad) * d);
            if (Math.Abs(s.Dx) < 0.0001f) s.Dx = 0f;
            if (Math.Abs(s.Dy) < 0.0001f) s.Dy = 0f;
            return s;
        }

        public static void Draw(Graphics g, string styleId, bool fromZh, bool toZh, float p, ImePalette pal,
            int shadowAngle, int shadowDistance)
        {
            if (g == null || pal == null) return;
            string id = StyleCatalog.Normalize(styleId);
            p = Anim.Clamp01(p);
            ShadowOffset shadow = ResolveShadow(shadowAngle, shadowDistance);
            // Endpoints must be pixel-identical to the stable states. Normalising
            // them here also avoids sin(pi) rounding making the final frame drift.
            if (fromZh != toZh && (p <= 0f || p >= 1f))
            {
                bool finalZh = p >= 1f ? toZh : fromZh;
                fromZh = finalZh; toZh = finalZh; p = 0f;
            }
            SmoothingMode oldMode = g.SmoothingMode;
            TextRenderingHint oldText = g.TextRenderingHint;
            PixelOffsetMode oldPixel = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            try
            {
                switch (id)
                {
                    case "capsule": DrawCapsule(g, pal, fromZh, toZh, p, shadow); break;
                    case "flip": DrawFlip(g, pal, fromZh, toZh, p, shadow); break;
                    case "ripple": DrawRipple(g, pal, fromZh, toZh, p, shadow); break;
                    case "bookmark": DrawBookmark(g, pal, fromZh, toZh, p, shadow); break;
                    default: DrawInk(g, pal, fromZh, toZh, p, shadow); break;
                }
            }
            finally
            {
                g.SmoothingMode = oldMode;
                g.TextRenderingHint = oldText;
                g.PixelOffsetMode = oldPixel;
            }
        }

        private static void DrawInk(Graphics g, ImePalette pal, bool fromZh, bool toZh, float p, ShadowOffset shadow)
        {
            const float cx = 15f, cy = 15f, r = 15f;
            float ep = Anim.EaseInOutCubic(p);
            float enT = EnAmount(fromZh, toZh, p);
            float squeeze = 1f - 0.10f * (float)Math.Sin(Math.PI * ep);
            Gfx.ShadowEllipse(g, cx, cy, r * squeeze, r, shadow.Strength, shadow.Dx, shadow.Dy);
            Color fill = ImeColor.Mix(pal.ZhFill, pal.EnFill, enT);
            Gfx.FillEllipse(g, cx, cy, r * squeeze, r, fill);
            if (enT > 0.015f)
                Gfx.StrokeEllipse(g, cx, cy, r * squeeze, r, ImeColor.WithAlpha(pal.EnText, enT), 1.55f);
            float hair = 0.28f * (1f - enT);
            if (hair > 0.01f)
                Gfx.StrokeEllipse(g, cx, cy, r * squeeze - 0.7f, r - 0.7f, ImeColor.WithAlpha(pal.ZhText, hair), 0.7f);

            if (fromZh == toZh || p <= 0f)
            {
                DrawGlyph(g, fromZh, cx, cy, 1f, 0f, 0f, 1f, 1f, null, pal);
            }
            else if (p >= 1f)
            {
                DrawGlyph(g, toZh, cx, cy, 1f, 0f, 0f, 1f, 1f, null, pal);
            }
            else
            {
                float outT = Anim.EaseInCubic(Anim.Clamp01(p / 0.46f));
                float inT = Anim.EaseOutCubic(Anim.Clamp01((p - 0.36f) / 0.64f));
                DrawGlyph(g, fromZh, cx, cy, 1f - outT, 0f, -7f * outT, 1f, 1f, null, pal);
                DrawGlyph(g, toZh, cx, cy, inT, 0f, 7f * (1f - inT), 1f, 1f, null, pal);
                float rad = r * (1f + 0.52f * Anim.EaseOutCubic(p));
                Gfx.StrokeEllipse(g, cx, cy, rad, rad, ImeColor.WithAlpha(pal.ZhFill, 0.36f * (1f - p)), 1.35f);
            }
        }

        private static void DrawCapsule(Graphics g, ImePalette pal, bool fromZh, bool toZh, float p, ShadowOffset shadow)
        {
            float enT = EnAmount(fromZh, toZh, p);
            float startO = fromZh ? 0f : 1f;
            float endO = toZh ? 0f : 1f;
            float dir = endO >= startO ? 1f : -1f;
            float t = Anim.EaseInOutCubic(p);
            if (p > 0f && p < 1f && p > 0.55f)
            {
                float settle = (p - 0.55f) / 0.45f;
                t += 0.060f * (float)Math.Sin(Math.PI * settle) * dir;
            }
            float pos = Anim.Lerp(startO, endO, t);
            if (pos < -0.1f) pos = -0.1f;
            if (pos > 1.1f) pos = 1.1f;

            Gfx.ShadowRoundRect(g, 0f, 0f, 62f, 28f, 14f, shadow.Strength, shadow.Dx, shadow.Dy);
            Gfx.FillRound(g, 0f, 0f, 62f, 28f, 14f, pal.EnFill);
            Gfx.StrokeRound(g, 0f, 0f, 62f, 28f, 14f, pal.EnStroke, 1.05f);

            const float leftX = 3f, rightX = 32f, thumbW = 27f;
            // Snap the thumb's top/bottom margins to whole device pixels so a
            // fractional zoom (e.g. 120% size x 125% display = 1.5x) cannot round
            // the top edge one way and the bottom edge another. The thumb stays
            // centred on the 28-unit capsule at every DPI.
            float deviceZoom = g.Transform.Elements[3];
            if (deviceZoom < 0.05f) deviceZoom = 1f;
            float marginDev = (float)Math.Round(3f * deviceZoom);
            float thumbY = marginDev / deviceZoom;
            float thumbH = 28f - 2f * thumbY;
            float thumbRadius = thumbH / 2f;
            // GDI+ centers DrawString by the font's line box; at these sizes the
            // YaHei / Segoe glyphs land ~0.7 units low. Lift them so the 中 inside
            // the thumb (and EN on the right) sit optically centered top-to-bottom.
            const float glyphLift = 0.7f;
            float thumbX = Anim.Lerp(leftX, rightX, pos);
            if (thumbX < 2.2f) thumbX = 2.2f;
            if (thumbX > 62f - 2.2f - thumbW) thumbX = 62f - 2.2f - thumbW;
            float xprog = Anim.Clamp01((thumbX - leftX) / (rightX - leftX));
            float chFixed = Anim.Smooth(xprog);
            float enFixed = Anim.Smooth(1f - xprog);
            if (chFixed > 0.02f)
                DrawGlyph(g, true, 16.5f, 14f - glyphLift, chFixed * 0.92f, 0f, 0f, 1f, 0.96f, (Color?)pal.EnStroke, pal);
            if (enFixed > 0.02f)
                DrawGlyph(g, false, 45.5f, 14.15f - glyphLift, enFixed * 0.92f, 0f, 0f, 1f, 0.96f, (Color?)pal.EnStroke, pal);

            Color thumbFill = ImeColor.Mix(pal.ZhFill, pal.EnText, enT);
            Gfx.FillRound(g, thumbX, thumbY, thumbW, thumbH, thumbRadius, thumbFill);
            if (p > 0f && p < 1f)
            {
                float a = 0.10f * (1f - Math.Abs(p - 0.5f) * 2f);
                if (a > 0.008f)
                    Gfx.StrokeRound(g, thumbX, thumbY, thumbW, thumbH, thumbRadius, ImeColor.WithAlpha(pal.ZhText, a), 0.7f);
            }
            float tcx = thumbX + thumbW / 2f, tcy = thumbY + thumbH / 2f;
            Color onThumb = ImeColor.Mix(pal.ZhText, pal.EnFill, enT);
            if (fromZh == toZh || p <= 0f)
            {
                DrawGlyph(g, fromZh, tcx, tcy - glyphLift, 1f, 0f, 0f, 1f, 0.985f, (Color?)onThumb, pal);
            }
            else if (p >= 1f)
            {
                DrawGlyph(g, toZh, tcx, tcy - glyphLift, 1f, 0f, 0f, 1f, 0.985f, (Color?)onThumb, pal);
            }
            else
            {
                float outT = Anim.Smooth(Anim.Clamp01(p / 0.45f));
                float inT = Anim.Smooth(Anim.Clamp01((p - 0.36f) / 0.64f));
                DrawGlyph(g, fromZh, tcx, tcy - glyphLift, 1f - outT, 0f, 0f, 1f - 0.08f * outT, 0.985f, (Color?)onThumb, pal);
                DrawGlyph(g, toZh, tcx, tcy - glyphLift, inT, 0f, 0f, 0.92f + 0.08f * inT, 0.985f, (Color?)onThumb, pal);
            }
        }

        private static void DrawFlipFace(Graphics g, bool zh, ImePalette pal, float sx, float bob)
        {
            float absSx = Math.Abs(sx);
            if (absSx < 0.045f)
            {
                float sliver = 2.8f;
                Gfx.FillRound(g, 18f - sliver / 2f, bob, sliver, 36f, 1.2f,
                    ImeColor.WithAlpha(ImeColor.Mix(pal.ZhFill, pal.EnStroke, 0.55f), 205f / 255f));
                return;
            }
            GraphicsState st = g.Save();
            try
            {
                g.TranslateTransform(18f, 18f + bob);
                g.ScaleTransform(Math.Max(absSx, 0.001f), 1f);
                g.TranslateTransform(-18f, -18f);
                Color faceFill = zh ? pal.ZhFill : pal.EnFill;
                Gfx.FillRound(g, 0f, 0f, 36f, 36f, 9f, faceFill);
                if (!zh)
                {
                    Gfx.StrokeRound(g, 0f, 0f, 36f, 36f, 9f, pal.EnStroke, 1.4f);
                }
                else
                {
                    Gfx.StrokeRound(g, 0.55f, 0.55f, 34.9f, 34.9f, 8.6f,
                        ImeColor.WithAlpha(pal.ZhText, 0.24f), 0.7f);
                }
                Color barColor = zh ? pal.ZhText : pal.EnText;
                float barA = zh ? 0.58f : 0.34f;
                Gfx.FillRound(g, 18f - 5.2f, 26.8f, 10.4f, 2f, 1f, ImeColor.WithAlpha(barColor, barA));
                DrawGlyph(g, zh, 18f, 17.2f, 1f, 0f, 0f, 1f, 1.035f, null, pal);
            }
            finally { g.Restore(st); }
        }

        private static void DrawFlip(Graphics g, ImePalette pal, bool fromZh, bool toZh, float p, ShadowOffset shadow)
        {
            float ep = Anim.EaseInOutCubic(p);
            bool moving = (fromZh != toZh) && p > 0f && p < 1f;
            if (!moving)
            {
                bool lang = (fromZh != toZh && p >= 1f) ? toZh : fromZh;
                Gfx.ShadowRoundRect(g, 0f, 0f, 36f, 36f, 9f, shadow.Strength, shadow.Dx, shadow.Dy);
                DrawFlipFace(g, lang, pal, 1f, 0f);
                return;
            }
            float sAbs = Math.Abs((float)Math.Cos(Math.PI * ep));
            float shW = Math.Max(2f, 36f * sAbs);
            Gfx.ShadowRoundRect(g, 18f - shW / 2f, 0f, shW, 36f, 9f, shadow.Strength, shadow.Dx, shadow.Dy);
            float bob = -2.2f * (float)Math.Sin(Math.PI * ep);
            float sx;
            bool faceZh;
            if (ep < 0.5f)
            {
                sx = (float)Math.Cos(Math.PI * ep);
                faceZh = fromZh;
            }
            else
            {
                float t = (ep - 0.5f) / 0.5f;
                sx = (float)Math.Sin(t * Math.PI / 2.0) * (1f + 0.050f * (float)Math.Sin(Math.PI * t));
                faceZh = toZh;
            }
            DrawFlipFace(g, faceZh, pal, sx, bob);
        }

        private static void DrawRipple(Graphics g, ImePalette pal, bool fromZh, bool toZh, float p, ShadowOffset shadow)
        {
            const float cx = 16f, cy = 16f, r = 14.5f;
            float ep = Anim.EaseInOutCubic(p);
            float enT = EnAmount(fromZh, toZh, p);
            float pulse = 0.055f * (float)Math.Sin(Math.PI * ep);
            float scale = 1f + pulse;
            Gfx.ShadowEllipse(g, cx, cy, r * scale, r * scale, 0.97f * shadow.Strength, shadow.Dx, shadow.Dy);

            Color ringCol = ImeColor.Mix(pal.ZhFill, pal.EnText, enT);
            float ringA = Anim.Lerp(0.46f, 0.31f, enT) * (1f - 0.35f * (float)Math.Sin(Math.PI * ep));
            Gfx.StrokeEllipse(g, cx, cy, r * 1.25f, r * 1.25f, ImeColor.WithAlpha(ringCol, ringA), 1.1f);

            if (p > 0f && p < 1f && fromZh != toZh)
            {
                Color ringCol2 = ImeColor.Mix(pal.ZhFill, pal.EnText, Anim.Smooth(p));
                float[] delays = new float[] { 0f, 0.14f };
                float[] expands = new float[] { 0.62f, 0.86f };
                float[] strengths = new float[] { 0.56f, 0.33f };
                float[] widths = new float[] { 1.55f, 1.25f };
                for (int i = 0; i < delays.Length; i++)
                {
                    float rq = Anim.Clamp01((p - delays[i]) / (1f - delays[i]));
                    if (rq <= 0f) continue;
                    float rad = r * (1f + expands[i] * Anim.EaseOutCubic(rq));
                    float a = strengths[i] * (float)Math.Pow(1f - rq, 1.35);
                    if (a > 0.008f)
                        Gfx.StrokeEllipse(g, cx, cy, rad, rad, ImeColor.WithAlpha(ringCol2, a), widths[i]);
                }
            }

            Color fill = ImeColor.Mix(pal.ZhFill, pal.EnFill, enT);
            Gfx.FillEllipse(g, cx, cy, r * scale, r * scale, fill);
            if (enT > 0.015f)
                Gfx.StrokeEllipse(g, cx, cy, r * scale, r * scale, ImeColor.WithAlpha(pal.EnText, enT), 1.55f);
            float hair = 0.24f * (1f - enT);
            if (hair > 0.01f)
                Gfx.StrokeEllipse(g, cx, cy, r * scale - 0.7f, r * scale - 0.7f, ImeColor.WithAlpha(pal.ZhText, hair), 0.7f);

            if (fromZh == toZh || p <= 0f)
            {
                DrawGlyph(g, fromZh, cx, cy, 1f, 0f, 0f, 1f, 1f, null, pal);
            }
            else if (p >= 1f)
            {
                DrawGlyph(g, toZh, cx, cy, 1f, 0f, 0f, 1f, 1f, null, pal);
            }
            else
            {
                float outT = Anim.Smooth(Anim.Clamp01(p / 0.45f));
                float inT = Anim.Smooth(Anim.Clamp01((p - 0.34f) / 0.66f));
                DrawGlyph(g, fromZh, cx, cy, 1f - outT, 0f, 0f, 1f - 0.10f * outT, 1f, null, pal);
                DrawGlyph(g, toZh, cx, cy, inT, 0f, 0f, 0.90f + 0.10f * inT, 1f, null, pal);
            }
        }

        private static PointF[] BookmarkPoints(float extraNotch, float dy)
        {
            const float w = 28f, h = 40f, r = 7f;
            List<PointF> pts = new List<PointF>();
            for (int i = 0; i <= 8; i++)
            {
                double ang = (180.0 + 90.0 * i / 8.0) * Math.PI / 180.0;
                pts.Add(new PointF((float)(r + r * Math.Cos(ang)), (float)(r + r * Math.Sin(ang)) + dy));
            }
            for (int i = 0; i <= 8; i++)
            {
                double ang = (270.0 + 90.0 * i / 8.0) * Math.PI / 180.0;
                pts.Add(new PointF((float)(w - r + r * Math.Cos(ang)), (float)(r + r * Math.Sin(ang)) + dy));
            }
            float apexY = h - 7f - extraNotch;
            pts.Add(new PointF(w, h + dy));
            pts.Add(new PointF(w / 2f + 6.4f, h + dy));
            pts.Add(new PointF(w / 2f, apexY + dy));
            pts.Add(new PointF(w / 2f - 6.4f, h + dy));
            pts.Add(new PointF(0f, h + dy));
            return pts.ToArray();
        }

        private static void DrawBookmark(Graphics g, ImePalette pal, bool fromZh, bool toZh, float p, ShadowOffset shadow)
        {
            float ep = Anim.EaseInOutCubic(p);
            float enT = EnAmount(fromZh, toZh, p);
            bool moving = (fromZh != toZh) && p > 0f && p < 1f;
            float bob = moving ? -2.3f * (float)Math.Sin(Math.PI * ep) : 0f;
            float extra = moving ? 2.7f * (float)Math.Sin(Math.PI * ep) : 0f;

            Gfx.ShadowPolygon(g, BookmarkPoints(0f, 0f), shadow.Strength, shadow.Dx, shadow.Dy);
            PointF[] pts = BookmarkPoints(extra, bob);
            Color fill = ImeColor.Mix(pal.ZhFill, pal.EnFill, enT);
            Gfx.FillPolygon(g, pts, fill);
            if (enT > 0.015f)
                Gfx.StrokePolygon(g, pts, ImeColor.WithAlpha(pal.EnStroke, enT), 1.3f);
            float hair = 0.24f * (1f - enT);
            if (hair > 0.01f)
            {
                // A held hairline just inside the silhouette keeps very light or
                // very dark custom faces readable on similar content backgrounds.
                Gfx.StrokePolygon(g, pts, ImeColor.WithAlpha(pal.ZhText, hair), 0.75f);
            }

            PointF notchApex = new PointF(14f, 40f - 7f - extra + bob);
            PointF notchL = new PointF(14f - 6.4f, 40f + bob);
            PointF notchR = new PointF(14f + 6.4f, 40f + bob);
            Color notchCol = (fromZh ? pal.ZhText : pal.EnText);
            using (Pen pen = new Pen(ImeColor.WithAlpha(notchCol, 46f / 255f), 0.8f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new PointF[] { notchL, notchApex, notchR });
            }

            float ex = 14f, ey = 8.2f + bob, er = 2.1f;
            Color eyeCol = ImeColor.Mix(pal.ZhText, pal.EnStroke, enT);
            Gfx.FillEllipse(g, ex, ey, er, er, ImeColor.WithAlpha(eyeCol, 205f / 255f));
            Gfx.FillEllipse(g, ex, ey, er * 0.62f, er * 0.62f, ImeColor.WithAlpha(pal.ZhFill, 0.27f * (1f - enT)));

            float cx = 14f, cy = 22f + bob;
            if (fromZh == toZh || p <= 0f)
            {
                DrawGlyph(g, fromZh, cx, cy, 1f, 0f, 0f, 1f, 0.985f, null, pal);
            }
            else if (p >= 1f)
            {
                DrawGlyph(g, toZh, cx, cy, 1f, 0f, 0f, 1f, 0.985f, null, pal);
            }
            else
            {
                float outT = Anim.EaseInCubic(Anim.Clamp01(p / 0.45f));
                float inT = Anim.EaseOutCubic(Anim.Clamp01((p - 0.35f) / 0.65f));
                DrawGlyph(g, fromZh, cx, cy, 1f - outT, 0f, -7.5f * outT, 1f, 0.985f, null, pal);
                DrawGlyph(g, toZh, cx, cy, inT, 0f, 7.5f * (1f - inT), 1f, 0.985f, null, pal);
            }
        }
    }

    // ---------------------------------------------------------------------
    // Native Windows API
    // ---------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    internal static class NativeMethods
    {
        public const int SM_CXCURSOR = 13;
        public const int SM_CYCURSOR = 14;
        public const uint MONITOR_DEFAULTTONEAREST = 2;
        public const int MDT_EFFECTIVE_DPI = 0;
        public const uint DIB_RGB_COLORS = 0;
        public const byte AC_SRC_OVER = 0;
        public const byte AC_SRC_ALPHA = 1;
        public const uint ULW_ALPHA = 2;
        public const uint WM_TIMER = 0x0113;
        public const uint WM_NCHITTEST = 0x0084;
        public const uint WM_MOUSEACTIVATE = 0x0021;
        public const int MA_NOACTIVATE = 3;
        public const int HTTRANSPARENT = -1;
        public const int SW_HIDE = 0;
        public const int SW_SHOWNOACTIVATE = 4;
        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hWinEventHook);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);
        [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint idThread);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorPos(out POINT lpPoint);
        public const int CURSOR_SHOWING = 0x0001;
        public const int DI_NORMAL = 0x0003;
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorInfo(ref CURSORINFO pci);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr hIcon, int cx, int cy, int istep, IntPtr hbrFlickerFree, int diFlags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll", EntryPoint = "PostMessageW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);
        [DllImport("user32.dll")] public static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOREDRAW = 0x0008;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_NOOWNERZORDER = 0x0200;
        public const uint SWP_NOSENDCHANGING = 0x0400;
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        public const uint GW_HWNDPREV = 0x0003;
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
        public const int DWMWA_EXCLUDED_FROM_PEEK = 12;
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
        [DllImport("dwmapi.dll")]
        public static extern int DwmFlush();
        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint uMilliseconds);
        [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint uMilliseconds);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] public static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll", SetLastError = true)] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
        [DllImport("gdi32.dll", SetLastError = true)] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
        [DllImport("gdi32.dll", SetLastError = true)] public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")] public static extern void CopyMemory(IntPtr dest, IntPtr src, UIntPtr length);


    }

    internal sealed class OverlayMessages
    {
        public const uint Config = 0x8001;
        public const uint Wake = 0x8002;
        public const uint Shutdown = 0x8003;
        public const uint Ime = 0x8004;
        public const uint VsyncTick = 0x8005;
        public const uint PinnedMove = 0x8006;
    }

    // ---------------------------------------------------------------------
    // IME sampling, pure mapping, debouncing
    // ---------------------------------------------------------------------

    internal enum ImeLanguage { Unknown = 0, Chinese = 1, English = 2 }

    internal struct ImeObservation
    {
        public string Key;
        public ImeLanguage State;

        public static ImeObservation Empty
        {
            get
            {
                ImeObservation o = new ImeObservation();
                o.Key = null;
                o.State = ImeLanguage.Unknown;
                return o;
            }
        }
    }

    internal struct FocusInfo
    {
        public IntPtr Foreground;
        public IntPtr Focus;
        public uint ThreadId;
        public IntPtr Layout;
        public string Key;
    }

    internal static class ImeDetector
    {
        public static bool TryGetFocus(out FocusInfo info)
        {
            info = new FocusInfo();
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            uint tid = NativeMethods.GetWindowThreadProcessId(fg, out pid);
            if (tid == 0) return false;
            IntPtr hkl = NativeMethods.GetKeyboardLayout(tid);
            if (hkl == IntPtr.Zero) return false;
            IntPtr focus = fg;
            try
            {
                GUITHREADINFO gti = new GUITHREADINFO();
                gti.cbSize = (uint)Marshal.SizeOf(typeof(GUITHREADINFO));
                if (NativeMethods.GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero) focus = gti.hwndFocus;
            }
            catch { }
            info.Foreground = fg;
            info.Focus = focus;
            info.ThreadId = tid;
            info.Layout = hkl;
            info.Key = tid.ToString(CultureInfo.InvariantCulture) + "|" +
                        hkl.ToInt64().ToString(CultureInfo.InvariantCulture) + "|" +
                        focus.ToInt64().ToString(CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>0 = other language, 1 = Chinese family, 2 = English family.</summary>
        public static int ClassifyLanguage(IntPtr hkl)
        {
            if (hkl == IntPtr.Zero) return 0;
            long value = hkl.ToInt64();
            ushort langId = (ushort)(value & 0xFFFF);
            int primary = langId & 0x03FF;
            if (primary == 0x04) return 1; // LANG_CHINESE (zh-CN/TW/HK/SG/MO)
            if (primary == 0x09) return 2; // LANG_ENGLISH
            return 0;
        }

        /// <summary>Microsoft language information only: Chinese language family -> Chinese, English -> English.</summary>
        public static ImeObservation SampleLegacy(FocusInfo fi)
        {
            ImeObservation obs = ImeObservation.Empty;
            obs.Key = fi.Key;
            int kind = ClassifyLanguage(fi.Layout);
            if (kind == 1) obs.State = ImeLanguage.Chinese;
            else if (kind == 2) obs.State = ImeLanguage.English;
            else obs.State = ImeLanguage.Unknown;
            return obs;
        }
    }

    /// <summary>
    /// Debounces raw samples without resetting on foreground/focus changes: a
    /// stable state is kept across windows, two equal samples commit a change,
    /// and two consecutive unknowns hide the overlay.
    /// </summary>
    internal sealed class ImeStateTracker
    {
        private ImeLanguage _lastRaw = ImeLanguage.Unknown;
        private ImeLanguage _committed = ImeLanguage.Unknown;
        private bool _hasCommitted;
        private int _validStreak;
        private int _unknownStreak;

        public void Reset()
        {
            _lastRaw = ImeLanguage.Unknown; _committed = ImeLanguage.Unknown;
            _hasCommitted = false; _validStreak = 0; _unknownStreak = 0;
        }

        public ImeObservation Feed(ImeObservation raw)
        {
            if (raw.State == ImeLanguage.Unknown)
            {
                _validStreak = 0;
                _unknownStreak++;
                if (!_hasCommitted || _unknownStreak >= 2)
                {
                    _committed = ImeLanguage.Unknown;
                    _hasCommitted = false;
                }
            }
            else
            {
                _unknownStreak = 0;
                if (raw.State == _lastRaw) _validStreak++;
                else { _lastRaw = raw.State; _validStreak = 1; }
                if (_validStreak >= 2) { _committed = raw.State; _hasCommitted = true; }
            }
            ImeObservation obs = new ImeObservation();
            if (_hasCommitted && _committed != ImeLanguage.Unknown)
            {
                obs.State = _committed;
                obs.Key = _committed == ImeLanguage.Chinese ? "zh" : "en";
            }
            else
            {
                obs.State = ImeLanguage.Unknown;
                obs.Key = null;
            }
            return obs;
        }
    }

    internal struct PlacementResult
    {
        public float X;
        public float Y;
        public bool FlipX;
        public bool FlipY;
    }

    internal static class Placement
    {
        private static void AnglePosition(int pointerX, int pointerY, float bodyW, float bodyH, float cursorW, float cursorH,
            float clearance, double radians, out float x, out float y)
        {
            double ux = Math.Cos(radians);
            double uy = Math.Sin(radians);
            // Support of the body rectangle along the ray, plus 70% of the
            // pointer rectangle's support, keeps the indicator clear of the
            // cursor at every angle. At 0 degrees the horizontal offset equals
            // the original right-side clearance: 0.70 * cursor width + 5 * DPI.
            double bodySupport = Math.Abs(ux) * bodyW / 2.0 + Math.Abs(uy) * bodyH / 2.0;
            double cursorSupport = 0.70 * (Math.Abs(ux) * cursorW + Math.Abs(uy) * cursorH);
            double distance = bodySupport + cursorSupport + clearance;
            x = pointerX + (float)(ux * distance) - bodyW / 2f;
            y = pointerY + (float)(uy * distance) - bodyH / 2f;
        }

        private static bool Inside(float x, float y, RectangleF work, float bodyW, float bodyH, float margin)
        {
            return x >= work.Left + margin && y >= work.Top + margin &&
                   x + bodyW <= work.Right - margin && y + bodyH <= work.Bottom - margin;
        }

        /// <summary>
        /// Places the indicator on a ray from the pointer: 0 degrees is right,
        /// 90 down, 180 left, 270 up (screen coordinates). Any integer angle is
        /// valid. When the preferred side does not fit in the work area, the
        /// opposite side is tried before clamping to the work area.
        /// </summary>
        public static PlacementResult ComputeAtAngle(int pointerX, int pointerY, RectangleF work, float bodyW, float bodyH,
            float cursorW, float cursorH, float clearance, float margin, float hysteresis, bool wasFlipped, int angleDegrees)
        {
            int normalized = angleDegrees % 360;
            if (normalized < 0) normalized += 360;
            double radians = normalized * Math.PI / 180.0;
            float x, y, ox, oy;
            AnglePosition(pointerX, pointerY, bodyW, bodyH, cursorW, cursorH, clearance, radians, out x, out y);
            bool flipped = false;
            float preferredMargin = margin + (wasFlipped ? hysteresis : 0f);
            if (!Inside(x, y, work, bodyW, bodyH, preferredMargin))
            {
                AnglePosition(pointerX, pointerY, bodyW, bodyH, cursorW, cursorH, clearance, radians + Math.PI, out ox, out oy);
                if (Inside(ox, oy, work, bodyW, bodyH, margin))
                {
                    x = ox;
                    y = oy;
                    flipped = true;
                }
            }
            float minX = work.Left + margin;
            float maxX = work.Right - margin - bodyW;
            if (maxX < minX) maxX = minX;
            float minY = work.Top + margin;
            float maxY = work.Bottom - margin - bodyH;
            if (maxY < minY) maxY = minY;
            if (x < minX) x = minX; else if (x > maxX) x = maxX;
            if (y < minY) y = minY; else if (y > maxY) y = maxY;
            PlacementResult result = new PlacementResult();
            result.X = x;
            result.Y = y;
            result.FlipX = flipped;
            result.FlipY = false;
            return result;
        }
    }

    /// <summary>
    /// Language crossfade state. Advancing it is time-based; retargeting it is
    /// reversible (a two-language system) so a rapid second switch never queues.
    /// </summary>
    internal sealed class LanguageBlend
    {
        public bool HasValue;
        public bool FromZh;
        public bool ToZh;
        public bool Switching;
        public float Mix;

        public void Clear()
        {
            HasValue = false; FromZh = false; ToZh = false; Switching = false; Mix = 0f;
        }

        public void SetDesired(bool desiredZh, bool animate)
        {
            if (!HasValue || !animate)
            {
                HasValue = true; FromZh = desiredZh; ToZh = desiredZh; Switching = false; Mix = 0f;
                return;
            }
            if (Switching)
            {
                if (desiredZh == ToZh) return;
                if (desiredZh == FromZh)
                {
                    bool oldFrom = FromZh;
                    FromZh = ToZh;
                    ToZh = oldFrom;
                    Mix = 1f - Mix;
                    if (Mix >= 0.9999f)
                    {
                        FromZh = ToZh; Switching = false; Mix = 0f;
                    }
                    return;
                }
                FromZh = desiredZh; ToZh = desiredZh; Switching = false; Mix = 0f;
                return;
            }
            if (desiredZh != FromZh)
            {
                ToZh = desiredZh; Switching = true; Mix = 0f;
            }
        }

        public bool Advance(float dtSeconds, float durationMs)
        {
            if (!Switching) return false;
            float dur = Math.Max(0.001f, durationMs / 1000f);
            Mix += dtSeconds / dur;
            if (Mix >= 1f)
            {
                FromZh = ToZh;
                Mix = 0f;
                Switching = false;
            }
            return true;
        }

        public float ProgressOut { get { return Switching ? Anim.Clamp01(Mix) : 0f; } }
    }

    // ---------------------------------------------------------------------
    // Settings preview (the only place a plugin gets Graphics)
    // ---------------------------------------------------------------------

    internal static class PreviewPainter
    {
        public static void Draw(Graphics g, Rectangle bounds, PluginThemePalette host, IndicatorConfig cfg, ImePalette ime)
        {
            if (g == null || cfg == null || ime == null) return;
            if (bounds.Width < 24 || bounds.Height < 24) return;
            float scale = 1f;
            if (host != null && host.Dpi > 0) scale = host.Dpi / 96f;
            if (scale < 0.5f) scale = 0.5f;
            if (scale > 4f) scale = 4f;

            Color canvas = host != null ? host.Canvas : Color.FromArgb(239, 233, 222);
            Color field = host != null ? host.Field : Color.FromArgb(236, 230, 218);
            Color border = host != null ? host.Border : Color.FromArgb(215, 204, 184);
            Color caption = host != null ? host.TextMuted : Color.FromArgb(108, 100, 88);
            Color captionStrong = host != null ? host.TextSecondary : Color.FromArgb(60, 55, 50);

            GraphicsState saved = g.Save();
            SmoothingMode oldMode = g.SmoothingMode;
            TextRenderingHint oldText = g.TextRenderingHint;
            PixelOffsetMode oldPixel = g.PixelOffsetMode;
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                float gap = 16f * scale;
                float panelW = (bounds.Width - gap) / 2f;
                float panelH = bounds.Height;
                RectangleF left = new RectangleF(bounds.X, bounds.Y, panelW, panelH);
                RectangleF right = new RectangleF(bounds.X + panelW + gap, bounds.Y, panelW, panelH);
                Gfx.FillRound(g, left.X, left.Y, left.Width, left.Height, 14f * scale, canvas);
                Gfx.StrokeRound(g, left.X, left.Y, left.Width, left.Height, 14f * scale, border, 1f * scale);
                Gfx.FillRound(g, right.X, right.Y, right.Width, right.Height, 14f * scale, field);
                Gfx.StrokeRound(g, right.X, right.Y, right.Width, right.Height, 14f * scale, border, 1f * scale);

                IndicatorStyle st = StyleCatalog.Find(cfg.Style);
                string paletteName = ime.Name;
                if (ime.IsCustom) paletteName = "自定义 " + ime.Hex;
                string leftCaption = "中文 · " + paletteName;
                string rightCaption = "英文 · 固定暖白中性面";
                float captionSize = 10.8f * scale;
                using (Font font = new Font("Microsoft YaHei", captionSize, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush capBrush = new SolidBrush(caption))
                using (StringFormat fmt = new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
                    g.DrawString(leftCaption, font, capBrush, left.X + 14f * scale, left.Y + 10f * scale, fmt);
                    float rw = g.MeasureString(rightCaption, font, 4096, fmt).Width;
                    if (rw + 14f * scale < right.Width - 8f * scale)
                        g.DrawString(rightCaption, font, capBrush, right.X + right.Width - 14f * scale - rw, right.Y + 10f * scale, fmt);
                    else
                        g.DrawString("英文 · 暖白面", font, capBrush, right.X + 14f * scale, right.Y + 10f * scale, fmt);
                }

                float shadowPad = StyleRenderer.ShadowPadding(cfg.ShadowDistance);
                float zoom = Math.Min(2.15f * scale, Math.Min((panelH - 42f * scale) / (st.Height + 2f * (st.PadY + shadowPad)),
                    (panelW - 36f * scale) / (st.Width + 2f * (st.PadX + shadowPad))));
                if (zoom < 0.55f * scale) zoom = 0.55f * scale;
                float cy = bounds.Y + bounds.Height / 2f + 6f * scale;
                DrawState(g, st, left, true, ime, zoom, cy, cfg.ShadowAngle, cfg.ShadowDistance);
                DrawState(g, st, right, false, ime, zoom, cy, cfg.ShadowAngle, cfg.ShadowDistance);

                using (Font noteFont = new Font("Microsoft YaHei", 9.6f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
                using (SolidBrush noteBrush = new SolidBrush(captionStrong))
                using (StringFormat fmt = new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.Alignment = StringAlignment.Far;
                    fmt.FormatFlags = StringFormatFlags.NoClip | StringFormatFlags.NoWrap;
                    g.DrawString(st.Name + "  ·  " + IndicatorConfigStore.NormalizeSize(cfg.Size).ToString(CultureInfo.InvariantCulture) + "%",
                        noteFont, noteBrush, left.X + left.Width - 14f * scale, left.Y + 12f * scale, fmt);
                }
            }
            finally
            {
                g.SmoothingMode = oldMode;
                g.TextRenderingHint = oldText;
                g.PixelOffsetMode = oldPixel;
                g.Restore(saved);
            }
        }

        private static void DrawState(Graphics g, IndicatorStyle st, RectangleF panel, bool zh, ImePalette ime, float zoom, float centreY, int shadowAngle, int shadowDistance)
        {
            float shadowPad = StyleRenderer.ShadowPadding(shadowDistance);
            float tileW = (st.Width + 2f * (st.PadX + shadowPad)) * zoom;
            float tileH = (st.Height + 2f * (st.PadY + shadowPad)) * zoom;
            float tileLeft = panel.X + panel.Width / 2f - tileW / 2f;
            float tileTop = centreY - tileH / 2f;
            GraphicsState saved = g.Save();
            try
            {
                g.TranslateTransform(tileLeft + (st.PadX + shadowPad) * zoom, tileTop + (st.PadY + shadowPad) * zoom);
                g.ScaleTransform(zoom, zoom);
                StyleRenderer.Draw(g, st.Id, zh, zh, 0f, ime, shadowAngle, shadowDistance);
            }
            finally { g.Restore(saved); }
        }
    }

    // ---------------------------------------------------------------------
    // Layered DIB surface
    // ---------------------------------------------------------------------

    internal sealed class LayeredSurface : IDisposable
    {
        private IntPtr _screenDc;
        private IntPtr _memDc;
        private IntPtr _dib;
        private IntPtr _oldBitmap;
        private IntPtr _bits;
        private int _width;
        private int _height;

        public LayeredSurface()
        {
            _screenDc = NativeMethods.GetDC(IntPtr.Zero);
            _memDc = NativeMethods.CreateCompatibleDC(_screenDc);
            if (_screenDc == IntPtr.Zero || _memDc == IntPtr.Zero)
                throw new InvalidOperationException("无法创建分层窗口绘图环境。");
        }

        public void EnsureSize(int width, int height)
        {
            if (width < 1) width = 1;
            if (height < 1) height = 1;
            if (width == _width && height == _height && _dib != IntPtr.Zero) return;
            ReleaseDib();
            BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
            bmi.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.biWidth = width;
            bmi.biHeight = -height; // top-down
            bmi.biPlanes = 1;
            bmi.biBitCount = 32;
            bmi.biCompression = 0; // BI_RGB
            IntPtr bits;
            IntPtr dib = NativeMethods.CreateDIBSection(_memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("无法创建分层窗口位图。");
            IntPtr old = NativeMethods.SelectObject(_memDc, dib);
            _dib = dib;
            _oldBitmap = old;
            _bits = bits;
            _width = width;
            _height = height;
        }

        private void ReleaseDib()
        {
            if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(_memDc, _oldBitmap);
                _oldBitmap = IntPtr.Zero;
            }
            if (_dib != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(_dib);
                _dib = IntPtr.Zero;
            }
            _bits = IntPtr.Zero;
            _width = 0;
            _height = 0;
        }

        public void CopyBitmap(Bitmap bitmap)
        {
            if (bitmap == null) return;
            EnsureSize(bitmap.Width, bitmap.Height);
            Rectangle rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int rowBytes = bitmap.Width * 4;
                for (int y = 0; y < bitmap.Height; y++)
                {
                    IntPtr src = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                    IntPtr dst = new IntPtr(_bits.ToInt64() + (long)y * rowBytes);
                    NativeMethods.CopyMemory(dst, src, new UIntPtr((uint)rowBytes));
                }
            }
            finally { bitmap.UnlockBits(data); }
        }

        public bool Update(IntPtr hwnd, int x, int y, byte opacity)
        {
            if (hwnd == IntPtr.Zero || _dib == IntPtr.Zero) return false;
            POINT dst = new POINT();
            dst.X = x; dst.Y = y;
            SIZE size = new SIZE();
            size.cx = _width; size.cy = _height;
            POINT src = new POINT();
            BLENDFUNCTION blend = new BLENDFUNCTION();
            blend.BlendOp = NativeMethods.AC_SRC_OVER;
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = opacity;
            blend.AlphaFormat = NativeMethods.AC_SRC_ALPHA;
            return NativeMethods.UpdateLayeredWindow(hwnd, _screenDc, ref dst, ref size, _memDc, ref src, 0, ref blend,
                NativeMethods.ULW_ALPHA);
        }

        public void Dispose()
        {
            ReleaseDib();
            if (_memDc != IntPtr.Zero) { NativeMethods.DeleteDC(_memDc); _memDc = IntPtr.Zero; }
            if (_screenDc != IntPtr.Zero) { NativeMethods.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
        }
    }

    // ---------------------------------------------------------------------
    // Overlay window (runs on its own STA thread with a message pump)
    // ---------------------------------------------------------------------

    internal sealed class OverlayWindow : Form
    {
        private const int TimerId = 1;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly IndicatorService _service;
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly LayeredSurface _surface = new LayeredSurface();
        private Bitmap _frameBitmap;

        private volatile bool _timerOn;
        private int _tickPosted;
        private volatile int _refreshRate = ImeIndicatorDefaults.RefreshRate;
        private Thread _vsyncThread;
        private VsyncSession _vsyncSession;

        private sealed class VsyncSession
        {
            public volatile bool Running = true;
        }
        private sealed class PinnedTrackSession
        {
            public volatile bool Running = true;
        }
        private Thread _pinnedThread;
        private PinnedTrackSession _pinnedSession;
        private int _pinnedMovePosted;
        private int _pinnedSeenX;
        private int _pinnedSeenY;
        private volatile bool _pinnedSeenValid;
        private IntPtr _hwnd;
        private volatile bool _windowShown;
        private bool _refreshNeeded = true;
        private bool _configReady;
        private bool _inTick;
        private bool _disposed;
        private bool _shuttingDown;
        private bool _frameDirty = true;
        private bool _loggedFrameError;
        private long _lastTicks;

        private volatile bool _enabled;
        private ImeObservation _obs = ImeObservation.Empty;
        private IndicatorConfig _config = new IndicatorConfig();
        private string _styleId = ImeIndicatorDefaults.Style;
        private int _sizePercent = ImeIndicatorDefaults.Size;
        private int _opacity = ImeIndicatorDefaults.Opacity;
        private bool _animate = ImeIndicatorDefaults.Animate;
        private volatile bool _easing = ImeIndicatorDefaults.Easing;
        private bool _hideWithCursor = ImeIndicatorDefaults.HideWithCursor;
        private long _cursorHiddenSinceMs = -1;
        private volatile bool _cursorPolling;
        private long _lastTopMostCheckMs;
        private bool _topMostRaisePending;
        private long _topMostRaiseAtMs;
        private const int TopMostCheckIntervalMs = 1000;
        private const int TopMostRaiseGapMs = 300;
        private static IntPtr _cursorBlankCheckHandle;
        private static bool _cursorBlankCheckResult;
        private const int CursorHideDelayMs = 200;
        private const int CursorPollIntervalMs = 100;
        private string _paletteId = ImeIndicatorDefaults.Palette;
        private string _customZhColor = ImeIndicatorDefaults.CustomZhColor;
        private int _indicatorAngle = ImeIndicatorDefaults.IndicatorAngle;
        private int _gap = ImeIndicatorDefaults.Gap;
        private int _shadowAngle = ImeIndicatorDefaults.ShadowAngle;
        private int _shadowDistance = ImeIndicatorDefaults.ShadowDistance;
        private IntPtr _foregroundHook = IntPtr.Zero;
        private NativeMethods.WinEventDelegate _foregroundHookProc;
        private ImePalette _ime = PaletteCatalog.Resolve(ImeIndicatorDefaults.Palette, ImeIndicatorDefaults.CustomZhColor);

        private readonly LanguageBlend _blend = new LanguageBlend();
        private float _presence;
        private bool _hasPosition;
        private bool _needSnap = true;
        private float _followX;
        private float _followY;
        private bool _flipX;
        private float _zoom;
        private bool _zoomValid;
        private float _bodyW = 30f;
        private float _bodyH = 30f;

        private int _surfaceVersion;
        private int _lastSurfaceVersion = -1;
        private int _lastTileX = int.MinValue;
        private int _lastTileY = int.MinValue;
        private int _lastAlpha = -1;

        public OverlayWindow(IndicatorService service)
        {
            _service = service;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Text = "";
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            Size = new Size(1, 1);
            Location = new Point(-32000, -32000);
            // Force creation of the window handle on the overlay thread.
            IntPtr hwnd = Handle;
            if (hwnd == IntPtr.Zero) throw new InvalidOperationException("无法创建悬浮层窗口。");
            _hwnd = hwnd;
            // Aero Peek (e.g. hovering a taskbar thumbnail) fades other windows to
            // glass and restores their previously cached surface afterwards. For
            // this always-moving topmost overlay that briefly shows up as a ghost
            // at the old position before catching up. Excluding the overlay from
            // Peek keeps it continuously composed and tracking instead.
            try
            {
                int excludeFromPeek = 1;
                NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_EXCLUDED_FROM_PEEK,
                    ref excludeFromPeek, Marshal.SizeOf(typeof(int)));
            }
            catch { }
            _foregroundHookProc = OnForegroundChanged;
            try
            {
                _foregroundHook = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
                    IntPtr.Zero, _foregroundHookProc, 0, 0, NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            }
            catch { _foregroundHook = IntPtr.Zero; }
            _clock.Start();
        }

        private void OnForegroundChanged(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            BeginTopMostRaiseIfCovered();
            if (_service != null) _service.WakeWatcher();
        }

        private void ReassertTopMost()
        {
            if (_disposed || _shuttingDown || !_windowShown) return;
            try
            {
                // SWP_NOREDRAW + SWP_NOSENDCHANGING keep the z-order switch from
                // triggering a repaint/composite pass on this UpdateLayeredWindow
                // surface (which showed up as a one-frame flash).
                NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE |
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER |
                    NativeMethods.SWP_NOREDRAW | NativeMethods.SWP_NOSENDCHANGING);
            }
            catch { }
        }

        /// <summary>
        /// Start the topmost swap sequence only when another visible window is
        /// actually above and overlaps the indicator. The swap fades out, holds
        /// fully transparent for 300 ms while invisibly tracking the cursor, then
        /// re-asserts topmost and fades back in. An idle topmost window makes no
        /// calls and the window is never hidden/re-shown during the swap.
        /// </summary>
        private void BeginTopMostRaiseIfCovered()
        {
            if (_disposed || _shuttingDown || !_windowShown || _topMostRaisePending) return;
            if (!HasOverlappingWindowAbove()) return;
            _topMostRaisePending = true;
            _topMostRaiseAtMs = 0;
            _lastTopMostCheckMs = _clock.ElapsedMilliseconds;
        }

        private bool HasOverlappingWindowAbove()
        {
            try
            {
                RECT self;
                if (!NativeMethods.GetWindowRect(Handle, out self)) return false;
                IntPtr above = NativeMethods.GetWindow(Handle, NativeMethods.GW_HWNDPREV);
                int guard = 0;
                while (above != IntPtr.Zero && guard++ < 128)
                {
                    if (NativeMethods.IsWindowVisible(above) && !NativeMethods.IsIconic(above) &&
                        !IsHigherBandShellSurface(above))
                    {
                        RECT r;
                        if (NativeMethods.GetWindowRect(above, out r) &&
                            r.Right > self.Left && r.Left < self.Right &&
                            r.Bottom > self.Top && r.Top < self.Bottom)
                            return true;
                    }
                    above = NativeMethods.GetWindow(above, NativeMethods.GW_HWNDPREV);
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Start menu, taskbar, search, action centre and taskbar flyouts live in a
        /// z-order band that a normal topmost window cannot enter, so raising against
        /// them would just be a wasted call on every check.
        /// </summary>
        private static bool IsHigherBandShellSurface(IntPtr hwnd)
        {
            try
            {
                StringBuilder cls = new StringBuilder(96);
                NativeMethods.GetClassName(hwnd, cls, cls.Capacity);
                string name = cls.ToString();
                if (name == "Shell_TrayWnd" || name == "Shell_SecondaryTrayWnd" ||
                    name == "Windows.UI.Core.CoreWindow" || name == "XamlExplorerHostIslandWindow" ||
                    name == "MultitaskingViewFrame" || name == "ForegroundStaging" ||
                    name == "Shell_InputSwitchTopLevelWindow" || name == "TaskListThumbnailWnd")
                    return true;
                uint pid;
                if (NativeMethods.GetWindowThreadProcessId(hwnd, out pid) == 0 || pid == 0) return false;
                string process = Process.GetProcessById((int)pid).ProcessName;
                return process == "StartMenuExperienceHost" || process == "ShellExperienceHost" ||
                       process == "SearchHost" || process == "SearchApp" || process == "LockApp";
            }
            catch { return false; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                cp.ExStyle &= ~WS_EX_APPWINDOW;
                cp.Style = (cp.Style | unchecked((int)0x80000000)) & ~0x00C00000; // WS_POPUP, no caption
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            int msg = m.Msg;
            if (msg == (int)NativeMethods.WM_TIMER)
            {
                if (m.WParam.ToInt64() == TimerId) OnTimerSafely();
                return;
            }
            if (msg == (int)OverlayMessages.VsyncTick)
            {
                Interlocked.Exchange(ref _tickPosted, 0);
                if (_timerOn) OnTimerSafely();
                return;
            }
            if (msg == (int)OverlayMessages.PinnedMove)
            {
                Interlocked.Exchange(ref _pinnedMovePosted, 0);
                OnPinnedMoveSafely();
                return;
            }
            if (msg == (int)OverlayMessages.Config || msg == (int)OverlayMessages.Wake || msg == (int)OverlayMessages.Ime)
            {
                _refreshNeeded = true;
                OnServiceSignalSafely();
                return;
            }
            if (msg == (int)OverlayMessages.Shutdown)
            {
                CleanupForShutdown(true);
                return;
            }
            if (msg == (int)NativeMethods.WM_MOUSEACTIVATE)
            {
                m.Result = new IntPtr(NativeMethods.MA_NOACTIVATE);
                return;
            }
            if (msg == (int)NativeMethods.WM_NCHITTEST)
            {
                m.Result = new IntPtr(NativeMethods.HTTRANSPARENT);
                return;
            }
            if (msg == 0x0014) // WM_ERASEBKGND
            {
                m.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Layered content is pushed with UpdateLayeredWindow; never paint here.
        }

        private void OnTimerSafely()
        {
            try { Tick(); }
            catch (Exception ex)
            {
                if (!_loggedFrameError) { PluginLog.Error("悬浮层帧异常：" + ex.Message); _loggedFrameError = true; }
                try { HideAndReset(); } catch { }
            }
        }

        private void OnPinnedMoveSafely()
        {
            try { HandlePinnedMove(); }
            catch (Exception ex)
            {
                if (!_loggedFrameError) { PluginLog.Error("悬浮层跟随异常：" + ex.Message); _loggedFrameError = true; }
            }
        }

        /// <summary>
        /// Easing off: the position track is decoupled from the render/vsync
        /// scheduler. A fast poller posts this message as soon as the pointer
        /// moves, and the window is moved with SetWindowPos (existing layered
        /// content is kept, no re-render), so the indicator is committed before
        /// the next composition instead of waiting for the next vsync tick.
        /// </summary>
        private void HandlePinnedMove()
        {
            if (_disposed || _shuttingDown || _easing || !_enabled || !_windowShown || _cursorPolling || !_timerOn) return;
            UpdatePlacement(0f);
            if (_zoom <= 0f) return;
            IndicatorStyle st = StyleCatalog.Find(_styleId);
            float shadowPad = StyleRenderer.ShadowPadding(_shadowDistance);
            int tileLeft = (int)Math.Round(_followX - (st.PadX + shadowPad) * _zoom);
            int tileTop = (int)Math.Round(_followY - (st.PadY + shadowPad) * _zoom);
            if (tileLeft == _lastTileX && tileTop == _lastTileY) return;
            if (NativeMethods.SetWindowPos(Handle, IntPtr.Zero, tileLeft, tileTop, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE |
                NativeMethods.SWP_NOOWNERZORDER | NativeMethods.SWP_NOSENDCHANGING))
            {
                _lastTileX = tileLeft;
                _lastTileY = tileTop;
            }
        }

        private void OnServiceSignalSafely()
        {
            try { HandleServiceSignal(); }
            catch (Exception ex)
            {
                if (!_loggedFrameError) { PluginLog.Error("悬浮层状态异常：" + ex.Message); _loggedFrameError = true; }
                try { HideAndReset(); } catch { }
            }
        }

        private void EnsureTimer()
        {
            if (_timerOn || _disposed || _shuttingDown) return;
            _lastTicks = 0;
            Interlocked.Exchange(ref _tickPosted, 0);
            VsyncSession session = new VsyncSession();
            Thread thread = new Thread(delegate() { VsyncLoop(session); });
            thread.IsBackground = true;
            thread.Name = "CapsLockLite.IMEIndicator.VSync";
            _vsyncSession = session;
            _vsyncThread = thread;
            _timerOn = true;
            thread.Start();
            EnsurePinnedTracker();
        }

        private void StopTimer()
        {
            if (!_timerOn) return;
            _timerOn = false;
            bool wasPolling = _cursorPolling;
            _cursorPolling = false;
            VsyncSession session = _vsyncSession;
            Thread thread = _vsyncThread;
            _vsyncSession = null;
            _vsyncThread = null;
            if (session != null) session.Running = false;
            try { StopPinnedTracker(); } catch { }
            // The worker normally blocks in DwmFlush() until the next composition,
            // so it exits within one display refresh. Never let shutdown hang on it.
            if (thread != null && thread.IsAlive)
            {
                try { thread.Join(120); } catch { }
            }
            if (wasPolling)
            {
                try { NativeMethods.KillTimer(Handle, new UIntPtr(TimerId)); } catch { }
            }
            Interlocked.Exchange(ref _tickPosted, 0);
            _lastTicks = 0;
        }

        private void EnsurePinnedTracker()
        {
            if (_pinnedThread != null && _pinnedThread.IsAlive) return;
            PinnedTrackSession session = new PinnedTrackSession();
            Thread thread = new Thread(delegate() { PinnedTrackLoop(session); });
            thread.IsBackground = true;
            thread.Name = "CapsLockLite.IMEIndicator.PinnedMove";
            _pinnedSession = session;
            _pinnedThread = thread;
            thread.Start();
        }

        private void StopPinnedTracker()
        {
            PinnedTrackSession session = _pinnedSession;
            Thread thread = _pinnedThread;
            _pinnedSession = null;
            _pinnedThread = null;
            if (session != null) session.Running = false;
            if (thread != null && thread.IsAlive)
            {
                try { thread.Join(150); } catch { }
            }
            Interlocked.Exchange(ref _pinnedMovePosted, 0);
            _pinnedSeenValid = false;
        }

        /// <summary>
        /// Only does work when easing is off and the indicator is actually on
        /// screen. 1 ms polling with the multimedia timer resolution keeps the
        /// pointer-to-window path short (~1-2 ms); the timer resolution is
        /// released again as soon as pinned tracking is not needed. The tracker
        /// never touches the window itself: it only posts a move request so all
        /// layered-window operations stay on the overlay UI thread.
        /// </summary>
        private void PinnedTrackLoop(PinnedTrackSession session)
        {
            bool fineTimer = false;
            try
            {
                while (session.Running && !_disposed && !_shuttingDown)
                {
                    try
                    {
                    bool active = !_easing && _enabled && _windowShown && !_cursorPolling;
                    if (!active)
                    {
                        _pinnedSeenValid = false;
                        if (fineTimer)
                        {
                            fineTimer = false;
                            try { NativeMethods.timeEndPeriod(1); } catch { }
                        }
                        Thread.Sleep(8);
                        continue;
                    }
                    if (!fineTimer)
                    {
                        fineTimer = true;
                        try { NativeMethods.timeBeginPeriod(1); } catch { }
                    }
                    POINT p;
                    if (NativeMethods.GetCursorPos(out p))
                    {
                        if (!_pinnedSeenValid || p.X != _pinnedSeenX || p.Y != _pinnedSeenY)
                        {
                            _pinnedSeenX = p.X;
                            _pinnedSeenY = p.Y;
                            _pinnedSeenValid = true;
                            if (Interlocked.Exchange(ref _pinnedMovePosted, 1) == 0)
                            {
                                if (!NativeMethods.PostMessage(_hwnd, OverlayMessages.PinnedMove, IntPtr.Zero, IntPtr.Zero))
                                    Interlocked.Exchange(ref _pinnedMovePosted, 0);
                            }
                        }
                    }
                    Thread.Sleep(1);
                    }
                    catch { Thread.Sleep(8); }
                }
            }
            catch { }
            finally
            {
                if (fineTimer)
                {
                    try { NativeMethods.timeEndPeriod(1); } catch { }
                }
            }
        }

        /// <summary>
        /// Frame scheduler. DwmFlush() returns once per desktop composition, which
        /// is tied to the display's vertical refresh, so each rendered frame lands
        /// on a real refresh boundary. The selected refresh rate only throttles how
        /// many compositions produce a new frame; it can never exceed the display.
        /// </summary>
        private void VsyncLoop(VsyncSession session)
        {
            long nextDeadline = 0;
            while (session.Running && _timerOn && !_disposed && !_shuttingDown)
            {
                int hr = NativeMethods.DwmFlush();
                if (!session.Running || !_timerOn || _disposed || _shuttingDown) return;

                int hz = RefreshRateCatalog.Normalize(_refreshRate);
                long period = (long)Math.Round((double)Stopwatch.Frequency / hz);
                if (hr != 0)
                {
                    // Composition disabled/unavailable: pace with a short sleep
                    // rather than spinning on failing DwmFlush calls.
                    Thread.Sleep(Math.Max(1, 500 / hz));
                }

                long now = Stopwatch.GetTimestamp();
                if (nextDeadline == 0) nextDeadline = now;
                long tolerance = Math.Max(1L, (long)(Stopwatch.Frequency * 0.0005));
                if (now + tolerance < nextDeadline) continue;

                if (Interlocked.Exchange(ref _tickPosted, 1) != 0)
                {
                    // A frame is still queued on the UI thread: skip this
                    // composition instead of building a backlog.
                    nextDeadline = now + period;
                    continue;
                }
                if (!NativeMethods.PostMessage(Handle, OverlayMessages.VsyncTick, IntPtr.Zero, IntPtr.Zero))
                {
                    Interlocked.Exchange(ref _tickPosted, 0);
                    nextDeadline = now + period;
                    continue;
                }
                nextDeadline += period;
                if (nextDeadline < now) nextDeadline = now + period;
            }
        }

        private void RefreshFromService()
        {
            IndicatorConfig cfg;
            bool enabled;
            ImeObservation obs;
            _service.TryGetRuntime(out cfg, out enabled, out obs);
            bool first = !_configReady;
            bool styleChanged = first || !string.Equals(cfg.Style, _styleId, StringComparison.OrdinalIgnoreCase);
            bool sizeChanged = first || cfg.Size != _sizePercent;
            bool placementChanged = first || IndicatorConfigStore.NormalizeIndicatorAngle(cfg.IndicatorAngle) != _indicatorAngle;
            bool shadowChanged = first || IndicatorConfigStore.NormalizeShadowAngle(cfg.ShadowAngle) != _shadowAngle ||
                                 IndicatorConfigStore.NormalizeShadowDistance(cfg.ShadowDistance) != _shadowDistance;
            bool paletteChanged = first || !string.Equals(cfg.Palette, _paletteId, StringComparison.OrdinalIgnoreCase) ||
                                  !string.Equals(cfg.CustomZhColor, _customZhColor, StringComparison.OrdinalIgnoreCase);
            int nextRefreshRate = IndicatorConfigStore.NormalizeRefreshRate(cfg.RefreshRate);
            _configReady = true;
            _config = cfg;
            _sizePercent = IndicatorConfigStore.NormalizeSize(cfg.Size);
            _opacity = IndicatorConfigStore.NormalizeOpacity(cfg.Opacity);
            _indicatorAngle = IndicatorConfigStore.NormalizeIndicatorAngle(cfg.IndicatorAngle);
            _gap = IndicatorConfigStore.NormalizeGap(cfg.Gap);
            _shadowAngle = IndicatorConfigStore.NormalizeShadowAngle(cfg.ShadowAngle);
            _shadowDistance = IndicatorConfigStore.NormalizeShadowDistance(cfg.ShadowDistance);
            _animate = cfg.Animate;
            _easing = cfg.Easing;
            _hideWithCursor = cfg.HideWithCursor;
            _refreshRate = nextRefreshRate;
            if (styleChanged || sizeChanged || paletteChanged || shadowChanged)
            {
                _styleId = StyleCatalog.Normalize(cfg.Style);
                _paletteId = PaletteCatalog.Normalize(cfg.Palette);
                _customZhColor = cfg.CustomZhColor;
                _ime = PaletteCatalog.Resolve(cfg.Palette, cfg.CustomZhColor);
                _frameDirty = true;
            }
            if (styleChanged || sizeChanged)
            {
                _zoomValid = false;
                _needSnap = true;
            }
            if (placementChanged) _needSnap = true;
            _enabled = enabled;
            _obs = obs;
            _refreshNeeded = false;
        }

        private void HandleServiceSignal()
        {
            RefreshFromService();
            if (_enabled && _obs.State != ImeLanguage.Unknown)
            {
                EnsureTimer();
            }
            else if (_presence > 0f)
            {
                EnsureTimer();
            }
            else
            {
                if (_windowShown) HideAndReset();
                else StopTimer();
            }
        }

        private void HideAndReset(bool keepCursorPoll = false)
        {
            _topMostRaisePending = false;
            _topMostRaiseAtMs = 0;
            if (_windowShown)
            {
                try { NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE); } catch { }
                _windowShown = false;
            }
            _blend.Clear();
            // When parking because the pointer is hidden, keep the placement and
            // flip-animation state alive: the polling branch below keeps advancing
            // it invisibly, so resuming continues the motion instead of snapping.
            if (!keepCursorPoll)
            {
                _hasPosition = false;
                _needSnap = true;
                _zoomValid = false;
            }
            _presence = 0f;
            _frameDirty = true;
            _surfaceVersion++;
            _lastSurfaceVersion = -1;
            _lastTileX = int.MinValue;
            _lastTileY = int.MinValue;
            _lastAlpha = -1;
            StopTimer();
            if (keepCursorPoll && _hideWithCursor && !_disposed && !_shuttingDown)
            {
                // Parked because the pointer is hidden: poll quietly for it to
                // reappear instead of stopping all monitoring.
                _lastTicks = 0;
                NativeMethods.SetTimer(Handle, new UIntPtr(TimerId), CursorPollIntervalMs, IntPtr.Zero);
                _timerOn = true;
                _cursorPolling = true;
            }
        }

        internal static bool AnyMouseButtonDown()
        {
            try
            {
                return (NativeMethods.GetAsyncKeyState(0x01) & 0x8000) != 0 ||
                       (NativeMethods.GetAsyncKeyState(0x02) & 0x8000) != 0 ||
                       (NativeMethods.GetAsyncKeyState(0x04) & 0x8000) != 0 ||
                       (NativeMethods.GetAsyncKeyState(0x05) & 0x8000) != 0 ||
                       (NativeMethods.GetAsyncKeyState(0x06) & 0x8000) != 0;
            }
            catch { return false; }
        }

        private static bool CursorIsVisible()
        {
            try
            {
                CURSORINFO info = new CURSORINFO();
                info.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
                if (!NativeMethods.GetCursorInfo(ref info)) return true;
                if ((info.flags & NativeMethods.CURSOR_SHOWING) == 0) return false;
                if (info.hCursor == IntPtr.Zero) return false;
                // Firefox's fullscreen video hides the pointer by switching to a
                // blank custom cursor (IDC_NONE) while CURSOR_SHOWING stays set.
                // Rasterise the cursor once per handle and cache whether it is blank.
                if (info.hCursor != _cursorBlankCheckHandle)
                {
                    _cursorBlankCheckHandle = info.hCursor;
                    _cursorBlankCheckResult = CursorIsBlank(info.hCursor);
                }
                return !_cursorBlankCheckResult;
            }
            catch { return true; }
        }

        private static bool CursorIsBlank(IntPtr hCursor)
        {
            try
            {
                using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            NativeMethods.DrawIconEx(hdc, 0, 0, hCursor, 32, 32, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
                        }
                        finally { g.ReleaseHdc(hdc); }
                    }
                    BitmapData data = bmp.LockBits(new Rectangle(0, 0, 32, 32), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int bytes = Math.Abs(data.Stride) * 32;
                        byte[] pixels = new byte[bytes];
                        Marshal.Copy(data.Scan0, pixels, 0, bytes);
                        for (int i = 3; i < bytes; i += 4)
                            if (pixels[i] != 0) return false;
                        return true;
                    }
                    finally { bmp.UnlockBits(data); }
                }
            }
            catch { return false; }
        }

        private static int CursorMetric(int index, uint dpi)
        {
            try
            {
                int value = NativeMethods.GetSystemMetricsForDpi(index, dpi);
                if (value > 0) return value;
            }
            catch { }
            try
            {
                int value = NativeMethods.GetSystemMetrics(index);
                if (value > 0) return (int)Math.Round(value * (dpi / 96f));
            }
            catch { }
            return (int)Math.Round(32f * (dpi / 96f));
        }

        private bool UpdatePlacement(float dt)
        {
            POINT p;
            if (!NativeMethods.GetCursorPos(out p)) return false;
            IntPtr mon = NativeMethods.MonitorFromPoint(p, NativeMethods.MONITOR_DEFAULTTONEAREST);
            RectangleF work = new RectangleF(0f, 0f, 1024f, 768f);
            uint dpi = 96;
            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (mon != IntPtr.Zero)
            {
                try
                {
                    if (NativeMethods.GetMonitorInfo(mon, ref mi))
                        work = new RectangleF(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
                }
                catch { }
                try
                {
                    uint dx, dy;
                    if (NativeMethods.GetDpiForMonitor(mon, NativeMethods.MDT_EFFECTIVE_DPI, out dx, out dy) == 0 && dx >= 48)
                        dpi = dx;
                }
                catch { dpi = 96; }
            }
            float dpiScale = dpi / 96f;
            if (dpiScale < 0.5f) dpiScale = 0.5f;
            if (dpiScale > 4f) dpiScale = 4f;

            IndicatorStyle st = StyleCatalog.Find(_styleId);
            float zoom = (_sizePercent / 100f) * dpiScale;
            bool zoomChanged = false;
            if (!_zoomValid || Math.Abs(zoom - _zoom) > 0.0001f)
            {
                _zoom = zoom;
                _zoomValid = true;
                zoomChanged = true;
                _needSnap = true;
                _frameDirty = true;
            }
            _bodyW = st.Width * _zoom;
            _bodyH = st.Height * _zoom;
            float cursorW = CursorMetric(NativeMethods.SM_CXCURSOR, dpi);
            float cursorH = CursorMetric(NativeMethods.SM_CYCURSOR, dpi);
            float extraGap = IndicatorConfigStore.NormalizeGap(_gap) * dpiScale;
            float clearance = 5f * dpiScale + extraGap;
            float margin = 2f * dpiScale;
            float hysteresis = 2f * dpiScale;

            PlacementResult place = Placement.ComputeAtAngle(p.X, p.Y, work, _bodyW, _bodyH, cursorW, cursorH,
                clearance, margin, hysteresis, _flipX, _indicatorAngle);
            _flipX = place.FlipX;

            if (!_easing)
            {
                // Easing disabled: land on the computed cursor target every tick,
                // with no smoothing lag or damping. Edge flips still apply.
                _followX = place.X;
                _followY = place.Y;
                _hasPosition = true;
                _needSnap = false;
                return zoomChanged;
            }

            if (!_hasPosition || _needSnap)
            {
                _followX = place.X;
                _followY = place.Y;
                _hasPosition = true;
                _needSnap = false;
            }
            else
            {
                float dx = place.X - _followX;
                float dy = place.Y - _followY;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dist > 240f * dpiScale)
                {
                    _followX = place.X;
                    _followY = place.Y;
                }
                else if (dist > 0f)
                {
                    // Snappy exponential follow (16 ms time constant): covers
                    // most of the remaining distance within one 60 Hz frame while
                    // keeping motion smooth. Easing off bypasses this entirely.
                    float factor = 1f - (float)Math.Exp(-dt / 0.016f);
                    _followX += dx * factor;
                    _followY += dy * factor;
                    if (Math.Abs(place.X - _followX) < 0.12f && Math.Abs(place.Y - _followY) < 0.12f)
                    {
                        _followX = place.X;
                        _followY = place.Y;
                    }
                }
            }
            return zoomChanged;
        }

        private void RenderFrame()
        {
            IndicatorStyle st = StyleCatalog.Find(_styleId);
            float zoom = _zoom;
            if (zoom <= 0f) zoom = 1f;
            float shadowPad = StyleRenderer.ShadowPadding(_shadowDistance);
            int tileW = Math.Max(1, (int)Math.Ceiling((st.Width + 2f * (st.PadX + shadowPad)) * zoom));
            int tileH = Math.Max(1, (int)Math.Ceiling((st.Height + 2f * (st.PadY + shadowPad)) * zoom));
            if (_frameBitmap == null || _frameBitmap.Width != tileW || _frameBitmap.Height != tileH)
            {
                if (_frameBitmap != null) { try { _frameBitmap.Dispose(); } catch { } }
                _frameBitmap = new Bitmap(tileW, tileH, PixelFormat.Format32bppPArgb);
            }
            using (Graphics g = Graphics.FromImage(_frameBitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform((st.PadX + shadowPad) * zoom, (st.PadY + shadowPad) * zoom);
                g.ScaleTransform(zoom, zoom);
                bool fromZh = _blend.HasValue ? _blend.FromZh : true;
                bool toZh = _blend.HasValue ? _blend.ToZh : fromZh;
                float p = _blend.HasValue ? _blend.ProgressOut : 0f;
                StyleRenderer.Draw(g, _styleId, fromZh, toZh, p, _ime, _shadowAngle, _shadowDistance);
            }
            _surface.CopyBitmap(_frameBitmap);
            _surfaceVersion++;
        }

        private void Tick()
        {
            if (_inTick || _disposed || _shuttingDown) return;
            _inTick = true;
            try
            {
                long now = _clock.ElapsedTicks;
                float elapsed = _lastTicks == 0 ? 0.016f : (float)((now - _lastTicks) / (double)Stopwatch.Frequency);
                _lastTicks = now;
                float dt = elapsed;
                if (dt <= 0f) dt = 0.001f;
                if (dt > 0.033f) dt = 0.033f;
                if (_refreshNeeded) RefreshFromService();

                bool cursorShown = true;
                if (_hideWithCursor)
                {
                    // Shell surfaces (e.g. holding a taskbar button for Aero Peek)
                    // can blank the cursor while a mouse button is held. Treat the
                    // pointer as visible during any mouse press so the indicator is
                    // not hidden by that transient system state.
                    cursorShown = CursorIsVisible() || AnyMouseButtonDown();
                    if (cursorShown || !_enabled) _cursorHiddenSinceMs = -1;
                    else if (_cursorHiddenSinceMs < 0) _cursorHiddenSinceMs = _clock.ElapsedMilliseconds;
                }
                else
                {
                    _cursorHiddenSinceMs = -1;
                }

                if (_cursorPolling)
                {
                    if (cursorShown || !_hideWithCursor || !_enabled)
                    {
                        StopTimer();
                        if (_enabled && _obs.State != ImeLanguage.Unknown) EnsureTimer();
                    }
                    else
                    {
                        // Keep the edge-flip / follow animation advancing in real time
                        // while the window is parked hidden. It resumes from this position.
                        float placementDt = elapsed > 0f ? elapsed : dt;
                        if (placementDt > 0.5f) placementDt = 0.5f;
                        UpdatePlacement(placementDt);
                    }
                    return;
                }

                // The watcher already debounces and validates the foreground
                // sample. Never re-check the focus handle per frame: doing so
                // hid the indicator on every window switch even when the input
                // method was unchanged.
                ImeLanguage desired = ImeLanguage.Unknown;
                if (_enabled && _obs.State != ImeLanguage.Unknown) desired = _obs.State;
                bool cursorHideActive = _hideWithCursor && !cursorShown && _cursorHiddenSinceMs >= 0 &&
                    (_clock.ElapsedMilliseconds - _cursorHiddenSinceMs) >= CursorHideDelayMs;
                bool wantVisible = _enabled && desired != ImeLanguage.Unknown && !cursorHideActive;

                // A topmost re-raise runs as one sequence: fade out, stay fully
                // transparent for 300 ms, then re-assert topmost and fade back in.
                // The window stays shown at alpha 0 and keeps tracking the cursor
                // invisibly, so there is no hide/show frame at the old position.
                if (_topMostRaisePending)
                {
                    if (!wantVisible || !_windowShown)
                    {
                        _topMostRaisePending = false;
                        _topMostRaiseAtMs = 0;
                    }
                    else if (_topMostRaiseAtMs != 0 && _clock.ElapsedMilliseconds >= _topMostRaiseAtMs)
                    {
                        _topMostRaisePending = false;
                        _topMostRaiseAtMs = 0;
                        _lastTopMostCheckMs = _clock.ElapsedMilliseconds;
                        ReassertTopMost();
                    }
                }

                // Check once a second (not every frame) whether a visible window is
                // actually above and covering the indicator.
                if (!_topMostRaisePending && _windowShown && wantVisible &&
                    _clock.ElapsedMilliseconds - _lastTopMostCheckMs >= TopMostCheckIntervalMs)
                {
                    _lastTopMostCheckMs = _clock.ElapsedMilliseconds;
                    BeginTopMostRaiseIfCovered();
                }
                bool topMostHold = _topMostRaisePending && _windowShown;
                float targetPresence = (wantVisible && !_topMostRaisePending) ? 1f : 0f;
                if (_presence < targetPresence)
                {
                    _presence += dt / 0.160f;
                    if (_presence > targetPresence) _presence = targetPresence;
                }
                else if (_presence > targetPresence)
                {
                    _presence -= dt / 0.130f;
                    if (_presence < targetPresence) _presence = targetPresence;
                }
                bool holdTransparent = topMostHold && _presence <= 0f;
                if (holdTransparent && _topMostRaiseAtMs == 0)
                    _topMostRaiseAtMs = _clock.ElapsedMilliseconds + TopMostRaiseGapMs;

                bool dirty = _frameDirty;
                if (wantVisible)
                {
                    bool desiredZh = desired == ImeLanguage.Chinese;
                    bool beforeHas = _blend.HasValue, beforeFrom = _blend.FromZh, beforeTo = _blend.ToZh, beforeSwitch = _blend.Switching;
                    float beforeMix = _blend.Mix;
                    _blend.SetDesired(desiredZh, _animate);
                    if (beforeHas != _blend.HasValue || beforeFrom != _blend.FromZh || beforeTo != _blend.ToZh ||
                        beforeSwitch != _blend.Switching || Math.Abs(beforeMix - _blend.Mix) > 0.0001f)
                        dirty = true;
                    if (_blend.Advance(dt, StyleCatalog.Find(_styleId).DurationMs)) dirty = true;
                }

                if (!topMostHold && (_presence <= 0f || !_blend.HasValue))
                {
                    HideAndReset(_hideWithCursor && !cursorShown && _enabled);
                    return;
                }

                // Draw with current state before deciding to show a new frame.
                bool zoomChanged = UpdatePlacement(dt);
                if (dirty || zoomChanged || _frameDirty)
                {
                    RenderFrame();
                    _frameDirty = false;
                }
                IndicatorStyle st = StyleCatalog.Find(_styleId);
                float shadowPad = StyleRenderer.ShadowPadding(_shadowDistance);
                int tileLeft = (int)Math.Round(_followX - (st.PadX + shadowPad) * _zoom);
                int tileTop = (int)Math.Round(_followY - (st.PadY + shadowPad) * _zoom);
                int alpha = (int)Math.Round(Anim.Clamp01(_presence * (_opacity / 100f)) * 255f);
                if (holdTransparent) alpha = 0;
                else if (alpha < 1) alpha = 1;
                if (alpha > 255) alpha = 255;

                bool needUpdate = _lastSurfaceVersion != _surfaceVersion || _lastTileX != tileLeft ||
                                  _lastTileY != tileTop || _lastAlpha != alpha;
                if (needUpdate)
                {
                    bool wasShown = _windowShown;
                    bool ok = _surface.Update(Handle, tileLeft, tileTop, (byte)alpha);
                    if (ok)
                    {
                        _lastSurfaceVersion = _surfaceVersion;
                        _lastTileX = tileLeft;
                        _lastTileY = tileTop;
                        _lastAlpha = alpha;
                        if (!wasShown)
                        {
                            // Update the layered surface (new position + low fade-in
                            // alpha) BEFORE showing the window. Showing first would
                            // expose the stale cached frame at the old cursor position
                            // for one frame after a cursor-hidden pause.
                            NativeMethods.ShowWindow(Handle, NativeMethods.SW_SHOWNOACTIVATE);
                            _windowShown = true;
                            ReassertTopMost();
                            _lastTopMostCheckMs = _clock.ElapsedMilliseconds;
                        }
                    }
                    else if (!_loggedFrameError)
                    {
                        PluginLog.Error("UpdateLayeredWindow 失败，错误码 " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture));
                        _loggedFrameError = true;
                    }
                }
            }
            finally { _inTick = false; }
        }

        private void CleanupForShutdown(bool exitThread)
        {
            if (_shuttingDown) { if (exitThread) Application.ExitThread(); return; }
            _shuttingDown = true;
            try { StopTimer(); } catch { }
            if (_foregroundHook != IntPtr.Zero)
            {
                try { NativeMethods.UnhookWinEvent(_foregroundHook); } catch { }
                _foregroundHook = IntPtr.Zero;
            }
            if (_windowShown)
            {
                try { NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE); } catch { }
                _windowShown = false;
            }
            try { _surface.Dispose(); } catch { }
            if (_frameBitmap != null) { try { _frameBitmap.Dispose(); _frameBitmap = null; } catch { } }
            if (exitThread) Application.ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                if (!_shuttingDown) CleanupForShutdown(false);
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class IndicatorService
    {
        private readonly object _gate = new object();
        private readonly object _lifecycle = new object();
        private IndicatorConfig _config = new IndicatorConfig();
        private bool _enabled;
        private bool _shutdown;
        private ImeObservation _latest = ImeObservation.Empty;
        private bool _resetTracker = true;
        private IntPtr _overlayHwnd = IntPtr.Zero;
        private Thread _overlayThread;
        private Thread _watcherThread;
        private readonly ManualResetEvent _overlayReady = new ManualResetEvent(false);
        private readonly AutoResetEvent _wakeEvent = new AutoResetEvent(false);
        private readonly ManualResetEvent _shutdownEvent = new ManualResetEvent(false);
        private string _threadError;

        private static bool SameObservation(ImeObservation a, ImeObservation b)
        {
            return a.State == b.State && string.Equals(a.Key, b.Key, StringComparison.Ordinal);
        }

        public void UpdateConfig(IndicatorConfig config)
        {
            if (config == null) return;
            lock (_gate) { _config = config.Clone(); }
            WakeWatcher();
            PostOverlay(OverlayMessages.Config);
            PostOverlay(OverlayMessages.Wake);
        }

        /// <summary>Wakes the sampling thread without touching overlay state.</summary>
        public void WakeWatcher()
        {
            try { _wakeEvent.Set(); } catch { }
        }

        /// <summary>
        /// Start or stop the active overlay. Threads are created lazily and stay
        /// parked while disabled; no timer runs and the IME watcher blocks on an
        /// event. Returns false (with a message) when the overlay cannot start.
        /// </summary>
        public bool TrySetEnabled(bool enabled, out string error)
        {
            error = null;
            lock (_lifecycle)
            {
                if (_shutdown) { error = "插件已停止。"; return false; }
                if (enabled)
                {
                    bool alive = _overlayThread != null && _overlayThread.IsAlive && _watcherThread != null && _watcherThread.IsAlive;
                    IntPtr hwnd;
                    lock (_gate) { hwnd = _overlayHwnd; }
                    if (!alive || hwnd == IntPtr.Zero)
                    {
                        if (!StartThreadsLocked(out error)) return false;
                    }
                }
                lock (_gate)
                {
                    _enabled = enabled;
                    _latest = ImeObservation.Empty;
                    _resetTracker = true;
                }
                _wakeEvent.Set();
                PostOverlay(OverlayMessages.Config);
                PostOverlay(OverlayMessages.Wake);
                return true;
            }
        }

        private bool StartThreadsLocked(out string error)
        {
            error = null;
            if (_shutdown) { error = "插件已停止。"; return false; }
            // If a previous thread exists but has died, it is replaced. Avoid
            // starting a duplicate while one is still alive.
            if (_overlayThread != null && _overlayThread.IsAlive)
            {
                EnsureWatcherThread();
                return true;
            }
            _overlayReady.Reset();
            lock (_gate)
            {
                _overlayHwnd = IntPtr.Zero;
                _threadError = null;
            }
            Thread o = new Thread(OverlayThreadProc);
            o.IsBackground = true;
            o.Name = "CapsLockLite.IMEIndicator.Overlay";
            try { o.SetApartmentState(ApartmentState.STA); } catch { }
            _overlayThread = o;
            o.Start();
            if (!_overlayReady.WaitOne(2200))
            {
                error = "悬浮层线程未能及时启动。";
                return false;
            }
            lock (_gate)
            {
                if (_overlayHwnd == IntPtr.Zero)
                {
                    error = string.IsNullOrEmpty(_threadError) ? "无法创建悬浮层窗口。" : _threadError;
                    return false;
                }
            }
            EnsureWatcherThread();
            return true;
        }

        private void EnsureWatcherThread()
        {
            if (_watcherThread != null && _watcherThread.IsAlive) return;
            Thread w = new Thread(WatcherThreadProc);
            w.IsBackground = true;
            w.Name = "CapsLockLite.IMEIndicator.IME";
            try { w.SetApartmentState(ApartmentState.MTA); } catch { }
            _watcherThread = w;
            w.Start();
        }

        private void OverlayThreadProc()
        {
            OverlayWindow window = null;
            try
            {
                window = new OverlayWindow(this);
                IntPtr hwnd = window.Handle;
                lock (_gate) { _overlayHwnd = hwnd; }
                _overlayReady.Set();
                Application.Run(new ApplicationContext());
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _overlayHwnd = IntPtr.Zero;
                    _threadError = ex.Message;
                }
                _overlayReady.Set();
                PluginLog.Error("悬浮层线程异常：" + ex);
            }
            finally
            {
                if (window != null)
                {
                    try { window.Dispose(); } catch { }
                }
                lock (_gate) { _overlayHwnd = IntPtr.Zero; }
            }
        }

        private void WatcherThreadProc()
        {
            ImeStateTracker tracker = new ImeStateTracker();
            try
            {
                while (true)
                {
                    if (_shutdownEvent.WaitOne(0)) return;
                    bool enabled;
                    bool reset;
                    lock (_gate)
                    {
                        enabled = _enabled;
                        reset = _resetTracker;
                        if (reset) _resetTracker = false;
                    }
                    if (!enabled)
                    {
                        WaitHandle.WaitAny(new WaitHandle[] { _wakeEvent, _shutdownEvent }, 250);
                        continue;
                    }
                    if (reset) tracker.Reset();
                    // Holding a taskbar button makes Windows temporarily clear the
                    // foreground window (GetForegroundWindow returns NULL). That is
                    // a shell transition, not an IME change: keep the last committed
                    // observation instead of feeding Unknown, which would hide the
                    // indicator for as long as the button stays pressed.
                    bool transientForeground = NativeMethods.GetForegroundWindow() == IntPtr.Zero &&
                                               OverlayWindow.AnyMouseButtonDown();
                    if (!transientForeground)
                    {
                        ImeObservation raw;
                        try
                        {
                            FocusInfo focus;
                            raw = ImeDetector.TryGetFocus(out focus) ? ImeDetector.SampleLegacy(focus) : ImeObservation.Empty;
                        }
                        catch (Exception ex) { raw = ImeObservation.Empty; PluginLog.Error("状态采样异常：" + ex.Message); }
                        ImeObservation obs = tracker.Feed(raw);
                        bool changed = false;
                        lock (_gate)
                        {
                            if (_enabled && !_shutdown && !SameObservation(_latest, obs))
                            {
                                _latest = obs;
                                changed = true;
                            }
                        }
                        if (changed) PostOverlay(OverlayMessages.Ime);
                    }
                    WaitHandle.WaitAny(new WaitHandle[] { _wakeEvent, _shutdownEvent }, 45);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Error("IME 查询线程异常：" + ex.Message);
            }
        }

        public void TryGetRuntime(out IndicatorConfig config, out bool enabled, out ImeObservation obs)
        {
            lock (_gate)
            {
                config = _config.Clone();
                enabled = _enabled;
                obs = _latest;
            }
        }

        private void PostOverlay(uint message)
        {
            IntPtr hwnd;
            lock (_gate) { hwnd = _overlayHwnd; }
            if (hwnd != IntPtr.Zero)
            {
                try { NativeMethods.PostMessage(hwnd, message, IntPtr.Zero, IntPtr.Zero); } catch { }
            }
        }

        public void Shutdown()
        {
            Thread o;
            Thread w;
            lock (_lifecycle)
            {
                lock (_gate)
                {
                    if (_shutdown) return;
                    _shutdown = true;
                    _enabled = false;
                    _latest = ImeObservation.Empty;
                    o = _overlayThread;
                    w = _watcherThread;
                    _overlayThread = null;
                    _watcherThread = null;
                }
                _shutdownEvent.Set();
                _wakeEvent.Set();
                PostOverlay(OverlayMessages.Shutdown);
            }
            try { if (o != null && o.IsAlive) o.Join(1600); } catch { }
            try { if (w != null && w.IsAlive) w.Join(1200); } catch { }
            bool bothStopped = (o == null || !o.IsAlive) && (w == null || !w.IsAlive);
            if (bothStopped)
            {
                // Safe to release wait handles once no worker can touch them.
                try { _overlayReady.Close(); } catch { }
                try { _wakeEvent.Close(); } catch { }
                try { _shutdownEvent.Close(); } catch { }
            }
        }
    }
}
