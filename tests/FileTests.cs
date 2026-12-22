using System.Security.Cryptography;
using System.Text;

namespace AlvisHome.Tests;

static class FileTests
{
    static byte[] Noise(int size) => RandomNumberGenerator.GetBytes(size);
    static async Task<Transfer> Done(Transfer transfer) { await transfer.Finished.WaitAsync(TimeSpan.FromSeconds(60)); return transfer; }
    static string[] Leftovers(Pc pc) => Directory.Exists(pc.Inbox) ? [.. Directory.GetDirectories(pc.Inbox, ".alvis-part-*")] : [];

    static async Task ArquivosEPastas()
    {
        var (service, a, b) = await HomeTests.Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        byte[] big = Noise(23_000_000), text = Encoding.UTF8.GetBytes("olá");
        string one = a.Make("vídeo da festa.mp4", big), empty = a.Make("vazio.txt", []);
        a.Make("fotos/praia/1.jpg", text); a.Make("fotos/2.jpg", text); Directory.CreateDirectory(Path.Combine(a.Folder, "origem/fotos/sem nada"));
        File.SetLastWriteTimeUtc(one, new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc));
        var sent = await Done(a.Node.Send(a.See("ESTÚDIO"), [one, empty, Path.Combine(a.Folder, "origem", "fotos")]));
        Check.Same(TransferState.Done, sent.State, "envio " + sent.Error); Check.That(sent.Direct, "direto"); Check.Same(sent.Total, sent.Moved, "tudo confirmado");
        Check.That(File.ReadAllBytes(Path.Combine(b.Inbox, "vídeo da festa.mp4")).AsSpan().SequenceEqual(big), "conteúdo");
        Check.Same(new DateTime(2026, 3, 4, 5, 6, 7), File.GetLastWriteTimeUtc(Path.Combine(b.Inbox, "vídeo da festa.mp4")), "data");
        Check.That(File.Exists(Path.Combine(b.Inbox, "fotos/praia/1.jpg")) && Directory.Exists(Path.Combine(b.Inbox, "fotos/sem nada")) && File.Exists(Path.Combine(b.Inbox, "vazio.txt")), "pastas");
        // O mesmo nome não apaga o que já estava lá.
        File.WriteAllText(one, "outro");
        await Done(a.Node.Send(a.See("ESTÚDIO"), [one, Path.Combine(a.Folder, "origem", "fotos")]));
        await Check.Until(() => File.Exists(Path.Combine(b.Inbox, "vídeo da festa (2).mp4")) && Directory.Exists(Path.Combine(b.Inbox, "fotos (2)")), "cópia numerada");
        Check.Same(23_000_000L, new FileInfo(Path.Combine(b.Inbox, "vídeo da festa.mp4")).Length, "original intacto");
        Check.Same(0, Leftovers(b).Length, "sem sobras");
        Check.That(b.Node.Transfers.All(t => !t.Outgoing && t.State == TransferState.Done && t.Saved.Length > 0), "recebidos no painel");
    }

    static async Task PelaInternet()
    {
        var (service, a, b) = await HomeTests.Two(TimeSpan.Zero); using var _ = service; await using var __ = a; await using var ___ = b;
        var data = Noise(3_500_000);
        var sent = await Done(a.Node.Send(a.See("ESTÚDIO"), [a.Make("dados.bin", data)]));
        Check.Same(TransferState.Done, sent.State, "envio " + sent.Error); Check.That(!sent.Direct, "pela internet");
        Check.That(File.ReadAllBytes(Path.Combine(b.Inbox, "dados.bin")).AsSpan().SequenceEqual(data), "conteúdo");
    }

    static Task PerdaDosDados() => Queda("v");
    static Task PerdaDasConfirmacoes() => Queda("h");

    /// <summary>Uma mensagem se perde no caminho. Os dois lados precisam saber logo, e nada pode ficar com o nome final.</summary>
    static async Task Queda(string side)
    {
        var (service, a, b) = await HomeTests.Two(TimeSpan.Zero); using var _ = service; await using var __ = a; await using var ___ = b;
        var sending = a.Node.Send(a.See("ESTÚDIO"), [a.Make("filme.mkv", Noise(9_000_000))]);
        await Check.Until(() => sending.Moved > 1_000_000, "metade do caminho");
        int parts = 0; service.Drop = (_, name, p) => name == "r" && (string)p["s"]! == side && ++parts == 3;
        await Done(sending);
        Check.Same(TransferState.Failed, sending.State, "falha avisada");
        await Check.Until(() => b.Node.Transfers.All(t => !t.Active), "o outro lado também termina", 5);
        Check.That(!File.Exists(Path.Combine(b.Inbox, "filme.mkv")), "nenhum arquivo com o nome final"); Check.Same(0, Leftovers(b).Length, "sem sobras");
    }

    static async Task CancelarDosDoisLados()
    {
        var (service, a, b) = await HomeTests.Two(TimeSpan.Zero); using var _ = service; await using var __ = a; await using var ___ = b;
        var path = a.Make("grande.bin", Noise(12_000_000));
        var first = a.Node.Send(a.See("ESTÚDIO"), [path]);
        await Check.Until(() => first.Moved > 300_000, "andando"); first.Cancel(); await Done(first);
        Check.Same(TransferState.Stopped, first.State, "quem envia cancela");
        await Check.Until(() => b.Node.Transfers[0].State == TransferState.Failed, "o outro sabe");
        var second = a.Node.Send(a.See("ESTÚDIO"), [path]);
        await Check.Until(() => second.Moved > 300_000, "andando de novo"); b.Node.Transfers[0].Cancel(); await Done(second);
        Check.Same("O outro aparelho cancelou o recebimento.", second.Error, "quem recebe cancela");
        await Check.Until(() => Leftovers(b).Length == 0, "sem sobras");
        Check.That(!File.Exists(Path.Combine(b.Inbox, "grande.bin")), "nada gravado");
    }

    static async Task SoTelaNaoRecebeArquivos()
    {
        var (service, a, b) = await HomeTests.Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        b.Answer = new(true, false, false);
        await (await a.Node.View(a.See("ESTÚDIO"))).DisposeAsync();
        b.Answer = null;
        var sent = await Done(a.Node.Send(a.See("ESTÚDIO"), [a.Make("nota.txt", [1])]));
        Check.Same(TransferState.Failed, sent.State, "pergunta de novo, e a resposta foi não"); Check.Same(2, b.Asked.Count, "duas perguntas");
        Check.That(b.Node.Grants.All.Single().Rights == new Rights(true, false, false), "a permissão da tela continua");
    }

    static async Task NomesQueSaemDaPasta()
    {
        foreach (var bad in new[] { "..", "../x", "a/../x", "/x", "a//b", "C:/x", "a:b", "CON", "con.txt", "COM1.log", "nul", "x ", "x.", @"a\b", "a/lpt9", "", "a\0b", ".alvis-part-1", "COM¹" })
            await Check.Fails<IOException>(() => { FileReceiver.Clean(bad); return Task.CompletedTask; }, "nome " + bad);
        foreach (var good in new[] { "a.txt", "ação/ß.txt", "console.log", ".gitignore", "a b/c (2).tar.gz" }) Check.That(FileReceiver.Clean(good).Length > 0, good);
    }

    static async Task DoisArquivosComOMesmoNome()
    {
        var (service, a, b) = await HomeTests.Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        var sent = await Done(a.Node.Send(a.See("ESTÚDIO"), [a.Make("um/nota.txt", [1]), a.Make("dois/nota.txt", [2])]));
        Check.Same(TransferState.Done, sent.State, "envio " + sent.Error);
        Check.That(File.Exists(Path.Combine(b.Inbox, "nota.txt")) && File.Exists(Path.Combine(b.Inbox, "nota (2).txt")), "os dois chegaram");
    }
}
