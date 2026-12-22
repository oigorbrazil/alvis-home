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
    int frames, shown; long bytes; bool whole = true; Quality quality; int limit; byte monitor;

    internal PcViewing(Device device, ILink link, Rights rights) : base(device)
    {
        (this.link, Rights) = (link, rights);
        running = Task.Run(Run);
    }

    public override bool Direct => link.Direct;
    public Quality Quality { get => quality; set { quality = value; Refresh(); } }
    /// <summary>Os quadros por segundo pedidos. Zero deixa com o outro aparelho.</summary>
    public int Limit { get => limit; set { limit = value; _ = Notify(); } }
    public byte Monitor { get => monitor; set { monitor = value; Refresh(); } }
    /// <summary>O cursor do outro aparelho. As versões até a 1.2 o mandam dentro da imagem, e aqui ele fica desconhecido.</summary>
    public RemotePointer Pointer { get; private set; } = new();
    public event Action? Pointed;
    public double Fps { get; private set; }
    public double Rate { get; private set; }
    public void Refresh() { whole = true; _ = Notify(); }

    FrameRequest Wanted(bool notice) => new(quality, link.Direct || limit == 0 ? limit : Math.Min(limit, FrameRequest.Online), Interlocked.Exchange(ref whole, false), monitor, true, notice);
    Task Ask() => link.Send(Say.Next, Wanted(false).Pack());
    /// <summary>Uma escolha nova vale já, mesmo com a tela do outro lado parada.</summary>
    async Task Notify()
    {
        if (Volatile.Read(ref shown) == 0) return;
        try { await link.Send(Say.Next, Wanted(true).Pack()); } catch (IOException) { }
    }

    public override void Input(byte[] packet) { if (Rights.Control) inputs.Writer.TryWrite(packet); }

    async Task Run()
    {
        string reason = "";
        var typing = Type();
        try
        {
            // Dois pedidos: enquanto um quadro é desenhado aqui, o outro aparelho já lê, comprime e manda o seguinte.
            await Ask(); await Ask();
            while (true)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                var (kind, body) = await link.Receive(limit.Token);
                if (kind == Say.End) { reason = Say.Object(body).Text("reason") is { Length: > 0 } why ? why : "O outro aparelho encerrou."; break; }
                if (kind == Say.Info) { var info = Say.Object(body); Rights = new(true, info.Flag("files"), info.Flag("control")); Tell(); continue; }
                if (kind == Say.Pointer) { Pointer = PointerWire.Read(Pointer, body); Pointed?.Invoke(); continue; }
                if (kind != Say.Frame) continue;
                shown = 1;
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
            {
                // De vários movimentos seguidos do mouse, só o último importa.
                if (packet[0] == 1 && inputs.Reader.TryPeek(out var next) && next[0] == 1) continue;
                await link.Send(Say.Input, packet);
                // Pela internet, cada movimento gasta mensagens do serviço.
                if (packet[0] == 1 && !link.Direct) await Task.Delay(50);
            }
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
    readonly SemaphoreSlim asked = new(0);
    readonly System.Collections.Concurrent.ConcurrentQueue<long> travelling = new();
    readonly Lock asking = new(); FrameRequest request; bool whole, modern; double trip; string reason = $"A pessoa deste {Here.Pc} parou a transmissão.";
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
        Task drawing = Task.CompletedTask, reading = Task.CompletedTask, pointing = Task.CompletedTask;
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        CancellationTokenSource? limit = null;
        try
        {
            await Tell();
            // Linhas próprias, porque as duas esperam por tempos curtos e exatos.
            drawing = Task.Factory.StartNew(() => Draw(over.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            pointing = Task.Factory.StartNew(() => Point(over.Token), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            while (true)
            {
                limit?.Dispose(); limit = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(15));
                var receiving = link.Receive(limit.Token); reading = receiving;
                if (await Task.WhenAny(receiving, drawing) == drawing) { await drawing; break; }
                var (kind, body) = await receiving;
                if (kind == Say.End) { reason = ""; break; }
                if (kind == Say.Next) Take(body);
                else if (kind == Say.Input && rights.Control) lock (typing) if (rights.Control) input.Accept(body, screen.Bounds(request.Monitor));
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
        catch (System.Runtime.InteropServices.ExternalException) { reason = $"Este {Here.Pc} não conseguiu ler a própria tela."; }
        finally
        {
            lock (typing) input.Release();
            over.Cancel();
            // Só aqui, e não ao sair do laço: quem desenha pode acabar antes de este aviso chegar à leitura, que então nunca terminaria.
            limit?.Cancel();
            try { await reading; } catch (Exception e) when (e is IOException or OperationCanceledException) { }
            limit?.Dispose();
            if (reason != "") await link.Bye(reason);
            await link.DisposeAsync();
            foreach (var one in new[] { drawing, pointing })
                try { await one; } catch (Exception e) when (e is IOException or OperationCanceledException or System.Runtime.InteropServices.ExternalException) { }
        }
    }

    void Take(byte[] body)
    {
        var next = FrameRequest.Unpack(body);
        lock (asking) { whole |= next.Whole; request = next; modern |= body.Length > 4; }
        if (next.Notice) return;
        if (travelling.TryDequeue(out long left) && left != 0) Volatile.Write(ref trip, Stopwatch.GetElapsedTime(left).TotalMilliseconds);
        // Quem vê nunca tem mais de dois pedidos abertos. O que passar disso não acumula.
        if (asked.CurrentCount < 2) asked.Release();
    }

    FrameRequest Wanted(int count)
    {
        lock (asking) return request with { Whole = whole, Monitor = request.Monitor < count ? request.Monitor : (byte)0, Apart = request.Apart && screen.Pointer is not null };
    }

    void Draw(CancellationToken over)
    {
        using var pace = new Pace();
        var encoder = new ScreenEncoder(link.Direct);
        var clock = Stopwatch.StartNew(); double due = 0; var sending = Task.CompletedTask;
        while (true)
        {
            asked.Wait(over);
            if (Interlocked.Exchange(ref trip, 0) is > 0 and var took) encoder.Travelled(took, request);
            double since = clock.Elapsed.TotalMilliseconds; bool sharp = false; Frame frame;
            while (true)
            {
                pace.Wait(due - clock.Elapsed.TotalMilliseconds, over);
                int count = screen.Count; var now = Wanted(count); double period = now.Period(link.Direct);
                // O próximo horário conta a partir do anterior, para um atraso pequeno não virar quadro perdido.
                double began = clock.Elapsed.TotalMilliseconds; due = Math.Max(due + period, began);
                using var pixels = screen.Capture(now.Monitor, encoder.Seen(now), !now.Apart);
                over.ThrowIfCancellationRequested();
                // Sem imagem, a conexão continua: a tela de permissão do administrador passa em instantes.
                if (pixels is null) { pace.Wait(300, over); frame = new(false, now.Monitor, count, 0, 0, 0, 0, default); break; }
                if (pixels == Pixels.Same) due = began + Math.Min(period, 4);
                else
                {
                    if (now.Whole) lock (asking) whole = false;
                    frame = encoder.Encode(pixels, now, count);
                    if (!frame.Jpeg.IsEmpty) break;
                    // Quem não sabe dizer se a tela mudou precisa ler tudo de novo; com ela parada, isso acontece menos vezes.
                    if (pixels.Mark == 0) due = Math.Max(due, began + 40);
                }
                // Com a tela parada, a resposta espera a próxima mudança em vez de ir vazia a cada instante.
                double quiet = clock.Elapsed.TotalMilliseconds - since;
                if (quiet > 350 && !sharp && encoder.Sharpen(count) is { } better) { frame = better; break; }
                if (quiet > (!modern ? 250 : link.Direct ? 500 : 2000)) { frame = new(false, now.Monitor, count, 0, 0, 0, 0, default); break; }
            }
            // O quadro anterior termina de sair antes; enquanto este viaja, o próximo já é preparado.
            Finish(sending, over);
            travelling.Enqueue(frame.Jpeg.IsEmpty ? 0 : Stopwatch.GetTimestamp());
            sending = link.Send(Say.Frame, frame.Pack());
            // Se a transmissão acabar aqui, ninguém mais espera por este envio.
            _ = sending.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    static void Finish(Task sending, CancellationToken over)
    {
        try { sending.Wait(over); } catch (AggregateException e) when (e.InnerException is { } why) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(why); }
    }

    /// <summary>O cursor vai por fora da imagem: chega antes do quadro e não faz a tela inteira ser lida de novo.</summary>
    void Point(CancellationToken over)
    {
        using var pace = new Pace();
        byte[] sent = []; long drawn = long.MinValue; int tick = 0; double wait = link.Direct ? 8 : 100;
        while (true)
        {
            pace.Wait(wait, over);
            var now = Wanted(screen.Count);
            if (!now.Apart || screen.Pointer is not { } at) continue;
            var bounds = screen.Bounds(now.Monitor);
            if (at.Visible && at.Shape != drawn && tick++ % 4 == 0)
            {
                drawn = at.Shape;
                if (screen.Shape(at.Shape) is { } shape) Finish(link.Send(Say.Pointer, PointerWire.Draw(shape, bounds), over), over);
            }
            var place = PointerWire.Place(at, bounds, now.Monitor);
            if (place.AsSpan().SequenceEqual(sent)) continue;
            Finish(link.Send(Say.Pointer, sent = place, over), over);
        }
    }
}
