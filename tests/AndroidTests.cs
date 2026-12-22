using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace AlvisHome.Tests;

/// <summary>O núcleo do app Android, no Java deste PC, falando com o Home do Windows de verdade.</summary>
sealed class Pocket : IAsyncDisposable
{
    static readonly Lazy<string> code = new(Compile);
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Java(string tool) => Path.Combine(Environment.GetEnvironmentVariable("JAVA_HOME") ?? throw new Exception("defina JAVA_HOME com um JDK 21"), "bin", tool);
    static string Sdk(string file) => Path.Combine(Environment.GetEnvironmentVariable("ANDROID_HOME") ?? Path.Combine(Local, "AppData/Local/OpusAgent-Android"), file);
    static string Socket => Path.Combine(Local, ".opus-android-signing/nv-2.14.jar");

    static string Compile()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "android/core"))) root = Path.GetDirectoryName(root) ?? throw new Exception("pasta android/core não encontrada");
        var made = Path.Combine(Path.GetTempPath(), "alvis-home-java-" + Environment.ProcessId);
        Directory.CreateDirectory(made);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(made, true); } catch (IOException) { } };
        // Compilado contra o Android, como no APK, e executado aqui com o mesmo formato de JSON.
        var start = new ProcessStartInfo(Java("javac.exe"), ["--release", "11", "-encoding", "UTF-8", "-cp", Sdk("android-35/android.jar") + ";" + Socket, "-d", made,
            .. Directory.GetFiles(Path.Combine(root, "android/core"), "*.java"), Path.Combine(root, "android/test/Probe.java")]) { RedirectStandardError = true, CreateNoWindow = true };
        using var build = Process.Start(start)!;
        var said = build.StandardError.ReadToEnd();
        build.WaitForExit();
        return build.ExitCode == 0 ? made : throw new Exception(said);
    }

    readonly Process process;
    internal readonly ConcurrentQueue<JsonObject> Said = new();
    int read;

    internal Pocket(FakeService service, string user = Users.Ana)
    {
        var session = user == "" ? "" : Identity.Encode(Encoding.UTF8.GetBytes(Pc.Session(service, user).ToJsonString()));
        process = Process.Start(new ProcessStartInfo(Java("java.exe"), ["--add-opens", "java.base/java.net=ALL-UNNAMED", "-Xshare:auto", "-cp", $"{code.Value};{Sdk("json.jar")};{Socket}",
            "app.alvis.home.Probe", service.Service.Url, service.Service.Key, session])
        { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true })!;
        process.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) Said.Enqueue(JsonNode.Parse(line)!.AsObject()); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) Console.WriteLine("  java: " + line); };
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
    }

    internal void Say(params string[] order) { process.StandardInput.WriteLine(string.Join('\t', order)); process.StandardInput.Flush(); }

    /// <summary>A próxima resposta com este campo. As anteriores ficam para trás.</summary>
    internal async Task<JsonObject> Next(string field, Func<JsonObject, bool>? which = null, int seconds = 15)
    {
        JsonObject? found = null;
        await Check.Until(() =>
        {
            for (; read < Said.Count; read++)
            {
                var one = Said.ElementAt(read);
                if (one.ContainsKey("failed") && field != "failed") throw new Exception("java: " + one.ToJsonString());
                if (one.ContainsKey(field) && which?.Invoke(one) != false) { read++; found = one; return true; }
            }
            return false;
        }, $"resposta “{field}” do celular", seconds);
        return found!;
    }

    internal async Task<JsonObject> Ask(string field, params string[] order) { Say(order); return await Next(field); }

    /// <summary>Repete a pergunta até a resposta servir.</summary>
    internal async Task Until(string order, Func<JsonObject, bool> good, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!good(await Ask(order, order))) { if (clock.Elapsed.TotalSeconds > 15) throw new Exception("não aconteceu a tempo: " + what); await Task.Delay(100); }
    }
    internal Task Sees(string name) => Until("devices", all => all["devices"]!.AsArray().Any(d => (string)d!["name"]! == name && (bool)d["online"]!), "o celular vê " + name);

    public async ValueTask DisposeAsync()
    {
        process.StandardInput.Close();
        using var limit = new CancellationTokenSource(5000);
        try { await process.WaitForExitAsync(limit.Token); } catch (OperationCanceledException) { process.Kill(); }
        process.Dispose();
    }
}

static class AndroidTests
{
    static async Task<(FakeService, Pc, Pocket)> Pair(Rights? rights = null, TimeSpan? ask = null, int monitors = 1)
    {
        var service = new FakeService();
        var pc = new Pc(service, "ESTÚDIO", monitors: monitors, ask: ask) { Answer = rights ?? new(true, true, false) };
        pc.Node.Start();
        await Check.Until(() => pc.Node.State == NodeState.Online, "PC na conta");
        var phone = new Pocket(service);
        phone.Say("start");
        await phone.Sees("ESTÚDIO");
        return (service, pc, phone);
    }

    static async Task Painel()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc;
        await using (phone)
        {
            await Check.Until(() => pc.Node.Devices.Any(d => d.Name == "Celular da Ana"), "o PC mostra o celular");
            var row = pc.See("Celular da Ana");
            Check.Same(DeviceKind.Pocket, row.Kind, "tipo no PC");
            Check.That(pc.Node.Online(row), "disponível no PC");
            Check.That((await Check.Fails<IOException>(() => pc.Node.View(row), "ver o Home do celular")).Message.Contains("não mostra a tela"), "motivo claro");
            // O app Alvis no mesmo celular é outra linha da conta. O painel mostra um cartão só, o que mostra a tela.
            using var alvis = new Identity();
            lock (service.Rows) service.Rows.Add(new() { ["id"] = Guid.NewGuid().ToString(), ["user_id"] = Users.Ana, ["name"] = "Celular da Ana", ["system"] = Device.Android + alvis.Public, ["seen_at"] = DateTimeOffset.UtcNow.ToString("O") });
            await pc.Node.Refresh();
            Check.Same(DeviceKind.Phone, pc.Node.Devices.Single(d => d.Name == "Celular da Ana").Kind, "um cartão por celular");
        }
        // Ao fechar, o celular avisa. Sem o aviso, ele ficaria disponível por mais de um minuto.
        await Check.Until(() => !pc.Node.Devices.Any(d => d.Kind == DeviceKind.Pocket && pc.Node.Online(d)), "saiu", 5);
    }

    static async Task VerATela()
    {
        var (service, pc, phone) = await Pair(monitors: 2); using var _ = service; await using var __ = pc; await using var ___ = phone;
        phone.Say("view", "ESTÚDIO");
        await phone.Next("step", s => ((string)s["step"]!).StartsWith("Confirme em ESTÚDIO"));
        var open = await phone.Next("open");
        Check.That((bool)open["direct"]! && !(bool)open["control"]!, "direto e sem controle");
        Check.Same("Celular da Ana", pc.Asked.Single().Device.Name, "quem pediu");
        phone.Say("monitor", "1");
        var whole = await phone.Next("frame", f => (bool)f["frame"]! && (int)f["monitor"]! == 1);
        Check.That((bool)whole["jpeg"]! && (int)whole["w"]! == 1600 && (int)whole["h"]! == 900 && (int)whole["count"]! == 2, "imagem inteira do segundo monitor");
        pc.Screen.Step++;
        var part = await phone.Next("frame", f => !(bool)f["frame"]!);
        Check.That((int)part["x"]! > 1300 && (int)part["y"]! > 800, "só a parte que mudou");
        phone.Say("type", "não");
        await Task.Delay(300);
        Check.Same(0, pc.Typed.Count, "sem permissão, nada é digitado");
        // A permissão muda com a tela aberta.
        pc.Node.Grants.Change(pc.See("Celular da Ana").Id, new(true, true, true));
        await phone.Next("changed", c => (bool)c["control"]!);
        phone.Say("point", "2", "0.5", "0.5"); phone.Say("point", "3", "0.5", "0.5"); phone.Say("point", "8", "0.5", "0.5", "-120"); phone.Say("type", "ção €"); phone.Say("press", "13");
        await Check.Until(() => pc.Typed.Any(t => t is (10, 13, _, _)), "comandos");
        Check.That(pc.Typed.Any(t => t.Op == 2) && pc.Typed.Any(t => t.Op == 3) && pc.Typed.Any(t => t is (8, _, _, -120)), "clique e roda");
        Check.Same("ção €", string.Concat(pc.Typed.Where(t => t.Op == 11).Select(t => (char)t.X)), "texto com acentos");
        pc.Node.StopShowing("Ana parou de mostrar a tela.");
        Check.Same("Ana parou de mostrar a tela.", (string)(await phone.Next("ended"))["ended"]!, "motivo");
        // A segunda vez não pergunta.
        phone.Say("view", "ESTÚDIO");
        await phone.Next("open"); await phone.Next("frame");
        Check.Same(1, pc.Asked.Count, "liberado uma vez");
        phone.Say("end");
        Check.Same("", (string)(await phone.Next("ended"))["ended"]!, "fim sem motivo");
        await Check.Until(() => pc.Node.Shown.Length == 0, "fim no PC");
    }

    static async Task Som() { foreach (var relay in new[] { false, true }) {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        if (relay) phone.Say("relay"); phone.Say("view", "ESTÚDIO"); await phone.Next("open"); await Task.Delay(300); Check.Same(0, pc.Sound.Ears, "só quando o celular pede");
        phone.Say("sound", "1"); await Check.Until(() => pc.Sound.Ears == 1, "ouvindo"); var playing = pc.Sound.Tone(440, 1600);
        var got = await phone.Next("sound"); Check.That((int)got["hertz"]! is > 425 and < 455 && (int)got["peak"]! is > 15000 and < 18500, "a mesma nota e o mesmo volume: " + got.ToJsonString());
        await playing; phone.Say("sound", "0"); await Check.Until(() => pc.Sound.Ears == 0, "desligado");
    } }

    static async Task PelaInternet()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        phone.Say("relay"); phone.Say("view", "ESTÚDIO");
        Check.That(!(bool)(await phone.Next("open"))["direct"]!, "pela internet");
        for (int i = 0; i < 4; i++) { pc.Screen.Step++; await phone.Next("frame"); }
        phone.Say("end"); await phone.Next("ended");
        var data = new byte[900_000]; new Random(4).NextBytes(data);
        phone.Say("send", "ESTÚDIO", pc.Make("foto.jpg", data));
        Check.Same("DONE", (string)(await phone.Next("sent", seconds: 40))["sent"]!, "envio");
        Check.That(File.ReadAllBytes(Path.Combine(pc.Inbox, "foto.jpg")).SequenceEqual(data), "conteúdo");
        Check.That(service.Largest < 256 * 1024, "cabe no limite do serviço");
    }

    static async Task Arquivos()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        var data = new byte[30_000_000]; new Random(5).NextBytes(data);
        phone.Say("send", "ESTÚDIO", pc.Make("a/vídeo da praia.mp4", data), pc.Make("a/nota.txt", [1, 2, 3]), pc.Make("b/nota.txt", [4]), pc.Make("vazio.bin", []), pc.Make("print 20_doispontos_31.png", [9]));
        var sent = await phone.Next("sent", seconds: 40);
        Check.Same("DONE", (string)sent["sent"]!, "envio: " + sent["error"]);
        Check.That(File.ReadAllBytes(Path.Combine(pc.Inbox, "vídeo da praia.mp4")).SequenceEqual(data), "conteúdo grande");
        // Nomes repetidos e com sinais que o Windows recusa chegam assim mesmo.
        Check.Same("nota (2).txt|nota.txt|print 20_31.png|vazio.bin|vídeo da praia.mp4", string.Join('|', Directory.GetFiles(pc.Inbox).Select(Path.GetFileName).Order(StringComparer.Ordinal)), "nomes");
        Check.Same(1, (await phone.Ask("history", "history"))["history"]!.AsArray().Count, "histórico");
        pc.Node.Grants.Change(pc.See("Celular da Ana").Id, new(true, false, false)); pc.Answer = null;
        phone.Say("send", "ESTÚDIO", pc.Make("c.txt", [1]));
        sent = await phone.Next("sent");
        Check.That((string)sent["sent"]! == "FAILED" && ((string)sent["error"]!).Contains("não liberou"), "motivo da recusa: " + sent["error"]);
    }

    static async Task Cancelar()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        phone.Say("relay");
        phone.Say("send", "ESTÚDIO", pc.Make("grande.bin", new byte[20_000_000]));
        await Check.Until(() => pc.Node.Transfers.Any(t => t.Moved > 0), "começou");
        phone.Say("cancel");
        Check.Same("STOPPED", (string)(await phone.Next("sent"))["sent"]!, "cancelado no celular");
        await pc.Node.Transfers[0].Finished.WaitAsync(TimeSpan.FromSeconds(10));
        Check.Same("O envio foi cancelado.", pc.Node.Transfers[0].Error, "motivo no PC");
        Check.Same(0, Directory.GetFileSystemEntries(pc.Inbox).Length, "nada pela metade");
        // Do outro lado: o PC cancela.
        phone.Say("send", "ESTÚDIO", pc.Make("grande.bin", new byte[20_000_000]));
        await Check.Until(() => pc.Node.Transfers.Length == 2 && pc.Node.Transfers.Any(t => t.Active && t.Moved > 0), "começou de novo");
        pc.Node.Transfers.First(t => t.Active).Cancel();
        var sent = await phone.Next("sent");
        Check.Same("O outro aparelho cancelou o recebimento.", (string)sent["error"]!, "motivo no celular");
    }

    static async Task DesistirEnquantoEspera()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        var asked = new TaskCompletionSource(); var gone = new TaskCompletionSource();
        pc.Node.Ask = async (_, stop) => { asked.SetResult(); try { await Task.Delay(-1, stop); } catch (OperationCanceledException) { gone.SetResult(); throw; } return null; };
        phone.Say("view", "ESTÚDIO");
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        phone.Say("stop");
        Check.Same("Stopped", (string)(await phone.Next("failed"))["type"]!, "parou no celular");
        await gone.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    static async Task ChaveDoPcMudou()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        phone.Say("view", "ESTÚDIO"); await phone.Next("open"); phone.Say("end"); await phone.Next("ended");
        using var other = new Identity();
        lock (service.Rows) service.Rows.First(r => ((string)r["system"]!).StartsWith(Device.Prefix))["system"] = Device.Prefix + other.Public;
        phone.Say("rest"); await Task.Delay(500); phone.Say("start"); await phone.Until("state", s => (string)s["state"]! == "ONLINE", "voltou");
        phone.Say("view", "ESTÚDIO");
        Check.Same("KeyChanged", (string)(await phone.Next("failed"))["type"]!, "não conecta a uma chave desconhecida");
    }

    static async Task Entrar()
    {
        using var service = new FakeService(); await using var phone = new Pocket(service, "");
        Check.Same("OUT", (string)(await phone.Ask("state", "state"))["state"]!, "sem conta");
        Check.Same("[\"google\",\"email\"]", (await phone.Ask("offers", "offers"))["offers"]!.ToJsonString(), "logins do serviço");
        await phone.Ask("asked", "email", "ana@exemplo.test");
        phone.Say("code", "000000");
        Check.That(((string)(await phone.Next("failed"))["failed"]!).Contains("não aceitou este código"), "código errado");
        Check.Same("ana@exemplo.test", (string)(await phone.Ask("in", "code", FakeService.Pin))["in"]!, "código certo");
        await phone.Until("state", s => (string)s["state"]! == "ONLINE", "na conta");
        lock (service.Rows) Check.That(((string)service.Rows.Single()["name"]!) == "Celular da Ana · Home" && ((string)service.Rows.Single()["system"]!).StartsWith("Android Home|op1|"), "linha na conta");
        await phone.Ask("out", "leave");
        lock (service.Rows) Check.Same(0, service.Rows.Count, "sair apaga a linha");
        // Pelo navegador, com a volta em 127.0.0.1.
        var page = new Uri((string)(await phone.Ask("page", "browser"))["page"]!);
        var query = System.Web.HttpUtility.ParseQueryString(page.Query);
        service.Challenge = query["code_challenge"]!;
        using var http = new HttpClient();
        Check.Same(404, (int)(await http.GetAsync(new Uri(new Uri(query["redirect_to"]!), "/conta/outra?code=x"))).StatusCode, "outro endereço não entra");
        // Com o navegador na frente o Android nega a rede ao app: a troca do código espera a volta.
        await phone.Ask("away", "away");
        Check.That((await http.GetStringAsync(query["redirect_to"] + "?code=codigo-do-navegador")).Contains("Login concluído"), "página de volta");
        await Task.Delay(1500); await phone.Ask("front", "front");
        Check.Same("ana@exemplo.test", (string)(await phone.Next("back"))["email"]!, "entrou pelo navegador");
    }

    static async Task RemovidoEmOutroAparelho()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        await Check.Until(() => pc.Node.Devices.Any(d => d.Name == "Celular da Ana"), "o PC vê o celular");
        await pc.Node.Forget(pc.See("Celular da Ana"));
        phone.Say("rest"); await Task.Delay(500); phone.Say("start");
        await phone.Until("state", s => (string)s["state"]! == "REMOVED", "avisado");
        phone.Say("rejoin");
        await phone.Until("state", s => (string)s["state"]! == "ONLINE", "voltou com outra identidade");
    }

    static async Task InternetCaiEVolta()
    {
        var (service, pc, phone) = await Pair(); using var _ = service; await using var __ = pc; await using var ___ = phone;
        service.Cut();
        await Task.Delay(2500);
        phone.Say("view", "ESTÚDIO");
        await phone.Next("open", seconds: 25);
    }
}
