using System.Drawing;

namespace AlvisHome.Tests;

static class ScreenTests
{
    static async Task<(FakeService, Pc, Pc, PcViewing)> Watch(TimeSpan? limit = null, Rights? rights = null, int monitors = 1)
    {
        var (service, a, b) = await HomeTests.Two(limit, monitors: monitors);
        b.Answer = rights ?? new(true, true, false);
        return (service, a, b, (PcViewing)await a.Node.View(a.See("ESTÚDIO")));
    }

    static async Task DiretoNaRede()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b;
        Check.That(view.Direct, "conexão direta");
        Frame? whole = null; Frame? part = null; int quiet = 0;
        view.Show = f => { if (f.Whole) whole = f; else if (f.Jpeg.IsEmpty) quiet++; else part = f; return Task.CompletedTask; };
        view.Refresh();
        await Check.Until(() => whole is not null && quiet > 2, "imagem inteira e depois parada");
        Check.That(whole!.Value.Width is 1600 && whole.Value.Height == 900, "tamanho");
        Check.Same((1600, 900), Jpeg(whole.Value), "JPEG");
        b.Screen.Step++;
        await Check.Until(() => part is not null, "só a parte que mudou");
        Check.That(part!.Value.X > 1300 && part.Value.Y > 800 && part.Value.Jpeg.Length < whole.Value.Jpeg.Length / 3, "região do relógio");
        Check.Same("SALA", b.Node.Shown.Single().Viewer.Name, "quem está vendo");
        await view.DisposeAsync();
        await Check.Until(() => b.Node.Shown.Length == 0, "fim dos dois lados");
        await Check.Until(() => b.Node.History.All.Any(h => h.Kind == "shown") && a.Node.History.All.Any(h => h.Kind == "view"), "histórico nos dois");
    }

    static async Task ReservaPelaInternet()
    {
        // Nenhum caminho direto a tempo: os dois passam para o Realtime.
        var (service, a, b, view) = await Watch(TimeSpan.Zero); using var _ = service; await using var __ = a; await using var ___ = b;
        Check.That(!view.Direct, "pela internet");
        int frames = 0; view.Show = f => { if (!f.Jpeg.IsEmpty) Interlocked.Increment(ref frames); return Task.CompletedTask; };
        view.Quality = Quality.High;
        for (int i = 0; i < 8; i++) { b.Screen.Step++; await Task.Delay(150); }
        await Check.Until(() => frames >= 4, "quadros");
        Check.That(service.Largest < 256 * 1024, "cabe no limite do serviço");
        lock (service.Heard) Check.That(service.Heard.Where(h => h.Event == "r").All(h => !h.Payload.ToJsonString().Contains("/9j/")), "imagem cifrada");
        await view.DisposeAsync();
        await Check.Until(() => b.Node.Shown.Length == 0, "fim dos dois lados");
    }

    static async Task AvisoAntesDaImagem()
    {
        var (service, a, b) = await HomeTests.Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        var visible = new TaskCompletionSource();
        b.Node.Warn = _ => visible.Task;
        await using var view = await a.Node.View(a.See("ESTÚDIO"));
        await Task.Delay(500);
        Check.Same(0, b.Screen.Reads, "nada lido antes do aviso");
        visible.SetResult();
        await Check.Until(() => b.Screen.Reads > 0, "começa depois do aviso");
    }

    static async Task ParadasPeloDono()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b;
        await Check.Until(() => b.Node.Shown.Length == 1, "aviso no PC");
        b.Node.StopShowing();
        Check.Same($"A pessoa deste {Here.Pc} parou a transmissão.", await view.Ended.WaitAsync(TimeSpan.FromSeconds(5)), "botão Parar");
        await using var second = await a.Node.View(a.See("ESTÚDIO"));
        b.Node.Grants.Remove(a.Node.Id);
        Check.Same($"O acesso a este {Here.Pc} foi retirado.", await second.Ended.WaitAsync(TimeSpan.FromSeconds(5)), "permissão retirada");
        await using var third = await a.Node.View(a.See("ESTÚDIO"));
        b.Node.Locked = true;
        Check.That((await third.Ended.WaitAsync(TimeSpan.FromSeconds(5))).Contains("bloquead"), "Windows bloqueado");
        Check.That((await Check.Fails<IOException>(() => a.Node.View(a.See("ESTÚDIO")), "bloqueado")).Message.Contains("bloquead"), "nem abre");
    }

    /// <summary>O motivo chega mesmo quando quem vê está mandando muita coisa na hora do fim.</summary>
    static async Task MotivoChegaComMouseEmMovimento()
    {
        for (int turn = 0; turn < 8; turn++)
        {
            var (service, a, b, view) = await Watch(rights: new(true, true, true)); using var _ = service; await using var __ = a; await using var ___ = b;
            using var over = new CancellationTokenSource();
            var typing = Task.Run(() => { while (!over.IsCancellationRequested) { for (int i = 0; i < 200; i++) view.Input(RemoteInput.Pointer(1, .5, .5)); Thread.Sleep(1); } });
            await Task.Delay(120); b.Node.StopShowing();
            Check.Same($"A pessoa deste {Here.Pc} parou a transmissão.", await view.Ended.WaitAsync(TimeSpan.FromSeconds(5)), $"motivo, vez {turn + 1}");
            over.Cancel(); await typing;
        }
    }

    static async Task MouseETecladoSoComPermissao()
    {
        var (service, a, b, view) = await Watch(monitors: 2); using var _ = service; await using var __ = a; await using var ___ = b;
        view.Input([9, 65]); view.Input(RemoteInput.Pointer(2, .5, .5));
        await Task.Delay(300);
        Check.Same(0, b.Typed.Count, "sem permissão, nada acontece");
        b.Node.Grants.Change(a.Node.Id, new(true, true, true));
        await Check.Until(() => view.Rights.Control, "aviso da mudança");
        view.Monitor = 1; int count = 0; view.Show = f => { count = f.Monitor; return Task.CompletedTask; };
        await Check.Until(() => count == 1, "segundo monitor");
        view.Input(RemoteInput.Pointer(2, 0, 1)); view.Input([9, 65]);
        await Check.Until(() => b.Typed.Count == 3, "clique e tecla");
        Check.That(b.Typed.ToArray() is [(1, 1920, 1079, 0), (2, 0, 0, 0), (9, 65, 0, 0)], "posição no monitor certo");
        // Perder a permissão solta o que ficou apertado.
        b.Node.Grants.Change(a.Node.Id, new(true, true, false));
        await Check.Until(() => b.Typed.Count == 5, "solta tecla e botão");
    }

    static async Task TelaProtegidaNaoDerruba()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b;
        b.Screen.Blocked = true; await Task.Delay(900);
        b.Screen.Blocked = false; b.Screen.Step++;
        bool back = false; view.Show = f => { back |= !f.Jpeg.IsEmpty; return Task.CompletedTask; };
        await Check.Until(() => back, "a imagem volta");
    }

    /// <summary>Uma tela inteira rolando: a pior situação para o ritmo.</summary>
    static async Task RitmoEscolhido()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b;
        b.Screen.Rolling = true; int frames = 0; view.Show = f => { if (!f.Jpeg.IsEmpty) Interlocked.Increment(ref frames); return Task.CompletedTask; };
        foreach (var (limit, least, most) in new[] { (15, 12, 17), (30, 25, 33), (60, 45, 66), (0, 45, 66) })
        {
            view.Limit = limit; await Task.Delay(300);
            int before = frames; var clock = System.Diagnostics.Stopwatch.StartNew(); await Task.Delay(1500);
            double rate = (frames - before) / clock.Elapsed.TotalSeconds; Console.WriteLine($"  pedido {limit}: {rate:0.0} quadros por segundo");
            // As máquinas do GitHub não têm placa de vídeo nem tempo garantido: lá só o teto é cobrado.
            Check.That(rate <= most && (rate >= least || Environment.GetEnvironmentVariable("CI") is not null), $"ritmo com {limit}: {rate:0.0}");
        }
    }

    static async Task CursorSeparadoDaImagem()
    {
        var (service, a, b) = await HomeTests.Two(monitors: 2); using var _ = service; await using var __ = a; await using var ___ = b;
        b.Screen.Spot = new(true, 960, 540, 7);
        await using var view = (PcViewing)await a.Node.View(a.See("ESTÚDIO"));
        int frames = 0; view.Show = f => { if (!f.Jpeg.IsEmpty) frames++; return Task.CompletedTask; };
        await Check.Until(() => frames > 0 && view.Pointer is { Visible: true, Shape: not null }, "lugar e desenho");
        Check.That(!b.Screen.Painted, "a imagem vem sem o cursor");
        Check.That(Math.Abs(view.Pointer.X - .5) < .001 && Math.Abs(view.Pointer.Y - .5) < .001 && view.Pointer.Shape is { Width: 2, Height: 3, HotX: 1, HotY: 1 } && view.Pointer.Shape.Data.All(p => p == 7) && view.Pointer.Across == 1920, "igual ao de lá");
        int before = frames; b.Screen.Spot = new(true, 1919, 0, 9);
        await Check.Until(() => view.Pointer.X == 1 && view.Pointer.Y == 0 && view.Pointer.Shape!.Data[0] == 9, "move e troca de desenho");
        Check.Same(before, frames, "mover o cursor não gasta quadros");
        b.Screen.Spot = new(true, 2000, 10, 9); await Check.Until(() => !view.Pointer.Visible, "no outro monitor, some");
        view.Monitor = 1; await Check.Until(() => view.Pointer is { Visible: true, Monitor: 1 }, "e aparece quando ele é aberto");
        b.Screen.Spot = null; b.Screen.Step++; await Check.Until(() => b.Screen.Painted, "sem saber do cursor, ele vai na imagem");
    }

    /// <summary>Uma conexão de memória, para um dos lados poder fazer o papel de uma versão antiga.</summary>
    sealed class Pipe(System.Threading.Channels.Channel<(byte, byte[])> send, System.Threading.Channels.Channel<(byte, byte[])> receive) : ILink
    {
        internal static (Pipe, Pipe) Pair() { var (a, b) = (System.Threading.Channels.Channel.CreateUnbounded<(byte, byte[])>(), System.Threading.Channels.Channel.CreateUnbounded<(byte, byte[])>()); return (new(a, b), new(b, a)); }
        public bool Direct => true;
        /// <summary>Milissegundos que o aviso de cancelamento leva para passar por esta conexão.</summary>
        internal int Slow;
        public Task Send(byte kind, ReadOnlyMemory<byte> body = default, CancellationToken stop = default) { if (Slow > 0 && stop.CanBeCanceled) stop.Register(() => Thread.Sleep(Slow)); send.Writer.TryWrite((kind, body.ToArray())); return Task.CompletedTask; }
        public async Task<(byte Kind, byte[] Body)> Receive(CancellationToken stop = default) { try { return await receive.Reader.ReadAsync(stop); } catch (System.Threading.Channels.ChannelClosedException e) { throw new IOException("fim", e); } }
        public ValueTask DisposeAsync() { send.Writer.TryComplete(); return ValueTask.CompletedTask; }
    }

    static async Task QuemVeAindaNaVersaoAntiga()
    {
        var (old, link) = Pipe.Pair(); var screen = new PaintedScreen("SALA") { Spot = new(true, 5, 5, 1) };
        var show = new Showing(new("x", "ANTIGO", "Windows Home|auto|op1|k", DateTimeOffset.UtcNow, DeviceKind.Home, "k"), link, new(true, false, false), screen, (_, _, _, _) => { }, new QuietClipboard(), new QuietSound()); var running = show.Run();
        int full = 0;
        for (int i = 0; i < 5; i++)
        {
            await old.Send(Say.Next, new byte[] { 0, 0, (byte)(i == 0 ? 1 : 0), 0 });
            (byte Kind, byte[] Body) got; do { got = await old.Receive(new CancellationTokenSource(5000).Token); Check.That(got.Kind != Say.Pointer, "nada que ela não conheça"); } while (got.Kind != Say.Frame);
            var frame = Frame.Unpack(got.Body); if (frame.Whole) full++; screen.Step++;
        }
        Check.That(full >= 1 && screen.Painted, "imagem inteira e com o cursor desenhado");
        show.Stop(); await running.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Ao parar, quem desenha pode terminar antes de a leitura saber do fim. A transmissão não pode ficar esperando o outro lado,
    /// que ficaria com a tela aberta por mais 15 segundos. O atraso no aviso torna certa uma corrida que é rara.
    /// </summary>
    static async Task PararNaoEsperaOOutroLado()
    {
        var (viewer, link) = Pipe.Pair(); link.Slow = 200;
        var screen = new PaintedScreen("SALA") { Spot = new(true, 5, 5, 1) };
        var show = new Showing(new("x", "OUTRO", "Windows Home|auto|op1|k", DateTimeOffset.UtcNow, DeviceKind.Home, "k"), link, new(true, false, false), screen, (_, _, _, _) => { }, new QuietClipboard(), new QuietSound()); var running = show.Run();
        for (int i = 0; i < 2; i++) await viewer.Send(Say.Next, new FrameRequest(0, 0, true, 0, true).Pack());
        await Task.Delay(300); screen.Spot = new(true, 9, 9, 1); await Task.Delay(100);
        show.Stop("fim"); await running.WaitAsync(TimeSpan.FromSeconds(3));
        while (true) { var (kind, body) = await viewer.Receive(new CancellationTokenSource(1000).Token); if (kind != Say.End) continue; Check.Same("fim", Say.Object(body).Text("reason"), "o motivo chega"); break; }
    }

    static async Task QuemMostraAindaNaVersaoAntiga()
    {
        var (link, old) = Pipe.Pair(); var limits = new List<byte>(); int frames = 0;
        await using var view = new PcViewing(new("x", "ANTIGO", "Windows Home|auto|op1|k", DateTimeOffset.UtcNow, DeviceKind.Home, "k"), link, new(true, false, true), new QuietClipboard(), new QuietSound(), _ => throw new InvalidOperationException()) { Sound = true };
        view.Input([9, 0xA2]); view.Input([9, (byte)'V']);
        view.Show = f => { frames++; return Task.CompletedTask; }; view.Limit = 30;
        // Como na 1.2: um pedido guardado no máximo, e só os quatro primeiros bytes lidos.
        var asked = new SemaphoreSlim(0, 1); using var over = new CancellationTokenSource();
        var reading = Task.Run(async () => { try { while (true) { var (kind, body) = await old.Receive(over.Token); if (kind != Say.Next) continue; lock (limits) limits.Add(body[1]); if (asked.CurrentCount == 0) asked.Release(); } } catch (Exception e) when (e is OperationCanceledException or IOException) { } });
        for (int i = 0; i < 20; i++) { Check.That(await asked.WaitAsync(3000), $"continua pedindo, vez {i + 1}"); await old.Send(Say.Frame, new Frame(false, 0, 1, 0, 0, 0, 0, default).Pack()); if (i == 9) view.Refresh(); }
        await Check.Until(() => frames == 20, "todos os quadros"); lock (limits) Check.That(limits.Contains(30), "o ritmo escolhido vale lá também");
        Check.That(!view.Pointer.Known, "cursor desconhecido"); over.Cancel(); await reading;
    }

    /// <summary>O tamanho escrito dentro do próprio JPEG.</summary>
    static (int, int) Jpeg(Frame frame)
    {
        var data = frame.Jpeg.Span;
        for (int at = 2; at + 9 < data.Length; at += 2 + data[at + 2] * 256 + data[at + 3])
            if (data[at + 1] is >= 0xC0 and <= 0xC2) return (data[at + 7] * 256 + data[at + 8], data[at + 5] * 256 + data[at + 6]);
        return default;
    }

#if WINDOWS
    /// <summary>Lê a tela real uma vez, só para saber se o Windows entrega a imagem. Nada é guardado.</summary>
    /// <summary>O cursor de texto do Windows inverte o fundo. Aqui ele vira preto com contorno branco, para aparecer sobre qualquer cor.</summary>
    static Task DesenhoDosCursores()
    {
        var screen = new DesktopScreen();
        foreach (var (id, name) in new[] { (32512, "seta"), (32513, "texto"), (32649, "mão") })
        {
            var shape = screen.Shape(LoadCursorW(0, id)) ?? throw new Exception("sem desenho: " + name);
            Check.That(shape.Width >= 32 && shape.HotX < shape.Width && shape.HotY < shape.Height, name + ": medidas");
            Check.That(shape.Data.Contains(-1) && shape.Data.Any(p => (uint)p >> 24 > 128 && (p & 0xFFFFFF) < 0x404040 && (p & 255) < 64 && (p >> 8 & 255) < 64) && shape.Data.Count(p => p == 0) > shape.Data.Length / 2, name + ": branco, preto e o resto transparente");
        }
        return Task.CompletedTask;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern nint LoadCursorW(nint instance, nint name);

    static Task CapturaDoWindows()
    {
        var screen = new DesktopScreen();
        using var image = screen.Capture(0);
        if (image is null) { Console.WriteLine("  (tela bloqueada: não conferido)"); return Task.CompletedTask; }
        Check.Same(screen.Bounds(0).Size, image.Size, "tamanho em pixels reais");
        var clock = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 20; i++) screen.Capture(0)!.Dispose();
        Console.WriteLine($"  {(image.Mark != 0 ? "pela placa de vídeo" : "pela cópia comum")}, {clock.Elapsed.TotalMilliseconds / 20:0.0} ms por leitura");
        using var slow = DesktopScreen.Slow(screen.Bounds(0), true)!; Check.Same(image.Size, slow.Size, "a reserva lê o mesmo tamanho");
        var frame = new ScreenEncoder(true).Encode(image, new(Quality.High), 1);
        Check.That(frame.Whole && frame.Jpeg.Length > 5000, "quadro");
        return Task.CompletedTask;
    }
#endif
}
