using System;
using System.Drawing;

namespace CapsLockLite
{
    // Six complete, theme-owned palettes. The first two keep the already
    // approved Tidal V1 values in Theme.cs; the four studio themes below
    // translate the approved reference boards into concrete UI roles.
    internal static partial class Theme
    {
        private static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        /// <summary>Applies one named theme. Unknown ids fall back to the default Oat theme.</summary>
        public static void ApplyTheme(string id)
        {
            ThemeChoice choice = Find(id);
            Palette p;
            switch (choice.Id)
            {
                case ThemeIds.Obsidian: p = BuildDark(Color.FromArgb(78, 217, 196)); break;
                case ThemeIds.Porcelain: p = BuildLight(Color.FromArgb(8, 127, 117)); break;
                case ThemeIds.Graphite: p = BuildGraphite(); break;
                case ThemeIds.Oat: p = BuildOat(); break;
                case ThemeIds.Terracotta: p = BuildTerracotta(); break;
                case ThemeIds.Mulberry: p = BuildMulberry(); break;
                default: choice = Find(ThemeIds.Default); p = BuildOat(); break;
            }
            CurrentId = choice.Id;
            Current = choice;
            IsDark = choice.IsDark;
            ApplyPalette(p);
            RefreshLabelColors();
        }

        // ── 03 石墨 Graphite ─ 雾蓝 / 中性炭灰 ─────────────────────────────
        private static Palette BuildGraphite()
        {
            Palette p = new Palette();
            p.Background = C(0x1B1E21); p.Surface = C(0x24282C); p.SurfaceAlt = C(0x30363B);
            p.SurfaceHover = C(0x373E45); p.SurfacePressed = C(0x404850); p.Layer = C(0x1D2124);
            p.Sidebar = C(0x141719); p.SidebarTop = C(0x141719); p.SidebarBottom = C(0x1B1E21);
            p.Field = C(0x1D2124); p.Well = C(0x1B1F23);
            p.Stroke = C(0x373F46); p.StrokeStrong = C(0x4C5862);
            p.TextPrimary = C(0xECEFF1); p.TextSecondary = C(0xB2BAC1); p.TextTertiary = C(0x838D96); p.TextDisabled = C(0x65717B);
            p.Accent = C(0x86B0D2); p.AccentHover = C(0xA1C5E0); p.AccentPressed = C(0x719AB9);
            p.AccentSoft = C(0x253845); p.AccentBorder = C(0x476477); p.OnAccent = C(0x10232E);
            p.Success = C(0x7BC49A); p.Warning = C(0xD9B678); p.Danger = C(0xE58D94); p.DangerSoft = C(0x3A292C);
            p.SuccessSoft = C(0x21382F); p.WarningSoft = C(0x3B3325);
            p.ScrollThumb = C(0x465158); p.ScrollThumbHover = C(0x596A74); p.Shadow = Color.FromArgb(150, 0, 0, 0);
            p.NavHover = C(0x20292F); p.NavActive = C(0x293A47); p.NavActiveBorder = C(0x415D71);
            p.NavActiveText = C(0xEDF5FA); p.NavActiveIcon = C(0xA8C8DF); p.NavIndicator = C(0x86B0D2);
            p.Row = C(0x2B3238); p.RowHover = C(0x2D353C); p.RowSelected = C(0x263B4B); p.RowSelectedBorder = C(0x4B6E86);
            p.ToggleKnob = C(0xF3FBF9); p.KeyBoundFace = C(0x344F61);
            p.KeyBoundEdge = C(0x6B9BBC); p.KeyBoundText = C(0xD9EAF5); p.KeyBoundAction = C(0xA4CCE8);
            p.TitleBarText = C(0xE8EDF1);
            return p;
        }

        // ── 04 燕麦 Oat ─ 橄榄 / 温润纸白 ─────────────────────────────────
        private static Palette BuildOat()
        {
            Palette p = new Palette();
            p.Background = C(0xF0EADE); p.Surface = C(0xFFFDF8); p.SurfaceAlt = C(0xEBE2D2);
            p.SurfaceHover = C(0xF7F0E4); p.SurfacePressed = C(0xE3D8C5); p.Layer = C(0xE9DFCF);
            p.Sidebar = C(0xE6DCCB); p.SidebarTop = C(0xE6DCCB); p.SidebarBottom = C(0xEEE5D6);
            p.Field = C(0xFFFDF8); p.Well = C(0xF1E9DB);
            p.Stroke = C(0xD9CCB8); p.StrokeStrong = C(0xB6A68E);
            p.TextPrimary = C(0x2F2A23); p.TextSecondary = C(0x685D50); p.TextTertiary = C(0x938575); p.TextDisabled = C(0xB3A695);
            p.Accent = C(0x64724C); p.AccentHover = C(0x535F3E); p.AccentPressed = C(0x424C31);
            p.AccentSoft = C(0xE7EBD8); p.AccentBorder = C(0xA0AE87); p.OnAccent = C(0xFFFFFF);
            p.Success = C(0x4F795D); p.Warning = C(0x9C6A25); p.Danger = C(0xAE4B4D); p.DangerSoft = C(0xF8E4DE);
            p.SuccessSoft = C(0xE5EFE2); p.WarningSoft = C(0xF7ECD4);
            p.ScrollThumb = C(0xC0B29C); p.ScrollThumbHover = C(0x9D8E78); p.Shadow = Color.FromArgb(38, 70, 57, 40);
            p.NavHover = C(0xD9CDBB); p.NavActive = C(0x64724C); p.NavActiveBorder = C(0x515D3D);
            p.NavActiveText = C(0xFFFFFF); p.NavActiveIcon = C(0xF0F5E5); p.NavIndicator = C(0xBED29F);
            p.Row = C(0xF3ECDF); p.RowHover = C(0xF7F0E4); p.RowSelected = C(0xE4EBD6); p.RowSelectedBorder = C(0x9AAE82);
            p.ToggleKnob = C(0xFFFFFF); p.KeyBoundFace = C(0xD9E3C9);
            p.KeyBoundEdge = C(0x8FA276); p.KeyBoundText = C(0x3D4C2E); p.KeyBoundAction = C(0x566B3F);
            p.TitleBarText = C(0x2F2A23);
            return p;
        }

        // ── 05 赤陶 Terracotta ─ 陶红 / 亚麻暖白 ───────────────────────────
        private static Palette BuildTerracotta()
        {
            Palette p = new Palette();
            p.Background = C(0xF1E4D9); p.Surface = C(0xFFFCF7); p.SurfaceAlt = C(0xF0E2D5);
            p.SurfaceHover = C(0xF9EEE4); p.SurfacePressed = C(0xE6D2C2); p.Layer = C(0xF1E2D5);
            p.Sidebar = C(0xE8D3C3); p.SidebarTop = C(0xE8D3C3); p.SidebarBottom = C(0xF0DED0);
            p.Field = C(0xFFFCF7); p.Well = C(0xF6E8DB);
            p.Stroke = C(0xD9C1AF); p.StrokeStrong = C(0xB9947D);
            p.TextPrimary = C(0x33251E); p.TextSecondary = C(0x6E5144); p.TextTertiary = C(0x9B7A68); p.TextDisabled = C(0xBEA392);
            p.Accent = C(0xB4563C); p.AccentHover = C(0x9B4630); p.AccentPressed = C(0x823925);
            p.AccentSoft = C(0xF8E0D4); p.AccentBorder = C(0xD99A81); p.OnAccent = C(0xFFFFFF);
            p.Success = C(0x527B59); p.Warning = C(0xA26718); p.Danger = C(0xAE3F4A); p.DangerSoft = C(0xFAE3DF);
            p.SuccessSoft = C(0xE5EFE4); p.WarningSoft = C(0xFAEDD3);
            p.ScrollThumb = C(0xC8AD98); p.ScrollThumbHover = C(0xA3826D); p.Shadow = Color.FromArgb(38, 76, 51, 36);
            p.NavHover = C(0xE4CEBD); p.NavActive = C(0xB4563C); p.NavActiveBorder = C(0x9B4630);
            p.NavActiveText = C(0xFFFFFF); p.NavActiveIcon = C(0xFFF1E8); p.NavIndicator = C(0xF6C8AF);
            p.Row = C(0xF6EADF); p.RowHover = C(0xF9EEE4); p.RowSelected = C(0xF7E2D6); p.RowSelectedBorder = C(0xD89377);
            p.ToggleKnob = C(0xFFFFFF); p.KeyBoundFace = C(0xF2CFBF);
            p.KeyBoundEdge = C(0xCE8066); p.KeyBoundText = C(0x5D2E1F); p.KeyBoundAction = C(0x91412C);
            p.TitleBarText = C(0x30231C);
            return p;
        }

        // ── 06 莓紫 Mulberry ─ 烟莓粉 / 暮色炭紫 ───────────────────────────
        private static Palette BuildMulberry()
        {
            Palette p = new Palette();
            p.Background = C(0x1F1825); p.Surface = C(0x2B2233); p.SurfaceAlt = C(0x3A2D44);
            p.SurfaceHover = C(0x453651); p.SurfacePressed = C(0x51405F); p.Layer = C(0x1E1724);
            p.Sidebar = C(0x18121D); p.SidebarTop = C(0x18121D); p.SidebarBottom = C(0x201726);
            p.Field = C(0x1E1724); p.Well = C(0x1D1624);
            p.Stroke = C(0x483852); p.StrokeStrong = C(0x614E6E);
            p.TextPrimary = C(0xF8F0F5); p.TextSecondary = C(0xCCBACC); p.TextTertiary = C(0xA18DA3); p.TextDisabled = C(0x7B6A7F);
            p.Accent = C(0xD79BB0); p.AccentHover = C(0xE8B1C3); p.AccentPressed = C(0xBF8197);
            p.AccentSoft = C(0x412D3E); p.AccentBorder = C(0x785471); p.OnAccent = C(0x2A1320);
            p.Success = C(0x86C7A2); p.Warning = C(0xE3C183); p.Danger = C(0xF38A88); p.DangerSoft = C(0x412730);
            p.SuccessSoft = C(0x243B37); p.WarningSoft = C(0x3D3327);
            p.ScrollThumb = C(0x584766); p.ScrollThumbHover = C(0x725D80); p.Shadow = Color.FromArgb(155, 8, 5, 12);
            p.NavHover = C(0x2C2034); p.NavActive = C(0x402B42); p.NavActiveBorder = C(0x714E69);
            p.NavActiveText = C(0xFCF2F8); p.NavActiveIcon = C(0xE8BBCB); p.NavIndicator = C(0xD79BB0);
            p.Row = C(0x352B3D); p.RowHover = C(0x372B40); p.RowSelected = C(0x3D2C45); p.RowSelectedBorder = C(0x815D7D);
            p.ToggleKnob = C(0xF3FBF9); p.KeyBoundFace = C(0x624058);
            p.KeyBoundEdge = C(0xD399B0); p.KeyBoundText = C(0xFBE3EE); p.KeyBoundAction = C(0xF4B6CB);
            p.TitleBarText = C(0xF3E8F0);
            return p;
        }
    }
}
