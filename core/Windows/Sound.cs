using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>O som do Windows, pela saída padrão (WASAPI). Quando a pessoa troca de fone para caixa, a leitura muda junto.</summary>
public sealed unsafe class SystemSound : ISound
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { void Skip(); [PreserveSig] int GetDefault(int flow, int role, out IOutput device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOutput { [PreserveSig] int Activate(in Guid kind, uint where, nint options, [MarshalAs(UnmanagedType.IUnknown)] out object made); void Skip(); [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id); }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long length, long period, in Format format, nint session);
        [PreserveSig] int GetSize(out uint frames);
        void Skip1();
        [PreserveSig] int GetWaiting(out uint frames);
        void Skip2(); void Skip3(); void Skip4();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Skip5(); void Skip6();
        [PreserveSig] int GetService(in Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IReader { [PreserveSig] int Get(out short* data, out uint frames, out uint flags, out ulong place, out ulong time); [PreserveSig] int Release(uint frames); [PreserveSig] int Next(out uint frames); }
    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IWriter { [PreserveSig] int Get(uint frames, out short* data); [PreserveSig] int Release(uint frames, uint flags); }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Format { public short Kind, Channels; public int Rate, Bytes; public short Block, Bits, More; }

    static IOutput? Default(out string id)
    {
        id = "";
        var all = (IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        return all.GetDefault(0, 0, out var found) == 0 && found.GetId(out id) == 0 ? found : null;
    }

    static (IClient Client, T Service)? Open<T>(IOutput device, uint flags) where T : class
    {
        if (device.Activate(typeof(IClient).GUID, 23, 0, out var made) != 0 || made is not IClient client) return null;
        var format = new Format { Kind = 1, Channels = 2, Rate = SoundQueue.Rate, Bytes = SoundQueue.Rate * 4, Block = 4, Bits = 16 };
        // O próprio Windows converte entre o formato da placa e este.
        if (client.Initialize(0, flags | 0x88000000, 2_000_000, 0, format, 0) != 0 || client.GetService(typeof(T).GUID, out var service) != 0) return null;
        return client.Start() == 0 ? (client, (T)service) : null;
    }

    /// <summary>Uma linha própria que abre a saída de novo sempre que ela muda ou some.</summary>
    sealed class Worker : IDisposable
    {
        readonly ManualResetEventSlim over = new(); readonly Thread thread;
        internal Worker(Func<IOutput, Func<bool>?> open)
        {
            thread = new(() =>
            {
                while (!over.IsSet)
                {
                    try
                    {
                        if (Default(out var id) is { } device && open(device) is { } step)
                            for (long look = Environment.TickCount64; !over.Wait(8) && step();)
                                if (Environment.TickCount64 - look > 1500) { look = Environment.TickCount64; if (Default(out var now) is null || now != id) break; }
                    }
                    catch (Exception e) when (e is COMException or InvalidCastException) { }
                    over.Wait(500);
                }
            }) { IsBackground = true, Name = "alvis-som", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }
        public void Dispose() { over.Set(); if (thread != Thread.CurrentThread) thread.Join(2000); }
    }

    public IDisposable? Listen(Action<short[]> heard) => new Worker(device =>
    {
        if (Open<IReader>(device, 0x20000) is not var (client, reader)) return null;
        return () =>
        {
            while (true)
            {
                if (reader.Next(out uint waiting) != 0) return false;
                if (waiting == 0) return true;
                if (reader.Get(out var data, out uint frames, out uint flags, out _, out _) != 0) return false;
                // A marca 2 diz que é silêncio, e então os dados não valem.
                var piece = new short[frames * 2]; if ((flags & 2) == 0) new ReadOnlySpan<short>(data, piece.Length).CopyTo(piece);
                reader.Release(frames); heard(piece); GC.KeepAlive(client);
            }
        };
    });

    public IDisposable? Play(SoundQueue queue) => new Worker(device =>
    {
        if (Open<IWriter>(device, 0) is not var (client, writer) || client.GetSize(out uint size) != 0) return null;
        const uint ahead = SoundQueue.Rate * 40 / 1000;
        return () =>
        {
            if (client.GetWaiting(out uint waiting) != 0) return false;
            uint room = Math.Min(size - waiting, waiting < ahead ? ahead - waiting : 0);
            if (room == 0) return true;
            if (writer.Get(room, out var data) != 0) return false;
            queue.Read(new(data, (int)room * 2));
            return writer.Release(room, 0) == 0;
        };
    });
}
