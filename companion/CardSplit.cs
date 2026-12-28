// Card grid placement: legacy first-fit grid for cards without a free pixel rect.

namespace HardwareMonitor;

public readonly struct GridSlot
{
    public readonly int R, C, Cs, Rs;
    public GridSlot(int r, int c, int cs, int rs) { R = r; C = c; Cs = cs; Rs = rs; }
}

/// <summary>Plain rectangle in virtual dashboard pixels (keeps the shared grid code free of WinForms types).</summary>
public readonly struct CardRect
{
    public readonly float X, Y, W, H;
    public CardRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
    public float Right => X + W;
    public float Bottom => Y + H;
}

/// <summary>Legacy grid placement (first-fit). Used only for cards without a free pixel rect.
/// The column count is not limited to 12: it grows to the widest card on the page.</summary>
public static class CardGrid
{
    public const int DefaultCols = 12;
    public const float Pad = 12f, Gap = 10f;

    public static int Columns(IReadOnlyList<CardSpec> cards)
    {
        int cols = DefaultCols;
        for (int i = 0; i < cards.Count; i++)
            if (cards[i] != null) cols = Math.Max(cols, Math.Max(1, cards[i].ColSpan));
        return cols;
    }

    public static List<GridSlot> Place(IReadOnlyList<CardSpec> cards)
    {
        const int MAX_ROWS = 1024;
        int cols = Columns(cards);
        var placed = new List<GridSlot>(cards.Count);
        foreach (CardSpec card in cards)
        {
            int cs = Math.Min(Math.Max(1, card.ColSpan), cols);
            int rs = Math.Clamp(card.RowSpan, 1, MAX_ROWS);
            int r = -1, c = 0;
            for (int rr = 0; rr <= MAX_ROWS - rs && r < 0; rr++)
            {
                for (int cc = 0; cc <= cols - cs; cc++)
                {
                    bool fits = true;
                    for (int i = 0; i < placed.Count && fits; i++)
                    {
                        GridSlot p = placed[i];
                        if (cc < p.C + p.Cs && cc + cs > p.C && rr < p.R + p.Rs && rr + rs > p.R) fits = false;
                    }
                    if (fits) { r = rr; c = cc; break; }
                }
            }
            if (r < 0) { r = Math.Max(0, MAX_ROWS - rs); c = 0; }
            placed.Add(new GridSlot(r, c, cs, rs));
        }
        return placed;
    }

    public static int TotalRows(IReadOnlyList<GridSlot> slots)
    {
        int total = 1;
        for (int i = 0; i < slots.Count; i++) total = Math.Max(total, slots[i].R + slots[i].Rs);
        return total;
    }

    /// <summary>Card rectangles on the virtual canvas. Cards with x/y/w/h use them as pixels;
    /// other cards fall back to the legacy grid layout of the remaining cards.</summary>
    public static List<CardRect> PlaceRects(IReadOnlyList<CardSpec> cards, float vw, float vh, float topBarH, float pageBarH)
    {
        var legacy = new List<CardSpec>();
        foreach (CardSpec c in cards) if (c == null || !c.HasRect) legacy.Add(c);
        List<GridSlot> slots = Place(legacy);
        int cols = Columns(legacy);
        int totalRows = TotalRows(slots);
        float usableW = MathF.Max(vw - Pad * 2f, 20f);
        float usableH = MathF.Max(vh - topBarH - pageBarH - Pad * 2f, 20f);
        float colW = MathF.Max((usableW - Gap * (cols - 1f)) / cols, 1f);
        float rowH = MathF.Max((usableH - Gap * (totalRows - 1f)) / totalRows, 1f);
        var rects = new List<CardRect>(cards.Count);
        int li = 0;
        foreach (CardSpec c in cards)
        {
            if (c != null && c.HasRect)
            {
                rects.Add(new CardRect((float)c.X, (float)c.Y, (float)c.W, (float)c.H));
                continue;
            }
            GridSlot slot = slots[Math.Min(li++, Math.Max(0, slots.Count - 1))];
            float x = Pad + slot.C * (colW + Gap);
            float y = topBarH + Pad + slot.R * (rowH + Gap);
            float w = slot.Cs * colW + (slot.Cs - 1f) * Gap;
            float h = slot.Rs * rowH + (slot.Rs - 1f) * Gap;
            rects.Add(new CardRect(x, y, w, h));
        }
        return rects;
    }

    /// <summary>Fixes the legacy grid positions into pixel rects so cards can be moved freely.
    /// Cards that already have a rect keep it.</summary>
    public static void MaterializeRects(IReadOnlyList<CardSpec> cards, float vw, float vh, float topBarH, float pageBarH)
    {
        List<CardRect> rects = PlaceRects(cards, vw, vh, topBarH, pageBarH);
        for (int i = 0; i < cards.Count; i++)
        {
            CardSpec c = cards[i];
            if (c == null || c.HasRect) continue;
            CardRect r = rects[i];
            c.SetRect(
                Math.Round((double)r.X, 1, MidpointRounding.AwayFromZero),
                Math.Round((double)r.Y, 1, MidpointRounding.AwayFromZero),
                Math.Round((double)r.W, 1, MidpointRounding.AwayFromZero),
                Math.Round((double)r.H, 1, MidpointRounding.AwayFromZero));
        }
    }
}
