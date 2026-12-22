using System.Diagnostics;

namespace AlvisHome.Tests;

/// <summary>
/// Abre o AlvisHome.exe pronto, na bandeja, com o serviço falso e pastas próprias, e fala com ele de outro PC.
/// O outro PC só tem permissão de enviar arquivos: a tela real nunca é lida.
/// </summary>
static class Whole
{
    internal static async Task<int> Run(string file)
    {
        string folder = Path.Combine(Path.GetTempPath(), "alvis-home-programa-" + Guid.NewGuid().ToString("N"));
        using var service = new FakeService(); Process? program = null;
        try
        {
            await using var other = new Pc(service, "OUTRO"); other.Node.Start();
            await Check.Until(() => other.Node.State == NodeState.Online, "o outro PC conecta");

            // Prepara as pastas do programa como se a pessoa já tivesse entrado e liberado o outro PC.
            string home = Path.Combine(folder, "home"), inbox = Path.Combine(folder, "recebidos");
            new Vault(Path.Combine(folder, "conta")).Save("sessao", Pc.Session(service, Users.Ana));
            new Settings(home) { Name = "PROGRAMA", Folder = inbox, Tray = false };
            var grants = new Grants(new Vault(home)); grants.Open(Users.Ana);
            await other.Node.Refresh();
            var me = service.Rows.Single(r => ((string)r["name"]!).StartsWith("OUTRO"));
            grants.Allow(new Device((string)me["id"]!, "OUTRO", (string)me["system"]!, DateTimeOffset.UtcNow, DeviceKind.Home, ((string)me["system"]!).Split('|')[^1]), new(false, true, false));

            var clock = Stopwatch.StartNew();
            program = Open("--tray");
            await Check.Until(() => other.Node.Devices.Any(d => d.Name == "PROGRAMA"), "o programa entra na conta", 40);
            Console.WriteLine($"ok    abre e entra na conta em {clock.Elapsed.TotalSeconds:0.0} s");

            var data = new byte[9_000_000]; Random.Shared.NextBytes(data);
            var send = other.Node.Send(other.See("PROGRAMA"), [other.Make("foto da praia.jpg", data)]);
            await send.Finished.WaitAsync(TimeSpan.FromSeconds(40));
            Check.Same(TransferState.Done, send.State, "envio ao programa: " + send.Error);
            Check.That(File.ReadAllBytes(Path.Combine(inbox, "foto da praia.jpg")).AsSpan().SequenceEqual(data), "arquivo igual");
            Console.WriteLine($"ok    recebe um arquivo ({(send.Direct ? "direto" : "pelo serviço")})");

            var no = await Check.Fails<IOException>(async () => { await using var view = await other.Node.View(other.See("PROGRAMA"), _ => { }, new CancellationTokenSource(TimeSpan.FromSeconds(4)).Token); }, "ver a tela sem permissão").WaitAsync(TimeSpan.FromSeconds(12)).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result.Message : "ficou esperando a pessoa");
            Console.WriteLine($"ok    a tela não abre sem permissão ({no})");

            using (var second = Open("--tray")) Check.That(second.WaitForExit(15000) && second.ExitCode == 0, "o segundo se fecha");
            Check.That(!program.HasExited, "o primeiro continua aberto");
            await Check.Until(() => { program.Refresh(); return program.MainWindowHandle != 0; }, "abrir de novo mostra a janela");
            Console.WriteLine("ok    abrir de novo traz o que já estava aberto");

            program.CloseMainWindow();
            Check.That(program.WaitForExit(15000), "fecha pela janela"); Check.Same(0, program.ExitCode, "código de saída");
            Console.WriteLine("ok    fecha sem deixar nada aberto");
            return 0;
        }
        catch (Exception e) { Console.WriteLine("FALHA " + e); return 1; }
        finally
        {
            if (program is { HasExited: false }) program.Kill();
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { }
        }

        Process Open(string how)
        {
            var start = new ProcessStartInfo(file, how) { UseShellExecute = false };
            start.Environment["ALVIS_HOME_TESTE"] = $"{service.Service.Url}|{service.Service.Key}|{folder}";
            return Process.Start(start)!;
        }
    }
}
