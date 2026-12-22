using System.Drawing;

namespace AlvisHome;

/// <summary>Os pontos de uma imagem, um número para cada: azul, verde, vermelho e um byte sem uso.</summary>
public sealed class Bitmap(int width, int height) : IDisposable
{
    public int Width => width;
    public int Height => height;
    public int[] Data { get; } = new int[width * height];
    public void Dispose() { }
}

public sealed class DesktopScreen : IScreenSource
{
    // Mais do que a qualidade alta usa seria jogado fora logo depois.
    const int Wide = 2560, Tall = 1600;
    static readonly TimeSpan keep = TimeSpan.FromSeconds(10);
    readonly Lock turn = new();
    readonly Dictionary<uint, (nint Filter, long Until)> filters = [];

    public static bool MayShow => Apple.SeesScreen;
    public static bool MayControl => Apple.UsesMouse;
    /// <summary>O que o macOS disse na última leitura que não deu certo.</summary>
    internal string Problem { get; private set; } = "";

    static uint Pick(int monitor) => Apple.Displays() is { Length: > 0 } all ? all[Math.Clamp(monitor, 0, all.Length - 1)] : 0;
    public int Count => Math.Max(1, Apple.Displays().Length);
    /// <summary>O lugar da tela na mesa, na medida que o mouse usa. Em uma tela Retina, há mais pontos do que isso.</summary>
    public Rectangle Bounds(int monitor)
    {
        var at = Apple.CGDisplayBounds(Pick(monitor));
        return new((int)at.X, (int)at.Y, (int)at.Width, (int)at.Height);
    }

    public Bitmap? Capture(int monitor)
    {
        nint pool = Apple.objc_autoreleasePoolPush();
        try
        {
            lock (turn)
            {
                uint display = Pick(monitor);
                if (display == 0) return null;
                var (w, h) = Apple.Pixels(display);
                double scale = Math.Min(1, Math.Min((double)Wide / w, (double)Tall / h));
                (w, h) = (Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
                nint filter = Filter(display);
                if (filter == 0) return null;
                nint image = Apple.Photo(filter, w, h, out var problem);
                if (image == 0) { Problem = problem; Drop(display); return null; }
                try { var made = new Bitmap(w, h); Apple.Draw(image, made.Data, w, h); return made; }
                finally { Apple.CGImageRelease(image); }
            }
        }
        finally { Apple.objc_autoreleasePoolPop(pool); }
    }

    /// <summary>Perguntar ao sistema quais telas existem é mais lento do que ler uma delas.</summary>
    nint Filter(uint display)
    {
        if (filters.TryGetValue(display, out var kept) && Environment.TickCount64 < kept.Until) return kept.Filter;
        Drop(display);
        nint made = Apple.Filter(display, out var problem);
        if (made == 0) { Problem = problem; return 0; }
        filters[display] = (made, Environment.TickCount64 + (long)keep.TotalMilliseconds);
        return made;
    }

    void Drop(uint display) { if (filters.Remove(display, out var old)) Apple.objc_release(old.Filter); }
}

/// <summary>As operações de imagem que o codificador usa.</summary>
static class Images
{
    /// <summary>Os testes deste núcleo no Windows põem aqui outro gerador de JPEG.</summary>
    internal static Action<Bitmap, int, MemoryStream>? Stand;

    internal static Bitmap Shrink(Bitmap from, int width, int height)
    {
        var made = new Bitmap(width, height);
        if (Stand is not null)
        {
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) made.Data[y * width + x] = from.Data[y * from.Height / height * from.Width + x * from.Width / width];
            return made;
        }
        nint image = Apple.Image(from.Data, from.Width, from.Height);
        try { Apple.Draw(image, made.Data, width, height); } finally { Apple.CGImageRelease(image); }
        return made;
    }

    internal static Bitmap Cut(Bitmap from, Rectangle part)
    {
        var made = new Bitmap(part.Width, part.Height);
        for (int y = 0; y < part.Height; y++) Array.Copy(from.Data, (part.Y + y) * from.Width + part.X, made.Data, y * part.Width, part.Width);
        return made;
    }

    internal static void Read(Bitmap from, int[] into) => from.Data.CopyTo(into, 0);

    internal static void Save(Bitmap from, int quality, MemoryStream output)
    {
        if (Stand is { } other) { other(from, quality, output); return; }
        nint image = Apple.Image(from.Data, from.Width, from.Height);
        try { Apple.Jpeg(image, quality / 100d, output); } finally { Apple.CGImageRelease(image); }
    }
}
