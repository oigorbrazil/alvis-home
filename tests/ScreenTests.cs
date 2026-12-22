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
        Check.That(b.Node.History.All.Any(h => h.Kind == "shown") && a.Node.History.All.Any(h => h.Kind == "view"), "histórico nos dois");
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
    static Task CapturaDoWindows()
    {
        var screen = new DesktopScreen();
        using var image = screen.Capture(0);
        if (image is null) { Console.WriteLine("  (tela bloqueada: não conferido)"); return Task.CompletedTask; }
        Check.Same(screen.Bounds(0).Size, image.Size, "tamanho em pixels reais");
        var frame = new ScreenEncoder(true).Encode(image, new(Quality.High), 1);
        Check.That(frame.Whole && frame.Jpeg.Length > 5000, "quadro");
        return Task.CompletedTask;
    }
#endif
}
