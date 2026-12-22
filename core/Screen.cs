using System.Buffers.Binary;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Monitor = System.Windows.Forms.Screen;

namespace AlvisHome;

/// <summary>De onde vem a imagem da tela. Os testes usam uma tela desenhada.</summary>
public interface IScreenSource
{
    int Count { get; }
    Rectangle Bounds(int monitor);
    /// <summary>A imagem do monitor, ou nulo quando o Windows não deixa ler, como na tela de permissão do administrador.</summary>
    Bitmap? Capture(int monitor);
}

public sealed partial class DesktopScreen : IScreenSource
{
    static Monitor[] All => [.. Monitor.AllScreens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X)];
    public int Count => Math.Max(1, All.Length);
    public Rectangle Bounds(int monitor) { var all = All; return all[Math.Clamp(monitor, 0, all.Length - 1)].Bounds; }

    public Bitmap? Capture(int monitor)
    {
        var bounds = Bounds(monitor);
        var pixels = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        try
        {
            using var draw = Graphics.FromImage(pixels);
            draw.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            Pointer(draw, bounds);
            return pixels;
        }
        catch (Win32Exception) { pixels.Dispose(); return null; }
    }

    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public IntPtr Handle; public Point Position; }
    [StructLayout(LayoutKind.Sequential)] struct IconInfo { public int Icon, X, Y; public IntPtr Mask, Color; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

    static void Pointer(Graphics draw, Rectangle bounds)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || info.Flags != 1 || !bounds.Contains(info.Position) || !GetIconInfo(info.Handle, out var icon)) return;
        var dc = draw.GetHdc();
        try { DrawIconEx(dc, info.Position.X - bounds.Left - icon.X, info.Position.Y - bounds.Top - icon.Y, info.Handle, 0, 0, 0, 0, 3); }
        finally
        {
            draw.ReleaseHdc(dc);
            if (icon.Mask != 0) DeleteObject(icon.Mask);
            if (icon.Color != 0) DeleteObject(icon.Color);
        }
    }
}

public enum Quality { Auto, Light, Balanced, High }

/// <summary>O que quem vê pede junto com cada quadro.</summary>
public readonly record struct FrameRequest(Quality Quality = Quality.Auto, int Limit = 0, bool Whole = false, byte Monitor = 0)
{
    public byte[] Pack() => [(byte)Quality, (byte)Limit, (byte)(Whole ? 1 : 0), Monitor];
    public static FrameRequest Unpack(ReadOnlySpan<byte> data) =>
        data.Length < 4 ? new() : new((Quality)Math.Min(data[0], (byte)3), Math.Min(data[1], (byte)60), data[2] == 1, data[3]);
}

/// <summary>Um quadro: a imagem inteira, a parte que mudou, ou nada quando a tela está parada.</summary>
public readonly record struct Frame(bool Whole, int Monitor, int Count, int X, int Y, int Width, int Height, ReadOnlyMemory<byte> Jpeg)
{
    const int Head = 12;
    public byte[] Pack()
    {
        var data = new byte[Head + Jpeg.Length];
        (data[0], data[1], data[2]) = ((byte)(Jpeg.IsEmpty ? 0 : Whole ? 1 : 2), (byte)Monitor, (byte)Count);
        foreach (var (at, value) in new[] { (4, X), (6, Y), (8, Width), (10, Height) }) BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)value);
        Jpeg.Span.CopyTo(data.AsSpan(Head));
        return data;
    }
    public static Frame Unpack(byte[] data)
    {
        if (data.Length < Head || data[0] > 2) throw new IOException("Imagem inválida.");
        int At(int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
        return new(data[0] == 1, data[1], data[2], At(4), At(6), At(8), At(10), data[0] == 0 ? default : data.AsMemory(Head));
    }
}

/// <summary>Transforma a tela em quadros. Só um quadro viaja por vez, e a qualidade automática acompanha o tempo dele.</summary>
public sealed class ScreenEncoder(bool direct)
{
    static readonly ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().Single(x => x.FormatID == ImageFormat.Jpeg.Guid);
    int[] previous = [], current = [];
    int width, height, monitor = -1, level = direct ? 2 : 1, fast;
    Quality last;
    long started = Environment.TickCount64, whole;

    /// <summary>Quanto esperar antes do próximo quadro, já contando a viagem do anterior.</summary>
    public int Delay(FrameRequest request)
    {
        int limit = request.Limit > 0 ? request.Limit : direct ? 30 : 10;
        long took = Environment.TickCount64 - started;
        if (took > 550) (level, fast) = (1, 0);
        else if (took < 240 && ++fast >= 8) level = 2;
        return (int)Math.Max(0, 1000 / limit - took);
    }

    public Frame Encode(Bitmap screen, FrameRequest request, int count)
    {
        started = Environment.TickCount64;
        var (most, tall, quality) = (request.Quality == Quality.Auto ? level : (int)request.Quality) switch { 1 => (1024, 768, 50), 3 => (2560, 1600, 88), _ => (1600, 1200, 74) };
        double scale = Math.Min(1, Math.Min((double)most / screen.Width, (double)tall / screen.Height));
        int w = Math.Max(1, (int)(screen.Width * scale)), h = Math.Max(1, (int)(screen.Height * scale));
        using var small = scale < 1 ? new Bitmap(screen, w, h) : null;
        var source = small ?? screen;
        bool full = request.Whole || request.Monitor != monitor || w != width || h != height || request.Quality != last || started - whole > 15000;
        if (current.Length != w * h) (previous, current) = (new int[w * h], new int[w * h]);
        var data = source.LockBits(new(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, current, y * w, w); }
        finally { source.UnlockBits(data); }
        var part = full ? new(0, 0, w, h) : Changed(w, h);
        (previous, current) = (current, previous);
        (width, height, monitor, last) = (w, h, request.Monitor, request.Quality);
        if (part.IsEmpty) return new(false, request.Monitor, count, 0, 0, w, h, default);
        if (part.Width == w && part.Height == h) whole = started;
        using var crop = part.Width == w && part.Height == h ? null : source.Clone(part, PixelFormat.Format32bppRgb);
        using var output = new MemoryStream();
        for (; ; quality -= 15)
        {
            output.SetLength(0);
            using var options = new EncoderParameters(1);
            options.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
            (crop ?? source).Save(output, jpeg, options);
            // Pela internet, um quadro inteiro cabe em poucas partes.
            if (output.Length <= (direct ? 3 << 20 : 330_000) || quality <= 25) break;
        }
        return new(crop is null, request.Monitor, count, part.X, part.Y, w, h, output.ToArray());
    }

    Rectangle Changed(int w, int h)
    {
        int left = w, top = h, right = 0, bottom = 0;
        for (int y = 0; y < h; y++)
        {
            var a = current.AsSpan(y * w, w);
            var b = previous.AsSpan(y * w, w);
            int same = a.CommonPrefixLength(b);
            if (same == w) continue;
            top = Math.Min(top, y);
            bottom = y + 1;
            left = Math.Min(left, same);
            int x = w;
            while (x > right && a[x - 1] == b[x - 1]) x--;
            right = Math.Max(right, x);
        }
        // Alinhado aos blocos do JPEG, para a emenda não aparecer.
        return bottom == 0 ? Rectangle.Empty : Rectangle.FromLTRB(left & ~15, top & ~15, Math.Min(w, (right + 15) & ~15), Math.Min(h, (bottom + 15) & ~15));
    }
}
