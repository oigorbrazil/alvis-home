using System.Diagnostics;
using System.Drawing;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace AlvisHome;

/// <summary>A tela de outro aparelho aberta neste PC.</summary>
public abstract class Viewing(Device device) : IAsyncDisposable
{
    readonly TaskCompletionSource<string> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Device Device => device;
    public abstract bool Direct { get; }
    public Rights Rights { get; protected set; } = new(true, false, false);
    /// <summary>Recebe cada quadro. O próximo só é mostrado depois que este termina.</summary>
    public Func<Frame, Task>? Show { get; set; }
    public event Action? Changed;
    /// <summary>O motivo do fim, em palavras. Vazio quando foi a própria pessoa.</summary>
    public Task<string> Ended => ended.Task;
    internal bool Active => !ended.Task.IsCompleted;
    public virtual void Input(byte[] packet) { }
    protected void Tell() => Changed?.Invoke();
    internal void End(string reason) => ended.TrySetResult(reason);
    public abstract ValueTask DisposeAsync();
}

public sealed class PcViewing : Viewing
{
    readonly ILink link;
    readonly CancellationTokenSource stop = new();
    readonly Channel<byte[]> inputs = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly Task running;
    readonly Stopwatch clock = Stopwatch.StartNew();
    int frames; long bytes; bool whole = true;

    internal PcViewing(Device device, ILink link, Rights rights) : base(device)
    {
        (this.link, Rights) = (link, rights);
        running = Task.Run(Run);
    }

    public override bool Direct => link.Direct;
    public Quality Quality { get; set; }
    public int Limit { get; set; }
    public byte Monitor { get; set; }
    public double Fps { get; private set; }
    public double Rate { get; private set; }
    public void Refresh() => whole = true;

    public override void Input(byte[] packet) { if (Rights.Control) inputs.Writer.TryWrite(packet); }

    async Task Run()
    {
        string reason = "";
        var typing = Type();
        try
        {
            async Task Ask() { bool all = whole; whole = false; await link.Send(Say.Next, new FrameRequest(Quality, Limit, all, Monitor).Pack()); }
            await Ask();
            while (true)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                var (kind, body) = await link.Receive(limit.Token);
                if (kind == Say.End) { reason = Say.Object(body).Text("reason") is { Length: > 0 } why ? why : "O outro aparelho encerrou."; break; }
                if (kind == Say.Info) { var info = Say.Object(body); Rights = new(true, info.Flag("files"), info.Flag("control")); Tell(); continue; }
                if (kind != Say.Frame) continue;
                var frame = Frame.Unpack(body);
                bytes += body.Length; if (!frame.Jpeg.IsEmpty) frames++;
                if (clock.Elapsed.TotalSeconds >= 1)
                {
                    (Fps, Rate) = (frames / clock.Elapsed.TotalSeconds, bytes / clock.Elapsed.TotalSeconds);
                    (frames, bytes) = (0, 0); clock.Restart(); Tell();
                }
                // O próximo quadro já vem enquanto este é desenhado.
                var next = Ask();
                if (Show is { } show) await show(frame);
                await next;
            }
        }
        catch (OperationCanceledException) { reason = stop.IsCancellationRequested ? "" : "O outro aparelho parou de responder."; }
        catch (IOException e) { reason = stop.IsCancellationRequested ? "" : e.Message; }
        inputs.Writer.TryComplete();
        await typing;
        await link.Bye("");
        await link.DisposeAsync();
        End(reason);
    }

    async Task Type()
    {
        try
        {
            await foreach (var packet in inputs.Reader.ReadAllAsync())
                // De vários movimentos seguidos do mouse, só o último importa.
                if (packet[0] != 1 || !inputs.Reader.TryPeek(out var next) || next[0] != 1) await link.Send(Say.Input, packet);
        }
        catch (IOException) { }
    }

    public override async ValueTask DisposeAsync() { stop.Cancel(); await running; }
}

public sealed class PhoneViewing(Device device) : Viewing(device)
{
    readonly Lock turn = new();
    long started = Environment.TickCount64, last;
    Task drawing = Task.CompletedTask;
    internal string Ticket { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
    /// <summary>Ainda esperando a pessoa confirmar no celular.</summary>
    public bool Waiting => last == 0;
    public override bool Direct => false;

    internal void Take(byte[] jpeg)
    {
        bool first = Waiting;
        last = Environment.TickCount64;
        if (jpeg.Length > 0) lock (turn) if (drawing.IsCompleted && Show is { } show) drawing = show(new(true, 0, 1, 0, 0, 0, 0, jpeg));
        if (first) Tell();
    }

    internal void Expire()
    {
        long now = Environment.TickCount64;
        if (Waiting ? now - started > 120_000 : now - last > 12_000) End(Waiting ? "O celular não confirmou a tempo." : "O celular parou de responder.");
    }

    public override ValueTask DisposeAsync() { End(""); return ValueTask.CompletedTask; }
}

/// <summary>Este PC sendo visto por outro aparelho.</summary>
public sealed class Showing
{
    readonly CancellationTokenSource stop = new();
    readonly ILink link; readonly IScreenSource screen; readonly RemoteInput input; readonly Lock typing = new();
    readonly SemaphoreSlim asked = new(0, 1);
    FrameRequest request; string reason = $"A pessoa deste {Here.Pc} parou a transmissão.";
    Rights rights;

    internal Showing(Device viewer, ILink link, Rights rights, IScreenSource screen, Action<int, int, int, int> emit)
    {
        (Viewer, this.link, this.rights, this.screen) = (viewer, link, rights, screen);
        input = new(emit);
    }

    public Device Viewer { get; }
    public bool Direct => link.Direct;
    public bool Control => rights.Control;
    public DateTimeOffset Since { get; } = DateTimeOffset.Now;

    public bool Over => stop.IsCancellationRequested;
    public void Stop(string? why = null) { if (why is not null) reason = why; stop.Cancel(); }

    /// <summary>Uma permissão mudou enquanto a tela estava aberta.</summary>
    internal void Set(Rights? now)
    {
        if (now is not { Screen: true }) { Stop($"O acesso a este {Here.Pc} foi retirado."); return; }
        if (now == rights) return;
        rights = now;
        if (!now.Control) lock (typing) input.Release();
        _ = Tell();
    }

    async Task Tell()
    {
        try { await link.Json(Say.Info, new System.Text.Json.Nodes.JsonObject { ["files"] = rights.Files, ["control"] = rights.Control }); } catch (IOException) { }
    }

    internal async Task Run()
    {
        Task drawing = Task.CompletedTask, reading = Task.CompletedTask;
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        try
        {
            await Tell();
            drawing = Draw(over.Token);
            while (true)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                var receiving = link.Receive(limit.Token); reading = receiving;
                if (await Task.WhenAny(receiving, drawing) == drawing) { await drawing; break; }
                var (kind, body) = await receiving;
                if (kind == Say.End) { reason = ""; break; }
                if (kind == Say.Next) { request = FrameRequest.Unpack(body); if (asked.CurrentCount == 0) asked.Release(); }
                else if (kind == Say.Input && rights.Control) lock (typing) if (rights.Control) input.Accept(body, screen.Bounds(request.Monitor));
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
        catch (System.Runtime.InteropServices.ExternalException) { reason = $"Este {Here.Pc} não conseguiu ler a própria tela."; }
        finally
        {
            lock (typing) input.Release();
            over.Cancel();
            try { await reading; } catch (Exception e) when (e is IOException or OperationCanceledException) { }
            if (reason != "") await link.Bye(reason);
            await link.DisposeAsync();
            try { await drawing; } catch (Exception e) when (e is IOException or OperationCanceledException or System.Runtime.InteropServices.ExternalException) { }
        }
    }

    async Task Draw(CancellationToken over)
    {
        await Task.Yield();
        var encoder = new ScreenEncoder(link.Direct);
        while (true)
        {
            await asked.WaitAsync(over);
            await Task.Delay(encoder.Delay(request), over);
            var now = request; int count = screen.Count;
            if (now.Monitor >= count) now = now with { Monitor = 0 };
            using var pixels = screen.Capture(now.Monitor);
            over.ThrowIfCancellationRequested();
            // Sem imagem, a conexão continua: a tela de permissão do administrador passa em instantes.
            if (pixels is null) await Task.Delay(300, over);
            await link.Send(Say.Frame, (pixels is null ? new Frame(false, now.Monitor, count, 0, 0, 0, 0, default) : encoder.Encode(pixels, now, count)).Pack());
        }
    }
}
