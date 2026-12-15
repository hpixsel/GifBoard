using System.Drawing.Drawing2D;
using static Native;

/// The GIF palette: hidden until the hotkey, then shown at the text caret (or the mouse cursor).
sealed class Popup : Form
{
    static readonly string RecentFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GifBoard", "recent.txt");

    public static void OpenFolder(string folder)
    {
        // explorer opens Documents for a missing path; a missing drive can't be created, explorer then says so itself
        try { Directory.CreateDirectory(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        System.Diagnostics.Process.Start("explorer.exe", [folder]); // ArgumentList: "D:\" quoted by hand would escape its own quote
    }

    const int HotkeyId = 1;
    readonly Settings settings;

    // Device-pixel metrics and pixel-sized fonts, rebuilt by ApplyMetrics() for the monitor's DPI.
    // AutoScaleMode.None: we size everything ourselves, so WinForms must not scale on top of it.
    int thumb, imageH, tileW, tileH, gap, metricsDpi;
    Font small = null!, bold = null!, icons = null!;
    readonly Panel header = new() { Dock = DockStyle.Top };
    readonly TextBox search = new() { BorderStyle = BorderStyle.None, PlaceholderText = "Szukaj GIF-ów…" };
    readonly Grid list = new() { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None };
    readonly Label empty = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Visible = false, UseMnemonic = false };
    readonly Panel grid = new() { Dock = DockStyle.Fill };
    readonly Panel side = new() { Dock = DockStyle.Right };
    readonly GifView preview = new() { Dock = DockStyle.Fill };
    readonly Panel caption = new() { Dock = DockStyle.Bottom };
    readonly Panel footer = new() { Dock = DockStyle.Bottom };
    readonly ImageList thumbs = new() { ColorDepth = ColorDepth.Depth32Bit };
    readonly NotifyIcon tray;
    readonly List<string> recent = new();
    readonly HashSet<string> failed = new();
    List<string> files = new();
    string captionName = "", captionInfo = "";
    int hot = -1;
    ListViewItem? pressed;
    IntPtr target;
    public string Hotkey { get; private set; } = "";

    public Popup(NotifyIcon tray, Settings settings)
    {
        this.tray = tray;
        this.settings = settings;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        AutoScaleMode = AutoScaleMode.None;

        header.Paint += PaintHeader;
        header.Resize += (_, _) => LayoutSearch();
        header.Controls.Add(search);
        search.BackColor = Theme.Surface;
        search.ForeColor = Theme.Text;

        list.BackColor = Theme.Bg;
        list.ForeColor = Theme.Text;
        list.LargeImageList = thumbs;
        list.DrawItem += DrawTile;
        list.HandleCreated += (_, _) =>
        {
            SetWindowTheme(list.Handle, "DarkMode_Explorer", null); // dark scrollbar
            SetIconSpacing();
        };
        list.Scrolled += () => SetHot(HitTile(list.PointToClient(Cursor.Position))?.Index ?? -1);
        empty.ForeColor = Theme.Muted;
        empty.BackColor = Theme.Bg;
        grid.Controls.Add(list);
        grid.Controls.Add(empty);

        caption.Paint += PaintCaption;
        side.Controls.Add(preview);
        side.Controls.Add(caption);

        footer.Paint += PaintFooter;
        ApplyMetrics();

        // dock order: last added docks first
        Controls.Add(grid);
        Controls.Add(side);
        Controls.Add(footer);
        Controls.Add(header);

        search.TextChanged += (_, _) => Filter();
        search.KeyDown += OnKey;
        list.KeyDown += OnKey; // Tab can move focus to the grid; Enter/Esc must still work there
        list.SelectedIndexChanged += (_, _) => { ShowPreview(); list.Invalidate(); };
        // MouseUp + our own hit test: MouseClick only fires on the native icon/label rects, not the whole painted tile
        // pick only when press and release hit the same tile (WinForms can synthesize a MouseUp after a missed release)
        list.MouseDown += (_, e) => pressed = e.Button == MouseButtons.Left ? HitTile(e.Location) : null;
        list.MouseUp += (_, e) =>
        {
            var it = e.Button == MouseButtons.Left ? HitTile(e.Location) : null;
            if (it != null && it == pressed) { it.Selected = true; Pick(); }
            pressed = null;
            if (e.Button == MouseButtons.Right && HitTile(e.Location) is { } fav) { ToggleFavourite(fav); search.Focus(); }
        };
        list.MouseMove += (_, e) => SetHot(HitTile(e.Location)?.Index ?? -1);
        list.MouseLeave += (_, _) => SetHot(-1);
        empty.Click += (_, _) => { if (files.Count == 0) { Hide(); OpenFolder(EmptyFolder); } };
        Deactivate += (_, _) => Hide();
        // Alt+F4 would destroy the window that owns the hotkey: hide instead
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };

        // no CreateDirectory here: an unreachable Pictures at logon must not kill startup; Open() creates it
        try { if (File.Exists(RecentFile)) recent.AddRange(File.ReadAllLines(RecentFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // start with empty history
    }

    int Dev(int logical) => LogicalToDeviceUnits(logical);

    Font Px(string family, float pt) => new(family, pt * DeviceDpi / 72f, GraphicsUnit.Pixel);

    /// Sizes everything for the current monitor DPI. Runs at start and whenever the popup changes monitor.
    void ApplyMetrics()
    {
        foreach (var f in new[] { small, bold, icons }) f?.Dispose();
        small = Px("Segoe UI", 8.5f);
        bold = Px("Segoe UI Semibold", 10f);
        icons = Theme.Icons(11f * DeviceDpi / 72f);
        Font = Px("Segoe UI", 9.5f);
        search.Font = Px("Segoe UI", 11f);

        metricsDpi = DeviceDpi;
        Size = new Size(Dev(700), Dev(450));
        // ImageList images are taller than the thumbnail (transparent strip at the bottom) so the native
        // item bounds grow to cover the whole painted tile: scrolling, EnsureVisible and hit-testing then match it.
        // ImageList caps images at 256 px, so thumbnails stop growing past ~230% scale (110 * 223 / 96 = 255).
        int capped = Math.Min(DeviceDpi, 223);
        thumb = 96 * capped / 96; imageH = 110 * capped / 96;
        tileW = Math.Max(Dev(116), thumb + Dev(20)); gap = Dev(4);
        // native LargeIcon cell, measured: icon rect = image + 4, then 1 px, then a label of font height + 2
        tileH = imageH + 4 + 1 + Font.Height + 2;
        thumbs.Images.Clear(); // old-DPI thumbnails; Filter() rebuilds them
        failed.Clear();
        thumbs.ImageSize = new Size(thumb, imageH);
        SetIconSpacing();

        header.Height = Dev(64);
        grid.Padding = new Padding(Dev(10), 0, Dev(4), 0);
        side.Width = Dev(240);
        side.Padding = new Padding(Dev(6), Dev(2), Dev(16), Dev(4));
        caption.Height = Dev(56);
        footer.Height = Dev(40);
        LayoutSearch();
    }

    void SetIconSpacing()
    {
        // row pitch = tile + gap between rows
        if (list.IsHandleCreated) SendMessage(list.Handle, LVM_SETICONSPACING, IntPtr.Zero, (IntPtr)(((tileH + Dev(8)) << 16) | tileW));
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyMetrics();
        Filter();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } // CS_DROPSHADOW
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // the constructor measured with the logon DPI; the real window can differ (scale changed without sign-out)
        if (DeviceDpi != metricsDpi) ApplyMetrics();
        // Windows 11: rounded corners and a subtle border on the borderless window (ignored on Windows 10)
        int round = DWMWCP_ROUND, border = ColorTranslator.ToWin32(Theme.Hover);
        DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        // the saved shortcut, else a fallback that is rarely taken. Check() rejects it as AltGr+Shift+letter in general,
        // but AltGr+Shift+G types nothing on Polish and most layouts, so it is safe as a hard-coded fallback
        if (!TrySetHotkey(settings.HotkeyMods, settings.HotkeyKey))
            TrySetHotkey(MOD_CONTROL | MOD_SHIFT | MOD_ALT, 'G');
    }

    /// Registers the global shortcut, replacing the current one; on failure the current one stays.
    public bool TrySetHotkey(uint mods, uint vk)
    {
        UnregisterHotKey(Handle, HotkeyId);
        if (RegisterHotKey(Handle, HotkeyId, mods | MOD_NOREPEAT, vk))
        {
            (hotkeyMods, hotkeyVk) = (mods, vk);
            Hotkey = Settings.HotkeyText(mods, vk);
            return true;
        }
        ResumeHotkey(); // restore the old one
        return false;
    }

    /// While the hotkey dialog is open, so pressing the current shortcut reaches the dialog instead of opening the palette.
    public void SuspendHotkey() => UnregisterHotKey(Handle, HotkeyId);

    /// Re-registers the current shortcut; if another app took it meanwhile, Hotkey becomes "" so the tray says so.
    public void ResumeHotkey()
    {
        if (Hotkey != "" && !RegisterHotKey(Handle, HotkeyId, hotkeyMods | MOD_NOREPEAT, hotkeyVk)) Hotkey = "";
    }

    uint hotkeyMods, hotkeyVk;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) Open();
        base.WndProc(ref m);
    }

    void Open()
    {
        if (Visible) { Hide(); return; }
        target = GetForegroundWindow();
        // rescan on every open (milliseconds): no watcher to miss folder moves or a deleted root
        // only the default folder is (re)created; a user-added folder on a missing drive is just skipped
        if (settings.Folders.Contains(Settings.DefaultFolder, StringComparer.OrdinalIgnoreCase))
            try { Directory.CreateDirectory(Settings.DefaultFolder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // offline redirected Pictures
        files = Scan(settings.Folders);
        if (search.TextLength > 0) search.Text = ""; // TextChanged runs Filter()
        else Filter();
        // under the text caret like Win+. does; the mouse cursor when the app exposes no caret
        var anchor = CaretRect(target) ?? new Rectangle(Cursor.Position, Size.Empty);
        PlaceAt(anchor);
        Show(); // may resize on a monitor with another DPI (WM_DPICHANGED)...
        PlaceAt(anchor); // ...so place again with the final size
        Activate(); // allowed: we are handling our own hotkey
        search.Focus();
    }

    /// All GIFs in the given folders (missing folders skipped, overlapping folders counted once).
    internal static List<string> Scan(IEnumerable<string> folders) => folders
        .SelectMany(d =>
        {
            // one folder vanishing mid-scan (unplugged drive, dropped share) must not hide the others
            try
            {
                return Directory.Exists(d) ? Directory.EnumerateFiles(d, "*.gif",
                    // depth cap: a junction pointing at an ancestor would otherwise recurse forever
                    new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 }).ToList() : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        })
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// Below the anchor, or above it when there is no room below; always inside the anchor's work area.
    void PlaceAt(Rectangle anchor)
    {
        var wa = Screen.FromRectangle(anchor).WorkingArea;
        int gapY = anchor.Height > 0 ? Dev(6) : 0;
        int y = anchor.Bottom + gapY;
        if (y + Height > wa.Bottom && anchor.Top - gapY - Height >= wa.Top) y = anchor.Top - gapY - Height;
        // Max/Min, not Math.Clamp: a popup bigger than the work area must pin to the top-left, not throw
        Location = new Point(Math.Max(wa.Left, Math.Min(anchor.X, wa.Right - Width)), Math.Max(wa.Top, Math.Min(y, wa.Bottom - Height)));
    }

    /// Filename substring match; favourites first, then recently used, then alphabetical.
    internal static List<string> Order(IEnumerable<string> files, IList<string> recent, ICollection<string> favourites, string query) => files
        .Where(f => Path.GetFileNameWithoutExtension(f).Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
        .OrderBy(f => favourites.Contains(f, StringComparer.OrdinalIgnoreCase) ? 0 : 1)
        .ThenBy(f => recent.IndexOf(f) is var i && i >= 0 ? i : int.MaxValue)
        .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// The folder the empty state names and opens: the first one that exists (a removed drive is no use).
    string EmptyFolder => settings.Folders.FirstOrDefault(Directory.Exists) ?? settings.Folders[0];

    void ToggleFavourite(ListViewItem it)
    {
        var f = (string)it.Tag!;
        if (settings.Favourites.RemoveAll(x => x.Equals(f, StringComparison.OrdinalIgnoreCase)) == 0) settings.Favourites.Add(f);
        if (!settings.Save()) tray.ShowBalloonTip(3000, "GifBoard", "Nie udało się zapisać ulubionych.", ToolTipIcon.Warning);
        // keep the list order stable while the popup is open (no jump under the mouse); it re-sorts on next open
        list.Invalidate();
    }

    void Filter()
    {
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            // shortcut: thumbnails decode on the UI thread on first open; move to a background task if big folders lag
            foreach (var f in Order(files, recent, settings.Favourites, search.Text))
                list.Items.Add(new ListViewItem(Path.GetFileNameWithoutExtension(f), Thumbnail(f)) { Tag = f });
        }
        finally { list.EndUpdate(); } // an unpaired BeginUpdate would blank the grid for good
        SetHot(-1);
        empty.Text = files.Count == 0
            ? $"Nie masz jeszcze GIF-ów\n\nWrzuć pliki .gif do folderu\n{EmptyFolder}\n\nKliknij tutaj, aby go otworzyć"
            : $"Nic nie pasuje do „{search.Text.Trim()}”";
        empty.Cursor = files.Count == 0 ? Cursors.Hand : Cursors.Default;
        // a local flag, not empty.Visible: that reads false while the popup itself is hidden
        bool none = list.Items.Count == 0;
        empty.Visible = none;
        list.Visible = !none;
        LayoutSearch(); // the match count's width changed
        header.Invalidate();
        Select(0);
        if (list.Items.Count == 0) ShowPreview(); // no match: clear the old preview
    }

    /// Returns the ImageList key; keyed by path + mtime so an edited GIF gets a fresh thumbnail.
    // shortcut: stale keys of edited/deleted GIFs stay cached until exit; evict on rescan if libraries churn a lot
    string Thumbnail(string f)
    {
        string key = f;
        Bitmap? bmp = null;
        try
        {
            key = $"{f}|{File.GetLastWriteTimeUtc(f).Ticks}"; // throws on e.g. a dropped network share
            if (thumbs.Images.ContainsKey(key) || failed.Contains(key)) return key;
            using var fs = File.OpenRead(f); // stream, not FromFile: FromFile keeps the GIF locked
            using var img = Image.FromStream(fs);
            // "cover" crop into a square, then cut rounded corners with an anti-aliased texture fill
            using var square = new Bitmap(thumb, thumb);
            using (var g = Graphics.FromImage(square))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float s = Math.Max((float)thumb / img.Width, (float)thumb / img.Height);
                float w = img.Width * s, h = img.Height * s;
                g.DrawImage(img, (thumb - w) / 2, (thumb - h) / 2, w, h);
            }
            bmp = new Bitmap(thumb, imageH); // thumbnail on top, transparent strip below (see ApplyMetrics)
            using (var g = Graphics.FromImage(bmp))
            using (var path = Theme.Round(new RectangleF(0, 0, thumb, thumb), Dev(10)))
            using (var tex = new TextureBrush(square))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(tex, path);
            }
            thumbs.Images.Add(key, bmp); // ImageList keeps bmp as its original: don't dispose it
        }
        // untrusted file: GDI+ reports bad images as ArgumentException, OutOfMemoryException or ExternalException
        catch (Exception) { bmp?.Dispose(); failed.Add(key); } // don't re-decode a bad file on every keystroke
        return key;
    }

    void Select(int i)
    {
        if (list.Items.Count == 0) return;
        var it = list.Items[Math.Clamp(i, 0, list.Items.Count - 1)];
        it.Selected = it.Focused = true;
        it.EnsureVisible();
    }

    /// The painted tile: exactly the native item cell, minus a horizontal gap.
    Rectangle TileRect(ListViewItem it)
    {
        var icon = it.GetBounds(ItemBoundsPortion.Icon);
        return new Rectangle(icon.X + icon.Width / 2 - tileW / 2 + gap, icon.Y, tileW - 2 * gap, tileH);
    }

    ListViewItem? HitTile(Point p) =>
        list.GetItemAt(p.X, p.Y) is { } it && TileRect(it).Contains(p) ? it
        : list.Items.Cast<ListViewItem>().FirstOrDefault(i => TileRect(i).Contains(p));

    void SetHot(int i)
    {
        if (i == hot) return;
        hot = i;
        list.Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        list.Invalidate(); // whole grid: our tiles can extend past the item bounds ListView would invalidate
    }

    // Only the selected GIF animates (in the preview), so the grid costs no CPU.
    void ShowPreview()
    {
        var old = preview.Image;
        preview.Image = null;
        captionName = captionInfo = "";
        if (list.SelectedItems.Count == 1)
        {
            var f = (string)list.SelectedItems[0].Tag!;
            captionName = Path.GetFileNameWithoutExtension(f);
            try
            {
                var bytes = File.ReadAllBytes(f);
                var img = Image.FromStream(new MemoryStream(bytes));
                preview.Image = img;
                // subfolder relative to the library folder the file came from
                var root = settings.Folders.FirstOrDefault(d => f.StartsWith(Path.TrimEndingDirectorySeparator(d).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                var rel = root == null ? null : Path.GetDirectoryName(Path.GetRelativePath(root, f));
                if (settings.Folders.Count > 1 && root != null) rel = Path.Combine(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) is { Length: > 0 } n ? n : root, rel ?? ""); // D:\ has no name
                var size = bytes.Length < 1048576 ? $"{Math.Max(1, bytes.Length / 1024)} KB" : $"{bytes.Length / 1048576.0:0.0} MB";
                captionInfo = $"{img.Width}×{img.Height} · {size}" + (string.IsNullOrEmpty(rel) ? "" : $" · {rel}");
            }
            catch (Exception) { captionInfo = "Nie da się odczytać tego pliku"; } // untrusted file, see Thumbnail
        }
        old?.Dispose();
        caption.Invalidate();
    }

    string CountText() => search.TextLength > 0 ? $"{list.Items.Count} / {files.Count} GIF" : $"{files.Count} GIF";
    int CountWidth() => TextRenderer.MeasureText(CountText(), small, Size.Empty, TextFormatFlags.NoPadding).Width;

    void LayoutSearch()
    {
        var pill = Pill();
        int left = pill.X + Dev(40), right = pill.Right - Dev(16) - CountWidth() - Dev(12);
        search.SetBounds(left, pill.Y + (pill.Height - search.Height) / 2, Math.Max(0, right - left), search.Height);
    }

    Rectangle Pill() => new(Dev(16), Dev(14), header.Width - Dev(32), header.Height - Dev(22));

    void PaintHeader(object? s, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var pill = Pill();
        using (var p = Theme.Round(pill, pill.Height / 2f)) using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
        // search glyph
        TextRenderer.DrawText(g, "", icons, new Rectangle(pill.X + Dev(12), pill.Y, Dev(24), pill.Height), Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        int cw = CountWidth();
        TextRenderer.DrawText(g, CountText(), small, new Rectangle(pill.Right - Dev(16) - cw, pill.Y, cw, pill.Height), Theme.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
    }

    void PaintCaption(object? s, PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = new Rectangle(Dev(2), Dev(10), caption.Width - Dev(4), Dev(22));
        TextRenderer.DrawText(g, captionName, bold, r, Theme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        r.Offset(0, Dev(22));
        TextRenderer.DrawText(g, captionInfo, small, r, Theme.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    void PaintFooter(object? s, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var line = new Pen(Theme.Surface)) g.DrawLine(line, 0, 0, footer.Width, 0);
        int x = Dev(16), h = Dev(20), y = (footer.Height - h) / 2;
        Theme.KeyHint(g, small, ref x, y, h, "↑↓←→", "wybierz", Dev(5));
        Theme.KeyHint(g, small, ref x, y, h, "Enter", "wklej", Dev(5));
        Theme.KeyHint(g, small, ref x, y, h, "Esc", "zamknij", Dev(5));
        Theme.KeyHint(g, small, ref x, y, h, "Ctrl+D", "ulubiony", Dev(5));
        // brand mark on the right: gradient dot + name
        var name = "GifBoard";
        var ns = TextRenderer.MeasureText(g, name, bold, Size.Empty, TextFormatFlags.NoPadding);
        int nx = footer.Width - Dev(16) - ns.Width;
        TextRenderer.DrawText(g, name, bold, new Rectangle(nx, 0, ns.Width, footer.Height), Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        var dot = new RectangleF(nx - Dev(16), footer.Height / 2f - Dev(5), Dev(10), Dev(10));
        using var brush = Theme.Accent(dot);
        g.FillEllipse(brush, dot);
    }

    void DrawTile(object? s, DrawListViewItemEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var tile = TileRect(e.Item);
        bool sel = e.Item.Selected, isHot = e.ItemIndex == hot;
        float radius = Dev(12);
        if (sel || isHot)
            using (var p = Theme.Round(tile, radius)) using (var b = new SolidBrush(sel ? Theme.Hover : Theme.Surface)) g.FillPath(b, p);

        var tr = new Rectangle(tile.X + (tile.Width - thumb) / 2, tile.Y + Dev(6), thumb, thumb);
        int idx = thumbs.Images.IndexOfKey(e.Item.ImageKey);
        if (idx >= 0) thumbs.Draw(g, tr.Location, idx);
        else // unreadable file
        {
            using (var p = Theme.Round(tr, Dev(10))) using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
            TextRenderer.DrawText(g, "", icons, tr, Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        if (settings.Favourites.Contains((string)e.Item.Tag!, StringComparer.OrdinalIgnoreCase)) // star badge in the thumbnail's top-right corner
        {
            int d = Dev(22);
            var badge = new Rectangle(tr.Right - d - Dev(4), tr.Y + Dev(4), d, d);
            using (var b = new SolidBrush(Color.FromArgb(200, Theme.Bg))) g.FillEllipse(b, badge);
            TextRenderer.DrawText(g, "", icons, badge, Color.FromArgb(0xFA, 0xCC, 0x15), // FavoriteStarFill
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        var lr = new Rectangle(tile.X + Dev(6), tr.Bottom + Dev(6), tile.Width - Dev(12), tile.Bottom - tr.Bottom - Dev(6));
        TextRenderer.DrawText(g, e.Item.Text, small, lr, sel ? Theme.Text : Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

        if (sel)
        {
            using var p = Theme.Round(tile, radius);
            using var b = Theme.Accent(tile);
            using var pen = new Pen(b, Dev(2));
            g.DrawPath(pen, p);
        }
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        int i = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : 0;
        int y0 = list.Items.Count > 0 ? list.Items[0].Position.Y : 0;
        int cols = Math.Max(1, list.Items.Cast<ListViewItem>().TakeWhile(it => it.Position.Y == y0).Count());
        switch (e.KeyCode)
        {
            case Keys.Left: Select(i - 1); break;
            case Keys.Right: Select(i + 1); break;
            case Keys.Up: Select(i - cols); break;
            case Keys.Down: Select(i + cols); break;
            case Keys.Enter: Pick(); break;
            case Keys.Escape: Hide(); break;
            case Keys.D when e.Control && list.SelectedItems.Count == 1: ToggleFavourite(list.SelectedItems[0]); break;
            default: return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    void Pick()
    {
        // !Visible: a queued second Enter arrives after the paste hid us; don't paste twice
        if (!Visible || list.SelectedItems.Count != 1) return;
        var f = (string)list.SelectedItems[0].Tag!;
        if (!File.Exists(f)) { Hide(); tray.ShowBalloonTip(3000, "GifBoard", "Ten plik zniknął z folderu.", ToolTipIcon.Warning); return; }
        recent.Remove(f);
        recent.Insert(0, f);
        if (recent.Count > 50) recent.RemoveAt(50);
        try { Directory.CreateDirectory(Path.GetDirectoryName(RecentFile)!); File.WriteAllLines(RecentFile, recent); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // ordering is a nicety; never block the paste
        if (Paster.Paste(f, target, Hide) is { } msg) tray.ShowBalloonTip(3000, "GifBoard", msg, ToolTipIcon.Info);
    }

    /// Owner-drawn, double-buffered ListView: we paint the tiles, the control keeps layout, scrolling and hit-testing.
    sealed class Grid : ListView
    {
        public event Action? Scrolled;
        public Grid() { DoubleBuffered = true; OwnerDraw = true; }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // the wheel moves tiles under a still mouse: let the popup recompute the hover highlight
            if (m.Msg is 0x0115 or 0x020A) Scrolled?.Invoke(); // WM_VSCROLL, WM_MOUSEWHEEL
        }
    }
}
