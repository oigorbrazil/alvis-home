using System.Drawing;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace AlvisHome.Tests;

/// <summary>Uma tela desenhada, para nenhum teste ler a tela real.</summary>
sealed class PaintedScreen(string name, int count = 1) : IScreenSource
{
    internal int Reads, Step;
    internal bool Blocked;
    public int Count => count;
    public Rectangle Bounds(int monitor) => new(monitor * 1920, 0, 1920, 1080);
    /// <summary>Nulo faz o papel de um sistema que não sabe do cursor.</summary>
    internal PointerSpot? Spot = null;
    internal bool Painted, Rolling;
    public PointerSpot? Pointer => Spot;
    public PointerShape? Shape(long id) => id == 100 ? PointerShape.Arrow : new(2, 3, 1, 1, [.. Enumerable.Repeat((int)id, 6)]);
    public Pixels? Capture(int monitor, long seen = 0, bool pointer = true)
    {
        Interlocked.Increment(ref Reads);
        Painted = pointer;
        if (Blocked) return null;
        // A marca só muda com o passo, como na leitura contínua do macOS.
        long mark = Rolling ? System.Diagnostics.Stopwatch.GetTimestamp() * 144 / System.Diagnostics.Stopwatch.Frequency : monitor * 1000 + Step + 1; if (mark == seen) return Pixels.Same;
        if (Rolling && still is not null) { var moved = new Pixels(1920, 1080) { Mark = mark }; int from = (int)(mark * 5 % 1080) * 1920; still.AsSpan(from).CopyTo(moved.Data); still.AsSpan(0, from).CopyTo(moved.Data.AsSpan(still.Length - from)); return moved; }
        using var image = new SKBitmap(new SKImageInfo(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Opaque)); using var draw = new SKCanvas(image);
        using var sky = new SKPaint { Shader = SKShader.CreateLinearGradient(new(0, 0), new(1920, 1080), [monitor == 0 ? new(38, 60, 92) : new(80, 52, 40), new(150, 170, 176)], SKShaderTileMode.Clamp) };
        void Box(SKColor color, float x, float y, float w, float h) { using var paint = new SKPaint { Color = color }; draw.DrawRect(x, y, w, h, paint); }
        void Say(string text, float size, SKColor color, float x, float y) { using var paint = new SKPaint { Color = color, IsAntialias = true }; using var font = new SKFont(SKTypeface.Default, size); draw.DrawText(text, x, y, font, paint); }
        draw.DrawRect(0, 0, 1920, 1080, sky);
        Box(SKColors.WhiteSmoke, 300, 180, 1100, 660); Box(SKColors.Gainsboro, 300, 180, 1100, 44);
        Say($"{name} · monitor {monitor + 1}", 40, SKColors.Black, 340, 300);
        for (int i = 0; i < 9; i++) Box(SKColors.LightGray, 344, 350 + i * 44, 480 + i * 53 % 420, 14);
        Box(SKColors.Black, 0, 1032, 1920, 48);
        Say($"passo {Step}", 22, SKColors.White, 1760, 1064);
        if (Rolling) for (int i = 0; i < 40; i++) Say(string.Concat(Enumerable.Repeat($"linha {i} de um texto comprido, ", 8)), 18, SKColors.Black, 20, 20 + i * 27);
        var made = new Pixels(1920, 1080) { Mark = mark };
        Marshal.Copy(image.GetPixels(), made.Data, 0, 1920 * 1080);
        if (Rolling) still = made.Data.AsSpan(0, 1920 * 1080).ToArray();
        return made;
    }
    int[]? still;

    /// <summary>No Windows não há o gerador de JPEG do macOS.</summary>
    internal static void Jpeg(int[] data, int width, Rectangle part, int quality, MemoryStream output)
    {
        using var image = new SKBitmap(new SKImageInfo(part.Width, part.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        for (int y = 0; y < part.Height; y++) Marshal.Copy(data, (part.Y + y) * width + part.X, image.GetPixels() + y * part.Width * 4, part.Width);
        image.Encode(output, SKEncodedImageFormat.Jpeg, quality);
    }
}
