using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Which modifier a keycap stands for, if any.</summary>
    internal enum KeyModifier
    {
        None = 0,
        Caps = 1,
        Ctrl = 2,
        Alt = 3,
        Shift = 4,
        Win = 5
    }

    /// <summary>One physical key of the preview keyboard, measured in key units.</summary>
    internal sealed class KeyCap
    {
        public Keys Code;
        public Keys AliasCode;
        public string Label;
        public float X;
        public float Y;
        public float Width;
        public float Height;
        public KeyModifier Modifier;

        public KeyCap(Keys code, string label, float x, float y, float width)
        {
            Code = code;
            AliasCode = Keys.None;
            Label = label;
            X = x;
            Y = y;
            Width = width;
            Height = 1f;
            Modifier = KeyModifier.None;
        }

        public KeyCap(Keys code, string label, float x, float y, float width, float height)
            : this(code, label, x, y, width)
        {
            Height = height;
        }

        /// <summary>True when a mapping bound to <paramref name="key"/> lives here.</summary>
        public bool Covers(Keys key)
        {
            Keys code = key & Keys.KeyCode;
            if (code == Code) return true;
            return AliasCode != Keys.None && code == AliasCode;
        }
    }

    /// <summary>
    /// Complete 104-key US layout in key units (1 = one 1u key). Working in units
    /// lets the view scale the whole board to any pixel size while every key keeps
    /// its exact relative position.
    /// </summary>
    internal static class KeyboardLayout
    {
        public const float TotalWidth = 22.5f;
        public const float TotalHeight = 6f;
        public const float RowHeight = 0.92f;

        public static List<KeyCap> Create()
        {
            List<KeyCap> keys = new List<KeyCap>();

            // ---- row 0: function keys --------------------------------------
            keys.Add(new KeyCap(Keys.Escape, "Esc", 0f, 0f, 1f));
            for (int i = 0; i < 4; i++)
                keys.Add(new KeyCap((Keys)((int)Keys.F1 + i), "F" + (i + 1).ToString(), 2f + i, 0f, 1f));
            for (int i = 0; i < 4; i++)
                keys.Add(new KeyCap((Keys)((int)Keys.F5 + i), "F" + (i + 5).ToString(), 6.5f + i, 0f, 1f));
            for (int i = 0; i < 4; i++)
                keys.Add(new KeyCap((Keys)((int)Keys.F9 + i), "F" + (i + 9).ToString(), 11f + i, 0f, 1f));
            keys.Add(new KeyCap(Keys.Snapshot, "PrtSc", 15.25f, 0f, 1f));
            keys.Add(new KeyCap(Keys.Scroll, "ScrLk", 16.25f, 0f, 1f));
            keys.Add(new KeyCap(Keys.Pause, "Pause", 17.25f, 0f, 1f));

            // ---- row 1: digits and navigation ------------------------------
            Keys[] digits =
            {
                Keys.Oemtilde, Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.D5, Keys.D6,
                Keys.D7, Keys.D8, Keys.D9, Keys.D0, Keys.OemMinus, Keys.Oemplus
            };
            // The normal key sits to the left of the shift symbol, separated by a
            // space: one label string, so the label pass places the pair.
            string[] digitLabels =
            {
                "` ~", "1 !", "2 @", "3 #", "4 $", "5 %", "6 ^",
                "7 &", "8 *", "9 (", "0 )", "- _", "= +"
            };
            for (int i = 0; i < digits.Length; i++)
                keys.Add(new KeyCap(digits[i], digitLabels[i], i, 1f, 1f));
            keys.Add(new KeyCap(Keys.Back, "Backspace", 13f, 1f, 2f));
            keys.Add(new KeyCap(Keys.Insert, "Ins", 15.25f, 1f, 1f));
            keys.Add(new KeyCap(Keys.Home, "Home", 16.25f, 1f, 1f));
            keys.Add(new KeyCap(Keys.PageUp, "PgUp", 17.25f, 1f, 1f));
            keys.Add(new KeyCap(Keys.NumLock, "Num", 18.5f, 1f, 1f));
            keys.Add(new KeyCap(Keys.Divide, "/", 19.5f, 1f, 1f));
            keys.Add(new KeyCap(Keys.Multiply, "*", 20.5f, 1f, 1f));
            keys.Add(new KeyCap(Keys.Subtract, "-", 21.5f, 1f, 1f));

            // ---- row 2: tab row --------------------------------------------
            keys.Add(new KeyCap(Keys.Tab, "Tab", 0f, 2f, 1.5f));
            Keys[] topRow =
            {
                Keys.Q, Keys.W, Keys.E, Keys.R, Keys.T, Keys.Y, Keys.U, Keys.I, Keys.O, Keys.P,
                Keys.OemOpenBrackets, Keys.OemCloseBrackets
            };
            string[] topLabels = { "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[ {", "] }" };
            for (int i = 0; i < topRow.Length; i++)
                keys.Add(new KeyCap(topRow[i], topLabels[i], 1.5f + i, 2f, 1f));

            KeyCap backslash = new KeyCap(Keys.OemPipe, "\\ |", 13.5f, 2f, 1.5f);
            // ISO keyboards report the same physical key as OemBackslash; accept both.
            backslash.AliasCode = Keys.OemBackslash;
            keys.Add(backslash);
            keys.Add(new KeyCap(Keys.Delete, "Del", 15.25f, 2f, 1f));
            keys.Add(new KeyCap(Keys.End, "End", 16.25f, 2f, 1f));
            keys.Add(new KeyCap(Keys.PageDown, "PgDn", 17.25f, 2f, 1f));
            keys.Add(new KeyCap(Keys.NumPad7, "7", 18.5f, 2f, 1f));
            keys.Add(new KeyCap(Keys.NumPad8, "8", 19.5f, 2f, 1f));
            keys.Add(new KeyCap(Keys.NumPad9, "9", 20.5f, 2f, 1f));
            keys.Add(new KeyCap(Keys.Add, "+", 21.5f, 2f, 1f, 2f));

            // ---- row 3: home row -------------------------------------------
            KeyCap caps = new KeyCap(Keys.Capital, "Caps Lock", 0f, 3f, 1.75f);
            caps.Modifier = KeyModifier.Caps;
            keys.Add(caps);

            Keys[] homeRow =
            {
                Keys.A, Keys.S, Keys.D, Keys.F, Keys.G, Keys.H, Keys.J, Keys.K, Keys.L,
                Keys.OemSemicolon, Keys.OemQuotes
            };
            string[] homeLabels = { "A", "S", "D", "F", "G", "H", "J", "K", "L", "; :", "' \"" };
            for (int i = 0; i < homeRow.Length; i++)
                keys.Add(new KeyCap(homeRow[i], homeLabels[i], 1.75f + i, 3f, 1f));

            keys.Add(new KeyCap(Keys.Return, "Enter", 12.75f, 3f, 2.25f));
            keys.Add(new KeyCap(Keys.NumPad4, "4", 18.5f, 3f, 1f));
            keys.Add(new KeyCap(Keys.NumPad5, "5", 19.5f, 3f, 1f));
            keys.Add(new KeyCap(Keys.NumPad6, "6", 20.5f, 3f, 1f));

            // ---- row 4: shift row ------------------------------------------
            KeyCap leftShift = new KeyCap(Keys.LShiftKey, "Shift", 0f, 4f, 2.25f);
            leftShift.Modifier = KeyModifier.Shift;
            keys.Add(leftShift);

            Keys[] bottomRow =
            {
                Keys.Z, Keys.X, Keys.C, Keys.V, Keys.B, Keys.N, Keys.M,
                Keys.Oemcomma, Keys.OemPeriod, Keys.OemQuestion
            };
            string[] bottomLabels = { "Z", "X", "C", "V", "B", "N", "M", ", <", ". >", "/ ?" };
            for (int i = 0; i < bottomRow.Length; i++)
                keys.Add(new KeyCap(bottomRow[i], bottomLabels[i], 2.25f + i, 4f, 1f));

            KeyCap rightShift = new KeyCap(Keys.RShiftKey, "Shift", 12.25f, 4f, 2.75f);
            rightShift.Modifier = KeyModifier.Shift;
            keys.Add(rightShift);

            keys.Add(new KeyCap(Keys.Up, "↑", 16.25f, 4f, 1f));
            keys.Add(new KeyCap(Keys.NumPad1, "1", 18.5f, 4f, 1f));
            keys.Add(new KeyCap(Keys.NumPad2, "2", 19.5f, 4f, 1f));
            keys.Add(new KeyCap(Keys.NumPad3, "3", 20.5f, 4f, 1f));
            // The numpad Enter is a different physical key: the hook reports the
            // main Enter as Return (VK 0x0D, no E0 prefix) and the numpad one as
            // LineFeed (VK 0x0D with E0), so they must not share one cap code.
            keys.Add(new KeyCap(Keys.LineFeed, "Enter", 21.5f, 4f, 1f, 2f));

            // ---- row 5: bottom row -----------------------------------------
            KeyCap leftCtrl = new KeyCap(Keys.LControlKey, "Ctrl", 0f, 5f, 1.25f);
            leftCtrl.Modifier = KeyModifier.Ctrl;
            keys.Add(leftCtrl);

            KeyCap leftWin = new KeyCap(Keys.LWin, "Win", 1.25f, 5f, 1.25f);
            leftWin.Modifier = KeyModifier.Win;
            keys.Add(leftWin);

            KeyCap leftAlt = new KeyCap(Keys.LMenu, "Alt", 2.5f, 5f, 1.25f);
            leftAlt.Modifier = KeyModifier.Alt;
            keys.Add(leftAlt);

            keys.Add(new KeyCap(Keys.Space, "", 3.75f, 5f, 6.25f));

            KeyCap rightAlt = new KeyCap(Keys.RMenu, "Alt", 10f, 5f, 1.25f);
            rightAlt.Modifier = KeyModifier.Alt;
            keys.Add(rightAlt);

            KeyCap rightWin = new KeyCap(Keys.RWin, "Win", 11.25f, 5f, 1.25f);
            rightWin.Modifier = KeyModifier.Win;
            keys.Add(rightWin);

            keys.Add(new KeyCap(Keys.Apps, "Menu", 12.5f, 5f, 1.25f));

            KeyCap rightCtrl = new KeyCap(Keys.RControlKey, "Ctrl", 13.75f, 5f, 1.25f);
            rightCtrl.Modifier = KeyModifier.Ctrl;
            keys.Add(rightCtrl);

            keys.Add(new KeyCap(Keys.Left, "←", 15.25f, 5f, 1f));
            keys.Add(new KeyCap(Keys.Down, "↓", 16.25f, 5f, 1f));
            keys.Add(new KeyCap(Keys.Right, "→", 17.25f, 5f, 1f));
            keys.Add(new KeyCap(Keys.NumPad0, "0", 18.5f, 5f, 2f));
            keys.Add(new KeyCap(Keys.Decimal, ".", 20.5f, 5f, 1f));

            return keys;
        }
    }

    /// <summary>
    /// Decides which mappings the modifier selection on the board stands for. The
    /// selection is one chord, not a prefix: a key is marked only when the selected
    /// modifiers are exactly the ones the shortcut needs. Selecting Caps Lock alone
    /// therefore leaves every Caps + Alt shortcut unmarked, so a key never carries
    /// more than one action name. Nothing selected means nothing marked.
    /// </summary>
    internal static class KeyboardFilter
    {
        public static bool HasSelection(bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            return caps || ctrl || alt || shift || win;
        }

        /// <summary>
        /// True only for the exact chord; false for every mapping while no modifier
        /// is selected. The board uses this so the neutral board marks no key.
        /// </summary>
        public static bool Exact(KeyMapping mapping, bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            if (mapping == null) return false;
            if (!HasSelection(caps, ctrl, alt, shift, win)) return false;
            return mapping.Caps == caps
                && mapping.Ctrl == ctrl
                && mapping.Alt == alt
                && mapping.Shift == shift
                && mapping.Win == win;
        }

        /// <summary>
        /// List filter: an empty selection keeps the whole list, otherwise only the
        /// exact chord. Keeping "no selection = everything" here is what lets the
        /// list stay a complete overview while the board above it stays neutral.
        /// </summary>
        public static bool Matches(KeyMapping mapping, bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            if (mapping == null) return false;
            if (!HasSelection(caps, ctrl, alt, shift, win)) return true;
            return Exact(mapping, caps, ctrl, alt, shift, win);
        }
    }

    /// <summary>How a key label is rendered at the current key size.</summary>
    internal enum KeyLabelKind
    {
        Full = 0,
        Small = 1,
        Tiny = 2,
        TwoLines = 3,
        Truncated = 4
    }

    internal sealed class KeyLabelPlan
    {
        public KeyLabelKind Kind;
        public Font FirstFont;
        public Font SecondFont;
        public string First;
        public string Second;
    }

    /// <summary>The label fonts shared by one style of key legend.</summary>
    internal sealed class KeyLabelFontSet : IDisposable
    {
        public Font Label;
        public Font Small;
        public Font Tiny;

        public void Dispose()
        {
            if (Label != null) Label.Dispose();
            if (Small != null) Small.Dispose();
            if (Tiny != null) Tiny.Dispose();
            Label = null;
            Small = null;
            Tiny = null;
        }
    }

    /// <summary>
    /// Key labels are drawn in the largest size that actually fits the cap. Sizes
    /// are in pixels and derived from the key size, because layout units are
    /// pixels here and point-sized fonts would not follow the window (and would
    /// be 25% too large on a 120 dpi display). The same rule is used by the
    /// control and by the label audit in the self-test.
    /// </summary>
    internal static class KeyLabel
    {
        public const float LabelRatio = 0.36f;
        public const float SmallRatio = 0.30f;
        public const float TinyRatio = 0.24f;
        // A single glyph on a 1u cap gets this much more than the shared
        // multi-character size, so letters do not look lost in a large cap.
        public const float SingleCharScale = 1.18f;

        public static Font CreatePixelFont(float pixels)
        {
            if (pixels < 5f) pixels = 5f;
            return new Font(Theme.Body.FontFamily, pixels, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        public static void CreateFonts(float unit, out Font label, out Font small, out Font tiny)
        {
            label = CreatePixelFont(unit * LabelRatio);
            small = CreatePixelFont(unit * SmallRatio);
            tiny = CreatePixelFont(unit * TinyRatio);
        }

        /// <summary>
        /// Shared legend size for multi-character labels: the largest size at
        /// which every key label fits its own cap. Wide and 1u caps then use the
        /// same face instead of wide keys looking heavier.
        /// </summary>
        public static KeyLabelFontSet CreateSet(float unit, IList<KeyCap> caps)
        {
            float gap = Math.Max(1f, unit * 0.03f);
            float em = unit * LabelRatio;
            float minEm = Math.Max(5f, unit * 0.18f);
            while (true)
            {
                bool fits = true;
                using (Font candidate = CreatePixelFont(em))
                {
                    for (int i = 0; i < caps.Count; i++)
                    {
                        KeyCap cap = caps[i];
                        if (string.IsNullOrEmpty(cap.Label)) continue;
                        int width = (int)(cap.Width * unit - gap * 2f) + 2;
                        if (Theme.Measure(cap.Label, candidate).Width <= width) continue;
                        fits = false;
                        break;
                    }
                }
                if (fits || em <= minEm) break;
                em = Math.Max(minEm, em - 0.25f);
            }
            KeyLabelFontSet set = new KeyLabelFontSet();
            set.Label = CreatePixelFont(em);
            set.Small = CreatePixelFont(em * SmallRatio / LabelRatio);
            set.Tiny = CreatePixelFont(em * TinyRatio / LabelRatio);
            return set;
        }

        public static bool IsSingleChar(string label)
        {
            return !string.IsNullOrEmpty(label) && label.Length == 1;
        }

        /// <summary>
        /// Single-character legends (letters, digits, punctuation and arrows)
        /// use a slightly larger face than multi-character legends, capped at
        /// the full label size so it still tracks the window scale.
        /// </summary>
        public static KeyLabelFontSet CreateSingleSet(float unit, KeyLabelFontSet sharedSet)
        {
            float em = Math.Min(unit * LabelRatio, sharedSet.Label.Size * SingleCharScale);
            KeyLabelFontSet set = new KeyLabelFontSet();
            set.Label = CreatePixelFont(em);
            set.Small = CreatePixelFont(em * SmallRatio / LabelRatio);
            set.Tiny = CreatePixelFont(em * TinyRatio / LabelRatio);
            return set;
        }

        public static KeyLabelPlan Plan(KeyCap cap, int width, float faceHeight,
            Font label, Font small, Font tiny)
        {
            KeyLabelPlan plan = new KeyLabelPlan();
            plan.First = cap.Label;

            float fullWidth = Theme.Measure(cap.Label, label).Width;
            if (fullWidth <= width)
            {
                plan.Kind = KeyLabelKind.Full;
                plan.FirstFont = label;
                return plan;
            }
            if (Theme.Measure(cap.Label, small).Width <= width)
            {
                plan.Kind = KeyLabelKind.Small;
                plan.FirstFont = small;
                return plan;
            }
            if (Theme.Measure(cap.Label, tiny).Width <= width)
            {
                plan.Kind = KeyLabelKind.Tiny;
                plan.FirstFont = tiny;
                return plan;
            }

            int space = cap.Label.IndexOf(' ');
            if (space > 0 && faceHeight >= 16f)
            {
                plan.Kind = KeyLabelKind.TwoLines;
                plan.First = cap.Label.Substring(0, space);
                plan.Second = cap.Label.Substring(space + 1);
                plan.FirstFont = tiny;
                plan.SecondFont = tiny;
                return plan;
            }

            plan.Kind = KeyLabelKind.Truncated;
            plan.FirstFont = tiny;
            return plan;
        }
    }

    /// <summary>
    /// Layout of one cap that also shows its action name: the label rows chosen by
    /// the label pass plus one action row underneath. Everything is derived from
    /// the cap's own face, so letter keys, wide keys and the double-height numpad
    /// keys are fitted the same way.
    /// </summary>
    internal sealed class KeyActionLayout
    {
        public string ActionText;
        public Font ActionFont;
        public int ActionHeight;
        public string[] RowText;
        public Font[] RowFont;
        public int[] RowHeight;
        /// <summary>Top of the label rows, relative to the key face.</summary>
        public int LabelTop;
        /// <summary>Height reserved below the label rows for an action line.</summary>
        public int ActionSlot;
        /// <summary>Top of the action line, relative to the key face.</summary>
        public int ActionTop;

        public bool HasAction
        {
            get { return ActionFont != null && !string.IsNullOrEmpty(ActionText); }
        }

        /// <summary>Height the label rows and the action row need together.</summary>
        public int Height
        {
            get
            {
                if (!HasAction) return 0;
                int total = ActionHeight;
                if (RowHeight != null)
                    for (int i = 0; i < RowHeight.Length; i++) total += RowHeight[i];
                return total;
            }
        }
    }

    /// <summary>
    /// Fits an action name into a key cap. Every key gets a plan, not only the keys
    /// that happen to carry a shortcut today, and the same routine backs the
    /// self-test audit. A name that does not fit is shortened with an ellipsis
    /// rather than dropped, unless even the smallest legible face cannot fit.
    /// </summary>
    internal static class KeyActionText
    {
        /// <summary>Action text smaller than this is unreadable at 100% DPI.</summary>
        public const float MinEm = 6f;

        /// <summary>Action text stays well below the size of the key label.</summary>
        public const float LabelRatio = 0.20f;

        /// <summary>A cap without a label (Space) may use more of its face.</summary>
        public const float EmptyLabelRatio = 0.30f;

        private const int TextInset = 3;
        private const int MinLine = 8;

        /// <summary>Width an action name may use on a cap of <paramref name="capWidth"/>.</summary>
        public static int TextWidth(int capWidth)
        {
            return Math.Max(1, capWidth - TextInset * 2);
        }

        /// <summary>
        /// Candidate faces from 0.30u down to 0.11u, never below <see cref="MinEm"/>.
        /// Ordered large to small; the board and the audit share the ladder.
        /// </summary>
        public static void BuildLadder(float unit, out Font[] fonts, out int[] lines)
        {
            List<Font> built = new List<Font>();
            List<int> heights = new List<int>();
            for (float ratio = EmptyLabelRatio; ratio >= 0.11f - 0.0001f; ratio -= 0.01f)
            {
                float em = unit * ratio;
                if (em < MinEm - 0.001f) break;
                Font font = KeyLabel.CreatePixelFont(em);
                built.Add(font);
                heights.Add(LineHeight(font));
            }
            fonts = built.ToArray();
            lines = heights.ToArray();
        }

        /// <summary>Height of one rendered line, including the leading GDI adds.</summary>
        public static int LineHeight(Font font)
        {
            return Math.Max(1, TextRenderer.MeasureText("国Ag", font).Height);
        }

        public static KeyActionLayout Layout(KeyCap cap, int width, float faceHeight, float unit,
            Font label, Font small, Font tiny, Font[] actionFonts, int[] actionLines, string action)
        {
            KeyActionLayout layout = new KeyActionLayout();
            KeyLabelPlan plan = KeyLabel.Plan(cap, width, faceHeight, label, small, tiny);

            string[] rowText;
            Font[] rowFont;
            if (string.IsNullOrEmpty(cap.Label))
            {
                // Space and other blank caps carry no label row at all.
                rowText = new string[0];
                rowFont = new Font[0];
            }
            else if (plan.Kind == KeyLabelKind.TwoLines)
            {
                rowText = new string[] { plan.First, plan.Second };
                rowFont = new Font[] { plan.FirstFont, plan.SecondFont };
            }
            else
            {
                rowText = new string[] { plan.First };
                rowFont = new Font[] { plan.FirstFont };
            }

            int height = Math.Max(1, (int)faceHeight);
            float padY = Math.Max(1.5f, faceHeight * 0.05f);
            int available = (int)Math.Floor(faceHeight - padY * 2f);
            if (available < MinLine) available = Math.Max(1, height - 2);
            float maxEm = unit * (string.IsNullOrEmpty(cap.Label) ? EmptyLabelRatio : LabelRatio);

            // Reserve the action strip whether or not a shortcut sits on the cap
            // right now. The label then never moves when an action appears or is
            // moved away, and the lower part of the face is always its own row.
            int labelHeight = RowsHeight(rowFont);
            int slot = SlotHeight(actionFonts, actionLines, maxEm, available - labelHeight);

            // A split label that leaves no room for even the smallest action name
            // is changed to a smaller single-line or split label now, not only
            // when an action happens to be attached, so the name cannot jump when
            // the user drags a shortcut onto it.
            if (slot < MinLine && plan.Kind == KeyLabelKind.TwoLines
                && !string.IsNullOrEmpty(cap.Label) && actionFonts != null)
            {
                int space = cap.Label.IndexOf(' ');
                for (int i = 0; i < actionFonts.Length; i++)
                {
                    Font candidate = actionFonts[i];
                    if (candidate.Size > tiny.Size + 0.01f) continue;
                    if (candidate.Size < MinEm - 0.01f) continue;
                    int candidateLine = LineHeight(candidate);

                    if (Theme.Measure(cap.Label, candidate).Width <= width - 2)
                    {
                        int candidateSlot = SlotHeight(actionFonts, actionLines, maxEm,
                            available - candidateLine);
                        if (candidateSlot >= MinLine)
                        {
                            rowText = new string[] { cap.Label };
                            rowFont = new Font[] { candidate };
                            labelHeight = candidateLine;
                            slot = candidateSlot;
                            break;
                        }
                    }

                    if (space <= 0) continue;
                    string firstPart = cap.Label.Substring(0, space);
                    string secondPart = cap.Label.Substring(space + 1);
                    if (Theme.Measure(firstPart, candidate).Width > width - 2) continue;
                    if (Theme.Measure(secondPart, candidate).Width > width - 2) continue;
                    int candidateSplitSlot = SlotHeight(actionFonts, actionLines, maxEm,
                        available - candidateLine * 2);
                    if (candidateSplitSlot < MinLine) continue;
                            rowText = new string[] { firstPart, secondPart };
                            rowFont = new Font[] { candidate, candidate };
                            labelHeight = candidateLine * 2;
                    slot = candidateSplitSlot;
                    break;
                }
            }

            int rowCount = rowText.Length;
            layout.RowText = new string[rowCount];
            layout.RowFont = new Font[rowCount];
            layout.RowHeight = new int[rowCount];
            for (int i = 0; i < rowCount; i++)
            {
                layout.RowFont[i] = rowFont[i];
                layout.RowHeight[i] = LineHeight(rowFont[i]);
                string fittedRow = Ellipsize(rowText[i], rowFont[i], width);
                layout.RowText[i] = fittedRow ?? rowText[i];
            }
            labelHeight = RowsHeight(layout.RowFont);

            if (slot < MinLine) slot = 0;
            int total = labelHeight + slot;
            if (total > height) total = height;
            int top = (int)Math.Round((height - total) / 2f);
            if (top < 1) top = 1;
            if (top + total > height) top = Math.Max(0, height - total);
            layout.LabelTop = top;
            layout.ActionSlot = slot;

            if (!string.IsNullOrEmpty(action) && actionFonts != null && actionFonts.Length > 0
                && slot >= MinLine)
            {
                Font font;
                string fitted;
                int lineHeight;
                if (Fit(actionFonts, actionLines, maxEm, TextWidth(width), slot, action,
                    out font, out fitted, out lineHeight))
                {
                    layout.ActionText = fitted;
                    layout.ActionFont = font;
                    layout.ActionHeight = lineHeight;
                    int free = slot - lineHeight;
                    if (free < 0) free = 0;
                    layout.ActionTop = top + labelHeight + free / 2;
                }
            }
            return layout;
        }

        private static int RowsHeight(Font[] fonts)
        {
            int total = 0;
            for (int i = 0; i < fonts.Length; i++) total += LineHeight(fonts[i]);
            return total;
        }

        /// <summary>
        /// Height of the largest action face that can ever be used on this cap:
        /// it both reserves the action strip and bounds the actual fit, so the
        /// label rows above it have one fixed position.
        /// </summary>
        private static int SlotHeight(Font[] fonts, int[] lines, float maxEm, int budget)
        {
            if (fonts == null || lines == null || budget < MinLine) return 0;
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i].Size > maxEm + 0.01f) continue;
                if (lines[i] > budget) continue;
                return lines[i];
            }
            return 0;
        }

        /// <summary>
        /// Largest face whose line fits <paramref name="budget"/> and whose text fits
        /// the width. When no face fits the whole name, the smallest face that fits
        /// the height is used with an ellipsis instead.
        /// </summary>
        private static bool Fit(Font[] fonts, int[] lines, float maxEm, int width, int budget,
            string text, out Font font, out string fitted, out int lineHeight)
        {
            font = null;
            fitted = null;
            lineHeight = 0;
            int smallest = -1;
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i].Size > maxEm + 0.01f) continue;
                if (lines[i] > budget) continue;
                smallest = i;
                if (Theme.Measure(text, fonts[i]).Width <= width)
                {
                    font = fonts[i];
                    fitted = text;
                    lineHeight = lines[i];
                    return true;
                }
            }
            if (smallest < 0) return false;
            string shortened = Ellipsize(text, fonts[smallest], width);
            if (string.IsNullOrEmpty(shortened)) return false;
            font = fonts[smallest];
            fitted = shortened;
            lineHeight = lines[smallest];
            return true;
        }

        /// <summary>
        /// Shortens the text to the widest prefix that still leaves room for "…".
        /// GDI's own ellipsis is not used: on centred text it cut whole glyphs at
        /// the cap border instead of ending the word, so this is measured.
        /// </summary>
        public static string Ellipsize(string text, Font font, int width)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (Theme.Measure(text, font).Width <= width) return text;
            const string mark = "…";
            int markWidth = Theme.Measure(mark, font).Width;
            if (markWidth > width) return null;
            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (Theme.Measure(text.Substring(0, mid), font).Width + markWidth <= width) low = mid;
                else high = mid - 1;
            }
            if (low <= 0) return null;
            return text.Substring(0, low).TrimEnd() + mark;
        }
    }

    /// <summary>
    /// Checks every key label against the space available for a given page width.
    /// Used by the self-test so a too-small window cannot silently start cutting
    /// key names again.
    /// </summary>
    internal static class KeyboardLabelAudit
    {
        public static List<string> Truncated(int pageWidth)
        {
            List<string> problems = new List<string>();
            float unit = Math.Max(4f, pageWidth - Theme.S(2) * 2) / KeyboardLayout.TotalWidth;
            float gap = Math.Max(1f, unit * 0.03f);

            List<KeyCap> caps = KeyboardLayout.Create();
            KeyLabelFontSet set = KeyLabel.CreateSet(unit, caps);
            KeyLabelFontSet singleSet = KeyLabel.CreateSingleSet(unit, set);
            try
            {
                for (int i = 0; i < caps.Count; i++)
                {
                    KeyCap cap = caps[i];
                    if (string.IsNullOrEmpty(cap.Label)) continue;

                    // Every cap is measured with its own width: 2u keys (Backspace,
                    // Enter) and 1.25/1.75u keys have much more room than a letter.
                    int width = (int)(cap.Width * unit - gap * 2f) + 2;
                    float faceHeight = cap.Height * unit - gap * 2f;
                    float depth = Math.Min(faceHeight * 0.10f, Math.Max(1.5f, unit * 0.06f));
                    float topHeight = faceHeight - depth;

                    KeyLabelFontSet capSet = KeyLabel.IsSingleChar(cap.Label) ? singleSet : set;
                    KeyLabelPlan plan = KeyLabel.Plan(cap, width, topHeight,
                        capSet.Label, capSet.Small, capSet.Tiny);
                    bool bad = plan.Kind == KeyLabelKind.Truncated;
                    if (!bad && plan.Kind == KeyLabelKind.TwoLines)
                    {
                        if (Theme.Measure(plan.First, plan.FirstFont).Width > width) bad = true;
                        if (Theme.Measure(plan.Second, plan.SecondFont).Width > width) bad = true;
                    }
                    if (bad) problems.Add(cap.Label);
                }
            }
            finally
            {
                set.Dispose();
                singleSet.Dispose();
            }
            return problems;
        }

        /// <summary>
        /// Runs the action-name fit for every cap of the board at one page width.
        /// The name must be drawn (full or ellipsised) inside the cap whenever a
        /// legible face fits; with <paramref name="require"/> the caller asserts
        /// that every single key, including wide and double-height ones, can show
        /// it. Nothing here needs a window, so the sweep is cheap.
        /// </summary>
        public static List<string> ActionProblems(int pageWidth, string action, bool require)
        {
            List<string> problems = new List<string>();
            float unit = Math.Max(4f, pageWidth - Theme.S(2) * 2) / KeyboardLayout.TotalWidth;
            float gap = Math.Max(1f, unit * 0.03f);

            Font[] actionFonts = null;
            int[] actionLines = null;
            List<KeyCap> caps = KeyboardLayout.Create();
            KeyLabelFontSet set = KeyLabel.CreateSet(unit, caps);
            KeyLabelFontSet singleSet = KeyLabel.CreateSingleSet(unit, set);
            KeyActionText.BuildLadder(unit, out actionFonts, out actionLines);
            try
            {
                for (int i = 0; i < caps.Count; i++)
                {
                    KeyCap cap = caps[i];
                    string name = string.IsNullOrEmpty(cap.Label) ? "Space" : cap.Label;
                    int width = (int)(cap.Width * unit - gap * 2f) + 2;
                    float faceHeight = cap.Height * unit - gap * 2f;
                    float depth = Math.Min(faceHeight * 0.10f, Math.Max(1.5f, unit * 0.06f));
                    float topHeight = faceHeight - depth;

                    KeyLabelFontSet capSet = KeyLabel.IsSingleChar(cap.Label) ? singleSet : set;
                    KeyActionLayout layout = KeyActionText.Layout(cap, width, topHeight, unit,
                        capSet.Label, capSet.Small, capSet.Tiny, actionFonts, actionLines, action);
                    if (!layout.HasAction)
                    {
                        if (require) problems.Add(name + ":missing");
                        continue;
                    }
                    if (layout.Height > (int)Math.Floor(topHeight))
                        problems.Add(name + ":tall");
                    if (layout.ActionFont.Size < KeyActionText.MinEm - 0.01f)
                        problems.Add(name + ":tiny");
                    if (Theme.Measure(layout.ActionText, layout.ActionFont).Width
                        > KeyActionText.TextWidth(width))
                        problems.Add(name + ":wide");
                    for (int r = 0; r < layout.RowText.Length; r++)
                    {
                        if (Theme.Measure(layout.RowText[r], layout.RowFont[r]).Width > width)
                            problems.Add(name + ":label");
                    }
                }
            }
            finally
            {
                set.Dispose();
                singleSet.Dispose();
                if (actionFonts != null)
                    for (int i = 0; i < actionFonts.Length; i++) actionFonts[i].Dispose();
            }
            return problems;
        }
    }

    /// <summary>
    /// Section header of the keyboard: title, current filter and the
    /// expand/collapse chevron. The whole strip is the click target, and the
    /// chevron is rotated from the animation progress so it turns while the
    /// board folds away.
    /// </summary>
    internal sealed class MKeyboardHeader : Control
    {
        private const string TitleText = "键盘";

        private bool _hover;
        private bool _pressed;
        private float _chevron = 1f;
        private string _summary = "";

        public event EventHandler Toggled;

        public MKeyboardHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                ControlStyles.SupportsTransparentBackColor, true);
            // Raise Click from our own press/release pair below. Control's default
            // click path drops the second press of a fast double-click, which made
            // this header feel unresponsive when toggling quickly.
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            Height = Theme.S(28);
        }

        /// <summary>Filter + count line, e.g. "Caps Lock + Alt · 20 条".</summary>
        public string Summary
        {
            get { return _summary; }
            set
            {
                _summary = value == null ? "" : value;
                Invalidate();
            }
        }

        /// <summary>1 = expanded (chevron up), 0 = collapsed (chevron down).</summary>
        public float ChevronProgress
        {
            get { return _chevron; }
            set { _chevron = value; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            if (_hover || _pressed)
            {
                Theme.FillRound(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
                    Theme.SF(Theme.RadiusControl), _pressed ? Theme.SurfacePressed : Theme.SurfaceHover);
            }

            TextRenderer.DrawText(g, TitleText, Theme.BodyStrong,
                new Rectangle(Theme.S(2), 0, Theme.S(60), Height), Theme.TextPrimary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix);

            int titleWidth = Theme.Measure(TitleText, Theme.BodyStrong).Width;
            if (_summary.Length > 0)
            {
                int left = Theme.S(2) + titleWidth + Theme.S(10);
                int width = Math.Max(1, Width - left - Theme.S(28));
                TextRenderer.DrawText(g, _summary, Theme.Caption,
                    new Rectangle(left, 0, width, Height), Theme.TextTertiary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                    TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            DrawChevron(g);
        }

        private void DrawChevron(Graphics g)
        {
            float cx = Width - Theme.S(14);
            float cy = Height / 2f;
            float half = Theme.SF(4f);
            float rise = Theme.SF(2.4f);

            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(180f * _chevron);
            using (Pen pen = new Pen((_hover || _pressed) ? Theme.TextPrimary : Theme.TextSecondary, Theme.SF(1.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, -half, -rise, 0f, rise);
                g.DrawLine(pen, 0f, rise, half, -rise);
            }
            g.Restore(state);
        }

        protected override void OnClick(EventArgs e)
        {
            Focus();
            EventHandler handler = Toggled;
            if (handler != null) handler(this, EventArgs.Empty);
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                EventHandler handler = Toggled;
                if (handler != null) handler(this, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Own every left press, including the second click of a fast double-click.
            // The animated fold stays reversible, so no click is swallowed mid-flight.
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Focus();
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool fire = _pressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location);
            _pressed = false;
            Invalidate();
            if (fire) OnClick(EventArgs.Empty);
            base.OnMouseUp(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    /// <summary>
    /// Owner-drawn keyboard. Keys with a mapping in the current filter are filled
    /// with the accent colour; the five modifier keys are clickable toggles and
    /// show a diagonal mask when active, so "this key has shortcuts" and "this
    /// modifier is part of the filter" never look the same. Nothing is drawn in a
    /// child window, so the whole board is one paint pass.
    /// </summary>
    internal sealed class MKeyboardView : Control
    {
        // A little more breathing room between caps; with the unified 8 px
        // corners this is what separates soft keycaps from touching tiles.
        private const float KeyGapUnit = 0.055f;

        // Geometry of the raised keyboard card. The header lives inside the card
        // (as it does on the mouse card), so the caps get a calm inset on every
        // side instead of touching the top border. All values are logical px and
        // scale with the theme DPI.
        internal const int CardPaddingXLogical = 20;
        internal const int CardPaddingTopLogical = 10;
        internal const int CardHeaderHeightLogical = 28;
        internal const int CardHeaderGapLogical = 9;
        internal const int CardPaddingBottomLogical = 18;
        internal const int CollapsedBottomLogical = 14;

        internal static int CardPaddingX { get { return Theme.S(CardPaddingXLogical); } }
        internal static int CardPaddingTop { get { return Theme.S(CardPaddingTopLogical); } }
        internal static int CardHeaderHeight { get { return Theme.S(CardHeaderHeightLogical); } }
        internal static int CardContentTop { get { return Theme.S(CardPaddingTopLogical + CardHeaderHeightLogical + CardHeaderGapLogical); } }
        internal static int CardPaddingBottom { get { return Theme.S(CardPaddingBottomLogical); } }
        internal static int CollapsedCardHeight { get { return Theme.S(CardPaddingTopLogical + CardHeaderHeightLogical + CollapsedBottomLogical); } }

        private readonly List<KeyCap> _caps = KeyboardLayout.Create();
        private float _revealHeight = float.MaxValue;
        private float _layoutHeight = -1f;
        private float _verticalOffset;
        private float _foldEnergy;
        private float _foldVeil;
        private bool _foldInteractive = true;
        // A completed resting frame used only while the fold spring is moving.
        // Rendering every cap's text is the expensive part; the fold changes the
        // clip and a small vertical offset, so slide the cached frame instead.
        private Bitmap _foldSnapshot;
        private float _foldSnapshotOffset;
        private int _foldRenderHeight;
        private readonly List<KeyMapping> _mappings = new List<KeyMapping>();
        private Timer _favoriteTimer;
        private bool _altHeld;
        private int _favoritePending = -1;
        private int _favoriteBurstIndex = -1;
        private int _favoriteBurstStart;
        private readonly int[] _capCounts;      // exact matches under the selected chord
        private readonly int[] _capAllCounts;   // every mapping on the key, any chord
        private readonly int[] _capEnabled;     // exact matches that are enabled
        private readonly string[] _capActions;
        private readonly bool[] _capDisabled;   // exact matches exist, none enabled
        private readonly KeyActionLayout[] _capLayouts;
        private readonly RectangleF[] _rects;
        private KeyLabelFontSet _labelSet;
        private KeyLabelFontSet _singleLabelSet;
        private Font _countFont;
        private Font[] _actionFonts;
        private int[] _actionLines;
        private float _fontUnit = -1f;
        private float _layoutUnit = -1f;
        private bool _layoutsDirty = true;

        private float _unit = 1f;
        private float _originX;
        private float _originY;
        private bool _capsFilter;
        private bool _ctrlFilter;
        private bool _altFilter;
        private bool _shiftFilter;
        private bool _winFilter;
        private int _hover = -1;
        private int _selected = -1;
        private readonly HashSet<int> _selectedSet = new HashSet<int>();
        private int _lastClickIndex = -1;
        private int _lastClickTick;

        // A double-click is a fast gesture: the Windows window is far too generous
        // for a cap that opens an editor, so activation only accepts a pair this
        // quick. The click toggle uses the same window.
        private const int QuickDoubleClickMs = 300;

        // Dragging a used main key inside a chord moves its shortcuts onto the
        // key it is dropped on. The drag only arms on a key that actually carries
        // shortcuts, so an empty key still behaves exactly like a plain click.
        private const int DragThreshold = 4;
        private bool _dragArmed;
        private bool _dragActive;
        private int _dragFrom = -1;
        private int _dragTo = -1;
        private Point _dragStart;
        private PointF _dragPoint;
        private PointF _dragRender;
        // Only the band the ghost covered last frame is repainted, so the rest of
        // the board never re-renders while the pointer moves.
        private Rectangle _dragDirty;
        private bool _dragDirtyValid;
        private PointF _dragGrab;
        // Key of the mouse zone the pointer is over while dragging to the mouse
        // card; -1 when the drop target is on the board itself. The key itself is
        // kept separately: a mouse zone has no cap index, so the index alone used
        // to throw the drop target away and the drop never happened.
        private int _externalDrop = -1;
        private Keys _externalDropKey = Keys.None;
        // A card dragged from the mouse zone onto the board: the board draws the
        // lifted card because a control cannot paint outside its own bounds.
        private bool _externalDragActive;
        private PointF[] _externalShape;
        private string _externalAction = "";
        private Rectangle _externalText = Rectangle.Empty;
        private float _externalFontSize;
        private Point _externalPoint;

        public event EventHandler SelectionChanged;
        public event EventHandler KeyActivated;
        public event EventHandler KeyContextRequested;
        public event Action<Keys> FavoriteToggleRequested;
        public event Action<KeyModifier> ModifierToggleRequested;
        /// <summary>Raised when a main key is dropped on another main key.</summary>
        public event Action<Keys, Keys> KeyDragDropped;
        /// <summary>Raised when a main key is dropped on a mouse zone.</summary>
        public event Action<Keys, Keys> KeyDragDroppedExternal;
        /// <summary>Tells the page which zone the pointer is over (Keys.None = none).</summary>
        public event Action<Keys> ExternalTargetChanged;
        /// <summary>Raised on every drag move: the lifted card in screen space, the pointer and whether it left the board.</summary>
        public event Action<DragGhostCard, Point, bool> DragPointerMoved;
        /// <summary>Raised when a drag ends, so the other surface can drop its card.</summary>
        public event Action DragFinished;
        /// <summary>Screen point to the mouse zone under it; null when no pad exists.</summary>
        public Func<Point, Keys> ExternalDropTarget;

        /// <summary>True while a key is following the pointer.</summary>
        internal bool IsDragging { get { return _dragActive; } }

        public MKeyboardView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.Opaque |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            // Surface is also the transparency backdrop for the embedded header.
            BackColor = Theme.Surface;
            // The board is pointer-driven: it no longer takes keyboard focus, so a
            // stray keystroke cannot be swallowed by a key cap.
            TabStop = false;
            Cursor = Cursors.Default;

            _capCounts = new int[_caps.Count];
            _capAllCounts = new int[_caps.Count];
            _capEnabled = new int[_caps.Count];
            _capActions = new string[_caps.Count];
            _capDisabled = new bool[_caps.Count];
            _capLayouts = new KeyActionLayout[_caps.Count];
            _rects = new RectangleF[_caps.Count];
            _favoriteTimer = new Timer();
            _favoriteTimer.Interval = 30;
            _favoriteTimer.Tick += delegate { OnFavoriteTimerTick(); };
            _favoriteTimer.Start();
        }

        /// <summary>Read-only view of the layout, used by the self-test.</summary>
        public IList<KeyCap> Caps
        {
            get { return _caps; }
        }

        /// <summary>
        /// Full board height used for key geometry while the control window is
        /// shortened to the visible slice during a collapse/expand animation.
        /// Negative means use the control height (the normal, fully visible case).
        /// </summary>
        internal float LayoutHeight
        {
            get { return _layoutHeight; }
            set
            {
                if (Math.Abs(_layoutHeight - value) < 0.01f) return;
                _layoutHeight = value;
                _layoutsDirty = true;
                if (_foldSnapshot != null && Math.Abs(_foldSnapshot.Height - value) > 0.5f)
                    DropFoldSnapshot();
                Invalidate();
            }
        }

        /// <summary>
        /// Optional vertical board shift, kept for drag/ghost geometry probes.
        /// The card fold itself reveals rows from the top down at a fixed origin,
        /// so keys never peek through beneath the embedded header.
        /// </summary>
        internal float VerticalOffset
        {
            get { return _verticalOffset; }
            set
            {
                if (Math.Abs(_verticalOffset - value) < 0.01f) return;
                _verticalOffset = value;
                Invalidate();
            }
        }

        /// <summary>
        /// Height of the visible slice while the page animates the keyboard.
        /// A cap whose 3D bottom edge falls below this line drops its shadow, so
        /// the clip never exposes a dark horizontal cut through the key row.
        /// </summary>
        /// <summary>0..1 motion energy used only for the faint accent edge while folding.</summary>
        internal float FoldEnergy
        {
            get { return _foldEnergy; }
            set
            {
                float next = value < 0f ? 0f : (value > 1f ? 1f : value);
                if (next == 0f)
                {
                    if (_foldEnergy == 0f) return;
                    _foldEnergy = 0f;
                    Invalidate();
                    return;
                }
                if (Math.Abs(_foldEnergy - next) < 0.002f) return;
                _foldEnergy = next;
                Invalidate();
            }
        }

        /// <summary>Strength of the soft bottom-edge dissolve while rows are being revealed.</summary>
        internal float FoldVeil
        {
            get { return _foldVeil; }
            set
            {
                float next = value < 0f ? 0f : (value > 1f ? 1f : value);
                if (next == 0f)
                {
                    if (_foldVeil == 0f) return;
                    _foldVeil = 0f;
                    Invalidate();
                    return;
                }
                if (Math.Abs(_foldVeil - next) < 0.002f) return;
                _foldVeil = next;
                Invalidate();
            }
        }

        /// <summary>False while a fold transition is in flight; the header stays usable for reversal.</summary>
        internal bool FoldInteractive
        {
            get { return _foldInteractive; }
            set
            {
                if (_foldInteractive == value) return;
                _foldInteractive = value;
                if (!value)
                {
                    _hover = -1;
                    _altHeld = false;
                }
                UpdatePointerCursor();
                Invalidate();
            }
        }

        internal float RevealHeight
        {
            get { return _revealHeight; }
            set
            {
                if (Math.Abs(_revealHeight - value) < 0.01f) return;
                _revealHeight = value;
                Invalidate();
            }
        }


        /// <summary>
        /// Captures the complete expanded keyboard once before a fold begins.
        /// The spring then only blits/clips this bitmap instead of rerendering
        /// every cap label on every frame. Works from either endpoint.
        /// </summary>
        internal void BeginFoldTransition()
        {
            if (_foldSnapshot != null || Width <= 2 || Height <= 2) return;
            int fullHeight = Math.Max(Height, (int)Math.Ceiling(_layoutHeight > 0f ? _layoutHeight : Height));
            Bitmap snapshot = null;
            float savedOffset = _verticalOffset;
            float savedReveal = _revealHeight;
            float savedEnergy = _foldEnergy;
            float savedVeil = _foldVeil;
            bool savedInteractive = _foldInteractive;
            float savedLayout = _layoutHeight;
            int savedHover = _hover;
            bool savedAlt = _altHeld;
            int savedPending = _favoritePending;
            int savedBurst = _favoriteBurstIndex;
            try
            {
                // A GDI+ bitmap makes TextRenderer fall back to grayscale AA.
                // Capture through a real GDI surface so the cached labels keep
                // the live control's ClearType weight and sharpness.
                snapshot = FoldCaptureSurface.Capture(Width, fullHeight, delegate(Graphics g)
                {
                    _foldRenderHeight = fullHeight;
                    _layoutHeight = fullHeight;
                    _verticalOffset = 0f;
                    _revealHeight = fullHeight;
                    _foldEnergy = 0f;
                    _foldVeil = 0f;
                    _foldInteractive = true;
                    _hover = -1;
                    _altHeld = false;
                    _favoritePending = -1;
                    _favoriteBurstIndex = -1;
                    OnPaint(new PaintEventArgs(g, new Rectangle(0, 0, Width, fullHeight)));
                });
                if (snapshot == null) return;
                _foldSnapshot = snapshot;
                _foldSnapshotOffset = 0f;
                snapshot = null;
            }
            catch { }
            finally
            {
                _foldRenderHeight = 0;
                _layoutHeight = savedLayout;
                _verticalOffset = savedOffset;
                _revealHeight = savedReveal;
                _foldEnergy = savedEnergy;
                _foldVeil = savedVeil;
                _foldInteractive = savedInteractive;
                _hover = savedHover;
                _altHeld = savedAlt;
                _favoritePending = savedPending;
                _favoriteBurstIndex = savedBurst;
                if (snapshot != null) snapshot.Dispose();
            }
        }

        /// <summary>Drops the fold snapshot and repaints the real, interactive frame.</summary>
        internal void EndFoldTransition()
        {
            if (_foldSnapshot == null) return;
            DropFoldSnapshot();
            if (IsHandleCreated) Invalidate();
        }

        private void DropFoldSnapshot()
        {
            if (_foldSnapshot != null) _foldSnapshot.Dispose();
            _foldSnapshot = null;
            _foldSnapshotOffset = 0f;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // A horizontal resize invalidates the snapshot's whole coordinate
            // system. Height-only changes are the fold itself and must keep it.
            if (_foldSnapshot != null && _foldSnapshot.Width != Width) DropFoldSnapshot();
        }

        public Keys SelectedKey
        {
            get { return _selected < 0 ? Keys.None : _caps[_selected].Code; }
        }

        /// <summary>Every highlighted main key, in board order.</summary>
        public IList<Keys> SelectedKeys
        {
            get
            {
                List<Keys> keys = new List<Keys>();
                for (int i = 0; i < _caps.Count; i++)
                {
                    if (_selectedSet.Contains(i)) keys.Add(_caps[i].Code);
                }
                return keys;
            }
        }

        public bool IsMultiSelection
        {
            get { return _selectedSet.Count > 1; }
        }

        public bool HasSelection
        {
            get
            {
                return KeyboardFilter.HasSelection(_capsFilter, _ctrlFilter, _altFilter,
                    _shiftFilter, _winFilter);
            }
        }

        /// <summary>Keys the current mode highlights: counts in the neutral view, matches otherwise.</summary>
        public int MarkedKeyCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _capCounts.Length; i++)
                    if ((HasSelection ? _capCounts[i] : _capAllCounts[i]) > 0) count++;
                return count;
            }
        }

        /// <summary>Keys whose matching shortcuts all exist but are disabled.</summary>
        public int DisabledKeyCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _capDisabled.Length; i++)
                    if (_capDisabled[i]) count++;
                return count;
            }
        }

        /// <summary>Number of shortcuts bound to a key over all chords (the neutral count).</summary>
        public int ActionCount(Keys key)
        {
            int index = IndexOfKey(key);
            return index < 0 ? 0 : _capAllCounts[index];
        }

        /// <summary>True when the key carries a planned action name in the current mode.</summary>
        public bool HasActionOn(Keys key)
        {
            ComputeLayout();
            EnsureFonts();
            EnsureLayouts();
            int index = IndexOfKey(key);
            return index >= 0 && _capLayouts[index] != null && _capLayouts[index].HasAction;
        }

        private int IndexOfKey(Keys key)
        {
            if (key == Keys.None) return -1;
            for (int i = 0; i < _caps.Count; i++)
            {
                if (_caps[i].Modifier != KeyModifier.None) continue;
                if (_caps[i].Covers(key)) return i;
            }
            return -1;
        }

        public void SetMappings(IList<KeyMapping> mappings)
        {
            _mappings.Clear();
            if (mappings != null) _mappings.AddRange(mappings);
            Recompute();
            Invalidate();
        }

        /// <summary>
        /// True only while this main key is marked by the selected exact chord and
        /// that chord owns a favourite shortcut record. The neutral board shows no
        /// stars because it does not represent one particular combination.
        /// </summary>
        private bool IsFavoriteIndex(int index)
        {
            if (index < 0 || index >= _caps.Count || !HasSelection) return false;
            if (_caps[index].Modifier != KeyModifier.None) return false;
            return FavoriteKeys.HasFavoriteOnChord(_mappings, _caps[index].Code,
                _capsFilter, _ctrlFilter, _altFilter, _shiftFilter, _winFilter);
        }

        private bool CanFavoriteIndex(int index)
        {
            if (index < 0 || index >= _caps.Count || !HasSelection) return false;
            if (_caps[index].Modifier != KeyModifier.None) return false;
            List<KeyMapping> eligible = FavoriteKeys.EligibleOnChord(_mappings, _caps[index].Code,
                _capsFilter, _ctrlFilter, _altFilter, _shiftFilter, _winFilter);
            return eligible.Count > 0;
        }

        private void UpdatePointerCursor()
        {
            if (_dragActive) { Cursor = Cursors.SizeAll; return; }
            int hot = _favoritePending >= 0 ? _favoritePending : _hover;
            if (_altHeld && CanFavoriteIndex(hot)) Cursor = FavoriteVisual.SparkleCursor;
            else Cursor = hot >= 0 ? Cursors.Hand : Cursors.Default;
        }

        private void OnFavoriteTimerTick()
        {
            if (IsDisposed) return;
            bool alt = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
            bool changed = false;
            if (alt != _altHeld)
            {
                _altHeld = alt;
                if (!alt && _favoritePending >= 0)
                {
                    _favoritePending = -1;
                    if (Capture) Capture = false;
                }
                changed = true;
            }
            if (_favoriteBurstIndex >= 0)
            {
                int elapsed = unchecked(Environment.TickCount - _favoriteBurstStart);
                if (elapsed < 0 || elapsed >= 190) _favoriteBurstIndex = -1;
                Invalidate();
                changed = false;
            }
            if (changed)
            {
                UpdatePointerCursor();
                Invalidate();
            }
        }

        public void SetFilter(bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            if (_capsFilter == caps && _ctrlFilter == ctrl && _altFilter == alt
                && _shiftFilter == shift && _winFilter == win) return;
            _capsFilter = caps;
            _ctrlFilter = ctrl;
            _altFilter = alt;
            _shiftFilter = shift;
            _winFilter = win;
            Recompute();
            Invalidate();
        }

        /// <summary>Highlights one key; Keys.None clears the highlight.</summary>
        public void SetSelectedKey(Keys key)
        {
            int index = IndexOfKey(key);
            bool same = index < 0
                ? _selectedSet.Count == 0 && _selected < 0
                : _selectedSet.Count == 1 && _selectedSet.Contains(index) && _selected == index;
            if (same) return;
            _selectedSet.Clear();
            _selected = index;
            if (index >= 0) _selectedSet.Add(index);
            Invalidate();
        }

        /// <summary>Highlights a whole set of keys; external state changes do not raise SelectionChanged.</summary>
        public void SetSelectedKeys(IList<Keys> keys)
        {
            HashSet<int> next = new HashSet<int>();
            int lead = -1;
            if (keys != null)
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    int index = IndexOfKey(keys[i]);
                    if (index < 0) continue;
                    if (next.Add(index) && lead < 0) lead = index;
                }
            }
            bool same = next.Count == _selectedSet.Count && lead == _selected;
            if (same)
            {
                foreach (int index in next)
                {
                    if (!_selectedSet.Contains(index)) { same = false; break; }
                }
            }
            if (same) return;
            _selectedSet.Clear();
            foreach (int index in next) _selectedSet.Add(index);
            _selected = lead;
            Invalidate();
        }

        public void ClearSelection()
        {
            if (_selectedSet.Count == 0 && _selected < 0) return;
            _selectedSet.Clear();
            _selected = -1;
            Invalidate();
            RaiseSelectionChanged();
        }

        private void Recompute()
        {
            for (int i = 0; i < _capCounts.Length; i++)
            {
                _capCounts[i] = 0;
                _capAllCounts[i] = 0;
                _capEnabled[i] = 0;
                _capActions[i] = null;
                _capDisabled[i] = false;
            }

            for (int m = 0; m < _mappings.Count; m++)
            {
                KeyMapping mapping = _mappings[m];
                if (mapping == null) continue;
                Keys code = (Keys)(mapping.Key & (int)Keys.KeyCode);
                int index = IndexOfKey(code);
                if (index < 0) continue;

                // Every chord feeds the neutral count; only the exact chord feeds
                // the filtered view and its enabled / disabled state.
                _capAllCounts[index]++;
                if (!KeyboardFilter.Exact(mapping, _capsFilter, _ctrlFilter, _altFilter,
                    _shiftFilter, _winFilter)) continue;

                _capCounts[index]++;
                if (mapping.Enabled)
                {
                    if (_capEnabled[index] == 0) _capActions[index] = mapping.ActionText;
                    _capEnabled[index]++;
                }
                else if (_capEnabled[index] == 0 && _capActions[index] == null)
                {
                    // Kept only as a fallback: an enabled duplicate wins the name.
                    _capActions[index] = mapping.ActionText;
                }
            }

            for (int i = 0; i < _capDisabled.Length; i++)
                _capDisabled[i] = _capCounts[i] > 0 && _capEnabled[i] == 0;

            _layoutsDirty = true;
        }

        private bool IsModifierSelected(KeyModifier modifier)
        {
            switch (modifier)
            {
                case KeyModifier.Caps: return _capsFilter;
                case KeyModifier.Ctrl: return _ctrlFilter;
                case KeyModifier.Alt: return _altFilter;
                case KeyModifier.Shift: return _shiftFilter;
                case KeyModifier.Win: return _winFilter;
            }
            return false;
        }

        private void RaiseSelectionChanged()
        {
            EventHandler handler = SelectionChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        // ---- geometry ------------------------------------------------------
        private void ComputeLayout()
        {
            int padX = CardPaddingX;
            int contentTop = CardContentTop;
            int padBottom = CardPaddingBottom;
            float layoutHeight = _layoutHeight > 0f ? _layoutHeight : Height;
            float availableWidth = Math.Max(1f, Width - padX * 2);
            float availableHeight = Math.Max(1f, layoutHeight - contentTop - padBottom);
            float previous = _unit;
            _unit = Math.Min(availableWidth / KeyboardLayout.TotalWidth,
                availableHeight / KeyboardLayout.TotalHeight);
            if (_unit <= 0.1f) _unit = 0.1f;
            if (Math.Abs(previous - _unit) > 0.0001f) _layoutsDirty = true;
            _originX = padX + (availableWidth - _unit * KeyboardLayout.TotalWidth) / 2f;
            _originY = contentTop + (availableHeight - _unit * KeyboardLayout.TotalHeight) / 2f
                + _verticalOffset;

            for (int i = 0; i < _caps.Count; i++)
            {
                KeyCap cap = _caps[i];
                _rects[i] = new RectangleF(_originX + cap.X * _unit, _originY + cap.Y * _unit,
                    cap.Width * _unit, cap.Height * _unit);
            }
        }

        /// <summary>Top face of a cap: what is left after the 3D depth and the gaps.</summary>
        private RectangleF TopFace(int index)
        {
            RectangleF cell = _rects[index];
            float gap = Math.Max(1f, _unit * KeyGapUnit);
            float faceWidth = cell.Width - gap * 2f;
            float faceHeight = cell.Height - gap * 2f;
            float depth = Math.Min(faceHeight * 0.10f, Math.Max(1.5f, _unit * 0.06f));
            return new RectangleF(cell.X + gap, cell.Y + gap, faceWidth, faceHeight - depth);
        }

        private int IndexAt(Point point)
        {
            if (!_foldInteractive) return -1;
            ComputeLayout();
            // The header and the inset frame are not part of the key hit target.
            // During folding this also keeps partially revealed caps from taking
            // clicks under the still-visible header.
            if (point.Y < CardContentTop || point.Y >= Height - CardPaddingBottom) return -1;
            for (int i = 0; i < _rects.Length; i++)
            {
                if (_rects[i].Contains(point.X, point.Y)) return i;
            }
            return -1;
        }

        // ---- painting ------------------------------------------------------
        /// <summary>
        /// Fast fold frame: the expensive cap/text layer is a snapshot, so only
        /// background, clipped translation, the moving veil and border are drawn.
        /// </summary>
        private void PaintFoldSnapshot(Graphics g)
        {
            int height = Height;
            g.Clear(Theme.Background);
            if (Width <= 2 || height <= 2) return;
            RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, height - 1f);
            float cardRadius = Theme.SF(Theme.RadiusCard);
            Theme.FillRound(g, card, cardRadius, Theme.Surface);
            int contentTop = Math.Max(0, Math.Min(height, CardContentTop));
            int contentBottom = Math.Max(contentTop, height - CardPaddingBottom);
            int shift = (int)Math.Round(_verticalOffset - _foldSnapshotOffset);
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(new RectangleF(0, contentTop, Width,
                    Math.Max(0, contentBottom - contentTop)), CombineMode.Intersect);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (shift != 0) g.TranslateTransform(0f, shift);
                g.DrawImage(_foldSnapshot, 0f, 0f, _foldSnapshot.Width, _foldSnapshot.Height);
            }
            finally { g.Restore(state); }

            int visibleBand = contentBottom - contentTop;
            if (_foldVeil > 0.001f && visibleBand > 0)
            {
                float fade = Math.Min(Theme.SF(34f), visibleBand);
                float bandTop = contentBottom - fade;
                using (LinearGradientBrush dissolve = new LinearGradientBrush(
                    new PointF(0f, bandTop), new PointF(0f, contentBottom),
                    Color.FromArgb(0, Theme.Surface),
                    Color.FromArgb((int)Math.Round(255f * _foldVeil), Theme.Surface)))
                    g.FillRectangle(dissolve, 0f, bandTop, Width, fade);
            }
            Color edge = _foldEnergy > 0.001f
                ? Theme.Blend(Theme.Stroke, Theme.Accent, 0.35f * _foldEnergy) : Theme.Stroke;
            Theme.StrokeRound(g, card, cardRadius, edge, 1f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            if (_foldRenderHeight <= 0 && _foldSnapshot != null)
            {
                PaintFoldSnapshot(g);
                return;
            }
            int paintHeight = _foldRenderHeight > 0 ? _foldRenderHeight : Height;
            // The board is a raised surface in the approved palette, not a hole in
            // the canvas. Rounded corners let the deeper canvas show through at the
            // edges; the clipped host can still reveal a shorter slice while folding.
            g.Clear(Theme.Background);
            if (Width > 2 && paintHeight > 2)
            {
                RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, paintHeight - 1f);
                float cardRadius = Theme.SF(Theme.RadiusCard);
                Theme.FillRound(g, card, cardRadius, Theme.Surface);
                // The same faint tide-line energy as the mouse card; exactly
                // Theme.Stroke at rest, so the settled board is unchanged.
                Color edge = _foldEnergy > 0.001f
                    ? Theme.Blend(Theme.Stroke, Theme.Accent, 0.35f * _foldEnergy) : Theme.Stroke;
                Theme.StrokeRound(g, card, cardRadius, edge, 1f);
            }

            ComputeLayout();
            EnsureFonts();
            EnsureLayouts();
            // Keys (and lifted caps) are clipped to the content viewport below
            // the header. While folding, the card shrinks to its title row and
            // the board slides up behind this boundary rather than over the title.
            int contentTop = Math.Max(0, Math.Min(paintHeight, CardContentTop));
            int contentBottom = Math.Max(contentTop, paintHeight - CardPaddingBottom);
            // At rest the favourite glow, engaged ring and 190 ms sparkle burst
            // belong to the cap, but may reach a few logical pixels above its top
            // face. The top row sits right below the header, so clipping strictly at
            // contentTop used to slice the top rays of those stars on row 0. Let the
            // settled board paint into the header gap (down to the bottom of the
            // title text strip). While folding, keep the old boundary so keys never
            // spill up behind the title.
            int clipTop = contentTop;
            if (_foldInteractive && _foldVeil <= 0.001f && Math.Abs(_verticalOffset) < 0.01f)
                clipTop = Math.Max(0, Math.Min(contentTop, Theme.S(CardPaddingTopLogical + CardHeaderHeightLogical)));
            GraphicsState state = g.Save();
            g.SetClip(new RectangleF(0f, clipTop, Width, Math.Max(0, contentBottom - clipTop)), CombineMode.Intersect);
            try
            {
                // A partial invalidation (hover, selection, drag band) must not
                // execute the whole keyboard's GDI+ text and path work only to
                // have the clip discard it. Inflate for the favourite glow/rays.
                RectangleF cull = RectangleF.Intersect(e.ClipRectangle,
                    new RectangleF(0f, clipTop, Width, Math.Max(0, contentBottom - clipTop)));
                cull.Inflate(20f, 20f);
                for (int i = 0; i < _caps.Count; i++)
                {
                    if (_rects[i].IntersectsWith(cull)) DrawKey(g, i);
                }
                if (_dragActive) DrawDragOverlay(g);
                if (_externalDragActive) DrawExternalDragCard(g);

                // Tide-line veil: blend the row currently crossing the bottom
                // edge into the card surface. GDI text has no alpha of its own;
                // painting the keys first and veiling them with a surface-alpha
                // gradient dissolves whole shapes cleanly, including glyphs.
                // It exists only while folding and is exactly absent at rest.
                int visibleBand = contentBottom - contentTop;
                if (_foldVeil > 0.001f && visibleBand > 0)
                {
                    float fade = Math.Min(Theme.SF(34f), visibleBand);
                    float bandTop = contentBottom - fade;
                    using (LinearGradientBrush dissolve = new LinearGradientBrush(
                        new PointF(0f, bandTop), new PointF(0f, contentBottom),
                        Color.FromArgb(0, Theme.Surface),
                        Color.FromArgb((int)Math.Round(255f * _foldVeil), Theme.Surface)))
                        g.FillRectangle(dissolve, 0f, bandTop, Width, fade);
                }
            }
            finally { g.Restore(state); }
        }

        /// <summary>Drop target ring, dimmed source cap and the lifted card under the pointer.</summary>
        private void DrawDragOverlay(Graphics g)
        {
            if (_dragFrom < 0) return;

            if (_dragTo >= 0)
            {
                RectangleF target = TopFace(_dragTo);
                float radius = KeyVisual.CornerRadius(target.Height);
                Theme.FillRound(g, target, radius, Theme.Alpha(Theme.Accent, 42));
                Theme.StrokeRound(g, new RectangleF(target.X + 0.5f, target.Y + 0.5f,
                    Math.Max(0.5f, target.Width - 1f), Math.Max(0.5f, target.Height - 1f)),
                    Math.Max(0.5f, radius - 1.5f), Theme.Accent, 2f);
            }

            // The source stays faintly visible so the user keeps track of where the
            // shortcuts came from while the card itself travels with the pointer.
            RectangleF source = TopFace(_dragFrom);
            float sourceRadius = KeyVisual.CornerRadius(source.Height);
            Theme.FillRound(g, source, sourceRadius, Theme.Alpha(Theme.Background, 170));

            // When the card is dragged past the board edge it is clipped anyway;
            // the surface under the pointer takes over the visual there.
            if (!ClientRectangle.Contains(Point.Round(_dragRender))) return;

            DrawGhostFace(g, DragGhostRect());
        }

        /// <summary>
        /// The lifted cap itself, not a wider panel: same face, same corner radius.
        /// Only the key symbol is dropped; the action line keeps the size and
        /// position it has on the board.
        /// </summary>
        private void DrawGhostFace(Graphics g, RectangleF ghost)
        {
            float ghostRadius = KeyVisual.CornerRadius(ghost.Height);

            Theme.FillRound(g, new RectangleF(ghost.X + 1f, ghost.Y + 3f, ghost.Width, ghost.Height),
                ghostRadius, Theme.Alpha(Color.Black, Theme.IsDark ? 90 : 30));
            Theme.FillRound(g, ghost, ghostRadius, Theme.IsDark ? Theme.SurfaceAlt : Theme.Surface);
            Theme.StrokeRound(g, new RectangleF(ghost.X + 0.5f, ghost.Y + 0.5f,
                Math.Max(0.5f, ghost.Width - 1f), Math.Max(0.5f, ghost.Height - 1f)),
                ghostRadius, Theme.Accent, 2f);

            KeyActionLayout layout = _capLayouts[_dragFrom];
            if (layout != null && layout.HasAction)
                DrawActionKey(g, _caps[_dragFrom], ghost, Theme.Accent, layout, true);
        }

        /// <summary>
        /// The lifted card of one cap: its face plus the action line where the board
        /// paints it. The key name is the only thing the card drops. The face is the
        /// raw grab position — the surface showing the card clamps it to its own
        /// edge, so the card stays under the pointer until an edge is reached.
        /// </summary>
        private DragGhostCard GhostCardFor(int index)
        {
            RectangleF face = DragGhostFace();
            // The card is handed over in screen space; the surface that shows it
            // converts back to its own client area.
            Point origin = PointToScreen(Point.Empty);
            RectangleF outer = new RectangleF(face.X + origin.X, face.Y + origin.Y,
                face.Width, face.Height);
            DragGhostCard card = new DragGhostCard();
            card.Shape = new[]
            {
                new PointF(outer.Left, outer.Top), new PointF(outer.Right, outer.Top),
                new PointF(outer.Right, outer.Bottom), new PointF(outer.Left, outer.Bottom)
            };
            KeyActionLayout layout = index >= 0 && index < _capLayouts.Length
                ? _capLayouts[index] : null;
            if (layout != null && layout.HasAction)
            {
                card.Action = layout.ActionText ?? "";
                card.FontSize = layout.ActionFont == null ? 0f : layout.ActionFont.Size;
                card.Text = KeyVisual.ActionRowRect(outer, layout);
            }
            return card;
        }

        /// <summary>Lifted card for a mouse zone dragged over the board.</summary>
        private void DrawExternalDragCard(Graphics g)
        {
            if (_externalShape == null) return;
            KeyVisual.DrawGhost(g, _externalShape, _externalAction, _externalText,
                _externalFontSize);
        }

        /// <summary>
        /// The lifted card is the source cap's face, unchanged in size and shape; it
        /// follows the pointer with the grab offset taken inside that face. This is
        /// the raw position: the surface painting it clamps it to its own edge.
        /// </summary>
        private RectangleF DragGhostFace()
        {
            RectangleF face = TopFace(_dragFrom);
            return new RectangleF(_dragRender.X - _dragGrab.X, _dragRender.Y - _dragGrab.Y,
                face.Width, face.Height);
        }

        /// <summary>The face clamped to the board: the card never hangs over its edge.</summary>
        private RectangleF DragGhostRect()
        {
            RectangleF face = DragGhostFace();
            // Keep the lifted key inside the padded content area, clear of the
            // embedded header and the rounded frame, just like the mouse card.
            float left = CardPaddingX;
            float top = CardContentTop;
            int paneW = Math.Max(1, (int)Math.Round(Width - left * 2));
            int paneH = Math.Max(1, (int)Math.Round(Height - top - CardPaddingBottom));
            PointF local = GhostPlacement.Clamp(new PointF(face.X - left, face.Y - top),
                face.Size, new Size(paneW, paneH));
            return new RectangleF(local.X + left, local.Y + top, face.Width, face.Height);
        }

        /// <summary>
        /// Fonts are pixel-sized and follow the key size, so they have to be
        /// rebuilt whenever the board is resized (which also covers DPI changes).
        /// </summary>
        private void EnsureFonts()
        {
            if (_labelSet != null && Math.Abs(_fontUnit - _unit) < 0.4f) return;
            _fontUnit = _unit;
            if (_labelSet != null) _labelSet.Dispose();
            if (_singleLabelSet != null) _singleLabelSet.Dispose();
            if (_countFont != null) _countFont.Dispose();
            DisposeActionFonts();
            _labelSet = KeyLabel.CreateSet(_unit, _caps);
            _singleLabelSet = KeyLabel.CreateSingleSet(_unit, _labelSet);
            // One badge font/rendering rule is shared with the mouse card.
            _countFont = KeyVisual.CreateBadgeFont(_unit);
            KeyActionText.BuildLadder(_unit, out _actionFonts, out _actionLines);
            _layoutsDirty = true;
        }

        /// <summary>
        /// Fits the action name of every cap once per size or data change. Working
        /// from the real cap rectangles means wide keys, 1u letters and the numpad's
        /// double-height keys are all handled by the same rule.
        /// </summary>
        private void EnsureLayouts()
        {
            if (!_layoutsDirty && Math.Abs(_layoutUnit - _unit) < 0.01f) return;
            _layoutUnit = _unit;
            _layoutsDirty = false;
            if (_labelSet == null || _singleLabelSet == null || _actionFonts == null) return;

            for (int i = 0; i < _caps.Count; i++)
            {
                RectangleF face = TopFace(i);
                KeyLabelFontSet set = KeyLabel.IsSingleChar(_caps[i].Label) ? _singleLabelSet : _labelSet;
                _capLayouts[i] = KeyActionText.Layout(_caps[i], (int)face.Width + 2,
                    face.Height, _unit, set.Label, set.Small, set.Tiny,
                    _actionFonts, _actionLines,
                    _caps[i].Modifier == KeyModifier.None ? _capActions[i] : null);
            }
        }

        private void DisposeActionFonts()
        {
            if (_actionFonts == null) return;
            for (int i = 0; i < _actionFonts.Length; i++) _actionFonts[i].Dispose();
            _actionFonts = null;
            _actionLines = null;
        }

        /// <summary>
        /// Self-test hook: checks the built plans against the real cap rectangles.
        /// The synthetic audit works from key units, this one from the control's
        /// actual pixel sizes, so a rounding difference in the paint path cannot
        /// hide an overflowing name.
        /// </summary>
        public List<string> LayoutProblems()
        {
            ComputeLayout();
            EnsureFonts();
            EnsureLayouts();

            List<string> problems = new List<string>();
            for (int i = 0; i < _caps.Count; i++)
            {
                KeyActionLayout layout = _capLayouts[i];
                if (layout == null || !layout.HasAction) continue;
                string name = string.IsNullOrEmpty(_caps[i].Label) ? "Space" : _caps[i].Label;
                RectangleF face = TopFace(i);
                int rowWidth = Math.Max(1, (int)face.Width + 2);
                int actionWidth = Math.Max(1, (int)face.Width - 2);
                int height = Math.Max(1, (int)face.Height);
                if (layout.Height > height)
                    problems.Add(name + ":tall " + layout.Height + ">" + height);
                if (layout.ActionFont.Size < KeyActionText.MinEm - 0.01f)
                    problems.Add(name + ":tiny");
                int measured = Theme.Measure(layout.ActionText, layout.ActionFont).Width;
                if (measured > actionWidth)
                    problems.Add(name + ":wide " + measured + ">" + actionWidth
                        + " " + layout.ActionText);
                for (int r = 0; r < layout.RowText.Length; r++)
                {
                    if (Theme.Measure(layout.RowText[r], layout.RowFont[r]).Width > rowWidth)
                        problems.Add(name + ":label " + layout.RowText[r]);
                }
            }
            return problems;
        }

        private void DrawKey(Graphics g, int index)
        {
            KeyCap cap = _caps[index];
            RectangleF cell = _rects[index];
            float gap = Math.Max(1f, _unit * KeyGapUnit);
            RectangleF face = new RectangleF(cell.X + gap, cell.Y + gap,
                cell.Width - gap * 2f, cell.Height - gap * 2f);
            if (face.Width < 4f || face.Height < 4f) return;

            float depth = Math.Min(face.Height * 0.10f, Math.Max(1.5f, _unit * 0.06f));
            RectangleF top = new RectangleF(face.X, face.Y, face.Width, face.Height - depth);
            float radius = KeyVisual.CornerRadius(top.Height);
            RectangleF bottom = new RectangleF(face.X, face.Y + depth, face.Width, face.Height - depth);

            bool filtered = HasSelection;
            bool modifierOn = cap.Modifier != KeyModifier.None && IsModifierSelected(cap.Modifier);
            bool enabledBound = filtered && _capEnabled[index] > 0;
            bool disabledOnly = filtered && _capCounts[index] > 0 && _capEnabled[index] == 0;
            bool usedNeutral = !filtered && _capAllCounts[index] > 0;
            bool hovered = index == _hover;
            bool selected = _selectedSet.Contains(index);

            // A selected modifier is a filter switch, not a bound key: it keeps the
            // normal cap and gets a diagonal mask instead of the accent fill used
            // for keys that carry shortcuts. All state colours come from KeyVisual
            // so the mouse card paints exactly the same states.
            Color faceColor = KeyVisual.FaceColor(modifierOn, enabledBound, disabledOnly,
                usedNeutral, hovered);
            Color edgeColor = KeyVisual.EdgeColor(modifierOn, enabledBound, disabledOnly, usedNeutral);
            Color textColor = KeyVisual.TextColor(modifierOn, enabledBound, disabledOnly, usedNeutral);
            Color actionColor = KeyVisual.ActionColor(modifierOn, enabledBound, disabledOnly, usedNeutral);

            Color shadow = Theme.IsDark
                ? Theme.Blend(faceColor, Color.Black, 0.55f)
                : Theme.Blend(faceColor, Theme.StrokeStrong, 0.55f);

            // The host clips the board at an arbitrary height while collapsing.
            // Hiding the whole 3D shadow of a cap whose bottom is below the clip
            // keeps a sliver of dark shadow from reading as a black line across
            // the keyboard; the face itself is still cut cleanly by the host.
            float faceBottom = cell.Bottom - gap;
            if (faceBottom <= _revealHeight + 0.01f)
                Theme.FillRound(g, bottom, radius, shadow);
            // Concentric keycap outline: the face silhouette is filled with the
            // border colour, then the face colour fills the rounded rect inset by
            // the 1 px border (radius - 1 so both arcs share one centre). The
            // outline's outer edge now coincides with the face silhouette on the
            // straight edges and the corners alike, so no sliver of the face colour
            // can peek out between the outline and the lower side layer at the
            // bottom corners (the old inset stroke kept radius r and pulled its
            // arc inward, leaving that white fringe visible above the shadow).
            Theme.FillRound(g, top, radius, edgeColor);
            Theme.FillRound(g, new RectangleF(top.X + 1f, top.Y + 1f,
                Math.Max(0.5f, top.Width - 2f), Math.Max(0.5f, top.Height - 2f)),
                Math.Max(0.5f, radius - 1f), faceColor);
            if (modifierOn) DrawModifierMask(g, top, radius);
            else if (disabledOnly) DrawDisabledMask(g, top, radius);

            FavoriteVisualState favoriteState = FavoriteVisualState.None;
            if (cap.Modifier == KeyModifier.None)
            {
                bool favorite = IsFavoriteIndex(index);
                if (_altHeld)
                {
                    if (favorite) favoriteState = FavoriteVisualState.Engaged;
                    else if (CanFavoriteIndex(index))
                        favoriteState = hovered ? FavoriteVisualState.HoverHint : FavoriteVisualState.Hint;
                }
                else if (favorite) favoriteState = FavoriteVisualState.Resting;
                // Warm wash and soft halo go UNDER the label; only the crisp outline,
                // ring and star are painted over it. Text never sits under tint.
                if (favoriteState != FavoriteVisualState.None)
                {
                    using (GraphicsPath outline = Theme.Rounded(top, radius))
                        FavoriteVisual.DrawBackdrop(g, outline, top, favoriteState);
                }
            }

            DrawKeyText(g, cap, top, textColor, actionColor, _capLayouts[index]);
            if (usedNeutral) DrawCountBadge(g, top, _capAllCounts[index]);

            if (favoriteState != FavoriteVisualState.None)
            {
                using (GraphicsPath outline = Theme.Rounded(top, radius))
                    FavoriteVisual.DrawForeground(g, outline, top, favoriteState);
            }
            if (index == _favoriteBurstIndex)
            {
                int age = unchecked(Environment.TickCount - _favoriteBurstStart);
                if (age >= 0 && age < 190)
                    FavoriteVisual.DrawBurst(g, top, age / 190f);
            }

            if (selected)
            {
                // Concentric with the face outline: inset the outline radius by the
                // ring's inset (1 px) plus half its width (0.8 px), so the white
                // selection ring keeps the same 1 px gap at the corners as on the
                // straight edges instead of drifting away from the rounded border.
                Theme.StrokeRound(g, new RectangleF(top.X + 1f, top.Y + 1f,
                    Math.Max(1f, top.Width - 2f), Math.Max(1f, top.Height - 2f)),
                    Math.Max(0.5f, radius - 1.8f), Theme.TextPrimary, 1.6f);
            }
            if (index == _externalDrop)
            {
                Theme.StrokeRound(g, new RectangleF(top.X + 1f, top.Y + 1f,
                    Math.Max(1f, top.Width - 2f), Math.Max(1f, top.Height - 2f)),
                    Math.Max(0.5f, radius - 2f), Theme.Accent, 2f);
            }
        }

        /// <summary>Diagonal hatch that marks an active modifier key.</summary>
        private void DrawModifierMask(Graphics g, RectangleF face, float radius)
        {
            using (GraphicsPath path = Theme.Rounded(face, radius))
            {
                Region previous = g.Clip;
                try
                {
                    g.SetClip(path, CombineMode.Intersect);
                    using (Pen pen = new Pen(Theme.Alpha(Theme.Accent, 120), 1f))
                    {
                        float step = Math.Max(4f, _unit * 0.18f);
                        for (float x = face.Left - face.Height; x < face.Right + face.Height; x += step)
                            g.DrawLine(pen, x, face.Bottom, x + face.Height, face.Top);
                    }
                }
                finally
                {
                    g.Clip = previous;
                    previous.Dispose();
                }
            }
        }

        /// <summary>
        /// Grey hatch for a key whose shortcuts exist but are all disabled. The
        /// direction is the mirror of <see cref="DrawModifierMask"/> ("\" instead of
        /// "/"), so "modifier selected" and "shortcut turned off" never read as the
        /// same state.
        /// </summary>
        private void DrawDisabledMask(Graphics g, RectangleF face, float radius)
        {
            using (GraphicsPath path = Theme.Rounded(face, radius))
                KeyVisual.Hatch(g, path, _unit);
        }

        /// <summary>
        /// Small count badge in the bottom-right corner of a key in the neutral
        /// overview: how many shortcuts use that main key, over all chords. It is a
        /// true circle, which sits better next to the square caps than the old pill.
        /// The corner is the only place the key label never reaches, so the number
        /// never sits on top of the letter. Below a readable key size the wash alone
        /// marks the key.
        /// </summary>
        private void DrawCountBadge(Graphics g, RectangleF face, int count)
        {
            KeyVisual.DrawBadge(g, face, count, _unit, _countFont);
        }

        private const TextFormatFlags KeyLabelFlags =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
            TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix;

        private const TextFormatFlags KeyLineFlags =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top |
            TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping |
            TextFormatFlags.NoPrefix;

        // No EndEllipsis here: the name was measured against the cap already, so
        // GDI must never shorten it a second time (that used to cut glyphs).
        private const TextFormatFlags ActionTextFlags =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping |
            TextFormatFlags.NoPrefix;

        private void DrawKeyText(Graphics g, KeyCap cap, RectangleF face, Color color,
            Color actionColor, KeyActionLayout layout)
        {
            if (layout != null)
            {
                KeyVisual.DrawActionLayout(g, face, layout, color, actionColor, false);
                return;
            }
            KeyLabelFontSet set = KeyLabel.IsSingleChar(cap.Label) ? _singleLabelSet : _labelSet;
            KeyVisual.DrawLabel(g, cap.Label, face, color, set.Label, set.Small, set.Tiny);
        }

        /// <summary>
        /// Draws a cap that carries an action name. The rows come from the measured
        /// plan, so the label keeps its normal face and the action line sits below
        /// it; both are centred as a block when the cap has spare height (numpad
        /// Enter, tall + key). The name is already fitted, so no GDI ellipsis is
        /// involved and a glyph can never be cut at the cap border.
        /// </summary>
        private void DrawActionKey(Graphics g, KeyCap cap, RectangleF face, Color color,
            KeyActionLayout layout)
        {
            DrawActionKey(g, cap, face, color, layout, false);
        }

        /// <summary>
        /// Draws a cap that carries an action name. The rows come from the measured
        /// plan, so the label keeps its normal face and the action line sits below
        /// it; both are centred as a block when the cap has spare height (numpad
        /// Enter, tall + key). The name is already fitted, so no GDI ellipsis is
        /// involved and a glyph can never be cut at the cap border.
        /// When <paramref name="hideSymbol"/> is set the key-name rows keep their
        /// space but are not painted, so the action line stays exactly where it is
        /// on the board (used by the drag card).
        /// </summary>
        private void DrawActionKey(Graphics g, KeyCap cap, RectangleF face, Color color,
            KeyActionLayout layout, bool hideSymbol)
        {
            KeyVisual.DrawActionLayout(g, face, layout, color, hideSymbol);
        }

        private void DrawKeyLines(Graphics g, string first, string second,
            RectangleF face, Color color, Font firstFont, Font secondFont)
        {
            // Row boxes come from the measured line height, not from a fixed split
            // of the face: "Page" and "PageDown" carry a descender, and a 42/58
            // split left the top row a couple of pixels short, so GDI clipped the
            // hook of the g (same for q, p, y, j).
            int[] rows = TwoLineRowHeights(firstFont, secondFont);
            int firstHeight = rows[0];
            int secondHeight = rows[1];
            int total = firstHeight + secondHeight;
            float padY = Math.Max(1f, (face.Height - total) / 2f);
            int y = (int)Math.Round(face.Y + padY);
            Rectangle top = new Rectangle((int)face.X - 1, y,
                Math.Max(1, (int)face.Width + 2), firstHeight);
            Rectangle bottom = new Rectangle((int)face.X - 1, y + firstHeight,
                Math.Max(1, (int)face.Width + 2), secondHeight);

            TextRenderer.DrawText(g, first, firstFont, top, color, KeyLineFlags);
            TextRenderer.DrawText(g, second, secondFont, bottom, color, KeyLineFlags);
        }

        /// <summary>
        /// Row heights for a two-line cap label. Exposed so the self-test can prove
        /// the boxes are tall enough for descenders instead of trusting a ratio.
        /// </summary>
        internal static int[] TwoLineRowHeights(Font firstFont, Font secondFont)
        {
            return new int[]
            {
                KeyActionText.LineHeight(firstFont),
                KeyActionText.LineHeight(secondFont)
            };
        }

        // ---- interaction ---------------------------------------------------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_favoritePending >= 0)
            {
                int favoriteHover = IndexAt(e.Location);
                if (favoriteHover != _hover)
                {
                    int previous = _hover;
                    _hover = favoriteHover;
                    InvalidateCaps(previous, favoriteHover);
                }
                UpdatePointerCursor();
                return;
            }

            if (_dragArmed)
            {
                if (!_dragActive)
                {
                    if (Math.Abs(e.X - _dragStart.X) < DragThreshold
                        && Math.Abs(e.Y - _dragStart.Y) < DragThreshold) return;
                    _dragPoint = new PointF(e.X, e.Y);
                    _dragRender = _dragPoint;
                    BeginDrag();
                }
                // The card tracks the pointer one-to-one: any smoothing here reads
                // as lag, and the drag must feel like the cap is under the cursor.
                _dragPoint = new PointF(e.X, e.Y);
                _dragRender = _dragPoint;
                bool inside = ClientRectangle.Contains(e.Location);
                Keys external = Keys.None;
                Point screen = Point.Empty;
                if (!inside) screen = PointToScreen(e.Location);
                if (!inside && ExternalDropTarget != null)
                    external = ExternalDropTarget(screen);
                SetExternalDrop(external);
                _dragTo = external == Keys.None ? DropTargetAt(e.Location) : -1;
                if (DragPointerMoved != null)
                {
                    // The board draws its own card. Only a card that has left the
                    // board needs to be built for the surface underneath; while
                    // the pointer is inside, a null card clears any stale one
                    // without allocating a ghost on every mouse move.
                    if (inside) DragPointerMoved(null, Point.Empty, false);
                    else DragPointerMoved(GhostCardFor(_dragFrom), screen, true);
                }
                InvalidateDrag();
                return;
            }

            int index = IndexAt(e.Location);
            if (index != _hover)
            {
                int previous = _hover;
                _hover = index;
                InvalidateCaps(previous, index);
            }

            // Every cap responds to the pointer: modifiers toggle the filter, main
            // keys select and narrow the list.
            UpdatePointerCursor();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragActive) return;
            if (_favoritePending >= 0) return;
            if (_hover == -1) return;
            int previousHover = _hover;
            _hover = -1;
            InvalidateCaps(previousHover, -1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            int index = IndexAt(e.Location);
            if (index < 0) return;

            KeyCap cap = _caps[index];
            if (e.Button == MouseButtons.Left)
            {
                if ((Control.ModifierKeys & Keys.Alt) == Keys.Alt)
                {
                    _altHeld = true;
                    if (cap.Modifier != KeyModifier.None) return;
                    _favoritePending = index;
                    _dragArmed = false;
                    _dragActive = false;
                    _hover = index;
                    _lastClickIndex = -1;
                    _lastClickTick = 0;
                    Capture = true;
                    UpdatePointerCursor();
                    Invalidate();
                    return;
                }
                _favoritePending = -1;
                if (cap.Modifier != KeyModifier.None)
                {
                    Action<KeyModifier> handler = ModifierToggleRequested;
                    if (handler != null) handler(cap.Modifier);
                    return;
                }
                // Every main key lifts inside a chord, including one that carries
                // nothing: an empty key must answer the press like any other cap
                // instead of sitting there dead. Dropping it moves nothing, and a
                // press without movement is still an ordinary click.
                if (HasSelection)
                {
                    bool ctrl = (Control.ModifierKeys & Keys.Control) == Keys.Control;
                    if (ctrl)
                    {
                        ApplyLeftClick(index, Environment.TickCount, true);
                        return;
                    }
                    // With several main keys picked only deletion is available, so a
                    // plain press narrows the selection instead of lifting a card.
                    if (_selectedSet.Count > 1)
                    {
                        ApplyLeftClick(index, Environment.TickCount, false);
                        return;
                    }
                    if (IsFavoriteIndex(index))
                    {
                        ApplyLeftClick(index, Environment.TickCount, false);
                        return;
                    }
                    ArmDrag(index, e.Location);
                    return;
                }
                // A main key is selectable in both modes: in the neutral overview it
                // only narrows the list (editing still waits for a chord).
                ApplyLeftClick(index, Environment.TickCount, false);
                return;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                // Context menus belong to the release, like the Windows desktop: a
                // right press only dismisses an open menu, it never selects or opens.
                if (!ClientRectangle.Contains(e.Location)) return;
                int rightIndex = IndexAt(e.Location);
                if (rightIndex < 0) return;
                KeyCap rightCap = _caps[rightIndex];
                // Modifier caps only have a menu inside a chord; a main key always
                // offers "新增到 <键>" — that is the neutral overview's way in.
                if (rightCap.Modifier != KeyModifier.None && !HasSelection) return;
                if (rightCap.Modifier == KeyModifier.None && !_selectedSet.Contains(rightIndex))
                {
                    SelectOnly(rightIndex);
                    Invalidate();
                    RaiseSelectionChanged();
                }
                EventHandler context = KeyContextRequested;
                if (context != null) context(this, EventArgs.Empty);
                return;
            }
            if (e.Button == MouseButtons.Left && _favoritePending >= 0)
            {
                int pending = _favoritePending;
                _favoritePending = -1;
                if (Capture) Capture = false;
                int hit = IndexAt(e.Location);
                _hover = hit;
                bool stillAlt = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
                if (stillAlt && hit == pending && pending >= 0 && pending < _caps.Count)
                {
                    bool wasFavorite = IsFavoriteIndex(pending);
                    bool eligible = CanFavoriteIndex(pending);
                    Action<Keys> handler = FavoriteToggleRequested;
                    if (handler != null) handler(_caps[pending].Code);
                    if (!wasFavorite && eligible && Motion.AnimationsEnabled)
                    {
                        _favoriteBurstIndex = pending;
                        _favoriteBurstStart = Environment.TickCount;
                    }
                }
                UpdatePointerCursor();
                Invalidate();
                return;
            }
            if (!_dragArmed || e.Button != MouseButtons.Left) return;

            int from = _dragFrom;
            int to = _dragTo;
            Keys external = ExternalDropKey();
            bool moved = _dragActive;
            EndDrag();

            if (moved)
            {
                if (external != Keys.None) RaiseKeyDragExternal(from, external);
                else if (to >= 0 && to != from) RaiseKeyDrag(from, to);
                // A finished drag is not a click: the next press starts a fresh
                // pair instead of completing one with the pre-drag press.
                _lastClickIndex = -1;
                _lastClickTick = 0;
                return;
            }

            // A press without movement is still an ordinary click.
            if (from >= 0) ApplyLeftClick(from, Environment.TickCount, false);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_favoritePending >= 0 && !Capture)
            {
                _favoritePending = -1;
                _hover = IndexAt(PointToClient(System.Windows.Forms.Cursor.Position));
                UpdatePointerCursor();
                Invalidate();
                return;
            }
            // Losing capture mid-drag means the release happened elsewhere:
            // complete the drop instead of leaving a floating cap behind.
            if (!_dragActive || Capture) return;
            int from = _dragFrom;
            int to = _dragTo;
            Keys external = ExternalDropKey();
            EndDrag();
            if (external != Keys.None) RaiseKeyDragExternal(from, external);
            else if (to >= 0 && to != from) RaiseKeyDrag(from, to);
            _lastClickIndex = -1;
            _lastClickTick = 0;
        }

        private void ArmDrag(int index, Point location)
        {
            if (IsFavoriteIndex(index)) return;
            _dragArmed = true;
            _dragActive = false;
            _dragDirtyValid = false;
            _dragFrom = index;
            _dragTo = -1;
            _dragStart = location;
            _dragPoint = new PointF(location.X, location.Y);
            _dragRender = _dragPoint;
            RectangleF face = TopFace(index);
            _dragGrab = new PointF(location.X - face.X, location.Y - face.Y);
            // The press is also the first half of a possible double-click, so the
            // click bookkeeping has to survive until we know whether this really
            // became a drag (see OnMouseUp).
        }

        private void BeginDrag()
        {
            _dragActive = true;
            _hover = -1;
            Capture = true;
            Cursor = Cursors.SizeAll;
            _dragDirtyValid = false;
            InvalidateDrag();
            // The source cap fades back when the drag starts and stays faded
            // while the card travels. Repaint it once here; the per-move band
            // deliberately leaves it out so every step is not a board-wide paint.
            InvalidateCaps(_dragFrom, -1);
        }

        /// <summary>Repaints only the band the drag visuals occupy (old ∪ new).</summary>
        private void InvalidateDrag()
        {
            if (!_dragActive)
            {
                Invalidate();
                return;
            }
            Rectangle now = DragDirtyBounds();
            // Always repaint the band from the previous move. Comparing the union
            // with the new union is not enough: while the card moves inside a wide
            // target cap the union equals the cap rect both times, so the card would
            // stop being redrawn until it left the key.
            Rectangle band = _dragDirtyValid ? Rectangle.Union(_dragDirty, now) : now;
            band.Inflate(4, 4);
            if (band.Width > 0 && band.Height > 0) Invalidate(band);
            _dragDirty = now;
            _dragDirtyValid = true;
        }

        private Rectangle DragDirtyBounds()
        {
            Rectangle band = Rectangle.Empty;
            // The source cap itself does not change while dragging: its card is
            // part of the ghost, which is below. Baking the source into every
            // band made each move repaint from the source key to the pointer,
            // which is what made the card stutter whenever it passed a key.
            if (_dragTo >= 0 && _dragTo < _rects.Length)
                band = Rectangle.Round(_rects[_dragTo]);
            // Past the edge the other surface paints the card, so this one has
            // nothing to erase there; including a clamped ghost rect would repaint
            // a wide band of the board on every move.
            if (_dragFrom >= 0 && _dragFrom < _rects.Length
                && ClientRectangle.Contains(Point.Round(_dragRender)))
            {
                Rectangle ghost = Rectangle.Round(DragGhostRect());
                ghost.Inflate(4, 6);
                band = band.IsEmpty ? ghost : Rectangle.Union(band, ghost);
            }
            return band;
        }

        /// <summary>
        /// Draws the lifted card while a mouse zone is dragged over the board. The
        /// page forwards the card's drag here so both directions look the same.
        /// </summary>
        internal void SetExternalDrag(DragGhostCard card, Point screen, bool outside)
        {
            PointF[] shapeScreen = card == null ? null : card.Shape;
            bool over = shapeScreen != null && shapeScreen.Length >= 3 && !screen.IsEmpty;
            Point local = screen.IsEmpty ? Point.Empty : PointToClient(screen);
            bool active = over && ClientRectangle.Contains(local);
            if (!active)
            {
                // Nothing of this card is on the board: a drag somewhere else must
                // not cost the board a full repaint on every mouse move.
                if (!_externalDragActive && _externalShape == null) return;
                ClearExternalDrag();
                return;
            }

            Rectangle before = _externalShape == null ? Rectangle.Empty : BandOf(_externalShape);
            _externalDragActive = true;
            _externalAction = card.Action ?? "";
            _externalFontSize = card.FontSize;
            _externalPoint = local;
            Point origin = PointToScreen(Point.Empty);
            _externalShape = new PointF[shapeScreen.Length];
            for (int i = 0; i < shapeScreen.Length; i++)
                _externalShape[i] = new PointF(shapeScreen[i].X - origin.X,
                    shapeScreen[i].Y - origin.Y);
            // The action line travels with the card, in the same coordinates.
            _externalText = card.Text.Width > 0 && card.Text.Height > 0
                ? new Rectangle(card.Text.X - origin.X, card.Text.Y - origin.Y,
                    card.Text.Width, card.Text.Height)
                : Rectangle.Empty;

            // The board keeps the card whole, the same rule it applies to its own
            // caps: a zone handed over from the card arrives clamped at this edge
            // rather than half outside the board.
            Point shift = GhostPlacement.ClampOffset(KeyVisual.GhostBounds(_externalShape),
                ClientSize);
            if (shift.X != 0 || shift.Y != 0)
            {
                for (int i = 0; i < _externalShape.Length; i++)
                    _externalShape[i] = new PointF(_externalShape[i].X + shift.X,
                        _externalShape[i].Y + shift.Y);
                if (_externalText.Width > 0) _externalText.Offset(shift.X, shift.Y);
            }

            // Repaint only where the card was and where it is now: the board is a
            // large custom-painted surface and a drag card moves every few pixels.
            Rectangle after = BandOf(_externalShape);
            Rectangle band = before.IsEmpty ? after : (after.IsEmpty ? before
                : Rectangle.Union(before, after));
            if (band.Width > 0 && band.Height > 0) Invalidate(band);
            else Invalidate();
        }

        /// <summary>Drops the card the mouse card handed over, at once.</summary>
        private void ClearExternalDrag()
        {
            if (!_externalDragActive && _externalShape == null) return;
            Rectangle band = _externalShape == null ? Rectangle.Empty : BandOf(_externalShape);
            _externalDragActive = false;
            _externalShape = null;
            _externalAction = "";
            _externalText = Rectangle.Empty;
            _externalFontSize = 0f;
            if (band.Width > 0 && band.Height > 0) Invalidate(band);
            else Invalidate();
        }

        /// <summary>Screen-unrelated bounding band of a lifted card, in client space.</summary>
        private static Rectangle BandOf(PointF[] points)
        {
            if (points == null || points.Length == 0) return Rectangle.Empty;
            float minX = points[0].X, maxX = points[0].X, minY = points[0].Y, maxY = points[0].Y;
            for (int i = 1; i < points.Length; i++)
            {
                if (points[i].X < minX) minX = points[i].X;
                if (points[i].X > maxX) maxX = points[i].X;
                if (points[i].Y < minY) minY = points[i].Y;
                if (points[i].Y > maxY) maxY = points[i].Y;
            }
            RectangleF bounds = new RectangleF(minX, minY, Math.Max(1f, maxX - minX),
                Math.Max(1f, maxY - minY));
            bounds.Inflate(4f, 8f);
            return Rectangle.Round(bounds);
        }

        /// <summary>Highlights the key a mouse-zone drag is currently over.</summary>
        internal void SetExternalDropKey(Keys key)
        {
            int index = key == Keys.None ? -1 : IndexOfKey(key);
            if (index == _externalDrop) return;
            int before = _externalDrop;
            _externalDrop = index;
            InvalidateCaps(before, index);
        }

        /// <summary>Repaints only the two caps a highlight moves between.</summary>
        private void InvalidateCaps(int from, int to)
        {
            Rectangle band = Rectangle.Empty;
            if (from >= 0 && from < _rects.Length) band = Rectangle.Round(_rects[from]);
            if (to >= 0 && to < _rects.Length)
            {
                Rectangle next = Rectangle.Round(_rects[to]);
                band = band.IsEmpty ? next : Rectangle.Union(band, next);
            }
            if (band.Width > 0 && band.Height > 0)
            {
                band.Inflate(12, 14);
                Invalidate(band);
            }
        }

        /// <summary>Screen point to main key; used by the mouse card while dragging.</summary>
        internal Keys KeyAtScreen(Point screen)
        {
            if (!Visible) return Keys.None;
            Point local = PointToClient(screen);
            if (!ClientRectangle.Contains(local)) return Keys.None;
            // The collapsed board keeps its full height inside a clipped host, so
            // a point in the clipped part must not resolve to a key.
            if (Parent != null && local.Y >= Parent.ClientSize.Height) return Keys.None;
            int index = IndexAt(local);
            if (index < 0 || _caps[index].Modifier != KeyModifier.None) return Keys.None;
            if (IsFavoriteIndex(index)) return Keys.None;
            return _caps[index].Code;
        }

        /// <summary>Aborts a drag without moving anything (Esc at the form level).</summary>
        internal void CancelDrag()
        {
            if (_dragArmed || _dragActive) EndDrag();
        }

        private void EndDrag()
        {
            Rectangle band = _dragDirtyValid ? _dragDirty : Rectangle.Empty;
            int sourceIndex = _dragFrom;
            SetExternalDrop(Keys.None);
            _dragArmed = false;
            _dragActive = false;
            _dragFrom = -1;
            _dragTo = -1;
            _dragDirtyValid = false;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            if (DragFinished != null) DragFinished();
            if (band.Width > 0 && band.Height > 0)
            {
                band.Inflate(6, 8);
                Invalidate(band);
            }
            else
            {
                Invalidate();
            }
            // The source cap gets its normal face back once the card is gone.
            if (sourceIndex >= 0) InvalidateCaps(sourceIndex, -1);
        }

        /// <summary>The main key under the pointer that could receive the drop.</summary>
        private int DropTargetAt(Point point)
        {
            int index = IndexAt(point);
            if (index < 0 || index == _dragFrom) return -1;
            if (_caps[index].Modifier != KeyModifier.None) return -1;
            if (IsFavoriteIndex(index)) return -1;
            return index;
        }

        private Keys ExternalDropKey()
        {
            return _externalDropKey;
        }

        /// <summary>
        /// Records the drop target that lives outside the board (a mouse zone). The
        /// key is kept as a key, not as a cap index: IndexOfKey finds nothing for a
        /// mouse zone, and mapping it to -1 silently dropped the target.
        /// </summary>
        private void SetExternalDrop(Keys key)
        {
            if (key == _externalDropKey) return;
            int targetIndex = key == Keys.None ? -1 : IndexOfKey(key);
            if (targetIndex >= 0 && IsFavoriteIndex(targetIndex)) key = Keys.None;
            int before = _externalDrop;
            _externalDropKey = key;
            _externalDrop = key == Keys.None ? -1 : targetIndex;
            if (ExternalTargetChanged != null) ExternalTargetChanged(key);
            // A mouse zone has no cap on the board, so nothing here changes and the
            // board must not repaint at all (the card draws its own ring).
            InvalidateCaps(before, _externalDrop);
        }

        private void RaiseKeyDragExternal(int from, Keys target)
        {
            if (from < 0 || target == Keys.None) return;
            Action<Keys, Keys> handler = KeyDragDroppedExternal;
            if (handler != null) handler(_caps[from].Code, target);
        }

        private void RaiseKeyDrag(int from, int to)
        {
            Action<Keys, Keys> handler = KeyDragDropped;
            if (handler == null || from < 0 || to < 0 || to == from) return;
            handler(_caps[from].Code, _caps[to].Code);
        }

        /// <summary>
        /// Self-test hook: completes a drag from one key to another and reports
        /// whether the drop event ran with that pair.
        /// </summary>
        internal bool SimulateKeyDrag(Keys fromKey, Keys toKey)
        {
            int from = IndexOfKey(fromKey);
            int to = IndexOfKey(toKey);
            if (from < 0 || to < 0 || from == to) return false;

            bool raised = false;
            Keys receivedFrom = Keys.None;
            Keys receivedTo = Keys.None;
            Action<Keys, Keys> probe = delegate(Keys a, Keys b)
            {
                raised = true;
                receivedFrom = a;
                receivedTo = b;
            };

            Action<Keys, Keys> previous = KeyDragDropped;
            KeyDragDropped += probe;
            _dragFrom = from;
            _dragTo = to;
            try { RaiseKeyDrag(from, to); }
            finally
            {
                KeyDragDropped -= probe;
                KeyDragDropped = previous;
                _dragFrom = -1;
                _dragTo = -1;
            }
            return raised && receivedFrom == fromKey && receivedTo == toKey;
        }


        /// <summary>
        /// Left click on a main key. With a chord selected the second click of a
        /// double-click keeps the key selected, so the activation that follows
        /// knows which shortcut the user means. In the neutral overview there is
        /// no edit step to protect, so every click toggles instead: a double-click
        /// selects and deselects, rather than swallowing its second half and
        /// leaving the user with no reaction at all.
        /// </summary>
        private void ApplyLeftClick(int index, int tick, bool add)
        {
            bool chord = HasSelection;
            if (add && chord)
            {
                // Ctrl+click toggles one cap in the marked chord without disturbing
                // the other selected caps. It never starts a double-click pair.
                if (_selectedSet.Contains(index)) _selectedSet.Remove(index);
                else _selectedSet.Add(index);
                if (_selectedSet.Count == 0) _selected = -1;
                else if (_selected < 0 || !_selectedSet.Contains(_selected)) _selected = FirstSelectedIndex();
                _lastClickIndex = -1;
                _lastClickTick = 0;
                Invalidate();
                RaiseSelectionChanged();
                return;
            }
            int elapsed = tick - _lastClickTick;
            bool secondClick = chord && index == _lastClickIndex
                && elapsed >= 0 && elapsed <= QuickDoubleClickMs;

            // Entering a chord must not let an old neutral click count as the
            // first half of a double-click.
            _lastClickIndex = chord ? index : -1;
            _lastClickTick = chord ? tick : 0;

            if (secondClick)
            {
                if (!(_selectedSet.Count == 1 && _selectedSet.Contains(index) && _selected == index))
                {
                    SelectOnly(index);
                    Invalidate();
                    RaiseSelectionChanged();
                }
                return;
            }

            bool wasOnlySelected = _selectedSet.Count == 1 && _selectedSet.Contains(index);
            if (wasOnlySelected)
            {
                _selectedSet.Clear();
                _selected = -1;
            }
            else
            {
                SelectOnly(index);
            }
            Invalidate();
            RaiseSelectionChanged();
        }

        private void SelectOnly(int index)
        {
            _selectedSet.Clear();
            _selected = index;
            if (index >= 0) _selectedSet.Add(index);
        }

        private int FirstSelectedIndex()
        {
            for (int i = 0; i < _caps.Count; i++)
            {
                if (_selectedSet.Contains(i)) return i;
            }
            return -1;
        }

        /// <summary>
        /// Self-test hook: replays a left click on a cap with an explicit tick, so
        /// the neutral and chord double-click rules can be checked without a window.
        /// </summary>
        public Keys ClickKey(Keys key, int tick)
        {
            int index = IndexOfKey(key);
            if (index < 0) return Keys.None;
            ApplyLeftClick(index, tick, false);
            return SelectedKey;
        }

        /// <summary>
        /// A second click on the same cap within <see cref="QuickDoubleClickMs"/>:
        /// the double-click candidate. Measured from the click toggle rather than
        /// from mouse-down, because a drag resets its own press bookkeeping and
        /// the first half of the pair may itself have started on another cap.
        /// </summary>
        private bool IsQuickSecondClick(int index, int tick)
        {
            int elapsed = tick - _lastClickTick;
            return index == _lastClickIndex && elapsed >= 0 && elapsed <= QuickDoubleClickMs;
        }

        /// <summary>
        /// Self-test hook: replays the activation decision for a cap with an
        /// explicit tick, without needing a real double-click message.
        /// </summary>
        internal bool DoubleClickForTest(Keys key, int tick)
        {
            int index = IndexOfKey(key);
            if (index < 0) return false;
            if (!IsQuickSecondClick(index, tick)) return false;
            ActivateCap(index, tick);
            return true;
        }

        /// <summary>
        /// Self-test hook: arms a drag on a cap without a real mouse press, so the
        /// double-click bookkeeping can be checked across the drag path.
        /// </summary>
        internal void ArmDragForTest(Keys key)
        {
            int index = IndexOfKey(key);
            if (index >= 0) ArmDrag(index, new Point(0, 0));
        }

        /// <summary>Harness hook: the card the mouse card handed over, in client space.</summary>
        internal RectangleF ExternalGhostForTest()
        {
            return _externalShape == null ? RectangleF.Empty : KeyVisual.GhostBounds(_externalShape);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if ((Control.ModifierKeys & Keys.Alt) == Keys.Alt || _favoritePending >= 0) return;

            int index = IndexAt(e.Location);
            if (index < 0 || _caps[index].Modifier != KeyModifier.None) return;
            if (_selectedSet.Count > 1) return;

            // The system still reports a double-click for pairs up to ~500 ms apart;
            // only a genuinely quick pair opens an editor. The first click may have
            // toggled the cap off (after a drag it always does), so activation must
            // not require a live selection here.
            if (!IsQuickSecondClick(index, Environment.TickCount)) return;
            ActivateCap(index, Environment.TickCount);
        }

        /// <summary>
        /// Opens the editor for a cap. The first half of a double-click already
        /// toggled the selection, and a drag or a previous click may have moved it,
        /// so this re-asserts the cap before raising the activation event.
        /// </summary>
        private void ActivateCap(int index, int tick)
        {
            if (!(_selectedSet.Count == 1 && _selectedSet.Contains(index) && _selected == index))
            {
                SelectOnly(index);
                Invalidate();
                RaiseSelectionChanged();
            }
            // The release after this event must not toggle the fresh selection off.
            _lastClickIndex = index;
            _lastClickTick = tick;

            EventHandler handler = KeyActivated;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        /// <summary>
        /// Self-test hook: runs the activation path for a cap as if the preceding
        /// press had just happened and the cap were the current selection.
        /// </summary>
        internal bool ActivateCapForTest(Keys key)
        {
            int index = IndexOfKey(key);
            if (index < 0 || !HasSelection) return false;
            ActivateCap(index, Environment.TickCount);
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DropFoldSnapshot();
                if (_labelSet != null)
                {
                    _labelSet.Dispose();
                    _labelSet = null;
                }
                if (_singleLabelSet != null)
                {
                    _singleLabelSet.Dispose();
                    _singleLabelSet = null;
                }
                if (_countFont != null) _countFont.Dispose();
                if (_favoriteTimer != null) { _favoriteTimer.Stop(); _favoriteTimer.Dispose(); _favoriteTimer = null; }
                DisposeActionFonts();
            }
            base.Dispose(disposing);
        }
    }
}
