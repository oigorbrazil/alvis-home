using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>
/// A tela lida pela placa de vídeo, bem mais rápido do que pedindo uma cópia ao Windows. As chamadas vão direto pelas tabelas do COM,
/// sem nenhum pacote. Quem usa garante uma chamada por vez.
/// </summary>
abstract unsafe class Card(int width, int height) : IDisposable
{
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int kind, nint software, uint flags, nint levels, uint count, uint version, out nint device, out int level, out nint context);
    [StructLayout(LayoutKind.Sequential)] struct Texture { public uint Width, Height, Mips, Layers, Format, Samples, SampleQuality, Usage, Bind, Access, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public byte* Data; public uint Stride, Slice; }

    protected static readonly Guid TextureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    protected nint Device; nint context, copy;
    /// <summary>Muda sempre que a imagem muda. Zero enquanto nenhuma chegou.</summary>
    internal long Version { get; private set; }

    /// <summary>
    /// O caminho mais rápido que esta tela aceita, ou nulo. O primeiro não funciona em muitos notebooks com duas placas de vídeo;
    /// o segundo funciona neles, mas só o Windows 11 deixa usá-lo sem uma borda amarela em volta da tela.
    /// </summary>
    internal static Card? Open(Rectangle bounds)
    {
        foreach (var way in new Func<Rectangle, Card?>[] { Duplicate.Open, Following.Open })
            if (way(bounds) is { } made) { if (made.Update() && made.Version != 0) return made; made.Dispose(); }
        return null;
    }

    /// <summary>Pega o que mudou desde a última vez. Falso quando a tela mudou de modo ou foi tomada pelo Windows: é preciso abrir de novo.</summary>
    internal abstract bool Update();

    protected bool Start(nint adapter) => D3D11CreateDevice(adapter, adapter == 0 ? 1 : 0, 0, 0x20, 0, 0, 7, out Device, out _, out context) >= 0;

    protected static void** Table(nint item) => *(void***)item;
    protected static void Free(ref nint item) { if (item != 0) ((delegate* unmanaged<nint, uint>)Table(item)[2])(item); item = 0; }
    protected static nint As(nint item, in Guid id) { nint made; fixed (Guid* what = &id) return ((delegate* unmanaged<nint, Guid*, nint*, int>)Table(item)[0])(item, what, &made) >= 0 ? made : 0; }

    /// <summary>Guarda a imagem ainda na placa. Só é trazida para a memória quando alguém a pede.</summary>
    protected bool Keep(nint texture)
    {
        Texture about;
        ((delegate* unmanaged<nint, Texture*, void>)Table(texture)[10])(texture, &about);
        if (about.Width != width || about.Height != height || about.Format != 87) return false;
        if (copy == 0)
        {
            (about.Mips, about.Layers, about.Usage, about.Bind, about.Access, about.Misc) = (1, 1, 3, 0, 0x20000, 0);
            nint made;
            if (((delegate* unmanaged<nint, Texture*, nint, nint*, int>)Table(Device)[5])(Device, &about, 0, &made) < 0) return false;
            copy = made;
        }
        ((delegate* unmanaged<nint, nint, nint, void>)Table(context)[47])(context, copy, texture);
        Version = Version == 0 ? Stopwatch.GetTimestamp() : Version + 1;
        return true;
    }

    internal bool Read(int[] into)
    {
        Mapped at;
        if (((delegate* unmanaged<nint, nint, uint, int, uint, Mapped*, int>)Table(context)[14])(context, copy, 0, 1, 0, &at) < 0) return false;
        for (int y = 0; y < height; y++) new ReadOnlySpan<int>(at.Data + (long)y * at.Stride, width).CopyTo(into.AsSpan(y * width));
        ((delegate* unmanaged<nint, nint, uint, void>)Table(context)[15])(context, copy, 0);
        return true;
    }

    public virtual void Dispose() { Free(ref copy); Free(ref context); Free(ref Device); }
}
