using static ItemFinder.Loc;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ItemFinder;

/// <summary>The Pip-Boy paper map with pins: wheel zooms at the pointer, drag moves, hover shows what a pin is.</summary>
sealed class MapView : Control
{
    /// <summary>One item on the map: its pins in map pixels (0..4096), each with its shape (0 dot, 1 square = inside a
    /// building, 2 diamond = event spot) and what the hover adds (the building's or the event's name).</summary>
    public sealed class Layer
    {
        public string Name = "";
        public string Category = "";
        public Color Colour;
        /// <summary>The category icon drawn in its pins when zoomed in ("" = plain dots), as on the built Pip-Boy map.</summary>
        public string Icon = "";
        /// <summary>The icon was picked by the user: shown past the icon budget.</summary>
        public bool IconPicked;
        public bool Visible = true;
        /// <summary>The hover text of its ring pins ("" = "random spawn: often something else").</summary>
        public string RandomNote = "";
        public List<(PointF At, string Note, int Shape)> Pins = new();
    }

    public List<Layer> Layers { get; } = new();
    /// <summary>The row picked in the list: drawn last, the others faded.</summary>
    public Layer? Highlight;
    public List<(PointF At, string Name, bool Region)> Places => Source != null ? Source.Places : places;
    readonly List<(PointF At, string Name, bool Region)> places = new();
    public bool ShowNames = true;
    /// <summary>Another view whose map picture and place names this one draws (the look panel's small map uses the
    /// Map page's: one copy of the 4096 px map in memory).</summary>
    public MapView? Source;
    Bitmap? ownMap;
    Bitmap? map => Source != null ? Source.ownMap : ownMap;
    List<Bitmap> levels => Source != null ? Source.ownLevels : ownLevels;
    /// <summary>The map at full, 1/2, 1/4, 1/8 size in the fastest format to draw (premultiplied ARGB): each paint
    /// uses the one closest above the zoom, so GDI+ scales by at most 2x (drawing the 4096 px map was what made
    /// zoom and drag slow - user 2026-12-05).</summary>
    readonly List<Bitmap> ownLevels = new();
    /// <summary>Pre-drawn pins per colour and shape: one bitmap copy each instead of an antialiased circle.</summary>
    readonly Dictionary<(int Argb, int Shape, string Icon), Bitmap> sprites = new();
    int[] stamps = Array.Empty<int>();
    float zoom = 0.2f;          // screen px per map px
    PointF origin;              // map px at the view's top-left
    Point? dragFrom;
    PointF dragOrigin;
    bool fitted;
    readonly ToolTip tip = new() { InitialDelay = 0, ReshowDelay = 0, AutoPopDelay = 20000 };
    string tipText = "";
    public string Message = "";
    /// <summary>A line over the map's middle on a dark band, drawn even with the map there (the look panel: "only
    /// random spawns", when the Map page shows none).</summary>
    public string Notice = "";
    /// <summary>The look panel's map card: no wheel zoom, no drag (a click there swaps the card with the big view).</summary>
    public bool Fixed;
    /// <summary>A button drawn on the map, as the 3D view's (user 2026-12-24: the look panel's Random spawns and Add to
    /// map, as plain buttons on a panel, looked unlike the 3D view's).</summary>
    public sealed class Chip
    {
        public string Text = "";
        public bool Lit;
        public string Tip = "";
        public Image? Icon;
        public Action<Rectangle>? Click;
    }
    /// <summary>Buttons on the map: a row at the top-right, or (<see cref="ChipsBottom"/>) at the bottom-left.</summary>
    public readonly List<Chip> Chips = new();
    public bool ChipsBottom;
    readonly List<(Rectangle R, Chip C)> chipHits = new();
    Rectangle chipHover;
    /// <summary>A click on a <see cref="Fixed"/> map, not on one of its buttons.</summary>
    public event Action? FixedClicked;
    public bool OverChip(Point p) => chipHits.Any(h => h.R.Contains(p));
#if DEVTOOLS
    /// <summary>Dev (--explore): the drawn buttons where they were last painted, and the zoom and place.</summary>
    internal List<(Rectangle R, string Text)> DevChips => chipHits.Select(h => (h.R, h.C.Text)).ToList();
    internal (float Zoom, PointF Origin) DevView => (zoom, origin);
#endif

    void DrawChips(Graphics g)
    {
        chipHits.Clear();
        if (Chips.Count == 0) return;
        const int pad = 9, gap = 5; // as the 3D view's (ModelView.DrawBar)
        int h = Font.Height + 8;
        int W(Chip c) => TextRenderer.MeasureText(g, c.Text, Font).Width + 2 * pad + (c.Icon != null ? c.Icon.Width + 4 : 0);
        var rows = new List<List<Chip>> { new() };
        int rw = 0;
        foreach (var c in Chips)
        {
            int w = W(c);
            if (rows[^1].Count > 0 && rw + gap + w > Width - 12) { rows.Add(new()); rw = 0; }
            rw += (rows[^1].Count > 0 ? gap : 0) + w;
            rows[^1].Add(c);
        }
        int y = ChipsBottom ? Height - 6 - rows.Count * h - (rows.Count - 1) * gap : 6;
        foreach (var row in rows)
        {
            int total = row.Sum(W) + gap * (row.Count - 1);
            int x = ChipsBottom ? 6 : Math.Max(6, Width - 6 - total);
            foreach (var c in row)
            {
                var r = new Rectangle(x, y, W(c), h);
                bool hover = r == chipHover;
                using (var band = new SolidBrush(Color.FromArgb(hover ? 235 : 200, hover ? 44 : 20, hover ? 48 : 22, hover ? 56 : 26))) g.FillRectangle(band, r);
                using (var edge = new Pen(c.Lit ? Color.FromArgb(240, 200, 120) : Color.FromArgb(70, 255, 255, 255))) g.DrawRectangle(edge, r);
                var tr = r;
                if (c.Icon != null)
                {
                    g.DrawImage(c.Icon, r.X + pad, r.Y + (h - c.Icon.Height) / 2, c.Icon.Width, c.Icon.Height);
                    tr = new Rectangle(r.X + c.Icon.Width + 4, r.Y, r.Width - c.Icon.Width - 4, r.Height);
                }
                TextRenderer.DrawText(g, c.Text, Font, tr, c.Lit ? Color.FromArgb(240, 200, 120) : Color.Gainsboro,
                                      TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                chipHits.Add((r, c));
                x += r.Width + gap;
            }
            y += h + gap;
        }
    }

    /// <summary>Fits again on the next paint (the view moved to another size: the card and the big view swapped).</summary>
    public void Refit() { fitted = false; Invalidate(); }

    public MapView()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(43, 42, 38);
        AccessibleName = "Map";
    }

    public void SetMap(Bitmap? bmp)
    {
        ownMap = bmp;
        foreach (var l in ownLevels) l.Dispose();
        ownLevels.Clear();
        if (bmp != null)
            for (int i = 0; i < 4; i++)
            {
                var l = new Bitmap(bmp.Width >> i, bmp.Height >> i, PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(l);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(i == 0 ? bmp : ownLevels[i - 1], 0, 0, l.Width, l.Height);
                ownLevels.Add(l);
            }
        if (bmp != null) { ownMap = ownLevels[0]; bmp.Dispose(); } // the view owns it from here; the full-size level replaces it
        fitted = false;
        Invalidate();
    }

    /// <summary>Next fit shows these pins (map px), not the whole map; null = the whole map.</summary>
    public void FitTo(IEnumerable<PointF>? pins)
    {
        var list = pins?.ToList();
        focus = null;
        if (list is { Count: > 0 })
        {
            float x0 = list.Min(p => p.X), y0 = list.Min(p => p.Y), x1 = list.Max(p => p.X), y1 = list.Max(p => p.Y);
            // a margin round them, and never closer than about a fifth of the map (a single spot keeps its surroundings)
            float w = Math.Max(x1 - x0 + 160, 800), h = Math.Max(y1 - y0 + 160, 800);
            focus = new RectangleF((x0 + x1 - w) / 2, (y0 + y1 - h) / 2, w, h);
        }
        fitted = false;
        Invalidate();
    }
    RectangleF? focus;

    void Fit()
    {
        if (map == null || Width < 10 || Height < 10) return;
        // the paper's border and title are outside the play area: fit the area inside them
        var area = focus ?? new RectangleF(map.Width * 0.02f, map.Height * 0.05f, map.Width * 0.96f, map.Height * 0.92f);
        zoom = Math.Min(Width / area.Width, Height / area.Height);
        origin = new PointF(area.X + area.Width / 2 - Width / 2f / zoom, area.Y + area.Height / 2 - Height / 2f / zoom);
        // zoomed to spots near the edge: no empty band past the map (when the map fills the view that way)
        float vw = Width / zoom, vh = Height / zoom;
        if (vw < map.Width) origin.X = Math.Clamp(origin.X, 0, map.Width - vw);
        if (vh < map.Height) origin.Y = Math.Clamp(origin.Y, 0, map.Height - vh);
        fitted = true;
    }

    PointF ToScreen(PointF m) => new((m.X - origin.X) * zoom, (m.Y - origin.Y) * zoom);
    PointF ToMap(Point s) => new(s.X / zoom + origin.X, s.Y / zoom + origin.Y);

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (!fitted) Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (map == null)
        {
            TextRenderer.DrawText(g, Message, Font, ClientRectangle, Color.Gainsboro, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        if (!fitted) Fit();
        int lv = 0;
        while (lv + 1 < levels.Count && zoom <= 1f / (2 << lv)) lv++;
        var src = levels.Count > 0 ? levels[lv] : map;
        float k = src.Width / (float)map.Width;
        var view = new RectangleF(origin.X, origin.Y, Width / zoom, Height / zoom);
        g.InterpolationMode = dragFrom != null ? InterpolationMode.NearestNeighbor : zoom < 1 ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(src, new RectangleF(0, 0, Width, Height), new RectangleF(view.X * k, view.Y * k, view.Width * k, view.Height * k), GraphicsUnit.Pixel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Default;

        if (ShowNames)
        {
            bool regions = zoom < 0.45f, places = zoom >= 0.35f;
            using var small = new Font(Loc.UiFont, 8f);
            using var big = new Font(Loc.UiFont, 11f, FontStyle.Bold);
            foreach (var (at, name, region) in Places)
            {
                if (region ? !regions : !places) continue;
                var p = ToScreen(at);
                if (p.X < -200 || p.Y < -20 || p.X > Width || p.Y > Height + 20) continue;
                var f = region ? big : small;
                var flags = region ? TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter : TextFormatFlags.Left | TextFormatFlags.VerticalCenter;
                var r = region ? new Rectangle((int)p.X - 200, (int)p.Y - 12, 400, 24) : new Rectangle((int)p.X + Ui.S(5), (int)p.Y - 10, 400, 20);
                if (region)
                {
                    // a region near the map's edge (Burning Springs) is centred on its marker: keep the whole name in view
                    int half = TextRenderer.MeasureText(name.ToUpperInvariant(), f).Width / 2 + 4;
                    r.X += Math.Max(0, half - (int)p.X) - Math.Max(0, (int)p.X + half - Width);
                }
                if (!region) using (var b = new SolidBrush(Color.FromArgb(255, 246, 220))) g.FillEllipse(b, p.X - 2, p.Y - 2, 4, 4);
                foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    TextRenderer.DrawText(g, region ? name.ToUpperInvariant() : name, f, new Rectangle(r.X + dx, r.Y + dy, r.Width, r.Height), Color.Black, flags | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, region ? name.ToUpperInvariant() : name, f, r, region ? Color.FromArgb(255, 224, 138) : Color.FromArgb(255, 246, 220), flags | TextFormatFlags.NoPrefix);
            }
        }

        // zoomed out, thousands of an item's pins land on the same few pixels: one per 2x2 screen cell per item is
        // enough (a stamp grid: cell = layer number + 1 once drawn; no clearing per layer)
        const int cell = 2;
        int gw = Width / cell + 12, gh = Height / cell + 12;
        if (stamps.Length < gw * gh) stamps = new int[gw * gh]; else Array.Clear(stamps, 0, gw * gh);
        int stamp = 0, W = Width, H = Height;
        // the pins are blended into one pixel buffer here and drawn with one call: 100,000 GDI+ draws of a small
        // picture took ~300 ms a frame (all plants ticked), this ~30 ms
        if (pinPixels.Length < W * H) pinPixels = new uint[W * H]; else Array.Clear(pinPixels, 0, W * H);
        bool any = false;
        var hi = Highlight is { Visible: true } h && Layers.Contains(h) ? h : null;
        // as on the built map: icons for the items with the fewest spots, within the budget; drawn on top
        var icons = zoom >= IconZoom ? MapItem.WithIcons(Layers.Where(l => l.Visible), l => l.Pins.Count, l => l.Icon, l => l.IconPicked) : new HashSet<Layer>();
        foreach (var layer in Layers.Where(l => l.Visible && l != hi).OrderBy(icons.Contains).Append(hi).OfType<Layer>())
        {
            stamp++;
            var colour = hi != null && layer != hi ? Color.FromArgb(70, layer.Colour) : layer.Colour;
            // zoomed in: the item's icon in its pins (zoomed out they would be a few pixels: plain dots)
            var icon = icons.Contains(layer) ? layer.Icon : "";
            // 0..2 + RandomShape (hollow): made when first needed
            var shapes = new (uint[] Px, int Size)[8];
            shapes[0] = SpritePixels(colour, 0, icon);
            int size = shapes[0].Size, o = size / 2;
            foreach (var (at, _, shape) in layer.Pins)
            {
                var p = ToScreen(at);
                if (p.X < -10 || p.Y < -10 || p.X > W + 10 || p.Y > H + 10) continue;
                int c = ((int)(p.Y + 10) / cell) * gw + (int)(p.X + 10) / cell;
                if (stamps[c] == stamp) continue;
                stamps[c] = stamp;
                if (shapes[shape].Px == null) shapes[shape] = SpritePixels(colour, shape, icon);
                Blend(shapes[shape].Px, size, (int)p.X - o, (int)p.Y - o, W, H);
                any = true;
            }
        }
        if (any)
        {
            if (pinFrame == null || pinFrame.Width != W || pinFrame.Height != H)
            {
                pinFrame?.Dispose();
                pinFrame = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
            }
            var bits = pinFrame.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < H; y++)
                System.Runtime.InteropServices.Marshal.Copy((int[])(object)pinPixels, y * W, bits.Scan0 + y * bits.Stride, W);
            pinFrame.UnlockBits(bits);
            g.CompositingMode = CompositingMode.SourceOver;
            g.DrawImageUnscaled(pinFrame, 0, 0);
        }
        if (ShowLegend) DrawLegend(g);
        if (Hint.Length > 0)
        {
            var hr = new Rectangle(HintLeft + Ui.S(6), Height - Ui.S(22), Width - HintLeft - Ui.S(12), Ui.S(20));
            TextRenderer.DrawText(g, Hint, Font, new Rectangle(hr.X + 1, hr.Y + 1, hr.Width, hr.Height), Color.Black, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, Hint, Font, hr, Color.FromArgb(255, 246, 220), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        if (Notice.Length > 0) DrawNotice(g);
        DrawChips(g);
    }
    void DrawNotice(Graphics g)
    {
        int pad = Ui.S(8);
        var box = new Size(Math.Max(10, Width - 4 * pad), Height);
        var sz = TextRenderer.MeasureText(g, Notice, Font, box, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        var r = new Rectangle((Width - sz.Width) / 2 - pad, (Height - sz.Height) / 2 - pad, sz.Width + 2 * pad, sz.Height + 2 * pad);
        using (var band = new SolidBrush(Color.FromArgb(205, 20, 22, 26))) g.FillRectangle(band, r);
        TextRenderer.DrawText(g, Notice, Font, Rectangle.Inflate(r, -pad, -pad), Color.FromArgb(255, 246, 220), TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    /// <summary>A line of help on the map's bottom-left (the look panel's small map).</summary>
    public string Hint = "";
    /// <summary>Room kept left of the hint (the look panel's 3D card sits there).</summary>
    public int HintLeft;

    /// <summary>What each colour is: the same box as on the built Pip-Boy map, on the map at the same place (it was
    /// stuck to the window's corner - user 2026-12-05), so it moves and zooms with the map.</summary>
    public bool ShowLegend = true;

    void DrawLegend(Graphics g)
    {
        if (map == null) return;
        var icons = MapItem.WithIcons(Layers.Where(l => l.Visible), l => l.Pins.Count, l => l.Icon, l => l.IconPicked);
        var on = Layers.Where(l => l.Visible && l.Pins.Count > 0).Select(l => (l.Name, l.Colour, l.Category, icons.Contains(l) ? l.Icon : "")).ToList();
        if (on.Count == 0) return;
        var state = g.Save();
        g.TranslateTransform(-origin.X * zoom, -origin.Y * zoom);
        g.ScaleTransform(zoom, zoom);
        PipBoyMap.Legend(g, map.Width / 4096f, on, Layers.Any(l => l.Visible && l.Pins.Any(p => (p.Shape & 3) == 2)),
                         Layers.Any(l => l.Visible && l.Pins.Any(p => (p.Shape & WorldSpots.RandomShape) != 0)));
        g.Restore(state);
    }

    uint[] pinPixels = Array.Empty<uint>();
    Bitmap? pinFrame;

    /// <summary>A sprite over the buffer (both premultiplied ARGB), clipped to it.</summary>
    void Blend(uint[] px, int size, int x0, int y0, int W, int H)
    {
        for (int sy = 0; sy < size; sy++)
        {
            int y = y0 + sy;
            if ((uint)y >= (uint)H) continue;
            int row = y * W, srow = sy * size;
            for (int sx = 0; sx < size; sx++)
            {
                int x = x0 + sx;
                if ((uint)x >= (uint)W) continue;
                uint s = px[srow + sx], a = s >> 24;
                if (a == 0) continue;
                ref uint d = ref pinPixels[row + x];
                if (a == 255 || d == 0) { d = s; continue; }
                uint inv = 255 - a;
                uint rb = ((d & 0x00FF00FF) * inv + 0x00800080) >> 8 & 0x00FF00FF;
                uint ag = (((d >> 8) & 0x00FF00FF) * inv + 0x00800080) & 0xFF00FF00;
                d = s + rb + ag;
            }
        }
    }

    readonly Dictionary<(int Argb, int Shape, string Icon), (uint[] Px, int Size)> spritePixels = new();
    /// <summary>From this zoom on, pins show their item's icon.</summary>
    const float IconZoom = 0.45f;

    (uint[] Px, int Size) SpritePixels(Color c, int shape, string icon)
    {
        if (spritePixels.TryGetValue((c.ToArgb(), shape, icon), out var s)) return s;
        var bmp = Sprite(c, shape, icon);
        var bits = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var px = new int[bmp.Width * bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
            System.Runtime.InteropServices.Marshal.Copy(bits.Scan0 + y * bits.Stride, px, y * bmp.Width, bmp.Width);
        bmp.UnlockBits(bits);
        return spritePixels[(c.ToArgb(), shape, icon)] = ((uint[])(object)px, bmp.Width);
    }

    Bitmap Sprite(Color c, int shape, string icon)
    {
        if (sprites.TryGetValue((c.ToArgb(), shape, icon), out var s)) return s;
        return sprites[(c.ToArgb(), shape, icon)] = PinPicture(c, shape, icon);
    }

    /// <summary>A pin as the map draws it (the look panel's "On your map" button shows the item's).</summary>
    public static Bitmap PinPicture(Color c, int shape, string icon)
    {
        Bitmap s;
        float rad = Ui.S(icon.Length > 0 ? 8.5f : 4.5f);
        int size = (int)Math.Ceiling(rad * 2 + Ui.S(3f));
        s = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(s))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(c);
            using var dark = new Pen(Color.FromArgb(c.A, 20, 20, 20), Ui.S(1.2f)); // (faded rows: the outline too)
            Pin(g, fill, dark, size / 2f, size / 2f, rad, shape, icon);
        }
        return s;
    }

    /// <summary>One pin: a dot outside, a square inside a building (at its entrance), a diamond where an event
    /// brings it (an event boss) - shape, not colour, so any glow colour (white too) still reads. The built Pip-Boy
    /// map uses the same marks. A random spawn (shape + <see cref="WorldSpots.RandomShape"/>) is the same shape
    /// hollow: a ring, the map shows through, no icon (user 2026-12-07: "show random spawn spots differently").</summary>
    /// <param name="icon">A <see cref="CatIcons"/> kind drawn inside, in black or white (whichever shows on the colour).</param>
    public static void Pin(Graphics g, Brush fill, Pen outline, float x, float y, float rad, int shape, string icon = "")
    {
        if ((shape & WorldSpots.RandomShape) != 0)
        {
            // the outer edge, the ring in the colour, the inner edge (the hole about half the pin)
            // with an icon: a thinner ring and the icon in the hole, in the item's colour on a dark backing (the
            // icon pins lost their icon as a ring - user 2026-12-07: "display hollow circles when an icon is selected")
            bool withIcon = icon.Length > 0 && fill is SolidBrush;
            using var ring = new GraphicsPath(FillMode.Alternate);
            ring.AddPolygon(Outline(x, y, rad, shape & 3));
            ring.AddPolygon(Outline(x, y, rad * (withIcon ? 0.7f : 0.5f), shape & 3));
            g.FillPath(fill, ring);
            g.DrawPath(outline, ring);
            if (!withIcon) return;
            var rc = ((SolidBrush)fill).Color;
            float si = rad * (shape == 2 ? 0.85f : 1.0f);
            var box = new RectangleF(x - si / 2, y - si / 2, si, si);
            CatIcons.Draw(g, icon, box, Color.FromArgb(rc.A * 3 / 4, 20, 20, 20), 4.2f); // the backing: a wider dark stroke
            CatIcons.Draw(g, icon, box, rc, 2.2f);
            return;
        }
        DrawShape(g, fill, outline, x, y, rad, shape);
        if (icon.Length == 0 || fill is not SolidBrush sb) return;
        var c = sb.Color;
        bool light = c.R * 0.299f + c.G * 0.587f + c.B * 0.114f > 150;
        var ink = Color.FromArgb(c.A, light ? Color.FromArgb(25, 25, 25) : Color.White);
        float s = rad * (shape == 2 ? 1.05f : 1.3f); // a diamond has less room inside
        CatIcons.Draw(g, icon, new RectangleF(x - s / 2, y - s / 2, s, s), ink, 2.6f);
    }

    static void DrawShape(Graphics g, Brush fill, Pen outline, float x, float y, float rad, int shape)
    {
        if (shape == 2)
        {
            float s = rad * 1.35f;
            var pts = new[] { new PointF(x, y - s), new PointF(x + s, y), new PointF(x, y + s), new PointF(x - s, y) };
            g.FillPolygon(fill, pts);
            g.DrawPolygon(outline, pts);
        }
        else if (shape == 1)
        {
            float s = rad * 0.9f;
            g.FillRectangle(fill, x - s, y - s, 2 * s, 2 * s);
            g.DrawRectangle(outline, x - s, y - s, 2 * s, 2 * s);
        }
        else
        {
            g.FillEllipse(fill, x - rad, y - rad, 2 * rad, 2 * rad);
            g.DrawEllipse(outline, x - rad, y - rad, 2 * rad, 2 * rad);
        }
    }

    /// <summary>The shape's outline as points (as <see cref="DrawShape"/> sizes it), for the hollow pins.</summary>
    static PointF[] Outline(float x, float y, float rad, int shape)
    {
        if (shape == 2) { float s = rad * 1.35f; return new[] { new PointF(x, y - s), new PointF(x + s, y), new PointF(x, y + s), new PointF(x - s, y) }; }
        if (shape == 1) { float s = rad * 0.9f; return new[] { new PointF(x - s, y - s), new PointF(x + s, y - s), new PointF(x + s, y + s), new PointF(x - s, y + s) }; }
        return Enumerable.Range(0, 24).Select(i => new PointF(x + rad * MathF.Cos(i * MathF.PI / 12), y + rad * MathF.Sin(i * MathF.PI / 12))).ToArray();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (map == null || Fixed) return;
        var at = ToMap(e.Location);
        float next = Math.Clamp(zoom * (e.Delta > 0 ? 1.25f : 0.8f), 0.08f, 4f);
        origin = new PointF(at.X - e.X / next, at.Y - e.Y / next);
        zoom = next;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (chipHits.LastOrDefault(c => c.R.Contains(e.Location)) is { C: not null } hit)
        {
            if (e.Button == MouseButtons.Left) hit.C.Click?.Invoke(hit.R);
            return;
        }
        if (Fixed) { if (e.Button == MouseButtons.Left) FixedClicked?.Invoke(); return; }
        Focus();
        if (e.Button == MouseButtons.Left) { dragFrom = e.Location; dragOrigin = origin; Cursor = Cursors.SizeAll; }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragFrom = null; Cursor = Fixed ? Cursors.Hand : Cursors.Default; Invalidate(); } // smooth again

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragFrom is Point from)
        {
            origin = new PointF(dragOrigin.X - (e.X - from.X) / zoom, dragOrigin.Y - (e.Y - from.Y) / zoom);
            Invalidate();
            return;
        }
        // over a button: its tip, a hand
        var over = chipHits.LastOrDefault(c => c.R.Contains(e.Location));
        if (over.R != chipHover) { chipHover = over.R; Invalidate(); }
        if (over.C != null)
        {
            Cursor = Cursors.Hand;
            if (over.C.Tip != tipText) { tipText = over.C.Tip; tip.Show(tipText, this, e.X + Ui.S(14), e.Y + Ui.S(14)); }
            return;
        }
        Cursor = Fixed ? Cursors.Hand : Cursors.Default;
        // hover: the pins under the pointer (several items can share a spot)
        var hits = new List<string>();
        PointF? hitAt = null;
        float reach = Ui.S(zoom >= IconZoom ? 10f : 7f);
        foreach (var layer in Layers.Where(l => l.Visible))
            foreach (var (at, note, shape) in layer.Pins)
            {
                var p = ToScreen(at);
                if (Math.Abs(p.X - e.X) > reach || Math.Abs(p.Y - e.Y) > reach) continue;
                hits.Add((shape & 3) == 1 ? Tf("{0} - inside {1} (the point is its entrance)", layer.Name, note) : note.Length > 0 ? layer.Name + " - " + note : layer.Name);
                if ((shape & WorldSpots.RandomShape) != 0) hits[^1] += " - " + (layer.RandomNote.Length > 0 ? layer.RandomNote : Tr("random spawn: often something else"));
                hitAt ??= at;
            }
        string text = "";
        if (hitAt is PointF h)
        {
            var near = Places.Where(x => !x.Region).OrderBy(x => (x.At.X - h.X) * (x.At.X - h.X) + (x.At.Y - h.Y) * (x.At.Y - h.Y)).FirstOrDefault();
            text = string.Join("\n", hits.Distinct().Take(8)) + (near.Name != null ? "\n" + Tf("Near: {0}", near.Name) : "");
        }
        if (text != tipText)
        {
            tipText = text;
            if (text.Length > 0) tip.Show(text, this, e.X + Ui.S(14), e.Y + Ui.S(14)); else tip.Hide(this);
        }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); tipText = ""; tip.Hide(this); if (chipHover != Rectangle.Empty) { chipHover = Rectangle.Empty; Invalidate(); } }

    /// <summary>The game's paper map (the original, not a map changed by a mod), cached as a picture next to the
    /// app's other files until the game's archive changes. Decoding the 4096 px BC7 texture takes a few seconds.</summary>
    public static Bitmap? LoadPaperMap(GameData game)
    {
        var e = game.Find(WorldSpots.MapTexture, "SeventySix - Textures04.ba2");
        if (e == null || GameData.IsOwn(e.Archive)) return null;
        var fi = new FileInfo(e.Archive.FilePath);
        var cache = AppPaths.File($"pipboy-map-{fi.Length}-{fi.LastWriteTimeUtc.Ticks}.jpg");
        if (File.Exists(cache))
            try { using var s = File.OpenRead(cache); return new Bitmap(Image.FromStream(s)); } catch { }
        var img = Dxgi.Decode(e.Archive.ReadTopMip(e), e.Width, e.Height, e.Format);
        var bmp = Bitmaps.FromRgba(img, true);
        try
        {
            foreach (var old in Directory.GetFiles(AppPaths.Data, "pipboy-map-*.jpg")) File.Delete(old);
            var jpg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
            bmp.Save(cache, jpg, p);
        }
        catch { }
        return bmp;
    }
}
