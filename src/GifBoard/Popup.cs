using System.Drawing.Drawing2D;
using static Native;

/// The GIF palette: hidden until the hotkey, then shown at the mouse cursor.
sealed class Popup : Form
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GifBoard");
    static readonly string RecentFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GifBoard", "recent.txt");
    const int Thumb = 96;

    readonly TextBox search = new() { Dock = DockStyle.Top, PlaceholderText = "Szukaj…" };
    readonly ListView list = new()
    { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None };
    readonly PictureBox preview = new() { Dock = DockStyle.Right, Width = 170, SizeMode = PictureBoxSizeMode.Zoom };
    readonly ImageList thumbs = new() { ImageSize = new Size(Thumb, Thumb), ColorDepth = ColorDepth.Depth32Bit };
    readonly NotifyIcon tray;
    readonly List<string> recent = new();
    readonly HashSet<string> failed = new();
    List<string> files = new();
    IntPtr target;
    public string Hotkey { get; private set; } = "";

    public Popup(NotifyIcon tray)
    {
        this.tray = tray;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Padding = new Padding(1);
        BackColor = SystemColors.ActiveBorder; // 1 px frame around the borderless window
        Size = new Size(LogicalToDeviceUnits(600), LogicalToDeviceUnits(400));
        list.LargeImageList = thumbs;
        Controls.Add(list);
        Controls.Add(preview);
        Controls.Add(search);

        search.TextChanged += (_, _) => Filter();
        search.KeyDown += OnKey;
        list.KeyDown += OnKey; // Tab can move focus to the grid; Enter/Esc must still work there
        list.SelectedIndexChanged += (_, _) => ShowPreview();
        list.MouseClick += (_, e) =>
        { if (e.Button == MouseButtons.Left && list.GetItemAt(e.X, e.Y) is { } it) { it.Selected = true; Pick(); } };
        Deactivate += (_, _) => Hide();
        // Alt+F4 would destroy the window that owns the hotkey: hide instead
        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };

        // no CreateDirectory here: an unreachable Pictures at logon must not kill startup; Open() creates it
        try { if (File.Exists(RecentFile)) recent.AddRange(File.ReadAllLines(RecentFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // start with empty history
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Win+; / Win+. belong to the emoji panel; avoid Ctrl+Alt+letter (AltGr on Polish layouts).
        if (RegisterHotKey(Handle, 1, MOD_WIN | MOD_SHIFT | MOD_NOREPEAT, 'G')) Hotkey = "Win+Shift+G";
        else if (RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_SHIFT | MOD_ALT | MOD_NOREPEAT, 'G')) Hotkey = "Ctrl+Shift+Alt+G";
    }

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
        Directory.CreateDirectory(Folder);
        files = Directory.EnumerateFiles(Folder, "*.gif",
            // depth cap: a junction pointing at an ancestor would otherwise recurse forever
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 }).ToList();
        if (search.TextLength > 0) search.Text = ""; // TextChanged runs Filter()
        else Filter();
        var p = Cursor.Position;
        PlaceAt(p);
        Show(); // may resize on a monitor with another DPI (WM_DPICHANGED)...
        PlaceAt(p); // ...so clamp again with the final size
        Activate(); // allowed: we are handling our own hotkey
        search.Focus();
    }

    void PlaceAt(Point p)
    {
        var wa = Screen.FromPoint(p).WorkingArea;
        // Max/Min, not Math.Clamp: a popup bigger than the work area must pin to the top-left, not throw
        Location = new Point(Math.Max(wa.Left, Math.Min(p.X, wa.Right - Width)), Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - Height)));
    }

    /// Filename substring match, recently used first, then alphabetical.
    internal static List<string> Order(IEnumerable<string> files, IList<string> recent, string query) => files
        .Where(f => Path.GetFileNameWithoutExtension(f).Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
        .OrderBy(f => recent.IndexOf(f) is var i && i >= 0 ? i : int.MaxValue)
        .ThenBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
        .ToList();

    void Filter()
    {
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            // shortcut: thumbnails decode on the UI thread on first open; move to a background task if big folders lag
            foreach (var f in Order(files, recent, search.Text))
                list.Items.Add(new ListViewItem(Path.GetFileNameWithoutExtension(f), Thumbnail(f)) { Tag = f });
        }
        finally { list.EndUpdate(); } // an unpaired BeginUpdate would blank the grid for good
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
            bmp = new Bitmap(Thumb, Thumb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float s = Math.Min((float)Thumb / img.Width, (float)Thumb / img.Height);
                int w = (int)(img.Width * s), h = (int)(img.Height * s);
                g.DrawImage(img, (Thumb - w) / 2, (Thumb - h) / 2, w, h);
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

    // Only the selected GIF animates (PictureBox animates GIFs natively), so the grid costs no CPU.
    void ShowPreview()
    {
        var old = preview.Image;
        preview.Image = null;
        if (list.SelectedItems.Count == 1)
            try { preview.Image = Image.FromStream(new MemoryStream(File.ReadAllBytes((string)list.SelectedItems[0].Tag!))); }
            catch (Exception) { } // untrusted file, see Thumbnail
        old?.Dispose();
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
}
