using System.Drawing;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>Desktop Duplication: a própria imagem que a placa manda para o monitor.</summary>
sealed unsafe class Duplicate(Size size) : Card(size.Width, size.Height)
{
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid id, out nint factory);
    [StructLayout(LayoutKind.Sequential)] struct Screen { public fixed char Name[32]; public int Left, Top, Right, Bottom, Attached, Rotation; public nint Monitor; }
    [StructLayout(LayoutKind.Sequential)] struct Info { public long Presented, MouseMoved; public uint Frames; public int Joined, Protected, MouseX, MouseY, MouseVisible; public uint Details, Shape; }

    static readonly Guid factoryId = new("770aae78-f26f-4dba-a829-253c83d1b387"), outputId = new("00cddea8-939b-4b83-a340-a685226666cc");
    const int Nothing = unchecked((int)0x887A0027);
    nint output;

    /// <summary>Nulo quando a placa não entrega esta tela, como em acesso remoto ou em uma tela girada.</summary>
    internal static new Duplicate? Open(Rectangle bounds)
    {
        if (CreateDXGIFactory1(factoryId, out nint factory) < 0) return null;
        try
        {
            for (uint a = 0; ; a++)
            {
                nint adapter;
                if (((delegate* unmanaged<nint, uint, nint*, int>)Table(factory)[7])(factory, a, &adapter) < 0) return null;
                try
                {
                    for (uint o = 0; ; o++)
                    {
                        nint found;
                        if (((delegate* unmanaged<nint, uint, nint*, int>)Table(adapter)[7])(adapter, o, &found) < 0) break;
                        try
                        {
                            Screen about;
                            if (((delegate* unmanaged<nint, Screen*, int>)Table(found)[7])(found, &about) < 0) continue;
                            if (about.Attached == 0 || Rectangle.FromLTRB(about.Left, about.Top, about.Right, about.Bottom) != bounds) continue;
                            return about.Rotation > 1 ? null : From(adapter, found, bounds.Size);
                        }
                        finally { Free(ref found); }
                    }
                }
                finally { Free(ref adapter); }
            }
        }
        finally { Free(ref factory); }
    }

    static Duplicate? From(nint adapter, nint found, Size size)
    {
        nint newer = As(found, outputId), output;
        if (newer == 0) return null;
        var made = new Duplicate(size);
        try
        {
            if (!made.Start(adapter) || ((delegate* unmanaged<nint, nint, nint*, int>)Table(newer)[22])(newer, made.Device, &output) < 0) { made.Dispose(); return null; }
            made.output = output;
            return made;
        }
        finally { Free(ref newer); }
    }

    internal override bool Update()
    {
        // A primeira imagem pode demorar um pouco. Depois dela, nunca se espera.
        for (int tries = 0; tries < 10; tries++)
        {
            Info info; nint picture = 0;
            int result = ((delegate* unmanaged<nint, uint, Info*, nint*, int>)Table(output)[8])(output, Version == 0 ? 50u : 0u, &info, &picture);
            if (result == Nothing) { if (Version != 0) return true; continue; }
            if (result < 0) return false;
            try
            {
                if (info.Presented == 0) { if (Version != 0) return true; continue; }
                nint texture = As(picture, TextureId);
                if (texture == 0) return false;
                try { return Keep(texture); } finally { Free(ref texture); }
            }
            finally { Free(ref picture); ((delegate* unmanaged<nint, int>)Table(output)[14])(output); }
        }
        return false;
    }

    public override void Dispose() { Free(ref output); base.Dispose(); }
}
