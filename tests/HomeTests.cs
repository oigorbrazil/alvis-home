using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace AlvisHome.Tests;

static class HomeTests
{
    /// <summary>Dois PCs da mesma conta que já se enxergam.</summary>
    internal static async Task<(FakeService, Pc, Pc)> Two(TimeSpan? limit = null, TimeSpan? ask = null, int monitors = 1, string net = "rede-da-sala")
    {
        var service = new FakeService(); var a = new Pc(service, "SALA", limit: limit, ask: ask); var b = new Pc(service, "ESTÚDIO", limit: limit, ask: ask, monitors: monitors, net: net);
        a.Node.Start(); b.Node.Start();
        await Check.Until(() => a.Node.State == NodeState.Online && b.Node.State == NodeState.Online, "os dois na conta");
        await a.Node.Refresh();
        await Check.Until(() => a.Node.Devices.Length == 1 && b.Node.Devices.Length == 1, "os dois se veem");
        return (service, a, b);
    }

    /// <summary>Quem já está aberto vê um PC novo em poucos segundos, sem esperar a conferência de 30 s.</summary>
    static async Task PcNovoApareceNaHora()
    {
        using var service = new FakeService();
        await using var a = new Pc(service, "SALA"); await using var b = new Pc(service, "NOVO");
        a.Node.Start(); await Check.Until(() => a.Node.State == NodeState.Online, "o primeiro conecta");
        await Task.Delay(1000);
        b.Node.Start();
        await Check.Until(() => a.Node.Devices.Any(d => d.Name == "NOVO" && a.Node.Near(d)), "o novo aparece, já como na mesma rede", 6);
    }

    static async Task Painel()
    {
        var (service, a, b) = await Two(net: "outra-rede"); using var _ = service; await using var __ = a; await using var ___ = b;
        Check.Same("ESTÚDIO", a.Node.Devices[0].Name, "nome sem sufixo");
        Check.That(a.Node.Online(a.Node.Devices[0]), "disponível"); Check.That(!a.Node.Near(a.Node.Devices[0]), "em outra rede");
        Check.That(service.Rows.All(r => ((string)r["system"]!).Length <= 80 && ((string)r["system"]!).StartsWith("Windows Home|auto|op1|")), "linha que o Android entende");
        // Outros aparelhos: um PC só com o Alvis, o Alvis de um PC que já tem o Home e outra conta.
        void Row(string name, string system, string user = Users.Ana) { lock (service.Rows) service.Rows.Add(new() { ["id"] = Guid.NewGuid().ToString(), ["user_id"] = user, ["name"] = name, ["system"] = system, ["seen_at"] = DateTimeOffset.UtcNow.ToString("O") }); }
        Row("ESTÚDIO", "Windows 11"); Row("TRABALHO", "Pabcdefghijklmnop"); Row("INTRUSO", "Windows Home|auto|op1|" + new Identity().Public, Users.Beto);
        await a.Node.Refresh();
        Check.Same("ESTÚDIO,TRABALHO", string.Join(",", a.Node.Devices.Select(d => d.Name).Order()), "aparelhos no painel");
        Check.Same(DeviceKind.Alvis, a.See("TRABALHO").Kind, "sem o Home");
        await Check.Fails<IOException>(() => a.Node.View(a.See("TRABALHO")), "ver um PC sem o Home");
        await b.Node.DisposeAsync();
        await Check.Until(() => !a.Node.Online(a.See("ESTÚDIO")), "sai na hora", 5);
    }

    static async Task NaRede()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        await Check.Until(() => a.Node.Near(a.Node.Devices[0]) && b.Node.Near(b.Node.Devices[0]), "mesma rede");
    }

    static async Task LiberarUmaVez()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        b.Answer = null;
        var no = await Check.Fails<IOException>(() => a.Node.View(a.See("ESTÚDIO")), "recusado");
        Check.Same("ESTÚDIO não liberou o acesso.", no.Message, "motivo"); Check.Same(0, b.Screen.Reads, "nenhuma imagem lida");
        Check.That((await Check.Fails<IOException>(() => a.Node.View(a.See("ESTÚDIO")), "insistência")).Message.Contains("Espere"), "não pergunta de novo na hora");
        Check.Same(1, b.Asked.Count, "uma pergunta");
        await b.Reopen(); b.Node.Start(); b.Answer = new(true, true, false);
        await Check.Until(() => b.Node.State == NodeState.Online && b.Node.Devices.Length == 1 && a.Node.Online(a.See("ESTÚDIO")), "voltou");
        await (await a.Node.View(a.See("ESTÚDIO"))).DisposeAsync();
        await b.Reopen(); b.Node.Start(); b.Answer = null;
        await Check.Until(() => b.Node.State == NodeState.Online && b.Node.Devices.Length == 1, "voltou de novo");
        await using var again = await a.Node.View(a.See("ESTÚDIO"));
        Check.Same(2, b.Asked.Count, "depois de liberar, não pergunta mais");
        Check.Same(0, a.Asked.Count, "liberar é só de um lado");
    }

    static async Task ChaveNovaNaoHerdaPermissao()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        await (await a.Node.View(a.See("ESTÚDIO"))).DisposeAsync();
        // Alguém com a senha da conta troca a chave da linha de um aparelho já liberado.
        lock (service.Rows) service.Rows.Single(r => (string)r["id"]! == a.Node.Id)["system"] = "Windows Home|auto|op1|" + new Identity().Public;
        await b.Node.Refresh();
        Check.That(b.Node.Grants.For(b.Node.Devices[0]) is null, "permissão presa à chave");
        lock (service.Rows) service.Rows.Single(r => (string)r["id"]! == b.Node.Id)["system"] = "Windows Home|auto|op1|" + new Identity().Public;
        await a.Node.Refresh();
        await Check.Fails<KeyChanged>(() => a.Node.View(a.See("ESTÚDIO")), "o outro PC com outra chave");
    }

    static async Task RemovidoEmOutroAparelho()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        await using var view = await a.Node.View(a.See("ESTÚDIO"));
        await b.Node.Forget(b.See("SALA"));
        Check.That((await view.Ended.WaitAsync(TimeSpan.FromSeconds(5))) != "", "a tela fecha");
        await a.Node.Refresh();
        Check.Same(NodeState.Removed, a.Node.State, "estado"); Check.Same(1, service.Rows.Count, "não volta sozinho");
        await a.Reopen(); a.Node.Start(); await Task.Delay(400);
        Check.Same(NodeState.Removed, a.Node.State, "nem depois de reabrir");
        await a.Node.Rejoin();
        Check.Same(NodeState.Online, a.Node.State, "volta quando a pessoa pede");
    }

    static async Task SairDaConta()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        await a.Node.Leave();
        Check.Same(NodeState.SignedOut, a.Node.State, "estado"); Check.Same(1, service.Rows.Count, "linha apagada");
    }

    static async Task InternetCaiEVolta()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        service.Cut(); await Task.Delay(200);
        await using var view = await a.Node.View(a.See("ESTÚDIO"));
        Check.That(view.Direct, "direto depois da queda");
    }

    static async Task MensagemRepetidaNaoAbreNada()
    {
        var (service, a, b) = await Two(); using var _ = service; await using var __ = a; await using var ___ = b;
        await (await a.Node.View(a.See("ESTÚDIO"))).DisposeAsync();
        await Check.Until(() => b.Node.Shown.Length == 0, "fechou"); int reads = b.Screen.Reads;
        (string Topic, string Event, JsonNode Payload)[] all; lock (service.Heard) all = [.. service.Heard];
        foreach (var one in all) await service.Replay(one.Topic, one.Event, one.Payload);
        // Conteúdo trocado com o remetente certo também não passa.
        var forged = all.First(h => h.Event == "signal").Payload.DeepClone(); forged["data"] = Identity.Encode(RandomNumberGenerator.GetBytes(300));
        await service.Replay(all[0].Topic, "signal", forged);
        await Task.Delay(700);
        Check.Same(0, b.Node.Shown.Length, "nenhuma sessão nova"); Check.Same(reads, b.Screen.Reads, "nenhuma leitura");
        Check.Same(1, b.Asked.Count, "nenhuma pergunta nova");
    }
}
