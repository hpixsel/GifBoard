using static Native;

/// "Press the new shortcut" dialog. Returns the combination in Mods/Key; the caller registers it.
sealed class HotkeyDialog : Form
{
    public uint Mods { get; private set; }
    public uint Key { get; private set; }
    readonly Label combo = new() { Dock = DockStyle.Top, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
    readonly Label hint = new() { Dock = DockStyle.Top, TextAlign = ContentAlignment.TopCenter, UseMnemonic = false };
    readonly Button save = new() { Text = "Zapisz", Enabled = false, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat };
    readonly Button cancel = new() { Text = "Anuluj", DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat };

    public HotkeyDialog(string current)
    {
        Text = "GifBoard — skrót klawiszowy";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        KeyPreview = true;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(LogicalToDeviceUnits(380), LogicalToDeviceUnits(190));
        Padding = new Padding(LogicalToDeviceUnits(16));

        var title = new Label { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(28), Text = "Naciśnij nową kombinację klawiszy", ForeColor = Theme.Muted };
        combo.Height = LogicalToDeviceUnits(52);
        combo.Font = new Font("Segoe UI Semibold", 16f);
        combo.Text = current;
        hint.Height = LogicalToDeviceUnits(40);
        hint.ForeColor = Theme.Muted;
        hint.Font = new Font("Segoe UI", 8.5f);
        hint.Text = "Użyj Ctrl, Alt, Shift lub Win + klawisza.";
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = LogicalToDeviceUnits(36) };
        foreach (var b in new[] { cancel, save })
        {
            b.AutoSize = true;
            b.FlatAppearance.BorderColor = Theme.Hover;
            b.BackColor = Theme.Surface;
            buttons.Controls.Add(b);
        }
        Controls.Add(hint);
        Controls.Add(combo);
        Controls.Add(title);
        Controls.Add(buttons);
        AcceptButton = null; // Enter must be capturable as a key, not "click Save"
        CancelButton = null; // same for Esc: a bare Esc is rejected below, so it can't become a shortcut
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
    }

    // ProcessCmdKey sees Tab/arrows/Enter too, which KeyDown would hand to the buttons
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;
        bool win = (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
        uint mods = (keyData.HasFlag(Keys.Control) ? MOD_CONTROL : 0) | (keyData.HasFlag(Keys.Alt) ? MOD_ALT : 0)
                  | (keyData.HasFlag(Keys.Shift) ? MOD_SHIFT : 0) | (win ? MOD_WIN : 0);
        if (mods == 0 && key == Keys.Escape || mods == MOD_ALT && key == Keys.F4) { DialogResult = DialogResult.Cancel; return true; }
        if (mods == 0 && key == Keys.Enter && save.Enabled) { DialogResult = DialogResult.OK; return true; }
        var (ok, message) = Check(mods, (uint)key);
        combo.Text = Settings.HotkeyText(mods, (uint)key);
        hint.Text = message;
        hint.ForeColor = ok ? Theme.Muted : Theme.Accent2;
        save.Enabled = ok;
        if (ok) { Mods = mods; Key = (uint)key; }
        return true;
    }

    /// Rules for a usable global shortcut. Internal for --selftest.
    internal static (bool ok, string message) Check(uint mods, uint vk)
    {
        if ((Keys)vk is Keys.None or Keys.ProcessKey or Keys.Packet) return (false, "Tego klawisza nie da się użyć.");
        if (mods == 0 || mods == MOD_SHIFT) return (false, "Dodaj Ctrl, Alt lub Win — samą literą nie da się pisać.");
        bool letterOrDigit = vk is >= 'A' and <= 'Z' or >= '0' and <= '9';
        // Ctrl+letter is every app's own shortcut (Ctrl+V is even what GifBoard sends to paste), Alt+letter opens menus
        if ((mods == MOD_CONTROL || mods == MOD_ALT) && letterOrDigit)
            return (false, "Ten skrót zabrałby skrót innym programom (np. Ctrl+V). Dodaj Shift lub Win.");
        // AltGr is Ctrl+Alt: Ctrl+Alt(+Shift) with a printing key types ą, Ś (Polish), { @ € (German) — only F-keys and the like are safe
        if ((mods & (MOD_CONTROL | MOD_ALT)) == (MOD_CONTROL | MOD_ALT) && (mods & MOD_WIN) == 0
            && vk is >= 'A' and <= 'Z' or >= '0' and <= '9' or >= 0xBA and <= 0xE2)
            return (false, "Ctrl+Alt+znak to AltGr — zablokowałby pisanie ą, ś, @ itp. Użyj Win lub klawisza F.");
        return (true, "Kliknij Zapisz, aby ustawić ten skrót.");
    }
}
