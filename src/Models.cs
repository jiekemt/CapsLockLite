using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed class KeyMapping
    {
        public string Id { get; set; }
        public bool Caps { get; set; }
        public bool Ctrl { get; set; }
        public bool Alt { get; set; }
        public bool Shift { get; set; }
        public bool Win { get; set; }
        public int Key { get; set; }
        public string Action { get; set; }
        public string Param { get; set; }

        /// <summary>
        /// Optional human name shown instead of the raw key combination in the
        /// shortcut list (for example "复制" instead of "Ctrl + C"). Only used
        /// by key-send actions.
        /// </summary>
        public string Note { get; set; }

        public string TriggerMode { get; set; }
        public bool Enabled { get; set; }

        /// <summary>
        /// True when this exact shortcut record is a favourite. The star appears on
        /// its main key only while the modifiers of this chord are selected. The
        /// flag belongs to the record, so another chord on the same key is unrelated.
        /// </summary>
        public bool Favorite { get; set; }

        public KeyMapping()
        {
            Id = Guid.NewGuid().ToString("N");
            Caps = true;
            Key = (int)Keys.None;
            Action = ActionCatalog.None;
            Param = "";
            Note = "";
            Enabled = true;
        }

        [ScriptIgnore]
        public Keys KeyCode
        {
            get { return (Keys)Key; }
            set { Key = (int)value; }
        }

        [ScriptIgnore]
        public string TriggerText
        {
            get { return KeyText.FormatTrigger(this); }
        }

        [ScriptIgnore]
        public string ActionText
        {
            get { return ActionCatalog.Describe(this); }
        }

        public KeyMapping Clone()
        {
            KeyMapping m = new KeyMapping();
            m.CopyFrom(this);
            return m;
        }

        /// <summary>
        /// Copies every editable field from another mapping. Used when the editor
        /// returns a candidate: copying field by field is how new fields (a note,
        /// a restore flag) silently stopped being saved before.
        /// </summary>
        public void CopyFrom(KeyMapping other)
        {
            if (other == null) return;
            Id = other.Id;
            Caps = other.Caps;
            Ctrl = other.Ctrl;
            Alt = other.Alt;
            Shift = other.Shift;
            Win = other.Win;
            Key = other.Key;
            Action = other.Action;
            Param = other.Param;
            Note = other.Note;
            TriggerMode = other.TriggerMode;
            Enabled = other.Enabled;
            Favorite = other.Favorite;
        }
    }

    /// <summary>
    /// One step of a macro. A step names another action (built-in, plugin or
    /// macro) plus its parameter, how long to wait after it runs, and how many
    /// times to repeat it before moving on.
    /// </summary>
    internal sealed class MacroStep
    {
        /// <summary>Longest supported keyboard / mouse hold for one macro step.</summary>
        public const int MaxHoldMs = 600000;

        public string Action { get; set; }
        public string Param { get; set; }

        /// <summary>
        /// User-chosen name for this step, shown in the 动作 column instead of the
        /// action description. The 参数 column keeps showing the real parameter.
        /// </summary>
        public string Note { get; set; }

        /// <summary>Wait after this step finishes, in milliseconds (0..60000).</summary>
        public int DelayMs { get; set; }

        /// <summary>Times to run this step before the next one (1..999).</summary>
        public int Count { get; set; }

        /// <summary>
        /// How long the action stays pressed, in milliseconds (0..MaxHoldMs). -1 means the
        /// action's own default (10 ms for mouse clicks, 0 ms for keyboard keys).
        /// </summary>
        public int HoldMs { get; set; }

        /// <summary>
        /// For 发送按键: whether the main key is sent. When false the combo only
        /// carries modifiers (the parameter is e.g. "Ctrl + Alt").
        /// </summary>
        public bool MainKeyEnabled { get; set; }

        public MacroStep()
        {
            Action = ActionCatalog.None;
            Param = "";
            Note = "";
            DelayMs = 50;
            Count = 1;
            HoldMs = -1;
            MainKeyEnabled = true;
        }

        [ScriptIgnore]
        public string ActionText
        {
            get { return ActionCatalog.Describe(Action, Param); }
        }

        public MacroStep Clone()
        {
            MacroStep step = new MacroStep();
            step.Action = Action;
            step.Param = Param;
            step.Note = Note;
            step.DelayMs = DelayMs;
            step.Count = Count;
            step.HoldMs = HoldMs;
            step.MainKeyEnabled = MainKeyEnabled;
            return step;
        }
    }

    /// <summary>
    /// A named list of steps that can be bound like any other action and can be
    /// nested inside another macro through the "macro.&lt;id&gt;" action id.
    /// </summary>
    internal static class MacroKinds
    {
        public const string Standard = "standard";
        public const string HighOrder = "highOrder";
    }

    internal sealed class Macro
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }

        /// <summary>"standard" (the original flat macro) or "highOrder". Missing in old data means standard.</summary>
        public string Kind { get; set; }

        /// <summary>
        /// The id it had in the exported file. Only used while importing so the
        /// user can be told which macros were renumbered; never persisted.
        /// </summary>
        [ScriptIgnore]
        public string ImportedFrom { get; set; }

        public List<MacroStep> Steps { get; set; }

        /// <summary>High-order macros use these three ordered phases; standard macros keep using Steps.</summary>
        public List<MacroStep> PressSteps { get; set; }
        public List<MacroStep> HoldSteps { get; set; }
        public List<MacroStep> ReleaseSteps { get; set; }

        /// <summary>
        /// Put the cursor back where it was before the macro started. Off by default
        /// because most macros move the pointer on purpose.
        /// </summary>
        public bool RestoreCursor { get; set; }

        public Macro()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = "新建宏";
            Note = "";
            Kind = MacroKinds.Standard;
            Steps = new List<MacroStep>();
            PressSteps = new List<MacroStep>();
            HoldSteps = new List<MacroStep>();
            ReleaseSteps = new List<MacroStep>();
        }

        [ScriptIgnore]
        public bool IsHighOrder
        {
            get { return Kind == MacroKinds.HighOrder; }
        }

        [ScriptIgnore]
        public string ActionId
        {
            get { return ActionCatalog.MacroIdPrefix + Id; }
        }

        /// <summary>All ordinary steps in the order this macro owns them. High-order phases are never mixed.</summary>
        [ScriptIgnore]
        public IEnumerable<MacroStep> AllSteps
        {
            get
            {
                if (!IsHighOrder)
                {
                    if (Steps == null) yield break;
                    foreach (MacroStep step in Steps) if (step != null) yield return step;
                    yield break;
                }
                if (PressSteps != null) foreach (MacroStep step in PressSteps) if (step != null) yield return step;
                if (HoldSteps != null) foreach (MacroStep step in HoldSteps) if (step != null) yield return step;
                if (ReleaseSteps != null) foreach (MacroStep step in ReleaseSteps) if (step != null) yield return step;
            }
        }

        [ScriptIgnore]
        public int StepCount
        {
            get
            {
                int count = 0;
                foreach (MacroStep step in AllSteps) count++;
                return count;
            }
        }

        private static List<MacroStep> CloneSteps(List<MacroStep> source)
        {
            List<MacroStep> copy = new List<MacroStep>();
            if (source == null) return copy;
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] != null) copy.Add(source[i].Clone());
            }
            return copy;
        }

        public Macro Clone()
        {
            Macro copy = new Macro();
            copy.Id = Id;
            copy.Name = Name;
            copy.Note = Note;
            copy.Kind = Kind;
            copy.RestoreCursor = RestoreCursor;
            copy.Steps = CloneSteps(Steps);
            copy.PressSteps = CloneSteps(PressSteps);
            copy.HoldSteps = CloneSteps(HoldSteps);
            copy.ReleaseSteps = CloneSteps(ReleaseSteps);
            return copy;
        }
    }

    /// <summary>Allowed automatic update-check cadences and their config tokens.</summary>
    internal static class UpdateFrequency
    {
        public const string Every = "every";
        public const string Weekly = "weekly";
        public const string Never = "never";

        public static string Normalize(string value)
        {
            if (string.Equals(value, Weekly, StringComparison.OrdinalIgnoreCase)) return Weekly;
            if (string.Equals(value, Never, StringComparison.OrdinalIgnoreCase)) return Never;
            return Every;
        }
    }

    internal sealed class AppSettings
    {
        public int ConfigVersion { get; set; }
        public bool Enabled { get; set; }
        public bool RunAtStartup { get; set; }
        public bool StartMinimized { get; set; }
        public bool MacroRunLog { get; set; }
        /// <summary>When true, updates for plugins installed through the market are
        /// downloaded, verified and trusted automatically. New installs and local
        /// imports always stay manual.</summary>
        public bool AutoUpdateMarketPlugins { get; set; }
        /// <summary>Legacy two-theme switch. Kept as a synchronised mirror so an
        /// older build can still read the config; ThemeId is authoritative.</summary>
        public bool DarkMode { get; set; }
        /// <summary>One of the six named Tidal Layers themes. Null in a v7 file
        /// written before themes were selectable, which is migrated from DarkMode.</summary>
        public string ThemeId { get; set; }
        public bool ReduceMotion { get; set; }
        /// <summary>Automatic update-check cadence: every / weekly / never.</summary>
        public string UpdateFrequency { get; set; }
        /// <summary>Unix seconds (UTC) of the last successful update check; 0 = never.</summary>
        public long LastUpdateCheckUnix { get; set; }

        public string TapAction { get; set; }
        /// <summary>
        /// Maximum interval between two clean Caps Lock taps for the double-tap
        /// action. The property keeps its old name so existing settings.json
        /// files keep loading.
        /// </summary>
        public int LongPressMs { get; set; }

        /// <summary>
        /// Wheel units needed for one wheel-shortcut action. Windows counts one
        /// standard notch as 120, so 120 means "one notch, one action"; a wheel or
        /// trackpad that sends smaller steps can be set lower to fire per notch.
        /// </summary>
        public int WheelStep { get; set; }

        /// <summary>
        /// Where synthetic input goes: "auto" (driver when available), "system"
        /// (SendInput) or "driver" (Interception). See InputPipeline.
        /// </summary>
        public string InputBackend { get; set; }
        public List<KeyMapping> Mappings { get; set; }

        /// <summary>Plugin file names in the order the user arranged them. Unknown names
        /// are ignored and new plugins fall in after the known ones, so this list
        /// never blocks a plugin from loading.</summary>
        public List<string> PluginOrder { get; set; }

        /// <summary>User macros. Each one is also exposed as a bindable action.</summary>
        public List<Macro> Macros { get; set; }

        /// <summary>
        /// Shortcut lists bound to a foreground program. The global list above
        /// stays the fallback whenever none of these matches.
        /// </summary>
        public List<ShortcutPreset> Presets { get; set; }

        /// <summary>Last window size the user left the app at (0 = never set).</summary>
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public bool WindowMaximized { get; set; }

        /// <summary>Last normal client size of the plugin popups (0 = never set).</summary>
        public int MarketWindowWidth { get; set; }
        public int MarketWindowHeight { get; set; }
        public int PluginSettingsWindowWidth { get; set; }
        public int PluginSettingsWindowHeight { get; set; }

        public AppSettings()
        {
            ConfigVersion = 9;
            Enabled = true;
            RunAtStartup = false;
            StartMinimized = false;
            MacroRunLog = false;
            AutoUpdateMarketPlugins = false;
            DarkMode = false;
            // Deliberately null here: JavaScriptSerializer runs this constructor
            // before reading a legacy file. CreateDefault/Normalize choose a name.
            ThemeId = null;
            ReduceMotion = false;
            UpdateFrequency = CapsLockLite.UpdateFrequency.Every;
            LastUpdateCheckUnix = 0;
            TapAction = "caps";
            LongPressMs = 350;
            WheelStep = 120;
            InputBackend = "auto";
            Mappings = new List<KeyMapping>();
            PluginOrder = new List<string>();
            Macros = new List<Macro>();
            Presets = new List<ShortcutPreset>();
            WindowWidth = 0;
            WindowHeight = 0;
            WindowMaximized = false;
            MarketWindowWidth = 0;
            MarketWindowHeight = 0;
            PluginSettingsWindowWidth = 0;
            PluginSettingsWindowHeight = 0;
        }
    }

    /// <summary>
    /// A shortcut list bound to one or more programs. While any bound program
    /// owns the foreground window its list replaces the global one; a freshly
    /// created preset has no bound process and leaves the global list in charge.
    /// A program still belongs to at most one preset, but a preset may cover
    /// several programs that should share the same shortcuts.
    /// </summary>
    internal sealed class ShortcutPreset
    {
        public string Id { get; set; }
        public string Name { get; set; }

        /// <summary>
        /// Legacy single-program field, kept as a mirror of the first entry in
        /// Processes so older builds and previously written configs remain readable.
        /// New code must read and write Processes; ConfigStore normalizes both.
        /// Entries are executable names without .exe, compared ignoring case.
        /// An empty Processes list means "not bound to a program yet".
        /// </summary>
        public string Process { get; set; }

        /// <summary>All programs bound to this preset, in selection order.</summary>
        public List<string> Processes { get; set; }

        public List<KeyMapping> Mappings { get; set; }

        public ShortcutPreset()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = "";
            Process = "";
            Processes = new List<string>();
            Mappings = new List<KeyMapping>();
        }

        [ScriptIgnore]
        public bool Bound
        {
            get { return (Processes != null && Processes.Count > 0) || !string.IsNullOrEmpty(Process); }
        }

        public ShortcutPreset Clone()
        {
            ShortcutPreset copy = new ShortcutPreset();
            copy.Id = Id;
            copy.Name = Name;
            copy.Process = Process;
            if (Processes != null) copy.Processes.AddRange(Processes);
            else if (!string.IsNullOrEmpty(Process)) copy.Processes.Add(Process);
            copy.Mappings = new List<KeyMapping>();
            if (Mappings != null)
            {
                for (int i = 0; i < Mappings.Count; i++)
                {
                    if (Mappings[i] != null) copy.Mappings.Add(Mappings[i].Clone());
                }
            }
            // Every mapping is cloned including its own Favorite flag.
            return copy;
        }

        /// <summary>
        /// Seed for a new program preset: copy only starred global records. Each copy
        /// is an independent record that keeps Favorite=true, so the inherited
        /// shortcuts stay pinned in the new preset. Unstarred global shortcuts are
        /// deliberately not copied.
        /// </summary>
        public static ShortcutPreset CreateFromFavorites(IList<KeyMapping> globalMappings)
        {
            ShortcutPreset preset = new ShortcutPreset();
            if (globalMappings == null) return preset;
            for (int i = 0; i < globalMappings.Count; i++)
            {
                KeyMapping mapping = globalMappings[i];
                if (mapping == null || !mapping.Favorite) continue;
                preset.Mappings.Add(mapping.Clone());
            }
            return preset;
        }
    }

    internal sealed class HotkeyRegistrationFailure
    {
        public KeyMapping Mapping { get; private set; }
        public string Reason { get; private set; }

        public HotkeyRegistrationFailure(KeyMapping mapping, string reason)
        {
            Mapping = mapping;
            Reason = reason;
        }
    }
}
