// Colors, palette building and clock helpers (port of companion/src/theme.rs).
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

namespace HardwareMonitor;

public static class Theme
{
    // ── Color helpers (straight-alpha arithmetic) ────────────────────────────

    public static Color ParseHex(string hex, Color fallback)
    {
        if (hex == null) return fallback;
        string s = hex.Trim();
        if (s.Length == 0) return fallback;
        if (s.StartsWith("#")) s = s.Substring(1);
        if (s.Length == 3)
        {
            string owned = "";
            foreach (char c in s) { owned += c; owned += c; }
            s = owned;
        }
        else if (s.Length == 8)
        {
            s = s.Substring(2);
        }
        if (s.Length != 6) return fallback;
        foreach (char c in s)
        {
            if (!Uri.IsHexDigit(c)) return fallback;
        }
        int r = Convert.ToInt32(s.Substring(0, 2), 16);
        int g = Convert.ToInt32(s.Substring(2, 2), 16);
        int b = Convert.ToInt32(s.Substring(4, 2), 16);
        return Color.FromArgb(255, r, g, b);
    }

    public static string HexOf(Color c)
    {
        return $"#{c.R:x2}{c.G:x2}{c.B:x2}";
    }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        int F(int x, int y) => (int)Math.Clamp(MathF.Round(x + (y - x) * t, MidpointRounding.AwayFromZero), 0f, 255f);
        return Color.FromArgb(255, F(a.R, b.R), F(a.G, b.G), F(a.B, b.B));
    }

    /// Same RGB as c, with the alpha replaced by a (0..1).
    public static Color Alpha(Color c, float a)
    {
        int a8 = (int)MathF.Round(Math.Clamp(a, 0f, 1f) * 255f, MidpointRounding.AwayFromZero);
        return Color.FromArgb(Math.Clamp(a8, 0, 255), c.R, c.G, c.B);
    }

    public static Color WithAlphaFactor(Color c, float factor)
    {
        if (c.A == 0) return Color.Transparent;
        int a = (int)MathF.Round(c.A * Math.Clamp(factor, 0f, 1f), MidpointRounding.AwayFromZero);
        return Color.FromArgb(Math.Clamp(a, 0, 255), c.R, c.G, c.B);
    }

    /// Blends a possibly translucent color over an opaque base.
    public static Color Over(Color top, Color bottom)
    {
        if (top.A >= 255) return Color.FromArgb(255, top.R, top.G, top.B);
        if (top.A == 0) return Color.FromArgb(255, bottom.R, bottom.G, bottom.B);
        float a = top.A / 255f;
        int F(int x, int y) => (int)Math.Clamp(MathF.Round(x * a + y * (1f - a), MidpointRounding.AwayFromZero), 0f, 255f);
        return Color.FromArgb(255, F(top.R, bottom.R), F(top.G, bottom.G), F(top.B, bottom.B));
    }

    public static float Luminance(Color c)
    {
        return (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;
    }

    public static Color OnAccent(Color accent)
    {
        return Luminance(accent) > 0.55f ? Color.FromArgb(255, 0x0B, 0x12, 0x20) : Color.White;
    }

    public static Color Readable(Color baseColor, bool light)
    {
        return light ? Mix(baseColor, Color.Black, 0.28f) : Mix(baseColor, Color.White, 0.18f);
    }

    public static Color DarkenTo(Color c, float maxLum)
    {
        for (int i = 0; i < 8; i++)
        {
            if (Luminance(c) <= maxLum) break;
            c = Mix(c, Color.Black, 0.20f);
        }
        return Color.FromArgb(255, c.R, c.G, c.B);
    }

    public static Color LightenTo(Color c, float minLum)
    {
        for (int i = 0; i < 8; i++)
        {
            if (Luminance(c) >= minLum) break;
            c = Mix(c, Color.White, 0.20f);
        }
        return Color.FromArgb(255, c.R, c.G, c.B);
    }

    public static (float h, float s, float v) ToHsv(Color c)
    {
        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        float v = max;
        float d = max - min;
        float s = max <= 0f ? 0f : d / max;
        if (d <= 0f) return (0f, s, v);
        float h;
        if (max == r) h = (g - b) / d + (g < b ? 6f : 0f);
        else if (max == g) h = (b - r) / d + 2f;
        else h = (r - g) / d + 4f;
        h /= 6f;
        return (h, s, v);
    }

    public static Color FromHsv(float h, float s, float v)
    {
        h = ((h % 1f) + 1f) % 1f;
        s = Math.Clamp(s, 0f, 1f);
        v = Math.Clamp(v, 0f, 1f);
        int i = (int)MathF.Floor(h * 6f);
        float f = h * 6f - i;
        float p = v * (1f - s);
        float q = v * (1f - f * s);
        float t = v * (1f - (1f - f) * s);
        float r, g, b;
        switch (((i % 6) + 6) % 6)
        {
            case 0: r = v; g = t; b = p; break;
            case 1: r = q; g = v; b = p; break;
            case 2: r = p; g = v; b = t; break;
            case 3: r = p; g = q; b = v; break;
            case 4: r = t; g = p; b = v; break;
            default: r = v; g = p; b = q; break;
        }
        int R = (int)MathF.Round(r * 255f, MidpointRounding.AwayFromZero);
        int G = (int)MathF.Round(g * 255f, MidpointRounding.AwayFromZero);
        int B = (int)MathF.Round(b * 255f, MidpointRounding.AwayFromZero);
        return Color.FromArgb(255, Math.Clamp(R, 0, 255), Math.Clamp(G, 0, 255), Math.Clamp(B, 0, 255));
    }

    public static Color ShiftHue(Color c, float degrees)
    {
        var (h, s, v) = ToHsv(c);
        h = ((((h * 360f + degrees) % 360f) + 360f) % 360f) / 360f;
        s = Math.Clamp(s + 0.1f, 0.45f, 0.9f);
        v = Math.Clamp(v, 0.55f, 0.95f);
        return FromHsv(h, s, v);
    }

    public static bool IsLight(Color c) => Luminance(c) > 0.5f;

    // ── System dark mode ─────────────────────────────────────────────────────

    public static bool SystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key != null)
            {
                object v = key.GetValue("AppsUseLightTheme");
                if (v is int n) return n == 0;
            }
        }
        catch { }
        return true;
    }

    // ── Palette ──────────────────────────────────────────────────────────────

    public static Pal BuildPalette(LayoutModel layout, int? pid, bool materialDark = false, (byte r, byte g, byte b)? wallSeed = null)
    {
        return Pal.Build(layout, pid, materialDark, wallSeed);
    }
}

public sealed class Pal
{
    public Color Bg, Card, CardSub, Accent, Text, Muted, Border, Danger, Warning, Success, OnAccent;
    public bool Light, Glass, Outline, Liquid, Material, Hud;
    public int Transparency;

    public static Pal Build(LayoutModel layout, int? pid, bool materialDark, (byte r, byte g, byte b)? wallpaperSeed)
    {
        int transparency = Math.Clamp(layout.CardTransparencyFor(pid), 0, 100);
        string cs = layout.CardStyleFor(pid) ?? "";
        var p = new Pal
        {
            Bg = Theme.ParseHex(layout.ThemeColor(pid, "--bg", "#000000"), Color.Black),
            Card = Theme.ParseHex(layout.ThemeColor(pid, "--card", "#121212"), Color.FromArgb(255, 0x12, 0x12, 0x12)),
            CardSub = Theme.ParseHex(layout.ThemeColor(pid, "--card-sub", "#1a1a1a"), Color.FromArgb(255, 0x1A, 0x1A, 0x1A)),
            Accent = Theme.ParseHex(layout.ThemeColor(pid, "--accent", "#38bdf8"), Color.FromArgb(255, 0x38, 0xBD, 0xF8)),
            Text = Theme.ParseHex(layout.ThemeColor(pid, "--text", "#f8fafc"), Color.FromArgb(255, 0xF8, 0xFA, 0xFC)),
            Muted = Theme.ParseHex(layout.ThemeColor(pid, "--muted", "#a3a3a3"), Color.FromArgb(255, 0xA3, 0xA3, 0xA3)),
            Border = Theme.ParseHex(layout.ThemeColor(pid, "--border", "#262626"), Color.FromArgb(255, 0x26, 0x26, 0x26)),
            Danger = Color.Black,
            Warning = Color.Black,
            Success = Color.Black,
            OnAccent = Color.White,
            Light = false,
            Glass = cs == "glass",
            Outline = cs == "outline",
            Liquid = cs == "liquid",
            Material = cs == "material",
            Hud = cs == "hud",
            Transparency = transparency,
        };
        p.Light = Theme.Luminance(p.Bg) > 0.5f;
        if (p.Material)
        {
            ApplyMaterialYou(p, materialDark, wallpaperSeed);
        }
        p.Danger = Theme.Readable(Color.FromArgb(255, 0xF4, 0x3F, 0x5E), p.Light);
        p.Warning = Theme.Readable(Color.FromArgb(255, 0xF5, 0x9E, 0x0B), p.Light);
        p.Success = Theme.Readable(Color.FromArgb(255, 0x10, 0xB9, 0x81), p.Light);
        p.OnAccent = Theme.OnAccent(p.Accent);
        return p;
    }

    private static void ApplyMaterialYou(Pal p, bool dark, (byte r, byte g, byte b)? wallpaperSeed)
    {
        Color seed0 = wallpaperSeed is { } s0
            ? Color.FromArgb(255, s0.r, s0.g, s0.b)
            : Color.FromArgb(255, 0x67, 0x50, 0xA4);
        var (h, s, v) = Theme.ToHsv(seed0);
        Color seed = Theme.FromHsv(h, Math.Clamp(s, 0.35f, 0.85f), Math.Clamp(v, 0.45f, 0.85f));
        if (dark)
        {
            p.Bg = Theme.Mix(seed, Color.FromArgb(255, 0x14, 0x12, 0x18), 0.92f);
            p.Card = Theme.Mix(seed, Color.FromArgb(255, 0x1D, 0x1B, 0x20), 0.86f);
            p.CardSub = Theme.Mix(seed, Color.FromArgb(255, 0x26, 0x23, 0x2B), 0.80f);
            p.Accent = Theme.LightenTo(Theme.Mix(seed, Color.White, 0.45f), 0.62f);
            p.Text = Theme.Mix(seed, Color.FromArgb(255, 0xE6, 0xE0, 0xE9), 0.90f);
            p.Muted = Theme.Mix(seed, Color.FromArgb(255, 0xCA, 0xC4, 0xD0), 0.82f);
            p.Border = Theme.Mix(seed, Color.FromArgb(255, 0x49, 0x45, 0x4F), 0.80f);
        }
        else
        {
            p.Bg = Theme.Mix(seed, Color.FromArgb(255, 0xF7, 0xF2, 0xFA), 0.92f);
            p.Card = Theme.Mix(seed, Color.White, 0.86f);
            p.CardSub = Theme.Mix(seed, Color.FromArgb(255, 0xEC, 0xE6, 0xF0), 0.78f);
            p.Accent = Theme.DarkenTo(Theme.Mix(seed, Color.Black, 0.10f), 0.46f);
            p.Text = Theme.Mix(seed, Color.FromArgb(255, 0x1D, 0x1B, 0x20), 0.90f);
            p.Muted = Theme.Mix(seed, Color.FromArgb(255, 0x49, 0x45, 0x4F), 0.75f);
            p.Border = Theme.Mix(seed, Color.FromArgb(255, 0xCA, 0xC4, 0xD0), 0.72f);
        }
        p.Light = !dark;
    }

    public Color CardFill()
    {
        Color fill;
        if (Glass) fill = Theme.Alpha(Card, 0.62f);
        else if (Liquid) fill = Theme.Alpha(Theme.Mix(Card, Color.White, 0.10f), 0.42f);
        else if (Hud) fill = Theme.Alpha(Theme.Mix(Card, Bg, 0.15f), 0.82f);
        else if (Outline) return Color.Transparent;
        else fill = Card;
        return Theme.WithAlphaFactor(fill, 1f - Transparency / 100f);
    }

    public Color CardBorder()
    {
        if (Glass) return Theme.Alpha(Text, 0.16f);
        if (Liquid) return Theme.Alpha(Theme.Mix(Text, Accent, 0.30f), Light ? 0.50f : 0.42f);
        if (Material) return Theme.Mix(Card, Text, Light ? 0.05f : 0.06f);
        if (Hud) return Theme.Alpha(Theme.Mix(Card, Text, 0.13f), 0.85f);
        if (Outline) return Theme.Mix(Bg, Text, 0.28f);
        return Theme.Mix(Card, Text, 0.075f);
    }

    public float CardRadius()
    {
        if (Material) return 28f;
        if (Liquid) return 26f;
        if (Hud) return 14f;
        return 20f;
    }

    public Color InsetFill(bool cardInset)
    {
        float f = 1f;
        if (cardInset) f = 1f - Transparency / 100f;
        if (Glass) return Theme.Alpha(CardSub, 0.55f * f);
        if (Liquid) return Theme.Alpha(Theme.Mix(CardSub, Color.White, 0.12f), 0.34f * f);
        if (Material)
        {
            Color c = Theme.Mix(Card, Accent, Light ? 0.07f : 0.12f);
            return f >= 1f ? c : Theme.Alpha(c, f);
        }
        if (Outline) return Color.Transparent;
        Color d = Theme.Mix(Card, Text, 0.04f);
        return f >= 1f ? d : Theme.Alpha(d, f);
    }

    public Color InsetBorder(bool cardInset)
    {
        if (Glass) return Theme.Alpha(Text, 0.10f);
        if (Liquid) return Theme.Alpha(Theme.Mix(Text, Color.White, 0.45f), Light ? 0.50f : 0.24f);
        if (Material) return Color.Transparent;
        if (Outline) return Theme.Mix(Bg, Text, 0.18f);
        return Theme.Mix(Card, Text, 0.065f);
    }

    public float InsetRadius(float baseDp)
    {
        return (Liquid || Material) ? baseDp + 4f : baseDp;
    }

    public Color PanelFill()
    {
        if (Hud) return Theme.Alpha(Card, 0.88f);
        if (Glass) return Theme.Alpha(Card, 0.62f);
        if (Liquid) return Theme.Alpha(Theme.Mix(Card, Color.White, Light ? 0.50f : 0.20f), 0.46f);
        if (Material) return Card;
        if (Outline) return Color.Transparent;
        return Card;
    }

    public Color PanelBorder()
    {
        if (Hud) return Theme.Alpha(Theme.Mix(Card, Text, 0.13f), 0.85f);
        if (Glass) return Theme.Alpha(Text, 0.16f);
        if (Liquid) return Theme.Alpha(Theme.Mix(Text, Accent, 0.30f), Light ? 0.45f : 0.38f);
        if (Material) return Theme.Mix(Card, Text, Light ? 0.05f : 0.06f);
        if (Outline) return Theme.Mix(Bg, Text, 0.28f);
        return Theme.Mix(Card, Text, 0.08f);
    }

    public float PanelRadius()
    {
        if (Material) return 28f;
        if (Liquid) return 24f;
        if (Hud) return 14f;
        return 20f;
    }

    public Color InputBorder()
    {
        if (Material) return Theme.Mix(Card, Text, 0.10f);
        if (Liquid) return Theme.Alpha(Theme.Mix(Text, Color.White, 0.45f), Light ? 0.45f : 0.25f);
        return Theme.Mix(Card, Text, 0.13f);
    }

    public float InputRadius()
    {
        if (Material) return 16f;
        if (Liquid) return 14f;
        return 10f;
    }

    public float ButtonRadius()
    {
        if (Material) return 22f;
        if (Liquid) return 16f;
        return 12f;
    }

    public Color InputBg()
    {
        if (Material) return Theme.Mix(Card, Accent, Light ? 0.09f : 0.14f);
        if (Liquid) return Theme.Alpha(CardSub, 0.36f);
        if (Glass) return Theme.Alpha(CardSub, 0.60f);
        return Theme.Mix(Card, Text, 0.05f);
    }

    public Color SoftChip() => Theme.Mix(Card, Text, 0.06f);
    public Color SoftChipBorder() => Theme.Mix(Card, Text, 0.12f);
    public Color TonalBg() => Theme.Mix(Card, Accent, 0.16f);
    public Color TonalBorder() => Theme.Alpha(Accent, 0.42f);
}

public static class ThemeExtra
{
    // ── Wallpaper helpers ────────────────────────────────────────────────────

    /// Dominant saturated color of an image (mirrors WallpaperStore.ComputeSeed).
    public static (byte r, byte g, byte b)? ComputeSeed(Bitmap img)
    {
        if (img == null) return null;
        int w = img.Width, h = img.Height;
        if (w == 0 || h == 0) return null;
        int stepX = Math.Max(w / 48, 1);
        int stepY = Math.Max(h / 48, 1);
        double sr = 0, sg = 0, sb = 0, sw = 0;
        double ar = 0, ag = 0, ab = 0, an = 0;
        for (int y = 0; y < h; y += stepY)
        {
            for (int x = 0; x < w; x += stepX)
            {
                Color p = img.GetPixel(x, y);
                double r = p.R, g = p.G, b = p.B;
                ar += r; ag += g; ab += b; an += 1.0;
                double mx = Math.Max(r, Math.Max(g, b));
                double mn = Math.Min(r, Math.Min(g, b));
                double sat = mx == 0.0 ? 0.0 : (mx - mn) / mx;
                if (!(mx < 40.0 || mn > 235.0 || sat < 0.15))
                {
                    double wgt = sat * (1.0 - Math.Abs((mx + mn) / 510.0 - 0.55));
                    sr += r * wgt; sg += g * wgt; sb += b * wgt; sw += wgt;
                }
            }
        }
        if (sw > 0.0)
            return ((byte)(sr / sw), (byte)(sg / sw), (byte)(sb / sw));
        if (an > 0.0)
            return ((byte)(ar / an), (byte)(ag / an), (byte)(ab / an));
        return null;
    }

    /// Save a picked photo as wallpaper.jpg (scaled down in powers of two like the Rust app).
    public static void SaveWallpaperFromFile(string src, string dst)
    {
        using var img = new Bitmap(src);
        int sw = img.Width, sh = img.Height;
        int max = Math.Max(sw, sh);
        int scale = 1;
        while (max / (scale * 2) >= 2048) scale *= 2;
        int w = Math.Max(sw / scale, 1);
        int h = Math.Max(sh / scale, 1);
        string dir = Path.GetDirectoryName(dst);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        Bitmap resized = null;
        Bitmap source = img;
        try
        {
            if (w != sw || h != sh)
            {
                resized = new Bitmap(w, h);
                using var g = Graphics.FromImage(resized);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(img, 0, 0, w, h);
                source = resized;
            }
            SaveJpeg(source, dst, 86L);
        }
        finally
        {
            resized?.Dispose();
        }
    }

    public static void SaveJpeg(Bitmap bmp, string path, long quality)
    {
        ImageCodecInfo codec = null;
        foreach (var c in ImageCodecInfo.GetImageEncoders())
        {
            if (c.FormatID == ImageFormat.Jpeg.Guid) { codec = c; break; }
        }
        if (codec == null)
        {
            bmp.Save(path, ImageFormat.Jpeg);
            return;
        }
        using var encParams = new EncoderParameters(1);
        encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        bmp.Save(path, codec, encParams);
    }

    public static string WallpaperPath(string dataDir) => Path.Combine(dataDir, "wallpaper.jpg");

    public static string DataDirDefault()
    {
        string appData = Environment.GetEnvironmentVariable("APPDATA") ?? "";
        if (!string.IsNullOrEmpty(appData)) return Path.Combine(appData, "HardwareMonitorEmulator");
        return ".";
    }

    // ── Clock ────────────────────────────────────────────────────────────────

    public static (string time, string date) ClockParts(LayoutModel layout)
    {
        DateTime now = DateTime.Now;
        int h24 = now.Hour, m = now.Minute, s = now.Second;
        string tf = layout.ClockTimeFormat ?? "";
        string time;
        if (tf == "12" || tf == "12s")
        {
            string ampm = h24 < 12 ? "AM" : "PM";
            int h12 = h24 % 12;
            if (h12 == 0) h12 = 12;
            time = tf == "12s"
                ? $"{h12:00}:{m:00}:{s:00} {ampm}"
                : $"{h12:00}:{m:00} {ampm}";
            time = time.Replace("AM", "am").Replace("PM", "pm");
        }
        else
        {
            time = tf == "24s" ? $"{h24:00}:{m:00}:{s:00}" : $"{h24:00}:{m:00}";
        }
        int d = now.Day, mo = now.Month, y = now.Year;
        string date;
        switch (layout.ClockDateFormat ?? "")
        {
            case "dmy_slash": date = $"{d:00}/{mo:00}/{y}"; break;
            case "mdy_slash": date = $"{mo:00}/{d:00}/{y}"; break;
            case "ymd_dash": date = $"{y}-{mo:00}-{d:00}"; break;
            case "none": date = ""; break;
            default: date = $"{d:00}.{mo:00}.{y}"; break;
        }
        return (time, date);
    }
}
