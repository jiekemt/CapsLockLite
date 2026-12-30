using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Web.Script.Serialization;

namespace CapsLockLite
{
    /// <summary>One geometric primitive of a market icon. No colours are carried in data.</summary>
    internal sealed class MarketIconShape
    {
        public string Type { get; set; }
        public string Paint { get; set; }
        public List<PointF> Points { get; set; }
        public float Width { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float W { get; set; }
        public float H { get; set; }
        public float Radius { get; set; }
        public float Cx { get; set; }
        public float Cy { get; set; }
        public float R { get; set; }
        public float StartAngle { get; set; }
        public float SweepAngle { get; set; }

        public MarketIconShape()
        {
            Type = "";
            Paint = "stroke";
            Points = new List<PointF>();
        }
    }

    /// <summary>
    /// Theme-aware vector icon embedded in a reviewed market registry entry. The
    /// payload is pure geometry (viewBox + stroke + shapes); the client owns every
    /// colour, so all marketplace icons share one visual language and arrive with
    /// the registry in a single request.
    /// </summary>
    internal sealed class MarketIcon
    {
        public const int DefaultViewBox = 64;
        public const float DefaultStroke = 4.2f;
        public const int MaxShapes = 64;
        public const int MaxPoints = 256;

        public int ViewBox { get; private set; }
        public float Stroke { get; private set; }
        public List<MarketIconShape> Shapes { get; private set; }

        public MarketIcon()
        {
            ViewBox = DefaultViewBox;
            Stroke = DefaultStroke;
            Shapes = new List<MarketIconShape>();
        }

        internal static bool TryParseJson(string json, out MarketIcon icon, out string error)
        {
            icon = null;
            error = "";
            if (string.IsNullOrEmpty(json)) { error = "icon 数据为空。"; return false; }
            object raw;
            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 64 * 1024;
                raw = serializer.DeserializeObject(json);
            }
            catch (Exception)
            {
                error = "icon JSON 无效。";
                return false;
            }
            return TryParse(raw, out icon, out error);
        }

        internal static bool TryParse(object raw, out MarketIcon icon, out string error)
        {
            icon = null;
            error = "";
            Dictionary<string, object> obj = raw as Dictionary<string, object>;
            if (obj == null) { error = "icon 必须是对象。"; return false; }
            if (!OnlyKeys(obj, "viewBox", "stroke", "shapes"))
            {
                error = "icon 含有未知字段。";
                return false;
            }
            int viewBox = DefaultViewBox;
            if (obj.ContainsKey("viewBox"))
            {
                object rawViewBox = obj["viewBox"];
                int parsedViewBox;
                if (!(rawViewBox is int) || (parsedViewBox = (int)rawViewBox) < 24 || parsedViewBox > 128)
                {
                    error = "icon.viewBox 必须是 24–128 的整数。";
                    return false;
                }
                viewBox = parsedViewBox;
            }
            float stroke = DefaultStroke;
            if (obj.ContainsKey("stroke"))
            {
                if (!ReadNumber(obj["stroke"], out stroke) || stroke < 1f || stroke > 8f)
                {
                    error = "icon.stroke 必须在 1–8 之间。";
                    return false;
                }
            }
            object rawShapes;
            object[] shapes;
            if (!obj.TryGetValue("shapes", out rawShapes) || (shapes = rawShapes as object[]) == null
                || shapes.Length < 1 || shapes.Length > MaxShapes)
            {
                error = "icon.shapes 必须包含 1–" + MaxShapes + " 个图形。";
                return false;
            }
            MarketIcon result = new MarketIcon();
            result.ViewBox = viewBox;
            result.Stroke = stroke;
            int totalPoints = 0;
            for (int i = 0; i < shapes.Length; i++)
            {
                Dictionary<string, object> shapeObj = shapes[i] as Dictionary<string, object>;
                if (shapeObj == null) { error = "icon.shapes[" + i + "] 必须是对象。"; return false; }
                MarketIconShape shape;
                string shapeError;
                if (!TryParseShape(shapeObj, viewBox, out shape, out shapeError))
                {
                    error = "icon.shapes[" + i + "]：" + shapeError;
                    return false;
                }
                totalPoints += shape.Points.Count;
                if (totalPoints > MaxPoints) { error = "icon 的总点数超过上限。"; return false; }
                result.Shapes.Add(shape);
            }
            icon = result;
            return true;
        }

        private static bool TryParseShape(Dictionary<string, object> obj, int viewBox,
            out MarketIconShape shape, out string error)
        {
            shape = null;
            error = "";
            string type = ReadString(obj, "type");
            if (type != "line" && type != "polygon" && type != "circle" && type != "rect" && type != "arc")
            {
                error = "不支持的图形类型。";
                return false;
            }
            string paint = obj.ContainsKey("paint") ? ReadString(obj, "paint") : "stroke";
            if (paint != "stroke" && paint != "tint" && paint != "solid")
            {
                error = "paint 只能是 stroke、tint 或 solid。";
                return false;
            }
            float width = 0f;
            if (obj.ContainsKey("width"))
            {
                if (!ReadNumber(obj["width"], out width) || width < 1f || width > 14f)
                {
                    error = "width 必须在 1–14 之间。";
                    return false;
                }
            }
            MarketIconShape result = new MarketIconShape();
            result.Type = type;
            result.Paint = paint;
            result.Width = width;
            float x, y, w, h, r, cx, cy, start, sweep;
            switch (type)
            {
                case "line":
                case "polygon":
                {
                    if (!OnlyKeys(obj, "type", "points", "paint", "width"))
                    {
                        error = "含未知字段。";
                        return false;
                    }
                    if (paint != "stroke" && type == "line")
                    {
                        error = "line 只支持 stroke。";
                        return false;
                    }
                    object rawPoints = obj.ContainsKey("points") ? obj["points"] : null;
                    object[] points = rawPoints as object[];
                    int min = type == "polygon" ? 3 : 2;
                    if (points == null || points.Length < min || points.Length > 64)
                    {
                        error = "points 数量无效。";
                        return false;
                    }
                    for (int p = 0; p < points.Length; p++)
                    {
                        object[] pair = points[p] as object[];
                        float px, py;
                        if (pair == null || pair.Length != 2 || !ReadNumber(pair[0], out px) || !ReadNumber(pair[1], out py)
                            || px < 0f || px > viewBox || py < 0f || py > viewBox)
                        {
                            error = "point 必须位于 viewBox 范围内。";
                            return false;
                        }
                        result.Points.Add(new PointF(px, py));
                    }
                    break;
                }
                case "circle":
                {
                    if (!OnlyKeys(obj, "type", "cx", "cy", "r", "paint", "width")
                        || !ReadNumber(obj.ContainsKey("cx") ? obj["cx"] : null, out cx)
                        || !ReadNumber(obj.ContainsKey("cy") ? obj["cy"] : null, out cy)
                        || !ReadNumber(obj.ContainsKey("r") ? obj["r"] : null, out r))
                    {
                        error = "circle 字段无效。";
                        return false;
                    }
                    if (r < 0.5f || r > viewBox / 2f || cx < r || cx > viewBox - r || cy < r || cy > viewBox - r)
                    {
                        error = "circle 超出 viewBox 范围。";
                        return false;
                    }
                    result.Cx = cx; result.Cy = cy; result.R = r;
                    break;
                }
                case "rect":
                {
                    if (!OnlyKeys(obj, "type", "x", "y", "w", "h", "r", "paint", "width")
                        || !ReadNumber(obj.ContainsKey("x") ? obj["x"] : null, out x)
                        || !ReadNumber(obj.ContainsKey("y") ? obj["y"] : null, out y)
                        || !ReadNumber(obj.ContainsKey("w") ? obj["w"] : null, out w)
                        || !ReadNumber(obj.ContainsKey("h") ? obj["h"] : null, out h))
                    {
                        error = "rect 字段无效。";
                        return false;
                    }
                    r = 0f;
                    if (obj.ContainsKey("r") && !ReadNumber(obj["r"], out r))
                    {
                        error = "rect.r 无效。";
                        return false;
                    }
                    if (w <= 0f || h <= 0f || x < 0f || y < 0f || x + w > viewBox || y + h > viewBox
                        || r < 0f || r > Math.Min(w, h) / 2f)
                    {
                        error = "rect 超出 viewBox 范围或圆角无效。";
                        return false;
                    }
                    result.X = x; result.Y = y; result.W = w; result.H = h; result.Radius = r;
                    break;
                }
                case "arc":
                {
                    if (!OnlyKeys(obj, "type", "cx", "cy", "r", "start", "sweep", "paint", "width")
                        || !ReadNumber(obj.ContainsKey("cx") ? obj["cx"] : null, out cx)
                        || !ReadNumber(obj.ContainsKey("cy") ? obj["cy"] : null, out cy)
                        || !ReadNumber(obj.ContainsKey("r") ? obj["r"] : null, out r)
                        || !ReadNumber(obj.ContainsKey("start") ? obj["start"] : null, out start)
                        || !ReadNumber(obj.ContainsKey("sweep") ? obj["sweep"] : null, out sweep))
                    {
                        error = "arc 字段无效。";
                        return false;
                    }
                    if (paint != "stroke" || r < 0.5f || r > viewBox / 2f || cx < r || cx > viewBox - r
                        || cy < r || cy > viewBox - r || start < -360f || start > 360f || sweep < 1f || sweep > 360f)
                    {
                        error = "arc 超出 viewBox 范围或只支持 stroke。";
                        return false;
                    }
                    result.Cx = cx; result.Cy = cy; result.R = r; result.StartAngle = start; result.SweepAngle = sweep;
                    break;
                }
            }
            shape = result;
            return true;
        }

        private static bool OnlyKeys(Dictionary<string, object> obj, params string[] allowed)
        {
            foreach (string key in obj.Keys)
            {
                bool found = false;
                for (int i = 0; i < allowed.Length; i++) if (allowed[i] == key) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }

        private static string ReadString(Dictionary<string, object> obj, string key)
        {
            object raw;
            if (!obj.TryGetValue(key, out raw) || !(raw is string)) return "";
            return (string)raw;
        }

        private static bool ReadNumber(object raw, out float value)
        {
            value = 0f;
            if (raw is int) { value = (int)raw; return true; }
            if (raw is long) { value = (long)raw; return true; }
            if (raw is float) { value = (float)raw; return !float.IsNaN(value) && !float.IsInfinity(value); }
            if (raw is decimal)
            {
                decimal m = (decimal)raw;
                if (m < -100000m || m > 100000m) return false;
                value = (float)m;
                return true;
            }
            if (raw is double)
            {
                double d = (double)raw;
                if (double.IsNaN(d) || double.IsInfinity(d) || d < -100000d || d > 100000d) return false;
                value = (float)d;
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Renders a <see cref="MarketIcon"/> on a 4x supersampled canvas and downsamples
    /// it to the exact row icon size. The tile, border and every glyph shape are
    /// coloured from the active theme; icon data never supplies colours.
    /// </summary>
    internal static class MarketIconRenderer
    {
        private const int Scale = 4;
        private const int GlyphInsetPercent = 20;
        private const int TintAlpha = 50;

        internal static Bitmap Render(MarketIcon icon, int size, Color tileFill, Color ink,
            Color tileBorder, float radius, float borderWidth)
        {
            if (icon == null || size <= 0 || icon.Shapes == null || icon.Shapes.Count == 0) return null;
            int hi = size * Scale;
            try
            {
                using (Bitmap high = new Bitmap(hi, hi, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(high))
                    using (GraphicsPath tile = Theme.Rounded(new RectangleF(0f, 0f, hi, hi),
                        Math.Max(0f, Math.Min(hi / 2f, radius * Scale))))
                    using (SolidBrush tileBrush = new SolidBrush(tileFill))
                    {
                        g.Clear(Color.Transparent);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.FillPath(tileBrush, tile);
                        if (borderWidth > 0f && tileBorder.A > 0)
                        {
                            float borderHi = Math.Max(1f, borderWidth * Scale);
                            float inset = borderHi / 2f;
                            float outerRadius = Math.Max(0f, Math.Min(hi / 2f, radius * Scale));
                            using (GraphicsPath ring = Theme.Rounded(new RectangleF(inset, inset, hi - borderHi, hi - borderHi),
                                Math.Max(1f, outerRadius - inset)))
                            using (Pen pen = new Pen(tileBorder, borderHi))
                            {
                                pen.Alignment = PenAlignment.Center;
                                pen.LineJoin = LineJoin.Round;
                                g.DrawPath(pen, ring);
                            }
                        }
                        float insetPx = hi * GlyphInsetPercent / 100f;
                        float unit = (hi - insetPx * 2f) / Math.Max(1, icon.ViewBox);
                        Color tint = Color.FromArgb(TintAlpha, ink.R, ink.G, ink.B);
                        for (int i = 0; i < icon.Shapes.Count; i++)
                            PaintShape(g, icon, icon.Shapes[i], insetPx, unit, ink, tint);
                    }
                    Bitmap result = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
                    using (Graphics rg = Graphics.FromImage(result))
                    {
                        rg.Clear(Color.Transparent);
                        rg.CompositingMode = CompositingMode.SourceCopy;
                        rg.CompositingQuality = CompositingQuality.HighQuality;
                        rg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        rg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        rg.SmoothingMode = SmoothingMode.HighQuality;
                        rg.DrawImage(high, new Rectangle(0, 0, size, size), 0, 0, hi, hi, GraphicsUnit.Pixel);
                    }
                    return result;
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("插件市场矢量图标渲染失败：" + ex.Message);
                return null;
            }
        }

        private static void PaintShape(Graphics g, MarketIcon icon, MarketIconShape shape,
            float inset, float unit, Color ink, Color tint)
        {
            float width = Math.Max(1f, (shape.Width > 0f ? shape.Width : icon.Stroke) * unit);
            Color fill = shape.Paint == "solid" ? ink : tint;
            switch (shape.Type)
            {
                case "line":
                {
                    if (shape.Points.Count < 2) return;
                    PointF[] points = ToPoints(shape.Points, inset, unit);
                    using (Pen pen = CreatePen(ink, width)) g.DrawLines(pen, points);
                    break;
                }
                case "polygon":
                {
                    if (shape.Points.Count < 3) return;
                    PointF[] points = ToPoints(shape.Points, inset, unit);
                    if (shape.Paint == "stroke")
                    {
                        using (Pen pen = CreatePen(ink, width)) g.DrawPolygon(pen, points);
                    }
                    else
                    {
                        using (SolidBrush brush = new SolidBrush(fill)) g.FillPolygon(brush, points);
                    }
                    break;
                }
                case "circle":
                {
                    RectangleF bounds = new RectangleF(inset + (shape.Cx - shape.R) * unit,
                        inset + (shape.Cy - shape.R) * unit, shape.R * 2f * unit, shape.R * 2f * unit);
                    if (shape.Paint == "stroke")
                    {
                        using (Pen pen = CreatePen(ink, width)) g.DrawEllipse(pen, bounds);
                    }
                    else
                    {
                        using (SolidBrush brush = new SolidBrush(fill)) g.FillEllipse(brush, bounds);
                    }
                    break;
                }
                case "rect":
                {
                    RectangleF bounds = new RectangleF(inset + shape.X * unit, inset + shape.Y * unit,
                        shape.W * unit, shape.H * unit);
                    using (GraphicsPath path = Theme.Rounded(bounds, shape.Radius * unit))
                    {
                        if (shape.Paint == "stroke")
                        {
                            using (Pen pen = CreatePen(ink, width)) g.DrawPath(pen, path);
                        }
                        else
                        {
                            using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                        }
                    }
                    break;
                }
                case "arc":
                {
                    RectangleF bounds = new RectangleF(inset + (shape.Cx - shape.R) * unit,
                        inset + (shape.Cy - shape.R) * unit, shape.R * 2f * unit, shape.R * 2f * unit);
                    using (Pen pen = CreatePen(ink, width)) g.DrawArc(pen, bounds, shape.StartAngle, shape.SweepAngle);
                    break;
                }
            }
        }

        private static PointF[] ToPoints(List<PointF> source, float inset, float unit)
        {
            PointF[] points = new PointF[source.Count];
            for (int i = 0; i < source.Count; i++)
                points[i] = new PointF(inset + source[i].X * unit, inset + source[i].Y * unit);
            return points;
        }

        private static Pen CreatePen(Color ink, float width)
        {
            Pen pen = new Pen(ink, width);
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            pen.LineJoin = LineJoin.Round;
            return pen;
        }
    }
}
