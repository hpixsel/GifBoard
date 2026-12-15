using Microsoft.Win32;

static class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--selftest"]) return SelfTest();
        using var mutex = new Mutex(true, @"Local\GifBoard", out bool first);
        if (!first) return 0; // already running

        ApplicationConfiguration.Initialize();
        using var icon = new Icon(typeof(Program).Assembly.GetManifestResourceStream("GifBoard.app.ico")!, SystemInformation.SmallIconSize);
        using var tray = new NotifyIcon { Icon = icon, Visible = true };
        // a tray app must not die on one bad file or API hiccup: report and keep running
        Application.ThreadException += (_, e) => tray.ShowBalloonTip(5000, "GifBoard — błąd", e.Exception.Message, ToolTipIcon.Error);
        var settings = Settings.Load();
        using var popup = new Popup(tray, settings);
        _ = popup.Handle; // create the window now so the hotkey registers before first show
        void UpdateTooltip() => tray.Text = popup.Hotkey == "" ? "GifBoard — skrót zajęty" : $"GifBoard — {popup.Hotkey}";
        UpdateTooltip();
        var wanted = Settings.HotkeyText(settings.HotkeyMods, settings.HotkeyKey);
        if (popup.Hotkey != wanted)
            tray.ShowBalloonTip(5000, "GifBoard", popup.Hotkey == ""
                ? $"{wanted} i {Settings.HotkeyText(Native.MOD_CONTROL | Native.MOD_SHIFT | Native.MOD_ALT, 'G')} są zajęte przez inne aplikacje. Ustaw inny skrót w menu."
                : $"{wanted} jest zajęty — używam {popup.Hotkey}.", ToolTipIcon.Warning);

        var autostart = new ToolStripMenuItem("Uruchamiaj z Windows") { Checked = Autostart, CheckOnClick = true };
        autostart.CheckedChanged += (_, _) => Autostart = autostart.Checked;
        var folders = new ToolStripMenuItem("Foldery z GIF-ami");
        folders.DropDownOpening += (_, _) => BuildFolderMenu(folders, settings, tray);
        BuildFolderMenu(folders, settings, tray); // the submenu needs items to show its arrow
        var hotkey = new ToolStripMenuItem("Zmień skrót klawiszowy…", null, (sender, _) =>
        {
            using var dlg = new HotkeyDialog(popup.Hotkey);
            popup.SuspendHotkey();
            var item = (ToolStripItem)sender!;
            item.Enabled = false; // the tray menu still works under a modal dialog: no second dialog
            bool picked;
            try { picked = dlg.ShowDialog() == DialogResult.OK; } finally { item.Enabled = true; }
            if (!picked || !popup.TrySetHotkey(dlg.Mods, dlg.Key))
            {
                if (picked) tray.ShowBalloonTip(4000, "GifBoard", $"{Settings.HotkeyText(dlg.Mods, dlg.Key)} jest zajęty przez inną aplikację.", ToolTipIcon.Warning);
                else popup.ResumeHotkey();
                UpdateTooltip();
                return;
            }
            (settings.HotkeyMods, settings.HotkeyKey) = (dlg.Mods, dlg.Key);
            if (!settings.Save()) tray.ShowBalloonTip(3000, "GifBoard", "Nie udało się zapisać ustawień.", ToolTipIcon.Warning);
            UpdateTooltip();
        });
        tray.ContextMenuStrip = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new Theme.MenuColors()),
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 9.5f),
        };
        tray.ContextMenuStrip.Items.Add(folders);
        tray.ContextMenuStrip.Items.Add(hotkey);
        tray.ContextMenuStrip.Items.Add(autostart);
        tray.ContextMenuStrip.Items.Add(new ToolStripSeparator());
        tray.ContextMenuStrip.Items.Add("Zakończ", null, (_, _) => Application.Exit());

        Application.Run();
        return 0;
    }

    /// Submenu: one entry per folder (open / remove), then "add folder".
    static void BuildFolderMenu(ToolStripMenuItem menu, Settings settings, NotifyIcon tray)
    {
        menu.DropDownItems.Clear();
        foreach (var dir in settings.Folders.ToList())
        {
            var item = new ToolStripMenuItem(dir) { ForeColor = Theme.Text };
            item.DropDownItems.Add("Otwórz", null, (_, _) => Popup.OpenFolder(dir));
            var remove = item.DropDownItems.Add("Usuń z GifBoard (pliki zostają)", null, (_, _) =>
            {
                settings.Folders.Remove(dir);
                if (!settings.Save()) tray.ShowBalloonTip(3000, "GifBoard", "Nie udało się zapisać ustawień.", ToolTipIcon.Warning);
            });
            remove.Enabled = settings.Folders.Count > 1; // the palette needs at least one folder
            foreach (ToolStripItem sub in item.DropDownItems) sub.ForeColor = Theme.Text;
            menu.DropDownItems.Add(item);
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(new ToolStripMenuItem("Dodaj folder…", null, (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "Folder z GIF-ami", UseDescriptionForTitle = true };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            if (settings.Folders.Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase)) return;
            settings.Folders.Add(dlg.SelectedPath);
            if (!settings.Save()) tray.ShowBalloonTip(3000, "GifBoard", "Nie udało się zapisać ustawień.", ToolTipIcon.Warning);
        }) { ForeColor = Theme.Text });
    }

    static bool Autostart
    {
        get => Registry.CurrentUser.OpenSubKey(RunKey)?.GetValue("GifBoard") != null;
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("GifBoard", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("GifBoard", throwOnMissingValue: false);
        }
    }

    // `GifBoard.exe --selftest` -> exit code 0 = pass. Does not touch the real clipboard.
    static int SelfTest()
    {
        string a = @"C:\g\a.gif", b = @"C:\g\b.gif", cat = @"C:\g\sub\Cat.gif";
        string[] files = { b, cat, a };
        var payload = Paster.Payload(a);
        var none = new List<string>();
        bool ok =
            Popup.Order(files, none, none, "").SequenceEqual(new[] { a, b, cat }) &&
            Popup.Order(files, new List<string> { cat, b }, none, "").SequenceEqual(new[] { cat, b, a }) &&
            Popup.Order(files, none, none, " CA ").SequenceEqual(new[] { cat }) &&
            // favourites beat recent, recent beats alphabetical
            Popup.Order(files, new List<string> { cat }, new List<string> { b }, "").SequenceEqual(new[] { b, cat, a }) &&
            HotkeyDialog.Check(Native.MOD_WIN | Native.MOD_SHIFT, 'G').ok &&
            !HotkeyDialog.Check(Native.MOD_CONTROL | Native.MOD_ALT, 'G').ok && // AltGr
            HotkeyDialog.Check(Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.F9).ok &&
            !HotkeyDialog.Check(Native.MOD_SHIFT, 'G').ok &&
            !HotkeyDialog.Check(Native.MOD_CONTROL, 'V').ok &&
            !HotkeyDialog.Check(Native.MOD_CONTROL | Native.MOD_ALT, '7').ok && // AltGr+7 = { on German // GifBoard's own paste
            !HotkeyDialog.Check(Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT, 'S').ok && // AltGr+Shift = Ś
            Popup.Order(files, none, new List<string> { b.ToUpperInvariant() }, "")[0] == b &&
            Popup.Scan(new[] { @"Q:\no\such\folder" }).Count == 0 &&
            Settings.HotkeyText(Native.MOD_WIN | Native.MOD_SHIFT, 'G') == "Win+Shift+G" &&
            payload.GetFileDropList() is [var p] && p == a &&
            payload.TryGetData<MemoryStream>("Preferred DropEffect", out var m) && m!.ToArray().SequenceEqual(BitConverter.GetBytes(1)) &&
            !payload.GetDataPresent(DataFormats.Dib) && !payload.GetDataPresent("PNG");
        return ok ? 0 : 1;
    }
}
