// Layout data model, JSON conversion, clamping and sensor value math (port of model.rs).
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HardwareMonitor;

public sealed class Preset
{
    public string Key = "";
    public string Name = "";
    public string Bg = "";
    public string Card = "";
    public string CardSub = "";
    public string Accent = "";
    public string Text = "";
    public string Muted = "";
    public string Border = "";
    public string[] Colors() => new[] { Bg, Card, CardSub, Accent, Text, Muted, Border };
}

public sealed class PageDef
{
    public string Id = "";
    public string Name = "";
}

public sealed class Threshold
{
    public double Value;
    public string Color = "#f59e0b";
}

public sealed class DynamicColor
{
    public bool Enabled;
    public string BaseColor = "";
    public List<Threshold> Thresholds = new();
    public string ColorSensorId = "";
    public string ColorSensorSource = "hwinfo";
    public string ColorSensorConvert = "none";
}

public sealed class SensorColor
{
    public bool Enabled;
    public string BaseColor = "#ffffff";
    public List<Threshold> Thresholds = new();
}

public sealed class ChartSpec
{
    public string Id = "";
    public string Title = "Chart";
    public string SensorId = "";
    public string Source = "hwinfo";
    public string Color = "#38bdf8";
    public string FontSize = "md";
    public int Decimals = 1;
    public string Convert = "none";
    public bool Fill = true;
    public int LineWidth = 2;
    public string DisplayType = "chart";
    public string TopProcesses = "";
    public int TopProcessFontSize = 100;
    public double? RangeMin;
    public double? RangeMax;
    public string SensorId2 = "";
    public string Color2 = "#f472b6";
    public double? ZoneWarn;
    public double? ZoneCrit;
    public int HistoryMinutes;
    public DynamicColor DynamicColor;
    // Free block rect inside the card content area, as fractions 0..1 (x, y, w, h). NaN = auto layout.
    public double BlockX = double.NaN, BlockY = double.NaN, BlockW = double.NaN, BlockH = double.NaN;

    public bool HasBlock => !double.IsNaN(BlockX) && !double.IsNaN(BlockY) && !double.IsNaN(BlockW) && !double.IsNaN(BlockH);
    public void SetBlock(double x, double y, double w, double h) { BlockX = x; BlockY = y; BlockW = w; BlockH = h; }
    public void ClearBlock() { BlockX = BlockY = BlockW = BlockH = double.NaN; }

    public static ChartSpec NewDefault() => new();

    public static ChartSpec NewAdded()
    {
        var c = NewDefault();
        c.Id = Model.NewId("c_");
        return c;
    }

    public bool IsWidget() => DisplayType == "gauge" || DisplayType == "bar" || DisplayType == "vbar";
}

public sealed class SensorSpec
{
    public string Id = "";
    public string Label = "Sensor";
    public string SensorId = "";
    public string Source = "hwinfo";
    public string FontSize = "md";
    public int Decimals = 1;
    public string Convert = "none";
    public string ChartId = "";
    public double? AlertThreshold;
    public bool Sparkline;
    public SensorColor SensorColor;
    // Free block rect inside the card content area, as fractions 0..1 (x, y, w, h). NaN = auto layout.
    public double BlockX = double.NaN, BlockY = double.NaN, BlockW = double.NaN, BlockH = double.NaN;

    public bool HasBlock => !double.IsNaN(BlockX) && !double.IsNaN(BlockY) && !double.IsNaN(BlockW) && !double.IsNaN(BlockH);
    public void SetBlock(double x, double y, double w, double h) { BlockX = x; BlockY = y; BlockW = w; BlockH = h; }
    public void ClearBlock() { BlockX = BlockY = BlockW = BlockH = double.NaN; }

    public static SensorSpec NewAdded()
    {
        var s = new SensorSpec();
        s.Id = Model.NewId("s_");
        return s;
    }
}

public sealed class CardSpec
{
    public string Id = "";
    public string Title = "New Card";
    // Free pixel rect on the dashboard canvas (layout Width x Height). NaN = legacy grid placement.
    public double X = double.NaN, Y = double.NaN, W = double.NaN, H = double.NaN;
    public int ColSpan = 6;
    public int RowSpan = 6;
    public int SensorColumns = 1;
    public string ChartLayout = "side";
    public string PageId = "";
    public int? RefreshMs;
    public List<ChartSpec> Charts = new();
    public List<SensorSpec> Sensors = new();

    public bool HasRect => !double.IsNaN(X) && !double.IsNaN(Y) && !double.IsNaN(W) && !double.IsNaN(H);
    public void SetRect(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }

    public static CardSpec NewAdded(string pageId) => new()
    {
        Id = Model.NewId("card_"),
        Title = "New Card",
        ColSpan = 6,
        RowSpan = 6,
        SensorColumns = 1,
        ChartLayout = "side",
        PageId = pageId ?? "",
        RefreshMs = null,
        Charts = new(),
        Sensors = new(),
    };
}

public sealed class Profile
{
    public string Id = "";
    public string Name = "";
    public string Match = "";
    public string PageId = "";
    public List<PageDef> Pages = new();
    public string DefaultPageId = "";
    public int PageRotateSec;
    public List<CardSpec> Cards = new();
    public SortedDictionary<string, string> Theme = new(StringComparer.Ordinal);
    public string ThemePreset = "";
    public string CardStyle = "";
    public string BgStyle = "";
    public int CardTransparency;
    public string FontFamily = "";
    public int SettingsFontSize = 100;

    public static Profile NewAdded(int n)
    {
        var p = new Profile();
        p.Id = Model.NewId("profile_");
        p.Name = "Game " + n.ToString(CultureInfo.InvariantCulture);
        p.SettingsFontSize = 100;
        return p;
    }

    public bool HasLook() => Theme.Count > 0 || !string.IsNullOrEmpty(ThemePreset) || !string.IsNullOrEmpty(CardStyle) ||
        !string.IsNullOrEmpty(BgStyle) || !string.IsNullOrEmpty(FontFamily) || CardTransparency > 0 || SettingsFontSize != 100;

    public string Color(string key, string fallback)
    {
        if (Theme.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        return fallback;
    }

    public PageDef FindPage(string id)
    {
        foreach (var p in Pages) if (p.Id == id) return p;
        return null;
    }
}

public sealed class LayoutModel
{
    public List<CardSpec> Cards = new();
    public List<PageDef> Pages = new();
    public string DefaultPageId = "";
    public int PageRotateSec;
    public List<Profile> Profiles = new();
    public SortedDictionary<string, string> Theme = new(StringComparer.Ordinal);
    public string ThemePreset = "";
    public string CardStyle = "";
    public string BgStyle = "";
    public int CardTransparency;
    public string FontFamily = "";
    public string Lang = "";
    public int SettingsFontSize = 100;
    public int Width = 1920;
    public int Height = 1200;
    public string BridgeIp = "";
    public int RefreshMs = 250;
    public int ChartMaxPoints = 30;
    public double ChartTension = 0.4;
    public string ClockTimeFormat = "24";
    public string ClockDateFormat = "dmy_dot";
    public string ClockStyle = "classic";
    public string WeatherStyle = "inline";
    public string BatteryStyle = "icon";
    public string UiLanguage = "auto";
    public bool TopBarShowBrand = true;
    public string TopBarBrandText = "Hardware Monitor";
    public bool TopBarBrandAccent = true;
    public int TopBarBrandSize = 18;
    public bool TopBarShowProfile = true;
    public string TopBarProfilePrefix = "Profile · ";
    public bool TopBarShowClock = true;
    public int TopBarClockScale = 100;
    public int TopBarWeatherScale = 100;
    public int TopBarBatteryScale = 100;
    public int TopBarGap = 16;
    public string TopBarOrder = "game,weather,battery,clock";
    public bool TopBarShowGame = true;
    public string TopBarGameStyle = "pill";
    public int TopBarHeight = 68;
    public int TopBarPadding = 24;
    public bool TopBarBackground = true;
    public int TopBarBackgroundAlpha = 70;
    public bool TopBarBorder = true;
    public bool BatteryEnabled;
    public bool WeatherEnabled = true;
    public bool ScreensaverEnabled = true;
    public int ScreensaverDelayMin = 10;
    public int ActiveBrightness = 100;
    public int ScreensaverBrightness = 25;
    public bool PixelShift = true;
    public bool AlertSound = true;
    public bool KioskMode;
    public bool TabletEditLocked;
    public bool StartOnBoot;
    public bool BrightnessScheduleEnabled;
    public int BrightnessScheduleStart = 22 * 60;
    public int BrightnessScheduleEnd = 7 * 60;
    public int BrightnessScheduleBrightness = 20;
    public string WolMac = "";
    public SortedDictionary<string, bool> MinmaxToggles = new(StringComparer.Ordinal);

    public LayoutModel()
    {
        // Same defaults as LayoutModel::default() in Rust.
        var baseCols = Model.PresetColors(Model.PRESETS[0]);
        for (int i = 0; i < Model.THEME_KEYS.Length; i++) Theme[Model.THEME_KEYS[i]] = baseCols[i];
        var mainPage = new PageDef { Id = "page_main", Name = "Main" };
        var c = new CardSpec
        {
            Id = "cpu",
            Title = "⚡ Processor (CPU)",
            ColSpan = 6,
            RowSpan = 6,
            SensorColumns = 1,
            ChartLayout = "side",
            PageId = "page_main",
            RefreshMs = null,
            Charts = new(),
            Sensors = new(),
        };
        var ch = ChartSpec.NewDefault();
        ch.Id = "c_cpu";
        ch.Title = "Temperature";
        c.Charts.Add(ch);
        Cards.Add(c);
        Pages.Add(mainPage);
        DefaultPageId = "page_main";
        PageRotateSec = 0;
        ThemePreset = "midnight";
        CardStyle = "solid";
        BgStyle = "solid";
        CardTransparency = 0;
        FontFamily = "sans-serif";
        Lang = "en";
        SettingsFontSize = 100;
        Width = 1920;
        Height = 1200;
        BridgeIp = "";
        RefreshMs = 250;
        ChartMaxPoints = 30;
        ChartTension = 0.4;
        ClockTimeFormat = "24";
        ClockDateFormat = "dmy_dot";
        ClockStyle = "classic";
        WeatherStyle = "inline";
        BatteryStyle = "icon";
        UiLanguage = "auto";
        TopBarShowBrand = true;
        TopBarBrandText = "Hardware Monitor";
        TopBarBrandAccent = true;
        TopBarBrandSize = 18;
        TopBarShowProfile = true;
        TopBarProfilePrefix = "Profile · ";
        TopBarShowClock = true;
        TopBarClockScale = 100;
        TopBarWeatherScale = 100;
        TopBarBatteryScale = 100;
        TopBarGap = 16;
        TopBarOrder = "game,weather,battery,clock";
        TopBarShowGame = true;
        TopBarGameStyle = "pill";
        TopBarHeight = 68;
        TopBarPadding = 24;
        TopBarBackground = true;
        TopBarBackgroundAlpha = 70;
        TopBarBorder = true;
        BatteryEnabled = false;
        WeatherEnabled = true;
        ScreensaverEnabled = true;
        ScreensaverDelayMin = 10;
        ActiveBrightness = 100;
        ScreensaverBrightness = 25;
        PixelShift = true;
        AlertSound = true;
        KioskMode = false;
        TabletEditLocked = false;
        StartOnBoot = false;
        BrightnessScheduleEnabled = false;
        BrightnessScheduleStart = 22 * 60;
        BrightnessScheduleEnd = 7 * 60;
        BrightnessScheduleBrightness = 20;
        WolMac = "";
    }

    // ── Target accessors (profile index null = main dashboard) ────────────────

    public int? ProfileIndex(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < Profiles.Count; i++) if (Profiles[i].Id == id) return i;
        return null;
    }

    public string ProfileName(int? pid)
    {
        if (pid == null) return "Main dashboard";
        if (pid.Value >= 0 && pid.Value < Profiles.Count) return "Profile: " + Profiles[pid.Value].Name;
        return "Main dashboard";
    }

    private Profile ProfileAt(int? pid)
    {
        if (pid == null) return null;
        if (pid.Value < 0 || pid.Value >= Profiles.Count) throw new ArgumentOutOfRangeException(nameof(pid));
        return Profiles[pid.Value];
    }

    public List<CardSpec> CardsOf(int? pid) => pid == null ? Cards : ProfileAt(pid).Cards;
    public List<PageDef> PagesOf(int? pid) => pid == null ? Pages : ProfileAt(pid).Pages;

    public string GetDefaultPageId(int? pid) => pid == null ? DefaultPageId : ProfileAt(pid).DefaultPageId;
    public void SetDefaultPageId(int? pid, string id)
    {
        if (pid == null) DefaultPageId = id ?? ""; else ProfileAt(pid).DefaultPageId = id ?? "";
    }

    public int GetPageRotateSec(int? pid) => pid == null ? PageRotateSec : ProfileAt(pid).PageRotateSec;
    public void SetPageRotateSec(int? pid, int v)
    {
        if (pid == null) PageRotateSec = v; else ProfileAt(pid).PageRotateSec = v;
    }

    public string ThemeColor(int? pid, string key, string fallback)
    {
        var map = pid == null ? Theme : ProfileAt(pid).Theme;
        if (map.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
        return fallback;
    }

    public SortedDictionary<string, string> ThemeMut(int? pid) => pid == null ? Theme : ProfileAt(pid).Theme;

    public string GetThemePreset(int? pid) => pid == null ? ThemePreset : ProfileAt(pid).ThemePreset;
    public void SetThemePreset(int? pid, string v)
    {
        if (pid == null) ThemePreset = v ?? ""; else ProfileAt(pid).ThemePreset = v ?? "";
    }

    public string GetCardStyle(int? pid) => pid == null ? CardStyle : ProfileAt(pid).CardStyle;
    public void SetCardStyle(int? pid, string v)
    {
        if (pid == null) CardStyle = v ?? ""; else ProfileAt(pid).CardStyle = v ?? "";
    }

    public string GetBgStyle(int? pid) => pid == null ? BgStyle : ProfileAt(pid).BgStyle;
    public void SetBgStyle(int? pid, string v)
    {
        if (pid == null) BgStyle = v ?? ""; else ProfileAt(pid).BgStyle = v ?? "";
    }

    public int GetCardTransparency(int? pid) => pid == null ? CardTransparency : ProfileAt(pid).CardTransparency;
    public void SetCardTransparency(int? pid, int v)
    {
        if (pid == null) CardTransparency = v; else ProfileAt(pid).CardTransparency = v;
    }

    public string GetFontFamily(int? pid) => pid == null ? FontFamily : ProfileAt(pid).FontFamily;
    public void SetFontFamily(int? pid, string v)
    {
        if (pid == null) FontFamily = v ?? ""; else ProfileAt(pid).FontFamily = v ?? "";
    }

    public int GetSettingsFontSize(int? pid) => pid == null ? SettingsFontSize : ProfileAt(pid).SettingsFontSize;
    public void SetSettingsFontSize(int? pid, int v)
    {
        if (pid == null) SettingsFontSize = v; else ProfileAt(pid).SettingsFontSize = v;
    }

    // Alias accessors (kept for callers that use the *For naming).
    public string DefaultPageIdFor(int? pid) => GetDefaultPageId(pid);
    public int PageRotateSecFor(int? pid) => GetPageRotateSec(pid);
    public string ThemePresetFor(int? pid) => GetThemePreset(pid);
    public string CardStyleFor(int? pid) => GetCardStyle(pid);
    public string BgStyleFor(int? pid) => GetBgStyle(pid);
    public int CardTransparencyFor(int? pid) => GetCardTransparency(pid);
    public string FontFamilyFor(int? pid) => GetFontFamily(pid);
    public int SettingsFontSizeFor(int? pid) => GetSettingsFontSize(pid);
    public string ThemeColorFor(int? pid, string key, string fallback) => ThemeColor(pid, key, fallback);

    public PageDef FindPage(int? pid, string id)
    {
        foreach (var p in PagesOf(pid)) if (p.Id == id) return p;
        return null;
    }

    public string FindPageName(int? pid, string id) => FindPage(pid, id)?.Name ?? "";

    public List<int> CardsForPage(int? pid, string pageId)
    {
        var cards = CardsOf(pid);
        var list = new List<int>();
        for (int i = 0; i < cards.Count; i++) if (cards[i].PageId == pageId) list.Add(i);
        return list;
    }

    public void ApplyPreset(int? pid, string key)
    {
        var p = Model.FindPreset(key);
        var cols = Model.PresetColors(p);
        SetThemePreset(pid, p.Key);
        var tm = ThemeMut(pid);
        for (int i = 0; i < Model.THEME_KEYS.Length; i++) tm[Model.THEME_KEYS[i]] = cols[i];
        bool glass = key != null && key.StartsWith("glass_", StringComparison.Ordinal);
        SetCardStyle(pid, glass ? "glass" : "solid");
        SetBgStyle(pid, glass ? "glow" : "solid");
    }

    public void CopyLookTo(Profile dst)
    {
        dst.Theme.Clear();
        var cols = Model.PresetColors(Model.PRESETS[0]);
        for (int i = 0; i < Model.THEME_KEYS.Length; i++) dst.Theme[Model.THEME_KEYS[i]] = ThemeColor(null, Model.THEME_KEYS[i], cols[i]);
        dst.ThemePreset = ThemePreset;
        dst.CardStyle = CardStyle;
        dst.BgStyle = BgStyle;
        dst.CardTransparency = CardTransparency;
        dst.FontFamily = FontFamily;
        dst.SettingsFontSize = SettingsFontSize;
    }

    public static string NormProcess(string name)
    {
        string s = (name ?? "").Trim().Trim('"');
        int idx = s.LastIndexOfAny(new[] { '\\', '/' });
        if (idx >= 0) s = s[(idx + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s.Trim().ToLowerInvariant();
    }

    public Profile MatchProfile(string game)
    {
        string raw = (game ?? "").Trim().ToLowerInvariant();
        string g = NormProcess(game);
        if (raw.Length == 0) return null;
        foreach (var p in Profiles)
        {
            if (string.IsNullOrWhiteSpace(p.Match)) continue;
            var tokens = p.Match.Split(new[] { ',', ';', '\n' });
            foreach (var token in tokens)
            {
                string tok = token.Trim();
                if (tok.Length < 2) continue;
                string tl = tok.ToLowerInvariant();
                bool looksExe = tl.EndsWith(".exe") || tl.Contains('\\') || tl.Contains('/') || !tl.Contains(' ');
                if (looksExe)
                {
                    if (g.Length > 0 && NormProcess(tok) == g) return p;
                }
                else if (raw.Contains(tl, StringComparison.Ordinal))
                {
                    return p;
                }
            }
        }
        return null;
    }

    // ── Clamp ────────────────────────────────────────────────────────────────

    public void Clamp()
    {
        RefreshMs = Math.Max(RefreshMs, 250);
        ChartMaxPoints = Model.ClampI(ChartMaxPoints, 5, 300);
        ChartTension = Model.ClampF(ChartTension, 0.0, 1.0);
        SettingsFontSize = Model.ClampI(SettingsFontSize, 50, 200);
        CardTransparency = Model.ClampI(CardTransparency, 0, 100);
        ScreensaverDelayMin = Model.ClampI(ScreensaverDelayMin, 1, 120);
        ActiveBrightness = Model.ClampI(ActiveBrightness, 1, 100);
        ScreensaverBrightness = Model.ClampI(ScreensaverBrightness, 1, 100);
        BridgeIp = (BridgeIp ?? "").Trim();
        if (BridgeIp.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) BridgeIp = BridgeIp.Substring(7);
        BridgeIp = BridgeIp.TrimEnd('/');
        if (!Model.ValidCardStyle(CardStyle)) CardStyle = "solid";
        if (!Model.ValidBgStyle(BgStyle)) BgStyle = "solid";
        if (Array.IndexOf(Model.CLOCK_STYLES, ClockStyle) < 0) ClockStyle = "classic";
        if (Array.IndexOf(Model.WEATHER_STYLES, WeatherStyle) < 0) WeatherStyle = "inline";
        if (Array.IndexOf(Model.BATTERY_STYLES, BatteryStyle) < 0) BatteryStyle = "icon";
        if (Array.IndexOf(Model.UI_LANGUAGES, UiLanguage) < 0) UiLanguage = "auto";
        if (Array.IndexOf(Model.GAME_STYLES, TopBarGameStyle) < 0) TopBarGameStyle = "pill";
        TopBarBrandSize = Model.ClampI(TopBarBrandSize, 10, 40);
        TopBarClockScale = Model.ClampI(TopBarClockScale, 70, 160);
        TopBarWeatherScale = Model.ClampI(TopBarWeatherScale, 70, 160);
        TopBarBatteryScale = Model.ClampI(TopBarBatteryScale, 70, 160);
        TopBarGap = Model.ClampI(TopBarGap, 4, 40);
        TopBarOrder = Model.NormalizeTopBarOrder(TopBarOrder);
        TopBarHeight = Model.ClampI(TopBarHeight, 48, 110);
        TopBarPadding = Model.ClampI(TopBarPadding, 8, 56);
        TopBarBackgroundAlpha = Model.ClampI(TopBarBackgroundAlpha, 0, 100);
        if (string.IsNullOrWhiteSpace(TopBarBrandText)) TopBarBrandText = "Hardware Monitor";
        if (TopBarProfilePrefix == null) TopBarProfilePrefix = "";
        var baseCols = Model.PresetColors(Model.PRESETS[0]);
        for (int i = 0; i < Model.THEME_KEYS.Length; i++)
        {
            var k = Model.THEME_KEYS[i];
            if (!Theme.TryGetValue(k, out var v) || string.IsNullOrEmpty(v)) Theme[k] = baseCols[i];
        }

        // Pages
        var cleanPages = new List<PageDef>();
        foreach (var pg in Pages)
        {
            if (string.IsNullOrWhiteSpace(pg.Id)) pg.Id = Model.NewId("page_");
            pg.Id = pg.Id.Trim();
            if (cleanPages.Exists(x => x.Id == pg.Id)) pg.Id = Model.NewId("page_");
            if (string.IsNullOrWhiteSpace(pg.Name)) pg.Name = "Page " + (cleanPages.Count + 1).ToString(CultureInfo.InvariantCulture);
            else pg.Name = pg.Name.Trim();
            cleanPages.Add(pg);
        }
        if (cleanPages.Count == 0) cleanPages.Add(new PageDef { Id = "page_main", Name = "Main" });
        Pages = cleanPages;
        if (FindPage(null, DefaultPageId) == null) DefaultPageId = Pages[0].Id;
        PageRotateSec = Model.ClampI(PageRotateSec, 0, 3600);
        if (PageRotateSec > 0 && PageRotateSec < 5) PageRotateSec = 5;
        BrightnessScheduleStart = Model.ClampI(BrightnessScheduleStart, 0, 1439);
        BrightnessScheduleEnd = Model.ClampI(BrightnessScheduleEnd, 0, 1439);
        BrightnessScheduleBrightness = Model.ClampI(BrightnessScheduleBrightness, 1, 100);
        WolMac = Model.NormalizeMac(WolMac);

        // Profiles
        var mainSnapshot = CloneForProfileClamp();
        var cleanProfiles = new List<Profile>();
        foreach (var pr in Profiles)
        {
            if (string.IsNullOrWhiteSpace(pr.Id)) pr.Id = Model.NewId("profile_");
            if (string.IsNullOrWhiteSpace(pr.Name)) pr.Name = "Game " + (cleanProfiles.Count + 1).ToString(CultureInfo.InvariantCulture);
            if (pr.Pages.Count == 0)
            {
                pr.Cards.Clear();
                PageDef src = string.IsNullOrEmpty(pr.PageId) ? null : mainSnapshot.FindPage(null, pr.PageId);
                var np = new PageDef
                {
                    Id = Model.NewId("page_"),
                    Name = src != null ? src.Name : "Main",
                };
                pr.Pages.Add(np);
                pr.DefaultPageId = np.Id;
                if (src != null)
                {
                    foreach (var c in mainSnapshot.Cards)
                    {
                        if (c.PageId == src.Id)
                        {
                            var copy = Model.CloneCard(c);
                            copy.PageId = np.Id;
                            pr.Cards.Add(copy);
                        }
                    }
                }
                pr.PageId = "";
            }
            pr.Match = (pr.Match ?? "").Trim();
            ClampProfile(pr, mainSnapshot);
            cleanProfiles.Add(pr);
        }
        Profiles = cleanProfiles;

        // Main cards
        foreach (var c in Cards)
        {
            if (string.IsNullOrEmpty(c.PageId) || FindPage(null, c.PageId) == null) c.PageId = DefaultPageId;
            Model.ClampCard(c, Width, Height);
        }
        foreach (var pr in Profiles)
        {
            foreach (var c in pr.Cards) Model.ClampCard(c, Width, Height);
        }
    }

    private LayoutModel CloneForProfileClamp()
    {
        var snap = Model.CloneLayout(this);
        snap.Profiles.Clear();
        return snap;
    }

    internal LayoutModel CloneShallow()
    {
        var c = new LayoutModel();
        c.Cards = new List<CardSpec>();
        foreach (var cd in Cards) c.Cards.Add(Model.CloneCard(cd));
        c.Pages = new List<PageDef>();
        foreach (var p in Pages) c.Pages.Add(new PageDef { Id = p.Id, Name = p.Name });
        c.DefaultPageId = DefaultPageId;
        c.PageRotateSec = PageRotateSec;
        c.Profiles = new List<Profile>();
        c.Theme = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in Theme) c.Theme[kv.Key] = kv.Value;
        c.ThemePreset = ThemePreset;
        c.CardStyle = CardStyle;
        c.BgStyle = BgStyle;
        c.CardTransparency = CardTransparency;
        c.FontFamily = FontFamily;
        c.Lang = Lang;
        c.SettingsFontSize = SettingsFontSize;
        c.Width = Width;
        c.Height = Height;
        c.BridgeIp = BridgeIp;
        c.RefreshMs = RefreshMs;
        c.ChartMaxPoints = ChartMaxPoints;
        c.ChartTension = ChartTension;
        c.ClockTimeFormat = ClockTimeFormat;
        c.ClockDateFormat = ClockDateFormat;
        c.ClockStyle = ClockStyle;
        c.WeatherStyle = WeatherStyle;
        c.BatteryStyle = BatteryStyle;
        c.UiLanguage = UiLanguage;
        c.TopBarShowBrand = TopBarShowBrand;
        c.TopBarBrandText = TopBarBrandText;
        c.TopBarBrandAccent = TopBarBrandAccent;
        c.TopBarBrandSize = TopBarBrandSize;
        c.TopBarShowProfile = TopBarShowProfile;
        c.TopBarProfilePrefix = TopBarProfilePrefix;
        c.TopBarShowClock = TopBarShowClock;
        c.TopBarClockScale = TopBarClockScale;
        c.TopBarWeatherScale = TopBarWeatherScale;
        c.TopBarBatteryScale = TopBarBatteryScale;
        c.TopBarGap = TopBarGap;
        c.TopBarOrder = TopBarOrder;
        c.TopBarShowGame = TopBarShowGame;
        c.TopBarGameStyle = TopBarGameStyle;
        c.TopBarHeight = TopBarHeight;
        c.TopBarPadding = TopBarPadding;
        c.TopBarBackground = TopBarBackground;
        c.TopBarBackgroundAlpha = TopBarBackgroundAlpha;
        c.TopBarBorder = TopBarBorder;
        c.BatteryEnabled = BatteryEnabled;
        c.WeatherEnabled = WeatherEnabled;
        c.ScreensaverEnabled = ScreensaverEnabled;
        c.ScreensaverDelayMin = ScreensaverDelayMin;
        c.ActiveBrightness = ActiveBrightness;
        c.ScreensaverBrightness = ScreensaverBrightness;
        c.PixelShift = PixelShift;
        c.AlertSound = AlertSound;
        c.KioskMode = KioskMode;
        c.TabletEditLocked = TabletEditLocked;
        c.StartOnBoot = StartOnBoot;
        c.BrightnessScheduleEnabled = BrightnessScheduleEnabled;
        c.BrightnessScheduleStart = BrightnessScheduleStart;
        c.BrightnessScheduleEnd = BrightnessScheduleEnd;
        c.BrightnessScheduleBrightness = BrightnessScheduleBrightness;
        c.WolMac = WolMac;
        c.MinmaxToggles = new SortedDictionary<string, bool>(MinmaxToggles, StringComparer.Ordinal);
        return c;
    }

    private static void ClampProfile(Profile pr, LayoutModel main)
    {
        if (string.IsNullOrWhiteSpace(pr.Id)) pr.Id = Model.NewId("profile_");
        if (string.IsNullOrWhiteSpace(pr.Name)) pr.Name = "Game";
        pr.Match = (pr.Match ?? "").Trim();
        if (!pr.HasLook()) main.CopyLookTo(pr);
        var baseCols = Model.PresetColors(Model.PRESETS[0]);
        for (int i = 0; i < Model.THEME_KEYS.Length; i++)
        {
            var k = Model.THEME_KEYS[i];
            if (!pr.Theme.TryGetValue(k, out var v) || string.IsNullOrEmpty(v)) pr.Theme[k] = main.ThemeColor(null, k, baseCols[i]);
        }
        if (!Model.ValidCardStyle(pr.CardStyle)) pr.CardStyle = Model.ValidCardStyle(main.CardStyle) ? main.CardStyle : "solid";
        if (!Model.ValidBgStyle(pr.BgStyle)) pr.BgStyle = Model.ValidBgStyle(main.BgStyle) ? main.BgStyle : "solid";
        if (string.IsNullOrWhiteSpace(pr.FontFamily)) pr.FontFamily = string.IsNullOrWhiteSpace(main.FontFamily) ? "sans-serif" : main.FontFamily;
        if (string.IsNullOrEmpty(pr.ThemePreset)) pr.ThemePreset = main.ThemePreset ?? "";
        pr.SettingsFontSize = Model.ClampI(pr.SettingsFontSize, 50, 200);
        pr.CardTransparency = Model.ClampI(pr.CardTransparency, 0, 100);
        pr.PageRotateSec = Model.ClampI(pr.PageRotateSec, 0, 3600);
        if (pr.PageRotateSec > 0 && pr.PageRotateSec < 5) pr.PageRotateSec = 5;
        var cleanPages = new List<PageDef>();
        foreach (var pg in pr.Pages)
        {
            if (string.IsNullOrWhiteSpace(pg.Id)) pg.Id = Model.NewId("page_");
            pg.Id = pg.Id.Trim();
            if (cleanPages.Exists(x => x.Id == pg.Id)) pg.Id = Model.NewId("page_");
            if (string.IsNullOrWhiteSpace(pg.Name)) pg.Name = "Page " + (cleanPages.Count + 1).ToString(CultureInfo.InvariantCulture);
            else pg.Name = pg.Name.Trim();
            cleanPages.Add(pg);
        }
        if (cleanPages.Count == 0) cleanPages.Add(new PageDef { Id = Model.NewId("page_"), Name = "Main" });
        pr.Pages = cleanPages;
        if (pr.FindPage(pr.DefaultPageId) == null) pr.DefaultPageId = pr.Pages[0].Id;
        var pageIds = new List<string>();
        foreach (var p in pr.Pages) pageIds.Add(p.Id);
        var defaultPageId = pr.DefaultPageId;
        foreach (var c in pr.Cards)
        {
            if (string.IsNullOrEmpty(c.PageId) || !pageIds.Contains(c.PageId)) c.PageId = defaultPageId;
            Model.ClampCard(c, main.Width, main.Height);
        }
    }

    // ── JSON ─────────────────────────────────────────────────────────────────

    public static LayoutModel FromJsonText(string text)
    {
        var t = (text ?? "").Trim().TrimStart('\uFEFF').Trim();
        if (t.Length == 0) throw new FormatException("Empty layout data");
        JsonNode root;
        try { root = JsonNode.Parse(t); }
        catch (JsonException ex) { throw new FormatException("Invalid JSON: " + ex.Message, ex); }
        if (root is JsonArray arr)
        {
            var l0 = new LayoutModel();
            l0.Cards.Clear();
            foreach (var n in arr) if (n is JsonObject co) l0.Cards.Add(Model.ParseCard(co));
            l0.Clamp();
            return l0;
        }
        if (root is not JsonObject o) throw new FormatException("Not a dashboard file");
        bool hasConfigArray = o.TryGetPropertyValue("config", out var cfgNode) && cfgNode is JsonArray;
        if (!hasConfigArray && !o.ContainsKey("theme")) throw new FormatException("Not a dashboard file (no config array)");
        var l = new LayoutModel();
        if (hasConfigArray)
        {
            l.Cards = new List<CardSpec>();
            foreach (var n in (JsonArray)cfgNode) if (n is JsonObject co) l.Cards.Add(Model.ParseCard(co));
        }
        else
        {
            l.Cards.Clear();
        }
        if (o.TryGetPropertyValue("theme", out var thNode) && thNode is JsonObject th)
        {
            foreach (var k in Model.THEME_KEYS)
            {
                var v = Model.JStr(th, k, "");
                if (!string.IsNullOrEmpty(v)) l.Theme[k] = v;
            }
        }
        l.FontFamily = Model.JStr(o, "fontFamily", l.FontFamily);
        l.ThemePreset = Model.JStr(o, "themePreset", l.ThemePreset);
        l.CardStyle = Model.JStr(o, "cardStyle", l.CardStyle);
        l.BgStyle = Model.JStr(o, "bgStyle", l.BgStyle);
        l.CardTransparency = Model.JInt(o, "cardTransparency", l.CardTransparency);
        l.SettingsFontSize = Model.JInt(o, "settingsFontSize", l.SettingsFontSize);
        l.Lang = Model.JStr(o, "lang", l.Lang);
        if (o.TryGetPropertyValue("resolution", out var resNode) && resNode is JsonObject res)
        {
            l.Width = Model.JInt(res, "width", l.Width);
            l.Height = Model.JInt(res, "height", l.Height);
        }
        l.BridgeIp = Model.JStr(o, "bridgeIp", l.BridgeIp);
        l.RefreshMs = Model.JInt(o, "refreshMs", l.RefreshMs);
        l.ChartMaxPoints = Model.JInt(o, "chartMaxPoints", l.ChartMaxPoints);
        l.ChartTension = Model.JDouble(o, "chartTension", l.ChartTension);
        l.ClockTimeFormat = Model.JStr(o, "clockTimeFormat", l.ClockTimeFormat);
        l.ClockDateFormat = Model.JStr(o, "clockDateFormat", l.ClockDateFormat);
        l.ClockStyle = Model.JStr(o, "clockStyle", l.ClockStyle);
        l.WeatherStyle = Model.JStr(o, "weatherStyle", l.WeatherStyle);
        l.BatteryStyle = Model.JStr(o, "batteryStyle", l.BatteryStyle);
        l.UiLanguage = Model.JStr(o, "uiLanguage", l.UiLanguage);
        l.TopBarShowBrand = Model.JBool(o, "topBarShowBrand", l.TopBarShowBrand);
        l.TopBarBrandText = Model.JStr(o, "topBarBrandText", l.TopBarBrandText);
        l.TopBarBrandAccent = Model.JBool(o, "topBarBrandAccent", l.TopBarBrandAccent);
        l.TopBarBrandSize = Model.JInt(o, "topBarBrandSize", l.TopBarBrandSize);
        l.TopBarShowProfile = Model.JBool(o, "topBarShowProfile", l.TopBarShowProfile);
        l.TopBarProfilePrefix = Model.JStr(o, "topBarProfilePrefix", l.TopBarProfilePrefix);
        l.TopBarShowClock = Model.JBool(o, "topBarShowClock", l.TopBarShowClock);
        l.TopBarClockScale = Model.JInt(o, "topBarClockScale", l.TopBarClockScale);
        l.TopBarWeatherScale = Model.JInt(o, "topBarWeatherScale", l.TopBarWeatherScale);
        l.TopBarBatteryScale = Model.JInt(o, "topBarBatteryScale", l.TopBarBatteryScale);
        l.TopBarGap = Model.JInt(o, "topBarGap", l.TopBarGap);
        l.TopBarOrder = Model.JStr(o, "topBarOrder", l.TopBarOrder);
        l.TopBarShowGame = Model.JBool(o, "topBarShowGame", l.TopBarShowGame);
        l.TopBarGameStyle = Model.JStr(o, "topBarGameStyle", l.TopBarGameStyle);
        l.TopBarHeight = Model.JInt(o, "topBarHeight", l.TopBarHeight);
        l.TopBarPadding = Model.JInt(o, "topBarPadding", l.TopBarPadding);
        l.TopBarBackground = Model.JBool(o, "topBarBackground", l.TopBarBackground);
        l.TopBarBackgroundAlpha = Model.JInt(o, "topBarBackgroundAlpha", l.TopBarBackgroundAlpha);
        l.TopBarBorder = Model.JBool(o, "topBarBorder", l.TopBarBorder);
        l.BatteryEnabled = Model.JBool(o, "batteryEnabled", l.BatteryEnabled);
        l.WeatherEnabled = Model.JBool(o, "weatherEnabled", l.WeatherEnabled);
        l.ScreensaverEnabled = Model.JBool(o, "screensaverEnabled", l.ScreensaverEnabled);
        l.ScreensaverDelayMin = Model.JInt(o, "screensaverDelayMin", l.ScreensaverDelayMin);
        l.ActiveBrightness = Model.JInt(o, "activeBrightness", l.ActiveBrightness);
        l.ScreensaverBrightness = Model.JInt(o, "screensaverBrightness", l.ScreensaverBrightness);
        l.PixelShift = Model.JBool(o, "pixelShift", l.PixelShift);
        l.AlertSound = Model.JBool(o, "alertSound", l.AlertSound);
        l.KioskMode = Model.JBool(o, "kioskMode", l.KioskMode);
        l.TabletEditLocked = Model.JBool(o, "tabletEditLocked", l.TabletEditLocked);
        l.StartOnBoot = Model.JBool(o, "startOnBoot", l.StartOnBoot);
        l.BrightnessScheduleEnabled = Model.JBool(o, "brightnessScheduleEnabled", l.BrightnessScheduleEnabled);
        l.BrightnessScheduleStart = Model.JInt(o, "brightnessScheduleStart", l.BrightnessScheduleStart);
        l.BrightnessScheduleEnd = Model.JInt(o, "brightnessScheduleEnd", l.BrightnessScheduleEnd);
        l.BrightnessScheduleBrightness = Model.JInt(o, "brightnessScheduleBrightness", l.BrightnessScheduleBrightness);
        l.WolMac = Model.JStr(o, "wolMac", l.WolMac);
        if (o.TryGetPropertyValue("pages", out var pagesNode) && pagesNode is JsonArray pa && pa.Count > 0)
        {
            var pages = new List<PageDef>();
            foreach (var n in pa) if (n is JsonObject po) pages.Add(Model.ParsePage(po));
            l.Pages = pages;
        }
        l.DefaultPageId = Model.JStr(o, "defaultPageId", l.DefaultPageId);
        l.PageRotateSec = Model.JInt(o, "pageRotateSec", l.PageRotateSec);
        if (o.TryGetPropertyValue("profiles", out var profNode) && profNode is JsonArray pra)
        {
            var profiles = new List<Profile>();
            foreach (var n in pra) if (n is JsonObject po) profiles.Add(Model.ParseProfile(po));
            l.Profiles = profiles;
        }
        if (o.TryGetPropertyValue("minmaxToggles", out var mtNode) && mtNode is JsonObject mt)
        {
            foreach (var kv in mt)
            {
                if (kv.Value is JsonValue jv && Model.TryBoolValue(jv, out var b)) l.MinmaxToggles[kv.Key] = b;
            }
        }
        l.Clamp();
        return l;
    }

    public JsonObject ToValue()
    {
        var o = new JsonObject();
        o["_version"] = 2;
        o["_exported"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        o["config"] = Model.CardsToJson(Cards);
        o["theme"] = ThemeToJson(Theme);
        o["fontFamily"] = FontFamily ?? "";
        o["themePreset"] = ThemePreset ?? "";
        o["cardStyle"] = CardStyle ?? "";
        o["bgStyle"] = BgStyle ?? "";
        o["cardTransparency"] = CardTransparency;
        o["settingsFontSize"] = SettingsFontSize;
        o["lang"] = Lang ?? "";
        var res = new JsonObject();
        res["width"] = Width;
        res["height"] = Height;
        o["resolution"] = res;
        o["bridgeIp"] = BridgeIp ?? "";
        o["refreshMs"] = RefreshMs;
        o["chartMaxPoints"] = ChartMaxPoints;
        o["chartTension"] = Model.JsonNumber(ChartTension);
        o["clockTimeFormat"] = ClockTimeFormat ?? "";
        o["clockDateFormat"] = ClockDateFormat ?? "";
        o["clockStyle"] = ClockStyle ?? "";
        o["weatherStyle"] = WeatherStyle ?? "";
        o["batteryStyle"] = BatteryStyle ?? "";
        o["uiLanguage"] = UiLanguage ?? "auto";
        o["topBarShowBrand"] = TopBarShowBrand;
        o["topBarBrandText"] = TopBarBrandText ?? "";
        o["topBarBrandAccent"] = TopBarBrandAccent;
        o["topBarBrandSize"] = TopBarBrandSize;
        o["topBarShowProfile"] = TopBarShowProfile;
        o["topBarProfilePrefix"] = TopBarProfilePrefix ?? "";
        o["topBarShowClock"] = TopBarShowClock;
        o["topBarClockScale"] = TopBarClockScale;
        o["topBarWeatherScale"] = TopBarWeatherScale;
        o["topBarBatteryScale"] = TopBarBatteryScale;
        o["topBarGap"] = TopBarGap;
        o["topBarOrder"] = TopBarOrder ?? "";
        o["topBarShowGame"] = TopBarShowGame;
        o["topBarGameStyle"] = TopBarGameStyle ?? "pill";
        o["topBarHeight"] = TopBarHeight;
        o["topBarPadding"] = TopBarPadding;
        o["topBarBackground"] = TopBarBackground;
        o["topBarBackgroundAlpha"] = TopBarBackgroundAlpha;
        o["topBarBorder"] = TopBarBorder;
        o["batteryEnabled"] = BatteryEnabled;
        o["weatherEnabled"] = WeatherEnabled;
        o["screensaverEnabled"] = ScreensaverEnabled;
        o["screensaverDelayMin"] = ScreensaverDelayMin;
        o["activeBrightness"] = ActiveBrightness;
        o["screensaverBrightness"] = ScreensaverBrightness;
        o["pixelShift"] = PixelShift;
        o["alertSound"] = AlertSound;
        o["kioskMode"] = KioskMode;
        o["tabletEditLocked"] = TabletEditLocked;
        o["startOnBoot"] = StartOnBoot;
        o["brightnessScheduleEnabled"] = BrightnessScheduleEnabled;
        o["brightnessScheduleStart"] = BrightnessScheduleStart;
        o["brightnessScheduleEnd"] = BrightnessScheduleEnd;
        o["brightnessScheduleBrightness"] = BrightnessScheduleBrightness;
        o["wolMac"] = WolMac ?? "";
        var pages = new JsonArray();
        foreach (var p in Pages) pages.Add(Model.PageToJson(p));
        o["pages"] = pages;
        o["defaultPageId"] = DefaultPageId ?? "";
        o["pageRotateSec"] = PageRotateSec;
        var profiles = new JsonArray();
        foreach (var p in Profiles) profiles.Add(Model.ProfileToJson(p));
        o["profiles"] = profiles;
        var mt = new JsonObject();
        foreach (var kv in MinmaxToggles) mt[kv.Key] = kv.Value;
        o["minmaxToggles"] = mt;
        return o;
    }

    private static JsonObject ThemeToJson(SortedDictionary<string, string> theme)
    {
        var th = new JsonObject();
        foreach (var kv in theme) th[kv.Key] = kv.Value ?? "";
        return th;
    }

    public string ToJsonString(bool pretty)
    {
        var v = ToValue();
        try { return v.ToJsonString(Model.JsonOptions(pretty)); }
        catch { return "{}"; }
    }

    public string Fingerprint()
    {
        var v = ToValue();
        v.Remove("_exported");
        var sb = new StringBuilder();
        Model.CanonicalJson(v, sb);
        return sb.ToString();
    }

    public JsonObject ToRemoteValue() => ToValue();

    public List<string> TopBarOrderList() => Model.NormalizeTopBarOrder(TopBarOrder).Split(',').ToList();

    public static LayoutModel FromRemoteValue(JsonNode v)
    {
        return FromJsonText(v != null ? v.ToJsonString() : "null");
    }
}

public static class Model
{
    public static readonly string[] THEME_KEYS = { "--bg", "--card", "--card-sub", "--accent", "--text", "--muted", "--border" };
    public static readonly string[] THEME_LABELS = { "Background", "Card background", "Chart / card sub", "Accent", "Main text", "Muted text", "Border" };
    public static readonly string[] CONVERTS = { "none", "mhz_to_ghz", "ghz_to_mhz", "c_to_f", "f_to_c", "auto_speed", "bytes_to_mb", "bytes_to_gb", "mb_to_gb", "rpm", "percent", "volts", "watts" };
    public static readonly string[] CONVERT_LABELS = { "None", "MHz → GHz", "GHz → MHz", "°C → °F", "°F → °C", "Auto speed", "Bytes → MB", "Bytes → GB", "MB → GB", "RPM", "Force %", "Volts", "Watts" };
    public static readonly string[] FONT_SIZES = { "sm", "md", "lg", "xl" };
    public static readonly string[] FONT_LABELS = { "Small", "Normal", "Large", "XL" };
    public static readonly string[] LAYOUTS = { "side", "stacked" };
    public static readonly string[] LAYOUT_LABELS = { "Side-by-side", "Stacked" };
    public static readonly double[] SMOOTHNESS = { 0.0, 0.2, 0.4, 0.6, 0.8 };
    public static readonly string[] SMOOTHNESS_LABELS = { "None (sharp)", "Low", "Medium", "High", "Very high" };
    public static readonly string[] TIME_FORMATS = { "24", "24s", "12", "12s" };
    public static readonly string[] TIME_FORMAT_LABELS = { "24h — 14:05", "24h + seconds — 14:05:32", "12h — 02:05 PM", "12h + seconds — 02:05:32 PM" };
    public static readonly string[] DATE_FORMATS = { "dmy_dot", "dmy_slash", "mdy_slash", "ymd_dash", "none" };
    public static readonly string[] DATE_FORMAT_LABELS = { "DD.MM.YYYY", "DD/MM/YYYY", "MM/DD/YYYY", "YYYY-MM-DD", "Hidden" };
    public static readonly string[] CLOCK_STYLES = { "classic", "card", "minimal", "bold", "neon", "pill", "badge", "stacked" };
    public static readonly string[] CLOCK_STYLE_LABELS = { "Classic", "Card", "Minimal", "Bold accent", "Neon", "Pill", "Badge", "Stacked" };
    public static readonly string[] WEATHER_STYLES = { "inline", "compact", "card", "stacked", "text", "pill", "banner", "minimal" };
    public static readonly string[] WEATHER_STYLE_LABELS = { "Inline", "Compact", "Card", "Stacked", "Text only", "Pill", "Banner", "Minimal" };
    public static readonly string[] BATTERY_STYLES = { "icon", "pill", "bar", "text", "segments", "ring", "dot", "stacked" };
    public static readonly string[] BATTERY_STYLE_LABELS = { "Icon", "Pill", "Bar", "Text only", "Segments", "Ring", "Dot", "Stacked" };
    public static readonly string[] TOP_BAR_ITEMS = { "clock", "weather", "battery", "game" };
    public static readonly string[] TOP_BAR_ITEM_LABELS = { "Clock", "Weather", "Battery", "Game" };
    public static readonly string[] GAME_STYLES = { "pill", "outline", "text" };

    public static string NormalizeTopBarOrder(string raw)
    {
        var seen = new List<string>();
        if (!string.IsNullOrWhiteSpace(raw))
        {
            foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string t = part.ToLowerInvariant();
                if (Array.IndexOf(TOP_BAR_ITEMS, t) >= 0 && !seen.Contains(t)) seen.Add(t);
            }
        }
        foreach (string t in TOP_BAR_ITEMS) if (!seen.Contains(t)) seen.Add(t);
        return string.Join(",", seen);
    }

    public static string TopBarItemLabel(string token)
    {
        int i = Array.IndexOf(TOP_BAR_ITEMS, token);
        return i >= 0 ? TOP_BAR_ITEM_LABELS[i] : token;
    }
    public static readonly string[] GAME_STYLE_LABELS = { "Pill", "Outline", "Text only" };
    public static readonly string[] UI_LANGUAGES = { "auto", "en", "fi" };
    public static readonly string[] UI_LANGUAGE_LABELS = { "Auto (device)", "English", "Suomi" };
    public static readonly string[] DISPLAY_TYPES = { "chart", "gauge", "bar", "stats", "clock", "distribution", "ranking", "multiline", "stacked", "vbar" };
    public static readonly string[] DISPLAY_TYPE_LABELS = { "Chart", "Gauge", "Bar", "Quick stats", "Clock", "Distribution", "Ranking", "Multi-line", "Stacked area", "Vertical bar" };
    public static readonly int[] HISTORY_MINUTES = { 0, 1, 5, 15, 60, 180, 360, 1440 };
    public static readonly string[] HISTORY_LABELS = { "Default (chart points)", "Last 1 min", "Last 5 min", "Last 15 min", "Last 1 hour", "Last 3 hours", "Last 6 hours", "Last 24 hours" };
    public static readonly string[] VALID_CARD_STYLES = { "solid", "glass", "outline", "liquid", "material", "hud" };
    public static readonly string[] VALID_BG_STYLES = { "solid", "gradient", "glow", "aurora", "tonal", "image" };

    public static readonly Preset[] PRESETS =
    {
        new() { Key = "midnight", Name = "🌑 Midnight Obsidian", Bg = "#000000", Card = "#121212", CardSub = "#1a1a1a", Accent = "#38bdf8", Text = "#f8fafc", Muted = "#a3a3a3", Border = "#262626" },
        new() { Key = "cyberpunk", Name = "⚡ Cyberpunk Neon", Bg = "#090514", Card = "#130b26", CardSub = "#1e113a", Accent = "#f43f5e", Text = "#ffffff", Muted = "#cbd5e1", Border = "#4c1d95" },
        new() { Key = "nordic", Name = "❄️ Nordic Frost", Bg = "#0f172a", Card = "#1e293b", CardSub = "#334155", Accent = "#38bdf8", Text = "#e2e8f0", Muted = "#94a3b8", Border = "#475569" },
        new() { Key = "light", Name = "☀️ Clean Light", Bg = "#f1f5f9", Card = "#ffffff", CardSub = "#f8fafc", Accent = "#0284c7", Text = "#0f172a", Muted = "#475569", Border = "#cbd5e1" },
        new() { Key = "console", Name = "💻 Retro Console", Bg = "#0c0c0c", Card = "#161616", CardSub = "#202020", Accent = "#fbbf24", Text = "#fef3c7", Muted = "#9ca3af", Border = "#374151" },
        new() { Key = "matrix", Name = "🟢 Matrix Grid", Bg = "#020b05", Card = "#05190b", CardSub = "#0a2e12", Accent = "#22c55e", Text = "#dcfce7", Muted = "#86efac", Border = "#166534" },
        new() { Key = "sunset", Name = "🌅 Sunset Orange", Bg = "#140804", Card = "#241008", CardSub = "#381a0e", Accent = "#f97316", Text = "#ffedd5", Muted = "#fdba74", Border = "#7c2d12" },
        new() { Key = "emerald", Name = "💎 Emerald Luxe", Bg = "#02100d", Card = "#06231c", CardSub = "#0b3b30", Accent = "#10b981", Text = "#ecfdf5", Muted = "#6ee7b7", Border = "#065f46" },
        new() { Key = "amethyst", Name = "🔮 Amethyst Dream", Bg = "#0f0518", Card = "#1e0c2e", CardSub = "#2e1347", Accent = "#a855f7", Text = "#f3e8ff", Muted = "#d8b4fe", Border = "#6b21a8" },
        new() { Key = "crimson", Name = "🩸 Crimson Red", Bg = "#120204", Card = "#24060b", CardSub = "#3d0a12", Accent = "#e11d48", Text = "#ffe4e6", Muted = "#fda4af", Border = "#881337" },
        new() { Key = "solarized", Name = "🔆 Solarized Dark", Bg = "#002b36", Card = "#073642", CardSub = "#094553", Accent = "#2aa198", Text = "#eee8d5", Muted = "#93a1a1", Border = "#586e75" },
        new() { Key = "dracula", Name = "🧛 Dracula Pro", Bg = "#282a36", Card = "#383a59", CardSub = "#44475a", Accent = "#ff79c6", Text = "#f8f8f2", Muted = "#6272a4", Border = "#6272a4" },
        new() { Key = "monokai", Name = "📜 Monokai Pro", Bg = "#272822", Card = "#3e3d32", CardSub = "#49483e", Accent = "#a6e22e", Text = "#f8f8f2", Muted = "#75715e", Border = "#75715e" },
        new() { Key = "oceanic", Name = "🌊 Oceanic Deep", Bg = "#011627", Card = "#011f35", CardSub = "#0b2942", Accent = "#7fdbca", Text = "#d6deeb", Muted = "#63777d", Border = "#1d3b53" },
        new() { Key = "tokyo", Name = "🌸 Tokyo Night", Bg = "#1a1b26", Card = "#24283b", CardSub = "#2f3549", Accent = "#7aa2f7", Text = "#c0caf5", Muted = "#565f89", Border = "#414868" },
        new() { Key = "lavender", Name = "💜 Lavender Haze", Bg = "#13111c", Card = "#1d1b29", CardSub = "#2a273d", Accent = "#c084fc", Text = "#faf5ff", Muted = "#a78bfa", Border = "#4c1d95" },
        new() { Key = "coffee", Name = "☕ Warm Coffee", Bg = "#120e0b", Card = "#211914", CardSub = "#30251e", Accent = "#d97706", Text = "#fef3c7", Muted = "#d6d3d1", Border = "#44403c" },
        new() { Key = "arctic", Name = "🧊 Arctic Glacier", Bg = "#080e1a", Card = "#111827", CardSub = "#1f2937", Accent = "#67e8f9", Text = "#f0fdfa", Muted = "#9ca3af", Border = "#374151" },
        new() { Key = "gold", Name = "🪙 Royal Gold", Bg = "#141208", Card = "#24200e", CardSub = "#3b3416", Accent = "#eab308", Text = "#fefce8", Muted = "#fde047", Border = "#713f12" },
        new() { Key = "slate", Name = "🪨 Industrial Slate", Bg = "#0f172a", Card = "#1e293b", CardSub = "#334155", Accent = "#64748b", Text = "#f8fafc", Muted = "#94a3b8", Border = "#475569" },
        new() { Key = "neon_pulse", Name = "💖 Neon Pulse", Bg = "#050014", Card = "#0d0221", CardSub = "#190539", Accent = "#ff007f", Text = "#ffffff", Muted = "#a594fd", Border = "#ff007f" },
        new() { Key = "vaporwave", Name = "🌴 Vaporwave Aesthetic", Bg = "#18012c", Card = "#280448", CardSub = "#3a0868", Accent = "#00f0ff", Text = "#ffbbfb", Muted = "#9969c7", Border = "#ff71ce" },
        new() { Key = "synthwave", Name = "🌆 Synthwave Glow", Bg = "#1a0933", Card = "#261245", CardSub = "#361b5f", Accent = "#ff7e00", Text = "#ffe853", Muted = "#b362ff", Border = "#ff0055" },
        new() { Key = "forest", Name = "🌲 Deep Forest", Bg = "#06140a", Card = "#0c2414", CardSub = "#153820", Accent = "#4ade80", Text = "#f0fdf4", Muted = "#86efac", Border = "#166534" },
        new() { Key = "deep_purple", Name = "☂️ Deep Purple", Bg = "#0b001a", Card = "#150033", CardSub = "#220052", Accent = "#d8b4fe", Text = "#ffffff", Muted = "#a855f7", Border = "#4c1d95" },
        new() { Key = "high_contrast", Name = "👁️ High Contrast", Bg = "#000000", Card = "#000000", CardSub = "#1a1a1a", Accent = "#ffff00", Text = "#ffffff", Muted = "#cccccc", Border = "#ffffff" },
        new() { Key = "pastel", Name = "🎨 Pastel Soft", Bg = "#181925", Card = "#212338", CardSub = "#2d304d", Accent = "#f4a261", Text = "#e76f51", Muted = "#2a9d8f", Border = "#e9c46a" },
        new() { Key = "carbon", Name = "🏁 Carbon Fiber", Bg = "#111111", Card = "#181818", CardSub = "#222222", Accent = "#e63946", Text = "#f1faee", Muted = "#a8dede", Border = "#457b9d" },
        new() { Key = "rust", Name = "🦀 Rust Orange", Bg = "#170c08", Card = "#27150d", CardSub = "#3a2014", Accent = "#e76f51", Text = "#f4a261", Muted = "#e9c46a", Border = "#a44200" },
        new() { Key = "retro_crt", Name = "📺 Retro CRT Green", Bg = "#050d05", Card = "#0a1a0a", CardSub = "#0f290f", Accent = "#33ff33", Text = "#33ff33", Muted = "#199919", Border = "#268026" },
        new() { Key = "rog", Name = "🔴 ASUS ROG", Bg = "#0a0a0a", Card = "#111111", CardSub = "#1a1a1a", Accent = "#ff0033", Text = "#ffffff", Muted = "#888888", Border = "#ff0033" },
        new() { Key = "razer", Name = "🟢 Razer Chroma", Bg = "#060606", Card = "#0e0e0e", CardSub = "#161616", Accent = "#00ff00", Text = "#ffffff", Muted = "#777777", Border = "#00cc00" },
        new() { Key = "ibm", Name = "🔵 IBM Carbon", Bg = "#161616", Card = "#262626", CardSub = "#393939", Accent = "#78a9ff", Text = "#f4f4f4", Muted = "#8d8d8d", Border = "#525252" },
        new() { Key = "amber_crt", Name = "🟡 Amber CRT", Bg = "#0d0800", Card = "#1a1000", CardSub = "#261800", Accent = "#ffb300", Text = "#ffcc44", Muted = "#a07000", Border = "#664400" },
        new() { Key = "gruvbox", Name = "🪵 Gruvbox Dark", Bg = "#1d2021", Card = "#282828", CardSub = "#32302f", Accent = "#fabd2f", Text = "#ebdbb2", Muted = "#928374", Border = "#504945" },
        new() { Key = "one_dark", Name = "🌑 One Dark Pro", Bg = "#21252b", Card = "#282c34", CardSub = "#2c313c", Accent = "#61afef", Text = "#abb2bf", Muted = "#5c6370", Border = "#3e4451" },
        new() { Key = "catppuccin", Name = "🐱 Catppuccin Mocha", Bg = "#1e1e2e", Card = "#313244", CardSub = "#45475a", Accent = "#cba6f7", Text = "#cdd6f4", Muted = "#6c7086", Border = "#585b70" },
        new() { Key = "cobalt", Name = "🔷 Cobalt Blue", Bg = "#001933", Card = "#002a4d", CardSub = "#003d73", Accent = "#0af", Text = "#e0f0ff", Muted = "#6699cc", Border = "#005599" },
        new() { Key = "blood_moon", Name = "🩸 Blood Moon", Bg = "#0d0005", Card = "#1a000a", CardSub = "#290011", Accent = "#ff2244", Text = "#ffd6dd", Muted = "#993344", Border = "#660022" },
        new() { Key = "sage", Name = "🌿 Sage Green", Bg = "#0d1510", Card = "#182518", CardSub = "#253824", Accent = "#7ec99a", Text = "#d4edda", Muted = "#6aab7e", Border = "#2d5a3d" },
        new() { Key = "glass_aurora", Name = "🪟 Glass Aurora", Bg = "#071018", Card = "#0e1c2a", CardSub = "#12283a", Accent = "#7dd3fc", Text = "#eaf6ff", Muted = "#9fb6c9", Border = "#2a4a63" },
        new() { Key = "glass_frost", Name = "🧊 Glass Frost", Bg = "#e8eef7", Card = "#ffffff", CardSub = "#f4f8fd", Accent = "#0ea5e9", Text = "#0b1220", Muted = "#5b6b7f", Border = "#c9d6e6" },
        new() { Key = "glass_smoke", Name = "🌫️ Glass Smoke", Bg = "#101114", Card = "#1a1c22", CardSub = "#22252d", Accent = "#e5e7eb", Text = "#f5f5f5", Muted = "#a1a1aa", Border = "#3f3f46" },
        new() { Key = "glass_ocean", Name = "🌊 Glass Ocean", Bg = "#04121f", Card = "#0a2233", CardSub = "#0f2f45", Accent = "#22d3ee", Text = "#e0f7ff", Muted = "#7fa8bd", Border = "#1e4a63" },
        new() { Key = "glass_rose", Name = "🌸 Glass Rose", Bg = "#1a0b12", Card = "#2a1220", CardSub = "#3a1a2c", Accent = "#fb7185", Text = "#ffe4ec", Muted = "#c99aa8", Border = "#5c2436" },
        new() { Key = "coral", Name = "🪸 Coral Reef", Bg = "#1a0d0b", Card = "#2a1512", CardSub = "#3a1d18", Accent = "#ff7f50", Text = "#fff1e6", Muted = "#d4a190", Border = "#7c2d12" },
        new() { Key = "indigo", Name = "🌌 Indigo Night", Bg = "#0a0a1f", Card = "#12122e", CardSub = "#1a1a40", Accent = "#818cf8", Text = "#e0e7ff", Muted = "#a5b4fc", Border = "#312e81" },
        new() { Key = "sand", Name = "🏜️ Desert Sand", Bg = "#1a140c", Card = "#2a2114", CardSub = "#3a2e1c", Accent = "#fbbf24", Text = "#fef3c7", Muted = "#d6c7a1", Border = "#78350f" },
        new() { Key = "teal_night", Name = "🌊 Deep Teal", Bg = "#04191c", Card = "#0a2a2f", CardSub = "#0f3b42", Accent = "#2dd4bf", Text = "#ecfeff", Muted = "#7fb7ba", Border = "#1b535a" },
        new() { Key = "rosewood", Name = "🌹 Rosewood", Bg = "#1a0d12", Card = "#2a151c", CardSub = "#3b1d27", Accent = "#fb7185", Text = "#fff1f2", Muted = "#c9a0a9", Border = "#5b2a38" },
        new() { Key = "mint_fresh", Name = "🍃 Fresh Mint", Bg = "#f0fdf8", Card = "#ffffff", CardSub = "#e6f9f0", Accent = "#0d9488", Text = "#102a24", Muted = "#4b6b62", Border = "#bfe8d8" },
        new() { Key = "sky_light", Name = "☁️ Clear Sky", Bg = "#f0f8ff", Card = "#ffffff", CardSub = "#e6f2fb", Accent = "#2563eb", Text = "#0f1f33", Muted = "#52667f", Border = "#c5dcf2" },
        new() { Key = "peach", Name = "🍑 Soft Peach", Bg = "#fff5ee", Card = "#ffffff", CardSub = "#ffeadf", Accent = "#ea580c", Text = "#2b160c", Muted = "#7a5744", Border = "#f6cdb8" },
        new() { Key = "lilac_light", Name = "💐 Lilac Light", Bg = "#f8f4ff", Card = "#ffffff", CardSub = "#efe7ff", Accent = "#7c3aed", Text = "#1e1233", Muted = "#65547f", Border = "#d9c7f5" },
        new() { Key = "emerald_night", Name = "🌲 Pine Night", Bg = "#07170f", Card = "#0d2619", CardSub = "#133423", Accent = "#34d399", Text = "#ecfdf5", Muted = "#8ab7a0", Border = "#1f4d36" },
        new() { Key = "amber_night", Name = "🔥 Ember", Bg = "#150d06", Card = "#24160b", CardSub = "#332012", Accent = "#f59e0b", Text = "#fff7e6", Muted = "#b89a78", Border = "#543619" },
        new() { Key = "steel_blue", Name = "🔩 Steel Blue", Bg = "#0d141b", Card = "#16212c", CardSub = "#1f2d3b", Accent = "#60a5fa", Text = "#eaf2fb", Muted = "#8ea3b8", Border = "#2d4257" },
        new() { Key = "burgundy", Name = "🍷 Burgundy", Bg = "#16060a", Card = "#260b12", CardSub = "#361019", Accent = "#e11d48", Text = "#ffe9ed", Muted = "#b88f98", Border = "#5a1c2b" },
        new() { Key = "olive", Name = "🫒 Olive Grove", Bg = "#14160c", Card = "#212414", CardSub = "#2e331d", Accent = "#a3e635", Text = "#f7fee7", Muted = "#a3ad82", Border = "#464d2a" },
        new() { Key = "cocoa", Name = "🍫 Cocoa", Bg = "#130e0a", Card = "#211812", CardSub = "#30231b", Accent = "#d97706", Text = "#fef3c7", Muted = "#b39c86", Border = "#493527" },
        new() { Key = "ice_blue", Name = "🧊 Ice Blue", Bg = "#f2faff", Card = "#ffffff", CardSub = "#e3f4ff", Accent = "#0891b2", Text = "#0c2430", Muted = "#4f6b7a", Border = "#bfe0ed" },
        new() { Key = "sandstone", Name = "🏖️ Sandstone", Bg = "#faf6ef", Card = "#ffffff", CardSub = "#f3ebdd", Accent = "#b45309", Text = "#251a0d", Muted = "#6e5d47", Border = "#e3d4bc" },
        new() { Key = "magenta_night", Name = "💜 Neon Grape", Bg = "#150720", Card = "#230c35", CardSub = "#32124a", Accent = "#d946ef", Text = "#fdf4ff", Muted = "#b18ac4", Border = "#4e226b" },
        new() { Key = "glass_aqua", Name = "🫧 Aqua Glass", Bg = "#041a20", Card = "#0a2a33", CardSub = "#103b47", Accent = "#22d3ee", Text = "#e0fbff", Muted = "#8bb9c2", Border = "#1d5563" },
        new() { Key = "glass_plum", Name = "🪻 Plum Glass", Bg = "#110a1e", Card = "#1c1230", CardSub = "#281a42", Accent = "#c084fc", Text = "#f5edff", Muted = "#ab93c2", Border = "#46305e" },
        new() { Key = "paper", Name = "📄 Warm Paper", Bg = "#fbfaf7", Card = "#ffffff", CardSub = "#f4f1ea", Accent = "#0369a1", Text = "#1c1917", Muted = "#6b6259", Border = "#ddd6ca" },
        new() { Key = "hud_glass", Name = "◈ HUD Glass", Bg = "#05070b", Card = "#0c131b", CardSub = "#111b26", Accent = "#22d3ee", Text = "#f8fafc", Muted = "#8b9bb0", Border = "#1c2a3a" },
    };

    public static Preset FindPreset(string key)
    {
        foreach (var p in PRESETS) if (p.Key == key) return p;
        return PRESETS[0];
    }

    public static string[] PresetColors(Preset p) => p.Colors();

    private static long _idCounter;

    public static string NewId(string prefix)
    {
        ulong ms = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        ulong n = unchecked((ulong)Interlocked.Increment(ref _idCounter));
        ulong x = unchecked(ms * 6364136223846793005UL + n * 1442695040888963407UL) ^ unchecked((ulong)Environment.ProcessId * 0x9E3779B97F4A7C15UL);
        x ^= x >> 33;
        x = unchecked(x * 0xff51afd7ed558ccdUL);
        x ^= x >> 33;
        ulong r = 0x100000UL + (x & 0xEFFFFFUL);
        return prefix + ms.ToString(CultureInfo.InvariantCulture) + "_" + r.ToString("x", CultureInfo.InvariantCulture);
    }

    public static long UnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static int ClampI(int v, int min, int max) => v < min ? min : (v > max ? max : v);

    public static void ClampBlock(ChartSpec c)
    {
        if (c == null) return;
        if (!c.HasBlock) { c.ClearBlock(); return; }
        ClampBlockValues(ref c.BlockX, ref c.BlockY, ref c.BlockW, ref c.BlockH);
    }

    public static void ClampBlock(SensorSpec s)
    {
        if (s == null) return;
        if (!s.HasBlock) { s.ClearBlock(); return; }
        ClampBlockValues(ref s.BlockX, ref s.BlockY, ref s.BlockW, ref s.BlockH);
    }

    public static void ClampBlockValues(ref double x, ref double y, ref double w, ref double h)
    {
        if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(w) || double.IsNaN(h)) { x = y = w = h = double.NaN; return; }
        const double Min = 0.06;
        w = Math.Round(Math.Clamp(w, Min, 1.0), 4, MidpointRounding.AwayFromZero);
        h = Math.Round(Math.Clamp(h, Min, 1.0), 4, MidpointRounding.AwayFromZero);
        x = Math.Round(Math.Clamp(x, 0.0, 1.0 - w), 4, MidpointRounding.AwayFromZero);
        y = Math.Round(Math.Clamp(y, 0.0, 1.0 - h), 4, MidpointRounding.AwayFromZero);
        x = Math.Clamp(x, 0.0, 1.0 - w);
        y = Math.Clamp(y, 0.0, 1.0 - h);
    }

    public static void ClampCard(CardSpec c, double layoutW, double layoutH)
    {
        if (c == null) return;
        c.ColSpan = Math.Max(1, c.ColSpan);
        c.RowSpan = Math.Max(1, c.RowSpan);
        c.SensorColumns = ClampI(c.SensorColumns, 1, 4);
        foreach (var ch in c.Charts) { ch.HistoryMinutes = NormalizeHistoryMinutes(ch.HistoryMinutes); ClampBlock(ch); }
        foreach (var s in c.Sensors) ClampBlock(s);
        if (!c.HasRect) { c.X = c.Y = c.W = c.H = double.NaN; return; }
        double maxW = Math.Max(640, layoutW), maxH = Math.Max(400, layoutH);
        c.W = Math.Round(Math.Clamp(c.W, 160, maxW), 1, MidpointRounding.AwayFromZero);
        c.H = Math.Round(Math.Clamp(c.H, 100, maxH), 1, MidpointRounding.AwayFromZero);
        c.X = Math.Round(Math.Clamp(c.X, 0, maxW - c.W), 1, MidpointRounding.AwayFromZero);
        c.Y = Math.Round(Math.Clamp(c.Y, 0, maxH - c.H), 1, MidpointRounding.AwayFromZero);
        c.X = Math.Clamp(c.X, 0, maxW - c.W);
        c.Y = Math.Clamp(c.Y, 0, maxH - c.H);
    }

    public static double ClampF(double v, double min, double max) => v < min ? min : (v > max ? max : v);

    public static string FormatClock(int minutes)
    {
        int m = ClampI(minutes, 0, 1439);
        return (m / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (m % 60).ToString("00", CultureInfo.InvariantCulture);
    }

    public static int ParseClock(string raw)
    {
        var parts = (raw ?? "").Trim().Split(':');
        if (parts.Length != 2) return -1;
        if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int h)) return -1;
        if (!int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m)) return -1;
        if (h < 0 || h > 23 || m < 0 || m > 59) return -1;
        return h * 60 + m;
    }

    public static string NormalizeMac(string raw)
    {
        var hex = new StringBuilder();
        foreach (char c in raw ?? "")
        {
            if (Uri.IsHexDigit(c)) hex.Append(char.ToUpperInvariant(c));
        }
        if (hex.Length != 12) return "";
        var sb = new StringBuilder(17);
        for (int i = 0; i < 6; i++)
        {
            if (i > 0) sb.Append(':');
            sb.Append(hex[i * 2]);
            sb.Append(hex[i * 2 + 1]);
        }
        return sb.ToString();
    }

    public static int NormalizeHistoryMinutes(int m)
    {
        if (m <= 0) return 0;
        int best = 0;
        int bestDiff = int.MaxValue;
        foreach (int v in HISTORY_MINUTES)
        {
            if (v == 0) continue;
            int d = Math.Abs(v - m);
            if (d < bestDiff) { bestDiff = d; best = v; }
        }
        return best;
    }

    public static int IndexOfStr(string[] arr, string v)
    {
        for (int i = 0; i < arr.Length; i++) if (arr[i] == v) return i;
        return 0;
    }

    public static int IndexOfI32(int[] arr, int v)
    {
        for (int i = 0; i < arr.Length; i++) if (arr[i] == v) return i;
        return 0;
    }

    public static bool ValidCardStyle(string s) => Array.IndexOf(VALID_CARD_STYLES, s) >= 0;
    public static bool ValidBgStyle(string s) => Array.IndexOf(VALID_BG_STYLES, s) >= 0;

    public static LayoutModel Defaults()
    {
        var l = new LayoutModel();
        l.Clamp();
        return l;
    }

    // ── JSON helpers ─────────────────────────────────────────────────────────

    private static readonly JsonSerializerOptions PrettyOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions CompactOptions = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonSerializerOptions JsonOptions(bool pretty) => pretty ? PrettyOptions : CompactOptions;

    public static JsonNode JsonNumber(double v)
    {
        if (!double.IsFinite(v)) return JsonValue.Create(0);
        return JsonValue.Create(v);
    }

    public static bool TryDouble(JsonNode v, out double d)
    {
        d = 0;
        if (v is not JsonValue jv) return false;
        if (jv.TryGetValue<JsonElement>(out var el))
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.Number:
                    return el.TryGetDouble(out d);
                case JsonValueKind.String:
                    return double.TryParse((el.GetString() ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
                case JsonValueKind.True: d = 1; return true;
                case JsonValueKind.False: d = 0; return true;
                default: return false;
            }
        }
        if (jv.TryGetValue<double>(out d)) return true;
        if (jv.TryGetValue<float>(out var f)) { d = f; return true; }
        if (jv.TryGetValue<long>(out var l)) { d = l; return true; }
        if (jv.TryGetValue<int>(out var i)) { d = i; return true; }
        if (jv.TryGetValue<decimal>(out var m)) { d = (double)m; return true; }
        if (jv.TryGetValue<string>(out var s)) return double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        if (jv.TryGetValue<bool>(out var b)) { d = b ? 1 : 0; return true; }
        return false;
    }

    public static bool TryBoolValue(JsonValue jv, out bool b)
    {
        b = false;
        if (jv.TryGetValue<JsonElement>(out var el))
        {
            if (el.ValueKind == JsonValueKind.True) { b = true; return true; }
            if (el.ValueKind == JsonValueKind.False) { b = false; return true; }
            if (el.ValueKind == JsonValueKind.String)
            {
                var s = (el.GetString() ?? "").Trim();
                if (s.Equals("true", StringComparison.OrdinalIgnoreCase)) { b = true; return true; }
                if (s.Equals("false", StringComparison.OrdinalIgnoreCase)) { b = false; return true; }
                return false;
            }
            if (el.ValueKind == JsonValueKind.Number)
            {
                if (el.TryGetDouble(out var d)) { b = d != 0.0; return true; }
                return false;
            }
            return false;
        }
        if (jv.TryGetValue<bool>(out b)) return true;
        if (jv.TryGetValue<string>(out var str))
        {
            var t = str.Trim();
            if (t.Equals("true", StringComparison.OrdinalIgnoreCase)) { b = true; return true; }
            if (t.Equals("false", StringComparison.OrdinalIgnoreCase)) { b = false; return true; }
            return false;
        }
        if (TryDouble(jv, out var num)) { b = num != 0.0; return true; }
        return false;
    }

    public static string JStr(JsonObject o, string key, string def)
    {
        if (o == null || !o.TryGetPropertyValue(key, out var n) || n == null) return def;
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<JsonElement>(out var el))
            {
                switch (el.ValueKind)
                {
                    case JsonValueKind.String: return el.GetString() ?? "";
                    case JsonValueKind.Number: return el.GetRawText();
                    case JsonValueKind.True: return "true";
                    case JsonValueKind.False: return "false";
                    default: return def;
                }
            }
            if (jv.TryGetValue<string>(out var s)) return s;
            if (jv.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            return n.ToJsonString();
        }
        return def;
    }

    public static int JInt(JsonObject o, string key, int def)
    {
        if (o == null || !o.TryGetPropertyValue(key, out var n) || n == null) return def;
        if (TryDouble(n, out var d) && double.IsFinite(d))
        {
            double r = Math.Round(d, MidpointRounding.AwayFromZero);
            if (r > int.MaxValue) return int.MaxValue;
            if (r < int.MinValue) return int.MinValue;
            return (int)r;
        }
        return def;
    }

    public static double JDouble(JsonObject o, string key, double def)
    {
        if (o == null || !o.TryGetPropertyValue(key, out var n) || n == null) return def;
        return TryDouble(n, out var d) ? d : def;
    }

    public static double? JDoubleOpt(JsonObject o, string key)
    {
        if (o == null || !o.TryGetPropertyValue(key, out var n) || n == null) return null;
        return TryDouble(n, out var d) ? d : (double?)null;
    }

    public static bool JBool(JsonObject o, string key, bool def)
    {
        if (o == null || !o.TryGetPropertyValue(key, out var n) || n is not JsonValue jv) return def;
        return TryBoolValue(jv, out var b) ? b : def;
    }

    public static List<Threshold> ParseThresholds(JsonNode v)
    {
        var list = new List<Threshold>();
        if (v is JsonArray a)
        {
            foreach (var n in a)
            {
                if (n is JsonObject o)
                    list.Add(new Threshold { Value = JDouble(o, "value", 0.0), Color = JStr(o, "color", "#f59e0b") });
            }
        }
        return list;
    }

    private static JsonArray ThresholdsJson(List<Threshold> list)
    {
        var arr = new JsonArray();
        foreach (var t in list)
        {
            var m = new JsonObject();
            m["value"] = JsonNumber(t.Value);
            m["color"] = t.Color ?? "#f59e0b";
            arr.Add(m);
        }
        return arr;
    }

    public static ChartSpec ParseChart(JsonObject o)
    {
        var c = ChartSpec.NewDefault();
        c.Id = JStr(o, "id", "c_" + UnixMs().ToString(CultureInfo.InvariantCulture));
        c.Title = JStr(o, "title", "Chart");
        c.SensorId = JStr(o, "sensorId", "");
        c.Source = JStr(o, "source", "hwinfo") == "lhm" ? "lhm" : "hwinfo";
        c.Color = JStr(o, "color", "#38bdf8");
        c.FontSize = JStr(o, "fontSize", "md");
        c.Decimals = ClampI(JInt(o, "decimals", 1), 0, 4);
        c.Convert = JStr(o, "convert", "none");
        c.Fill = JBool(o, "fill", true);
        c.LineWidth = ClampI(JInt(o, "lineWidth", 2), 1, 8);
        var dt = JStr(o, "displayType", "chart");
        c.DisplayType = Array.IndexOf(DISPLAY_TYPES, dt) >= 0 ? dt : "chart";
        c.TopProcesses = JStr(o, "topProcesses", "");
        c.TopProcessFontSize = ClampI(JInt(o, "topProcessFontSize", 100), 50, 200);
        c.RangeMin = JDoubleOpt(o, "rangeMin");
        c.RangeMax = JDoubleOpt(o, "rangeMax");
        c.SensorId2 = JStr(o, "sensorId2", "");
        c.Color2 = JStr(o, "color2", "#f472b6");
        c.ZoneWarn = JDoubleOpt(o, "zoneWarn");
        c.ZoneCrit = JDoubleOpt(o, "zoneCrit");
        c.HistoryMinutes = NormalizeHistoryMinutes(JInt(o, "historyMinutes", 0));
        c.BlockX = JDouble(o, "x", double.NaN);
        c.BlockY = JDouble(o, "y", double.NaN);
        c.BlockW = JDouble(o, "w", double.NaN);
        c.BlockH = JDouble(o, "h", double.NaN);
        if (o.TryGetPropertyValue("dynamicColor", out var dcNode) && dcNode is JsonObject dc)
        {
            c.DynamicColor = new DynamicColor
            {
                Enabled = JBool(dc, "enabled", false),
                BaseColor = JStr(dc, "baseColor", c.Color),
                Thresholds = ParseThresholds(dc.TryGetPropertyValue("thresholds", out var thn) ? thn : null),
                ColorSensorId = JStr(dc, "colorSensorId", ""),
                ColorSensorSource = JStr(dc, "colorSensorSource", "hwinfo") == "lhm" ? "lhm" : "hwinfo",
                ColorSensorConvert = JStr(dc, "colorSensorConvert", "none"),
            };
        }
        return c;
    }

    public static SensorSpec ParseSensor(JsonObject o)
    {
        string rawId = JStr(o, "id", "s_" + UnixMs().ToString(CultureInfo.InvariantCulture));
        string sid = JStr(o, "sensorId", "");
        string id;
        if (sid.Length == 0 && (rawId.StartsWith("remotehw_", StringComparison.Ordinal) || rawId.StartsWith("lhm_", StringComparison.Ordinal)))
        {
            sid = rawId;
            id = NewId("s_");
        }
        else
        {
            id = rawId;
        }
        double? alert = JDoubleOpt(o, "alertThreshold");
        if (alert == null) alert = JDoubleOpt(o, "alertAbove");
        SensorColor sc = null;
        if (o.TryGetPropertyValue("sensorColor", out var scNode) && scNode is JsonObject sco)
        {
            sc = new SensorColor
            {
                Enabled = JBool(sco, "enabled", false),
                BaseColor = JStr(sco, "baseColor", "#ffffff"),
                Thresholds = ParseThresholds(sco.TryGetPropertyValue("thresholds", out var thn) ? thn : null),
            };
        }
        return new SensorSpec
        {
            Id = id,
            Label = JStr(o, "label", "Sensor"),
            SensorId = sid,
            Source = JStr(o, "source", "hwinfo") == "lhm" ? "lhm" : "hwinfo",
            FontSize = JStr(o, "fontSize", "md"),
            Decimals = ClampI(JInt(o, "decimals", 1), 0, 4),
            Convert = JStr(o, "convert", "none"),
            ChartId = JStr(o, "chartId", ""),
            AlertThreshold = alert,
            Sparkline = JBool(o, "sparkline", false),
            SensorColor = sc,
            BlockX = JDouble(o, "x", double.NaN),
            BlockY = JDouble(o, "y", double.NaN),
            BlockW = JDouble(o, "w", double.NaN),
            BlockH = JDouble(o, "h", double.NaN),
        };
    }

    public static CardSpec ParseCard(JsonObject o)
    {
        var c = new CardSpec
        {
            Id = JStr(o, "id", "card_" + UnixMs().ToString(CultureInfo.InvariantCulture)),
            Title = JStr(o, "title", "Card"),
            ColSpan = Math.Max(1, JInt(o, "colSpan", 6)),
            RowSpan = Math.Max(1, JInt(o, "rowSpan", 6)),
            SensorColumns = ClampI(JInt(o, "sensorColumns", 1), 1, 4),
            ChartLayout = JStr(o, "chartLayout", "side") == "stacked" ? "stacked" : "side",
            PageId = JStr(o, "pageId", ""),
            RefreshMs = null,
            Charts = new(),
            Sensors = new(),
        };
        c.X = JDouble(o, "x", double.NaN);
        c.Y = JDouble(o, "y", double.NaN);
        c.W = JDouble(o, "w", double.NaN);
        c.H = JDouble(o, "h", double.NaN);
        var r = JDoubleOpt(o, "refreshMs");
        if (r.HasValue && r.Value >= 250.0) c.RefreshMs = (int)r.Value;
        if (o.TryGetPropertyValue("charts", out var ca) && ca is JsonArray charts)
        {
            foreach (var n in charts) if (n is JsonObject co) c.Charts.Add(ParseChart(co));
        }
        if (o.TryGetPropertyValue("sensors", out var sa) && sa is JsonArray sensors)
        {
            foreach (var n in sensors) if (n is JsonObject so) c.Sensors.Add(ParseSensor(so));
        }
        return c;
    }

    public static PageDef ParsePage(JsonObject o) => new()
    {
        Id = JStr(o, "id", "page_main"),
        Name = JStr(o, "name", "Main"),
    };

    public static Profile ParseProfile(JsonObject o)
    {
        var p = Profile.NewAdded(1);
        p.Id = JStr(o, "id", NewId("profile_"));
        p.Name = JStr(o, "name", "Game");
        p.Match = JStr(o, "match", "");
        p.PageId = JStr(o, "pageId", "");
        if (o.TryGetPropertyValue("pages", out var pa) && pa is JsonArray pages)
        {
            foreach (var n in pages) if (n is JsonObject po) p.Pages.Add(ParsePage(po));
        }
        p.DefaultPageId = JStr(o, "defaultPageId", "");
        p.PageRotateSec = JInt(o, "pageRotateSec", 0);
        if (o.TryGetPropertyValue("cards", out var ca) && ca is JsonArray cards)
        {
            foreach (var n in cards) if (n is JsonObject co) p.Cards.Add(ParseCard(co));
        }
        if (o.TryGetPropertyValue("theme", out var thNode) && thNode is JsonObject th)
        {
            foreach (var k in THEME_KEYS)
            {
                var v = JStr(th, k, "");
                if (!string.IsNullOrEmpty(v)) p.Theme[k] = v;
            }
        }
        p.ThemePreset = JStr(o, "themePreset", "");
        p.CardStyle = JStr(o, "cardStyle", "");
        p.BgStyle = JStr(o, "bgStyle", "");
        p.CardTransparency = JInt(o, "cardTransparency", 0);
        p.FontFamily = JStr(o, "fontFamily", "");
        p.SettingsFontSize = JInt(o, "settingsFontSize", 100);
        return p;
    }

    // ── JSON serialization ───────────────────────────────────────────────────

    public static JsonArray CardsToJson(List<CardSpec> cards)
    {
        var arr = new JsonArray();
        foreach (var c in cards) arr.Add(CardToJson(c));
        return arr;
    }

    public static JsonObject PageToJson(PageDef p)
    {
        var m = new JsonObject();
        m["id"] = p.Id ?? "";
        m["name"] = p.Name ?? "";
        return m;
    }

    public static JsonObject CardToJson(CardSpec c)
    {
        var o = new JsonObject();
        o["id"] = c.Id ?? "";
        o["title"] = string.IsNullOrEmpty(c.Title) ? "Card" : c.Title;
        if (c.HasRect)
        {
            o["x"] = Math.Round(c.X, 1);
            o["y"] = Math.Round(c.Y, 1);
            o["w"] = Math.Round(c.W, 1);
            o["h"] = Math.Round(c.H, 1);
        }
        o["colSpan"] = c.ColSpan;
        o["rowSpan"] = c.RowSpan;
        o["sensorColumns"] = c.SensorColumns;
        o["chartLayout"] = string.IsNullOrEmpty(c.ChartLayout) ? "side" : c.ChartLayout;
        if (!string.IsNullOrEmpty(c.PageId)) o["pageId"] = c.PageId;
        if (c.RefreshMs.HasValue) o["refreshMs"] = c.RefreshMs.Value;
        var charts = new JsonArray();
        foreach (var ch in c.Charts) charts.Add(ChartToJson(ch));
        o["charts"] = charts;
        var sensors = new JsonArray();
        foreach (var s in c.Sensors) sensors.Add(SensorToJson(s));
        o["sensors"] = sensors;
        return o;
    }

    public static JsonObject ChartToJson(ChartSpec c)
    {
        var o = new JsonObject();
        o["id"] = c.Id ?? "";
        o["title"] = string.IsNullOrEmpty(c.Title) ? "Chart" : c.Title;
        o["sensorId"] = c.SensorId ?? "";
        o["source"] = c.Source ?? "";
        o["color"] = c.Color ?? "";
        o["fontSize"] = c.FontSize ?? "";
        o["decimals"] = c.Decimals;
        o["convert"] = c.Convert ?? "";
        o["fill"] = c.Fill;
        o["lineWidth"] = c.LineWidth;
        if (!string.IsNullOrEmpty(c.DisplayType) && c.DisplayType != "chart") o["displayType"] = c.DisplayType;
        if (!string.IsNullOrEmpty(c.TopProcesses)) o["topProcesses"] = c.TopProcesses;
        if (c.TopProcessFontSize != 100) o["topProcessFontSize"] = c.TopProcessFontSize;
        if (c.RangeMin.HasValue) o["rangeMin"] = JsonNumber(c.RangeMin.Value);
        if (c.RangeMax.HasValue) o["rangeMax"] = JsonNumber(c.RangeMax.Value);
        if (!string.IsNullOrEmpty(c.SensorId2))
        {
            o["sensorId2"] = c.SensorId2;
            o["color2"] = string.IsNullOrEmpty(c.Color2) ? "#f472b6" : c.Color2;
        }
        if (c.ZoneWarn.HasValue) o["zoneWarn"] = JsonNumber(c.ZoneWarn.Value);
        if (c.ZoneCrit.HasValue) o["zoneCrit"] = JsonNumber(c.ZoneCrit.Value);
        if (c.HistoryMinutes > 0) o["historyMinutes"] = c.HistoryMinutes;
        if (c.HasBlock)
        {
            o["x"] = Math.Round(c.BlockX, 4);
            o["y"] = Math.Round(c.BlockY, 4);
            o["w"] = Math.Round(c.BlockW, 4);
            o["h"] = Math.Round(c.BlockH, 4);
        }
        if (c.DynamicColor != null)
        {
            var d = c.DynamicColor;
            var dm = new JsonObject();
            dm["enabled"] = d.Enabled;
            dm["baseColor"] = string.IsNullOrEmpty(d.BaseColor) ? (c.Color ?? "") : d.BaseColor;
            dm["thresholds"] = ThresholdsJson(d.Thresholds ?? new List<Threshold>());
            dm["colorSensorId"] = d.ColorSensorId ?? "";
            dm["colorSensorSource"] = d.ColorSensorSource ?? "";
            dm["colorSensorConvert"] = d.ColorSensorConvert ?? "";
            o["dynamicColor"] = dm;
        }
        return o;
    }

    public static JsonObject SensorToJson(SensorSpec s)
    {
        var o = new JsonObject();
        o["id"] = s.Id ?? "";
        o["label"] = string.IsNullOrEmpty(s.Label) ? "Sensor" : s.Label;
        o["sensorId"] = s.SensorId ?? "";
        o["source"] = s.Source ?? "";
        o["fontSize"] = s.FontSize ?? "";
        o["decimals"] = s.Decimals;
        o["convert"] = s.Convert ?? "";
        o["chartId"] = s.ChartId ?? "";
        if (s.AlertThreshold.HasValue) o["alertThreshold"] = JsonNumber(s.AlertThreshold.Value);
        if (s.Sparkline) o["sparkline"] = true;
        if (s.HasBlock)
        {
            o["x"] = Math.Round(s.BlockX, 4);
            o["y"] = Math.Round(s.BlockY, 4);
            o["w"] = Math.Round(s.BlockW, 4);
            o["h"] = Math.Round(s.BlockH, 4);
        }
        if (s.SensorColor != null)
        {
            var sc = s.SensorColor;
            var sm = new JsonObject();
            sm["enabled"] = sc.Enabled;
            sm["baseColor"] = sc.BaseColor ?? "";
            sm["thresholds"] = ThresholdsJson(sc.Thresholds ?? new List<Threshold>());
            o["sensorColor"] = sm;
        }
        return o;
    }

    public static JsonObject ProfileToJson(Profile p)
    {
        var o = new JsonObject();
        o["id"] = p.Id ?? "";
        o["name"] = p.Name ?? "";
        o["match"] = p.Match ?? "";
        if (!string.IsNullOrEmpty(p.PageId)) o["pageId"] = p.PageId;
        var pages = new JsonArray();
        foreach (var pg in p.Pages) pages.Add(PageToJson(pg));
        o["pages"] = pages;
        o["defaultPageId"] = p.DefaultPageId ?? "";
        o["pageRotateSec"] = p.PageRotateSec;
        o["cards"] = CardsToJson(p.Cards);
        var th = new JsonObject();
        foreach (var kv in p.Theme) th[kv.Key] = kv.Value ?? "";
        o["theme"] = th;
        o["themePreset"] = p.ThemePreset ?? "";
        o["cardStyle"] = p.CardStyle ?? "";
        o["bgStyle"] = p.BgStyle ?? "";
        o["cardTransparency"] = p.CardTransparency;
        o["fontFamily"] = p.FontFamily ?? "";
        o["settingsFontSize"] = p.SettingsFontSize;
        return o;
    }

    public static CardSpec CloneCard(CardSpec c)
    {
        var node = CardToJson(c);
        return ParseCard((JsonObject)JsonNode.Parse(node.ToJsonString()));
    }

    public static LayoutModel CloneLayout(LayoutModel l)
    {
        var c = l.CloneShallow();
        foreach (var p in l.Profiles)
        {
            var np = new Profile
            {
                Id = p.Id,
                Name = p.Name,
                Match = p.Match,
                PageId = p.PageId,
                DefaultPageId = p.DefaultPageId,
                PageRotateSec = p.PageRotateSec,
                ThemePreset = p.ThemePreset,
                CardStyle = p.CardStyle,
                BgStyle = p.BgStyle,
                CardTransparency = p.CardTransparency,
                FontFamily = p.FontFamily,
                SettingsFontSize = p.SettingsFontSize,
            };
            foreach (var pg in p.Pages) np.Pages.Add(new PageDef { Id = pg.Id, Name = pg.Name });
            foreach (var cd in p.Cards) np.Cards.Add(CloneCard(cd));
            foreach (var kv in p.Theme) np.Theme[kv.Key] = kv.Value;
            c.Profiles.Add(np);
        }
        return c;
    }

    // ── Canonical JSON / fingerprints ────────────────────────────────────────

    public static void CanonicalJson(JsonNode n, StringBuilder sb)
    {
        if (n == null)
        {
            sb.Append("null");
            return;
        }
        if (n is JsonArray arr)
        {
            sb.Append('[');
            for (int i = 0; i < arr.Count; i++)
            {
                if (i > 0) sb.Append(',');
                CanonicalJson(arr[i], sb);
            }
            sb.Append(']');
            return;
        }
        if (n is JsonObject obj)
        {
            sb.Append('{');
            var keys = new List<string>();
            foreach (var kv in obj) keys.Add(kv.Key);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(',');
                AppendJsonString(sb, keys[i]);
                sb.Append(':');
                CanonicalJson(obj[keys[i]], sb);
            }
            sb.Append('}');
            return;
        }
        if (n is JsonValue jv)
        {
            bool isBool = false, boolVal = false;
            string strVal = null;
            bool isString = false;
            if (jv.TryGetValue<JsonElement>(out var el))
            {
                switch (el.ValueKind)
                {
                    case JsonValueKind.True: isBool = true; boolVal = true; break;
                    case JsonValueKind.False: isBool = true; boolVal = false; break;
                    case JsonValueKind.String: isString = true; strVal = el.GetString() ?? ""; break;
                    case JsonValueKind.Number: break;
                    case JsonValueKind.Null: sb.Append("null"); return;
                }
            }
            else if (jv.TryGetValue<bool>(out var b)) { isBool = true; boolVal = b; }
            else if (jv.TryGetValue<string>(out var s)) { isString = true; strVal = s; }
            if (isBool) { sb.Append(boolVal ? "true" : "false"); return; }
            if (isString) { AppendJsonString(sb, strVal); return; }
            if (TryDouble(jv, out var d))
            {
                double r = Math.Round(d * 1000.0, MidpointRounding.AwayFromZero) / 1000.0;
                if (r == Math.Truncate(r) && Math.Abs(r) < 9.0e15)
                {
                    sb.Append(((long)r).ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append(r.ToString("0.###", CultureInfo.InvariantCulture));
                }
                return;
            }
            sb.Append("null");
            return;
        }
        sb.Append("null");
    }

    public static string CanonicalJsonString(JsonNode n)
    {
        var sb = new StringBuilder();
        CanonicalJson(n, sb);
        return sb.ToString();
    }

    private static void AppendJsonString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s ?? "")
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    public static string NormalizeAddress(string raw)
    {
        var s = (raw ?? "").Trim();
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
        if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(8);
        return s.TrimEnd('/');
    }

    // ── Sensor math ──────────────────────────────────────────────────────────

    private static string FmtNum(double v, int decimals)
    {
        if (!double.IsFinite(v)) return "--";
        int d = ClampI(decimals, 0, 6);
        return v.ToString("F" + d.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    private static double? RateToBps(double num, string ul)
    {
        if (string.IsNullOrEmpty(ul)) return null;
        if (ul.Contains("tib/s") || ul.Contains("tb/s")) return num * 1024.0 * 1024.0 * 1024.0 * 1024.0;
        if (ul.Contains("gib/s") || ul.Contains("gb/s")) return num * 1024.0 * 1024.0 * 1024.0;
        if (ul.Contains("mib/s") || ul.Contains("mb/s")) return num * 1024.0 * 1024.0;
        if (ul.Contains("kib/s") || ul.Contains("kb/s")) return num * 1024.0;
        if (ul.Contains("/s")) return num;
        return null;
    }

    private static string FormatRate(double bps, int decimals)
    {
        double a = Math.Abs(bps);
        if (a >= 1024.0 * 1024.0 * 1024.0 * 1024.0) return FmtNum(bps / (1024.0 * 1024.0 * 1024.0 * 1024.0), decimals) + " TB/s";
        if (a >= 1024.0 * 1024.0 * 1024.0) return FmtNum(bps / (1024.0 * 1024.0 * 1024.0), decimals) + " GB/s";
        if (a >= 1024.0 * 1024.0) return FmtNum(bps / (1024.0 * 1024.0), decimals) + " MB/s";
        if (a >= 1024.0) return FmtNum(bps / 1024.0, decimals) + " KB/s";
        return FmtNum(bps, decimals) + " B/s";
    }

    public static string FormatValue(double num, string unit, string convert, int decimals)
    {
        string u = unit ?? "";
        string ul = u.ToLowerInvariant();
        string c = string.IsNullOrEmpty(convert) ? "none" : convert;
        if (c == "none") return (FmtNum(num, decimals) + " " + u).Trim();
        switch (c)
        {
            case "mhz_to_ghz":
            {
                double ghz = ul.Contains("ghz") ? num : (ul.Contains("mhz") ? num / 1000.0 : (num > 1000.0 ? num / 1000.0 : num));
                return FmtNum(ghz, decimals) + " GHz";
            }
            case "ghz_to_mhz":
            {
                double mhz = ul.Contains("mhz") ? num : (ul.Contains("ghz") ? num * 1000.0 : (num < 100.0 ? num * 1000.0 : num));
                return FmtNum(mhz, 0) + " MHz";
            }
            case "c_to_f": return FmtNum(num * 9.0 / 5.0 + 32.0, decimals) + " °F";
            case "f_to_c": return FmtNum((num - 32.0) * 5.0 / 9.0, decimals) + " °C";
            case "auto_speed":
            {
                var bps = RateToBps(num, ul);
                if (bps.HasValue) return FormatRate(bps.Value, decimals);
                return (FmtNum(num, decimals) + " " + u).Trim();
            }
            case "bytes_to_mb": return FmtNum(num / (1024.0 * 1024.0), decimals) + " MB";
            case "bytes_to_gb":
            case "mb_to_gb":
            {
                double v = (c == "mb_to_gb" || ul.Contains("mb")) ? num / 1024.0 : num / (1024.0 * 1024.0 * 1024.0);
                return FmtNum(v, decimals) + " GB";
            }
            case "rpm": return FmtNum(num, 0) + " RPM";
            case "percent": return FmtNum(num, decimals) + " %";
            case "volts": return FmtNum(num, decimals) + " V";
            case "watts": return FmtNum(num, decimals) + " W";
            default: return (FmtNum(num, decimals) + " " + u).Trim();
        }
    }

    public static string FormatConverted(double value, string rawUnit, string convert, int decimals)
    {
        string u = rawUnit ?? "";
        string c = string.IsNullOrEmpty(convert) ? "none" : convert;
        if (c == "none") return (FmtNum(value, decimals) + " " + u).Trim();
        switch (c)
        {
            case "mhz_to_ghz": return FmtNum(value, decimals) + " GHz";
            case "ghz_to_mhz": return FmtNum(value, 0) + " MHz";
            case "c_to_f": return FmtNum(value, decimals) + " °F";
            case "f_to_c": return FmtNum(value, decimals) + " °C";
            case "auto_speed": return (FmtNum(value, decimals) + " " + u).Trim();
            case "bytes_to_mb": return FmtNum(value, decimals) + " MB";
            case "bytes_to_gb":
            case "mb_to_gb": return FmtNum(value, decimals) + " GB";
            case "rpm": return FmtNum(value, 0) + " RPM";
            case "percent": return FmtNum(value, decimals) + " %";
            case "volts": return FmtNum(value, decimals) + " V";
            case "watts": return FmtNum(value, decimals) + " W";
            default: return (FmtNum(value, decimals) + " " + u).Trim();
        }
    }

    public static double ConvertNumeric(double num, string unit, string convert)
    {
        string ul = (unit ?? "").ToLowerInvariant();
        string c = string.IsNullOrEmpty(convert) ? "none" : convert;
        switch (c)
        {
            case "mhz_to_ghz":
                return ul.Contains("ghz") ? num : (ul.Contains("mhz") ? num / 1000.0 : (num > 1000.0 ? num / 1000.0 : num));
            case "ghz_to_mhz":
                return ul.Contains("mhz") ? num : (ul.Contains("ghz") ? num * 1000.0 : (num < 100.0 ? num * 1000.0 : num));
            case "c_to_f": return num * 9.0 / 5.0 + 32.0;
            case "f_to_c": return (num - 32.0) * 5.0 / 9.0;
            case "auto_speed":
            {
                var bps = RateToBps(num, ul);
                return bps.HasValue ? bps.Value / (1024.0 * 1024.0) : num;
            }
            case "bytes_to_mb": return num / (1024.0 * 1024.0);
            case "bytes_to_gb":
            case "mb_to_gb":
                return (c == "mb_to_gb" || ul.Contains("mb")) ? num / 1024.0 : num / (1024.0 * 1024.0 * 1024.0);
            default: return num;
        }
    }

    public static bool IsPercentSensor(string unit, string convert)
    {
        if (convert == "percent") return true;
        return (unit ?? "").Contains('%');
    }

    public static string DropdownPreview(double rawVal, string rawUnit)
    {
        return FmtNum(rawVal, 1) + (string.IsNullOrEmpty(rawUnit) ? "" : " " + rawUnit);
    }

    private static Threshold BestThreshold(List<Threshold> list, double v)
    {
        Threshold best = null;
        foreach (var t in list)
        {
            if (v >= t.Value && (best == null || t.Value > best.Value)) best = t;
        }
        return best;
    }

    public static string TopProcessKind(ChartSpec chart)
    {
        string v = (chart?.TopProcesses ?? "").Trim().ToLowerInvariant();
        if (v == "none" || v == "off") return "";
        if (v == "cpu" || v == "gpu" || v == "vram") return v;
        if (v == "ram" || v == "memory" || v == "mem") return "ram";
        string t = ((chart?.Title ?? "") + " " + (chart?.SensorId ?? "")).ToLowerInvariant();
        bool usage = t.Contains("usage") || t.Contains("load") || t.Contains("utilization") || t.Contains("util");
        if (!usage) return "";
        if (t.Contains("vram")) return "vram";
        if (t.Contains("gpu") && (t.Contains("memory") || t.Contains("mem"))) return "vram";
        if (t.Contains("gpu")) return "gpu";
        if (t.Contains("ram") || t.Contains("memory")) return "ram";
        if (t.Contains("cpu")) return "cpu";
        return "";
    }

    public static string ChartColor(ChartSpec chart, double numericVal, double? colorSensorVal)
    {
        string baseColor = string.IsNullOrEmpty(chart.Color) ? "#38bdf8" : chart.Color;
        var dc = chart.DynamicColor;
        if (dc == null || !dc.Enabled) return baseColor;
        double v = (colorSensorVal.HasValue && !string.IsNullOrEmpty(dc.ColorSensorId)) ? colorSensorVal.Value : numericVal;
        var t = BestThreshold(dc.Thresholds ?? new List<Threshold>(), v);
        if (t != null) return t.Color;
        return string.IsNullOrEmpty(dc.BaseColor) ? baseColor : dc.BaseColor;
    }

    public static string SensorColorOf(SensorSpec sensor, double numericVal)
    {
        var sc = sensor.SensorColor;
        if (sc == null || !sc.Enabled) return null;
        var t = BestThreshold(sc.Thresholds ?? new List<Threshold>(), numericVal);
        if (t != null) return t.Color;
        return string.IsNullOrEmpty(sc.BaseColor) ? null : sc.BaseColor;
    }

    public static double NiceCeil(double x)
    {
        if (!(x > 0.0)) return 1.0;
        double e = Math.Pow(10.0, Math.Floor(Math.Log10(x)));
        double f = x / e;
        double m = f <= 1.0 ? 1.0 : f <= 2.0 ? 2.0 : f <= 5.0 ? 5.0 : 10.0;
        return m * e;
    }

    private static bool IsTempUnit(string u, char letter)
    {
        var s = (u ?? "").Trim();
        if (s.Length == 1) return char.ToLowerInvariant(s[0]) == letter;
        if (s.Length == 2) return (s[0] == '°' || s[0] == 'º') && char.ToLowerInvariant(s[1]) == letter;
        if (letter == 'c' && s == "℃") return true;
        if (letter == 'f' && s == "℉") return true;
        return false;
    }

    public static double[] WidgetRange(ChartSpec ch, double value, string unit, Dictionary<string, double> peaks, string key)
    {
        bool hasMin = ch.RangeMin.HasValue && !double.IsNaN(ch.RangeMin.Value);
        bool hasMax = ch.RangeMax.HasValue && !double.IsNaN(ch.RangeMax.Value);
        double min = hasMin ? ch.RangeMin.Value : 0.0;
        double max;
        if (hasMax)
        {
            max = ch.RangeMax.Value;
        }
        else if (IsPercentSensor(unit, ch.Convert))
        {
            max = 100.0;
        }
        else
        {
            string cv = string.IsNullOrEmpty(ch.Convert) ? "none" : ch.Convert;
            string u = (unit ?? "").Trim();
            bool isC = cv == "f_to_c" || (cv != "c_to_f" && IsTempUnit(u, 'c'));
            bool isF = cv == "c_to_f" || (cv != "f_to_c" && IsTempUnit(u, 'f'));
            if (isC)
            {
                max = 100.0;
            }
            else if (isF)
            {
                max = 212.0;
            }
            else
            {
                peaks.TryGetValue(key, out double old);
                double peak = Math.Max(Math.Max(old, value), 0.0);
                peaks[key] = peak;
                max = NiceCeil(peak);
            }
        }
        if (!(max > min)) max = min + 1.0;
        return new[] { min, max };
    }

    public static string FmtRangeNum(double n)
    {
        if (!double.IsFinite(n)) return "--";
        if (n == Math.Round(n)) return ((long)n).ToString(CultureInfo.InvariantCulture);
        double r = Math.Round(n * 10.0, MidpointRounding.AwayFromZero) / 10.0;
        if (r == Math.Round(r)) return ((long)r).ToString(CultureInfo.InvariantCulture);
        return r.ToString("F1", CultureInfo.InvariantCulture);
    }

    public static string TempText(double v)
    {
        if (!double.IsFinite(v)) return "--";
        double r = Math.Round(v * 10.0, MidpointRounding.AwayFromZero) / 10.0;
        if (r == Math.Round(r)) return ((long)r).ToString(CultureInfo.InvariantCulture);
        return r.ToString("F1", CultureInfo.InvariantCulture);
    }

    public static string WeatherIcon(int code, bool day)
    {
        return code switch
        {
            0 => day ? "☀" : "☾",
            1 => "☀",
            2 => "⛅",
            3 => "☁",
            45 or 48 => "≋",
            >= 51 and <= 57 => "☂",
            >= 61 and <= 67 => "☂",
            >= 71 and <= 77 => "❄",
            >= 80 and <= 82 => "☂",
            85 or 86 => "❄",
            >= 95 and <= 99 => "⚡",
            _ => "°",
        };
    }

    public static string WeatherText(int code)
    {
        string en = code switch
        {
            0 => "Clear sky",
            1 => "Mainly clear",
            2 => "Partly cloudy",
            3 => "Overcast",
            45 or 48 => "Fog",
            51 or 53 or 55 => "Drizzle",
            56 or 57 => "Freezing drizzle",
            61 => "Light rain",
            63 => "Rain",
            65 => "Heavy rain",
            66 or 67 => "Freezing rain",
            71 => "Light snow",
            73 => "Snow",
            75 => "Heavy snow",
            77 => "Snow grains",
            80 or 81 => "Rain showers",
            82 => "Violent rain showers",
            85 or 86 => "Snow showers",
            95 => "Thunderstorm",
            96 or 99 => "Thunderstorm with hail",
            _ => "",
        };
        return Loc.T(en);
    }
}
