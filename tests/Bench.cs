using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;

namespace AlvisHome.Tests;

#if WINDOWS
/// <summary>Uma tela desenhada, para nenhum teste ler a tela real.</summary>
sealed class PaintedScreen(string name, int count = 1) : IScreenSource
{
    internal int Reads, Step;
    internal bool Blocked;
    public int Count => count;
    public Rectangle Bounds(int monitor) => new(monitor * 1920, 0, 1920, 1080);
    /// <summary>Nulo faz o papel de um sistema que não sabe do cursor.</summary>
    internal PointerSpot? Spot;
    internal bool Painted;
    public PointerSpot? Pointer => Spot;
    public PointerShape? Shape(long id) => id == 100 ? PointerShape.Arrow : new(2, 3, 1, 1, [.. Enumerable.Repeat((int)id, 6)]);
    public Pixels? Capture(int monitor, long seen = 0, bool pointer = true)
    {
        Interlocked.Increment(ref Reads);
        Painted = pointer;
        if (Blocked) return null;
        if (Rolling) return Roll(monitor, seen);
        // A marca só muda com o passo, como na placa de vídeo.
        long mark = monitor * 1000 + Step + 1; if (mark == seen) return Pixels.Same;
        var made = new Pixels(1920, 1080) { Mark = mark }; Images.Over(made.Data, 1920, new(0, 0, 1920, 1080), image => Paint(image, monitor)); return made;
    }

    /// <summary>A tela inteira rolando sem parar, como um texto longo em um monitor de 144 Hz.</summary>
    internal bool Rolling;
    int[]? still;
    Pixels Roll(int monitor, long seen)
    {
        long mark = Stopwatch.GetTimestamp() * 144 / Stopwatch.Frequency; if (mark == seen) return Pixels.Same;
        if (still is null) { var one = new int[1920 * 1080]; Images.Over(one, 1920, new(0, 0, 1920, 1080), image => { Paint(image, monitor); using var draw = Graphics.FromImage(image); using var font = new Font("Segoe UI", 13); for (int i = 0; i < 40; i++) draw.DrawString(string.Concat(Enumerable.Repeat($"linha {i} de um texto comprido, ", 8)), font, Brushes.Black, 20, i * 27); }); still = one; }
        var made = new Pixels(1920, 1080) { Mark = mark }; int from = (int)(mark * 5 % 1080) * 1920;
        still.AsSpan(from).CopyTo(made.Data); still.AsSpan(0, from).CopyTo(made.Data.AsSpan(still.Length - from));
        return made;
    }

    void Paint(Bitmap image, int monitor)
    {
        using var draw = Graphics.FromImage(image);
        draw.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using var sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1920, 1080), monitor == 0 ? Color.FromArgb(38, 60, 92) : Color.FromArgb(80, 52, 40), Color.FromArgb(150, 170, 176), 65f);
        draw.FillRectangle(sky, 0, 0, 1920, 1080);
        draw.FillRectangle(Brushes.WhiteSmoke, 300, 180, 1100, 660);
        draw.FillRectangle(Brushes.Gainsboro, 300, 180, 1100, 44);
        using var font = new Font("Segoe UI", 30); using var small = new Font("Segoe UI", 16);
        draw.DrawString($"{name} · monitor {monitor + 1}", font, Brushes.Black, 340, 260);
        for (int i = 0; i < 9; i++) draw.FillRectangle(Brushes.LightGray, 344, 350 + i * 44, 480 + i * 53 % 420, 14);
        draw.FillRectangle(Brushes.Black, 0, 1032, 1920, 48);
        draw.DrawString($"passo {Step}", small, Brushes.White, 1760, 1040);
    }
}

#endif

/// <summary>Um PC de mentira: pastas próprias, a mesma conta falsa e nenhum acesso à rede.</summary>
sealed class Pc : IAsyncDisposable
{
    internal readonly string Folder = Path.Combine(Path.GetTempPath(), "alvis-home-teste-" + Guid.NewGuid().ToString("N"));
    internal readonly PaintedScreen Screen;
    internal readonly ConcurrentQueue<(int Op, int X, int Y, int Delta)> Typed = new();
    internal readonly QuietClipboard Board = new(); internal readonly FakeSound Sound = new(); internal Action<int, int>? Emitted;
    internal readonly List<AccessRequest> Asked = [];
    internal Rights? Answer = new(true, true, false);
    internal HomeNode Node;
    readonly FakeService service; readonly NodeOptions options;

    internal Pc(FakeService service, string name, string user = Users.Ana, int monitors = 1, TimeSpan? limit = null, TimeSpan? ask = null, string net = "rede-da-sala", bool signed = true)
    {
        (this.service, Screen) = (service, new(name, monitors));
        options = new()
        {
            Home = Path.Combine(Folder, "home"), AccountHome = Path.Combine(Folder, "conta"), Service = service.Service, Screen = Screen, Loopback = true,
            Emit = (op, x, y, d) => { Emitted?.Invoke(op, x); Typed.Enqueue((op, x, y, d)); }, Clipboard = Board, Sound = Sound, Marks = _ => [net], MayShow = () => true, MayControl = () => true, DirectLimit = limit ?? TimeSpan.FromSeconds(2.5), AskLimit = ask ?? TimeSpan.FromSeconds(20),
        };
        if (signed) SignIn(user);
        new Settings(options.Home) { Name = name, Folder = Path.Combine(Folder, "recebidos") };
        Node = Build();
    }

    internal void SignIn(string user) => new Vault(options.AccountHome).Save("sessao", Session(service, user));
    internal static System.Text.Json.Nodes.JsonObject Session(FakeService service, string user, double lasts = 3600)
    {
        var login = service.Login(user);
        return new()
        {
            ["device"] = Guid.NewGuid().ToString(), ["project"] = service.Service.Url, ["access"] = login["access_token"]!.DeepClone(), ["refresh"] = login["refresh_token"]!.DeepClone(),
            ["until"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + lasts, ["user"] = new System.Text.Json.Nodes.JsonObject { ["id"] = user, ["email"] = "ana@exemplo.test", ["name"] = "Ana" },
        };
    }

    HomeNode Build() => new(options)
    {
        Ask = async (request, stop) => { lock (Asked) Asked.Add(request); await Task.Delay(50, stop); return Answer; },
    };
    /// <summary>Fecha e abre o programa, com as mesmas pastas.</summary>
    internal async Task Reopen() { await Node.DisposeAsync(); Node = Build(); }

    internal string Inbox => Node.Settings.Folder;
    internal Device See(string name) => Node.Devices.First(d => d.Name == name);
    internal string Make(string path, byte[] data) { var full = Path.Combine(Folder, "origem", path); Directory.CreateDirectory(Path.GetDirectoryName(full)!); File.WriteAllBytes(full, data); return full; }

    public async ValueTask DisposeAsync()
    {
        await Node.DisposeAsync();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}

static class Check
{
    internal static void That(bool good, string what) { if (!good) throw new Exception("esperado: " + what); }
    internal static void Same<T>(T want, T got, string what) { if (!EqualityComparer<T>.Default.Equals(want, got)) throw new Exception($"{what}: esperado “{want}”, veio “{got}”"); }
    internal static async Task Until(Func<bool> done, string what, int seconds = 15)
    {
        var clock = Stopwatch.StartNew();
        while (!done()) { if (clock.Elapsed.TotalSeconds > seconds) throw new Exception("não aconteceu a tempo: " + what); await Task.Delay(20); }
    }
    internal static async Task<T> Fails<T>(Func<Task> work, string what) where T : Exception
    {
        try { await work(); } catch (T e) { return e; }
        throw new Exception("devia falhar: " + what);
    }
}
