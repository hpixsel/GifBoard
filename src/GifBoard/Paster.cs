using System.Runtime.InteropServices;
using static Native;

static class Paster
{
    // Payload proven in M0 (spike/README.md): file drop + "copy" effect, animated in Signal and Teams.
    // No CF_DIB/PNG on purpose: a static bitmap lets apps paste frame 0 instead of the file.
    public static DataObject Payload(string gif)
    {
        var d = new DataObject();
        d.SetFileDropList(new System.Collections.Specialized.StringCollection { gif });
        d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // DROPEFFECT_COPY
        d.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0 }));
        return d;
    }

    /// Puts the GIF on the clipboard, returns focus to <paramref name="target"/> and sends Ctrl+V.
    /// Returns an error to show the user, or null on success. On failure the GIF stays on the clipboard.
    /// <paramref name="hide"/> runs after focus is handed back: hiding first drops our foreground right
    /// and Windows may then refuse SetForegroundWindow.
    public static string? Paste(string gif, IntPtr target, Action hide)
    {
        try { Clipboard.SetDataObject(Payload(gif), copy: true, retryTimes: 10, retryDelay: 50); }
        catch (ExternalException) { hide(); return "Schowek jest zajęty przez inną aplikację. Spróbuj ponownie."; }
        uint seq = GetClipboardSequenceNumber();
        // closes the gap between SetDataObject and reading seq: someone could have replaced it already
        const string changed = "Schowek zmienił się w trakcie — wybierz GIF ponownie.";
        try { if (Clipboard.GetFileDropList() is not [var onClip] || onClip != gif) { hide(); return changed; } }
        catch (ExternalException) { hide(); return changed; } // another app holds the clipboard right now
        // shortcut: a replacement between SendInput and the target reading the clipboard can't be detected; inherent to Ctrl+V injection

        const string manual = "GIF jest w schowku — wklej go Ctrl+V.";
        if (target != IntPtr.Zero) SetForegroundWindow(target);
        hide();
        if (target == IntPtr.Zero || !WaitFor(() => GetForegroundWindow() == target, 300)) return manual;
        // a modifier still held would turn Ctrl+V into Ctrl+Shift+V (paste as plain text) etc.
        if (!WaitFor(() => !new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0), 1000))
            return manual;
        if (GetForegroundWindow() != target) return manual;
        // a clipboard manager or another app replaced the GIF meanwhile: don't paste their content
        if (GetClipboardSequenceNumber() != seq) return changed;

        var keys = new[] { Key(0x11, false), Key(0x56, false), Key(0x56, true), Key(0x11, true) };
        // fails silently into elevated (admin) windows: UIPI blocks injection, so the GIF waits on the clipboard
        return SendInput((uint)keys.Length, keys, Marshal.SizeOf<INPUT>()) == keys.Length ? null : manual;
    }

    static bool WaitFor(Func<bool> ok, int ms)
    {
        for (int t = 0; t < ms; t += 10) { if (ok()) return true; Thread.Sleep(10); }
        return ok();
    }
}
