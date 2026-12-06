#if DEVTOOLS
namespace ItemFinder;

/// <summary>Dev (--uicheck): walks a window's controls and reports what a user would see as broken - text that doesn't
/// fit its control, controls cut off by their parent, text with too little contrast, and in dark mode light leftovers.
/// Run at the display scale the app started with (qa.ps1 -Dpi runs it at 150 % too).</summary>
static class UiCheck
{
    /// <summary>Controls looked at so far (the log shows it: a check that sees nothing passes nothing).</summary>
    public static int Seen;

    public static List<string> Inspect(Control root, string where)
    {
        var found = new List<string>();
        Walk(root, where, found);
        return found;
    }

    /// <summary>The checker on a made-up window with one fault of each kind: true when it reports all of them.</summary>
    public static bool SelfCheck()
    {
        using var f = new Form { ClientSize = new Size(300, 200), StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
        var panel = new Panel { Bounds = new Rectangle(0, 0, 200, 100), BackColor = Ui.Dark ? Color.White : Color.FromArgb(240, 240, 240) };
        panel.Controls.Add(new Label { AutoSize = false, Bounds = new Rectangle(0, 0, 40, 18), Text = "A label much too long for its box" });
        panel.Controls.Add(new Button { Bounds = new Rectangle(150, 80, 100, 30), Text = "Cut" });
        panel.Controls.Add(new Label { AutoSize = true, Location = new Point(0, 40), Text = "Faint", ForeColor = Color.FromArgb(225, 225, 225) });
        f.Controls.Add(panel);
        f.Show();
        var r = Inspect(f, "self-check");
        f.Close();
        bool ok = r.Any(x => x.StartsWith("text doesn't fit") && x.Contains("too long")) && r.Any(x => x.StartsWith("cut off") && x.Contains("\"Cut\""))
                  && r.Any(x => x.StartsWith("low contrast") && x.Contains("Faint")) && (!Ui.Dark || r.Any(x => x.StartsWith("light background")));
        Seen = 0;
        return ok;
    }

    static bool Shown(Control c) { for (var p = c; p != null; p = p.Parent) if (!p.Visible) return false; return true; }

    static string Name(Control c) =>
        c.GetType().Name + (c.Name.Length > 0 ? " " + c.Name : "") + (c.Text.Length > 0 ? $" \"{Cut(c.Text)}\"" : "") + $" [{c.Width}]";

    static string Cut(string s) { s = s.Replace("\n", " ").Replace("\r", ""); return s.Length > 50 ? s[..47] + "..." : s; }

    /// <summary>The colour behind a control (transparent ones show their parent's).</summary>
    static Color Back(Control c)
    {
        for (var p = c; p != null; p = p.Parent) if (p.BackColor.A == 255) return p.BackColor;
        return SystemColors.Control;
    }

    static double Lum(Color c)
    {
        static double L(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static void Walk(Control parent, string where, List<string> found)
    {
        foreach (Control c in parent.Controls)
        {
            if (!c.Visible || c.Width <= 0 || c.Height <= 0) continue;
            Seen++;
            string at = $"{where} > {Name(c)}";
            // cut off by its parent (a scrolling parent shows the rest)
            var pr = parent.ClientRectangle;
            if (parent is not ScrollableControl { AutoScroll: true } && c.Dock != DockStyle.Fill
                && (c.Right > pr.Right + 2 || c.Bottom > pr.Bottom + 2) && c.Left < pr.Right && c.Top < pr.Bottom)
                found.Add($"cut off by its parent ({c.Right - pr.Right} px right, {c.Bottom - pr.Bottom} px down): {at}");
            if (c.Text.Length > 0 && c.Enabled && c is Label or ButtonBase)
            {
                // text that doesn't fit: buttons and check boxes on one line (plus their box), labels wrapped to their width
                var pad = c.Padding.Horizontal + (c is CheckBox or RadioButton ? Ui.S(20) : c is Button ? Ui.S(10) : 0);
                // "&&" shows as one "&" where the control reads & as a shortcut mark
                bool marks = c is Label { UseMnemonic: true } || c is ButtonBase { UseMnemonic: true };
                var flags = (marks ? TextFormatFlags.Default : TextFormatFlags.NoPrefix) | (c is Label { AutoSize: false } || c is Label { MaximumSize.Width: > 0 } ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine);
                int w = Math.Max(1, c.ClientSize.Width - pad);
                var need = TextRenderer.MeasureText(c.Text, c.Font, new Size(w, 0), flags);
                bool image = c is ButtonBase { Image: not null } || c is Label { Image: not null };
                if (!image && (need.Width > w + 2 || need.Height > c.ClientSize.Height - c.Padding.Vertical + 2))
                    found.Add($"text doesn't fit ({need.Width}x{need.Height} in {w}x{c.ClientSize.Height - c.Padding.Vertical}): {at}");
                // contrast of the text with what is behind it
                double ratio = Contrast(c.ForeColor, Back(c));
                if (ratio < 3) found.Add($"low contrast {ratio:F1}:1 ({Hex(c.ForeColor)} on {Hex(Back(c))}): {at}");
            }
            // dark mode: a light area left over from the light theme
            if (Ui.Dark && c is not PictureBox && Lum(c.BackColor) > 0.5 && c.BackColor.A == 255)
                found.Add($"light background in dark mode ({Hex(c.BackColor)}): {at}");
            Walk(c, at, found);
        }
    }

    static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
#endif
