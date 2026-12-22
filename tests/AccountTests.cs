using System.Diagnostics;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace AlvisHome.Tests;

static class AccountTests
{
    static (Vault, Account) Fresh(FakeService service)
    {
        var vault = new Vault(Path.Combine(Path.GetTempPath(), "alvis-home-teste-" + Guid.NewGuid().ToString("N")));
        return (vault, new(vault, service.Service));
    }

    static Task CofreGuardaEProtege()
    {
        var vault = new Vault(Path.Combine(Path.GetTempPath(), "alvis-home-teste-" + Guid.NewGuid().ToString("N")));
        vault.Save("teste", new JsonObject { ["segredo"] = "maçã" });
        Check.Same("maçã", vault.Read("teste").Text("segredo"), "valor");
        var raw = File.ReadAllText(Path.Combine(vault.Home, "teste.key"));
        // No Mac, o arquivo é protegido pela permissão, como o do Alvis.
        if (Here.Pc == "PC") Check.That(!raw.Contains("segredo"), "arquivo cifrado");
        Check.Same(1, Directory.GetFiles(vault.Home).Length, "sem sobras");
        vault.Remove("teste");
        Check.That(vault.Read("teste") is null, "apagado");
        Directory.Delete(vault.Home, true);
        return Task.CompletedTask;
    }

    static async Task CodigoPorEmail()
    {
        using var service = new FakeService(); var (vault, account) = Fresh(service);
        Check.Same("google,email", string.Join(",", await account.Offers()), "logins oferecidos");
        using var entry = await account.Begin("email", " ana@exemplo.test ");
        await Check.Fails<ServiceError>(() => account.Code(entry, "123"), "código curto");
        await Check.Fails<ServiceError>(() => account.Code(entry, "000000"), "código errado");
        await account.Code(entry, "482 913");
        Check.Same("Ana", account.Who?.Name, "nome");
        // O Alvis lê este arquivo: os campos dele precisam existir.
        foreach (var field in new[] { "device", "project", "access", "refresh", "until", "entered", "pendingRegistration" }) Check.That(account.Session![field] is not null, field);
        await account.Leave();
        Check.That(account.Who is null, "saiu");
        Directory.Delete(vault.Home, true);
    }

    static async Task LoginNoNavegador()
    {
        using var service = new FakeService(); var (vault, account) = Fresh(service);
        using var http = new HttpClient();
        using var entry = await account.Begin("google");
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(entry.Page).Query);
        Check.Same("google", query["provider"], "provedor"); Check.Same("s256", query["code_challenge_method"], "método");
        service.Challenge = query["code_challenge"]!;
        var back = query["redirect_to"]!;
        Check.That(back.StartsWith("http://127.0.0.1:") && back.Contains("/conta/"), "volta para este PC");
        Check.Same(404, (int)(await http.GetAsync(back[..^4] + "0000?code=roubado")).StatusCode, "endereço errado");
        var page = await http.GetStringAsync(back + "?code=codigo-do-navegador");
        Check.That(page.Contains("Login concluído"), "página final");
        await entry.Done;
        Check.Same(Users.Ana, account.Who?.Id, "conta");
        Directory.Delete(vault.Home, true);
    }

    static async Task LoginCancelado()
    {
        using var service = new FakeService(); var (_, account) = Fresh(service);
        using var http = new HttpClient(); using var entry = await account.Begin("google");
        await http.GetStringAsync(System.Web.HttpUtility.ParseQueryString(new Uri(entry.Page).Query)["redirect_to"] + "?error=access_denied");
        Check.Same("O login foi cancelado.", (await Check.Fails<ServiceError>(() => entry.Done, "cancelado")).Message, "motivo");
    }

    static async Task RenovaUmaVezSo()
    {
        using var service = new FakeService(); var (vault, first) = Fresh(service);
        vault.Save("sessao", Pc.Session(service, Users.Ana, lasts: 5));
        var second = new Account(new Vault(vault.Home), service.Service);
        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => (i % 2 == 0 ? first : second).Current()));
        Check.Same(1, service.Renewals, "renovações"); Check.Same(0, service.Refusals, "recusas");
        Check.Same(1, all.Select(s => s.Text("access")).Distinct().Count(), "todos com o mesmo token");
        Directory.Delete(vault.Home, true);
    }

    /// <summary>A trava é a do Alvis: o `sqlite3` do Python precisa enxergar que ela está ocupada.</summary>
    static async Task TravaIgualADoAlvis()
    {
        string python = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Python\Python313\python.exe");
        if (!File.Exists(python)) { Console.WriteLine("  (sem Python: não conferido)"); return; }
        var vault = new Vault(Path.Combine(Path.GetTempPath(), "alvis-home-teste-" + Guid.NewGuid().ToString("N")));
        const string script = "import sqlite3,sys\ndb=sqlite3.connect(sys.argv[1],timeout=0.2,isolation_level=None)\ntry:\n db.execute('BEGIN IMMEDIATE');print('livre')\nexcept sqlite3.OperationalError:\n print('ocupada')";
        async Task<string> Try()
        {
            var start = new ProcessStartInfo(python) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-I", "-c", script, Path.Combine(vault.Home, "turn.sqlite3") }) start.ArgumentList.Add(a);
            using var run = Process.Start(start)!;
            return (await run.StandardOutput.ReadToEndAsync()).Trim();
        }
        using (vault.Take()) Check.Same("ocupada", await Try(), "com o Home renovando");
        Check.Same("livre", await Try(), "depois");
        Directory.Delete(vault.Home, true);
    }

    static async Task SessaoEncerradaNoServico()
    {
        using var service = new FakeService(); var (vault, account) = Fresh(service);
        var kept = Pc.Session(service, Users.Ana, lasts: 5); kept["refresh"] = "nao-existe"; vault.Save("sessao", kept);
        Check.Same("signed_out", (await Check.Fails<Refused>(() => account.Current(), "encerrada")).Code, "código");
        Check.That(account.Who is null, "sem conta");
        Directory.Delete(vault.Home, true);
    }

    static async Task SemInternetNaoApagaASessao()
    {
        var service = new FakeService(); var (vault, account) = Fresh(service);
        vault.Save("sessao", Pc.Session(service, Users.Ana, lasts: 5)); service.Dispose();
        await Check.Fails<ServiceError>(() => account.Current(), "sem serviço");
        Check.Same("Ana", account.Who?.Name, "sessão guardada");
        Directory.Delete(vault.Home, true);
    }
}
