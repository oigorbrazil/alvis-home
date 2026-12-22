using System.Buffers;
using System.Buffers.Binary;
using System.Drawing;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>Os pontos de uma imagem, um número para cada: azul, verde, vermelho e um byte sem uso. A memória é reaproveitada entre os quadros.</summary>
public sealed class Pixels(int width, int height) : IDisposable
{
    /// <summary>A tela não mudou desde a última leitura.</summary>
    public static readonly Pixels Same = new(0, 0);
    int[]? data = ArrayPool<int>.Shared.Rent(width * height);
    public int Width => width;
    public int Height => height;
    public Size Size => new(width, height);
    /// <summary>Pode ter sobra no fim: só os primeiros <c>Width * Height</c> pontos valem.</summary>
    public int[] Data => data ?? throw new ObjectDisposedException(nameof(Pixels));
    /// <summary>Muda junto com a imagem. Zero quando quem leu não sabe dizer.</summary>
    public long Mark { get; init; }
    public void Dispose() { if (this != Same && Interlocked.Exchange(ref data, null) is { } old) ArrayPool<int>.Shared.Return(old); }
}

/// <summary>Onde está o cursor, na mesma medida de <see cref="IScreenSource.Bounds"/>, e qual desenho ele usa.</summary>
public readonly record struct PointerSpot(bool Visible, int X, int Y, long Shape);

/// <summary>O desenho de um cursor, com a cor já multiplicada pela transparência, e o ponto dele que clica.</summary>
public sealed record PointerShape(int Width, int Height, int HotX, int HotY, int[] Data, double Density = 1)
{
    /// <summary>Uma seta comum, para quando o outro aparelho diz onde o cursor está mas não consegue dizer como ele é.</summary>
    public static readonly PointerShape Arrow = Made();
    static PointerShape Made()
    {
        const int size = 32; var data = new int[size * size];
        // Preta por fora e branca por dentro: a ponta em cima à esquerda, dois lados retos e a base em diagonal.
        bool Inside(double x, double y, double grow) => x >= 1.5 - grow && y - x >= -grow * 1.4 && y + x * .42 <= 21 + grow;
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) data[y * size + x] = Inside(x, y - 2, 0) ? -1 : Inside(x, y - 2, 1.5) ? unchecked((int)0xFF000000) : 0;
        return new(size, size, 1, 1, data);
    }
}

/// <summary>De onde vem a imagem da tela. Os testes usam uma tela desenhada.</summary>
public interface IScreenSource
{
    int Count { get; }
    Rectangle Bounds(int monitor);
    /// <summary>
    /// A imagem do monitor, com ou sem o cursor. Nulo quando o sistema não deixa ler, como na tela de permissão do administrador do Windows.
    /// <see cref="Pixels.Same"/> quando nada mudou desde a marca <paramref name="seen"/>.
    /// </summary>
    Pixels? Capture(int monitor, long seen = 0, bool pointer = true);
    /// <summary>Nulo quando não dá para saber: aí o cursor vai desenhado na imagem.</summary>
    PointerSpot? Pointer => null;
    PointerShape? Shape(long id) => null;
}

public enum Quality { Auto, Light, Balanced, High }

/// <summary>
/// O que quem vê pede junto com cada quadro. As versões até a 1.2 mandam e leem só os quatro primeiros bytes.
/// <paramref name="Apart"/>: o cursor vem separado da imagem. <paramref name="Notice"/>: só avisa uma mudança, sem pedir mais um quadro.
/// </summary>
public readonly record struct FrameRequest(Quality Quality = Quality.Auto, int Limit = 0, bool Whole = false, byte Monitor = 0, bool Apart = false, bool Notice = false)
{
    /// <summary>Quadros por segundo que uma pessoa pode escolher. Zero é o automático.</summary>
    public static readonly int[] Choices = [0, 15, 30, 60, 120];
    /// <summary>Pela internet, cada quadro gasta mensagens de um serviço que limita quantas passam por segundo.</summary>
    public const int Online = 15;

    public byte[] Pack() => [(byte)Quality, (byte)Limit, (byte)(Whole ? 1 : 0), Monitor, (byte)((Apart ? 1 : 0) | (Notice ? 2 : 0))];
    public static FrameRequest Unpack(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return new();
        int more = data.Length > 4 ? data[4] : 0;
        return new((Quality)Math.Min(data[0], (byte)3), Math.Min(data[1], (byte)120), data[2] == 1, data[3], (more & 1) != 0, (more & 2) != 0);
    }
    /// <summary>O intervalo entre dois quadros, em milissegundos.</summary>
    public double Period(bool direct) => 1000d / (direct ? Limit > 0 ? Limit : 60 : Math.Min(Limit > 0 ? Limit : 10, Online));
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

/// <summary>O cursor do outro aparelho: um registro para o lugar e outro, bem mais raro, para o desenho.</summary>
static class PointerWire
{
    internal static byte[] Place(PointerSpot at, Rectangle bounds, byte monitor)
    {
        if (!at.Visible || !bounds.Contains(at.X, at.Y)) return [0];
        var data = new byte[] { 1, monitor, 0, 0, 0, 0 };
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), Along(at.X - bounds.X, bounds.Width)); BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), Along(at.Y - bounds.Y, bounds.Height));
        return data;
        static ushort Along(int at, int size) => (ushort)Math.Round(at * 65535d / Math.Max(1, size - 1));
    }

    /// <summary>Depois das medidas, vai quantos pontos do cursor cabem na largura da tela. Assim quem vê sabe o tamanho certo.</summary>
    internal static byte[] Draw(PointerShape shape, Rectangle bounds)
    {
        using var data = new MemoryStream();
        Span<byte> head = stackalloc byte[11]; head[0] = 2;
        int[] sizes = [shape.Width, shape.Height, shape.HotX, shape.HotY, (int)Math.Min(65535, bounds.Width * shape.Density)];
        for (int i = 0; i < sizes.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(head[(1 + i * 2)..], (ushort)sizes[i]);
        data.Write(head);
        using (var small = new ZLibStream(data, CompressionLevel.Fastest, true)) small.Write(MemoryMarshal.AsBytes(shape.Data.AsSpan(0, shape.Width * shape.Height)));
        return data.ToArray();
    }

    /// <summary>O cursor depois deste registro. Um registro que não faz sentido deixa tudo como estava.</summary>
    internal static RemotePointer Read(RemotePointer now, byte[] data)
    {
        int At(int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
        if (data is [0]) return now with { Known = true, Visible = false };
        if (data is [1, _, _, _, _, _]) return now with { Known = true, Visible = true, Monitor = data[1], X = At(2) / 65535d, Y = At(4) / 65535d };
        if (data.Length < 12 || data[0] != 2 || At(1) is < 1 or > 256 || At(3) is < 1 or > 256 || At(9) == 0) return now;
        var pixels = new int[At(1) * At(3)];
        try { using var whole = new ZLibStream(new MemoryStream(data, 11, data.Length - 11), CompressionMode.Decompress); whole.ReadExactly(MemoryMarshal.AsBytes(pixels.AsSpan())); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { return now; }
        return now with { Shape = new(At(1), At(3), Math.Min(At(5), At(1)), Math.Min(At(7), At(3)), pixels), Across = At(9) };
    }
}

/// <summary>O cursor do outro aparelho como quem vê o conhece. A posição vai de 0 a 1 na tela dele.</summary>
public sealed record RemotePointer(bool Known = false, bool Visible = false, int Monitor = 0, double X = 0, double Y = 0, PointerShape? Shape = null, int Across = 1920);

/// <summary>Transforma a tela em quadros. A qualidade automática acompanha o tempo de viagem deles.</summary>
public sealed class ScreenEncoder(bool direct)
{
    const int Best = 74, Worst = 44;
    int[] previous = [], current = [];
    int width, height, monitor = -1, level = direct ? 2 : 1, fast, slow, finish = Best, used; long mark;
    Quality last;
    long started = Environment.TickCount64, whole;

    /// <summary>A marca da última imagem, ou zero quando o próximo quadro precisa ser inteiro.</summary>
    public long Seen(FrameRequest request) => Fresh(request) ? 0 : mark;
    bool Fresh(FrameRequest request) => request.Whole || request.Monitor != monitor || request.Quality != last || Environment.TickCount64 - whole > 15000;

    /// <summary>Quanto tempo um quadro levou para chegar e ser desenhado do outro lado.</summary>
    public void Travelled(double took, FrameRequest request)
    {
        if (!direct) { if (took > 700) (level, fast) = (1, 0); else if (took < 350 && ++fast >= 8) level = 2; return; }
        // Dois quadros viajam ao mesmo tempo. Se eles demoram mais do que isso, uma imagem mais leve mantém o movimento.
        double goal = 2 * request.Period(true) + 12;
        if (took > goal * 1.6) { fast = 0; if (++slow >= 3) { slow = 0; if (finish > Worst) finish -= 6; else if (took > 250) level = 1; } }
        else { slow = 0; if (took < goal && ++fast >= 20) { fast = 0; if (level == 1) level = 2; else finish = Math.Min(Best, finish + 5); } }
    }

    public Frame Encode(Pixels screen, FrameRequest request, int count)
    {
        started = Environment.TickCount64;
        var (most, tall, quality) = (request.Quality == Quality.Auto ? level : (int)request.Quality) switch { 1 => (1024, 768, 50), 3 => (2560, 1600, 88), _ => (1600, 1200, request.Quality == Quality.Auto ? finish : Best) };
        double scale = Math.Min(1, Math.Min((double)most / screen.Width, (double)tall / screen.Height));
        int w = Math.Max(1, (int)(screen.Width * scale)), h = Math.Max(1, (int)(screen.Height * scale));
        bool full = Fresh(request) || w != width || h != height;
        if (current.Length != w * h) (previous, current) = (new int[w * h], new int[w * h]);
        if (w == screen.Width && h == screen.Height) screen.Data.AsSpan(0, w * h).CopyTo(current); else Shrink.Run(screen.Data, screen.Width, screen.Height, current, w, h);
        var part = full ? new(0, 0, w, h) : Changed(w, h);
        (previous, current) = (current, previous);
        (width, height, monitor, last, mark) = (w, h, request.Monitor, request.Quality, screen.Mark);
        return part.IsEmpty ? new(false, request.Monitor, count, 0, 0, w, h, default) : Pack(part, quality, count);
    }

    /// <summary>A tela parou depois de um movimento em qualidade baixa: a mesma imagem, agora nítida. Nulo quando ela já está boa.</summary>
    public Frame? Sharpen(int count)
    {
        if (!direct || last != Quality.Auto || used is 0 or >= 68 || width == 0) return null;
        return Pack(new(0, 0, width, height), Best, count);
    }

    Frame Pack(Rectangle part, int quality, int count)
    {
        bool all = part.Width == width && part.Height == height;
        if (all) whole = started;
        using var output = new MemoryStream(256 << 10);
        for (; ; quality -= 15)
        {
            output.SetLength(0);
            Images.Save(previous, width, part, quality, output);
            // Pela internet, um quadro inteiro cabe em poucas partes.
            if (output.Length <= (direct ? 3 << 20 : 330_000) || quality <= 25) break;
        }
        used = all || used == 0 ? quality : Math.Min(used, quality);
        return new(all, monitor, count, part.X, part.Y, width, height, output.ToArray());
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

/// <summary>Reduz uma imagem pela média dos pontos que viram um só. Várias linhas são feitas ao mesmo tempo.</summary>
static class Shrink
{
    /// <summary>Para cada ponto novo, onde começam os antigos e quanto vale cada um. Os pesos de um ponto somam 256.</summary>
    static (int[] Start, int[] Weights, int Each) Spans(int from, int to)
    {
        double step = (double)from / to; int each = (int)Math.Ceiling(step) + 1;
        var (start, weights) = (new int[to], new int[to * each]);
        for (int i = 0; i < to; i++)
        {
            double begin = i * step, end = Math.Min(from, begin + step); int first = Math.Min((int)begin, from - 1), left = 256, best = 0;
            start[i] = Math.Min(first, Math.Max(0, from - each));
            for (int k = 0; k < each; k++)
            {
                int at = start[i] + k; if (at >= from) break;
                int worth = (int)(256 * Math.Max(0, Math.Min(end, at + 1) - Math.Max(begin, at)) / (end - begin));
                weights[i * each + k] = worth; left -= worth;
                if (worth > weights[i * each + best]) best = k;
            }
            weights[i * each + best] += left;
        }
        return (start, weights, each);
    }

    internal static void Run(int[] from, int fromWidth, int fromHeight, int[] into, int width, int height)
    {
        var (left, across, wide) = Spans(fromWidth, width); var (top, down, tall) = Spans(fromHeight, height);
        int bands = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        Parallel.For(0, bands, band =>
        {
            // Azul e vermelho andam juntos em um número, com o verde em outro: duas contas por ponto em vez de três.
            uint[] both = ArrayPool<uint>.Shared.Rent(fromWidth), green = ArrayPool<uint>.Shared.Rent(fromWidth);
            for (int y = height * band / bands; y < height * (band + 1) / bands; y++)
            {
                Array.Clear(both, 0, fromWidth); Array.Clear(green, 0, fromWidth);
                for (int k = 0; k < tall; k++)
                    if (down[y * tall + k] is > 0 and var worth) Add(MemoryMarshal.Cast<int, uint>(from.AsSpan((top[y] + k) * fromWidth, fromWidth)), both, green, (uint)worth);
                var row = into.AsSpan(y * width, width);
                for (int x = 0; x < width; x++)
                {
                    uint b = 0, g = 0; int at = left[x], w = x * wide;
                    for (int k = 0; k < wide; k++) { uint worth = (uint)across[w + k]; if (worth == 0) continue; b += (both[at + k] >> 8 & 0xFF00FF) * worth; g += (green[at + k] >> 8 & 0xFF) * worth; }
                    row[x] = (int)((b + 0x800080) >> 8 & 0xFF00FF | (g + 0x80) & 0xFF00);
                }
            }
            ArrayPool<uint>.Shared.Return(both); ArrayPool<uint>.Shared.Return(green);
        });
    }

    static void Add(ReadOnlySpan<uint> row, uint[] both, uint[] green, uint worth)
    {
        int x = 0, step = Vector<uint>.Count; Vector<uint> pair = new(0xFF00FF), one = new(0xFF), times = new(worth);
        for (; x <= row.Length - step; x += step)
        {
            var at = new Vector<uint>(row[x..]);
            (new Vector<uint>(both, x) + (at & pair) * times).CopyTo(both, x);
            (new Vector<uint>(green, x) + (at >>> 8 & one) * times).CopyTo(green, x);
        }
        for (; x < row.Length; x++) { both[x] += (row[x] & 0xFF00FF) * worth; green[x] += (row[x] >> 8 & 0xFF) * worth; }
    }
}
