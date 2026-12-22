using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Monitor = System.Windows.Forms.Screen;

namespace AlvisHome;

public sealed class DesktopScreen : IScreenSource
{
    static readonly TimeSpan rest = TimeSpan.FromSeconds(5);
    readonly Lock turn = new();
    readonly Dictionary<Rectangle, (Card? Open, long Again)> cards = [];
    readonly Timer idle;

    // Sem ninguém vendo, a placa de vídeo volta a trabalhar só para este PC.
    public DesktopScreen() => idle = new(_ => { lock (turn) { foreach (var (open, _) in cards.Values) open?.Dispose(); cards.Clear(); } });

    static Monitor[] All => [.. Monitor.AllScreens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X)];
    /// <summary>O Windows não pede licença à pessoa para ler a tela nem para usar o mouse.</summary>
    public static bool MayShow => true;
    public static bool MayControl => true;
    public int Count => Math.Max(1, All.Length);
    public Rectangle Bounds(int monitor) { var all = All; return all[Math.Clamp(monitor, 0, all.Length - 1)].Bounds; }

    public Pixels? Capture(int monitor, long seen = 0, bool pointer = true)
    {
        var bounds = Bounds(monitor);
        var spot = pointer ? Pointer : null;
        lock (turn)
        {
            idle.Change(rest, Timeout.InfiniteTimeSpan);
            // Uma segunda tentativa cobre a troca de resolução e a volta da tela de permissão do administrador.
            for (int tries = 0; tries < 2 && Reach(bounds) is { } card; tries++)
            {
                long mark = 0;
                if (card.Update()) mark = spot is { Visible: true } at && bounds.Contains(at.X, at.Y) ? (uint)HashCode.Combine(card.Version, at.X, at.Y, at.Shape) | 1L << 40 : card.Version;
                if (mark != 0 && mark == seen) return Pixels.Same;
                var made = new Pixels(bounds.Width, bounds.Height) { Mark = mark };
                if (mark != 0 && card.Read(made.Data)) { if (pointer) Draw(made, bounds); return made; }
                made.Dispose(); card.Dispose(); cards.Remove(bounds);
            }
        }
        return Slow(bounds, pointer);
    }

    Card? Reach(Rectangle bounds)
    {
        if (cards.TryGetValue(bounds, out var kept) && (kept.Open is not null || Environment.TickCount64 < kept.Again)) return kept.Open;
        var made = Card.Open(bounds);
        cards[bounds] = (made, Environment.TickCount64 + 3000);
        return made;
    }

    /// <summary>A cópia comum do Windows, para quando a placa de vídeo não entrega a tela.</summary>
    internal static Pixels? Slow(Rectangle bounds, bool pointer)
    {
        var made = new Pixels(bounds.Width, bounds.Height);
        try
        {
            Images.Over(made.Data, bounds.Width, new(Point.Empty, bounds.Size), image => { using var draw = Graphics.FromImage(image); draw.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size); });
            if (pointer) Draw(made, bounds);
            return made;
        }
        catch (Win32Exception) { made.Dispose(); return null; }
    }

    // ---- Cursor -------------------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public nint Handle; public Point Position; }
    [StructLayout(LayoutKind.Sequential)] struct IconInfo { public int Icon, X, Y; public nint Mask, Color; }
    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo { public int Type, Width, Height, Stride; public short Planes, Bits; public nint Data; }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(nint icon, out IconInfo info);
    [DllImport("user32.dll")] static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, int step, nint brush, int flags);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] static extern int GetObject(nint handle, int size, out BitmapInfo info);

    public PointerSpot? Pointer
    {
        get
        {
            var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
            return GetCursorInfo(ref info) ? new(info.Flags == 1 && info.Handle != 0, info.Position.X, info.Position.Y, info.Handle) : new(false, 0, 0, 0);
        }
    }

    /// <summary>O tamanho do cursor e o ponto dele que clica.</summary>
    static (Size Size, Point Hot)? About(nint handle)
    {
        if (!GetIconInfo(handle, out var icon)) return null;
        try
        {
            if (GetObject(icon.Color != 0 ? icon.Color : icon.Mask, Marshal.SizeOf<BitmapInfo>(), out var about) == 0) return null;
            // Sem cores, a imagem guarda as duas máscaras, uma sobre a outra.
            return (new(about.Width, icon.Color != 0 ? about.Height : about.Height / 2), new(icon.X, icon.Y));
        }
        finally { if (icon.Mask != 0) DeleteObject(icon.Mask); if (icon.Color != 0) DeleteObject(icon.Color); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Sheet { public int Size, Width, Height; public short Planes, Bits; public int Kind, Bytes, X, Y, Used, Important; }
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint like);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, in Sheet about, uint use, out nint data, nint section, uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);

    /// <summary>Desenha o cursor em uma parte dos pontos. É o GDI de verdade: pelo Graphics, um cursor que inverte o fundo sairia sem ver o fundo.</summary>
    static unsafe void Stamp(int[] data, int width, Rectangle part, nint handle, int x, int y, Size size)
    {
        nint dc = CreateCompatibleDC(0), sheet = CreateDIBSection(dc, new() { Size = 40, Width = part.Width, Height = -part.Height, Planes = 1, Bits = 32 }, 0, out nint at, 0, 0);
        if (sheet != 0)
        {
            nint old = SelectObject(dc, sheet); var there = new Span<int>((void*)at, part.Width * part.Height);
            for (int row = 0; row < part.Height; row++) data.AsSpan((part.Y + row) * width + part.X, part.Width).CopyTo(there[(row * part.Width)..]);
            DrawIconEx(dc, x, y, handle, size.Width, size.Height, 0, 0, 3); GdiFlush();
            for (int row = 0; row < part.Height; row++) there.Slice(row * part.Width, part.Width).CopyTo(data.AsSpan((part.Y + row) * width + part.X));
            SelectObject(dc, old); DeleteObject(sheet);
        }
        DeleteDC(dc);
    }
    [DllImport("gdi32.dll")] static extern bool GdiFlush();

    static void Draw(Pixels into, Rectangle bounds)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || info.Flags != 1 || !bounds.Contains(info.Position) || About(info.Handle) is not var (size, hot)) return;
        var place = new Rectangle(info.Position.X - bounds.Left - hot.X, info.Position.Y - bounds.Top - hot.Y, size.Width, size.Height);
        var seen = Rectangle.Intersect(place, new(0, 0, into.Width, into.Height));
        if (!seen.IsEmpty) Stamp(into.Data, into.Width, seen, info.Handle, place.X - seen.X, place.Y - seen.Y, size);
    }

    /// <summary>
    /// O desenho do cursor. O Windows tem cursores com cor, com transparência e que invertem o fundo. Desenhado sobre preto e sobre branco,
    /// qualquer um deles mostra o que tem de cor e de transparência. Os pontos que invertem viram pretos com contorno branco.
    /// </summary>
    public PointerShape? Shape(long id)
    {
        if (About((nint)id) is not var (size, hot) || size.Width is < 1 or > 256 || size.Height is < 1 or > 256) return null;
        int w = size.Width, h = size.Height; int[] dark = new int[w * h], light = new int[w * h], made = new int[w * h]; var flips = new bool[w * h];
        Array.Fill(light, 0xFFFFFF);
        foreach (var ground in new[] { dark, light }) Stamp(ground, w, new(0, 0, w, h), (nint)id, 0, 0, size);
        for (int i = 0; i < made.Length; i++)
        {
            int a = dark[i], b = light[i], alpha = 255 - Math.Max(0, (b >> 8 & 255) - (a >> 8 & 255));
            flips[i] = (a >> 8 & 255) > (b >> 8 & 255) + 8;
            made[i] = flips[i] ? unchecked((int)0xFF000000) : alpha << 24 | (alpha == 0 ? 0 : a & 0xFFFFFF);
        }
        for (int i = 0; i < made.Length; i++)
            if (made[i] == 0 && Around(i).Any(n => flips[n])) made[i] = -1;
        return new(w, h, hot.X, hot.Y, made);

        IEnumerable<int> Around(int i)
        {
            for (int y = Math.Max(0, i / w - 1); y <= Math.Min(h - 1, i / w + 1); y++) for (int x = Math.Max(0, i % w - 1); x <= Math.Min(w - 1, i % w + 1); x++) yield return y * w + x;
        }
    }
}

/// <summary>As operações de imagem que o codificador usa.</summary>
static unsafe class Images
{
    static readonly ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().Single(x => x.FormatID == ImageFormat.Jpeg.Guid);

    /// <summary>Uma parte dos pontos como imagem do Windows, sem copiar nada.</summary>
    internal static void Over(int[] data, int width, Rectangle part, Action<Bitmap> use)
    {
        fixed (int* at = data)
        {
            using var image = new Bitmap(part.Width, part.Height, width * 4, PixelFormat.Format32bppRgb, (nint)(at + (long)part.Y * width + part.X));
            use(image);
        }
    }

    internal static void Save(int[] data, int width, Rectangle part, int quality, MemoryStream output) => Over(data, width, part, image =>
    {
        using var options = new EncoderParameters(1);
        options.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
        image.Save(output, jpeg, options);
    });
}
