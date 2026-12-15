using System.Text.Json;
using static Native;

/// User settings in %LOCALAPPDATA%\GifBoard\settings.json. Best-effort: a missing or broken file means defaults.
sealed class Settings
{
    public static readonly string DefaultFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GifBoard");
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GifBoard", "settings.json");

    public List<string> Folders { get; set; } = new();
    public List<string> Favourites { get; set; } = new();
    public uint HotkeyMods { get; set; } = MOD_WIN | MOD_SHIFT;
    public uint HotkeyKey { get; set; } = 'G';

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { s = new(); }
        // valid JSON may still say "Folders": null
        s.Favourites = (s.Favourites ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.Folders = (s.Folders ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (s.Folders.Count == 0) s.Folders.Add(DefaultFolder);
        // a hand-edited bare letter would be swallowed system-wide
        if (!HotkeyDialog.Check(s.HotkeyMods, s.HotkeyKey).ok) (s.HotkeyMods, s.HotkeyKey) = (MOD_WIN | MOD_SHIFT, 'G');
        return s;
    }

    /// Returns false when the file could not be written (the change still applies until exit).
    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // write-then-rename, so a crash mid-write can't leave a truncated file that loads as defaults
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// "Win+Shift+G" style label for a RegisterHotKey combination.
    public static string HotkeyText(uint mods, uint vk)
    {
        var parts = new List<string>();
        if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((mods & MOD_WIN) != 0) parts.Add("Win");
        if ((mods & MOD_ALT) != 0) parts.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
        var key = (Keys)vk;
        parts.Add(key switch
        {
            >= Keys.D0 and <= Keys.D9 => ((char)vk).ToString(),
            Keys.OemSemicolon => ";", Keys.Oemcomma => ",", Keys.OemPeriod => ".", Keys.OemMinus => "-", Keys.Oemplus => "=",
            _ => key.ToString(),
        });
        return string.Join("+", parts);
    }
}
