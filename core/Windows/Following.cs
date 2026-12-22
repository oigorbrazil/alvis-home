using System.Drawing;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>Windows Graphics Capture: o Windows entrega cada imagem nova da tela, venha ela de qual placa vier.</summary>
sealed unsafe class Following(Size size) : Card(size.Width, size.Height)
{
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(nint name, in Guid id, out nint factory);
    [DllImport("combase.dll")] static extern int RoInitialize(int kind);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(nint text);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint device, out nint made);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(Point at, int otherwise);

    static readonly Guid interopId = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"), itemId = new("79c3f95b-31f7-4ec2-a464-632ef5d30760"), poolsId = new("589b103f-6bbc-5df5-a991-02e28b3b66d5"),
        dxgiId = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), deviceId = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670"), cursorId = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e"), borderId = new("f2cdd966-22ae-5ea1-9596-3a289344c3be"),
        rateId = new("67c0ea62-1f85-5061-925a-239be0ac09cb"), accessId = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1"), closeId = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");
    nint pool, session;

    static nint Factory(string name, in Guid id)
    {
        if (WindowsCreateString(name, name.Length, out nint text) < 0) return 0;
        try { return RoGetActivationFactory(text, id, out nint made) >= 0 ? made : 0; } finally { WindowsDeleteString(text); }
    }

    /// <summary>Nulo antes do Windows 11, que é quando a borda amarela passou a ser opcional.</summary>
    internal static new Following? Open(Rectangle bounds)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return null;
        RoInitialize(1);
        nint interop = 0, item = 0, pools = 0, dxgi = 0, plain = 0, device = 0, cursor = 0, border = 0, rate = 0;
        var made = new Following(bounds.Size); bool ready = false;
        try
        {
            if ((interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", interopId)) == 0 || (pools = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", poolsId)) == 0) return null;
            nint monitor = MonitorFromPoint(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), 0), found;
            fixed (Guid* id = &itemId) if (monitor == 0 || ((delegate* unmanaged<nint, nint, Guid*, nint*, int>)Table(interop)[4])(interop, monitor, id, &found) < 0) return null;
            item = found;
            if (!made.Start(0) || (dxgi = As(made.Device, dxgiId)) == 0 || CreateDirect3D11DeviceFromDXGIDevice(dxgi, out plain) < 0 || (device = As(plain, deviceId)) == 0) return null;
            // As medidas vão em um número só, largura embaixo e altura em cima, como a chamada do Windows as recebe.
            if (((delegate* unmanaged<nint, nint, int, int, long, nint*, int>)Table(pools)[6])(pools, device, 87, 2, (long)bounds.Height << 32 | (uint)bounds.Width, &found) < 0) return null;
            made.pool = found;
            if (((delegate* unmanaged<nint, nint, nint*, int>)Table(made.pool)[10])(made.pool, item, &found) < 0) return null;
            made.session = found;
            (cursor, border, rate) = (As(found, cursorId), As(found, borderId), As(found, rateId));
            if (cursor == 0 || Put(cursor, 0) < 0 || border == 0 || Put(border, 0) < 0) return null;
            // Sem isto, o Windows não passa de 60 imagens por segundo.
            if (rate != 0) ((delegate* unmanaged<nint, long, int>)Table(rate)[7])(rate, 10_000);
            return ((delegate* unmanaged<nint, int>)Table(found)[6])(found) >= 0 && (ready = true) ? made : null;
        }
        finally
        {
            foreach (nint one in new[] { interop, item, pools, dxgi, plain, device, cursor, border, rate }) { nint gone = one; Free(ref gone); }
            if (!ready) made.Dispose();
        }
        static int Put(nint to, byte value) => ((delegate* unmanaged<nint, byte, int>)Table(to)[7])(to, value);
    }

    internal override bool Update()
    {
        bool good = true;
        for (int tries = 0; tries < 60; tries++)
        {
            nint frame = 0;
            if (((delegate* unmanaged<nint, nint*, int>)Table(pool)[7])(pool, &frame) < 0) return false;
            if (frame == 0)
            {
                if (Version != 0 || !good) return good;
                Thread.Sleep(5); // Só a primeira imagem demora.
                continue;
            }
            nint surface = 0, access = 0, texture = 0;
            try
            {
                if (((delegate* unmanaged<nint, nint*, int>)Table(frame)[6])(frame, &surface) < 0 || (access = As(surface, accessId)) == 0) return false;
                fixed (Guid* id = &TextureId) if (((delegate* unmanaged<nint, Guid*, nint*, int>)Table(access)[3])(access, id, &texture) < 0) return false;
                good = Keep(texture);
            }
            finally { Free(ref texture); Free(ref access); Free(ref surface); Close(ref frame); }
        }
        return good && Version != 0;
    }

    static void Close(ref nint item)
    {
        if (item == 0) return;
        nint close = As(item, closeId);
        if (close != 0) ((delegate* unmanaged<nint, int>)Table(close)[6])(close);
        Free(ref close); Free(ref item);
    }

    public override void Dispose() { Close(ref session); Close(ref pool); base.Dispose(); }
}
