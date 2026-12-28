// Themed option popups for free chart and sensor blocks on the dashboard.
using System.Globalization;

namespace HardwareMonitor;

/// <summary>Base modal popup: themed, scrollable form with label/control rows.</summary>
public abstract class BlockPopupForm : Form
{
    protected readonly MainForm App;
    protected readonly Pal P;
    protected readonly CardSpec Card;
    protected readonly int? Pid;
    protected readonly FlowLayoutPanel Body;
    private bool _loading;

    protected BlockPopupForm(MainForm app, int? pid, CardSpec card, string title, string subtitle)
    {
        App = app;
        Pid = pid;
        Card = card;
        P = Theme.BuildPalette(app.Layout, pid, app.MaterialDark);
        Text = Loc.T(title);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        ClientSize = new Size(580, 740);
        MinimumSize = new Size(480, 420);
        BackColor = P.Bg;
        ForeColor = P.Text;
        Font = UiFonts.Get(12f);
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;

        var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = P.Bg };
        header.Paint += (_, e) =>
        {
            using var line = new Pen(Theme.Mix(P.Card, P.Text, 0.09f), 1f);
            e.Graphics.DrawLine(line, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        var lblTitle = new Label
        {
            Text = Loc.T(title), AutoSize = true, Location = new Point(18, 9), ForeColor = P.Text,
            BackColor = P.Bg, Font = UiFonts.Get(16f, true),
        };
        var lblSub = new Label
        {
            Text = DashCanvas.CleanText(subtitle ?? ""), AutoSize = false, Location = new Point(19, 37),
            Size = new Size(530, 20), ForeColor = P.Muted, BackColor = P.Bg, Font = UiFonts.Get(11.5f), AutoEllipsis = true,
        };
        header.Controls.Add(lblTitle);
        header.Controls.Add(lblSub);

        Body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, BackColor = P.Bg, Padding = new Padding(16, 12, 10, 12),
        };
        Controls.Add(Body);
        Controls.Add(header);
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    protected int RowWidth => Math.Max(280, ClientSize.Width - 56);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        UpdateRowWidths();
    }

    protected void UpdateRowWidths()
    {
        int w = RowWidth;
        foreach (Control c in Body.Controls) c.Width = w;
    }

    protected Panel NewRow(int height)
    {
        var row = new Panel { Width = RowWidth, Height = height, BackColor = P.Bg, Margin = new Padding(0, 2, 0, 2) };
        Body.Controls.Add(row);
        return row;
    }

    protected void AddRow(string label, Control c, int height = 38)
    {
        var row = NewRow(height);
        var l = new Label
        {
            Text = Loc.T(label), AutoSize = false, Width = 184, Height = 32, Location = new Point(0, (height - 32) / 2),
            ForeColor = P.Text, BackColor = P.Bg, Font = UiFonts.Get(12.5f), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
        };
        c.Location = new Point(190, Math.Max(0, (height - c.Height) / 2));
        c.Width = Math.Min(c.Width, Math.Max(100, RowWidth - 194));
        row.Controls.Add(l);
        row.Controls.Add(c);
    }

    protected void AddFlow(params Control[] controls)
    {
        var fl = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Width = RowWidth, BackColor = P.Bg, Margin = new Padding(0, 4, 0, 2), Padding = new Padding(0),
        };
        foreach (Control c in controls)
        {
            c.Margin = new Padding(0, 0, 8, 4);
            fl.Controls.Add(c);
        }
        Body.Controls.Add(fl);
    }

    protected void AddSection(string title)
    {
        var l = new Label
        {
            Text = Loc.T(title), AutoSize = false, Width = RowWidth, Height = 30, ForeColor = P.Accent, BackColor = P.Bg,
            Font = UiFonts.Get(13f, true), TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 10, 0, 2),
        };
        Body.Controls.Add(l);
    }

    protected InputBox MkText(string value, int width = 300, string placeholder = "", Action<string> changed = null)
    {
        var tb = new InputBox(value ?? "", P, width, Loc.T(placeholder)) { Height = 32 };
        tb.SetPal(P, P.Bg);
        tb.TextChanged += (_, _) => { if (_loading || changed == null) return; changed(tb.Text ?? ""); };
        return tb;
    }

    protected Dropdown MkCombo(string[] labels, int selected, Action<int> changed, int width = 300)
    {
        var cb = new Dropdown(labels, selected, P, width) { Height = 32 };
        cb.SelectedIndexChanged += (_, _) => { if (_loading) return; changed?.Invoke(cb.SelectedIndex); };
        return cb;
    }

    protected NumberBox MkNum(decimal val, decimal min, decimal max, decimal step, Action<decimal> changed, int width = 110)
    {
        var n = new NumberBox(val, min, max, step, P, width) { Height = 32 };
        n.SetPal(P, P.Bg);
        n.ValueChanged += (_, _) => { if (!_loading) changed?.Invoke(n.Value); };
        return n;
    }

    protected Toggle MkToggle(string text, bool val, Action<bool> changed)
    {
        var t = new Toggle(Loc.T(text), val, P);
        t.CheckedChanged += (_, _) => { if (!_loading) changed?.Invoke(t.Checked); };
        return t;
    }

    protected ColorChip MkColor(string hex, Action<string> changed)
    {
        return new ColorChip(hex, P, hx => { if (!_loading) changed?.Invoke(hx); });
    }

    protected UiButton MkBtn(string text, Action click, string kind = "secondary")
    {
        string label = Loc.T(text);
        var b = new UiButton(label, P, kind) { Height = 34, Margin = new Padding(0, 0, 8, 6) };
        b.Width = Math.Max(34, UiButton.Measure(label, b.Font));
        b.Click += (_, _) => { try { click(); } catch { } };
        return b;
    }

    protected void Changed() => App.MarkEdited();

    protected void WithLoading(Action build)
    {
        _loading = true;
        try { build(); } finally { _loading = false; }
    }

    protected void Silent(Action a)
    {
        bool before = _loading;
        _loading = true;
        try { a(); } finally { _loading = before; }
    }

    protected List<(string id, string label)> SensorChoices()
    {
        return App.Sensors.Catalog
            .GroupBy(x => x.Id).Select(g => g.First())
            .OrderBy(x => x.Group, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x =>
            {
                string name = (x.Name ?? "").Trim();
                string group = (x.Group ?? "").Trim();
                string unit = (x.Unit ?? "").Trim();
                string label = name.Length > 0 ? name : group;
                if (unit.Length > 0) label += $" ({unit})";
                if (group.Length > 0 && name.Length > 0) label += $" · {group}";
                return (x.Id, label);
            })
            .ToList();
    }

    protected Dropdown SensorCombo(string currentId, Action<string> changed, int width = 330, string noneLabel = "— No sensor —")
    {
        var opts = SensorChoices();
        var labels = new List<string> { Loc.T(noneLabel) };
        var ids = new List<string> { "" };
        labels.AddRange(opts.Select(o => o.label));
        ids.AddRange(opts.Select(o => o.id));
        int sel = ids.IndexOf(currentId ?? "");
        if (sel < 0 && !string.IsNullOrEmpty(currentId))
        {
            labels.Insert(1, Loc.T("Missing: ") + currentId);
            ids.Insert(1, currentId);
            sel = 1;
        }
        if (sel < 0) sel = 0;
        var cb = new Dropdown(labels.ToArray(), sel, P, width)
        {
            Searchable = true,
            PopupMinWidth = 620,
            SearchPlaceholder = Loc.T("Search sensors…"),
        };
        cb.SelectedIndexChanged += (_, _) => { if (!_loading) changed?.Invoke(ids[Math.Clamp(cb.SelectedIndex, 0, ids.Count - 1)]); };
        return cb;
    }

    protected void BuildThresholdEditor(List<Threshold> list)
    {
        var host = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Width = RowWidth, BackColor = P.Bg, Margin = new Padding(0, 2, 0, 4), Padding = new Padding(0),
        };
        void Rebuild()
        {
            host.SuspendLayout();
            foreach (Control c in host.Controls.Cast<Control>().ToList()) c.Dispose();
            host.Controls.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                Threshold th = list[i];
                int captured = i;
                var row = new Panel { Width = Math.Max(240, RowWidth - 24), Height = 38, BackColor = P.Bg, Margin = new Padding(0, 1, 0, 1) };
                var num = new NumberBox((decimal)Math.Clamp(th.Value, -1000000.0, 1000000.0), -1000000, 1000000, 1, P, 120) { DecimalPlaces = 1, Location = new Point(0, 3) };
                num.SetPal(P, P.Bg);
                num.ValueChanged += (_, _) => { if (_loading) return; th.Value = (double)num.Value; Changed(); };
                var col = new ColorChip(th.Color, P, hx => { if (_loading) return; th.Color = hx; Changed(); }) { Location = new Point(130, 4) };
                var del = MkBtn("✕", () => { list.RemoveAt(captured); Changed(); Rebuild(); }, "danger");
                del.Width = 34;
                del.Height = 30;
                del.Location = new Point(236, 4);
                row.Controls.Add(num);
                row.Controls.Add(col);
                row.Controls.Add(del);
                host.Controls.Add(row);
            }
            var add = MkBtn("+ Add threshold", () => { list.Add(new Threshold { Value = 80, Color = "#f59e0b" }); Changed(); Rebuild(); }, "tonal");
            host.Controls.Add(add);
            host.ResumeLayout(true);
        }
        Rebuild();
        Body.Controls.Add(host);
    }
}

/// <summary>All options for one sensor block on the dashboard.</summary>
public sealed class SensorPopupForm : BlockPopupForm
{
    private readonly SensorSpec _sensor;

    public SensorPopupForm(MainForm app, int? pid, CardSpec card, SensorSpec sensor)
        : base(app, pid, card, "Sensor options", sensor != null ? sensor.Label : "")
    {
        _sensor = sensor;
        if (_sensor == null) return;
        if (_sensor.SensorColor == null)
            _sensor.SensorColor = new SensorColor { Enabled = false, BaseColor = "#ffffff", Thresholds = new List<Threshold>() };
        if (!_sensor.HasBlock)
        {
            _sensor.SetBlock(0.02, 0.82, 0.46, 0.16);
            Model.ClampBlock(_sensor);
        }
        Build();
    }

    private void Build()
    {
        SensorSpec s = _sensor;
        WithLoading(() =>
        {
            AddSection(Loc.T("Sensor block"));
            AddRow("Label", MkText(s.Label, 320, "Label", v => { s.Label = v; Changed(); }));
            AddRow("Sensor", SensorCombo(s.SensorId, id => { s.SensorId = id; Changed(); }, 330));
            int fi = Array.IndexOf(Model.FONT_SIZES, s.FontSize);
            if (fi < 0) fi = 1;
            AddRow("Font size", MkCombo(Model.FONT_LABELS, fi, i => { s.FontSize = Model.FONT_SIZES[i]; Changed(); }, 180));
            AddRow("Decimals", MkNum(s.Decimals, 0, 4, 1, v => { s.Decimals = (int)v; Changed(); }, 110));
            int ci = Array.IndexOf(Model.CONVERTS, s.Convert);
            if (ci < 0) ci = 0;
            AddRow("Convert", MkCombo(Model.CONVERT_LABELS, ci, i => { s.Convert = Model.CONVERTS[i]; Changed(); }, 240));

            var chartNames = new List<string> { Loc.T("— Unassigned —") };
            var chartIds = new List<string> { "" };
            foreach (ChartSpec ch in Card.Charts)
            {
                chartNames.Add(DashCanvas.CleanText(string.IsNullOrEmpty(ch.Title) ? Loc.T("Chart") : ch.Title));
                chartIds.Add(ch.Id);
            }
            int linkIdx = chartIds.IndexOf(s.ChartId ?? "");
            if (linkIdx < 0) linkIdx = 0;
            AddRow("Linked chart", MkCombo(chartNames.ToArray(), linkIdx, i => { s.ChartId = chartIds[i]; Changed(); }, 240));

            AddRow("Alert threshold (blank = off)", MkText(
                s.AlertThreshold.HasValue ? s.AlertThreshold.Value.ToString("0.####", CultureInfo.InvariantCulture) : "",
                130, "none", v =>
                {
                    string t = v.Trim().Replace(',', '.');
                    if (t.Length == 0) { s.AlertThreshold = null; Changed(); return; }
                    if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) { s.AlertThreshold = dv; Changed(); }
                }));

            bool mm = App.Layout.MinmaxToggles.TryGetValue(s.Id, out bool mmv) && mmv;
            AddFlow(
                MkToggle("Min/max values", mm, v => { App.Layout.MinmaxToggles[s.Id] = v; Changed(); }),
                MkToggle("Sparkline", s.Sparkline, v => { s.Sparkline = v; Changed(); }));

            AddSection(Loc.T("Block position and size (% of card content)"));
            AddBlockFields(s);

            AddSection(Loc.T("Sensor color rules"));
            AddFlow(MkToggle("Enable sensor color", s.SensorColor.Enabled, v => { s.SensorColor.Enabled = v; Changed(); }));
            AddRow("Base color", MkColor(string.IsNullOrEmpty(s.SensorColor.BaseColor) ? "#ffffff" : s.SensorColor.BaseColor, hx => { s.SensorColor.BaseColor = hx; Changed(); }));
            BuildThresholdEditor(s.SensorColor.Thresholds);

            AddFlow(
                MkBtn("Duplicate", Duplicate, "secondary"),
                MkBtn("Delete", Delete, "danger"),
                MkBtn("Close", Close, "primary"));
        });
    }

    private void AddBlockFields(SensorSpec s)
    {
        NumberBox nx = null, ny = null, nw = null, nh = null;
        void Apply()
        {
            double w = Math.Clamp((double)nw.Value / 100.0, 0.06, 1.0);
            double h = Math.Clamp((double)nh.Value / 100.0, 0.06, 1.0);
            double x = Math.Clamp((double)nx.Value / 100.0, 0.0, 1.0 - w);
            double y = Math.Clamp((double)ny.Value / 100.0, 0.0, 1.0 - h);
            s.SetBlock(x, y, w, h);
            Silent(() =>
            {
                nx.Value = (decimal)Math.Round(x * 100.0, 1);
                ny.Value = (decimal)Math.Round(y * 100.0, 1);
                nw.Value = (decimal)Math.Round(w * 100.0, 1);
                nh.Value = (decimal)Math.Round(h * 100.0, 1);
            });
            Changed();
        }
        nx = MkNum((decimal)Math.Round(s.BlockX * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        ny = MkNum((decimal)Math.Round(s.BlockY * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        nw = MkNum((decimal)Math.Round(s.BlockW * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        nh = MkNum((decimal)Math.Round(s.BlockH * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        nx.DecimalPlaces = ny.DecimalPlaces = nw.DecimalPlaces = nh.DecimalPlaces = 1;
        AddRow("X %", nx);
        AddRow("Y %", ny);
        AddRow("Width %", nw);
        AddRow("Height %", nh);
    }

    private static SensorSpec Clone(SensorSpec c) => new()
    {
        Id = Model.NewId("s_"), Label = c.Label, SensorId = c.SensorId, Source = c.Source, FontSize = c.FontSize, Decimals = c.Decimals,
        Convert = c.Convert, ChartId = c.ChartId, AlertThreshold = c.AlertThreshold, Sparkline = c.Sparkline,
        BlockX = c.BlockX, BlockY = c.BlockY, BlockW = c.BlockW, BlockH = c.BlockH,
        SensorColor = c.SensorColor == null ? null : new SensorColor
        {
            Enabled = c.SensorColor.Enabled, BaseColor = c.SensorColor.BaseColor,
            Thresholds = c.SensorColor.Thresholds.Select(t => new Threshold { Value = t.Value, Color = t.Color }).ToList(),
        },
    };

    private void Duplicate()
    {
        int idx = Card.Sensors.IndexOf(_sensor);
        SensorSpec copy = Clone(_sensor);
        copy.Label = (string.IsNullOrEmpty(copy.Label) ? "Sensor" : copy.Label) + " copy";
        if (copy.HasBlock)
        {
            copy.SetBlock(copy.BlockX + 0.03, copy.BlockY + 0.03, copy.BlockW, copy.BlockH);
            Model.ClampBlock(copy);
        }
        if (idx >= 0) Card.Sensors.Insert(idx + 1, copy); else Card.Sensors.Add(copy);
        Changed();
        Close();
    }

    private void Delete()
    {
        Card.Sensors.Remove(_sensor);
        Changed();
        Close();
    }
}

/// <summary>All options for one chart block on the dashboard.</summary>
public sealed class ChartPopupForm : BlockPopupForm
{
    private readonly ChartSpec _chart;

    public ChartPopupForm(MainForm app, int? pid, CardSpec card, ChartSpec chart)
        : base(app, pid, card, "Chart options", chart != null ? chart.Title : "")
    {
        _chart = chart;
        if (_chart == null) return;
        if (_chart.DynamicColor == null)
            _chart.DynamicColor = new DynamicColor { Enabled = false, BaseColor = _chart.Color, Thresholds = new List<Threshold>(), ColorSensorId = "", ColorSensorSource = "hwinfo", ColorSensorConvert = "none" };
        if (!_chart.HasBlock)
        {
            _chart.SetBlock(0.04, 0.08, 0.92, 0.84);
            Model.ClampBlock(_chart);
        }
        Build();
    }

    private void Build()
    {
        ChartSpec ch = _chart;
        WithLoading(() =>
        {
            AddSection(Loc.T("Chart block"));
            AddRow("Title", MkText(ch.Title, 320, "Chart title", v => { ch.Title = v; Changed(); }));
            AddRow("Sensor", SensorCombo(ch.SensorId, id => { ch.SensorId = id; Changed(); }, 330));
            int dti = Array.IndexOf(Model.DISPLAY_TYPES, ch.DisplayType);
            if (dti < 0) dti = 0;
            AddRow("Display type", MkCombo(Model.DISPLAY_TYPE_LABELS, dti, i => { ch.DisplayType = Model.DISPLAY_TYPES[i]; Changed(); }, 200));

            string[] procKeys = { "", "none", "cpu", "ram", "gpu", "vram" };
            string[] procLabels = { Loc.T("Auto (from title or sensor)"), Loc.T("Off"), "CPU", Loc.T("Memory (RAM)"), "GPU", Loc.T("Memory (VRAM)") };
            int pi = Array.IndexOf(procKeys, (ch.TopProcesses ?? "").Trim().ToLowerInvariant());
            if (pi < 0) pi = 0;
            AddRow("Top processes", MkCombo(procLabels, pi, i => { ch.TopProcesses = procKeys[i]; Changed(); }, 280));
            AddRow("Top process font size (%)", MkNum(ch.TopProcessFontSize, 50, 200, 10, v => { ch.TopProcessFontSize = (int)v; Changed(); }, 110));
            AddRow("Compare sensor", SensorCombo(ch.SensorId2, id => { ch.SensorId2 = id; Changed(); }, 300, "— None —"));
            AddRow("Compare color", MkColor(string.IsNullOrEmpty(ch.Color2) ? "#f472b6" : ch.Color2, hx => { ch.Color2 = hx; Changed(); }));
            AddRow("Color", MkColor(ch.Color, hx => { ch.Color = hx; Changed(); }));
            int fi = Array.IndexOf(Model.FONT_SIZES, ch.FontSize);
            if (fi < 0) fi = 1;
            AddRow("Font size", MkCombo(Model.FONT_LABELS, fi, i => { ch.FontSize = Model.FONT_SIZES[i]; Changed(); }, 180));
            AddRow("Decimals", MkNum(ch.Decimals, 0, 4, 1, v => { ch.Decimals = (int)v; Changed(); }, 110));
            int ci = Array.IndexOf(Model.CONVERTS, ch.Convert);
            if (ci < 0) ci = 0;
            AddRow("Convert", MkCombo(Model.CONVERT_LABELS, ci, i => { ch.Convert = Model.CONVERTS[i]; Changed(); }, 240));
            AddRow("Line width (1–8)", MkNum(ch.LineWidth, 1, 8, 1, v => { ch.LineWidth = (int)v; Changed(); }, 110));
            AddFlow(MkToggle("Fill area under line", ch.Fill, v => { ch.Fill = v; Changed(); }));

            var range = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Width = RowWidth, BackColor = P.Bg, Margin = new Padding(0, 2, 0, 2), Padding = new Padding(0),
            };
            var tbMin = MkText(ch.RangeMin.HasValue ? ch.RangeMin.Value.ToString("0.####", CultureInfo.InvariantCulture) : "", 110, "Auto", v =>
            {
                string t = v.Trim().Replace(',', '.');
                if (t.Length == 0) { ch.RangeMin = null; Changed(); return; }
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) { ch.RangeMin = dv; Changed(); }
            });
            var tbMax = MkText(ch.RangeMax.HasValue ? ch.RangeMax.Value.ToString("0.####", CultureInfo.InvariantCulture) : "", 110, "Auto", v =>
            {
                string t = v.Trim().Replace(',', '.');
                if (t.Length == 0) { ch.RangeMax = null; Changed(); return; }
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) { ch.RangeMax = dv; Changed(); }
            });
            tbMin.Margin = new Padding(0, 0, 10, 4);
            tbMax.Margin = new Padding(0, 0, 10, 4);
            var tbWarn = MkText(ch.ZoneWarn.HasValue ? ch.ZoneWarn.Value.ToString("0.####", CultureInfo.InvariantCulture) : "", 110, "Off", v =>
            {
                string t = v.Trim().Replace(',', '.');
                if (t.Length == 0) { ch.ZoneWarn = null; Changed(); return; }
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) { ch.ZoneWarn = dv; Changed(); }
            });
            var tbCrit = MkText(ch.ZoneCrit.HasValue ? ch.ZoneCrit.Value.ToString("0.####", CultureInfo.InvariantCulture) : "", 110, "Off", v =>
            {
                string t = v.Trim().Replace(',', '.');
                if (t.Length == 0) { ch.ZoneCrit = null; Changed(); return; }
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) { ch.ZoneCrit = dv; Changed(); }
            });
            tbWarn.Margin = new Padding(0, 0, 10, 4);
            tbCrit.Margin = new Padding(0, 0, 10, 4);
            range.Controls.Add(WrapField("Range minimum", tbMin));
            range.Controls.Add(WrapField("Range maximum", tbMax));
            range.Controls.Add(WrapField("Warning zone", tbWarn));
            range.Controls.Add(WrapField("Critical zone", tbCrit));
            int hi = Array.IndexOf(Model.HISTORY_MINUTES, ch.HistoryMinutes);
            if (hi < 0) hi = 0;
            var cbHist = MkCombo(Model.HISTORY_LABELS, hi, i => { ch.HistoryMinutes = Model.HISTORY_MINUTES[i]; Changed(); }, 220);
            range.Controls.Add(WrapField("History window", cbHist));
            Body.Controls.Add(range);
            var hint = new Label
            {
                Text = Loc.T("Compare sensor draws a second line for Multi-line and Stacked area charts. Threshold zones shade the chart above the warning and critical values."),
                AutoSize = false, Width = RowWidth, Height = 44, ForeColor = P.Muted, BackColor = P.Bg,
                Font = UiFonts.Get(11f), Margin = new Padding(0, 2, 0, 4),
            };
            Body.Controls.Add(hint);

            AddSection(Loc.T("Block position and size (% of card content)"));
            AddBlockFields(ch);

            AddSection(Loc.T("Chart color rules"));
            DynamicColor dc = ch.DynamicColor;
            AddFlow(MkToggle("Enable dynamic color", dc.Enabled, v => { dc.Enabled = v; Changed(); }));
            AddRow("Base color", MkColor(string.IsNullOrEmpty(dc.BaseColor) ? ch.Color : dc.BaseColor, hx => { dc.BaseColor = hx; Changed(); }));
            AddRow("Color sensor", SensorCombo(dc.ColorSensorId, id => { dc.ColorSensorId = id; Changed(); }, 330, "— None —"));
            int cci = Array.IndexOf(Model.CONVERTS, dc.ColorSensorConvert);
            if (cci < 0) cci = 0;
            AddRow("Color sensor convert", MkCombo(Model.CONVERT_LABELS, cci, i => { dc.ColorSensorConvert = Model.CONVERTS[i]; Changed(); }, 240));
            BuildThresholdEditor(dc.Thresholds);

            AddFlow(
                MkBtn("Duplicate", Duplicate, "secondary"),
                MkBtn("Delete", Delete, "danger"),
                MkBtn("Close", Close, "primary"));
        });
    }

    private Panel WrapField(string label, Control c)
    {
        var p = new Panel { Width = Math.Max(c.Width + 8, 120), Height = 54, BackColor = P.Bg, Margin = new Padding(0, 0, 12, 2) };
        var l = new Label { Text = Loc.T(label), AutoSize = false, Width = p.Width, Height = 18, Location = new Point(0, 0), ForeColor = P.Muted, BackColor = P.Bg, Font = UiFonts.Get(11f, true) };
        c.Location = new Point(0, 20);
        p.Controls.Add(l);
        p.Controls.Add(c);
        return p;
    }

    private void AddBlockFields(ChartSpec ch)
    {
        NumberBox nx = null, ny = null, nw = null, nh = null;
        void Apply()
        {
            double w = Math.Clamp((double)nw.Value / 100.0, 0.06, 1.0);
            double h = Math.Clamp((double)nh.Value / 100.0, 0.06, 1.0);
            double x = Math.Clamp((double)nx.Value / 100.0, 0.0, 1.0 - w);
            double y = Math.Clamp((double)ny.Value / 100.0, 0.0, 1.0 - h);
            ch.SetBlock(x, y, w, h);
            Silent(() =>
            {
                nx.Value = (decimal)Math.Round(x * 100.0, 1);
                ny.Value = (decimal)Math.Round(y * 100.0, 1);
                nw.Value = (decimal)Math.Round(w * 100.0, 1);
                nh.Value = (decimal)Math.Round(h * 100.0, 1);
            });
            Changed();
        }
        nx = MkNum((decimal)Math.Round(ch.BlockX * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        ny = MkNum((decimal)Math.Round(ch.BlockY * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        nw = MkNum((decimal)Math.Round(ch.BlockW * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        nh = MkNum((decimal)Math.Round(ch.BlockH * 100.0, 1), 0, 100, 1, _ => Apply(), 110);
        nx.DecimalPlaces = ny.DecimalPlaces = nw.DecimalPlaces = nh.DecimalPlaces = 1;
        AddRow("X %", nx);
        AddRow("Y %", ny);
        AddRow("Width %", nw);
        AddRow("Height %", nh);
    }

    private static ChartSpec Clone(ChartSpec c) => new()
    {
        Id = Model.NewId("c_"), Title = c.Title, SensorId = c.SensorId, Source = c.Source, Color = c.Color, FontSize = c.FontSize,
        Decimals = c.Decimals, Convert = c.Convert, Fill = c.Fill, LineWidth = c.LineWidth, DisplayType = c.DisplayType,
        TopProcesses = c.TopProcesses, TopProcessFontSize = c.TopProcessFontSize, RangeMin = c.RangeMin, RangeMax = c.RangeMax,
        SensorId2 = c.SensorId2, Color2 = c.Color2, ZoneWarn = c.ZoneWarn, ZoneCrit = c.ZoneCrit,
        HistoryMinutes = c.HistoryMinutes, BlockX = c.BlockX, BlockY = c.BlockY, BlockW = c.BlockW, BlockH = c.BlockH,
        DynamicColor = c.DynamicColor == null ? null : new DynamicColor
        {
            Enabled = c.DynamicColor.Enabled, BaseColor = c.DynamicColor.BaseColor,
            Thresholds = c.DynamicColor.Thresholds.Select(t => new Threshold { Value = t.Value, Color = t.Color }).ToList(),
            ColorSensorId = c.DynamicColor.ColorSensorId, ColorSensorSource = c.DynamicColor.ColorSensorSource, ColorSensorConvert = c.DynamicColor.ColorSensorConvert,
        },
    };

    private void Duplicate()
    {
        int idx = Card.Charts.IndexOf(_chart);
        ChartSpec copy = Clone(_chart);
        copy.Title = (string.IsNullOrEmpty(copy.Title) ? "Chart" : copy.Title) + " copy";
        if (copy.HasBlock)
        {
            copy.SetBlock(copy.BlockX + 0.03, copy.BlockY + 0.03, copy.BlockW, copy.BlockH);
            Model.ClampBlock(copy);
        }
        if (idx >= 0) Card.Charts.Insert(idx + 1, copy); else Card.Charts.Add(copy);
        Changed();
        Close();
    }

    private void Delete()
    {
        string id = _chart.Id;
        Card.Charts.Remove(_chart);
        foreach (SensorSpec ss in Card.Sensors) if (ss.ChartId == id) ss.ChartId = "";
        Changed();
        Close();
    }
}
