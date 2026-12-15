// M0 spike: which clipboard payload pastes a GIF *animated* into Teams / Signal / Discord / Slack?
//   ClipSpike dump                        list formats currently on the clipboard
//   ClipSpike put <variant> <gif> [--paste]  put a payload; --paste = 3 s countdown, then Ctrl+V
// Variants: hdrop, hdrop-bare, hdrop+png, html, hdrop+html
using System.Runtime.InteropServices;
using System.Text;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "dump") { Dump(); return 0; }
        if (args.Length >= 3 && args[0] == "put")
        {
            var gif = Path.GetFullPath(args[2]);
            if (!File.Exists(gif)) { Console.Error.WriteLine($"no file: {gif}"); return 1; }
            var data = Build(args[1], gif);
            if (data == null) { Console.Error.WriteLine($"unknown variant: {args[1]}"); return 1; }
            Clipboard.SetDataObject(data, copy: true); // copy:true flushes, so the payload survives our exit
            Console.WriteLine($"clipboard <- {args[1]}: {gif}");
            if (args.Contains("--paste")) CountdownAndPaste();
            return 0;
        }
        Console.WriteLine("usage: ClipSpike dump | ClipSpike put <hdrop|hdrop-bare|hdrop+png|html|hdrop+html> <file.gif> [--paste]");
        return 2;
    }

    static DataObject? Build(string variant, string gif)
    {
        var d = new DataObject();
        bool hdrop = variant.StartsWith("hdrop");
        if (hdrop) d.SetFileDropList(new System.Collections.Specialized.StringCollection { gif });
        if (hdrop && variant != "hdrop-bare")
            d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1))); // DROPEFFECT_COPY
        if (variant.EndsWith("html")) d.SetData("HTML Format", new MemoryStream(CfHtml(
            $"<img src=\"data:image/gif;base64,{Convert.ToBase64String(File.ReadAllBytes(gif))}\">")));
        if (variant == "hdrop+png") // negative control: adds a static first frame
        {
            using var img = Image.FromFile(gif);
            d.SetImage(new Bitmap(img));
            var png = new MemoryStream(); img.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            d.SetData("PNG", png);
        }
        if (!hdrop && !variant.EndsWith("html") && variant != "hdrop+png") return null;
        // keep test pastes out of Win+V history and cloud sync
        d.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0 }));
        return d;
    }

    // CF_HTML: ASCII header with byte offsets, then UTF-8 body
    static byte[] CfHtml(string fragment)
    {
        const string hdr = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        string pre = "<html><body><!--StartFragment-->", post = "<!--EndFragment--></body></html>";
        int h = string.Format(hdr, 0, 0, 0, 0).Length;
        int sf = h + Encoding.UTF8.GetByteCount(pre), ef = sf + Encoding.UTF8.GetByteCount(fragment);
        int end = ef + Encoding.UTF8.GetByteCount(post);
        return Encoding.UTF8.GetBytes(string.Format(hdr, h, end, sf, ef) + pre + fragment + post);
    }

    static void CountdownAndPaste()
    {
        for (int i = 3; i > 0; i--) { Console.WriteLine($"focus the chat box... {i}"); Thread.Sleep(1000); }
        ushort ctrl = 0x11, v = 0x56;
        var inputs = new[] { Key(ctrl, false), Key(v, false), Key(v, true), Key(ctrl, true) };
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        Console.WriteLine(sent == inputs.Length ? "Ctrl+V sent" : $"SendInput failed ({Marshal.GetLastWin32Error()}) - elevated target?");
    }

    static void Dump()
    {
        for (int i = 0; !OpenClipboard(IntPtr.Zero); i++)
        {
            if (i == 10) { Console.Error.WriteLine("clipboard locked by another app"); return; }
            Thread.Sleep(50);
        }
        try
        {
            for (uint f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
            {
                var name = new StringBuilder(256);
                string n = GetClipboardFormatName(f, name, name.Capacity) > 0 ? name.ToString() : Std(f);
                // CF_BITMAP, CF_PALETTE, CF_ENHMETAFILE are GDI handles, not HGLOBALs
                bool gdi = f is 2 or 9 or 14;
                IntPtr hData = gdi ? IntPtr.Zero : GetClipboardData(f);
                string size = hData == IntPtr.Zero ? "" : $"{GlobalSize(hData)} B";
                Console.WriteLine($"{f,6}  {n,-45} {size}");
                if (f == 15 && hData != IntPtr.Zero) // CF_HDROP: list paths
                    for (uint k = 0, c = DragQueryFile(hData, 0xFFFFFFFF, null, 0); k < c; k++)
                    {
                        var p = new StringBuilder(1024); DragQueryFile(hData, k, p, p.Capacity);
                        Console.WriteLine($"          -> {p}");
                    }
                if (n == "HTML Format" && hData != IntPtr.Zero)
                {
                    var ptr = GlobalLock(hData);
                    var s = Marshal.PtrToStringUTF8(ptr) ?? ""; GlobalUnlock(hData);
                    int at = s.IndexOf("<!--StartFragment-->");
                    var frag = at >= 0 ? s[at..] : s;
                    Console.WriteLine($"          -> {frag[..Math.Min(300, frag.Length)].ReplaceLineEndings(" ")}");
                }
            }
        }
        finally { CloseClipboard(); }
    }

    static string Std(uint f) => f switch
    {
        1 => "CF_TEXT", 2 => "CF_BITMAP", 3 => "CF_METAFILEPICT", 7 => "CF_OEMTEXT", 8 => "CF_DIB",
        9 => "CF_PALETTE", 13 => "CF_UNICODETEXT", 14 => "CF_ENHMETAFILE", 15 => "CF_HDROP",
        16 => "CF_LOCALE", 17 => "CF_DIBV5", _ => $"#{f}"
    };

    static INPUT Key(ushort vk, bool up) => new()
    { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } } };

    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
    // union sized by MOUSEINPUT (the largest member) so Marshal.SizeOf<INPUT> matches Win32 (40 B on x64)
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClipboardFormatName(uint f, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint f);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr h, uint i, StringBuilder? sb, int max);
}
