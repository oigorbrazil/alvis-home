using System.Drawing;
using System.Runtime.InteropServices;

namespace AlvisHome;

public sealed class DesktopScreen : IScreenSource
{
    // Mais do que a qualidade alta usa seria jogado fora logo depois.
    const int Wide = 2560, Tall = 1600;
    static readonly TimeSpan rest = TimeSpan.FromSeconds(5);
    readonly Lock turn = new();
    readonly Dictionary<(uint Display, bool Pointer), Flow> flows = [];
    readonly Timer idle;

    // Sem ninguém vendo, o macOS para de mandar a tela e tira o aviso de gravação.
    public DesktopScreen() => idle = new(_ => Rest());
    internal void Rest() { lock (turn) { foreach (var flow in flows.Values) flow.Dispose(); flows.Clear(); } }

    public static bool MayShow => Apple.SeesScreen;
    public static bool MayControl => Apple.UsesMouse;
    /// <summary>O que o macOS disse na última leitura que não deu certo.</summary>
    internal string Problem { get; private set; } = "";
    /// <summary>A última leitura veio do fluxo contínuo, e não de uma foto.</summary>
    internal bool Flowing { get; private set; }

    static uint Pick(int monitor) => Apple.Displays() is { Length: > 0 } all ? all[Math.Clamp(monitor, 0, all.Length - 1)] : 0;
    public int Count => Math.Max(1, Apple.Displays().Length);
    /// <summary>O lugar da tela na mesa, na medida que o mouse usa. Em uma tela Retina, há mais pontos do que isso.</summary>
    public Rectangle Bounds(int monitor)
    {
        var at = Apple.CGDisplayBounds(Pick(monitor));
        return new((int)at.X, (int)at.Y, (int)at.Width, (int)at.Height);
    }

    public Pixels? Capture(int monitor, long seen = 0, bool pointer = true)
    {
        nint pool = Apple.objc_autoreleasePoolPush();
        try
        {
            lock (turn)
            {
                idle.Change(rest, Timeout.InfiniteTimeSpan);
                uint display = Pick(monitor);
                if (display == 0) return null;
                var (w, h) = Apple.Pixels(display);
                double scale = Math.Min(1, Math.Min((double)Wide / w, (double)Tall / h));
                (w, h) = (Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
                if (flows.TryGetValue((display, pointer), out var flow) && (flow.Width != w || flow.Height != h || flow.Ended && Environment.TickCount64 > flow.Again)) { flow.Dispose(); flows.Remove((display, pointer)); flow = null; }
                if (flow is null)
                {
                    nint filter = Apple.Filter(display, out var problem);
                    if (filter == 0) { Problem = problem; return null; }
                    flows[(display, pointer)] = flow = new(filter, w, h, pointer);
                }
                Flowing = !flow.Ended && flow.Ready();
                if (Flowing) return flow.Read(seen);
                Problem = flow.Problem;
                nint image = Apple.Photo(flow.Filter, w, h, pointer, out var why);
                if (image == 0) { Problem = why; return null; }
                try { var made = new Pixels(w, h); Apple.Draw(image, made.Data, w, h); return made; }
                finally { Apple.CGImageRelease(image); }
            }
        }
        finally { Apple.objc_autoreleasePoolPop(pool); }
    }

    // ---- Cursor -------------------------------------------------------------------------------------------

    PointerShape? shape; long version;
    readonly Lock drawing = new();

    /// <summary>O macOS não numera os cursores, então o desenho é lido e comparado com o anterior.</summary>
    public PointerSpot? Pointer
    {
        get
        {
            nint pool = Apple.objc_autoreleasePoolPush();
            try
            {
                var (x, y) = Apple.Mouse();
                lock (drawing)
                {
                    long now = Environment.TickCount64;
                    if (now >= next)
                    {
                        next = now + 60;
                        if (Apple.Cursor() is { } found && (shape is null || found.Width != shape.Width || found.Height != shape.Height || found.HotX != shape.HotX || found.HotY != shape.HotY || !found.Data.AsSpan().SequenceEqual(shape.Data))) { shape = found; version++; }
                    }
                    return new(Apple.CGCursorIsVisible() != 0, (int)x, (int)y, version);
                }
            }
            finally { Apple.objc_autoreleasePoolPop(pool); }
        }
    }
    long next;
    public PointerShape? Shape(long id) { lock (drawing) return id == version ? shape : null; }
}

/// <summary>
/// Uma tela que o macOS manda sozinho sempre que muda (SCStream). Pedir uma foto a cada quadro, como antes, não passava de uns dez por segundo.
/// Só a última imagem fica guardada, e ainda na memória do sistema; os pontos são copiados quando alguém pede.
/// </summary>
sealed unsafe class Flow : IDisposable
{
    readonly Lock turn = new(); readonly GCHandle me; readonly ManualResetEventSlim first = new();
    nint stream, output, queue, last; long version; bool over;
    internal nint Filter { get; private set; }
    internal readonly int Width, Height;
    internal readonly long Again = Environment.TickCount64 + 5000;
    internal bool Ended { get; private set; }
    internal string Problem { get; private set; } = "";

    /// <summary>Fica com o filtro e o solta no fim.</summary>
    internal Flow(nint filter, int width, int height, bool pointer)
    {
        (Filter, Width, Height) = (filter, width, height);
        me = GCHandle.Alloc(this);
        output = Apple.Listener(GCHandle.ToIntPtr(me));
        stream = Apple.Stream(filter, width, height, pointer, output, out queue, out var problem);
        if (stream == 0) (Ended, Problem) = (true, problem);
    }

    /// <summary>A primeira imagem leva um instante. Se ela não vier, a tela é lida por fotos.</summary>
    internal bool Ready()
    {
        if (Volatile.Read(ref version) == 0 && !first.Wait(2000)) { Ended = true; Problem = "O macOS não mandou a tela."; }
        return !Ended && version != 0;
    }

    internal void Take(nint picture)
    {
        lock (turn)
        {
            if (over) return;
            Apple.CFRetain(picture);
            if (last != 0) Apple.CFRelease(last);
            last = picture; version = version == 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : version + 1;
        }
        first.Set();
    }
    internal void Stop(string why) { Problem = why; Ended = true; first.Set(); }

    internal Pixels Read(long seen)
    {
        nint picture; long mark;
        lock (turn) { if (version == seen) return Pixels.Same; picture = last; mark = version; Apple.CFRetain(picture); }
        try
        {
            var made = new Pixels(Width, Height) { Mark = mark };
            Apple.Copy(picture, made.Data, Width, Height);
            return made;
        }
        finally { Apple.CFRelease(picture); }
    }

    public void Dispose()
    {
        lock (turn) { if (over) return; over = true; if (last != 0) Apple.CFRelease(last); last = 0; }
        nint going = stream, heard = output, line = queue, filter = Filter; stream = output = queue = Filter = 0;
        // O macOS ainda pode entregar uma imagem até confirmar a parada. O que ela usa só é solto depois disso.
        _ = Task.Run(() => { if (!Apple.Halt(going)) return; Apple.Quiet(line); foreach (nint one in new[] { going, heard, filter }) if (one != 0) Apple.objc_release(one); Apple.Drop(line); me.Free(); });
    }
}

/// <summary>As operações de imagem que o codificador usa.</summary>
static class Images
{
    /// <summary>Os testes deste núcleo no Windows põem aqui outro gerador de JPEG.</summary>
    internal static Action<int[], int, Rectangle, int, MemoryStream>? Stand;

    internal static void Save(int[] data, int width, Rectangle part, int quality, MemoryStream output)
    {
        if (Stand is { } other) { other(data, width, part, quality, output); return; }
        nint image = Apple.Image(data, width, part);
        try { Apple.Jpeg(image, quality / 100d, output); } finally { Apple.CGImageRelease(image); }
    }
}
