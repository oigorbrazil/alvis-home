// Corta o logo para cada app. Na pasta do projeto: dotnet run art/icones.cs
#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false
using System.Buffers.Binary; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging; using System.Text;

using var art = new Bitmap("art/boneco.png");
// Só o boneco, em um quadrado sem sobra.
int left = art.Width, right = 0, top = art.Height, bottom = 0;
for (int y = 0; y < art.Height; y++) for (int x = 0; x < art.Width; x++) if (art.GetPixel(x, y).A > 40) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
float side = Math.Max(right - left, bottom - top) + 1; var body = new RectangleF((left + right - side) / 2, (top + bottom - side) / 2, side, side);

// O boneco ocupa "part" de um quadrado; "tile" é o lado do fundo grafite, e "round" o raio dos cantos dele.
Bitmap Make(int size, double part, double tile = 0, double round = 0)
{
    var made = new Bitmap(size, size); using var g = Graphics.FromImage(made);
    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.SmoothingMode = SmoothingMode.AntiAlias;
    if (tile > 0)
    {
        float w = (float)(size * tile), at = (size - w) / 2, d = (float)(w * round * 2); using var shape = new GraphicsPath();
        shape.AddArc(at, at, d, d, 180, 90); shape.AddArc(at + w - d, at, d, d, 270, 90); shape.AddArc(at + w - d, at + w - d, d, d, 0, 90); shape.AddArc(at, at + w - d, d, d, 90, 90); shape.CloseFigure();
        using var paint = new LinearGradientBrush(new RectangleF(0, at - 1, size, w + 2), Color.FromArgb(0x2C, 0x2C, 0x31), Color.FromArgb(0x12, 0x12, 0x14), 90f); g.FillPath(paint, shape);
    }
    float s = (float)(size * part); g.DrawImage(art, new RectangleF((size - s) / 2, (size - s) / 2, s, s), body, GraphicsUnit.Pixel);
    return made;
}
byte[] Png(Bitmap image) { using (image) { using var data = new MemoryStream(); image.Save(data, ImageFormat.Png); return data.ToArray(); } }

File.WriteAllBytes("app/Boneco.png", Png(Make(384, 1)));
File.WriteAllBytes("android/res/drawable/boneco.png", Png(Make(256, 1)));
// O Android corta o ícone em um círculo de 72 dos 108 pontos.
File.WriteAllBytes("android/res/drawable/alvis_launcher.png", Png(Make(432, .56)));

// Windows: nos tamanhos pequenos o boneco enche o quadrado.
var icons = new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 }.Select(s => (Size: s, Data: Png(Make(s, s <= 32 ? .94 : .82, 1, .22)))).ToArray();
using (var ico = new BinaryWriter(File.Create("app/AlvisHome.ico")))
{
    ico.Write((short)0); ico.Write((short)1); ico.Write((short)icons.Length); int at = 6 + 16 * icons.Length;
    foreach (var (size, data) in icons) { ico.Write((byte)size); ico.Write((byte)size); ico.Write((short)0); ico.Write((short)1); ico.Write((short)32); ico.Write(data.Length); ico.Write(at); at += data.Length; }
    foreach (var (_, data) in icons) ico.Write(data);
}

// macOS: o quadrado tem a margem que o sistema espera.
using (var icns = new MemoryStream())
{
    void Number(long value) { var four = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(four, (uint)value); icns.Write(four); }
    icns.Write("icns"u8); Number(0);
    foreach (var (kind, size) in new[] { ("ic11", 32), ("ic12", 64), ("ic07", 128), ("ic08", 256), ("ic13", 256), ("ic09", 512), ("ic14", 512), ("ic10", 1024) })
    { var data = Png(Make(size, (size <= 32 ? .92 : .82) * 824 / 1024, 824 / 1024d, .2237)); icns.Write(Encoding.ASCII.GetBytes(kind)); Number(data.Length + 8); icns.Write(data); }
    icns.Position = 4; Number(icns.Length); File.WriteAllBytes("mac/AlvisHome.icns", icns.ToArray());
}

// Barra de menus do macOS: só a silhueta, que o sistema pinta. As medidas são as do desenho em 640 × 640.
using (var shape = new Bitmap(art.Width, art.Height))
{
    for (int y = 0; y < art.Height; y++) for (int x = 0; x < art.Width; x++) shape.SetPixel(x, y, Color.FromArgb(art.GetPixel(x, y).A, 0, 0, 0));
    using (var g = Graphics.FromImage(shape))
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; float k = art.Width / 640f; g.ScaleTransform(k, k);
        void Cut(Action draw) { g.CompositingMode = CompositingMode.SourceCopy; draw(); g.CompositingMode = CompositingMode.SourceOver; }
        using var face = new GraphicsPath(); face.AddArc(130, 170, 170, 170, 180, 90); face.AddArc(340, 170, 170, 170, 270, 90); face.AddArc(340, 270, 170, 170, 0, 90); face.AddArc(130, 270, 170, 170, 90, 90); face.CloseFigure();
        PointF[] house = [new(196, 486), new(320, 372), new(444, 486), new(414, 486), new(414, 582), new(226, 582), new(226, 486)];
        using var gap = new Pen(Color.Transparent, 56) { LineJoin = LineJoin.Round };
        Cut(() => { g.FillPath(Brushes.Transparent, face); g.DrawPolygon(gap, house); });
        g.FillEllipse(Brushes.Black, 208, 246, 58, 72); g.FillEllipse(Brushes.Black, 374, 246, 58, 72); g.FillPolygon(Brushes.Black, house);
        Cut(() => g.FillRectangle(Brushes.Transparent, 288, 494, 64, 100));
    }
    var bar = new Bitmap(36, 36); using (var g = Graphics.FromImage(bar)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(shape, new RectangleF(0, 0, 36, 36), body, GraphicsUnit.Pixel); }
    File.WriteAllBytes("mac/Barra.png", Png(bar));
}
Console.WriteLine("ícones prontos");
