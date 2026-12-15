using System.Drawing.Drawing2D;

/// Animated GIF on a rounded card. Replaces PictureBox to get anti-aliased rounded corners.
sealed class GifView : Control
{
    Image? image;

    public GifView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false); // never take focus from the search box (like PictureBox)
        TabStop = false;
        // stop the shared animation timer from ticking for us while the popup is hidden
        VisibleChanged += (_, _) => Animate(Visible);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Image? Image
    {
        get => image;
        set { Animate(false); image = value; Animate(Visible); Invalidate(); }
    }

    void Animate(bool on)
    {
        if (image == null || !ImageAnimator.CanAnimate(image)) return;
        if (on) ImageAnimator.Animate(image, OnFrame); else ImageAnimator.StopAnimate(image, OnFrame);
    }

    // called on the animator's timer thread; the handle can die between the check and the post (exit)
    void OnFrame(object? s, EventArgs e)
    {
        try { if (!IsDisposed && IsHandleCreated) BeginInvoke(Invalidate); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Animate(false);
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var card = new Rectangle(0, 0, Width - 1, Height - 1);
        float radius = LogicalToDeviceUnits(12);
        using (var p = Theme.Round(card, radius)) using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
        if (image == null) return;

        ImageAnimator.UpdateFrames(image);
        float s = Math.Min((float)card.Width / image.Width, (float)card.Height / image.Height);
        var r = new RectangleF(card.X + (card.Width - image.Width * s) / 2, card.Y + (card.Height - image.Height * s) / 2,
            image.Width * s, image.Height * s);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.DrawImage(image, r);
        // mask the corners with the background, anti-aliased (SetClip would leave jagged edges)
        using var inner = Theme.Round(RectangleF.Intersect(r, card), radius);
        using var mask = new GraphicsPath { FillMode = FillMode.Alternate };
        mask.AddRectangle(r);
        mask.AddPath(inner, false);
        using var surface = new SolidBrush(Theme.Surface);
        g.FillPath(surface, mask);
        // the mask may cover the card's own corners when the GIF fills it: restore the background there
        using var cardPath = Theme.Round(card, radius);
        using var outside = new GraphicsPath { FillMode = FillMode.Alternate };
        outside.AddRectangle(card);
        outside.AddPath(cardPath, false);
        using var bg = new SolidBrush(Theme.Bg);
        g.FillPath(bg, outside);
    }
}
