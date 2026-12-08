using static ItemFinder.Loc;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ItemFinder;

/// <summary>The Pip-Boy paper map with the picks' spots painted on, as a game texture (replaces
/// textures\interface\pip-boy\papermap_city_d.dds - proven in game 2026-12-05: the game shows this file).
/// BC1 (8 MB for 4096 px, the original is BC7) with one mip, like the original.</summary>
static class PipBoyMap
{
    /// <param name="path">Where it goes: the game's paper map (replaced), or a UniMap page (UniMap.TexturePath).</param>
    public static TextureOut Make(Bitmap paper, List<MapItem> items, string? path = null)
    {
        using var bmp = Paint(paper, items);
        return new TextureOut(path ?? WorldSpots.MapTexture, bmp.Width, bmp.Height, 71, new List<byte[]> { Bc1(bmp) });
    }

    /// <summary>The map with the dots and the legend.</summary>
    public static Bitmap Paint(Bitmap paper, List<MapItem> items)
    {
        var bmp = new Bitmap(paper.Width, paper.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.DrawImage(paper, 0, 0, paper.Width, paper.Height);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float k = paper.Width / 4096f;
            // dot size in map pixels: at the Pip-Boy's closest zoom one map pixel is about one screen pixel
            // an item with an icon: a bigger pin with its category's icon (bobblehead, magazine...); mass items (plants,
            // junk) plain dots, drawn first so the icon pins stay on top
            float r = 7f * k, ri = 12f * k;
            using var dark = new Pen(Color.FromArgb(20, 20, 20), 2.2f * k);
            var icons = MapItem.WithIcons(items, i => i.Pins.Count, i => i.Icon, i => i.IconPicked);
            string IconOf(MapItem i) => icons.Contains(i) ? i.Icon : "";
            foreach (var it in items.OrderBy(icons.Contains))
            {
                using var fill = new SolidBrush(it.Colour);
                foreach (var p in it.Pins.OrderBy(s => !s.Maybe)) // sure pins on top of random ones
                {
                    var (u, v) = WorldSpots.ToMap(p.X, p.Y);
                    MapView.Pin(g, fill, dark, u * paper.Width, v * paper.Height, icons.Contains(it) ? ri : r, WorldSpots.Shape(p), IconOf(it));
                }
            }
            // on top: many picks (all plants) have spots even under the banner, and the legend must stay readable
            Legend(g, k, items.Select(i => (i.Name, i.Colour, i.Category, IconOf(i))).ToList(), items.Any(i => i.Pins.Any(p => p.Event >= 0)),
                   items.Any(i => i.Pins.Any(p => p.Maybe)));
        }
        return bmp;
    }

    /// <summary>What each colour is, on the paper's bottom-left (the "America!" banner and Vault-Tec sign - artwork,
    /// almost no spots there). One row per item while they fit (2 columns), else one row per colour with the names
    /// joined; past that "+N more colours".</summary>
    public static void Legend(Graphics g, float k, List<(string Name, Color Colour, string Category, string Icon)> items, bool events = false, bool random = false)
    {
        if (items.Count == 0) return;
        var box = new RectangleF(190 * k, 3290 * k, 1340 * k, 620 * k);
        float pad = 22 * k, rowH = 40 * k, head = 52 * k, foot = (1 + (events ? 1 : 0) + (random ? 1 : 0)) * 44 * k;
        int perCol = (int)((box.Height - 2 * pad - head - foot) / rowH), cap = perCol * 2;
        // rows: (colour, text, inside-square sample)
        var rows = new List<(Color C, string T, string Icon)>();
        var ordered = items.OrderBy(i => i.Colour.GetHue()).ThenBy(i => i.Colour.GetBrightness()).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (ordered.Count <= cap) rows.AddRange(ordered.Select(i => (i.Colour, i.Name, i.Icon)));
        else
        {
            var byColour = ordered.GroupBy(i => i.Colour.ToArgb()).ToList();
            foreach (var c in byColour.Take(byColour.Count <= cap ? cap : cap - 1))
                // per category: "Plants (all) (120)" says more than the first few of 120 names
                rows.Add((c.First().Colour, string.Join(", ", c.GroupBy(i => i.Category).OrderByDescending(x => x.Count())
                    .Select(x => x.Count() == 1 ? x.First().Name : Tf("{0} ({1:N0})", Loc.Name(x.Key), x.Count()))),
                    c.Select(i => i.Icon).Distinct().Count() == 1 ? c.First().Icon : ""));
            if (byColour.Count > cap) rows.Add((Color.Empty, Tf("+{0} more colours", byColour.Count - (cap - 1)), ""));
        }
        // only as big as its rows: one column (narrower) while they fit in one
        int shownRows = Math.Min(rows.Count, perCol);
        box.Height = 2 * pad + head + shownRows * rowH + foot;
        if (rows.Count <= perCol) box.Width = 900 * k;
        using var bg = new SolidBrush(Color.FromArgb(232, 28, 24, 19));
        using var edge = new Pen(Color.FromArgb(205, 190, 150), 3 * k);
        using var path = new GraphicsPath();
        float rr = 18 * k;
        path.AddArc(box.X, box.Y, 2 * rr, 2 * rr, 180, 90);
        path.AddArc(box.Right - 2 * rr, box.Y, 2 * rr, 2 * rr, 270, 90);
        path.AddArc(box.Right - 2 * rr, box.Bottom - 2 * rr, 2 * rr, 2 * rr, 0, 90);
        path.AddArc(box.X, box.Bottom - 2 * rr, 2 * rr, 2 * rr, 90, 90);
        path.CloseFigure();
        g.FillPath(bg, path);
        g.DrawPath(edge, path);
        using var cream = new SolidBrush(Color.FromArgb(240, 230, 200));
        using var muted = new SolidBrush(Color.FromArgb(185, 175, 150));
        using var titleFont = new Font(Loc.FontName, 30 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var font = new Font(Loc.FontName, 25 * k, GraphicsUnit.Pixel);
        using var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(Tr("ESP Maker - what the dots are"), titleFont, cream, new RectangleF(box.X + pad, box.Y + pad, box.Width - 2 * pad, head), fmt);
        using var dark = new Pen(Color.FromArgb(20, 20, 20), 2.2f * k);
        float colW = (box.Width - 2 * pad) / (rows.Count > perCol ? 2 : 1), r = 13 * k;
        for (int i = 0; i < rows.Count; i++)
        {
            float x = box.X + pad + (i / perCol) * colW, y = box.Y + pad + head + (i % perCol) * rowH;
            var (c, text, icon) = rows[i];
            if (c != Color.Empty)
            {
                using var fill = new SolidBrush(c);
                MapView.Pin(g, fill, dark, x + r + 2 * k, y + rowH / 2, icon.Length > 0 ? r : 9 * k, 0, icon);
            }
            g.DrawString(text, font, c == Color.Empty ? muted : cream, new RectangleF(x + 2 * r + 12 * k, y, colW - 2 * r - 24 * k, rowH), fmt);
        }
        // the shapes
        float fy = box.Bottom - pad - foot, lineH = 44 * k;
        var shapes = new List<(int Shape, string Text)> { (1, Tr("Square = inside a building (marked at its entrance)")) };
        if (events) shapes.Add((2, Tr("Diamond = only during an event (the event's place)")));
        if (random) shapes.Add((WorldSpots.RandomShape, Tr("Ring = random spawn: often something else there")));
        using var sample = new SolidBrush(Color.FromArgb(240, 230, 200));
        foreach (var (shape, text) in shapes)
        {
            MapView.Pin(g, sample, dark, box.X + pad + r + 2 * k, fy + lineH / 2, r, shape);
            g.DrawString(text, font, muted, new RectangleF(box.X + pad + 2 * r + 12 * k, fy, box.Width - 2 * pad - 2 * r - 12 * k, lineH), fmt);
            fy += lineH;
        }
    }

    /// <summary>BC1 (DXT1, 4 colours) compression: per 4x4 block the two end colours along the block's main colour
    /// direction, then the nearest of the 4 palette colours per pixel.</summary>
    public static byte[] Bc1(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height, bw = w / 4, bh = h / 4;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new byte[data.Stride * h];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
        int stride = data.Stride;
        bmp.UnlockBits(data);
        var outp = new byte[bw * bh * 8];
        Parallel.For(0, bh, by =>
        {
            Span<float> c = stackalloc float[48];
            Span<int> pal = stackalloc int[12];
            for (int bx = 0; bx < bw; bx++)
            {
                float mr = 0, mg = 0, mb = 0;
                for (int i = 0; i < 16; i++)
                {
                    int o = (by * 4 + i / 4) * stride + (bx * 4 + i % 4) * 4;
                    c[i * 3] = px[o + 2]; c[i * 3 + 1] = px[o + 1]; c[i * 3 + 2] = px[o];
                    mr += c[i * 3]; mg += c[i * 3 + 1]; mb += c[i * 3 + 2];
                }
                mr /= 16; mg /= 16; mb /= 16;
                // main direction: covariance, a few power iterations
                float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                for (int i = 0; i < 16; i++)
                {
                    float r = c[i * 3] - mr, g = c[i * 3 + 1] - mg, b = c[i * 3 + 2] - mb;
                    xx += r * r; xy += r * g; xz += r * b; yy += g * g; yz += g * b; zz += b * b;
                }
                float ar = 1, ag = 1, ab = 1;
                for (int it = 0; it < 4; it++)
                {
                    float nr = xx * ar + xy * ag + xz * ab, ng = xy * ar + yy * ag + yz * ab, nb = xz * ar + yz * ag + zz * ab;
                    float len = MathF.Sqrt(nr * nr + ng * ng + nb * nb);
                    if (len < 1e-6f) { ar = ag = ab = 0; break; }
                    ar = nr / len; ag = ng / len; ab = nb / len;
                }
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = 0; i < 16; i++)
                {
                    float t = (c[i * 3] - mr) * ar + (c[i * 3 + 1] - mg) * ag + (c[i * 3 + 2] - mb) * ab;
                    if (t < lo) lo = t;
                    if (t > hi) hi = t;
                }
                int c0 = To565(mr + ar * hi, mg + ag * hi, mb + ab * hi), c1 = To565(mr + ar * lo, mg + ag * lo, mb + ab * lo);
                if (c0 < c1) (c0, c1) = (c1, c0);
                uint idx = 0;
                if (c0 != c1)
                {
                    Expand(c0, pal, 0); Expand(c1, pal, 3);
                    for (int k = 0; k < 3; k++) { pal[6 + k] = (2 * pal[k] + pal[3 + k]) / 3; pal[9 + k] = (pal[k] + 2 * pal[3 + k]) / 3; }
                    for (int i = 0; i < 16; i++)
                    {
                        int best = 0; float bd = float.MaxValue;
                        for (int p = 0; p < 4; p++)
                        {
                            float dr = c[i * 3] - pal[p * 3], dg = c[i * 3 + 1] - pal[p * 3 + 1], db = c[i * 3 + 2] - pal[p * 3 + 2];
                            float d = dr * dr + dg * dg + db * db;
                            if (d < bd) { bd = d; best = p; }
                        }
                        idx |= (uint)best << (2 * i);
                    }
                }
                int at = (by * bw + bx) * 8;
                outp[at] = (byte)c0; outp[at + 1] = (byte)(c0 >> 8); outp[at + 2] = (byte)c1; outp[at + 3] = (byte)(c1 >> 8);
                BitConverter.TryWriteBytes(outp.AsSpan(at + 4, 4), idx);
            }
        });
        return outp;
    }

    static int To565(float r, float g, float b)
    {
        int R = Math.Clamp((int)MathF.Round(r * 31 / 255f), 0, 31), G = Math.Clamp((int)MathF.Round(g * 63 / 255f), 0, 63), B = Math.Clamp((int)MathF.Round(b * 31 / 255f), 0, 31);
        return (R << 11) | (G << 5) | B;
    }

    static void Expand(int c, Span<int> pal, int at)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        pal[at] = (r << 3) | (r >> 2); pal[at + 1] = (g << 2) | (g >> 4); pal[at + 2] = (b << 3) | (b >> 2);
    }
}
