using System;
using System.Collections.Generic;
using System.Drawing;

namespace CapsLockLite
{
    // ── Host-rendered settings for plugins ────────────────────────────────
    // New plugins describe *what* to configure. CapsLockLite owns the cards,
    // typography, spacing, input controls and palette, so a plugin page follows
    // all six themes and DPI scales without shipping any WinForms drawing code.

    public enum PluginSettingKind
    {
        Toggle,
        Text,
        MultilineText,
        Number,
        Choice,
        /// <summary>Bounded integer edited with a host-drawn themed slider.</summary>
        Slider,
        /// <summary>ARGB-free hex colour (#RRGGBB), with preset swatches and a host colour picker.</summary>
        Color
    }

    /// <summary>Optional presentation hint for Choice fields. Automatic keeps the original dropdown.</summary>
    public enum PluginSettingEditor
    {
        Automatic = 0,
        Dropdown = 1,
        Segmented = 2
    }

    public enum PluginSettingActionStyle
    {
        Secondary = 0,
        Primary = 1,
        Danger = 2
    }

    /// <summary>A host-drawn command at the foot of a settings page (show/hide, restore defaults).</summary>
    public sealed class PluginSettingAction
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public PluginSettingActionStyle Style { get; set; }
        public bool RequiresConfirmation { get; set; }
        public string ConfirmationText { get; set; }
    }

    public sealed class PluginSettingOption
    {
        public string Value { get; set; }
        public string Label { get; set; }
    }

    public sealed class PluginSettingField
    {
        /// <summary>Stable storage key, unique within the schema (e.g. "enabled").</summary>
        public string Key { get; set; }
        /// <summary>Short setting name, e.g. "启用屏幕准心".</summary>
        public string Label { get; set; }
        /// <summary>One sentence explaining the effect. Do not include styling or color markup.</summary>
        public string Description { get; set; }
        public PluginSettingKind Kind { get; set; }
        /// <summary>For Choice: render the options as the host segmented control instead of a dropdown.</summary>
        public PluginSettingEditor Editor { get; set; }
        /// <summary>Initial value before edits. Toggle "1"/"0"; Slider an integer; Color #RRGGBB.</summary>
        public string DefaultValue { get; set; }
        /// <summary>Optional hint shown inside Text / MultilineText inputs.</summary>
        public string Placeholder { get; set; }
        /// <summary>Optional trailing unit for Number (e.g. "px", "毫秒").</summary>
        public string Unit { get; set; }
        /// <summary>Inclusive integer bounds for Number.</summary>
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public int Increment { get; set; }
        /// <summary>Allowed values for Choice; labels are localized by the plugin.</summary>
        public List<PluginSettingOption> Options { get; set; }

        public PluginSettingField()
        {
            DefaultValue = "";
            Maximum = 100;
            Increment = 1;
            Options = new List<PluginSettingOption>();
        }
    }

    public sealed class PluginSettingsSection
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public List<PluginSettingField> Fields { get; set; }

        public PluginSettingsSection() { Fields = new List<PluginSettingField>(); }
    }

    /// <summary>
    /// Complete description of a settings page. The host validates this model,
    /// renders it with its own controls and persists values through the existing
    /// plugin key/value store. Plugins never receive a Graphics or Control.
    /// </summary>
    public sealed class PluginSettingsSchema
    {
        /// <summary>Page title. Falls back to the plugin name when omitted.</summary>
        public string Title { get; set; }
        /// <summary>Optional one-line introduction shown above the sections.</summary>
        public string Description { get; set; }
        public List<PluginSettingsSection> Sections { get; set; }
        /// <summary>Footer commands drawn by the host. Requires IPluginSettingsSchemaController.</summary>
        public List<PluginSettingAction> Actions { get; set; }
        /// <summary>True (default) uses the host's per-plugin settings.json. False lets
        /// the plugin own its live configuration/INI through its controller.</summary>
        public bool UseHostStorage { get; set; }
        /// <summary>Optional bounded plugin-painted preview (only the preview rectangle).</summary>
        public string PreviewTitle { get; set; }
        /// <summary>Logical height of the preview viewport. Zero means no preview.</summary>
        public int PreviewHeight { get; set; }

        public PluginSettingsSchema()
        {
            Sections = new List<PluginSettingsSection>();
            Actions = new List<PluginSettingAction>();
            UseHostStorage = true;
        }
    }

    /// <summary>
    /// Preferred settings contract. Implement in addition to IPlugin. The host
    /// draws the whole page; this is the API new plugins should use.
    /// </summary>
    public interface IPluginWithSettingsSchema
    {
        /// <summary>Returns the page description, or null when there is nothing to configure.</summary>
        PluginSettingsSchema CreateSettingsSchema();
    }

    /// <summary>
    /// Immutable snapshot of the active host palette for plugin-owned custom
    /// controls (legacy pages and genuinely visual controls such as previews).
    /// Colors are semantic roles, never the old two-theme DarkMode guess.
    /// </summary>
    public sealed class PluginThemePalette
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public bool IsDark { get; private set; }
        public int Dpi { get; private set; }
        public Color Canvas { get; private set; }
        public Color Surface { get; private set; }
        public Color SurfaceAlt { get; private set; }
        public Color SurfaceHover { get; private set; }
        public Color SurfacePressed { get; private set; }
        public Color Field { get; private set; }
        public Color Layer { get; private set; }
        public Color Border { get; private set; }
        public Color BorderStrong { get; private set; }
        public Color TextPrimary { get; private set; }
        public Color TextSecondary { get; private set; }
        public Color TextMuted { get; private set; }
        public Color Accent { get; private set; }
        public Color AccentHover { get; private set; }
        public Color AccentPressed { get; private set; }
        public Color AccentSoft { get; private set; }
        public Color AccentBorder { get; private set; }
        public Color OnAccent { get; private set; }
        public Color Success { get; private set; }
        public Color Warning { get; private set; }
        public Color Danger { get; private set; }
        public Color DangerSoft { get; private set; }
        /// <summary>Scaled pixel radii and control height for hand-drawn previews.</summary>
        public int RadiusCard { get; private set; }
        public int RadiusControl { get; private set; }
        public int RadiusChip { get; private set; }
        public int ControlHeight { get; private set; }

        internal static PluginThemePalette Capture()
        {
            PluginThemePalette p = new PluginThemePalette();
            p.Id = Theme.CurrentId; p.Name = Theme.CurrentName; p.IsDark = Theme.IsDark; p.Dpi = Theme.Dpi;
            p.Canvas = Theme.Background; p.Surface = Theme.Surface; p.SurfaceAlt = Theme.SurfaceAlt;
            p.SurfaceHover = Theme.SurfaceHover; p.SurfacePressed = Theme.SurfacePressed;
            p.Field = Theme.Field; p.Layer = Theme.Layer; p.Border = Theme.Stroke; p.BorderStrong = Theme.StrokeStrong;
            p.TextPrimary = Theme.TextPrimary; p.TextSecondary = Theme.TextSecondary; p.TextMuted = Theme.TextTertiary;
            p.Accent = Theme.Accent; p.AccentHover = Theme.AccentHover; p.AccentPressed = Theme.AccentPressed;
            p.AccentSoft = Theme.AccentSoft; p.AccentBorder = Theme.AccentBorder; p.OnAccent = Theme.OnAccent;
            p.Success = Theme.Success; p.Warning = Theme.Warning; p.Danger = Theme.Danger; p.DangerSoft = Theme.DangerSoft;
            p.RadiusCard = Theme.S(Theme.RadiusCard); p.RadiusControl = Theme.S(Theme.RadiusControl);
            p.RadiusChip = Theme.S(Theme.RadiusChip); p.ControlHeight = Theme.S(Theme.CtrlHeight);
            return p;
        }
    }

    /// <summary>Optional read-only palette on IPluginSettingsContext. Never cast blindly:
    /// test `context as IPluginThemedSettingsContext`; older hosts do not implement it.</summary>
    public interface IPluginThemedSettingsContext
    {
        PluginThemePalette Palette { get; }
    }

    /// <summary>Live bridge for advanced schemas: apply chosen data to the plugin's
    /// own runtime and return the canonical value. Throw to reject and roll back.</summary>
    public interface IPluginSettingsSchemaController
    {
        string ApplySetting(string key, string value);
        void RunSettingAction(string actionId);
    }

    /// <summary>The single exception to host-owned drawing: paint only inside the
    /// bounded preview rectangle supplied by the host; never draw page chrome.</summary>
    public interface IPluginSettingsPreview
    {
        void PaintPreview(Graphics g, Rectangle bounds, PluginThemePalette palette);
    }

    /// <summary>Optional live notification after a named theme or DPI change.</summary>
    public interface IPluginThemeAware
    {
        void OnThemeChanged(PluginThemePalette palette);
    }
}