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
        using var popup = new Popup(tray);
        _ = popup.Handle; // create the window now so the hotkey registers before first show
        tray.Text = popup.Hotkey == "" ? "GifBoard — skrót zajęty" : $"GifBoard — {popup.Hotkey}";
        if (popup.Hotkey == "")
            tray.ShowBalloonTip(5000, "GifBoard", "Win+Shift+G i Ctrl+Shift+Alt+G są zajęte przez inne aplikacje.", ToolTipIcon.Warning);

        var autostart = new ToolStripMenuItem("Uruchamiaj z Windows") { Checked = Autostart, CheckOnClick = true };
        autostart.CheckedChanged += (_, _) => Autostart = autostart.Checked;
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Otwórz folder z GIF-ami", null,
            (_, _) =>
            {
                Directory.CreateDirectory(Popup.Folder); // explorer opens Documents for a missing path
                System.Diagnostics.Process.Start("explorer.exe", $"\"{Popup.Folder}\"");
            });
        tray.ContextMenuStrip.Items.Add(autostart);
        tray.ContextMenuStrip.Items.Add("Zakończ", null, (_, _) => Application.Exit());

        Application.Run();
        return 0;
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
        bool ok =
            Popup.Order(files, new List<string>(), "").SequenceEqual(new[] { a, b, cat }) &&
            Popup.Order(files, new List<string> { cat, b }, "").SequenceEqual(new[] { cat, b, a }) &&
            Popup.Order(files, new List<string>(), " CA ").SequenceEqual(new[] { cat }) &&
            payload.GetFileDropList() is [var p] && p == a &&
            payload.TryGetData<MemoryStream>("Preferred DropEffect", out var m) && m!.ToArray().SequenceEqual(BitConverter.GetBytes(1)) &&
            !payload.GetDataPresent(DataFormats.Dib) && !payload.GetDataPresent("PNG");
        return ok ? 0 : 1;
    }
}
