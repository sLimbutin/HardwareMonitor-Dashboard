// GDI+ drawing helpers, background painter and card renderer (port of gfx.rs / CardRenderer).

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public sealed class MetricHit
{
    public string SensorId = "";
    public RectangleF Rect;
}

/// <summary>One free block inside a card: a chart, a linked sensor or an unassigned sensor.
/// Rect is in control pixels. Fx..Fh are fractions of the card content box (0..1).</summary>
public sealed class BlockHit
{
    public string Kind = "";
    public string Id = "";
    public RectangleF Rect;
    public bool Linked;
    public float Fx, Fy, Fw, Fh;
}

/// Canvas: maps dashboard virtual coordinates (0..width, 0..height) to screen pixels.
public sealed class DashCanvas : IDisposable
{
    public Graphics G;
    public float S;                 // screen pixels per virtual pixel
    public PointF O;                // origin of the canvas in screen pixels
    public float FontScale;         // layout settings_font_size / 100
    public string Family = "Segoe UI";
    // Fonts are expensive GDI objects and the dashboard paints many cards per frame. Share one pool.
    private static readonly Dictionary<(string family, bool bold, int half), Font> FontPool = new();

    private static Font Pooled(string family, bool bold, float px)
    {
        int half = (int)MathF.Round(MathF.Max(1f, px) * 2f);
        var key = (family, bold, half);
        lock (FontPool)
        {
            if (FontPool.TryGetValue(key, out Font f)) return f;
            f = GoogleFonts.CreateFont(family, MathF.Max(1f, half / 2f), bold);
            FontPool[key] = f;
            return f;
        }
    }

    public DashCanvas(Graphics g, PointF origin, float scale, float fontScale, string cssFamily)
    {
        G = g;
        O = origin;
        S = scale;
        FontScale = Math.Clamp(fontScale, 0.5f, 2.0f);
        Family = ResolveFamily(cssFamily);
        G.SmoothingMode = SmoothingMode.AntiAlias;
        G.PixelOffsetMode = PixelOffsetMode.HighQuality;
        G.InterpolationMode = InterpolationMode.HighQualityBilinear;
        G.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    public static string ResolveFamily(string css)
    {
        return GoogleFonts.ResolveFamily(css);
    }

    public Font GetFont(bool bold, float px)
    {
        float q = MathF.Max(1f, MathF.Round(px * 2f) / 2f);
        return Pooled(Family, bold, q);
    }

    /// Font for virtual measurements (not multiplied by scale).
    public Font GetVFont(bool bold, float dp)
    {
        return Pooled(Family, bold, dp * FontScale);
    }

    public RectangleF VR(float x, float y, float w, float h) =>
        new(O.X + x * S, O.Y + y * S, MathF.Max(0, w) * S, MathF.Max(0, h) * S);

    public float VRow(bool bold, float dp) => GetVFont(bold, dp).GetHeight(G);

    public float VWidth(string text, bool bold, float dp)
    {
        string t = CleanText(text);
        if (t.Length == 0) return 0;
        return Measure(t, GetVFont(bold, dp));
    }

    public float Measure(string text, Font font)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        SizeF sz = G.MeasureString(text, font, 10000, sf);
        return sz.Width;
    }

    public string FitText(string text, bool bold, float dp, float maxW)
    {
        if (maxW <= 0) return "";
        string clean = CleanText(text);
        if (VWidth(clean, bold, dp) <= maxW) return clean;
        int lo = 0, hi = clean.Length;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (VWidth(clean.Substring(0, mid) + "...", bold, dp) <= maxW) lo = mid;
            else hi = mid - 1;
        }
        return lo == 0 ? "" : clean.Substring(0, lo) + "...";
    }

    public static string CleanText(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        bool any = false;
        foreach (char c in s)
        {
            int u = c;
            if (u >= 0x1F000 || u == 0xFE0F || u == 0xFE0E || u == 0x200D || (u >= 0xE000 && u <= 0xF8FF)) { any = true; break; }
        }
        if (!any) return s;
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s)
        {
            int u = c;
            if (!(u >= 0x1F000 || u == 0xFE0F || u == 0xFE0E || u == 0x200D || (u >= 0xE000 && u <= 0xF8FF))) sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    public static bool HasAlpha(Color c) => c.A > 0;

    public static GraphicsPath RoundPath(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return p;
        float rad = MathF.Min(radius, MathF.Min(r.Width, r.Height) / 2f);
        if (rad <= 0.5f) { p.AddRectangle(r); return p; }
        float d = rad * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public void FillRound(RectangleF r, float radius, Color c)
    {
        if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        if (radius <= 0.5f)
        {
            using var br = new SolidBrush(c);
            G.FillRectangle(br, r);
            return;
        }
        using var path = RoundPath(r, radius);
        using var b = new SolidBrush(c);
        G.FillPath(b, path);
    }

    public void StrokeRound(RectangleF r, float radius, Color c, float width)
    {
        if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        float w = MathF.Max(width, 1f);
        var rr = new RectangleF(r.X + w / 2f, r.Y + w / 2f, r.Width - w, r.Height - w);
        if (rr.Width <= 0 || rr.Height <= 0) return;
        using var path = RoundPath(rr, MathF.Max(0, radius - w / 2f));
        using var pen = new Pen(c, w) { Alignment = PenAlignment.Center };
        G.DrawPath(pen, path);
    }

    public void HLine(float x0, float x1, float y, Color c, float width)
    {
        using var pen = new Pen(c, MathF.Max(width, 1f));
        G.DrawLine(pen, x0, y, x1, y);
    }

    public void FillCircle(float cx, float cy, float r, Color c)
    {
        if (c.A == 0 || r <= 0) return;
        using var br = new SolidBrush(c);
        G.FillEllipse(br, cx - r, cy - r, r * 2f, r * 2f);
    }

    /// Draw single-line text, vertically centered in rect (screen coords), clipped to rect.
    public void Text(RectangleF rect, string halign, string text, float dp, bool bold, Color color, bool stroke = false)
    {
        string clean = CleanText(text);
        if (clean.Length == 0 || rect.Width < 1 || rect.Height < 1) return;
        Font f = GetFont(bold, dp * FontScale * S);
        float tw = Measure(clean, f);
        var clip = RectangleF.Intersect(G.ClipBounds, rect);
        if (clip.Width < 0.5f || clip.Height < 0.5f) return;
        float x = halign switch
        {
            "center" => rect.X + (rect.Width - tw) / 2f,
            "right" => rect.Right - tw,
            _ => rect.X,
        };
        float th = f.GetHeight(G);
        float y = rect.Y + (rect.Height - th) / 2f;
        var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        var state = G.Save();
        try
        {
            G.SetClip(clip, CombineMode.Intersect);
            using var br = new SolidBrush(color);
            if (stroke)
            {
                float off = MathF.Max(1f, dp * FontScale * S * 0.045f);
                using var sb = new SolidBrush(Color.FromArgb(color.A == 0 ? (byte)255 : color.A, 0, 0, 0));
                G.DrawString(clean, f, sb, x - off, y, sf);
                G.DrawString(clean, f, sb, x + off, y, sf);
                G.DrawString(clean, f, sb, x, y - off, sf);
                G.DrawString(clean, f, sb, x, y + off, sf);
            }
            G.DrawString(clean, f, br, x, y, sf);
        }
        finally { G.Restore(state); }
    }

    /// Text drawn in virtual units inside a card-relative helper (rect already in screen px).
    public void TextFit(RectangleF rect, string halign, string text, float dp, bool bold, Color color, bool stroke = false)
    {
        string clean = CleanText(text);
        if (clean.Length == 0 || rect.Width < 1 || rect.Height < 1) return;
        Font f = GetFont(bold, dp * FontScale * S);
        float maxW = rect.Width;
        float tw = Measure(clean, f);
        if (tw > maxW + 0.5f)
        {
            if (maxW <= 0) return;
            int lo = 0, hi = clean.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(clean.Substring(0, mid) + "...", f) <= maxW) lo = mid; else hi = mid - 1;
            }
            clean = lo == 0 ? "" : clean.Substring(0, lo) + "...";
        }
        if (clean.Length > 0) Text(rect, halign, clean, dp, bold, color, stroke);
    }

    public void GradientV(RectangleF r, Color top, Color mid, Color bottom)
    {
        if (r.Width < 1 || r.Height < 1) return;
        using var lg = new LinearGradientBrush(new PointF(0, r.Top), new PointF(0, r.Bottom), top, bottom);
        var blend = new ColorBlend(3)
        {
            Colors = new[] { top, mid, bottom },
            Positions = new[] { 0f, 0.5f, 1f },
        };
        lg.InterpolationColors = blend;
        G.FillRectangle(lg, r);
    }

    private void Radial(RectangleF clip, PointF center, float radius, Color c0, Color c1, Color c2)
    {
        if (radius < 2f) return;
        // GDI+ path gradients and stacked alpha circles both give hard banded edges with translucent
        // colors. Render the radial gradient (stops 0 / 0.30 / 1) into a small ARGB tile and blend it.
        const int N = 192;
        static Color Blend(Color a, Color b, float t)
        {
            // Mix ARGB channels, including alpha: Theme.Mix always returns opaque colors.
            t = Math.Clamp(t, 0f, 1f);
            int F(int x, int y) => (int)Math.Clamp(MathF.Round(x + (y - x) * t, MidpointRounding.AwayFromZero), 0f, 255f);
            return Color.FromArgb(F(a.A, b.A), F(a.R, b.R), F(a.G, b.G), F(a.B, b.B));
        }
        using var bmp = new Bitmap(N, N, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (int y = 0; y < N; y++)
        {
            float dy = (y + 0.5f) / N * 2f - 1f;
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f;
                float t = MathF.Sqrt(dx * dx + dy * dy);
                Color col;
                if (t >= 1f) col = Color.FromArgb(0, c2.R, c2.G, c2.B);
                else if (t <= 0.30f) col = Blend(c0, c1, t / 0.30f);
                else col = Blend(c1, c2, (t - 0.30f) / 0.70f);
                bmp.SetPixel(x, y, col);
            }
        }
        var state = G.Save();
        try
        {
            RectangleF bounds = RectangleF.Intersect(G.ClipBounds, clip);
            if (bounds.Width < 1 || bounds.Height < 1) return;
            G.SetClip(bounds, CombineMode.Intersect);
            var dst = new RectangleF(center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
            using var attrs = new System.Drawing.Imaging.ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            G.DrawImage(bmp, Rectangle.Round(dst), 0, 0, N, N, GraphicsUnit.Pixel, attrs);
        }
        finally { G.Restore(state); }
    }

    public void PaintBg(RectangleF rect, string style, Pal pal, Image wallpaper)
    {
        if (rect.Width < 2 || rect.Height < 2) return;
        var state = G.Save();
        try
        {
            G.SetClip(RectangleF.Intersect(G.ClipBounds, rect), CombineMode.Intersect);
            if (style == "image")
            {
                using (var b = new SolidBrush(pal.Bg)) G.FillRectangle(b, rect);
                if (wallpaper != null) PaintWallpaperCover(rect, wallpaper);
                using var ov = new SolidBrush(Theme.Alpha(pal.Bg, pal.Light ? 0.38f : 0.48f));
                G.FillRectangle(ov, rect);
                return;
            }
            if (style != "gradient" && style != "glow" && style != "aurora" && style != "tonal")
            {
                using var b = new SolidBrush(pal.Bg);
                G.FillRectangle(b, rect);
                return;
            }
            Color top, bottom;
            if (style == "gradient")
            {
                top = Theme.Mix(pal.Bg, pal.Accent, 0.10f);
                bottom = Theme.Mix(pal.Bg, pal.Light ? Color.White : Color.Black, 0.12f);
            }
            else if (style == "glow")
            {
                top = Theme.Mix(pal.Bg, pal.Accent, 0.26f);
                bottom = Theme.Mix(pal.Bg, Color.Black, 0.30f);
            }
            else if (style == "aurora")
            {
                Color second = Theme.ShiftHue(pal.Accent, 70.0f);
                top = Theme.Mix(pal.Bg, pal.Accent, 0.30f);
                bottom = Theme.Mix(pal.Bg, second, 0.28f);
            }
            else
            {
                top = Theme.Mix(pal.Bg, pal.Accent, 0.14f);
                bottom = Theme.Mix(pal.Bg, pal.Accent, pal.Light ? 0.04f : 0.10f);
            }
            GradientV(rect, top, pal.Bg, bottom);
            float maxDim = MathF.Max(rect.Width, rect.Height);
            if (style == "glow")
            {
                Radial(rect, new PointF(rect.X + rect.Width / 2f, rect.Y + rect.Height * 0.10f), maxDim * 0.95f,
                    Theme.Mix(pal.Bg, pal.Accent, 0.26f), pal.Bg, Theme.Mix(pal.Bg, Color.Black, 0.30f));
            }
            else if (style == "aurora")
            {
                Color second = Theme.ShiftHue(pal.Accent, 70f);
                Radial(rect, new PointF(rect.X + rect.Width * 0.12f, rect.Y + rect.Height * 0.05f), maxDim * 0.85f,
                    Theme.Alpha(pal.Accent, 0.60f), Theme.Alpha(pal.Accent, 0.30f), Theme.Alpha(pal.Accent, 0f));
                Radial(rect, new PointF(rect.X + rect.Width * 0.88f, rect.Y + rect.Height * 0.95f), maxDim * 0.85f,
                    Theme.Alpha(second, 0.55f), Theme.Alpha(second, 0.27f), Theme.Alpha(second, 0f));
            }
        }
        finally { G.Restore(state); }
    }

    public void PaintWallpaperCover(RectangleF rect, Image img)
    {
        float tw = img.Width, th = img.Height;
        if (tw <= 0 || th <= 0) return;
        float rectAr = rect.Width / rect.Height, texAr = tw / th;
        float sx, sy, sw, sh;
        if (texAr > rectAr)
        {
            sh = th;
            sw = th * rectAr;
            sx = (tw - sw) / 2f;
            sy = 0;
        }
        else
        {
            sw = tw;
            sh = tw / rectAr;
            sx = 0;
            sy = (th - sh) / 2f;
        }
        G.DrawImage(img, rect, new RectangleF(sx, sy, sw, sh), GraphicsUnit.Pixel);
    }

    public void Dispose()
    {
        // Fonts come from the shared static pool and stay alive for the process lifetime.
    }
}

/// Card renderer bound to one card's origin, scale, palette and data.
public sealed class CardRenderer
{
    private readonly DashCanvas C;
    private readonly Pal Pal;
    private readonly LayoutModel Layout;
    private readonly DashSnapshot Snap;
    private readonly DataCache Data;
    private readonly bool IgnoreHistory;
    private readonly RectangleF _cardClip;

    public List<BlockHit> Blocks { get; } = new();
    public RectangleF ContentRectPx { get; private set; }

    public CardRenderer(DashCanvas canvas, Pal pal, LayoutModel layout, DashSnapshot snap, DataCache data, bool ignoreHistory, RectangleF cardClip)
    {
        C = canvas;
        Pal = pal;
        Layout = layout;
        Snap = snap;
        Data = data;
        IgnoreHistory = ignoreHistory;
        _cardClip = cardClip;
    }

    private float S => C.S;
    private RectangleF VR(float x, float y, float w, float h) => C.VR(x, y, w, h);

    private bool HasMinMax(SensorSpec s) => Layout.MinmaxToggles.TryGetValue(s.Id, out bool b) && b;

    private static float[] MetricFontSizes(string key) => key switch
    {
        "sm" => new[] { 10.0f, 12.5f, 9.5f },
        "lg" => new[] { 12.0f, 15.5f, 11.0f },
        "xl" => new[] { 13.0f, 17.5f, 12.0f },
        _ => new[] { 11.0f, 13.5f, 10.0f },
    };

    private static float[] ChartFontSizes(string key) => key switch
    {
        "sm" => new[] { 8.5f, 11.5f },
        "lg" => new[] { 10.5f, 16.0f },
        "xl" => new[] { 12.0f, 19.0f },
        _ => new[] { 9.5f, 13.5f },
    };

    private float MetricHeight(SensorSpec s, bool hud)
    {
        float[] fs = MetricFontSizes(s.FontSize);
        float padV = hud ? 5.0f : 4.0f;
        float minH = hud ? 32.0f : 30.0f;
        float textH = MathF.Max(C.VRow(false, fs[0]), C.VRow(true, hud ? fs[1] + 1.0f : fs[1]));
        float mainH = MathF.Max(textH, minH - padV * 2.0f);
        float total = padV * 2.0f + mainH;
        if (HasMinMax(s)) total += 4.0f + C.VRow(true, fs[2]);
        return MathF.Max(minH, total);
    }

    private bool HasAlert(CardSpec card)
    {
        foreach (SensorSpec s in card.Sensors)
        {
            if (s.AlertThreshold == null) continue;
            SensorValue val = Snap.GetValue(s.SensorId);
            if (val == null) continue;
            if (Model.ConvertNumeric(val.Value, val.Unit, s.Convert) > s.AlertThreshold.Value) return true;
        }
        return false;
    }

    public void DrawCard(RectangleF rect, CardSpec card, bool standalone, List<MetricHit> hits)
    {
        Blocks.Clear();
        ContentRectPx = RectangleF.Empty;
        if (rect.Width < 20 * S || rect.Height < 20 * S) return;
        float s = S;
        bool hud = Pal.Hud;
        float radius = Pal.CardRadius();
        bool stroke = Pal.Transparency >= 50;
        Color strokeCol = stroke ? (Pal.Light ? Color.White : Color.Black) : Color.Empty;
        Color border = HasAlert(card)
            ? (Pal.Light ? Color.FromArgb(255, 0xE1, 0x1D, 0x48) : Color.FromArgb(255, 0xFB, 0x71, 0x85))
            : Pal.CardBorder();

        if (!Pal.Outline && !standalone)
        {
            float elev = Pal.Liquid ? 8f : Pal.Glass ? 4f : Pal.Material ? 1f : Pal.Hud ? 0f : 2f;
            if (elev > 0)
            {
                var sh = new RectangleF(rect.X + 1 * s, rect.Y + elev * s, rect.Width, rect.Height);
                C.FillRound(sh, radius * s, Color.FromArgb(38, 0, 0, 0));
            }
        }
        if (Pal.Liquid)
        {
            float f = 1f - Pal.Transparency / 100f;
            C.FillRound(rect, radius * s, Theme.Alpha(Pal.Card, 0.42f * f));
            Color hi = Theme.Alpha(Theme.Mix(Pal.Card, Color.White, Pal.Light ? 0.60f : 0.24f), 0.30f * f);
            var topPart = new RectangleF(rect.X + 1.5f * s, rect.Y + 1.5f * s, rect.Width - 3f * s, rect.Height * 0.46f - 1.5f * s);
            C.FillRound(topPart, (radius - 1.5f) * s, hi);
        }
        else if (!Pal.Outline)
        {
            Color fill = Pal.CardFill();
            if (DashCanvas.HasAlpha(fill)) C.FillRound(rect, radius * s, fill);
        }
        C.StrokeRound(rect, radius * s, border, MathF.Max(1f * s, 1f));

        float padH = hud ? 14f : 12f;
        float padT = hud ? 12f : 10f;
        float padB = hud ? 14f : 12f;
        float contentX = padH;
        float contentW = MathF.Max(rect.Width / s - padH * 2f, 10f);
        float y = padT;

        float titleDp = hud ? 11.5f : 14.5f;
        float titleH = C.VRow(true, titleDp) + 2f;
        float titleX = contentX;
        if (!hud)
        {
            var bar = VR(contentX, y + (titleH - 16f) / 2f, 4f, 16f);
            C.FillRound(bar, 2f * s, Pal.Accent);
            titleX += 13f;
        }
        string handle = hud ? "≡" : Loc.T("≡ Drag");
        float handleDp = hud ? 9.5f : 10f;
        float handleW = C.VWidth(handle, false, handleDp) + 10f;
        string titleText = string.IsNullOrEmpty(card.Title) ? Loc.T("Card") : card.Title;
        if (hud) titleText = titleText.ToUpperInvariant();
        float titleW = MathF.Max(contentX + contentW - handleW - 8f - titleX, 8f);
        C.Text(VR(titleX, y, titleW, titleH), "left", titleText, titleDp, true, hud ? Pal.Accent : Pal.Text, stroke);
        C.Text(VR(contentX + contentW - handleW, y, handleW, titleH), "right", handle, handleDp, false, Pal.Muted, stroke);
        y += titleH + (hud ? 7f : 8f);
        if (hud)
        {
            float lineY = rect.Y + y * s;
            C.HLine(rect.X + contentX * s, rect.X + (contentX + contentW) * s, lineY, Pal.CardBorder(), MathF.Max(1f * s, 1f));
            y += 11f;
        }

        float bottomLocal = rect.Height / s;
        float contentH = MathF.Max(bottomLocal - padB - y, 4f);
        float contentY = y;
        ContentRectPx = VR(contentX, contentY, contentW, contentH);

        var unassigned = new List<SensorSpec>();
        foreach (SensorSpec ss in card.Sensors)
        {
            if (string.IsNullOrEmpty(ss.ChartId) || !card.Charts.Any(c => c.Id == ss.ChartId)) unassigned.Add(ss);
        }
        var freeSensors = new List<SensorSpec>();
        var autoSensors = new List<SensorSpec>();
        foreach (SensorSpec ss in unassigned)
        {
            if (ss.HasBlock) freeSensors.Add(ss); else autoSensors.Add(ss);
        }
        int uCols = Math.Clamp(card.SensorColumns, 1, 4);
        float uGapH = 5f, uGapV = 4f;
        float uRowH = 0f;
        if (autoSensors.Count > 0)
        {
            int rows = (autoSensors.Count + uCols - 1) / uCols;
            for (int ri = 0; ri < rows; ri++)
            {
                float rh = 0f;
                for (int j = 0; j < uCols; j++)
                {
                    int idx = ri * uCols + j;
                    if (idx >= autoSensors.Count) continue;
                    rh = MathF.Max(rh, MetricHeight(autoSensors[idx], hud));
                }
                uRowH += rh + (ri > 0 ? uGapV : 0f);
            }
        }
        float chartsAreaH = card.Charts.Count > 0
            ? MathF.Max(contentH - (autoSensors.Count > 0 ? uRowH + 8f : 0f), 12f)
            : 0f;

        if (card.Charts.Count > 0)
        {
            bool stacked = card.ChartLayout == "stacked";
            float gap = hud ? 12f : 8f;
            float n = card.Charts.Count;
            float cellW, cellH;
            if (stacked)
            {
                cellW = contentW;
                cellH = MathF.Max((chartsAreaH - gap * (n - 1f)) / n, 2f);
            }
            else
            {
                cellW = MathF.Max((contentW - gap * (n - 1f)) / n, 2f);
                cellH = chartsAreaH;
            }
            for (int i = 0; i < card.Charts.Count; i++)
            {
                ChartSpec ch = card.Charts[i];
                float cx, cy, cw, chh;
                if (ch.HasBlock)
                {
                    cx = contentX + (float)ch.BlockX * contentW;
                    cy = contentY + (float)ch.BlockY * contentH;
                    cw = MathF.Max((float)ch.BlockW * contentW, 4f);
                    chh = MathF.Max((float)ch.BlockH * contentH, 4f);
                }
                else if (stacked) { cx = contentX; cy = contentY + i * (cellH + gap); cw = cellW; chh = cellH; }
                else { cx = contentX + i * (cellW + gap); cy = contentY; cw = cellW; chh = cellH; }
                var linked = card.Sensors.Where(ss => !string.IsNullOrEmpty(ss.ChartId) && ss.ChartId == ch.Id).ToList();
                float linkedH = 0f;
                foreach (SensorSpec ss in linked) linkedH += MetricHeight(ss, hud) + 4f;
                float boxH = MathF.Max(chh - linkedH, 18f);
                var cbox = VR(cx, cy, cw, boxH);
                if (!standalone) AddBlock("chart", ch.Id, cx, cy, cw, chh, contentX, contentY, contentW, contentH, false);
                DrawChartBox(cbox, card, ch, standalone);
                float ly = cy + boxH + 4f;
                foreach (SensorSpec ss in linked)
                {
                    float mh = MetricHeight(ss, hud);
                    var mr = VR(cx, ly, cw, mh);
                    DrawMetric(mr, ss, card, standalone, hits);
                    if (!standalone) AddBlock("sensor", ss.Id, cx, ly, cw, mh, contentX, contentY, contentW, contentH, true);
                    ly += mh + 4f;
                }
            }
        }

        foreach (SensorSpec ss in freeSensors)
        {
            float sx = contentX + (float)ss.BlockX * contentW;
            float sy = contentY + (float)ss.BlockY * contentH;
            float sw = MathF.Max((float)ss.BlockW * contentW, 4f);
            float sh = MathF.Max((float)ss.BlockH * contentH, 4f);
            DrawMetric(VR(sx, sy, sw, sh), ss, card, standalone, hits);
            if (!standalone) AddBlock("sensor", ss.Id, sx, sy, sw, sh, contentX, contentY, contentW, contentH, false);
        }

        if (autoSensors.Count > 0)
        {
            float colW = (contentW - uGapH * (uCols - 1f)) / uCols;
            float sy = card.Charts.Count > 0 ? contentY + contentH - uRowH : contentY;
            int rows = (autoSensors.Count + uCols - 1) / uCols;
            int idx = 0;
            for (int ri = 0; ri < rows; ri++)
            {
                float rh = 0f;
                for (int j = 0; j < uCols; j++)
                    if (idx + j < autoSensors.Count) rh = MathF.Max(rh, MetricHeight(autoSensors[idx + j], hud));
                for (int j = 0; j < uCols && idx < autoSensors.Count; j++)
                {
                    float sx = contentX + j * (colW + uGapH);
                    DrawMetric(VR(sx, sy, colW, rh), autoSensors[idx], card, standalone, hits);
                    if (!standalone) AddBlock("sensor", autoSensors[idx].Id, sx, sy, colW, rh, contentX, contentY, contentW, contentH, false);
                    idx++;
                }
                sy += rh + uGapV;
            }
        }
    }

    private void AddBlock(string kind, string id, float x, float y, float w, float h, float contentX, float contentY, float contentW, float contentH, bool linked)
    {
        float cw = MathF.Max(contentW, 1f), chh = MathF.Max(contentH, 1f);
        float fx = Math.Clamp((x - contentX) / cw, 0f, 1f);
        float fy = Math.Clamp((y - contentY) / chh, 0f, 1f);
        float fw = Math.Clamp(w / cw, 0f, 1f);
        float fh = Math.Clamp(h / chh, 0f, 1f);
        Blocks.Add(new BlockHit { Kind = kind, Id = id ?? "", Rect = VR(x, y, w, h), Linked = linked, Fx = fx, Fy = fy, Fw = fw, Fh = fh });
    }

    private void DrawChartBox(RectangleF cbox, CardSpec card, ChartSpec ch, bool standalone)
    {
        float s = S;
        bool hud = Pal.Hud;
        float bw = cbox.Width / s;
        float bh = cbox.Height / s;
        float padH = hud ? 0f : 8f;
        float padT = hud ? 2f : 6f;
        float padB = 7f;
        if (!hud)
        {
            float rr = Pal.InsetRadius(14f);
            C.FillRound(cbox, rr * s, Pal.InsetFill(true));
            Color ib = Pal.InsetBorder(true);
            if (ib.A > 0) C.StrokeRound(cbox, rr * s, ib, MathF.Max(1f * s, 1f));
        }
        float ix = padH, iy = padT;
        float iw = MathF.Max(bw - padH * 2f, 8f);
        float ih = MathF.Max(bh - padT - padB, 8f);
        float[] sizes = ChartFontSizes(ch.FontSize);
        bool isGauge = ch.DisplayType == "gauge";
        bool isBar = ch.DisplayType == "bar";
        bool isVBar = ch.DisplayType == "vbar";
        bool isStats = ch.DisplayType == "stats";
        bool isClock = ch.DisplayType == "clock";
        bool isDistribution = ch.DisplayType == "distribution";
        bool isRanking = ch.DisplayType == "ranking";
        bool isMulti = ch.DisplayType == "multiline";
        bool isStacked = ch.DisplayType == "stacked";
        Color baseColor = Theme.ParseHex(ch.Color, Pal.Accent);
        Color color = baseColor;
        double frac = 0;
        string minTxt = "0";
        string maxTxt = "";
        bool dim = false;
        bool hideRange = false;
        Color color2 = Theme.ParseHex(string.IsNullOrEmpty(ch.Color2) ? "#f472b6" : ch.Color2, Color.FromArgb(244, 114, 182));
        string text2 = null;
        bool dim2 = false;
        if ((isMulti || isStacked) && !string.IsNullOrEmpty(ch.SensorId2))
        {
            SensorValue val2 = Snap.GetValue(ch.SensorId2);
            if (val2 != null) text2 = Model.FormatValue(val2.Value, val2.Unit, ch.Convert, ch.Decimals);
            else { text2 = "--"; dim2 = true; }
        }
        string key = DataCache.ChartKey(card, ch);
        WidgetLast wl = Data.Widget(card, ch);
        SensorValue val = Snap.GetValue(ch.SensorId);
        string text;
        float alphaF;

        if (val != null)
        {
            string t = Model.FormatValue(val.Value, val.Unit, ch.Convert, ch.Decimals);
            double numeric = Model.ConvertNumeric(val.Value, val.Unit, ch.Convert);
            double? colorVal = null;
            if (ch.DynamicColor != null && ch.DynamicColor.Enabled && !string.IsNullOrEmpty(ch.DynamicColor.ColorSensorId))
            {
                SensorValue cv = Snap.GetValue(ch.DynamicColor.ColorSensorId);
                if (cv != null) colorVal = Model.ConvertNumeric(cv.Value, cv.Unit, ch.DynamicColor.ColorSensorConvert);
            }
            color = Theme.ParseHex(Model.ChartColor(ch, numeric, colorVal), Pal.Accent);
            if (ch.IsWidget())
            {
                double[] range = Data.ComputeWidgetRange(ch, numeric, val.Unit, key);
                double f = (numeric - range[0]) / (range[1] - range[0]);
                if (!double.IsFinite(f)) f = 0;
                frac = Math.Clamp(f, 0.0, 1.0);
                minTxt = Model.FmtRangeNum(range[0]);
                maxTxt = Model.FmtRangeNum(range[1]);
                hideRange = Model.IsPercentSensor(val.Unit, ch.Convert);
                Data.SetWidget(key, new WidgetLast { Frac = frac, Color = Theme.HexOf(color), Min = minTxt, Max = maxTxt, Text = t, HideRange = hideRange });
            }
            text = t;
            alphaF = 1f;
        }
        else if (standalone)
        {
            string last = Data.ChartText(card, ch);
            dim = last != null;
            string show = last ?? "--";
            if (ch.IsWidget() && wl != null)
            {
                frac = wl.Frac;
                minTxt = wl.Min;
                maxTxt = wl.Max;
                hideRange = wl.HideRange;
                color = Theme.ParseHex(wl.Color, baseColor);
                text = isGauge ? (dim ? show : "--") : show;
            }
            else
            {
                text = show;
                color = baseColor;
                if (isGauge) { frac = 0; minTxt = "0"; maxTxt = ""; }
            }
            alphaF = dim ? 0.45f : 1f;
        }
        else
        {
            dim = true;
            color = Pal.Muted;
            text = Loc.T("No data");
            frac = 0;
            if (ch.IsWidget() && wl != null) { minTxt = wl.Min; maxTxt = wl.Max; hideRange = wl.HideRange; }
            alphaF = 0.45f;
        }
        var clockParts = isClock ? ThemeExtra.ClockParts(Layout) : default;
        if (isClock)
        {
            dim = false;
            color = baseColor;
            text = "";
            alphaF = 1f;
        }
        if (isRanking && val == null)
        {
            dim = false;
            color = baseColor;
            text = "";
            alphaF = 1f;
        }

        float titleDp = hud ? sizes[0] + 0.5f : sizes[0];
        float valDp = hud ? sizes[1] + 2.5f : sizes[1];
        float headerH = MathF.Max(C.VRow(true, titleDp), C.VRow(true, valDp)) + 2f;
        float vx0 = (cbox.X - C.O.X) / s;
        float vy0 = (cbox.Y - C.O.Y) / s;
        string title = (string.IsNullOrEmpty(ch.Title) ? "Chart" : ch.Title).ToUpperInvariant();
        Color titleColor = hud ? baseColor : Pal.Muted;
        if (isGauge)
        {
            C.Text(VR(vx0 + ix, vy0 + iy, iw, headerH), "left", title, titleDp, true, titleColor);
        }
        else
        {
            string cleanVal = DashCanvas.CleanText(text);
            if (text2 != null)
            {
                string clean2 = DashCanvas.CleanText(text2);
                float gap = 10f;
                float dp = valDp;
                float w1 = C.VWidth(cleanVal, true, dp);
                float w2 = C.VWidth(clean2, true, dp);
                float maxW = MathF.Max(iw * 0.62f, 24f);
                if (w1 + w2 + gap > maxW)
                {
                    float sc = MathF.Max(0.6f, (maxW - gap) / MathF.Max(w1 + w2, 1f));
                    dp = MathF.Max(valDp * sc, 6f);
                    w1 = C.VWidth(cleanVal, true, dp);
                    w2 = C.VWidth(clean2, true, dp);
                }
                float tw = MathF.Max(iw - w1 - w2 - gap - 4f, 8f);
                C.Text(VR(vx0 + ix, vy0 + iy, tw, headerH), "left", title, titleDp, true, titleColor);
                Color vc1 = dim ? Theme.Alpha(color, 0.45f) : color;
                Color vc2 = dim2 ? Theme.Alpha(color2, 0.45f) : color2;
                float mainRight = ix + iw - w2 - gap;
                C.Text(VR(vx0 + mainRight - w1 - 2f, vy0 + iy, w1 + 2f, headerH), "right", cleanVal, dp, true, vc1);
                C.Text(VR(vx0 + ix + iw - w2 - 2f, vy0 + iy, w2 + 2f, headerH), "right", clean2, dp, true, vc2);
            }
            else
            {
                float vw = MathF.Min(C.VWidth(cleanVal, true, valDp) + 6f, iw);
                float vdw = MathF.Min(C.VWidth(cleanVal, true, valDp) + 20f, iw);
                float tw = MathF.Max(iw - vw - 4f, 8f);
                C.Text(VR(vx0 + ix, vy0 + iy, tw, headerH), "left", title, titleDp, true, titleColor);
                Color vc = dim ? Theme.Alpha(color, 0.45f) : color;
                C.Text(VR(vx0 + ix + iw - vdw, vy0 + iy, vdw, headerH), "right", text, valDp, true, vc);
            }
        }
        float by = iy + headerH + 2f;
        float bodyH = ih - headerH - 2f;
        if (bodyH < 6f) return;
        var body = VR(vx0 + ix, vy0 + by, iw, bodyH);
        if (isGauge)
        {
            DrawGauge(body, text, frac, color, minTxt, maxTxt, ch.FontSize, hud, alphaF);
        }
        else if (isBar || isVBar)
        {
            DrawBar(body, frac, color, minTxt, maxTxt, hud, alphaF, isVBar, !hideRange);
        }
        else if (isStats)
        {
            List<double> data = Data.LineData(card, ch, IgnoreHistory);
            DrawStatsBlock(body, data, val != null ? val.Unit : "", ch, color, alphaF);
        }
        else if (isClock)
        {
            DrawClockBlock(body, clockParts.time, clockParts.date, color, alphaF);
        }
        else if (isDistribution)
        {
            DrawDistribution(body, Data.LineData(card, ch, IgnoreHistory), val != null ? val.Unit : "", ch, color, alphaF);
        }
        else if (isRanking)
        {
            string rk = Model.TopProcessKind(ch);
            string rawKind = (ch.TopProcesses ?? "").Trim().ToLowerInvariant();
            if (rk.Length == 0 && rawKind != "none" && rawKind != "off") rk = "cpu";
            List<TopProcessItem> rp = rk.Length > 0 ? Snap.TopProcesses?.ForKind(rk) : null;
            DrawRanking(body, rk, rp, color, alphaF, ch);
        }
        else
        {
            string unit = val != null ? val.Unit : "";
            bool percent = Model.IsPercentSensor(unit, ch.Convert);
            List<double> series = Data.LineData(card, ch, IgnoreHistory);
            if (isMulti || isStacked)
            {
                List<double> series2 = !string.IsNullOrEmpty(ch.SensorId2) ? Data.LineData2(card, ch, IgnoreHistory) : null;
                DrawMultiChart(body, series, series2, color, color2, ch.Fill, ch.LineWidth, Layout.ChartTension, percent ? 100f : 0f, hud, alphaF, ch, isStacked);
            }
            else
            {
                string procKind = Model.TopProcessKind(ch);
                List<TopProcessItem> procs = procKind.Length > 0 ? Snap.TopProcesses?.ForKind(procKind) : null;
                int procRows = procs != null ? Math.Min(5, procs.Count) : 0;
                float procText = 10.5f * Math.Clamp(ch.TopProcessFontSize, 50, 200) / 100f;
                float procRowH = MathF.Max(8.0f, C.VRow(false, procText) + 1f);
                float procListH = procRows > 0 ? procRows * procRowH + 4f : 0f;
                if (procRows > 0 && bodyH < procListH + 24f) procRows = 0;
                if (procRows > 0)
                {
                    float chartBodyH = MathF.Max(bodyH - procListH - 2f, 8f);
                    var chartBody = new RectangleF(body.X, body.Y, body.Width, chartBodyH * s);
                    DrawLineChart(chartBody, series, color, ch.Fill, ch.LineWidth, Layout.ChartTension, percent ? 100f : 0f, hud, alphaF, ch);
                    var listArea = new RectangleF(body.X, body.Y + (chartBodyH + 2f) * s, body.Width, procListH * s);
                    DrawTopProcesses(listArea, procKind, procs, color, alphaF, procText, procRowH, procRows);
                }
                else
                {
                    DrawLineChart(body, series, color, ch.Fill, ch.LineWidth, Layout.ChartTension, percent ? 100f : 0f, hud, alphaF, ch);
                }
            }
        }
    }

    private static string FormatTopProcessValue(string kind, double value)
    {
        if (kind == "ram" || kind == "vram")
        {
            if (value >= 1024.0) return (value / 1024.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
            return Math.Round(value).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
        }
        return value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    private void DrawTopProcesses(RectangleF area, string kind, List<TopProcessItem> procs, Color color, float alphaF, float textDp, float rowH, int rows)
    {
        float s = S;
        float bx = (area.X - C.O.X) / s;
        float by = (area.Y - C.O.Y) / s;
        float bw = area.Width / s;
        C.HLine(area.X, area.Right, area.Y + 1f * s, Theme.Alpha(Pal.CardBorder(), 0.75f * alphaF), MathF.Max(1f, 0.8f * s));
        Color nameCol = Theme.Alpha(Pal.Text, 0.92f * alphaF);
        Color valCol = Theme.Alpha(color, alphaF);
        for (int i = 0; i < rows && i < procs.Count; i++)
        {
            TopProcessItem item = procs[i];
            string val = FormatTopProcessValue(kind, item.Value);
            float valW = MathF.Min(C.VWidth(val, true, textDp) + 4f, bw * 0.45f);
            float nameW = MathF.Max(bw - valW - 8f, 8f);
            float y = by + 3f + i * rowH;
            string name = C.FitText(item.Name ?? "", false, textDp, nameW);
            C.Text(VR(bx, y, nameW, rowH), "left", name, textDp, false, nameCol);
            C.Text(VR(bx + bw - valW, y, valW, rowH), "right", val, textDp, true, valCol);
        }
    }

    private static string FmtTick(float v)
    {
        if (v <= 0) return "0";
        if (v >= 10f) return ((long)MathF.Round(v)).ToString();
        float r = MathF.Round(v * 10f) / 10f;
        if (r >= 1f)
        {
            int i = (int)r;
            int d = (int)MathF.Round((r - i) * 10f);
            return d == 0 ? i.ToString() : i + "." + d;
        }
        long h = (long)MathF.Round(v * 100f);
        if (h == 0) return "0";
        if (h % 10 == 0) return "0." + (h / 10);
        return "0." + (h < 10 ? "0" + h : h.ToString());
    }

    private void DrawLineChart(RectangleF body, List<double> data, Color color, bool fill, int lineWidth, double tension, float percentMax, bool minimal, float alphaF, ChartSpec ch = null)
    {
        float s = S;
        float w = body.Width / s, h = body.Height / s;
        if (w <= 2f || h <= 2f) return;
        float padL = minimal ? 2f : MathF.Min(w * 0.24f, 26f);
        float padR = minimal ? 2f : 4f;
        float padT = minimal ? 3f : 4f;
        float padB = minimal ? 3f : 4f;
        float bx = (body.X - C.O.X) / s, by = (body.Y - C.O.Y) / s;
        var plot = VR(bx + padL, by + padT, w - padL - padR, h - padT - padB);
        if (plot.Width < 4 * s || plot.Height < 4 * s) return;
        if (plot.Height < (minimal ? 8f : 26f) * s) return;
        double maxVal = percentMax > 0 ? percentMax : 0;
        if (percentMax <= 0)
        {
            double mx = 0;
            foreach (double d in data) if (double.IsFinite(d) && d > mx) mx = d;
            maxVal = mx > 0 ? Model.NiceCeil(mx) : 1.0;
        }
        if (maxVal <= 0) maxVal = 1.0;
        if (ch != null) DrawZoneBands(plot, ch, maxVal, alphaF);
        if (!minimal)
        {
            Color grid = Theme.Alpha(Theme.Mix(Pal.Card, Pal.Text, 0.09f), 0.75f * alphaF);
            Color muted = Theme.Alpha(Pal.Muted, alphaF);
            float tickPx = MathF.Max(8f, 8f * C.FontScale);
            for (int k = 0; k <= 4; k++)
            {
                float yy = plot.Top + plot.Height * (1f - k / 4f);
                C.HLine(plot.Left, plot.Right, yy, grid, 1f);
                string lbl = FmtTick((float)(maxVal * k / 4.0));
                var lr = new RectangleF(body.Left, yy - tickPx * 0.55f * s, MathF.Max(padL - 4f, 1f) * s, tickPx * 1.6f * s);
                C.Text(lr, "right", lbl, tickPx, false, muted);
            }
        }
        if (data.Count < 2) return;
        int n = data.Count;
        float XFor(int i) => plot.Left + plot.Width * i / (n - 1f);
        float YIdx(int i)
        {
            float f = (float)Math.Clamp(data[i] / maxVal, 0.0, 1.0);
            return plot.Bottom - plot.Height * f;
        }
        var pts = new List<PointF>(n * 4);
        pts.Add(new PointF(XFor(0), YIdx(0)));
        float prevX = XFor(0), prevY = YIdx(0), prevPrevY = prevY;
        for (int i = 1; i < n; i++)
        {
            float x = XFor(i), yy = YIdx(i);
            if (tension > 0.01 && n >= 3)
            {
                float dx = (x - prevX) / 3f;
                float py3 = YIdx(Math.Min(i + 1, n - 1));
                float c1y = prevY + (yy - prevPrevY) * (float)tension / 6f;
                float c2y = yy - (py3 - prevY) * (float)tension / 6f;
                float x0 = prevX, y0 = prevY, x1 = prevX + dx, y1 = c1y, x2 = x - dx, y2 = c2y, x3 = x, y3 = yy;
                for (int step = 1; step <= 5; step++)
                {
                    float t = step / 5f, mt = 1f - t;
                    float qx = mt * mt * mt * x0 + 3 * mt * mt * t * x1 + 3 * mt * t * t * x2 + t * t * t * x3;
                    float qy = mt * mt * mt * y0 + 3 * mt * mt * t * y1 + 3 * mt * t * t * y2 + t * t * t * y3;
                    pts.Add(new PointF(qx, qy));
                }
            }
            else pts.Add(new PointF(x, yy));
            prevPrevY = prevY;
            prevY = yy;
            prevX = x;
        }
        if (fill && pts.Count >= 2)
        {
            float fa = (minimal ? 30f : 24f) / 255f * alphaF;
            using var br = new SolidBrush(Theme.Alpha(color, fa));
            var state = C.G.Save();
            try
            {
                C.G.SetClip(RectangleF.Intersect(C.G.ClipBounds, plot), CombineMode.Intersect);
                // Fill under curve down to plot bottom.
                var poly = new List<PointF>(pts);
                poly.Add(new PointF(pts[^1].X, plot.Bottom));
                poly.Add(new PointF(pts[0].X, plot.Bottom));
                C.G.FillPolygon(br, poly.ToArray());
            }
            finally { C.G.Restore(state); }
        }
        float lwV = MathF.Max(lineWidth, 1) * 0.75f;
        lwV = MathF.Max(lwV, 1f);
        float lw = (minimal ? MathF.Min(lwV, 2.2f) : lwV) * s;
        using var pen = new Pen(Theme.Alpha(color, alphaF), MathF.Max(lw, 1f))
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        var clipState = C.G.Save();
        try
        {
            C.G.SetClip(RectangleF.Intersect(C.G.ClipBounds, plot), CombineMode.Intersect);
            C.G.DrawLines(pen, pts.ToArray());
        }
        finally { C.G.Restore(clipState); }
    }

    private void DrawZoneBands(RectangleF plot, ChartSpec ch, double maxVal, float alphaF)
    {
        if (maxVal <= 0 || plot.Width <= 0 || plot.Height <= 0) return;
        void Band(double? thr, Color zc, float fa)
        {
            if (!thr.HasValue || !double.IsFinite(thr.Value)) return;
            float f = (float)Math.Clamp(thr.Value / maxVal, 0.0, 1.0);
            if (f >= 1f) return;
            float top = plot.Bottom - plot.Height * f;
            if (top <= plot.Top + 0.5f) return;
            using var br = new SolidBrush(Theme.Alpha(zc, fa * alphaF));
            C.G.FillRectangle(br, plot.Left, plot.Top, plot.Width, top - plot.Top);
        }
        Band(ch.ZoneWarn, Color.FromArgb(245, 158, 11), 0.14f);
        Band(ch.ZoneCrit, Color.FromArgb(239, 68, 68), 0.18f);
    }

    private void DrawMultiChart(RectangleF body, List<double> data, List<double> data2, Color color, Color color2, bool fill, int lineWidth, double tension, float percentMax, bool minimal, float alphaF, ChartSpec ch, bool stacked)
    {
        float s = S;
        float w = body.Width / s, h = body.Height / s;
        if (w <= 2f || h <= 2f) return;
        float padL = minimal ? 2f : MathF.Min(w * 0.24f, 26f);
        float padR = minimal ? 2f : 4f;
        float padT = minimal ? 3f : 4f;
        float padB = minimal ? 3f : 4f;
        float bx = (body.X - C.O.X) / s, by = (body.Y - C.O.Y) / s;
        var plot = VR(bx + padL, by + padT, w - padL - padR, h - padT - padB);
        if (plot.Width < 4 * s || plot.Height < 4 * s) return;
        if (plot.Height < (minimal ? 8f : 26f) * s) return;
        data ??= new List<double>();
        data2 ??= new List<double>();
        bool has2 = data2.Count > 0;
        int n1 = data.Count, n2 = data2.Count;
        int n = has2 ? Math.Min(n1, n2) : n1;
        if (n < 2) return;
        double[] a = new double[n], b = new double[n];
        for (int i = 0; i < n; i++)
        {
            double va = data[n1 - n + i];
            if (!double.IsFinite(va)) va = 0;
            if (stacked) va = Math.Max(0, va);
            a[i] = va;
            if (has2)
            {
                double vb = data2[n2 - n + i];
                if (!double.IsFinite(vb)) vb = 0;
                if (stacked) vb = Math.Max(0, vb);
                b[i] = vb;
            }
        }
        double maxVal;
        if (stacked)
        {
            double mx = 0;
            for (int i = 0; i < n; i++) if (a[i] + b[i] > mx) mx = a[i] + b[i];
            maxVal = mx > 0 ? Model.NiceCeil(mx) : 1.0;
        }
        else if (percentMax > 0) maxVal = percentMax;
        else
        {
            double mx = 0;
            for (int i = 0; i < n; i++) { if (a[i] > mx) mx = a[i]; if (b[i] > mx) mx = b[i]; }
            maxVal = mx > 0 ? Model.NiceCeil(mx) : 1.0;
        }
        if (maxVal <= 0) maxVal = 1.0;
        DrawZoneBands(plot, ch, maxVal, alphaF);
        if (!minimal)
        {
            Color grid = Theme.Alpha(Theme.Mix(Pal.Card, Pal.Text, 0.09f), 0.75f * alphaF);
            Color muted = Theme.Alpha(Pal.Muted, alphaF);
            float tickPx = MathF.Max(8f, 8f * C.FontScale);
            for (int k = 0; k <= 4; k++)
            {
                float yy = plot.Top + plot.Height * (1f - k / 4f);
                C.HLine(plot.Left, plot.Right, yy, grid, 1f);
                string lbl = FmtTick((float)(maxVal * k / 4.0));
                var lr = new RectangleF(body.Left, yy - tickPx * 0.55f * s, MathF.Max(padL - 4f, 1f) * s, tickPx * 1.6f * s);
                C.Text(lr, "right", lbl, tickPx, false, muted);
            }
        }
        float X(int i) => plot.Left + plot.Width * i / (n - 1f);
        float Y(double v) => plot.Bottom - plot.Height * (float)Math.Clamp(v / maxVal, 0.0, 1.0);
        List<PointF> CurveValues(double[] vals, bool cumulative)
        {
            var pts = new List<PointF>(n * 4);
            double VAt(int i) => cumulative ? a[i] + (has2 ? b[i] : 0.0) : vals[i];
            pts.Add(new PointF(X(0), Y(VAt(0))));
            float prevX = X(0), prevY = Y(VAt(0)), prevPrevY = prevY;
            for (int i = 1; i < n; i++)
            {
                float x = X(i), yy = Y(VAt(i));
                if (tension > 0.01 && n >= 3)
                {
                    float dx = (x - prevX) / 3f;
                    float nextY = Y(VAt(Math.Min(i + 1, n - 1)));
                    float c1y = prevY + (yy - prevPrevY) * (float)tension / 6f;
                    float c2y = yy - (nextY - prevY) * (float)tension / 6f;
                    float x0 = prevX, y0 = prevY, x1 = prevX + dx, y1 = c1y, x2 = x - dx, y2 = c2y, x3 = x, y3 = yy;
                    for (int step = 1; step <= 5; step++)
                    {
                        float t = step / 5f, mt = 1f - t;
                        float qx = mt * mt * mt * x0 + 3 * mt * mt * t * x1 + 3 * mt * t * t * x2 + t * t * t * x3;
                        float qy = mt * mt * mt * y0 + 3 * mt * mt * t * y1 + 3 * mt * t * t * y2 + t * t * t * y3;
                        pts.Add(new PointF(qx, qy));
                    }
                }
                else pts.Add(new PointF(x, yy));
                prevPrevY = prevY;
                prevY = yy;
                prevX = x;
            }
            return pts;
        }
        float lwV = MathF.Max(MathF.Max(lineWidth, 1) * 0.75f, 1f);
        float lw = (minimal ? MathF.Min(lwV, 2.2f) : lwV) * s;
        void FillPoly(List<PointF> poly, Color col, float alpha)
        {
            if (poly.Count < 3) return;
            using var br = new SolidBrush(Theme.Alpha(col, alpha * alphaF));
            var st = C.G.Save();
            try
            {
                C.G.SetClip(RectangleF.Intersect(C.G.ClipBounds, plot), CombineMode.Intersect);
                C.G.FillPolygon(br, poly.ToArray());
            }
            finally { C.G.Restore(st); }
        }
        void StrokeLine(List<PointF> pts, Color col, float width)
        {
            if (pts.Count < 2) return;
            using var pen = new Pen(Theme.Alpha(col, alphaF), MathF.Max(width, 1f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            var st = C.G.Save();
            try
            {
                C.G.SetClip(RectangleF.Intersect(C.G.ClipBounds, plot), CombineMode.Intersect);
                C.G.DrawLines(pen, pts.ToArray());
            }
            finally { C.G.Restore(st); }
        }
        var c1 = CurveValues(a, false);
        if (stacked)
        {
            var area1 = new List<PointF>(c1) { new PointF(c1[^1].X, plot.Bottom), new PointF(c1[0].X, plot.Bottom) };
            if (has2)
            {
                var cs = CurveValues(a, true);
                if (cs.Count >= 2 && c1.Count >= 2)
                {
                    var band = new List<PointF>(cs);
                    for (int i = c1.Count - 1; i >= 0; i--) band.Add(c1[i]);
                    FillPoly(band, color2, 0.30f);
                }
                FillPoly(area1, color, 0.30f);
                StrokeLine(cs, color2, lw);
                StrokeLine(c1, color, MathF.Max(lw * 0.8f, 1f));
            }
            else
            {
                FillPoly(area1, color, 0.28f);
                StrokeLine(c1, color, lw);
            }
        }
        else
        {
            List<PointF> c2 = null;
            if (has2) c2 = CurveValues(b, false);
            if (fill)
            {
                if (c2 != null)
                {
                    var area2 = new List<PointF>(c2) { new PointF(c2[^1].X, plot.Bottom), new PointF(c2[0].X, plot.Bottom) };
                    FillPoly(area2, color2, 18f / 255f);
                }
                var area1 = new List<PointF>(c1) { new PointF(c1[^1].X, plot.Bottom), new PointF(c1[0].X, plot.Bottom) };
                FillPoly(area1, color, 22f / 255f);
            }
            if (c2 != null) StrokeLine(c2, color2, lw);
            StrokeLine(c1, color, lw);
        }
    }

    private void DrawDistribution(RectangleF body, List<double> data, string unit, ChartSpec ch, Color color, float alphaF)
    {
        float s = S;
        float w = body.Width / s, h = body.Height / s;
        if (w <= 2f || h <= 2f) return;
        float bx = (body.X - C.O.X) / s, by = (body.Y - C.O.Y) / s;
        var vals = new List<double>();
        if (data != null) foreach (double d in data) if (double.IsFinite(d)) vals.Add(d);
        if (vals.Count == 0)
        {
            C.Text(VR(bx, by, w, h), "center", Loc.T("No data"), 10f, false, Theme.Alpha(Pal.Muted, alphaF));
            return;
        }
        double dataMin = vals[0], dataMax = vals[0];
        foreach (double d in vals) { if (d < dataMin) dataMin = d; if (d > dataMax) dataMax = d; }
        double lo = dataMin, hi = dataMax;
        if (hi - lo < 1e-9) { lo = dataMin - 0.5; hi = dataMax + 0.5; }
        const int bins = 10;
        int[] counts = new int[bins];
        foreach (double d in vals)
        {
            int idx = (int)((d - lo) / (hi - lo) * bins);
            idx = Math.Clamp(idx, 0, bins - 1);
            counts[idx]++;
        }
        int maxCount = 1;
        foreach (int c in counts) if (c > maxCount) maxCount = c;
        float labelDp = 8.5f;
        float labelH = C.VRow(false, labelDp);
        float plotTop = by + 2f;
        float plotBottom = by + h - labelH - 3f;
        float plotH = plotBottom - plotTop;
        if (plotH < 6f) return;
        float gap = MathF.Max(1.5f, w * 0.008f);
        float barW = (w - gap * (bins - 1)) / bins;
        if (barW <= 0f) return;
        for (int i = 0; i < bins; i++)
        {
            if (counts[i] <= 0) continue;
            float bh = MathF.Max(2f, plotH * counts[i] / (float)maxCount);
            var r = VR(bx + i * (barW + gap), plotBottom - bh, barW, bh);
            C.FillRound(r, MathF.Min(3f, barW * 0.3f) * s, Theme.Alpha(color, alphaF));
        }
        C.HLine(body.X, body.Right, C.O.Y + plotBottom * s, Theme.Alpha(Pal.CardBorder(), 0.6f * alphaF), MathF.Max(1f, s));
        Color muted = Theme.Alpha(Pal.Muted, alphaF);
        string minL = Model.FormatConverted(dataMin, unit, ch.Convert, ch.Decimals);
        string maxL = Model.FormatConverted(dataMax, unit, ch.Convert, ch.Decimals);
        float ly = by + h - labelH;
        C.Text(VR(bx, ly, w * 0.55f, labelH), "left", minL, labelDp, false, muted);
        C.Text(VR(bx + w * 0.45f, ly, w * 0.55f, labelH), "right", maxL, labelDp, false, muted);
    }

    private void DrawRanking(RectangleF body, string kind, List<TopProcessItem> procs, Color color, float alphaF, ChartSpec ch)
    {
        float s = S;
        float w = body.Width / s, h = body.Height / s;
        if (w <= 2f || h <= 2f) return;
        float bx = (body.X - C.O.X) / s, by = (body.Y - C.O.Y) / s;
        if (procs == null || procs.Count == 0)
        {
            C.Text(VR(bx, by, w, h), "center", Loc.T("No data"), 10f, false, Theme.Alpha(Pal.Muted, alphaF));
            return;
        }
        int rows = Math.Min(5, procs.Count);
        double maxVal = 0;
        for (int i = 0; i < rows; i++) if (procs[i].Value > maxVal) maxVal = procs[i].Value;
        if (maxVal <= 0) maxVal = 1;
        float rowGap = MathF.Min(4f, h * 0.03f);
        float rowH = (h - rowGap * (rows - 1)) / rows;
        float procText = 10.5f * Math.Clamp(ch != null && ch.TopProcessFontSize > 0 ? ch.TopProcessFontSize : 100, 50, 200) / 100f;
        float fs = MathF.Max(7f, MathF.Min(procText, rowH * 0.42f / MathF.Max(C.FontScale, 0.5f)));
        float textH = C.VRow(true, fs);
        Color nameCol = Theme.Alpha(Pal.Text, 0.92f * alphaF);
        Color valCol = Theme.Alpha(color, alphaF);
        for (int i = 0; i < rows; i++)
        {
            TopProcessItem item = procs[i];
            float y = by + i * (rowH + rowGap);
            string val = FormatTopProcessValue(kind, item.Value);
            float valW = MathF.Min(C.VWidth(val, true, fs) + 4f, w * 0.4f);
            float nameW = MathF.Max(8f, w - valW - 6f);
            string name = C.FitText(item.Name ?? "", false, fs, nameW);
            C.Text(VR(bx, y, nameW, textH), "left", name, fs, false, nameCol);
            C.Text(VR(bx + w - valW, y, valW, textH), "right", val, fs, true, valCol);
            float barY = y + textH + MathF.Max(1.5f, rowH * 0.05f);
            float barH = MathF.Min(7f, rowH - textH - 3f);
            if (barH < 2f) continue;
            C.FillRound(VR(bx, barY, w, barH), barH * 0.5f * s, Theme.Alpha(Pal.Muted, 0.18f * alphaF));
            float frac = (float)Math.Clamp(item.Value / maxVal, 0.0, 1.0);
            if (frac > 0.001f)
                C.FillRound(VR(bx, barY, MathF.Max(barH, w * frac), barH), barH * 0.5f * s, valCol);
        }
    }

    private void DrawGauge(RectangleF body, string text, double frac, Color color, string minTxt, string maxTxt, string fontSize, bool hud, float alphaF)
    {
        float s = S;
        float w = body.Width / s, h = body.Height / s;
        float sg = MathF.Min(w / 200f, h / 172f);
        float offY = (h - 172f * sg) / 2f;
        float cx = body.X + w / 2f * s;
        float cy = body.Y + (offY + 96f * sg) * s;
        float r = 76f * sg * s;
        float sw = (hud ? 9f : 14f) * sg * s;
        DrawArc(cx, cy, r, sw, 135f, 405f, Theme.Alpha(Pal.Muted, 0.22f * alphaF));
        if (frac > 0.001)
        {
            float sweep = 270f * (float)Math.Clamp(frac, 0.0, 1.0);
            DrawArc(cx, cy, r, sw, 135f, 135f + sweep, Theme.Alpha(color, alphaF));
        }
        float scalePx = MathF.Max(13f * sg, 7f);
        float sfDp = scalePx;
        float yScale = body.Y + (offY + 168f * sg) * s;
        float halfW = 32f * sg + 8f;
        float minCx = cx + r * MathF.Cos(135f * MathF.PI / 180f);
        float maxCx = cx + r * MathF.Cos(45f * MathF.PI / 180f);
        float labH = scalePx * 1.6f * C.FontScale * s;
        float labOff = scalePx * C.FontScale * s;
        var lr = new RectangleF(minCx - halfW / 2f * s, yScale - labOff, halfW * s, labH);
        C.Text(lr, "center", minTxt, sfDp, false, Theme.Alpha(Pal.Muted, alphaF));
        var rr = new RectangleF(maxCx - halfW / 2f * s, yScale - labOff, halfW * s, labH);
        C.Text(rr, "center", maxTxt, sfDp, false, Theme.Alpha(Pal.Muted, alphaF));

        float baseDp = fontSize switch { "sm" => 24f, "lg" => 36f, "xl" => 42f, _ => 30f };
        float sizeV = baseDp * sg;
        float maxW = 124f * sg;
        string label = string.IsNullOrEmpty(text) ? "--" : text;
        float measured = C.Measure(DashCanvas.CleanText(label), C.GetVFont(true, sizeV));
        if (measured > maxW && measured > 0) sizeV *= maxW / measured;
        var pr = new RectangleF(cx - r, cy - sizeV * C.FontScale * s * 0.75f, r * 2f, sizeV * C.FontScale * s * 1.5f);
        C.Text(pr, "center", label, sizeV, true, Theme.Alpha(color, alphaF));
    }

    private void DrawArc(float cx, float cy, float r, float width, float a0Deg, float a1Deg, Color color)
    {
        if (a1Deg <= a0Deg + 0.01f || color.A == 0) return;
        var rect = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
        using var pen = new Pen(color, MathF.Max(width, 1f))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
        };
        C.G.DrawArc(pen, rect, a0Deg, a1Deg - a0Deg);
    }

    private void DrawBar(RectangleF body, double frac, Color color, string minTxt, string maxTxt, bool hud, float alphaF, bool vertical = false, bool showRange = true)
    {
        float s = S;
        float bw = body.Width / s, bh = body.Height / s;
        if (bw <= 4f || bh <= 4f) return;
        float pad = 3f;
        float bx0 = (body.X - C.O.X) / s, by0 = (body.Y - C.O.Y) / s;
        float f = (float)Math.Clamp(frac, 0.0, 1.0);
        float textPx = MathF.Max(9f * C.FontScale, 8f);
        float lh = textPx * 1.6f;
        Color lc = Theme.Alpha(Pal.Muted, alphaF);
        if (vertical)
        {
            float trackW;
            if (hud) trackW = Math.Clamp(bw * 0.24f, 5f, 9f);
            else
            {
                float tw = bw * 0.36f;
                if (tw < 22f) tw = MathF.Min(bw * 0.6f, 22f);
                if (tw > 56f) tw = 56f;
                trackW = tw;
            }
            float trackX = bx0 + (bw - trackW) / 2f;
            float trackTop = by0 + pad;
            float trackBottom = showRange ? by0 + bh - lh - 2f : by0 + bh - pad;
            float vTrackH = MathF.Max(trackBottom - trackTop, 2f);
            var vtrack = VR(trackX, trackTop, trackW, vTrackH);
            float vRadius = trackW / 2f;
            C.FillRound(vtrack, vRadius * s, Theme.Alpha(Pal.Muted, (hud ? 0.16f : 0.22f) * alphaF));
            if (f > 0.001f)
            {
                float fh = MathF.Max(vtrack.Height * f, 1f * s);
                var fr = new RectangleF(vtrack.X, vtrack.Bottom - fh, vtrack.Width, fh);
                C.FillRound(fr, vRadius * s, Theme.Alpha(color, alphaF));
            }
            if (showRange)
            {
                float labelRectY = by0 + bh - lh;
                C.Text(VR(bx0 + pad + 2f, labelRectY, bw * 0.45f, lh), "left", minTxt, textPx, false, lc);
                C.Text(VR(bx0 + bw - bw * 0.45f - pad - 2f, labelRectY, bw * 0.45f, lh), "right", maxTxt, textPx, false, lc);
            }
            return;
        }
        float trackH, top;
        if (hud)
        {
            trackH = Math.Clamp(bh * 0.24f, 5f, 9f);
            top = showRange ? MathF.Max(bh * 0.42f - trackH * 0.5f, 0f) : MathF.Max((bh - trackH) / 2f, 0f);
        }
        else
        {
            float th = bh * 0.36f;
            if (th < 22f) th = MathF.Min(bh * 0.6f, 22f);
            if (th > 56f) th = 56f;
            trackH = th;
            top = showRange ? MathF.Max(bh * 0.5f - trackH * 0.5f - bh * 0.07f, 0f) : MathF.Max((bh - trackH) / 2f, 0f);
        }
        float radius = trackH / 2f;
        float bx = bx0, by = by0;
        var track = VR(bx + pad, by + top, MathF.Max(bw - pad * 2f, 2f), trackH);
        C.FillRound(track, radius * s, Theme.Alpha(Pal.Muted, (hud ? 0.16f : 0.22f) * alphaF));
        if (f > 0.001f)
        {
            float fw = MathF.Max(track.Width * f, 1f * s);
            var fr = new RectangleF(track.X, track.Y, fw, track.Height);
            C.FillRound(fr, radius * s, Theme.Alpha(color, alphaF));
        }
        if (showRange)
        {
            float labelY = MathF.Min(bh - 1f, top + trackH + textPx * 1.25f);
            C.Text(VR(bx + pad + 2f, by + labelY - textPx * 1.3f, bw * 0.45f, lh), "left", minTxt, textPx, false, lc);
            C.Text(VR(bx + bw - bw * 0.45f - pad - 2f, by + labelY - textPx * 1.3f, bw * 0.45f, lh), "right", maxTxt, textPx, false, lc);
        }
    }

    private void DrawClockBlock(RectangleF body, string time, string date, Color color, float alphaF)
    {
        float s = S;
        float bw = body.Width / s, bh = body.Height / s;
        if (bw < 8f || bh < 8f) return;
        float bx = (body.X - C.O.X) / s, by = (body.Y - C.O.Y) / s;
        bool hasDate = !string.IsNullOrEmpty(date);
        float timeDp = MathF.Max(10f, MathF.Min(bh * (hasDate ? 0.46f : 0.62f), 46f));
        float avail = bw * 0.94f;
        float tw = C.VWidth(time, true, timeDp);
        if (tw > avail && tw > 0f) timeDp = MathF.Max(8f, timeDp * avail / tw);
        float timeH = C.VRow(true, timeDp);
        float dateDp = MathF.Max(8.5f, MathF.Min(14f, bh * 0.2f));
        float dateH = hasDate ? C.VRow(false, dateDp) : 0f;
        float gap = hasDate ? MathF.Max(2f, bh * 0.04f) : 0f;
        float totalH = timeH + gap + dateH;
        float top = by + MathF.Max(0f, (bh - totalH) / 2f);
        C.Text(VR(bx, top, bw, timeH), "center", time, timeDp, true, Theme.Alpha(color, alphaF));
        if (hasDate)
            C.Text(VR(bx, top + timeH + gap, bw, dateH), "center", date, dateDp, false, Theme.Alpha(Pal.Muted, alphaF));
    }

    private void DrawStatsBlock(RectangleF body, List<double> data, string unit, ChartSpec ch, Color color, float alphaF)
    {
        float s = S;
        float bw = body.Width / s, bh = body.Height / s;
        if (bw < 8f || bh < 8f) return;
        float bx = (body.X - C.O.X) / s, by = (body.Y - C.O.Y) / s;
        double sum = 0, mn = double.MaxValue, mx = double.MinValue;
        int n = 0;
        if (data != null)
        {
            foreach (double d in data)
            {
                if (!double.IsFinite(d)) continue;
                sum += d; mn = Math.Min(mn, d); mx = Math.Max(mx, d); n++;
            }
        }
        string[] labels = { Loc.T("Average"), Loc.T("Minimum"), Loc.T("Maximum") };
        string[] vals = n > 0
            ? new[]
            {
                Model.FormatConverted(sum / n, unit, ch.Convert, ch.Decimals),
                Model.FormatConverted(mn, unit, ch.Convert, ch.Decimals),
                Model.FormatConverted(mx, unit, ch.Convert, ch.Decimals),
            }
            : new[] { "--", "--", "--" };
        float rowH = bh / 3f;
        float fs = Math.Clamp(rowH * 0.5f / MathF.Max(C.FontScale, 0.5f), 7.5f, 13.5f);
        float textH = C.VRow(true, fs);
        for (int i = 0; i < 3; i++)
        {
            float y = by + i * rowH + MathF.Max(0f, (rowH - textH) / 2f);
            C.Text(VR(bx, y, bw * 0.5f, textH), "left", labels[i], fs, false, Theme.Alpha(Pal.Muted, alphaF));
            C.Text(VR(bx + bw * 0.45f, y, bw * 0.55f, textH), "right", vals[i], fs, true, Theme.Alpha(color, alphaF));
        }
    }

    private void DrawMetric(RectangleF mrect, SensorSpec sensor, CardSpec card, bool standalone, List<MetricHit> hits)
    {
        float s = S;
        bool hud = Pal.Hud;
        if (!standalone) hits.Add(new MetricHit { SensorId = sensor.Id, Rect = mrect });
        if (!hud)
        {
            float rr = Pal.InsetRadius(11f);
            C.FillRound(mrect, rr * s, Pal.InsetFill(true));
            Color ib = Pal.InsetBorder(true);
            if (ib.A > 0) C.StrokeRound(mrect, rr * s, ib, MathF.Max(1f * s, 1f));
        }
        float rw = mrect.Width / s, rh = mrect.Height / s;
        float bx = (mrect.X - C.O.X) / s, by = (mrect.Y - C.O.Y) / s;
        float padH = hud ? 0f : 9f;
        float padV = hud ? 5f : 4f;
        float minH = hud ? 32f : 30f;
        float x = padH;
        float w = MathF.Max(rw - padH * 2f, 8f);
        float[] fs = MetricFontSizes(sensor.FontSize);
        bool showMm = HasMinMax(sensor);
        float labelDp = fs[0];
        float valDp = hud ? fs[1] + 1f : fs[1];
        float textH = MathF.Max(C.VRow(false, labelDp), C.VRow(true, valDp));
        float mainH = MathF.Max(textH, minH - padV * 2f);
        float mainY = padV;
        float cy = mainY + mainH / 2f;
        bool stroke = Pal.Transparency >= 50;

        float chevW = 0f;
        if (!hud)
        {
            chevW = 14f;
            C.Text(VR(bx + x, by + cy - 10f, chevW, 20f), "center", showMm ? "−" : "+", 12f, true, Pal.Muted, stroke);
        }
        x += chevW;
        w -= chevW;

        SensorValue val = Snap.GetValue(sensor.SensorId);
        Color col = Pal.Text;
        Color sparkCol = Pal.Accent;
        bool dim = false;
        string text;
        if (val != null)
        {
            text = Model.FormatValue(val.Value, val.Unit, sensor.Convert, sensor.Decimals);
            double numeric = Model.ConvertNumeric(val.Value, val.Unit, sensor.Convert);
            string hex = Model.SensorColorOf(sensor, numeric);
            if (hex != null)
            {
                col = Theme.ParseHex(hex, Pal.Text);
                sparkCol = col;
            }
        }
        else if (standalone)
        {
            string lk = Data.SensorText(sensor);
            if (lk != null) { text = lk; dim = true; }
            else text = "--";
            col = Pal.Text;
            if (sensor.SensorColor != null && sensor.SensorColor.Enabled && !string.IsNullOrEmpty(sensor.SensorColor.BaseColor))
            {
                col = Theme.ParseHex(sensor.SensorColor.BaseColor, Pal.Text);
                sparkCol = col;
            }
        }
        else
        {
            text = Loc.T("No data");
            dim = true;
        }

        float valMeasured = C.VWidth(text, true, valDp);
        float valReserve = MathF.Min(w, valMeasured + 6f);
        float valDrawW = MathF.Min(w, valMeasured + 22f);
        float sparkW = sensor.Sparkline ? 42f + 8f : 0f;
        float labelX = x + (hud ? 0f : 2f);
        float labelRight = x + w - valReserve - sparkW - 6f;
        float labelW = MathF.Max(labelRight - labelX, 4f);
        string label = string.IsNullOrEmpty(sensor.Label) ? "Sensor" : sensor.Label;
        if (hud) label = label.ToUpperInvariant();
        C.Text(VR(bx + labelX, by + mainY, labelW, mainH), "left", label, labelDp, false, Pal.Muted, stroke);

        if (sensor.Sparkline)
        {
            var sr = VR(bx + x + w - valReserve - 8f - 42f, by + cy - 7f, 42f, 14f);
            DrawSparkline(sr, Data.SparkData(sensor), sparkCol, s);
        }
        Color vc = dim ? Theme.Alpha(col, 0.45f) : col;
        C.Text(VR(bx + x + w - valDrawW, by + mainY, valDrawW, mainH), "right", text, valDp, true, vc, stroke);

        if (showMm)
        {
            var (mn, mx) = Data.MinMax(sensor);
            float mmh = C.VRow(true, fs[2]);
            float mmY = mainY + mainH + 4f;
            float mmX = x + (hud ? 0f : 16f);
            float mmW = w - (hud ? 0f : 16f);
            C.Text(VR(bx + mmX, by + mmY, mmW / 2f, mmh), "left", "Min " + mn, fs[2], true, Pal.Accent, stroke);
            C.Text(VR(bx + mmX + mmW / 2f, by + mmY, mmW / 2f, mmh), "right", "Max " + mx, fs[2], true, Pal.Accent, stroke);
        }
    }

    private void DrawSparkline(RectangleF r, List<double> data, Color color, float s)
    {
        if (data.Count < 2) return;
        double mn = double.MaxValue, mx = double.MinValue;
        foreach (double d in data) { if (d < mn) mn = d; if (d > mx) mx = d; }
        double range = mx - mn;
        if (range == 0) range = 1;
        int n = data.Count;
        var pts = new PointF[n];
        for (int i = 0; i < n; i++)
        {
            float x = r.Left + r.Width * i / (n - 1f);
            float y = r.Bottom - ((float)((data[i] - mn) / range) * (r.Height - 2f * s) + 1f * s);
            pts[i] = new PointF(x, y);
        }
        using var pen = new Pen(color, MathF.Max(1f * s, 1f)) { LineJoin = LineJoin.Round };
        C.G.DrawLines(pen, pts);
    }
}
