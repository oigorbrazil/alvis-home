using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>O som do Mac. A leitura usa a mesma permissão da tela e deixa de fora o que o próprio Alvis Home toca.</summary>
public sealed class SystemSound : ISound
{
    static readonly bool here = OperatingSystem.IsMacOS();
    public IDisposable? Listen(Action<short[]> heard) => here && Ear.Open(heard) is { } ear ? ear : null;
    public IDisposable? Play(SoundQueue queue) => here ? Mouth.Open(queue) : null;
}

/// <summary>O som que o macOS manda (SCStream). O fluxo precisa de uma tela, e aqui ela tem só dois pontos e quase não muda.</summary>
sealed class Ear : IDisposable
{
    readonly Action<short[]> heard; readonly GCHandle me; nint stream, output, queue; volatile bool over;

    Ear(Action<short[]> heard) { this.heard = heard; me = GCHandle.Alloc(this); output = Apple.Listener(GCHandle.ToIntPtr(me)); }

    internal static Ear? Open(Action<short[]> heard)
    {
        nint pool = Apple.objc_autoreleasePoolPush();
        try
        {
            if (Apple.Displays() is not { Length: > 0 } all || Apple.Filter(all[0], out _) is not (not 0 and var filter)) return null;
            var ear = new Ear(heard);
            ear.stream = Apple.SoundStream(filter, ear.output, out ear.queue, out _); Apple.objc_release(filter);
            if (ear.stream != 0) return ear;
            ear.Dispose(); return null;
        }
        finally { Apple.objc_autoreleasePoolPop(pool); }
    }

    internal void Take(nint sample) { if (!over && Apple.Samples(sample) is { Length: > 0 } piece) heard(piece); }

    public void Dispose()
    {
        if (over) return;
        over = true;
        nint pool = Apple.objc_autoreleasePoolPush();
        bool still = Apple.Halt(stream);
        Apple.Quiet(queue);
        if (stream != 0) Apple.objc_release(stream);
        Apple.Drop(queue);
        // Se o macOS não confirmou o fim, ele ainda pode chamar este objeto; então ele fica.
        if (still) { Apple.objc_release(output); me.Free(); }
        Apple.objc_autoreleasePoolPop(pool);
    }
}

/// <summary>A saída de som do Mac (Audio Queue), que segue sozinha a saída escolhida pela pessoa.</summary>
sealed unsafe partial class Mouth : IDisposable
{
    const string Toolbox = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox"; const int Block = SoundQueue.Rate / 100 * 4;
    [StructLayout(LayoutKind.Sequential)] struct Format { public double Rate; public uint Kind, Flags, Packet, Frames, Frame, Channels, Bits, Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Buffer { public uint Room; public void* Data; public uint Size; }
    [LibraryImport(Toolbox)] private static partial int AudioQueueNewOutput(Format* format, delegate* unmanaged<nint, nint, Buffer*, void> next, nint more, nint loop, nint mode, uint flags, nint* made);
    [LibraryImport(Toolbox)] private static partial int AudioQueueAllocateBuffer(nint queue, uint size, Buffer** made);
    [LibraryImport(Toolbox)] private static partial int AudioQueueEnqueueBuffer(nint queue, Buffer* buffer, uint count, nint about);
    [LibraryImport(Toolbox)] private static partial int AudioQueueStart(nint queue, nint when);
    [LibraryImport(Toolbox)] private static partial int AudioQueueStop(nint queue, byte now);
    [LibraryImport(Toolbox)] private static partial int AudioQueueDispose(nint queue, byte now);

    readonly SoundQueue sound; readonly GCHandle me; nint queue; volatile bool over;
    Mouth(SoundQueue sound) { this.sound = sound; me = GCHandle.Alloc(this); }

    internal static Mouth? Open(SoundQueue sound)
    {
        var mouth = new Mouth(sound); nint made = 0;
        // 'lpcm', inteiros com sinal, juntos.
        var format = new Format { Rate = SoundQueue.Rate, Kind = 0x6C70636D, Flags = 4 | 8, Packet = 4, Frames = 1, Frame = 4, Channels = 2, Bits = 16 };
        if (AudioQueueNewOutput(&format, &Next, GCHandle.ToIntPtr(mouth.me), 0, 0, 0, &made) != 0) { mouth.me.Free(); return null; }
        mouth.queue = made;
        for (int i = 0; i < 4; i++) { Buffer* buffer; if (AudioQueueAllocateBuffer(made, Block, &buffer) == 0) mouth.Fill(buffer); }
        if (AudioQueueStart(made, 0) == 0) return mouth;
        mouth.Dispose(); return null;
    }

    void Fill(Buffer* buffer)
    {
        if (over) return;
        buffer->Size = Block; sound.Read(new(buffer->Data, Block / 2)); AudioQueueEnqueueBuffer(queue, buffer, 0, 0);
    }
    [UnmanagedCallersOnly] static void Next(nint more, nint queue, Buffer* buffer) => (GCHandle.FromIntPtr(more).Target as Mouth)?.Fill(buffer);

    public void Dispose() { if (over) return; over = true; AudioQueueStop(queue, 1); AudioQueueDispose(queue, 1); me.Free(); }
}
