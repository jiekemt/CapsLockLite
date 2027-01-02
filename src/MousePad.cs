using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// The mouse card next to the shortcut list. Five hit zones sit on a
    /// straight-edged mouse outline and carry exactly the same states and
    /// interactions as a keycap: neutral / used / filtered / disabled / selected /
    /// hover, click to filter, double-click to edit, right-click menu and
    /// drag-and-drop in both directions.
    ///
    /// All state colours, the disabled hatch and the count badge come from
    /// <see cref="KeyVisual"/>, so the two surfaces cannot drift apart. Geometry is
    /// expressed in the 150 x 210 unit space of the mockup and scaled to the card.
    /// A zone is a cell: the visible key is the cell inset by the board's own key
    /// gap, with the board's corner radius and 3D depth, so a mouse button and a
    /// keycap are built by the same rules.
    /// </summary>
    internal sealed class MMousePad : Control, IThemeAware
    {
        private const float BodyWidth = 150f;
        private const float BodyHeight = 210f;
        private const int DragThreshold = 4;
        private const int DoubleClickMs = 400;

        /// <summary>Left edge of the wheel column, in the 150 x 210 design space.</summary>
        private const float WheelLeft = 56f;
        /// <summary>Right edge of the wheel column.</summary>
        private const float WheelRight = 94f;
        /// <summary>Bottom edge the two buttons and the wheel column share.</summary>
        private const float ClusterBottom = 114f;

        private static readonly PointF[] BodyOutline =
        {
            new PointF(36f, 0f), new PointF(114f, 0f), new PointF(146f, 28f),
            new PointF(150f, 74f), new PointF(150f, 152f), new PointF(130f, 198f),
            new PointF(110f, 210f), new PointF(40f, 210f), new PointF(20f, 198f),
            new PointF(0f, 152f), new PointF(0f, 74f), new PointF(4f, 28f)
        };

        private static readonly Keys[] ZoneOrder =
        {
            (Keys)MouseKeys.Left, (Keys)MouseKeys.Right, (Keys)MouseKeys.Middle,
            (Keys)MouseKeys.WheelUp, (Keys)MouseKeys.WheelDown
        };

        private sealed class ZoneState
        {
            public int Count;
            public int ExactCount;
            public int ExactEnabled;
            public bool EnabledBound;
            public bool DisabledOnly;
            public string Action;
        }

        private readonly GraphicsPath _bodyPath = new GraphicsPath();
        private readonly GraphicsPath[] _facePaths =
        {
            new GraphicsPath(), new GraphicsPath(), new GraphicsPath(),
            new GraphicsPath(), new GraphicsPath()
        };
        private readonly GraphicsPath[] _shadowPaths =
        {
            new GraphicsPath(), new GraphicsPath(), new GraphicsPath(),
            new GraphicsPath(), new GraphicsPath()
        };

        private List<KeyMapping> _mappings = new List<KeyMapping>();
        private Timer _favoriteTimer;
        private bool _altHeld;
        private Keys _favoritePending = Keys.None;
        private Keys _favoriteBurstKey = Keys.None;
        private int _favoriteBurstStart;
        private bool _filterCaps;
        private bool _filterCtrl;
        private bool _filterAlt;
        private bool _filterShift;
        private bool _filterWin;
        private Keys _selected = Keys.None;
        private Keys _hover = Keys.None;
        private Keys _dropTarget = Keys.None;
        private float _openness = 1f;
        private float _contentFollow = 1f;
        private float _trailOffset;
        private float _foldEnergy;
        private bool _foldInteractive = true;
        private int _expandedWidth;
        private int _railWidth = 30;
        private bool _hoverChevron;
        private float _unit = 1f;
        private float _gap = 1f;
        private int _headerH = 26;
        private Font _badgeFont;
        private float _badgeFontUnit;
        private float _badgeUnit;
        private Font _labelFont;
        private Font _subFont;
        private Font _tinyFont;
        private Font[] _actionFonts;
        private int[] _actionLines;
        private float _textUnit;
        private readonly PointF[][] _facePoints = new PointF[ZoneOrder.Length][];
        private readonly RectangleF[] _faceBounds = new RectangleF[ZoneOrder.Length];
        private readonly float[] _faceDepth = new float[ZoneOrder.Length];
        private readonly float[] _radii = new float[ZoneOrder.Length];
        private Rectangle _chevronHit;
        private int _mouseCount;
        private int _geomWidth;
        private int _geomHeight;
        private int _geomLayoutWidth;
        private float _geomKeyUnit = -1f;
        private float _geomTrailOffset = float.NaN;

        // drag state (this card is the source)
        private bool _dragArmed;
        private bool _dragActive;
        private bool _chevronDown;
        private Keys _pressKey = Keys.None;
        private Keys _dragFromKey = Keys.None;
        private Keys _dragTarget = Keys.None;
        private Point _pressPoint;
        private PointF _dragPoint;
        /// <summary>Where inside the zone's face the drag was grabbed.</summary>
        private PointF _dragGrab;
        private Rectangle _dragDirty;
        private bool _dragDirtyValid;
        private Keys _lastClickKey = Keys.None;
        private int _lastClickTick;

        // drag state (the keyboard is the source and passes its card here)
        private bool _externalActive;
        private PointF[] _externalShape;
        private string _externalAction = "";
        private Rectangle _externalText = Rectangle.Empty;
        private float _externalFontSize;
        private Point _externalPoint;

        public event Action<Keys> ZoneClicked;
        public event Action<Keys> ZoneActivated;
        public event Action<Keys> ZoneContextRequested;
        public event Action<Keys> FavoriteToggleRequested;
        public event Action<Keys, Keys> ZoneDropped;
        public Func<Point, Keys> ExternalDropTarget;
        public event Action<Keys> ExternalTargetChanged;
        /// <summary>Raised on every drag move: the lifted card in screen space, the pointer and whether it left the card.</summary>
        public event Action<DragGhostCard, Point, bool> DragPointerMoved;
        /// <summary>Raised when a drag ends, so the other surface can drop its card.</summary>
        public event Action DragFinished;
        /// <summary>Raised by the chevron: true = collapse. The page runs the animation.</summary>
        public event Action<bool> CollapseRequested;

        public MMousePad()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Background;
            TabStop = false;
            Height = Theme.S(300);
            _favoriteTimer = new Timer();
            _favoriteTimer.Interval = 30;
            _favoriteTimer.Tick += delegate { OnFavoriteTimerTick(); };
            _favoriteTimer.Start();
        }

        /// <summary>
        /// The rounded card leaves the control corners outside its path. Keep the
        /// backing colour in sync with the active palette, otherwise corners keep
        /// the previous theme (dark corners on a light page after a theme switch).
        /// </summary>
        public void ApplyPalette()
        {
            BackColor = Theme.Background;
            Invalidate();
        }

        /// <summary>
        /// Continuous openness of the same card: 0 = the 30px docked rail,
        /// 1 = the full mouse card (opening may settle through a tiny spring
        /// overshoot). There is no zero-width intermediate state any more.
        /// </summary>
        internal float Openness
        {
            get { return _openness; }
            set
            {
                float next = value < 0f ? 0f : (value > CardFoldMotion.MaxVisualOvershoot ? CardFoldMotion.MaxVisualOvershoot : value);
                if (next == 0f || next == 1f)
                {
                    if (_openness == next) return;
                    _openness = next;
                    Invalidate();
                    return;
                }
                if (Math.Abs(_openness - next) < 0.0001f) return;
                _openness = next;
                Invalidate();
            }
        }

        /// <summary>Normalized trailing progress of the artwork (0 at the dock, 1 at rest).</summary>
        internal float ContentFollow
        {
            get { return _contentFollow; }
            set
            {
                float next = value < 0f ? 0f : (value > 1f ? 1f : value);
                if (next == 0f || next == 1f)
                {
                    if (_contentFollow == next) return;
                    _contentFollow = next;
                    Invalidate();
                    return;
                }
                if (Math.Abs(_contentFollow - next) < 0.0001f) return;
                _contentFollow = next;
                Invalidate();
            }
        }

        /// <summary>Extra rightward offset of the full-size artwork while it tucks into the dock.</summary>
        internal float TrailOffset
        {
            get { return _trailOffset; }
            set
            {
                float next = value < 0f ? 0f : value;
                if (next == 0f)
                {
                    if (_trailOffset == 0f) return;
                    _trailOffset = 0f;
                    Invalidate();
                    return;
                }
                if (Math.Abs(_trailOffset - next) < 0.01f) return;
                _trailOffset = next;
                Invalidate();
            }
        }

        /// <summary>0..1 accent-edge energy shared with the keyboard; zero at rest.</summary>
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

        /// <summary>Zones accept pointer input only when the card is settled open.</summary>
        internal bool FoldInteractive
        {
            get { return _foldInteractive; }
            set
            {
                if (_foldInteractive == value) return;
                _foldInteractive = value;
                if (!value)
                {
                    _hover = Keys.None;
                    _hoverChevron = false;
                    _pressKey = Keys.None;
                }
                UpdatePointerCursor();
                Invalidate();
            }
        }

        /// <summary>Width of the final docked rail at the current DPI.</summary>
        internal int RailWidth
        {
            get { return _railWidth; }
            set { _railWidth = Math.Max(1, value); }
        }

        internal bool Collapsed
        {
            get { return _openness <= 0.0001f; }
        }

        /// <summary>
        /// Width the card has when it is open. The body is laid out for this width and
        /// simply slides right as the card narrows, so collapsing never rescales it.
        /// 0 means "the current width".
        /// </summary>
        public int ExpandedWidth
        {
            get { return _expandedWidth; }
            set
            {
                if (_expandedWidth == value) return;
                _expandedWidth = value;
                Invalidate();
            }
        }

        public Keys SelectedKey
        {
            get { return _selected; }
            set
            {
                if (_selected == value) return;
                _selected = value;
                Invalidate();
            }
        }

        /// <summary>
        /// Device pixels per key unit of the board above. Badge size, hatch step and
        /// the zone label sizes all derive from it, so the mouse always paints on
        /// the same scale as the keycaps.
        /// </summary>
        public float BadgeUnit
        {
            get { return _badgeUnit; }
            set
            {
                if (Math.Abs(_badgeUnit - value) < 0.01f) return;
                _badgeUnit = value;
                Invalidate();
            }
        }

        public void SetDropTarget(Keys key)
        {
            if (IsFavoriteKey(key)) key = Keys.None;
            if (_dropTarget == key) return;
            Keys before = _dropTarget;
            _dropTarget = key;
            InvalidateZones(before, key);
        }

        /// <summary>Repaints only the two zones a highlight moves between.</summary>
        private void InvalidateZones(Keys from, Keys to)
        {
            EnsureGeometry();
            Rectangle band = Rectangle.Empty;
            int first = IndexOfZone(from);
            if (first >= 0 && !_faceBounds[first].IsEmpty) band = Rectangle.Round(_faceBounds[first]);
            int second = IndexOfZone(to);
            if (second >= 0 && !_faceBounds[second].IsEmpty)
            {
                Rectangle next = Rectangle.Round(_faceBounds[second]);
                band = band.IsEmpty ? next : Rectangle.Union(band, next);
            }
            if (band.Width > 0 && band.Height > 0)
            {
                band.Inflate(4, 8);
                Invalidate(band);
            }
        }

        /// <summary>
        /// Draws the lifted card while a keycap is dragged over this card. The page
        /// forwards the keyboard's drag so both directions show the same feedback.
        /// </summary>
        public void SetExternalDrag(DragGhostCard card, Point screenPoint, bool outside)
        {
            PointF[] shapeScreen = card == null ? null : card.Shape;
            // This card owns the feedback only while the pointer is inside it; past
            // the edge the surface under the pointer takes over.
            bool over = shapeScreen != null && shapeScreen.Length >= 3 && !screenPoint.IsEmpty;
            Point local = screenPoint.IsEmpty ? Point.Empty : PointToClient(screenPoint);
            bool active = over && ClientRectangle.Contains(local);
            if (!active)
            {
                // Nothing is painted here any more: repaint once to erase the card,
                // then stay silent. A drag elsewhere must not cost this card a
                // frame per mouse move.
                if (!_externalActive && _externalShape == null) return;
                ClearExternalDrag();
                return;
            }

            Rectangle before = _externalShape == null ? Rectangle.Empty : BandOf(_externalShape);
            _externalActive = true;
            _externalAction = card.Action ?? "";
            _externalFontSize = card.FontSize;
            _externalPoint = local;
            Point origin = PointToScreen(Point.Empty);
            _externalShape = new PointF[shapeScreen.Length];
            for (int i = 0; i < shapeScreen.Length; i++)
                _externalShape[i] = new PointF(shapeScreen[i].X - origin.X, shapeScreen[i].Y - origin.Y);
            // The action line travels with the card, in the same coordinates.
            _externalText = card.Text.Width > 0 && card.Text.Height > 0
                ? new Rectangle(card.Text.X - origin.X, card.Text.Y - origin.Y,
                    card.Text.Width, card.Text.Height)
                : Rectangle.Empty;

            // The card stays whole on the surface painting it: on the board the rule
            // is the same, so a card handed over arrives clamped at this edge instead
            // of half outside it.
            Point shift = GhostPlacement.ClampOffset(KeyVisual.GhostBounds(_externalShape),
                ClientSize);
            if (shift.X != 0 || shift.Y != 0)
            {
                for (int i = 0; i < _externalShape.Length; i++)
                    _externalShape[i] = new PointF(_externalShape[i].X + shift.X,
                        _externalShape[i].Y + shift.Y);
                if (_externalText.Width > 0) _externalText.Offset(shift.X, shift.Y);
            }

            Rectangle after = BandOf(_externalShape);
            Rectangle band = before.IsEmpty ? after : (after.IsEmpty ? before
                : Rectangle.Union(before, after));
            if (band.Width > 0 && band.Height > 0) Invalidate(band);
            else Invalidate();
        }

        /// <summary>Drops the card the keyboard handed over, at once.</summary>
        private void ClearExternalDrag()
        {
            if (!_externalActive && _externalShape == null) return;
            Rectangle band = _externalShape == null ? Rectangle.Empty : BandOf(_externalShape);
            _externalActive = false;
            _externalShape = null;
            _externalAction = "";
            _externalText = Rectangle.Empty;
            _externalFontSize = 0f;
            if (band.Width > 0 && band.Height > 0) Invalidate(band);
            else Invalidate();
        }

        /// <summary>
        /// True when this zone is marked by the selected exact chord and that chord
        /// has a favourite record. Neutral overview never presents a star: a zone
        /// alone does not identify which combination would be pinned.
        /// </summary>
        private bool IsFavoriteKey(Keys key)
        {
            if (key == Keys.None || !MouseKeys.IsMouseKey(key) || !HasFilter) return false;
            return FavoriteKeys.HasFavoriteOnChord(_mappings, key, _filterCaps, _filterCtrl,
                _filterAlt, _filterShift, _filterWin);
        }

        private bool CanFavoriteKey(Keys key)
        {
            if (key == Keys.None || !MouseKeys.IsMouseKey(key) || !HasFilter) return false;
            List<KeyMapping> eligible = FavoriteKeys.EligibleOnChord(_mappings, key, _filterCaps,
                _filterCtrl, _filterAlt, _filterShift, _filterWin);
            return eligible.Count > 0;
        }

        private void UpdatePointerCursor()
        {
            if (_dragActive) { Cursor = Cursors.SizeAll; return; }
            Keys hot = _favoritePending != Keys.None ? _favoritePending : _hover;
            if (_altHeld && CanFavoriteKey(hot)) Cursor = FavoriteVisual.SparkleCursor;
            else Cursor = (hot != Keys.None || _hoverChevron) ? Cursors.Hand : Cursors.Default;
        }

        private void OnFavoriteTimerTick()
        {
            if (IsDisposed) return;
            bool alt = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
            bool changed = false;
            if (alt != _altHeld)
            {
                _altHeld = alt;
                if (!alt && _favoritePending != Keys.None)
                {
                    _favoritePending = Keys.None;
                    if (Capture) Capture = false;
                }
                changed = true;
            }
            if (_favoriteBurstKey != Keys.None)
            {
                int elapsed = unchecked(Environment.TickCount - _favoriteBurstStart);
                if (elapsed < 0 || elapsed >= 190) _favoriteBurstKey = Keys.None;
                Invalidate();
                changed = false;
            }
            if (changed) { UpdatePointerCursor(); Invalidate(); }
        }

        public void SetMappings(IList<KeyMapping> mappings)
        {
            _mappings = mappings == null ? new List<KeyMapping>() : new List<KeyMapping>(mappings);
            _mouseCount = 0;
            foreach (KeyMapping mapping in _mappings)
            {
                if (mapping == null) continue;
                if (MouseKeys.IsMouseKey((Keys)mapping.Key)) _mouseCount++;
            }
            Invalidate();
        }

        public void SetFilter(bool caps, bool ctrl, bool alt, bool shift, bool win)
        {
            if (_filterCaps == caps && _filterCtrl == ctrl && _filterAlt == alt
                && _filterShift == shift && _filterWin == win) return;
            _filterCaps = caps;
            _filterCtrl = ctrl;
            _filterAlt = alt;
            _filterShift = shift;
            _filterWin = win;
            Invalidate();
        }

        private bool HasFilter
        {
            get
            {
                return KeyboardFilter.HasSelection(_filterCaps, _filterCtrl, _filterAlt,
                    _filterShift, _filterWin);
            }
        }

        private float KeyUnit
        {
            get { return _badgeUnit > 1f ? _badgeUnit : Math.Max(1f, Width / 4f); }
        }

        private static string ZoneName(Keys key)
        {
            if (key == (Keys)MouseKeys.Left) return "左键";
            if (key == (Keys)MouseKeys.Right) return "右键";
            if (key == (Keys)MouseKeys.Middle) return "中键";
            if (key == (Keys)MouseKeys.WheelUp) return "上滑";
            if (key == (Keys)MouseKeys.WheelDown) return "下滑";
            return KeyText.FormatKey(key);
        }

        // ---- geometry -------------------------------------------------------
        /// <summary>
        /// Builds the frame and the five keys on the board's own rules: the gap is
        /// <c>KeyGapUnit</c> of a key unit on every side of every cell, the corner
        /// radius is the cap radius formula, and the 3D depth is the cap depth. Only
        /// the cell shapes differ (the two buttons follow the mouse contour), so the
        /// spacing reads as one system with the board above.
        /// </summary>
        private void EnsureGeometry()
        {
            float keyUnit = KeyUnit;
            int layoutWidth = _expandedWidth > 1 ? _expandedWidth : Width;
            if (_geomWidth == Width && _geomHeight == Height && _geomLayoutWidth == layoutWidth
                && Math.Abs(_geomKeyUnit - keyUnit) < 0.01f
                && Math.Abs(_geomTrailOffset - _trailOffset) < 0.00001f) return;
            _geomWidth = Width;
            _geomHeight = Height;
            _geomLayoutWidth = layoutWidth;
            _geomKeyUnit = keyUnit;
            _geomTrailOffset = _trailOffset;

            int pad = Theme.S(12);
            _headerH = Math.Max(Theme.S(26), Theme.LineHeight(Theme.BodyStrong) + Theme.S(8));
            int areaW = Math.Max(1, layoutWidth - pad * 2);
            int areaH = Math.Max(1, Height - pad * 2 - _headerH);

            _unit = Math.Max(0.2f, Math.Min(areaW / BodyWidth, areaH / BodyHeight));
            // The body always keeps the open-card scale and layout width. The
            // tidal fold shifts that full-size artwork toward the right dock
            // by TrailOffset; it is never rescaled as the frame narrows.
            float ox = pad + (areaW - BodyWidth * _unit) / 2f + _trailOffset;
            float oy = pad + _headerH + (areaH - BodyHeight * _unit) / 2f;

            // The same gap the board puts on each side of a cap.
            _gap = Math.Max(1f, keyUnit * KeyGapUnit);
            float g = _gap;

            PointF[] body = ScalePoints(BodyOutline, ox, oy);
            BuildRounded(_bodyPath, body, CornerRadius(BodyHeight * _unit));

            // Every zone is a cell like a cap cell on the board: the cell boundary is
            // the frame contour (or the seam between two zones) and the visible key is
            // the cell inset by the board's key gap. The frame keeps two gaps, i.e.
            // exactly the distance between two neighbouring keycaps, so the margin and
            // the seams read as one spacing rule.
            PointF[] inner = Inset(body, g * 2f);
            float xLeft = ox + WheelLeft * _unit;
            float xRight = ox + WheelRight * _unit;
            float bottom = oy + ClusterBottom * _unit;

            PointF[] left = ClipHalf(ClipHalf(inner, false, xLeft - g, true), true, bottom - g, true);
            PointF[] right = ClipHalf(ClipHalf(inner, false, xRight + g, false), true, bottom - g, true);

            BuildZone(0, left);
            BuildZone(1, right);

            // The wheel column keeps three stacked cells with no gap between them:
            // the seam comes from the same gap inset as everywhere else, so the
            // vertical rhythm is the board's, not a hand-picked offset. Its cells
            // start one gap inside the frame, which puts the visible key two gaps
            // away from the frame like the two buttons.
            float cellHeight = (bottom - oy - g) / 3f;
            for (int i = 0; i < 3; i++)
            {
                float y = oy + g + i * cellHeight + g;
                float height = cellHeight - g * 2f;
                if (height < 1f) height = 1f;
                RectangleF rect = new RectangleF(xLeft + g, y, xRight - xLeft - g * 2f, height);
                PointF[] cell =
                {
                    new PointF(rect.Left, rect.Top), new PointF(rect.Right, rect.Top),
                    new PointF(rect.Right, rect.Bottom), new PointF(rect.Left, rect.Bottom)
                };
                // ZoneOrder is left, right, middle, wheelUp, wheelDown while the
                // wheel rows are up, middle, down.
                BuildZone(WheelZone[i], cell);
            }

            // The chevron never travels across the card: it stays at the same
            // top-right dock position in both states, so it can also be clicked
            // again mid-flight to reverse the fold.
            _chevronHit = new Rectangle((int)Math.Round(Width - Theme.SF(15f) - Theme.S(12)),
                Theme.S(8), Theme.S(24), Theme.S(24));
        }

        /// <summary>Wheel rows in drawing order (up, middle, down) as ZoneOrder indexes.</summary>
        private static readonly int[] WheelZone = { 3, 2, 4 };

        /// <summary>
        /// Turns one cell polygon into a key: the visible face is the cell inset by
        /// the key gap and rounded like a cap, the 3D bottom is the same face pushed
        /// down by the cap depth.
        /// </summary>
        private void BuildZone(int index, PointF[] cell)
        {
            if (cell == null || cell.Length < 3) return;
            RectangleF bounds = BoundsOf(cell);
            float height = Math.Max(1f, bounds.Height);
            float depth = Math.Min(height * 0.10f, Math.Max(1.5f, KeyUnit * 0.06f));

            // Top face: same polygon with the bottom edge raised by the depth, so the
            // depth band sits outside the face and never on top of it.
            PointF[] top = new PointF[cell.Length];
            float cut = bounds.Bottom - depth;
            for (int i = 0; i < cell.Length; i++)
                top[i] = new PointF(cell[i].X, Math.Min(cell[i].Y, cut));

            BuildRounded(_facePaths[index], top, CornerRadius(height));
            _facePoints[index] = top;
            _faceBounds[index] = BoundsOf(top);
            _faceDepth[index] = depth;
            _radii[index] = CornerRadius(height);

            using (GraphicsPath shadow = (GraphicsPath)_facePaths[index].Clone())
            {
                using (Matrix move = new Matrix())
                {
                    move.Translate(0f, depth);
                    shadow.Transform(move);
                }
                _shadowPaths[index].Reset();
                _shadowPaths[index].AddPath(shadow, false);
            }
        }

        /// <summary>Key gap as a fraction of a key unit, exactly the board's value.</summary>
        private const float KeyGapUnit = 0.03f;

        /// <summary>Corner radius of a face, exactly the board's cap formula.</summary>
        private static float CornerRadius(float height)
        {
            return Math.Min(Theme.SF(4f), Math.Max(2f, height * 0.18f));
        }

        /// <summary>
        /// Rounded polygon: every corner is replaced by a quadratic arc of at most
        /// <paramref name="radius"/>, so a contour-following button gets the same
        /// rounded corners as a square cap.
        /// </summary>
        private static void BuildRounded(GraphicsPath path, PointF[] points, float radius)
        {
            path.Reset();
            if (points == null || points.Length < 3) return;

            List<PointF> clean = new List<PointF>(points.Length);
            for (int i = 0; i < points.Length; i++)
            {
                PointF current = points[i];
                if (clean.Count > 0)
                {
                    PointF last = clean[clean.Count - 1];
                    if (Math.Abs(last.X - current.X) < 0.01f
                        && Math.Abs(last.Y - current.Y) < 0.01f) continue;
                }
                clean.Add(current);
            }
            while (clean.Count > 2)
            {
                PointF first = clean[0];
                PointF last = clean[clean.Count - 1];
                if (Math.Abs(first.X - last.X) < 0.01f
                    && Math.Abs(first.Y - last.Y) < 0.01f) clean.RemoveAt(clean.Count - 1);
                else break;
            }

            int n = clean.Count;
            if (n < 3)
            {
                if (clean.Count > 0) path.AddPolygon(clean.ToArray());
                return;
            }
            if (radius < 0.5f)
            {
                path.AddPolygon(clean.ToArray());
                return;
            }

            PointF[] from = new PointF[n];
            PointF[] to = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                PointF previous = clean[(i + n - 1) % n];
                PointF current = clean[i];
                PointF next = clean[(i + 1) % n];
                float inLength = Dist(previous, current);
                float outLength = Dist(current, next);
                if (inLength < 0.01f || outLength < 0.01f)
                {
                    from[i] = current;
                    to[i] = current;
                    continue;
                }
                float r = Math.Min(radius, Math.Min(inLength, outLength) * 0.5f);
                from[i] = Lerp(current, previous, r / inLength);
                to[i] = Lerp(current, next, r / outLength);
            }

            path.StartFigure();
            path.AddLine(to[n - 1], from[0]);
            for (int i = 0; i < n; i++)
            {
                PointF corner = clean[i];
                path.AddBezier(from[i], corner, corner, to[i]);
                path.AddLine(to[i], from[(i + 1) % n]);
            }
            path.CloseFigure();
        }

        /// <summary>Moves every edge of a convex polygon inward by <paramref name="distance"/>.</summary>
        private static PointF[] Inset(PointF[] polygon, float distance)
        {
            int n = polygon.Length;
            if (n < 3 || distance <= 0f) return (PointF[])polygon.Clone();

            double area = 0.0;
            for (int i = 0; i < n; i++)
            {
                PointF a = polygon[i];
                PointF b = polygon[(i + 1) % n];
                area += (double)a.X * b.Y - (double)b.X * a.Y;
            }
            float sign = area >= 0 ? 1f : -1f;

            PointF[] result = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                PointF previous = polygon[(i + n - 1) % n];
                PointF current = polygon[i];
                PointF next = polygon[(i + 1) % n];
                PointF first = InwardNormal(previous, current, sign);
                PointF second = InwardNormal(current, next, sign);
                float mx = first.X + second.X;
                float my = first.Y + second.Y;
                float length = (float)Math.Sqrt(mx * mx + my * my);
                if (length < 0.0001f)
                {
                    result[i] = current;
                    continue;
                }
                mx /= length;
                my /= length;
                float cosine = first.X * mx + first.Y * my;
                if (cosine < 0.25f) cosine = 0.25f;
                float scale = distance / cosine;
                result[i] = new PointF(current.X + mx * scale, current.Y + my * scale);
            }
            return result;
        }

        private static PointF InwardNormal(PointF from, PointF to, float sign)
        {
            float dx = to.X - from.X;
            float dy = to.Y - from.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 0.0001f) return new PointF(0f, 0f);
            dx /= length;
            dy /= length;
            return new PointF(-dy * sign, dx * sign);
        }

        private static float Dist(PointF a, PointF b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static PointF Lerp(PointF a, PointF b, float t)
        {
            return new PointF(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }

        /// <summary>Sutherland–Hodgman clip against one axis-aligned half-plane.</summary>
        private static PointF[] ClipHalf(PointF[] polygon, bool horizontal, float value, bool keepLow)
        {
            if (polygon == null || polygon.Length < 3) return polygon;
            List<PointF> output = new List<PointF>(polygon.Length + 2);
            for (int i = 0; i < polygon.Length; i++)
            {
                PointF current = polygon[i];
                PointF next = polygon[(i + 1) % polygon.Length];
                float currentValue = horizontal ? current.Y : current.X;
                float nextValue = horizontal ? next.Y : next.X;
                bool currentIn = keepLow ? currentValue <= value : currentValue >= value;
                bool nextIn = keepLow ? nextValue <= value : nextValue >= value;
                if (currentIn) output.Add(current);
                if (currentIn != nextIn)
                {
                    float delta = nextValue - currentValue;
                    float t = Math.Abs(delta) < 0.0001f ? 0f : (value - currentValue) / delta;
                    output.Add(new PointF(current.X + (next.X - current.X) * t,
                        current.Y + (next.Y - current.Y) * t));
                }
            }
            return output.Count >= 3 ? output.ToArray() : polygon;
        }

        private PointF[] ScalePoints(PointF[] points, float ox, float oy)
        {
            PointF[] scaled = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++)
                scaled[i] = new PointF(ox + points[i].X * _unit, oy + points[i].Y * _unit);
            return scaled;
        }

        private static RectangleF BoundsOf(PointF[] points)
        {
            if (points == null || points.Length == 0) return RectangleF.Empty;
            float minX = points[0].X, maxX = points[0].X, minY = points[0].Y, maxY = points[0].Y;
            for (int i = 1; i < points.Length; i++)
            {
                if (points[i].X < minX) minX = points[i].X;
                if (points[i].X > maxX) maxX = points[i].X;
                if (points[i].Y < minY) minY = points[i].Y;
                if (points[i].Y > maxY) maxY = points[i].Y;
            }
            return new RectangleF(minX, minY, Math.Max(1f, maxX - minX), Math.Max(1f, maxY - minY));
        }

        private static PointF[] Translate(PointF[] points, float dx, float dy)
        {
            PointF[] moved = new PointF[points.Length];
            for (int i = 0; i < points.Length; i++)
                moved[i] = new PointF(points[i].X + dx, points[i].Y + dy);
            return moved;
        }

        private static Rectangle BandOf(PointF[] points)
        {
            RectangleF bounds = BoundsOf(points);
            if (bounds.Width <= 0f || bounds.Height <= 0f) return Rectangle.Empty;
            bounds.Inflate(4f, 6f);
            return Rectangle.Round(bounds);
        }

        private static int IndexOfZone(Keys key)
        {
            for (int i = 0; i < ZoneOrder.Length; i++)
                if (ZoneOrder[i] == key) return i;
            return -1;
        }

        /// <summary>Self-test hook: hit test in control coordinates.</summary>
        internal Keys HitTestForTest(Point point)
        {
            EnsureGeometry();
            return HitTest(point);
        }

        /// <summary>Self-test hook: device bounds of one zone.</summary>
        internal RectangleF ZoneBoundsForTest(Keys key)
        {
            EnsureGeometry();
            int index = IndexOfZone(key);
            return index < 0 ? RectangleF.Empty : _faceBounds[index];
        }

        /// <summary>Self-test hook: the gap the card puts on each side of a zone.</summary>
        internal float GapForTest
        {
            get { EnsureGeometry(); return _gap; }
        }

        /// <summary>Self-test hook: 3D depth of one zone.</summary>
        internal float DepthForTest(Keys key)
        {
            EnsureGeometry();
            int index = IndexOfZone(key);
            return index < 0 ? 0f : _faceDepth[index];
        }

        /// <summary>Self-test hook: bounds of the drawn frame outline.</summary>
        internal RectangleF FrameBoundsForTest()
        {
            EnsureGeometry();
            return _bodyPath.GetBounds();
        }

        /// <summary>
        /// Harness hook: where the lifted card sits for a pointer at
        /// <paramref name="pointer"/>, clamped the way it is painted.
        /// </summary>
        internal RectangleF GhostRectForTest(Point pointer)
        {
            EnsureGeometry();
            int index = IndexOfZone(_dragFromKey);
            if (index < 0 || _faceBounds[index].IsEmpty) return RectangleF.Empty;
            PointF topLeft = ClampedGhostTopLeft(new PointF(pointer.X, pointer.Y));
            return new RectangleF(topLeft.X, topLeft.Y, _faceBounds[index].Width,
                _faceBounds[index].Height);
        }

        /// <summary>Harness hook: the card the keyboard handed over, in client space.</summary>
        internal RectangleF ExternalGhostForTest()
        {
            return _externalShape == null ? RectangleF.Empty : KeyVisual.GhostBounds(_externalShape);
        }


        private Keys HitTest(Point point)
        {
            // While folding (and at the docked rail) artwork is only passing
            // through, so hot zones must not react to the pointer. The chevron
            // has its own hit rectangle and stays usable for a reversal.
            if (!_foldInteractive || !ClientRectangle.Contains(point)) return Keys.None;
            for (int i = 0; i < ZoneOrder.Length; i++)
            {
                if (_facePaths[i] == null) continue;
                if (_facePaths[i].IsVisible(point)) return ZoneOrder[i];
            }
            return Keys.None;
        }

        internal Keys ZoneAtScreen(Point screen)
        {
            if (!Visible) return Keys.None;
            if (!_foldInteractive) return Keys.None;
            EnsureGeometry();
            Keys key = HitTest(PointToClient(screen));
            return IsFavoriteKey(key) ? Keys.None : key;
        }

        // ---- paint -----------------------------------------------------------
        private static float Smooth01(float value)
        {
            if (value <= 0f) return 0f;
            if (value >= 1f) return 1f;
            return value * value * (3f - 2f * value);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Background);
            if (Width <= 0 || Height <= 0) return;
            EnsureGeometry();

            RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float cardRadius = Math.Min(Theme.SF(Theme.RadiusCard), Math.Min(Width, Height) / 2f);
            Theme.FillRound(g, card, cardRadius, Theme.Surface);

            float openness = CardFoldMotion.Clamp01(_openness);
            int pad = Theme.S(12);

            // Artwork is full-size and may be lagging to the right of the box
            // while it tucks into the dock. Clip it to the rounded face itself
            // (not just the rectangular window) so no slice can cross the rim.
            float artReveal = CardFoldMotion.MouseReveal(_openness);
            if (_openness > 0.001f)
            {
                GraphicsState state = g.Save();
                try
                {
                    using (GraphicsPath faceClip = Theme.Rounded(card, cardRadius))
                        g.SetClip(faceClip, CombineMode.Intersect);
                    if (artReveal > 0.001f)
                    {
                        DrawBody(g);
                        // Fade the complete artwork together rather than letting
                        // the right edge reveal chopped button labels. Drawing it
                        // opaque then veiling with the card surface is equivalent
                        // to alpha compositing over Theme.Surface, and keeps GDI
                        // text crisp at the fully visible endpoints.
                        if (artReveal < 0.999f)
                        {
                            using (SolidBrush veil = new SolidBrush(Color.FromArgb(
                                (int)Math.Round(255f * (1f - artReveal)), Theme.Surface)))
                                g.FillRectangle(veil, ClientRectangle);
                        }
                    }
                    if (_foldInteractive && _dragActive)
                    {
                        // Outside the card the target surface draws the lifted shape; a
                        // clipped half shape at the edge would only look broken.
                        if (ClientRectangle.Contains(Point.Round(_dragPoint)))
                            DrawOwnGhost(g);
                    }
                    else if (_foldInteractive && _externalActive && _externalShape != null)
                    {
                        KeyVisual.DrawGhost(g, _externalShape, _externalAction, _externalText,
                            _externalFontSize);
                    }
                }
                finally { g.Restore(state); }
            }

            // Open header and docked rail title share one continuous cross-fade.
            // Both use the live card surface as their invisible end, so no title
            // ever sits on a mismatched backing colour during a theme change.
            float headerStrength = Smooth01((openness - 0.12f) / 0.48f);
            if (headerStrength > 0.002f)
            {
                TextRenderer.DrawText(g, "鼠标", Theme.BodyStrong,
                    new Rectangle(pad, pad - Theme.S(2), Theme.S(80), _headerH),
                    Theme.Blend(Theme.Surface, Theme.TextPrimary, headerStrength),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, _mouseCount + " 条", Theme.Caption,
                    new Rectangle(pad, pad - Theme.S(2),
                        Math.Max(Theme.S(20), Width - pad * 2 - Theme.S(26)), _headerH),
                    Theme.Blend(Theme.Surface, Theme.TextTertiary, headerStrength),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
            }
            float railStrength = 1f - Smooth01(openness / 0.16f);
            if (railStrength > 0.002f) DrawRailTitle(g, railStrength);

            // Same quiet tide-line tint as the keyboard: strongest at mid-motion
            // and exactly zero once the spring has settled.
            Color border = _foldEnergy > 0.001f
                ? Theme.Blend(Theme.Stroke, Theme.Accent, 0.35f * _foldEnergy) : Theme.Stroke;
            Theme.StrokeRound(g, card, cardRadius, border, 1f);

            // A stationary top-right anchor for both states. Its rotation is
            // driven by the same openness as the outline, so it turns while the
            // card folds without swinging across the page.
            Color arrow = _hoverChevron ? Theme.TextPrimary : Theme.TextSecondary;
            if (_foldEnergy > 0.001f) arrow = Theme.Blend(arrow, Theme.Accent, 0.25f * _foldEnergy);
            DrawChevron(g, Width - Theme.SF(15f), 90f - 180f * openness, arrow);
        }

        private void DrawChevron(Graphics g, float cx, float rotation, Color color)
        {
            int pad = Theme.S(12);
            float cy = pad + _headerH / 2f;
            float half = Theme.SF(4f);
            float rise = Theme.SF(2.4f);

            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(rotation);
            using (Pen pen = new Pen(color, Theme.SF(1.5f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, -half, -rise, 0f, rise);
                g.DrawLine(pen, 0f, rise, half, -rise);
            }
            g.Restore(state);
        }

        /// <summary>
        /// Title of the docked rail. A rotated label cannot go through
        /// TextRenderer (GDI ignores the Graphics transform), so the rail stacks the
        /// two characters in the rightmost dock width instead of painting a rotated
        /// string. strength blends from the live card surface (0) to its visible ink (1).
        /// </summary>
        private void DrawRailTitle(Graphics g, float strength)
        {
            int pad = Theme.S(12);
            int line = Math.Max(1, Theme.LineHeight(Theme.Caption));
            int top = (int)(pad + _headerH / 2f) + Theme.S(20);
            int width = Math.Min(Width, Math.Max(1, _railWidth));
            int left = Width - width;
            string title = "鼠标";
            Color color = Theme.Blend(Theme.Surface, Theme.TextTertiary, strength);
            for (int i = 0; i < title.Length; i++)
            {
                TextRenderer.DrawText(g, title.Substring(i, 1), Theme.Caption,
                    new Rectangle(left, top + i * line, width, line), color,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }

        private void DrawBody(Graphics g)
        {
            using (SolidBrush b = new SolidBrush(Theme.Well)) g.FillPath(b, _bodyPath);
            using (Pen pen = new Pen(Theme.StrokeStrong, Math.Max(1f, _unit * 1.1f)))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, _bodyPath);
            }

            EnsureTextFonts();
            bool filtered = HasFilter;

            ZoneState[] states = new ZoneState[ZoneOrder.Length];
            Color[] fills = new Color[ZoneOrder.Length];
            Color[] edges = new Color[ZoneOrder.Length];
            Color[] labels = new Color[ZoneOrder.Length];
            Color[] actionColors = new Color[ZoneOrder.Length];

            for (int i = 0; i < ZoneOrder.Length; i++)
            {
                Keys key = ZoneOrder[i];
                ZoneState state = ComputeState(key);
                bool usedNeutral = !filtered && state.Count > 0;
                bool hovered = key == _hover || key == _dropTarget || key == _dragTarget;
                states[i] = state;
                fills[i] = KeyVisual.FaceColor(false, state.EnabledBound, state.DisabledOnly,
                    usedNeutral, hovered);
                edges[i] = KeyVisual.EdgeColor(false, state.EnabledBound, state.DisabledOnly,
                    usedNeutral);
                labels[i] = KeyVisual.TextColor(false, state.EnabledBound, state.DisabledOnly,
                    usedNeutral);
                actionColors[i] = KeyVisual.ActionColor(false, state.EnabledBound, state.DisabledOnly,
                    usedNeutral);
            }

            // Every 3D bottom first, then every face: a depth band can never paint
            // over the neighbouring key.
            for (int i = 0; i < ZoneOrder.Length; i++)
            {
                Color shadow = Theme.IsDark
                    ? Theme.Blend(fills[i], Color.Black, 0.55f)
                    : Theme.Blend(fills[i], Theme.StrokeStrong, 0.55f);
                using (SolidBrush b = new SolidBrush(shadow)) g.FillPath(b, _shadowPaths[i]);
            }

            for (int i = 0; i < ZoneOrder.Length; i++)
            {
                Keys key = ZoneOrder[i];
                ZoneState state = states[i];
                RectangleF bounds = _faceBounds[i];

                using (SolidBrush b = new SolidBrush(fills[i])) g.FillPath(b, _facePaths[i]);
                if (state.DisabledOnly)
                    KeyVisual.Hatch(g, _facePaths[i], KeyUnit);
                using (Pen pen = new Pen(edges[i], 1f))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, _facePaths[i]);
                }
                bool favorite = IsFavoriteKey(key);
                FavoriteVisualState favoriteState = FavoriteVisualState.None;
                if (_altHeld)
                {
                    if (favorite) favoriteState = FavoriteVisualState.Engaged;
                    else if (CanFavoriteKey(key))
                        favoriteState = key == _hover ? FavoriteVisualState.HoverHint : FavoriteVisualState.Hint;
                }
                else if (favorite) favoriteState = FavoriteVisualState.Resting;
                // Left/right buttons are clipped irregular polygons. They get their own
                // contour-clipped renderer and a shoulder-aware anchor; the rectangle
                // faces (middle button and wheel rows) keep the shared keycap painter.
                bool irregular = i == 0 || i == 1;
                // Backdrop first so labels stay on top of the warm wash instead of being veiled.
                if (favoriteState != FavoriteVisualState.None)
                {
                    if (irregular)
                        FavoriteVisual.DrawIrregularBackdrop(g, _facePaths[i], bounds, favoriteState, i == 0);
                    else
                        FavoriteVisual.DrawBackdrop(g, _facePaths[i], bounds, favoriteState);
                }
                DrawZoneText(g, key, bounds, state, labels[i], actionColors[i]);
                if (!filtered && state.Count > 0)
                {
                    EnsureBadgeFont(KeyUnit);
                    KeyVisual.DrawBadge(g, bounds, state.Count, KeyUnit, _badgeFont);
                }
                if (favoriteState != FavoriteVisualState.None)
                {
                    if (irregular)
                        FavoriteVisual.DrawIrregularForeground(g, _facePaths[i], bounds, favoriteState, i == 0);
                    else
                        FavoriteVisual.DrawForeground(g, _facePaths[i], bounds, favoriteState);
                }
                if (key == _favoriteBurstKey)
                {
                    int age = unchecked(Environment.TickCount - _favoriteBurstStart);
                    if (age >= 0 && age < 190)
                    {
                        if (irregular)
                            FavoriteVisual.DrawIrregularBurst(g, _facePaths[i], bounds, i == 0, age / 190f);
                        else
                            FavoriteVisual.DrawBurst(g, bounds, age / 190f);
                    }
                }

                if (key == _dropTarget || key == _dragTarget)
                {
                    using (Pen pen = new Pen(Theme.Accent, 2f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, _facePaths[i]);
                    }
                }
                if (key == _selected)
                {
                    using (Pen pen = new Pen(Theme.TextPrimary, 1.6f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, _facePaths[i]);
                    }
                }
                // The dragged key stays visible but dimmed, exactly like the board's
                // source cap: the veil goes over its label and selection ring too.
                if (_dragActive && key == _dragFromKey)
                {
                    using (SolidBrush dim = new SolidBrush(Theme.Alpha(Theme.Background, 170)))
                        g.FillPath(dim, _facePaths[i]);
                }
            }
        }

        /// <summary>
        /// Zone labels use the board's own fit ladder (KeyLabel.Plan +
        /// KeyActionText.Layout): the same pixel font, the same shrinking steps and
        /// the same "name above, action below" block. The action row only exists
        /// inside a chord; the neutral overview keeps the name alone.
        /// </summary>
        private void EnsureTextFonts()
        {
            float unit = KeyUnit;
            if (_labelFont != null && Math.Abs(_textUnit - unit) < 0.2f) return;
            _textUnit = unit;
            if (_labelFont != null) _labelFont.Dispose();
            if (_subFont != null) _subFont.Dispose();
            if (_tinyFont != null) _tinyFont.Dispose();
            if (_actionFonts != null)
            {
                for (int i = 0; i < _actionFonts.Length; i++) _actionFonts[i].Dispose();
                _actionFonts = null;
                _actionLines = null;
            }
            KeyLabel.CreateFonts(unit, out _labelFont, out _subFont, out _tinyFont);
            KeyActionText.BuildLadder(unit, out _actionFonts, out _actionLines);
        }

        private void DrawZoneText(Graphics g, Keys key, RectangleF bounds, ZoneState state, Color color,
            Color actionColor)
        {
            KeyActionLayout layout = ZoneLayout(key);
            if (layout != null)
            {
                KeyVisual.DrawActionLayout(g, bounds, layout, color, actionColor, false);
                return;
            }
            KeyVisual.DrawLabel(g, ZoneName(key), bounds, color, _labelFont, _subFont, _tinyFont);
        }

        /// <summary>
        /// The visible face of one zone as a flattened polygon, in client space. Used
        /// for the lifted card so the ghost keeps the rounded outline of the key it
        /// came from (a hard polygon would look like a different shape).
        /// </summary>
        private PointF[] FlattenedFace(int index)
        {
            if (index < 0 || _facePoints[index] == null) return null;
            using (GraphicsPath path = new GraphicsPath())
            {
                BuildRounded(path, _facePoints[index], _radii[index]);
                path.Flatten();
                return path.PathPoints;
            }
        }

        /// <summary>
        /// The action layout a zone paints: the same fitted text and font the card
        /// uses while the zone sits still, so the lifted card can show the action
        /// line in exactly the same place and size.
        /// </summary>
        private KeyActionLayout ZoneLayout(Keys key)
        {
            int index = IndexOfZone(key);
            if (index < 0 || _faceBounds[index].IsEmpty) return null;
            ZoneState state = ComputeState(key);
            string action = HasFilter ? state.Action : null;
            EnsureTextFonts();
            RectangleF bounds = _faceBounds[index];
            KeyCap cap = new KeyCap(key, ZoneName(key), 0f, 0f, 1f);
            return KeyActionText.Layout(cap, Math.Max(1, (int)bounds.Width + 2), bounds.Height,
                KeyUnit, _labelFont, _subFont, _tinyFont, _actionFonts, _actionLines, action);
        }

        /// <summary>
        /// The lifted card of one zone placed with its face at
        /// <paramref name="topLeft"/> (client space): the zone's rounded outline plus
        /// its action line where the zone paints it. Only the zone name is dropped.
        /// </summary>
        private DragGhostCard GhostCardAt(int index, PointF topLeft)
        {
            PointF[] shape = FlattenedFace(index);
            if (shape == null) return null;
            RectangleF bounds = _faceBounds[index];
            float dx = topLeft.X - bounds.X;
            float dy = topLeft.Y - bounds.Y;

            DragGhostCard card = new DragGhostCard();
            card.Shape = Translate(shape, dx, dy);
            KeyActionLayout layout = ZoneLayout(ZoneOrder[index]);
            if (layout != null && layout.HasAction)
            {
                card.Action = layout.ActionText ?? "";
                card.FontSize = layout.ActionFont == null ? 0f : layout.ActionFont.Size;
                card.Text = KeyVisual.ActionRowRect(new RectangleF(topLeft.X, topLeft.Y,
                    bounds.Width, bounds.Height), layout);
            }
            return card;
        }

        /// <summary>
        /// Top-left the card has while it follows the pointer: the point the user
        /// grabbed stays under the cursor, exactly like a dragged keycap. Centring the
        /// card instead would put the cursor on top of its own action line. This is
        /// the raw position; the card is clamped where it is painted.
        /// </summary>
        private PointF GhostTopLeft(PointF pointer)
        {
            return new PointF(pointer.X - _dragGrab.X, pointer.Y - _dragGrab.Y);
        }

        /// <summary>
        /// Where this card paints the lifted zone: clamped to the card's edge, the
        /// same clamp the board applies to its caps, so a zone never slides half out
        /// of its own surface.
        /// </summary>
        private PointF ClampedGhostTopLeft(PointF pointer)
        {
            int index = IndexOfZone(_dragFromKey);
            if (index < 0 || _faceBounds[index].IsEmpty) return GhostTopLeft(pointer);
            return GhostPlacement.Clamp(GhostTopLeft(pointer), _faceBounds[index].Size,
                ClientSize);
        }

        /// <summary>
        /// The lifted card is the zone itself: same outline, same shadow, accent
        /// border, and only the action line (the zone name is hidden while
        /// dragging, exactly like the board hides the key symbol).
        /// </summary>
        private void DrawOwnGhost(Graphics g)
        {
            DragGhostCard card = GhostCardAt(IndexOfZone(_dragFromKey),
                ClampedGhostTopLeft(_dragPoint));
            if (card == null) return;
            KeyVisual.DrawGhost(g, card.Shape, card.Action, card.Text, card.FontSize);
        }

        /// <summary>
        /// The same card in screen coordinates, so the surface under the pointer can
        /// paint it at the identical place and size.
        /// </summary>
        private DragGhostCard GhostCardOnScreen(Keys key, Point screenPoint)
        {
            DragGhostCard card = GhostCardAt(IndexOfZone(key),
                GhostTopLeft(PointToClient(screenPoint)));
            if (card == null) return null;
            Point origin = PointToScreen(Point.Empty);
            for (int i = 0; i < card.Shape.Length; i++)
                card.Shape[i] = new PointF(card.Shape[i].X + origin.X, card.Shape[i].Y + origin.Y);
            if (card.Text.Width > 0 && card.Text.Height > 0)
                card.Text = new Rectangle(card.Text.X + origin.X, card.Text.Y + origin.Y,
                    card.Text.Width, card.Text.Height);
            return card;
        }

        private void EnsureBadgeFont(float unit)
        {
            if (_badgeFont != null && Math.Abs(_badgeFontUnit - unit) < 0.01f) return;
            if (_badgeFont != null) _badgeFont.Dispose();
            _badgeFont = KeyVisual.CreateBadgeFont(unit);
            _badgeFontUnit = unit;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_badgeFont != null) { _badgeFont.Dispose(); _badgeFont = null; }
                if (_labelFont != null) { _labelFont.Dispose(); _labelFont = null; }
                if (_subFont != null) { _subFont.Dispose(); _subFont = null; }
                if (_tinyFont != null) { _tinyFont.Dispose(); _tinyFont = null; }
                if (_actionFonts != null)
                {
                    for (int i = 0; i < _actionFonts.Length; i++) _actionFonts[i].Dispose();
                    _actionFonts = null;
                }
                for (int i = 0; i < _facePaths.Length; i++)
                {
                    _facePaths[i].Dispose();
                    _shadowPaths[i].Dispose();
                }
                _bodyPath.Dispose();
                if (_favoriteTimer != null) { _favoriteTimer.Stop(); _favoriteTimer.Dispose(); _favoriteTimer = null; }
            }
            base.Dispose(disposing);
        }

        // ---- state -----------------------------------------------------------
        private ZoneState ComputeState(Keys key)
        {
            ZoneState state = new ZoneState();
            bool filtered = HasFilter;
            foreach (KeyMapping mapping in _mappings)
            {
                if (mapping == null) continue;
                if (((Keys)mapping.Key & Keys.KeyCode) != (key & Keys.KeyCode)) continue;
                state.Count++;
                if (filtered)
                {
                    if (!KeyboardFilter.Exact(mapping, _filterCaps, _filterCtrl, _filterAlt,
                        _filterShift, _filterWin)) continue;
                    // Disabled rows still count: a chord whose only shortcut is
                    // turned off must hatch, exactly like its keycap.
                    state.ExactCount++;
                    if (!mapping.Enabled) continue;
                    state.ExactEnabled++;
                    if (state.Action == null) state.Action = Describe(mapping);
                }
                else if (mapping.Enabled && state.Action == null)
                {
                    state.Action = Describe(mapping);
                }
            }
            if (filtered && state.ExactCount == 0 && state.Count > 0)
            {
                state.Action = null;
                return state;
            }
            state.EnabledBound = filtered && state.ExactEnabled > 0;
            state.DisabledOnly = filtered && state.ExactCount > 0 && state.ExactEnabled == 0;
            return state;
        }

        private static string Describe(KeyMapping mapping)
        {
            string note = mapping.Note == null ? "" : mapping.Note.Trim();
            if (note.Length > 0 && ActionCatalog.SupportsNote(mapping.Action)) return note;
            return mapping.ActionText;
        }

        // ---- input -----------------------------------------------------------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            EnsureGeometry();
            _dragArmed = false;
            _dragActive = false;
            if (e.Button == MouseButtons.Right) return;

            _chevronDown = _chevronHit.Contains(e.Location);
            if (_chevronDown) return;

            Keys key = HitTest(e.Location);
            if (key == Keys.None) return;
            if (e.Button == MouseButtons.Left && (Control.ModifierKeys & Keys.Alt) == Keys.Alt)
            {
                _altHeld = true;
                _favoritePending = key;
                _hover = key;
                _dragArmed = false;
                _dragActive = false;
                _pressKey = key;
                _lastClickKey = Keys.None;
                _lastClickTick = 0;
                Capture = true;
                UpdatePointerCursor();
                Invalidate();
                return;
            }
            _favoritePending = Keys.None;
            _pressKey = key;
            _pressPoint = e.Location;
            _dragPoint = new PointF(e.Location.X, e.Location.Y);
            // Every zone lifts inside a chord, including one that carries nothing:
            // a button with no shortcut still has to answer the press like a keycap
            // instead of sitting there dead. Dropping it moves nothing, exactly like
            // an empty key on the board.
            if (HasFilter && !IsFavoriteKey(key))
            {
                _dragArmed = true;
                _dragActive = false;
                _dragFromKey = key;
                _dragTarget = Keys.None;
                // Keep the grab point: the card follows the pointer with the same
                // offset the zone had under the cursor when the drag started.
                int grabIndex = IndexOfZone(key);
                RectangleF grabFace = grabIndex < 0 ? RectangleF.Empty : _faceBounds[grabIndex];
                _dragGrab = new PointF(e.Location.X - grabFace.X, e.Location.Y - grabFace.Y);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            if (_favoritePending != Keys.None)
            {
                Keys hot = HitTest(e.Location);
                if (hot != _hover)
                {
                    Keys previous = _hover;
                    _hover = hot;
                    InvalidateZones(previous, hot);
                }
                UpdatePointerCursor();
                return;
            }

            if (_dragArmed)
            {
                if (!_dragActive)
                {
                    if (Math.Abs(e.X - _pressPoint.X) < DragThreshold
                        && Math.Abs(e.Y - _pressPoint.Y) < DragThreshold) return;
                    _dragActive = true;
                    _dragDirtyValid = false;
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                    _hover = Keys.None;
                }
                _dragPoint = new PointF(e.X, e.Y);

                // Inside the card a drop lands on another zone (the board behaves the
                // same way with its own caps); outside it the pointer's surface is
                // asked for a target.
                bool inside = ClientRectangle.Contains(e.Location);
                Keys target = Keys.None;
                if (!inside && ExternalDropTarget != null)
                    target = ExternalDropTarget(PointToScreen(e.Location));
                else if (inside)
                    target = InternalDropTarget(e.Location);
                if (target != _dragTarget)
                {
                    _dragTarget = target;
                    if (ExternalTargetChanged != null) ExternalTargetChanged(target);
                }
                if (DragPointerMoved != null)
                {
                    Point screen = PointToScreen(e.Location);
                    DragPointerMoved(GhostCardOnScreen(_dragFromKey, screen), screen, !inside);
                }
                // Repaint only the band the source, the target and the lifted card
                // occupy; the board's drag does exactly this.
                InvalidateDragBand();
                return;
            }

            Keys hit = HitTest(e.Location);
            bool overChevron = _chevronHit.Contains(e.Location);
            if (hit != _hover || overChevron != _hoverChevron)
            {
                Keys previousHit = _hover;
                bool previousChevron = _hoverChevron;
                _hover = hit;
                _hoverChevron = overChevron;
                UpdatePointerCursor();
                if (hit != previousHit) InvalidateZones(previousHit, hit);
                if (overChevron != previousChevron) InvalidateChevron();
            }
        }

        /// <summary>The other zone under the pointer that can receive the drop.</summary>
        private Keys InternalDropTarget(Point point)
        {
            Keys hit = HitTest(point);
            if (hit == Keys.None || hit == _dragFromKey) return Keys.None;
            if (IsFavoriteKey(hit)) return Keys.None;
            return hit;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_dragActive) return;
            if (_favoritePending != Keys.None) return;
            if (_hover != Keys.None || _hoverChevron)
            {
                Keys previous = _hover;
                bool previousChevron = _hoverChevron;
                _hover = Keys.None;
                _hoverChevron = false;
                Cursor = Cursors.Default;
                if (previous != Keys.None) InvalidateZones(previous, Keys.None);
                if (previousChevron) InvalidateChevron();
            }
        }

        private void InvalidateChevron()
        {
            Rectangle band = _chevronHit;
            if (band.IsEmpty) return;
            band.Inflate(6, 6);
            Invalidate(band);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Right)
            {
                EnsureGeometry();
                Keys contextKey = HitTest(e.Location);
                if (contextKey != Keys.None && ZoneContextRequested != null)
                    ZoneContextRequested(contextKey);
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            if (_favoritePending != Keys.None)
            {
                Keys pending = _favoritePending;
                _favoritePending = Keys.None;
                _pressKey = Keys.None;
                if (Capture) Capture = false;
                Keys hit = HitTest(e.Location);
                _hover = hit;
                bool stillAlt = (Control.ModifierKeys & Keys.Alt) == Keys.Alt;
                if (stillAlt && hit == pending)
                {
                    bool wasFavorite = IsFavoriteKey(pending);
                    bool eligible = CanFavoriteKey(pending);
                    Action<Keys> handler = FavoriteToggleRequested;
                    if (handler != null) handler(pending);
                    if (!wasFavorite && eligible && Motion.AnimationsEnabled)
                    {
                        _favoriteBurstKey = pending;
                        _favoriteBurstStart = Environment.TickCount;
                    }
                }
                UpdatePointerCursor();
                Invalidate();
                return;
            }

            if (_chevronDown)
            {
                _chevronDown = false;
                if (_chevronHit.Contains(e.Location))
                {
                    // The page owns the animation, so ask for the state instead of
                    // snapping the card to it.
                    bool collapse = !Collapsed;
                    if (CollapseRequested != null) CollapseRequested(collapse);
                    else
                    {
                        Openness = collapse ? 0f : 1f;
                        FoldInteractive = !collapse;
                    }
                }
                return;
            }

            Keys pressed = _pressKey;
            bool moved = _dragActive;
            Keys target = _dragTarget;
            Keys from = _dragFromKey;
            _pressKey = Keys.None;

            if (moved)
            {
                EndDrag();
                if (target != Keys.None && ZoneDropped != null) ZoneDropped(from, target);
                _lastClickKey = Keys.None;
                _lastClickTick = 0;
                return;
            }

            EndDrag();
            if (pressed == Keys.None) return;
            if (HitTest(e.Location) != pressed) return;
            ApplyZoneClick(pressed);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (_favoritePending != Keys.None && !Capture)
            {
                _favoritePending = Keys.None;
                UpdatePointerCursor();
                Invalidate();
                return;
            }
            if (!_dragActive || Capture) return;
            Keys target = _dragTarget;
            Keys from = _dragFromKey;
            EndDrag();
            if (target != Keys.None && ZoneDropped != null) ZoneDropped(from, target);
            _lastClickKey = Keys.None;
            _lastClickTick = 0;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            if ((Control.ModifierKeys & Keys.Alt) == Keys.Alt || _favoritePending != Keys.None) return;
            Keys key = HitTest(e.Location);
            if (key != Keys.None && ZoneActivated != null) ZoneActivated(key);
        }

        /// <summary>Aborts an in-flight mouse drag without committing a drop (used when folding starts).</summary>
        internal void CancelDragForFold()
        {
            if (_dragArmed || _dragActive) EndDrag();
            if (_externalActive)
            {
                _externalActive = false;
                _externalShape = null;
                Invalidate();
            }
        }

        private void EndDrag()
        {
            Rectangle band = _dragDirtyValid ? _dragDirty : Rectangle.Empty;
            bool wasActive = _dragActive;
            _dragArmed = false;
            _dragActive = false;
            _dragFromKey = Keys.None;
            _dragTarget = Keys.None;
            _dragDirtyValid = false;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            if (wasActive && ExternalTargetChanged != null) ExternalTargetChanged(Keys.None);
            if (wasActive && DragFinished != null) DragFinished();
            if (wasActive)
            {
                if (band.Width > 0 && band.Height > 0)
                {
                    band.Inflate(6, 8);
                    Invalidate(band);
                }
                else
                {
                    Invalidate();
                }
            }
        }

        /// <summary>Repaints only the band the drag visuals occupy (old ∪ new).</summary>
        private void InvalidateDragBand()
        {
            if (!_dragActive)
            {
                Invalidate();
                return;
            }
            Rectangle now = DragBand();
            Rectangle band = _dragDirtyValid ? Rectangle.Union(_dragDirty, now) : now;
            band.Inflate(6, 8);
            if (band.Width > 0 && band.Height > 0) Invalidate(band);
            _dragDirty = now;
            _dragDirtyValid = true;
        }

        /// <summary>Source zone, drop target zone and the lifted card, in client space.</summary>
        private Rectangle DragBand()
        {
            Rectangle band = Rectangle.Empty;
            int from = IndexOfZone(_dragFromKey);
            if (from >= 0 && !_faceBounds[from].IsEmpty)
                band = Rectangle.Round(_faceBounds[from]);
            int to = IndexOfZone(_dragTarget);
            if (to >= 0 && !_faceBounds[to].IsEmpty)
            {
                Rectangle target = Rectangle.Round(_faceBounds[to]);
                band = band.IsEmpty ? target : Rectangle.Union(band, target);
            }
            if (_dragActive)
            {
                Rectangle ghost = GhostBand();
                if (!ghost.IsEmpty)
                    band = band.IsEmpty ? ghost : Rectangle.Union(band, ghost);
            }
            return band;
        }

        /// <summary>
        /// Band of the lifted card this card is painting right now: its own while a
        /// zone is dragged, the handed-over one while a keycap is dragged over it.
        /// </summary>
        private Rectangle GhostBand()
        {
            int from = _dragActive ? IndexOfZone(_dragFromKey) : -1;
            if (from >= 0 && !_faceBounds[from].IsEmpty)
            {
                RectangleF face = _faceBounds[from];
                PointF topLeft = ClampedGhostTopLeft(_dragPoint);
                RectangleF moved = new RectangleF(topLeft.X, topLeft.Y, face.Width, face.Height);
                moved.Inflate(4f, 8f);
                return Rectangle.Round(moved);
            }
            return _externalShape == null ? Rectangle.Empty : BandOf(_externalShape);
        }

        private void ApplyZoneClick(Keys key)
        {
            int tick = Environment.TickCount;
            bool chord = HasFilter;
            bool second = chord && key == _lastClickKey && _lastClickTick != 0
                && tick - _lastClickTick >= 0 && tick - _lastClickTick <= DoubleClickMs;

            _lastClickKey = chord ? key : Keys.None;
            _lastClickTick = chord ? tick : 0;

            if (second)
            {
                if (_selected != key)
                {
                    _selected = key;
                    Invalidate();
                    if (ZoneClicked != null) ZoneClicked(key);
                }
                return;
            }
            if (ZoneClicked != null) ZoneClicked(key);
        }
    }
}
