using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CapsLockLite
{
    /// <summary>Marks a control that caches theme colours and repaints itself.</summary>
    internal interface IThemeAware
    {
        void ApplyPalette();
    }

    internal static class ThemeIds
    {
        public const string Obsidian = "obsidian";
        public const string Porcelain = "porcelain";
        public const string Graphite = "graphite";
        public const string Oat = "oat";
        public const string Terracotta = "terracotta";
        public const string Mulberry = "mulberry";
        /// <summary>Theme used by fresh installs and when no valid choice exists.</summary>
        public const string Default = Oat;
    }

    /// <summary>User-facing metadata for one of the six Tidal Layers themes.</summary>
    internal sealed class ThemeChoice
    {
        public string Id;
        public string Name;
        public string EnglishName;
        public string Code;
        public string Character;
        public bool IsDark;
        public Color Accent;
        public Color Canvas;
        public Color Card;
        public Color Ink;
        public Color RailColor;
        public Color AltColor;
        public Color StrokeColor;
        public Color OnAccentColor;
    }

    /// <summary>
    /// Tidal Layers design tokens: one active palette, six complete themes and
    /// one metric scale. Everything visual is expressed here so a theme switch
    /// is a palette swap across every window, menu, dialog and custom control.
    /// </summary>
    internal static partial class Theme
    {
        public static bool IsDark { get; private set; }
        public static string CurrentId { get; private set; }
        public static string CurrentName { get { ThemeChoice c = Current; return c == null ? "" : c.Name; } }

        private static readonly ThemeChoice[] _choices = new ThemeChoice[]
        {
            new ThemeChoice { Id = ThemeIds.Oat, Name = "燕麦", EnglishName = "Oat", Character = "温暖纸感 · 橄榄", Code = "OAT", RailColor = Color.FromArgb(230,220,203), AltColor = Color.FromArgb(235,226,210), StrokeColor = Color.FromArgb(217,204,184), OnAccentColor = Color.White, IsDark = false,
                Accent = Color.FromArgb(100,114,76), Canvas = Color.FromArgb(239,233,222), Card = Color.FromArgb(255,253,248), Ink = Color.FromArgb(47,42,35) },
            new ThemeChoice { Id = ThemeIds.Graphite, Name = "石墨", EnglishName = "Graphite", Character = "低调研磨 · 雾蓝", Code = "GRAPHITE", RailColor = Color.FromArgb(20,23,25), AltColor = Color.FromArgb(48,54,59), StrokeColor = Color.FromArgb(55,63,70), OnAccentColor = Color.FromArgb(16,35,46), IsDark = true,
                Accent = Color.FromArgb(134,176,210), Canvas = Color.FromArgb(28,32,36), Card = Color.FromArgb(36,40,44), Ink = Color.FromArgb(236,239,241) },
            new ThemeChoice { Id = ThemeIds.Porcelain, Name = "晨雾瓷", EnglishName = "Morning Porcelain", Character = "冷调浅色 · 深松青", Code = "PORCELAIN", RailColor = Color.FromArgb(215,231,236), AltColor = Color.FromArgb(227,239,242), StrokeColor = Color.FromArgb(196,214,220), OnAccentColor = Color.White, IsDark = false,
                Accent = Color.FromArgb(8,127,117), Canvas = Color.FromArgb(234,242,244), Card = Color.White, Ink = Color.FromArgb(18,39,48) },
            new ThemeChoice { Id = ThemeIds.Obsidian, Name = "深海曜石", EnglishName = "Tidal Obsidian", Character = "冷调深色 · 海玻璃青", Code = "OBSIDIAN", RailColor = Color.FromArgb(7,18,25), AltColor = Color.FromArgb(29,54,70), StrokeColor = Color.FromArgb(41,67,83), OnAccentColor = Color.FromArgb(5,43,41), IsDark = true,
                Accent = Color.FromArgb(78,217,196), Canvas = Color.FromArgb(12,24,33), Card = Color.FromArgb(19,37,50), Ink = Color.FromArgb(242,248,247) },
            new ThemeChoice { Id = ThemeIds.Terracotta, Name = "赤陶", EnglishName = "Terracotta", Character = "大地暖色 · 陶红", Code = "TERRACOTTA", RailColor = Color.FromArgb(232,211,195), AltColor = Color.FromArgb(240,226,213), StrokeColor = Color.FromArgb(217,193,175), OnAccentColor = Color.White, IsDark = false,
                Accent = Color.FromArgb(180,86,60), Canvas = Color.FromArgb(241,231,221), Card = Color.FromArgb(255,252,247), Ink = Color.FromArgb(51,37,30) },
            new ThemeChoice { Id = ThemeIds.Mulberry, Name = "莓紫", EnglishName = "Mulberry", Character = "暮色莓紫 · 烟粉", Code = "MULBERRY", RailColor = Color.FromArgb(24,18,29), AltColor = Color.FromArgb(58,45,68), StrokeColor = Color.FromArgb(72,56,82), OnAccentColor = Color.FromArgb(42,19,32), IsDark = true,
                Accent = Color.FromArgb(215,155,176), Canvas = Color.FromArgb(31,23,37), Card = Color.FromArgb(43,34,51), Ink = Color.FromArgb(248,240,245) },
        };

        public static IList<ThemeChoice> Choices { get { return _choices; } }
        public static ThemeChoice Current { get; private set; }

        public static string NormalizeId(string id, bool legacyDark)
        {
            if (string.IsNullOrEmpty(id)) return legacyDark ? ThemeIds.Obsidian : ThemeIds.Default;
            for (int i = 0; i < _choices.Length; i++)
                if (string.Equals(_choices[i].Id, id, StringComparison.OrdinalIgnoreCase)) return _choices[i].Id;
            // Accept the user-facing names for hand-edited configs as well.
            for (int i = 0; i < _choices.Length; i++)
                if (string.Equals(_choices[i].Name, id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(_choices[i].EnglishName, id, StringComparison.OrdinalIgnoreCase)) return _choices[i].Id;
            return legacyDark ? ThemeIds.Obsidian : ThemeIds.Default;
        }

        public static ThemeChoice Find(string id)
        {
            string canonical = NormalizeId(id, false);
            for (int i = 0; i < _choices.Length; i++) if (_choices[i].Id == canonical) return _choices[i];
            return _choices[0];
        }

        public static bool IsDarkId(string id) { return Find(id).IsDark; }
        public static string NextId(string id)
        {
            string canonical = NormalizeId(id, false);
            for (int i = 0; i < _choices.Length; i++)
                if (_choices[i].Id == canonical) return _choices[(i + 1) % _choices.Length].Id;
            return ThemeIds.Default;
        }

        private static float _dpi = 1f;
        private static int _dpiValue = 96;
        private sealed class Palette
        {
            public Color Background, Surface, SurfaceAlt, SurfaceHover, SurfacePressed, Layer;
            public Color Sidebar, SidebarTop, SidebarBottom, Field, Well;
            public Color Stroke, StrokeStrong, TextPrimary, TextSecondary, TextTertiary, TextDisabled;
            public Color Accent, AccentHover, AccentPressed, AccentSoft, AccentBorder, OnAccent;
            public Color Success, Warning, Danger, DangerSoft, SuccessSoft, WarningSoft;
            public Color ScrollThumb, ScrollThumbHover, Shadow, NavHover, NavActive, NavActiveBorder;
            public Color NavActiveText, NavActiveIcon, NavIndicator, Row, RowHover, RowSelected, RowSelectedBorder;
            public Color ToggleKnob, KeyBoundFace, KeyBoundEdge, KeyBoundText, KeyBoundAction, TitleBarText;
        }
        private sealed class LabelToken
        {
            public Func<Color> Get;
            public Color Applied;
        }
        private static readonly ConditionalWeakTable<Label, LabelToken> _labelTokens =
            new ConditionalWeakTable<Label, LabelToken>();
        private static readonly List<WeakReference> _labelRefs = new List<WeakReference>();

        /// <summary>Current scale in dots per inch (96 = 100%).</summary>
        public static int Dpi { get { return _dpiValue; } }

        // ---- palette -------------------------------------------------------
        // Tidal interface palette, V1. Existing role names stay stable so every
        // page, popup and dialog follows a theme switch; the added roles below
        // give navigation, rows, fields and keycaps their own calibrated tones
        // instead of making one gray serve several different depths.
        public static Color Background;     // main canvas (the sidebar has its own rail gradient)
        public static Color Surface;        // raised white/obsidian cards
        public static Color SurfaceAlt;     // raised secondary surfaces, neutral chips and dark key faces
        public static Color SurfaceHover;
        public static Color SurfacePressed;
        public static Color Layer;          // recessed controls, toggles and inset pills
        public static Color Sidebar;
        public static Color SidebarTop;
        public static Color SidebarBottom;
        public static Color Field;          // editable text wells (white on light, ink on dark)
        public static Color Well;           // the recessed mouse body / soft inset panels
        public static Color Stroke;
        public static Color StrokeStrong;
        public static Color TextPrimary;
        public static Color TextSecondary;
        public static Color TextTertiary;
        public static Color TextDisabled;
        public static Color Accent;
        public static Color AccentHover;
        public static Color AccentPressed;
        public static Color AccentSoft;
        public static Color AccentBorder;
        public static Color OnAccent;
        public static Color Success;
        public static Color Warning;
        public static Color Danger;
        public static Color DangerSoft;
        public static Color SuccessSoft;
        public static Color WarningSoft;
        public static Color ScrollThumb;
        public static Color ScrollThumbHover;
        public static Color Shadow;
        public static Color NavHover;
        public static Color NavActive;
        public static Color NavActiveBorder;
        public static Color NavActiveText;
        public static Color NavActiveIcon;
        public static Color NavIndicator;
        public static Color Row;
        public static Color RowHover;
        public static Color RowSelected;
        public static Color RowSelectedBorder;
        public static Color ToggleKnob;
        public static Color KeyBoundFace;
        public static Color KeyBoundEdge;
        public static Color KeyBoundText;
        public static Color KeyBoundAction;
        public static Color TitleBarText;

        // ---- type ----------------------------------------------------------
        // Studio type scale: a printed, unhurried hierarchy rather than a dense
        // utility font stack. Point sizes scale with GDI DPI automatically.
        public static readonly Font Display = new Font("Microsoft YaHei UI", 23f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Title = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Subtitle = new Font("Microsoft YaHei UI", 11.25f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Body = new Font("Microsoft YaHei UI", 10f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font BodyStrong = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Caption = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        public static readonly Font CaptionStrong = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font KeyCap = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        public static readonly Font Mono = new Font("Consolas", 10f, FontStyle.Regular, GraphicsUnit.Point);

        // ---- metrics (logical px; multiply with S) -------------------------
        // Tidal Studio radii: softer cards, concentric controls, pill navigation,
        // and a roomier 36 px action height, matched to the approved boards.
        public const int RadiusCard = 18;
        public const int RadiusControl = 10;
        public const int RadiusChip = 7;
        public const int RadiusNav = 12;
        public const int RadiusRow = 11;
        public const int PagePadding = 40;
        public const int RowHeight = 58;
        public const int CtrlHeight = 36;

        static Theme()
        {
            // Paint with the product default before settings load; MainForm applies
            // the saved named ThemeId once configuration is available.
            ApplyTheme(ThemeIds.Default);
        }

        /// <summary>Called once per process with the monitor DPI.</summary>
        public static void SetDpi(int dpi)
        {
            if (dpi <= 0) dpi = 96;
            _dpiValue = dpi;
            _dpi = dpi / 96f;
        }

        public static int S(int logical)
        {
            return (int)Math.Round(logical * _dpi);
        }

        public static float SF(float logical)
        {
            return logical * _dpi;
        }

        /// <summary>Legacy two-theme entry point (also used by the visual tests).
        /// New code names one of the six themes explicitly.</summary>
        public static void Apply(bool dark)
        {
            ApplyTheme(dark ? ThemeIds.Obsidian : ThemeIds.Porcelain);
        }

        private static Palette BuildLight(Color accent)
        {
            // 晨雾瓷 / Morning Porcelain. Mist-tinted rail and canvas recede,
            // pure-white cards rise, ink-teal text carries the reading hierarchy
            // and deep pine is reserved for primary actions and live selection.
            Palette p = new Palette();
            p.Background = Color.FromArgb(234, 242, 244);
            p.Surface = Color.FromArgb(255, 255, 255);
            p.SurfaceAlt = Color.FromArgb(227, 239, 242);
            p.SurfaceHover = Color.FromArgb(242, 249, 248);
            p.SurfacePressed = Color.FromArgb(221, 236, 239);
            p.Layer = Color.FromArgb(227, 239, 242);
            p.Sidebar = Color.FromArgb(219, 234, 238);
            p.SidebarTop = Color.FromArgb(215, 231, 236);
            p.SidebarBottom = Color.FromArgb(223, 236, 239);
            p.Field = Color.FromArgb(255, 255, 255);
            p.Well = Color.FromArgb(234, 243, 245);
            p.Stroke = Color.FromArgb(196, 214, 220);
            p.StrokeStrong = Color.FromArgb(141, 171, 183);
            p.TextPrimary = Color.FromArgb(18, 39, 48);
            p.TextSecondary = Color.FromArgb(72, 99, 110);
            p.TextTertiary = Color.FromArgb(113, 139, 150);
            p.TextDisabled = Color.FromArgb(126, 151, 162);
            p.Accent = Color.FromArgb(8, 127, 117);
            p.AccentHover = Color.FromArgb(6, 106, 98);
            p.AccentPressed = Color.FromArgb(5, 86, 79);
            p.AccentSoft = Color.FromArgb(216, 241, 237);
            p.AccentBorder = Color.FromArgb(106, 191, 180);
            p.OnAccent = Color.White;
            p.Success = Color.FromArgb(10, 124, 89);
            p.Warning = Color.FromArgb(152, 91, 8);
            p.Danger = Color.FromArgb(185, 56, 72);
            p.DangerSoft = Color.FromArgb(252, 235, 237);
            p.SuccessSoft = Color.FromArgb(225, 244, 234);
            p.WarningSoft = Color.FromArgb(255, 243, 217);
            p.ScrollThumb = Color.FromArgb(135, 165, 176);
            p.ScrollThumbHover = Color.FromArgb(107, 138, 150);
            p.Shadow = Color.FromArgb(38, 9, 32, 40);
            p.NavHover = Color.FromArgb(207, 225, 230);
            p.NavActive = p.Accent;
            p.NavActiveBorder = p.AccentHover;
            p.NavActiveText = Color.White;
            p.NavActiveIcon = Color.FromArgb(217, 250, 243);
            p.NavIndicator = Color.FromArgb(138, 232, 216);
            p.Row = Color.FromArgb(247, 250, 251);
            p.RowHover = Color.FromArgb(237, 247, 246);
            p.RowSelected = Color.FromArgb(223, 242, 238);
            p.RowSelectedBorder = Color.FromArgb(117, 197, 186);
            p.ToggleKnob = Color.White;
            p.KeyBoundEdge = Color.FromArgb(85, 183, 171);
            p.KeyBoundText = Color.FromArgb(11, 94, 91);
            p.KeyBoundAction = Color.FromArgb(10, 129, 119);
            p.TitleBarText = Color.FromArgb(20, 42, 51);
            return p;
        }

        private static Palette BuildDark(Color accent)
        {
            // 深海曜石 / Tidal Obsidian. Blue-black depths climb from the rail
            // through the canvas and cards to a lifted keycap. Cool porcelain
            // text does the reading work; sea-glass is the single live light.
            Palette p = new Palette();
            p.Background = Color.FromArgb(12, 24, 33);
            p.Surface = Color.FromArgb(19, 37, 50);
            p.SurfaceAlt = Color.FromArgb(29, 54, 70);
            p.SurfaceHover = Color.FromArgb(33, 62, 80);
            p.SurfacePressed = Color.FromArgb(41, 75, 94);
            p.Layer = Color.FromArgb(11, 24, 34);
            p.Sidebar = Color.FromArgb(8, 20, 28);
            p.SidebarTop = Color.FromArgb(7, 18, 25);
            p.SidebarBottom = Color.FromArgb(10, 23, 32);
            p.Field = Color.FromArgb(11, 24, 34);
            p.Well = Color.FromArgb(11, 24, 34);
            p.Stroke = Color.FromArgb(41, 67, 83);
            p.StrokeStrong = Color.FromArgb(60, 94, 112);
            p.TextPrimary = Color.FromArgb(242, 248, 247);
            p.TextSecondary = Color.FromArgb(168, 193, 202);
            p.TextTertiary = Color.FromArgb(122, 152, 165);
            p.TextDisabled = Color.FromArgb(100, 130, 145);
            p.Accent = Color.FromArgb(78, 217, 196);
            p.AccentHover = Color.FromArgb(117, 231, 214);
            p.AccentPressed = Color.FromArgb(47, 188, 169);
            p.AccentSoft = Color.FromArgb(22, 61, 64);
            p.AccentBorder = Color.FromArgb(44, 114, 109);
            p.OnAccent = Color.FromArgb(5, 43, 41);
            p.Success = Color.FromArgb(98, 214, 162);
            p.Warning = Color.FromArgb(242, 198, 108);
            p.Danger = Color.FromArgb(255, 143, 159);
            p.DangerSoft = Color.FromArgb(58, 32, 40);
            p.SuccessSoft = Color.FromArgb(22, 51, 44);
            p.WarningSoft = Color.FromArgb(58, 51, 32);
            p.ScrollThumb = Color.FromArgb(71, 101, 117);
            p.ScrollThumbHover = Color.FromArgb(103, 138, 153);
            p.Shadow = Color.FromArgb(120, 0, 0, 0);
            p.NavHover = Color.FromArgb(19, 39, 51);
            p.NavActive = Color.FromArgb(23, 61, 64);
            p.NavActiveBorder = Color.FromArgb(44, 104, 101);
            p.NavActiveText = Color.FromArgb(233, 252, 247);
            p.NavActiveIcon = p.Accent;
            p.NavIndicator = p.Accent;
            p.Row = Color.FromArgb(21, 43, 56);
            p.RowHover = Color.FromArgb(27, 52, 67);
            p.RowSelected = Color.FromArgb(23, 59, 62);
            p.RowSelectedBorder = Color.FromArgb(46, 117, 109);
            p.ToggleKnob = Color.FromArgb(243, 251, 249);
            p.KeyBoundEdge = Color.FromArgb(73, 189, 178);
            p.KeyBoundText = Color.FromArgb(209, 245, 239);
            p.KeyBoundAction = Color.FromArgb(114, 227, 210);
            p.TitleBarText = Color.FromArgb(217, 233, 236);
            return p;
        }

        private static void ApplyPalette(Palette p)
        {
            Background = p.Background; Surface = p.Surface; SurfaceAlt = p.SurfaceAlt;
            SurfaceHover = p.SurfaceHover; SurfacePressed = p.SurfacePressed; Layer = p.Layer;
            Sidebar = p.Sidebar; SidebarTop = p.SidebarTop; SidebarBottom = p.SidebarBottom;
            Field = p.Field; Well = p.Well;
            Stroke = p.Stroke; StrokeStrong = p.StrokeStrong; TextPrimary = p.TextPrimary;
            TextSecondary = p.TextSecondary; TextTertiary = p.TextTertiary; TextDisabled = p.TextDisabled;
            Accent = p.Accent; AccentHover = p.AccentHover; AccentPressed = p.AccentPressed;
            AccentSoft = p.AccentSoft; AccentBorder = p.AccentBorder; OnAccent = p.OnAccent;
            Success = p.Success; Warning = p.Warning; Danger = p.Danger; DangerSoft = p.DangerSoft;
            SuccessSoft = p.SuccessSoft; WarningSoft = p.WarningSoft;
            ScrollThumb = p.ScrollThumb; ScrollThumbHover = p.ScrollThumbHover; Shadow = p.Shadow;
            NavHover = p.NavHover; NavActive = p.NavActive; NavActiveBorder = p.NavActiveBorder;
            NavActiveText = p.NavActiveText; NavActiveIcon = p.NavActiveIcon; NavIndicator = p.NavIndicator;
            Row = p.Row; RowHover = p.RowHover; RowSelected = p.RowSelected; RowSelectedBorder = p.RowSelectedBorder;
            ToggleKnob = p.ToggleKnob; KeyBoundFace = p.KeyBoundFace;
            KeyBoundEdge = p.KeyBoundEdge; KeyBoundText = p.KeyBoundText; KeyBoundAction = p.KeyBoundAction;
            TitleBarText = p.TitleBarText;
        }

        private static Func<Color> TokenGetter(Color c)
        {
            int v = c.ToArgb();
            if (Background.ToArgb() == v) return delegate { return Background; };
            if (Surface.ToArgb() == v) return delegate { return Surface; };
            if (SurfaceAlt.ToArgb() == v) return delegate { return SurfaceAlt; };
            if (SurfaceHover.ToArgb() == v) return delegate { return SurfaceHover; };
            if (SurfacePressed.ToArgb() == v) return delegate { return SurfacePressed; };
            if (Layer.ToArgb() == v) return delegate { return Layer; };
            if (Sidebar.ToArgb() == v) return delegate { return Sidebar; };
            if (SidebarTop.ToArgb() == v) return delegate { return SidebarTop; };
            if (SidebarBottom.ToArgb() == v) return delegate { return SidebarBottom; };
            if (Field.ToArgb() == v) return delegate { return Field; };
            if (Well.ToArgb() == v) return delegate { return Well; };
            if (Stroke.ToArgb() == v) return delegate { return Stroke; };
            if (StrokeStrong.ToArgb() == v) return delegate { return StrokeStrong; };
            if (TextPrimary.ToArgb() == v) return delegate { return TextPrimary; };
            if (TextSecondary.ToArgb() == v) return delegate { return TextSecondary; };
            if (TextTertiary.ToArgb() == v) return delegate { return TextTertiary; };
            if (TextDisabled.ToArgb() == v) return delegate { return TextDisabled; };
            if (Accent.ToArgb() == v) return delegate { return Accent; };
            if (AccentHover.ToArgb() == v) return delegate { return AccentHover; };
            if (AccentPressed.ToArgb() == v) return delegate { return AccentPressed; };
            if (AccentSoft.ToArgb() == v) return delegate { return AccentSoft; };
            if (AccentBorder.ToArgb() == v) return delegate { return AccentBorder; };
            if (OnAccent.ToArgb() == v) return delegate { return OnAccent; };
            if (Success.ToArgb() == v) return delegate { return Success; };
            if (Warning.ToArgb() == v) return delegate { return Warning; };
            if (Danger.ToArgb() == v) return delegate { return Danger; };
            if (DangerSoft.ToArgb() == v) return delegate { return DangerSoft; };
            if (SuccessSoft.ToArgb() == v) return delegate { return SuccessSoft; };
            if (WarningSoft.ToArgb() == v) return delegate { return WarningSoft; };
            if (ScrollThumb.ToArgb() == v) return delegate { return ScrollThumb; };
            if (ScrollThumbHover.ToArgb() == v) return delegate { return ScrollThumbHover; };
            if (Shadow.ToArgb() == v) return delegate { return Shadow; };
            if (NavHover.ToArgb() == v) return delegate { return NavHover; };
            if (NavActive.ToArgb() == v) return delegate { return NavActive; };
            if (NavActiveBorder.ToArgb() == v) return delegate { return NavActiveBorder; };
            if (NavActiveText.ToArgb() == v) return delegate { return NavActiveText; };
            if (NavActiveIcon.ToArgb() == v) return delegate { return NavActiveIcon; };
            if (NavIndicator.ToArgb() == v) return delegate { return NavIndicator; };
            if (Row.ToArgb() == v) return delegate { return Row; };
            if (RowHover.ToArgb() == v) return delegate { return RowHover; };
            if (RowSelected.ToArgb() == v) return delegate { return RowSelected; };
            if (RowSelectedBorder.ToArgb() == v) return delegate { return RowSelectedBorder; };
            if (ToggleKnob.ToArgb() == v) return delegate { return ToggleKnob; };
            if (KeyBoundFace.ToArgb() == v) return delegate { return KeyBoundFace; };
            if (KeyBoundEdge.ToArgb() == v) return delegate { return KeyBoundEdge; };
            if (KeyBoundText.ToArgb() == v) return delegate { return KeyBoundText; };
            if (KeyBoundAction.ToArgb() == v) return delegate { return KeyBoundAction; };
            if (TitleBarText.ToArgb() == v) return delegate { return TitleBarText; };
            return null;
        }

        /// <summary>Updates labels created by MakeLabel, unless their colour was overridden.</summary>
        public static void RefreshLabelColors()
        {
            for (int i = _labelRefs.Count - 1; i >= 0; i--)
            {
                Label label = _labelRefs[i].Target as Label;
                if (label == null)
                {
                    _labelRefs.RemoveAt(i);
                    continue;
                }
                LabelToken token;
                if (!_labelTokens.TryGetValue(label, out token) || token.Get == null) continue;
                Color old = token.Applied;
                if (label.ForeColor.ToArgb() != old.ToArgb()) continue;
                Color now = token.Get();
                if (now.ToArgb() != old.ToArgb())
                {
                    label.ForeColor = now;
                    token.Applied = now;
                }
            }
        }

        /// <summary>Reads the Windows accent colour so the app follows the system.</summary>
        public static Color ReadSystemAccent()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\DWM", false))
                {
                    if (key != null)
                    {
                        object raw = key.GetValue("ColorizationColor");
                        if (raw is int)
                        {
                            int argb = (int)raw;
                            Color c = Color.FromArgb(255,
                                (argb >> 16) & 0xFF, (argb >> 8) & 0xFF, argb & 0xFF);
                            if (Luminance(c) > 0.06f) return c;
                        }
                    }
                }
            }
            catch { }
            return Color.FromArgb(0, 103, 192); // Windows 11 default blue
        }

        public static float Luminance(Color c)
        {
            return (0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B) / 255f;
        }

        public static Color Blend(Color from, Color to, float amount)
        {
            if (amount < 0f) amount = 0f;
            if (amount > 1f) amount = 1f;
            return Color.FromArgb(
                (int)(from.R + (to.R - from.R) * amount),
                (int)(from.G + (to.G - from.G) * amount),
                (int)(from.B + (to.B - from.B) * amount));
        }

        public static Color Alpha(Color c, int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            return Color.FromArgb(alpha, c);
        }

        // ---- drawing helpers ----------------------------------------------
        /// <summary>
        /// Clips a full-bleed child (normally an <c>MListView</c> inside an inset
        /// <c>MCard</c>) to the same rounded outline as its card. The handler runs
        /// on every resize so DPI, window resizing and layout animations never
        /// expose square child corners over the rounded parent.
        /// </summary>
        public static void ClipToRounded(Control control, int logicalRadius)
        {
            if (control == null) return;
            EventHandler apply = delegate
            {
                if (control.IsDisposed || control.Width <= 1 || control.Height <= 1) return;
                using (GraphicsPath path = Rounded(new RectangleF(0.5f, 0.5f,
                    control.Width - 1f, control.Height - 1f), Theme.SF(Math.Max(1, logicalRadius))))
                {
                    Region old = control.Region;
                    control.Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            };
            control.Resize += apply;
            apply(control, EventArgs.Empty);
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float max = Math.Min(r.Width, r.Height) / 2f;
            float rad = Math.Max(1f, Math.Min(radius, Math.Max(1f, max)));
            float d = rad * 2f;
            if (d <= 0.5f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath p = Rounded(r, radius))
            using (SolidBrush b = new SolidBrush(color))
                g.FillPath(b, p);
        }

        public static void StrokeRound(Graphics g, RectangleF r, float radius, Color color, float width)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            RectangleF rr = new RectangleF(r.X + width / 2f, r.Y + width / 2f,
                Math.Max(0.5f, r.Width - width), Math.Max(0.5f, r.Height - width));
            using (GraphicsPath p = Rounded(rr, radius))
            using (Pen pen = new Pen(color, width))
            {
                pen.Alignment = PenAlignment.Center;
                g.DrawPath(pen, p);
            }
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        public static Font FontFor(bool strong, int sizeKey)
        {
            if (sizeKey == 0) return strong ? BodyStrong : Body;
            if (sizeKey == 1) return strong ? CaptionStrong : Caption;
            return strong ? Subtitle : Body;
        }

        /// <summary>
        /// Adds a dialog title plus optional subtitle and returns the Y where the
        /// first content block should start. Stacking by measured height keeps the
        /// subtitle clear of a large title.
        /// </summary>
        public static int DialogHeader(Form form, string title, string subtitle)
        {
            int x = Theme.S(22);
            int width = Math.Max(Theme.S(120), form.ClientSize.Width - Theme.S(44));

            Label titleLabel = MakeLine(title, Theme.Display, Theme.TextPrimary, x, Theme.S(14), width);
            form.Controls.Add(titleLabel);
            AlignOpticalLeft(titleLabel, x, width);

            int y = titleLabel.Bottom + Theme.S(1);
            if (!string.IsNullOrEmpty(subtitle))
            {
                // Dialog subtitles explain what the dialog does; wrap them instead of
                // cutting the explanation off behind an ellipsis. The returned Y is
                // the label's real bottom, so every caller's content flows below it.
                Label subtitleLabel = MakeBlock(subtitle, Theme.Caption, Theme.TextTertiary, x, y, width);
                form.Controls.Add(subtitleLabel);
                AlignOpticalLeft(subtitleLabel, x, width);
                y = subtitleLabel.Bottom;
            }
            return y + Theme.S(10);
        }

        public static Label MakeLabel(string text, Font font, Color color, int x, int y, int w, int h)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = font;
            label.ForeColor = color;
            label.BackColor = Color.Transparent;
            label.Location = new Point(x, y);
            // Never hand back a box shorter than one rendered line: that is what
            // silently clipped the bottom of Chinese text before.
            label.Size = new Size(w, Math.Max(h, LineHeight(font)));
            label.AutoSize = false;
            label.UseMnemonic = false;
            Func<Color> getter = TokenGetter(color);
            if (getter != null)
            {
                LabelToken token = new LabelToken();
                token.Get = getter;
                token.Applied = color;
                _labelTokens.Add(label, token);
                _labelRefs.Add(new WeakReference(label));
            }
            return label;
        }

        /// <summary>Single-line text with ellipsis, vertically centred.</summary>
        public static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color,
            TextFormatFlags extra)
        {
            if (string.IsNullOrEmpty(text) || bounds.Width <= 0) return;
            TextRenderer.DrawText(g, text, font, bounds, color,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | extra);
        }

        /// <summary>Measures a single line the same way DrawText renders it.</summary>
        public static Size Measure(string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return Size.Empty;
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        /// <summary>
        /// Height of one rendered line including the internal leading GDI adds.
        /// Undersized labels clip the bottom of CJK glyphs, so measure generously.
        /// </summary>
        public static int LineHeight(Font font)
        {
            Size size = TextRenderer.MeasureText("国Ag", font);
            return Math.Max(font.Height + 6, size.Height);
        }

        /// <summary>
        /// Height needed to show every line of <paramref name="text"/> within
        /// <paramref name="width"/> without clipping. Explicit line breaks are
        /// honoured and long lines wrap instead of being cut off.
        /// </summary>
        public static int BlockHeight(string text, Font font, int width)
        {
            if (string.IsNullOrEmpty(text)) return LineHeight(font);
            Size size = TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            return Math.Max(LineHeight(font), size.Height + 4);
        }

        /// <summary>
        /// Label sized to fit its text vertically. Width stays authoritative, so a
        /// long paragraph wraps to as many lines as it needs.
        /// </summary>
        public static Label MakeBlock(string text, Font font, Color color, int x, int y, int width)
        {
            Label label = MakeLabel(text, font, color, x, y, width, BlockHeight(text, font, width));
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        /// <summary>
        /// Resizes a wrapped label's height after its width or text changed. Labels
        /// created by <see cref="MakeBlock"/> keep AutoSize off, so without this call
        /// they would keep the height of their first layout pass and clip new lines.
        /// </summary>
        public static void FitBlock(Label label, int width)
        {
            if (label == null) return;
            label.Width = Math.Max(1, width);
            label.Height = BlockHeight(label.Text ?? "", label.Font, label.Width);
        }

        /// <summary>Single-line label that never clips its descenders.</summary>
        public static Label MakeLine(string text, Font font, Color color, int x, int y, int width)
        {
            Label label = MakeLabel(text, font, color, x, y, width, LineHeight(font) + 2);
            label.AutoEllipsis = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static readonly Dictionary<string, int> _inkLeftCache = new Dictionary<string, int>();
        private static readonly object _inkLeftSync = new object();

        /// <summary>
        /// Left inset of the first painted pixel when GDI renders <paramref name="text"/>
        /// in a single-line Label. Every font (and sometimes every leading glyph) carries
        /// its own left side bearing, so labels that share a Left value but use different
        /// font sizes do not share a visual left edge.
        /// </summary>
        public static int InkLeftOffset(Font font, string text)
        {
            if (font == null || string.IsNullOrEmpty(text)) return 0;
            int dpi = _dpiValue > 0 ? _dpiValue : 96;
            string key = font.FontFamily.Name + "\u0001" + ((int)font.Style) + "\u0001"
                + ((int)Math.Round(font.SizeInPoints * 100f)) + "\u0001" + dpi + "\u0001" + text;
            lock (_inkLeftSync)
            {
                int cached;
                if (_inkLeftCache.TryGetValue(key, out cached)) return cached;
            }
            int value = MeasureInkLeft(font, text, dpi);
            lock (_inkLeftSync) { _inkLeftCache[key] = value; }
            return value;
        }

        private static int MeasureInkLeft(Font font, string text, int dpi)
        {
            Font probe = null;
            try
            {
                Font drawFont = font;
                float scale = dpi / 96f;
                if (Math.Abs(scale - 1f) > 0.001f)
                {
                    probe = new Font(font.FontFamily, font.SizeInPoints * scale, font.Style, GraphicsUnit.Point);
                    drawFont = probe;
                }
                // Labels use GDI text (UseCompatibleTextRendering=false). These are the
                // same single-line flags WinForms passes to TextRenderer for them. The
                // probe font above already carries the monitor's DPI scale.
                TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.NoPrefix;
                Size measured = TextRenderer.MeasureText(text, drawFont, new Size(2048, 0), flags);
                int width = Math.Max(48, Math.Min(2048, measured.Width + 16));
                int height = Math.Max(24, measured.Height + 8);
                using (Bitmap bitmap = new Bitmap(width, height))
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    TextRenderer.DrawText(g, text, drawFont, new Rectangle(0, 0, width, height),
                        Color.Black, Color.White, flags);
                    for (int x = 0; x < width; x++)
                    {
                        for (int y = 0; y < height; y++)
                        {
                            Color c = bitmap.GetPixel(x, y);
                            if (c.R + c.G + c.B < 740) return x;
                        }
                    }
                }
                return 0;
            }
            finally
            {
                if (probe != null) probe.Dispose();
            }
        }

        /// <summary>Places a left-aligned header label so its painted ink starts at x.</summary>
        public static void SetOpticalBounds(Label label, int x, int y, int width, int height)
        {
            if (label == null) return;
            int inset = InkLeftOffset(label.Font, label.Text);
            label.SetBounds(x - inset, y, Math.Max(1, width + inset), Math.Max(1, height));
        }

        /// <summary>Keeps the label's Y and height, moving its ink edge onto x.</summary>
        public static void AlignOpticalLeft(Label label, int x, int width)
        {
            if (label == null) return;
            SetOpticalBounds(label, x, label.Top, width, label.Height);
        }
    }

    /// <summary>
    /// Caches one rounded surface rendered at 4x and downsampled to physical pixels.
    /// Fill and stroke are composited on the same supersampled canvas, so curved
    /// corners no longer accumulate separate antialiasing passes over the parent
    /// background. Callers blit the bitmap 1:1 with no interpolation.
    /// </summary>
    internal sealed class RoundedSurfaceCache : IDisposable
    {
        private Bitmap _bitmap;
        private int _width;
        private int _height;
        private float _radius;
        private float _borderWidth;
        private Color _fill;
        private Color _border;

        public void Draw(Graphics g, Rectangle target, float radius, Color fill, Color border, float borderWidth)
        {
            if (g == null || target.Width <= 0 || target.Height <= 0) return;
            Bitmap bitmap = Ensure(target.Width, target.Height, radius, fill, border, borderWidth);
            if (bitmap == null)
            {
                // Keep the old path as a last-resort fallback; normal painting never
                // reaches it because Ensure only fails when GDI+ itself is unusable.
                if (fill.A > 0) Theme.FillRound(g, target, radius, fill);
                if (border.A > 0 && borderWidth > 0f) Theme.StrokeRound(g, target, radius, border, borderWidth);
                return;
            }
            GraphicsState state = g.Save();
            try
            {
                g.CompositingMode = CompositingMode.SourceOver;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.None;
                g.SmoothingMode = SmoothingMode.None;
                g.DrawImage(bitmap, new Rectangle(target.X, target.Y, bitmap.Width, bitmap.Height),
                    0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
            }
            finally { g.Restore(state); }
        }

        private Bitmap Ensure(int width, int height, float radius, Color fill, Color border, float borderWidth)
        {
            if (_bitmap != null && _width == width && _height == height
                && Math.Abs(_radius - radius) < 0.01f
                && Math.Abs(_borderWidth - borderWidth) < 0.01f
                && _fill.ToArgb() == fill.ToArgb() && _border.ToArgb() == border.ToArgb())
                return _bitmap;

            DisposeBitmap();
            const int Scale = 4;
            int hiW = width * Scale;
            int hiH = height * Scale;
            float hiRadius = Math.Max(0f, Math.Min(Math.Min(hiW, hiH) / 2f, radius * Scale));
            float borderHi = Math.Max(0f, Math.Min(borderWidth * Scale, Math.Min(hiW, hiH) / 2f));
            try
            {
                using (Bitmap high = new Bitmap(hiW, hiH, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics hg = Graphics.FromImage(high))
                    using (GraphicsPath outer = Theme.Rounded(new RectangleF(0f, 0f, hiW, hiH), hiRadius))
                    using (SolidBrush brush = new SolidBrush(fill))
                    {
                        hg.Clear(Color.Transparent);
                        hg.SmoothingMode = SmoothingMode.AntiAlias;
                        hg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        hg.CompositingQuality = CompositingQuality.HighQuality;
                        hg.FillPath(brush, outer);
                        if (borderHi > 0.01f && border.A > 0)
                        {
                            hg.CompositingMode = CompositingMode.SourceOver;
                            float inset = borderHi / 2f;
                            RectangleF ringRect = new RectangleF(inset, inset, hiW - borderHi, hiH - borderHi);
                            float ringRadius = Math.Max(1f, hiRadius - inset);
                            hg.SetClip(outer, CombineMode.Intersect);
                            using (GraphicsPath ring = Theme.Rounded(ringRect, ringRadius))
                            using (Pen pen = new Pen(border, borderHi))
                            {
                                pen.Alignment = PenAlignment.Center;
                                pen.LineJoin = LineJoin.Round;
                                hg.DrawPath(pen, ring);
                            }
                        }
                    }
                    Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                    using (Graphics rg = Graphics.FromImage(result))
                    {
                        rg.Clear(Color.Transparent);
                        rg.CompositingMode = CompositingMode.SourceCopy;
                        rg.CompositingQuality = CompositingQuality.HighQuality;
                        rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        rg.SmoothingMode = SmoothingMode.HighQuality;
                        rg.DrawImage(high, new Rectangle(0, 0, width, height), 0, 0, hiW, hiH, GraphicsUnit.Pixel);
                    }
                    _bitmap = result;
                    _width = width;
                    _height = height;
                    _radius = radius;
                    _borderWidth = borderWidth;
                    _fill = fill;
                    _border = border;
                    return _bitmap;
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("圆角表面缓存渲染失败：" + ex.Message);
                return null;
            }
        }

        private void DisposeBitmap()
        {
            if (_bitmap != null) { try { _bitmap.Dispose(); } catch { } _bitmap = null; }
            _width = 0; _height = 0; _radius = 0f; _borderWidth = 0f;
            _fill = Color.Empty; _border = Color.Empty;
        }

        public void Dispose() { DisposeBitmap(); }
    }
}
