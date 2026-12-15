using System.Drawing.Drawing2D;

/// Dark palette taken from the app icon (violet -> pink gradient).
static class Theme
{
    public static readonly Color
        Bg = Color.FromArgb(0x1B, 0x1A, 0x21),
        Surface = Color.FromArgb(0x26, 0x24, 0x2E),
        Hover = Color.FromArgb(0x32, 0x2F, 0x3C),
        Text = Color.FromArgb(0xEE, 0xEC, 0xF4),
        Muted = Color.FromArgb(0x9A, 0x96, 0xAA),
        Accent1 = Color.FromArgb(0x7C, 0x3A, 0xED),
        Accent2 = Color.FromArgb(0xEC, 0x48, 0x99);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static LinearGradientBrush Accent(RectangleF r) => new(r, Accent1, Accent2, LinearGradientMode.ForwardDiagonal);

    /// Icon font in pixels: Segoe Fluent Icons on Windows 11, MDL2 Assets (same code points) as fallback.
    public static Font Icons(float px)
    {
        foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            try { return new Font(new FontFamily(name), px, GraphicsUnit.Pixel); } catch (ArgumentException) { }
        return new Font(FontFamily.GenericSansSerif, px, GraphicsUnit.Pixel);
    }

    /// Draws a key cap like [Enter] followed by a muted label; advances x.
    public static void KeyHint(Graphics g, Font font, ref int x, int y, int h, string key, string label, int pad)
    {
        var ks = TextRenderer.MeasureText(g, key, font, Size.Empty, TextFormatFlags.NoPadding);
        var cap = new Rectangle(x, y, ks.Width + pad * 2, h);
        using (var p = Round(cap, pad)) using (var b = new SolidBrush(Hover)) g.FillPath(b, p);
        TextRenderer.DrawText(g, key, font, cap, Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        x = cap.Right + pad;
        var ls = TextRenderer.MeasureText(g, label, font, Size.Empty, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, label, font, new Rectangle(x, y, ls.Width, h), Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        x += ls.Width + pad * 3;
    }

    /// Tray menu colors.
    public sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => Hover;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color CheckBackground => Accent1;
        public override Color CheckSelectedBackground => Accent1;
        public override Color CheckPressedBackground => Accent1;
        public override Color SeparatorDark => Hover;
        public override Color SeparatorLight => Surface;
    }
}
