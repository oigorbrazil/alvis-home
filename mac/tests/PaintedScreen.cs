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
    public Bitmap? Capture(int monitor)
    {
        Interlocked.Increment(ref Reads);
        if (Blocked) return null;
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
        var made = new Bitmap(1920, 1080);
        Marshal.Copy(image.GetPixels(), made.Data, 0, made.Data.Length);
        return made;
    }

    /// <summary>No Windows não há o gerador de JPEG do macOS.</summary>
    internal static void Jpeg(Bitmap from, int quality, MemoryStream output)
    {
        using var image = new SKBitmap(new SKImageInfo(from.Width, from.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy(from.Data, 0, image.GetPixels(), from.Data.Length);
        image.Encode(output, SKEncodedImageFormat.Jpeg, quality);
    }
}
