using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace AlvisHome;

/// <summary>A área de transferência do Windows, pelas chamadas diretas: funciona em qualquer linha, sem depender da janela.</summary>
public sealed unsafe class SystemClipboard : IClipboard
{
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint CreateWindowExW(uint more, string kind, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint window);
    [DllImport("kernel32.dll")] static extern nint GlobalAlloc(uint how, nuint size);
    [DllImport("kernel32.dll")] static extern nint GlobalFree(nint data);
    [DllImport("kernel32.dll")] static extern byte* GlobalLock(nint data);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint data);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(nint drop, uint which, char* into, uint size);

    const uint Letters = 13, Dib = 8, Drop = 15;
    static readonly uint png = RegisterClipboardFormatW("PNG"), effect = RegisterClipboardFormatW("Preferred DropEffect"),
        ignore = RegisterClipboardFormatW("Clipboard Viewer Ignore"), exclude = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), cloud = RegisterClipboardFormatW("CanUploadToCloudClipboard"), history = RegisterClipboardFormatW("CanIncludeInClipboardHistory");

    public long Version => GetClipboardSequenceNumber();

    /// <summary>Outro programa pode estar com ela aberta por um instante.</summary>
    static T? With<T>(Func<T?> use)
    {
        // Só quem tem uma janela pode escrever.
        nint window = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, -3, 0, 0, 0);
        try
        {
            for (int tries = 0; !OpenClipboard(window); tries++) { if (tries == 20) return default; Thread.Sleep(15); }
            try { return use(); } finally { CloseClipboard(); }
        }
        finally { DestroyWindow(window); }
    }

    static byte[]? Bytes(uint format)
    {
        nint data = IsClipboardFormatAvailable(format) ? GetClipboardData(format) : 0; byte* at = data == 0 ? null : GlobalLock(data);
        if (at == null) return null;
        try { return new ReadOnlySpan<byte>(at, (int)Math.Min(GlobalSize(data), 256 << 20)).ToArray(); } finally { GlobalUnlock(data); }
    }

    public Clip? Read() => With(() =>
    {
        bool secret = IsClipboardFormatAvailable(ignore) || IsClipboardFormatAvailable(exclude) || Bytes(history) is [0, 0, 0, 0, ..];
        if (IsClipboardFormatAvailable(Drop) && GetClipboardData(Drop) is not 0 and var drop)
        {
            var files = new string[DragQueryFileW(drop, uint.MaxValue, null, 0)];
            for (uint i = 0; i < files.Length; i++) { var name = new char[DragQueryFileW(drop, i, null, 0) + 1]; fixed (char* at = name) DragQueryFileW(drop, i, at, (uint)name.Length); files[i] = new(name, 0, name.Length - 1); }
            if (files.Length > 0) return new Clip(Files: files) { Secret = secret };
        }
        string text = "";
        if (Bytes(Letters) is { } letters) { text = Encoding.Unicode.GetString(letters, 0, letters.Length & ~1); if (text.IndexOf('\0') is >= 0 and var end) text = text[..end]; }
        // Planilhas e editores põem também uma foto do texto. O texto vale mais.
        if (text != "") return new Clip(text) { Secret = secret };
        byte[]? image = Bytes(png);
        if (!Clip.IsPng(image)) image = Bytes(Dib) is { } raw ? FromDib(raw) : null;
        return new Clip(Image: image) { Secret = secret };
    });

    public bool Write(Clip clip) => With<object>(() =>
    {
        if (!EmptyClipboard()) return null;
        bool good = true;
        void Put(uint format, ReadOnlySpan<byte> data)
        {
            nint made = GlobalAlloc(2, (nuint)Math.Max(1, data.Length)); byte* at = made == 0 ? null : GlobalLock(made);
            if (at == null) { good = false; return; }
            data.CopyTo(new(at, data.Length)); GlobalUnlock(made);
            if (SetClipboardData(format, made) == 0) { GlobalFree(made); good = false; }
        }
        if (clip.Files is { Length: > 0 } files)
        {
            // Um cabeçalho de 20 bytes, os caminhos separados por zero e outro zero no fim.
            var names = Encoding.Unicode.GetBytes(string.Concat(files.Select(f => f + "\0")) + "\0"); var drop = new byte[20 + names.Length];
            (drop[0], drop[16]) = (20, 1); names.CopyTo(drop, 20);
            Put(Drop, drop); Put(effect, [1, 0, 0, 0]);
        }
        // O Windows usa as duas marcas de fim de linha, e o Mac, uma.
        if (clip.Text != "") Put(Letters, Encoding.Unicode.GetBytes(clip.Text.ReplaceLineEndings("\r\n") + "\0"));
        if (clip.Image is { } image && ToDib(image) is { } plain) { Put(png, image); Put(Dib, plain); }
        // Uma senha também não entra no histórico nem na nuvem do Windows daqui.
        if (clip.Secret) { Put(exclude, [1]); Put(history, new byte[4]); Put(cloud, new byte[4]); }
        return good ? "" : null;
    }) is not null;

    /// <summary>A imagem que quase todo programa do Windows entrega, sem o cabeçalho de arquivo.</summary>
    static byte[]? FromDib(byte[] raw)
    {
        try
        {
            if (raw.Length < 40) return null;
            int head = BitConverter.ToInt32(raw), bits = BitConverter.ToInt16(raw, 14), kind = BitConverter.ToInt32(raw, 16), used = BitConverter.ToInt32(raw, 32);
            int start = 14 + head + (head == 40 && kind == 3 ? 12 : head == 40 && kind == 6 ? 16 : 0) + 4 * (used is > 0 and <= 256 ? used : bits <= 8 ? 1 << bits : 0);
            var file = new byte[14 + raw.Length]; (file[0], file[1]) = ((byte)'B', (byte)'M');
            BitConverter.TryWriteBytes(file.AsSpan(2), file.Length); BitConverter.TryWriteBytes(file.AsSpan(10), start); raw.CopyTo(file, 14);
            using var image = new Bitmap(new MemoryStream(file)); using var output = new MemoryStream();
            image.Save(output, ImageFormat.Png); return output.ToArray();
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException) { return null; }
    }

    static byte[]? ToDib(byte[] image)
    {
        try
        {
            using var from = new Bitmap(new MemoryStream(image));
            if ((long)from.Width * from.Height > 100_000_000) return null;
            // Fundo branco, porque quem lê este formato não conhece transparência.
            using var plain = new Bitmap(from.Width, from.Height, PixelFormat.Format24bppRgb);
            using (var draw = Graphics.FromImage(plain)) { draw.Clear(Color.White); draw.DrawImage(from, 0, 0, from.Width, from.Height); }
            using var output = new MemoryStream(); plain.Save(output, ImageFormat.Bmp);
            return output.ToArray()[14..];
        }
        catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException) { return null; }
    }
}
