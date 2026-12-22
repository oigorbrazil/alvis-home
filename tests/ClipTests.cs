namespace AlvisHome.Tests;

/// <summary>Copiar e colar entre dois aparelhos, sempre com áreas de transferência de mentira.</summary>
static class ClipTests
{
    static readonly byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Enumerable.Range(0, 700_000).Select(i => (byte)(i * 7))];

    static async Task<(FakeService, Pc, Pc, PcViewing)> Watch(TimeSpan? limit = null, bool control = true)
    {
        var (service, a, b) = await HomeTests.Two(limit); b.Answer = new(true, true, control);
        a.Board.Write(new("copiado antes")); b.Board.Write(new("de lá, antes"));
        return (service, a, b, (PcViewing)await a.Node.View(a.See("ESTÚDIO")));
    }
    static void Paste(Viewing view, byte with = 0xA2) { foreach (byte[] one in new byte[][] { [9, with], [9, (byte)'V'], [10, (byte)'V'], [10, with] }) view.Input(one); }
    static int Pastes(Pc pc) => pc.Typed.Count(t => t is (9, 'V', _, _));

    static async Task TextoEImagemNosDoisSentidos()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b; await using var ____ = view;
        await Task.Delay(500);
        Check.Same("de lá, antes", b.Board.Read()!.Text, "olhar não manda nada"); Check.Same("copiado antes", a.Board.Read()!.Text, "nem traz o que já estava lá");
        view.Input(RemoteInput.Pointer(1, .5, .5)); await Task.Delay(200); Check.Same("de lá, antes", b.Board.Read()!.Text, "mover o mouse também não");
        string there = ""; b.Emitted = (op, x) => { if (op == 9 && x == 'V') there = b.Board.Read()!.Text; };
        Paste(view); await Check.Until(() => Pastes(b) == 1, "colou"); Check.Same("copiado antes", there, "o texto chega antes da tecla");
        a.Board.Write(new("linha 1\r\nação €😀")); view.Input(RemoteInput.Pointer(4, .5, .5)); await Check.Until(() => b.Board.Read()!.Text == "linha 1\nação €😀", "um clique também leva, para o menu de colar");
        b.Board.Write(new("copiado lá")); await Check.Until(() => a.Board.Read()!.Text == "copiado lá", "o que é copiado lá vem");
        long quiet = b.Board.Version; Paste(view); await Task.Delay(400); Check.Same(quiet, b.Board.Version, "e não volta");
        b.Board.Write(new(Image: png)); await Check.Until(() => a.Board.Read()!.Image is not null, "imagem vem"); Check.That(a.Board.Read()!.Image!.AsSpan().SequenceEqual(png), "imagem igual");
        a.Board.Write(new(Image: [.. png, 1])); Paste(view); await Check.Until(() => b.Board.Read()!.Image?.Length == png.Length + 1, "imagem vai");
    }

    static async Task PelaInternet()
    {
        var (service, a, b, view) = await Watch(TimeSpan.Zero); using var _ = service; await using var __ = a; await using var ___ = b; await using var ____ = view;
        Check.That(!view.Direct, "pela internet"); await Task.Delay(700); var told = new List<string>(); view.Told += t => { lock (told) told.Add(t); };
        a.Board.Write(new(Image: png)); Paste(view); await Check.Until(() => b.Board.Read()!.Image is not null && Pastes(b) == 1, "imagem em partes", 20);
        Check.That(b.Board.Read()!.Image!.AsSpan().SequenceEqual(png) && service.Largest < 256 * 1024, "igual e dentro do limite do serviço");
        a.Board.Write(new(new string('a', ClipFlow.Online + 10))); Paste(view); await Check.Until(() => Pastes(b) == 2, "a tecla vai mesmo assim");
        lock (told) Check.That(told.Any(t => t.Contains("grande demais")), "e a pessoa fica sabendo");
    }

    static async Task SoComControle()
    {
        var (service, a, b, view) = await Watch(control: false); using var _ = service; await using var __ = a; await using var ___ = b; await using var ____ = view;
        await Task.Delay(300); Paste(view); b.Board.Write(new("segredo de lá")); await Task.Delay(500);
        Check.That(a.Board.Read()!.Text == "copiado antes" && b.Board.Read()!.Text == "segredo de lá", "sem controle, nada passa");
        b.Node.Grants.Change(a.Node.Id, new(true, true, true)); await Check.Until(() => view.Rights.Control, "liberado"); await Task.Delay(400);
        Check.Same("copiado antes", a.Board.Read()!.Text, "o que foi copiado antes de liberar não vem");
        b.Board.Write(new("depois")); await Check.Until(() => a.Board.Read()!.Text == "depois", "o que vem depois, sim");
        b.Node.Grants.Change(a.Node.Id, new(true, true, false)); await Check.Until(() => !view.Rights.Control, "retirado");
        b.Board.Write(new("de novo segredo")); await Task.Delay(400); Check.Same("depois", a.Board.Read()!.Text, "retirar para na hora");
    }

    /// <summary>Senha marcada por um gerenciador: só sai quando a pessoa manda colar, e chega marcada.</summary>
    static async Task Senhas()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b; await using var ____ = view;
        await Task.Delay(400); a.Board.Write(new Clip("senha-de-teste") { Secret = true });
        view.Input([9, 65]); view.Input([10, 65]); view.Input(RemoteInput.Pointer(2, .5, .5)); await Task.Delay(300); Check.Same("de lá, antes", b.Board.Read()!.Text, "digitar não leva");
        Paste(view); await Check.Until(() => b.Board.Read()! is { Text: "senha-de-teste", Secret: true }, "colar leva, ainda marcada");
        b.Board.Write(new Clip("outra") { Secret = true }); await Task.Delay(400); Check.Same("senha-de-teste", a.Board.Read()!.Text, "a de lá não vem sozinha");
    }

    static async Task ArquivosSaoColadosQuandoChegam()
    {
        var (service, a, b, view) = await Watch(); using var _ = service; await using var __ = a; await using var ___ = b; await using var ____ = view;
        await Task.Delay(400); var file = a.Make("fotos/praia.jpg", png); a.Board.Write(new(Files: [file]));
        view.Input([9, 65]); await Task.Delay(300); Check.Same(0, a.Node.Transfers.Length, "só ao colar"); view.Input([10, 65]);
        string there = ""; b.Emitted = (op, x) => { if (op == 9 && x == 'V') there = b.Board.Read()!.Files?.Single() ?? "nada"; };
        Paste(view); await Check.Until(() => Pastes(b) == 1, "colado depois de chegar"); Check.Same(Path.Combine(b.Inbox, "praia.jpg"), there, "o arquivo de lá");
        Check.That(File.ReadAllBytes(there).AsSpan().SequenceEqual(png), "conteúdo");
        Paste(view); await Check.Until(() => Pastes(b) == 2, "de novo"); Check.Same(1, a.Node.Transfers.Length, "sem enviar outra vez");
        // Mexer em outra coisa durante o envio: nada é colado no lugar errado.
        var told = new List<string>(); view.Told += t => { lock (told) told.Add(t); }; a.Board.Write(new(Files: [a.Make("grande.bin", new byte[60_000_000])])); Paste(view); view.Input(RemoteInput.Pointer(2, .1, .1));
        await Check.Until(() => { lock (told) return told.Any(t => t.Contains("só colar")); }, "avisa", 20); Check.Same(2, Pastes(b), "não cola sozinho");
    }

    static async Task PeloCartaoSemAbrirATela()
    {
        var (service, a, b) = await HomeTests.Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        async Task<Transfer> Go() { var one = a.Node.SendCopied(a.See("ESTÚDIO")); await one.Finished.WaitAsync(TimeSpan.FromSeconds(10)); Check.Same(TransferState.Done, one.State, one.Error); return one; }
        await Check.Fails<IOException>(() => Go(), "nada copiado");
        a.Board.Write(new("olá\r\nmundo")); await Go(); Check.Same("olá\nmundo", b.Board.Read()!.Text, "texto"); Check.That(b.Node.Transfers[0] is { Copied: true, Saved.Length: 0 }, "pronto para colar");
        a.Board.Write(new(Image: png)); await Go(); Check.That(b.Board.Read()!.Image!.AsSpan().SequenceEqual(png), "imagem");
        Check.That(!Directory.Exists(b.Inbox) || Directory.GetFileSystemEntries(b.Inbox).Length == 0, "nada fica na pasta");
        a.Board.Write(new(Files: [a.Make("um.txt", [1]), a.Make("dois.txt", [2, 2])])); await Go(); Check.That(b.Board.Read()!.Files is { Length: 2 } two && two.All(File.Exists), "arquivos");
        long before = b.Board.Version; var plain = a.Node.Send(a.See("ESTÚDIO"), [a.Make("tres.txt", [3])]); await plain.Finished; Check.Same(before, b.Board.Version, "um envio comum não mexe na área de transferência");
    }

    static Task PartesErradasNaoPassam()
    {
        var flow = new ClipFlow(null!, new QuietClipboard());
        byte[] Part(int at, int total, params byte[] data) => [1, .. BitConverter.GetBytes(at), .. BitConverter.GetBytes(total), .. data];
        foreach (var bad in new[] { Part(0, int.MaxValue, 0, 1), Part(0, -5, 0, 1), Part(3, 9, 1), Part(0, 2, 0, 1, 2), [1, 0], Part(0, 3, 1, 7, 7) })
            try { flow.Take(bad); throw new Exception("aceitou " + string.Join(",", bad)); } catch (IOException) { }
        return Task.CompletedTask;
    }
}
