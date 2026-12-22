namespace AlvisHome;

/// <summary>A área de transferência do Mac. Versões novas do macOS podem perguntar à pessoa quando um app a lê.</summary>
public sealed class SystemClipboard : IClipboard
{
    /// <summary>Os testes do núcleo no Windows não têm o NSPasteboard.</summary>
    static readonly bool here = OperatingSystem.IsMacOS();
    static T Pool<T>(Func<T> use) { nint pool = Apple.objc_autoreleasePoolPush(); try { return use(); } finally { Apple.objc_autoreleasePoolPop(pool); } }

    public long Version => here ? Pool(() => (long)Apple.Tell(Apple.Board, "changeCount")) : 0;
    public Clip? Read() => here ? Pool(Apple.ReadBoard) : null;
    public bool Write(Clip clip) => here && Pool(() => Apple.WriteBoard(clip));
}
