using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Monitor = System.Windows.Forms.Screen;

namespace AlvisHome;

public sealed partial class DesktopScreen : IScreenSource
{
    static Monitor[] All => [.. Monitor.AllScreens.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X)];
    /// <summary>O Windows não pede licença à pessoa para ler a tela nem para usar o mouse.</summary>
    public static bool MayShow => true;
    public static bool MayControl => true;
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

/// <summary>As operações de imagem que o codificador usa.</summary>
static class Images
{
    static readonly ImageCodecInfo jpeg = ImageCodecInfo.GetImageEncoders().Single(x => x.FormatID == ImageFormat.Jpeg.Guid);

    internal static Bitmap Shrink(Bitmap from, int width, int height) => new(from, width, height);
    internal static Bitmap Cut(Bitmap from, Rectangle part) => from.Clone(part, PixelFormat.Format32bppRgb);

    internal static void Read(Bitmap from, int[] into)
    {
        int w = from.Width, h = from.Height;
        var data = from.LockBits(new(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, into, y * w, w); }
        finally { from.UnlockBits(data); }
    }

    internal static void Save(Bitmap from, int quality, MemoryStream output)
    {
        using var options = new EncoderParameters(1);
        options.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
        from.Save(output, jpeg, options);
    }
}
