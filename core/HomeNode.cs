using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace AlvisHome;

public enum NodeState { SignedOut, Connecting, Online, Offline, Removed }

/// <summary>Um aparelho da conta que pediu para entrar neste PC.</summary>
public sealed record AccessRequest(Device Device, bool Screen, bool Files);

/// <summary>A chave do outro PC não é a que este PC conhecia.</summary>
public sealed class KeyChanged(Device device) : IOException($"A chave de {device.Name} mudou desde a última vez. Isso acontece quando o Alvis Home é reinstalado, ou quando outra pessoa entra no lugar dele.")
{ public Device Device => device; }

public sealed class NodeOptions
{
    public required string Home { get; init; }
    public required string AccountHome { get; init; }
    public Service Service { get; init; } = Service.Official();
    public IScreenSource Screen { get; init; } = new DesktopScreen();
    public Action<int, int, int, int> Emit { get; init; } = RemoteInput.Deliver;
    public IClipboard Clipboard { get; init; } = new SystemClipboard();
    public ISound Sound { get; init; } = new SystemSound();
    /// <summary>No Mac, a pessoa precisa liberar nos Ajustes do sistema a leitura da tela e o uso do mouse.</summary>
    public Func<bool> MayShow { get; init; } = () => DesktopScreen.MayShow;
    public Func<bool> MayControl { get; init; } = () => DesktopScreen.MayControl;
    /// <summary>Só para testes no mesmo PC: usa 127.0.0.1 e não abre portas na rede.</summary>
    public bool Loopback { get; init; }
    public Func<string, string[]> Marks { get; init; } = Network.Marks;
    public TimeSpan DirectLimit { get; init; } = TimeSpan.FromSeconds(2.5);
    public TimeSpan AskLimit { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>Este PC dentro da casa: conta, aparelhos, quem pode entrar e o que está aberto agora.</summary>
public sealed class HomeNode : IAsyncDisposable
{
    const string Suffix = " · Home", KeyFile = "aparelho";
    static readonly TimeSpan Round = TimeSpan.FromSeconds(30), Cooling = TimeSpan.FromSeconds(30);

    readonly NodeOptions options; readonly Vault vault; readonly DeviceList list;
    readonly SemaphoreSlim turn = new(1), asking = new(1);
    readonly ConcurrentDictionary<string, long> heard = new(), refused = new(), answered = new();
    readonly ConcurrentDictionary<string, DateTimeOffset> left = new();
    readonly ConcurrentDictionary<string, string[]> nets = new();
    readonly ConcurrentDictionary<string, PhoneLink> phones = new();
    readonly ConcurrentDictionary<string, Channel<JsonObject>> calls = new();
    readonly ConcurrentDictionary<string, CancellationTokenSource> visits = new();
    readonly ConcurrentDictionary<Showing, byte> showing = new();
    readonly Lock listing = new();
    readonly List<Transfer> transfers = [];
    Running? now;
    Device[] rows = [];
    string[] marks = [];
    string alvis = "";
    Task round = Task.CompletedTask;
    readonly CancellationTokenSource closing = new();
    volatile bool locked;
    readonly Lazy<bool> swept;

    /// <summary>O que existe enquanto a pessoa está na conta.</summary>
    sealed record Running(Person Person, string Id, Identity Me, Realtime Line, Signals Signals);

    public HomeNode(NodeOptions options)
    {
        this.options = options;
        vault = new(options.Home);
        Settings = new(options.Home);
        Account = new(new Vault(options.AccountHome), options.Service);
        (list, Grants, History) = (new(Account), new(vault), new(vault));
        Grants.Changed += () => { Review(); Changed?.Invoke(); };
        swept = new(() => { FileReceiver.Sweep(Settings.Folder); return true; });
        // O Mac pergunta à pessoa quando um programa abre a pasta Transferências; lá, isso espera o primeiro arquivo.
        if (OperatingSystem.IsWindows()) _ = swept.Value;
    }

    public Account Account { get; }
    public Settings Settings { get; }
    public Grants Grants { get; }
    public History History { get; }
    public NodeState State { get; private set; } = NodeState.Connecting;
    public string Problem { get; private set; } = "";
    public string Id => now?.Id ?? "";
    /// <summary>O nome deste PC na conta, como o celular mostra. O sufixo o separa do PC do Alvis.</summary>
    public string Listed => Settings.Name + Suffix;
    public Transfer[] Transfers { get { lock (listing) return [.. transfers]; } }
    public Showing[] Shown => [.. showing.Keys.OrderBy(s => s.Since)];

    /// <summary>Pergunta à pessoa deste PC. Nulo é não.</summary>
    public Func<AccessRequest, CancellationToken, Task<Rights?>> Ask { get; set; } = (_, _) => Task.FromResult<Rights?>(null);
    /// <summary>Termina quando o aviso de que a tela está sendo vista já está visível. Antes disso nenhuma imagem é lida.</summary>
    public Func<Showing, Task> Warn { get; set; } = _ => Task.CompletedTask;
    public event Action? Changed;
    public event Action<Transfer>? Started;
    /// <summary>Um aparelho com acesso quis ver a tela, e o sistema ainda não deixa este programa ler a tela.</summary>
    public event Action<Device>? Blocked;

    /// <summary>O que o aparelho pode fazer de verdade agora: sem a permissão do sistema, o mouse não funciona.</summary>
    Rights Real(Rights rights) => rights.Control && !options.MayControl() ? rights with { Control = false } : rights;
    /// <summary>Confere de novo o que cada aparelho pode, depois de uma mudança aqui ou nos ajustes do sistema.</summary>
    public void Review() { foreach (var one in showing.Keys) one.Set(Grants.For(one.Viewer) is { } rights ? Real(rights) : null); }

    /// <summary>Com o sistema bloqueado, ninguém vê a tela.</summary>
    public bool Locked { get => locked; set { locked = value; if (value) StopShowing(Here.Locked); } }

    public void StopShowing(string? why = null) { foreach (var one in showing.Keys) one.Stop(why); }

    // ---- Aparelhos ----------------------------------------------------------------------------------

    static string Bare(string name) => name.EndsWith(Suffix) ? name[..^Suffix.Length] : name;

    /// <summary>Os outros aparelhos. Cada um aparece uma vez só, mesmo com o Alvis e o Home nele.</summary>
    public Device[] Devices
    {
        get
        {
            var all = rows; string me = Id;
            var homes = all.Where(d => d.Kind == DeviceKind.Home).Select(d => Bare(d.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var phones = all.Where(d => d.Kind == DeviceKind.Phone).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [.. all.Where(d => d.Id != me && d.Id != alvis && !(d.Kind == DeviceKind.Alvis && homes.Contains(d.Name)) && !(d.Kind == DeviceKind.Pocket && phones.Contains(Bare(d.Name)))).Select(d => d with { Name = Bare(d.Name) })];
        }
    }

    /// <summary>Falso quando a chave deste PC mudou desde a última vez.</summary>
    public bool Trusts(Device device) => Grants.Trusts(device);

    static bool Recent(ConcurrentDictionary<string, long> when, string id, TimeSpan limit) => when.TryGetValue(id, out var at) && Environment.TickCount64 - at < limit.TotalMilliseconds;

    public bool Online(Device device) => State == NodeState.Online && (Recent(heard, device.Id, Device.Fresh)
        || (DateTimeOffset.UtcNow - device.Seen).Duration() < Device.Fresh && !(left.TryGetValue(device.Id, out var at) && device.Seen <= at));

    /// <summary>Na mesma rede que este PC, pelo roteador que os dois enxergam.</summary>
    public bool Near(Device device) => Online(device) && nets.TryGetValue(device.Id, out var theirs) && theirs.Intersect(marks).Any();

    public byte[]? Preview(string device) => vault.ReadBytes("previa-" + device);
    public void Keep(string device, byte[] jpeg) { try { vault.SaveBytes("previa-" + device, jpeg); } catch (IOException) { } }

    /// <summary>Tira um aparelho antigo da conta. Ele precisa entrar de novo para voltar.</summary>
    public async Task Forget(Device device)
    {
        await list.Forget(device.Id);
        vault.Remove("previa-" + device.Id);
        Settings.Star(device.Id, false);
        if (Grants.For(device) is not null) Grants.Remove(device.Id);
        await Refresh();
    }

    // ---- Vida do nó ---------------------------------------------------------------------------------

    public void Start() => round = Task.Run(async () =>
    {
        while (!closing.IsCancellationRequested)
        {
            await Refresh();
            try { await Task.Delay(now is null ? TimeSpan.FromSeconds(5) : Round, closing.Token); } catch (OperationCanceledException) { }
        }
    });

    void Set(NodeState state, string problem = "")
    {
        if (State == state && Problem == problem) return;
        (State, Problem) = (state, problem);
        Changed?.Invoke();
    }

    /// <summary>Confere a conta, avisa que este PC está aqui e atualiza a lista.</summary>
    public async Task Refresh()
    {
        await turn.WaitAsync();
        try
        {
            if (closing.IsCancellationRequested) return;
            if (Account.Who is not { } person) { await Quit(); Set(NodeState.SignedOut); return; }
            if (now is not null && now.Person.Id != person.Id) await Quit();
            if (now is null)
            {
                if (State != NodeState.Removed) Set(State == NodeState.Offline ? State : NodeState.Connecting, Problem);
                await Enter(person);
            }
            if (now is not { } on) return;
            if (!await list.Beat(on.Id, Settings.Name + Suffix))
            {
                if (vault.Read(KeyFile) is { } kept) { kept["removed"] = true; vault.Save(KeyFile, kept); }
                await Quit();
                Set(NodeState.Removed);
                return;
            }
            alvis = Account.AlvisDevice;
            marks = await Task.Run(() => options.Marks(person.Id));
            await Load(on);
            Set(NodeState.Online);
            foreach (var device in rows.Where(d => d.Speaks && d.Id != on.Id && Online(d))) _ = Greet(device, true);
        }
        catch (Refused e) when (e.Code == "signed_out") { await Quit(); Set(NodeState.SignedOut, e.Message); }
        catch (ServiceError e) { Set(NodeState.Offline, e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Set(NodeState.Offline, e.Message); }
        finally { turn.Release(); }
    }

    long met;
    /// <summary>Um aparelho novo aparece na hora, sem esperar a próxima conferência.</summary>
    void Meet()
    {
        long time = Environment.TickCount64, last = Interlocked.Read(ref met);
        if (time - last >= 5000 && Interlocked.CompareExchange(ref met, time, last) == last) _ = Task.Run(Refresh);
    }

    async Task Load(Running on)
    {
        rows = await list.List(on.Person.Id);
        foreach (var (id, phone) in phones)
            if (!rows.Any(r => r.Id == id && r.Key == phone.Device.Key) && phones.TryRemove(id, out var gone)) gone.Dispose();
        // O serviço aceita cem canais por conexão.
        foreach (var row in rows.Where(r => r.Kind == DeviceKind.Phone).Take(40)) if (!phones.ContainsKey(row.Id)) phones[row.Id] = new(on.Line, on.Me, on.Person.Id, on.Id, row);
        foreach (var one in showing.Keys) if (!rows.Any(r => r.Id == one.Viewer.Id && r.Key == one.Viewer.Key)) one.Stop("Este aparelho saiu da conta.");
        Changed?.Invoke();
    }

    async Task Enter(Person person)
    {
        var kept = vault.Read(KeyFile);
        bool known = kept.Text("owner") == person.Id && Guid.TryParse(kept.Text("device"), out _);
        // Apagado em outro aparelho: só volta quando a pessoa pedir aqui.
        if (known && kept.Flag("removed")) { Set(NodeState.Removed); return; }
        string id = known ? kept.Text("device") : Guid.NewGuid().ToString();
        var me = new Identity(known ? Convert.FromBase64String(kept.Text("key", 1000)) : null);
        if (!known) kept = new() { ["owner"] = person.Id, ["device"] = id, ["key"] = Convert.ToBase64String(me.Export()) };
        if (!kept.Flag("registered"))
        {
            // Guardado antes: se a resposta se perder, a próxima tentativa usa a mesma linha.
            vault.Save(KeyFile, kept!);
            await list.Register(id, Settings.Name + Suffix, me.Public);
            kept!["registered"] = true;
            vault.Save(KeyFile, kept);
        }
        Grants.Open(person.Id);
        var line = new Realtime(options.Service);
        var signals = new Signals(line, me, person.Id, id, from => rows.FirstOrDefault(r => r.Id == from));
        signals.Heard += Hear; signals.Stranger += Meet;
        now = new(person, id, me, line, signals);
        line.Start();
        _ = signals.Listen();
    }

    async Task Quit()
    {
        if (now is not { } on) return;
        StopShowing("O outro aparelho saiu da conta.");
        foreach (var transfer in Transfers) transfer.Cancel();
        foreach (var one in visits.Values) one.Cancel();
        if (on.Line.Connected)
            await Task.WhenAny(Task.WhenAll(rows.Where(d => d.Speaks && d.Id != on.Id && Online(d)).Select(d => Tell(d, new() { ["type"] = "off" }))), Task.Delay(1500));
        now = null;
        foreach (var phone in phones.Values) phone.Dispose();
        phones.Clear(); heard.Clear(); nets.Clear(); left.Clear(); rows = [];
        on.Signals.Dispose();
        await on.Line.DisposeAsync();
        on.Me.Dispose();
    }

    /// <summary>Volta para a conta depois de ter sido removido em outro aparelho, com identidade nova.</summary>
    public async Task Rejoin() { vault.Remove(KeyFile); Set(NodeState.Connecting); await Refresh(); }

    /// <summary>Sai da conta neste PC, também no Alvis.</summary>
    public async Task Leave()
    {
        await turn.WaitAsync();
        try
        {
            if (now is { } on) try { await list.Forget(on.Id); } catch (ServiceError) { }
            await Account.Leave();
            await Quit();
            vault.Remove(KeyFile);
        }
        finally { turn.Release(); }
        Set(NodeState.SignedOut);
    }

    public async ValueTask DisposeAsync()
    {
        closing.Cancel();
        await round;
        await turn.WaitAsync();
        try { await Quit(); } finally { turn.Release(); }
    }

    // ---- Sinais -------------------------------------------------------------------------------------

    async Task Tell(Device device, JsonObject data)
    {
        if (now is not { } on) return;
        try { await on.Signals.Send(device, data); } catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }
    Task Greet(Device device, bool answer) => Tell(device, new() { ["type"] = "hi", ["nets"] = Json.List(marks), ["answer"] = answer });

    void Hear(Device from, JsonObject data)
    {
        string session = data.Text("session", 32), type = data.Text("type");
        if (type != "off") { bool fresh = !Recent(heard, from.Id, Device.Fresh); heard[from.Id] = Environment.TickCount64; if (fresh) Changed?.Invoke(); }
        switch (type)
        {
            case "off": heard.TryRemove(from.Id, out _); left[from.Id] = DateTimeOffset.UtcNow; Changed?.Invoke(); break;
            case "hi":
                var before = nets.GetValueOrDefault(from.Id, []); nets[from.Id] = data.Texts("nets", 8);
                if (!before.SequenceEqual(nets[from.Id])) Changed?.Invoke();
                if (data.Flag("answer")) _ = Greet(from, false);
                break;
            // O pedido é repetido até ter resposta. Só o primeiro conta.
            case "hello" when session.Length == 32 && visits.Count < 16 && Once(from.Id + session):
                var stop = visits[from.Id + session] = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                var orders = calls[from.Id + session] = Channel.CreateUnbounded<JsonObject>();
                _ = Task.Run(() => Receive(from, session, data, orders, stop));
                break;
            case "relay" or "bye" when calls.TryGetValue(from.Id + session, out var visit): visit.Writer.TryWrite(data); break;
            case "wait" or "deny" or "welcome" when calls.TryGetValue(from.Id + session, out var call): call.Writer.TryWrite(data); break;
        }
    }

    bool Once(string visit)
    {
        long time = Environment.TickCount64;
        foreach (var (old, at) in answered) if (time - at > 600_000) answered.TryRemove(old, out _);
        return answered.Count < 4000 && answered.TryAdd(visit, time);
    }

    // ---- Pedir para entrar em outro PC ---------------------------------------------------------------

    async Task<(ILink Link, Rights Rights)> Open(Device device, string want, Action<string> step, CancellationToken stop)
    {
        if (now is not { } on) throw new IOException("Entre na sua conta para usar os aparelhos.");
        if (device.Kind == DeviceKind.Pocket) throw new IOException($"{device.Name} vê telas e envia arquivos, mas não mostra a tela dele pelo Alvis Home.");
        if (device.Kind != DeviceKind.Home) throw new IOException($"Instale o Alvis Home em {device.Name} para usar este PC.");
        if (!Grants.Trusts(device)) throw new KeyChanged(device);
        string session = Guid.NewGuid().ToString("N"), name = device.Name;
        using var meeting = new Meeting(session, true, on.Me, device, options.Loopback);
        var answers = Channel.CreateUnbounded<JsonObject>();
        calls[device.Id + session] = answers;
        bool done = false;
        try
        {
            step($"Chamando {name}…");
            JsonObject Hello() => new() { ["type"] = "hello", ["session"] = session, ["key"] = meeting.Public, ["at"] = Json.List(meeting.Addresses), ["want"] = want };
            JsonObject? welcome = null;
            long limit = Environment.TickCount64 + 14_000;
            for (bool waiting = false; welcome is null;)
            {
                if (!waiting) await on.Signals.Send(device, Hello());
                using var pause = CancellationTokenSource.CreateLinkedTokenSource(stop);
                pause.CancelAfter(waiting ? Math.Max(1, (int)(limit - Environment.TickCount64)) : 4000);
                JsonObject answer;
                try { answer = await answers.Reader.ReadAsync(pause.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    if (Environment.TickCount64 < limit) continue;
                    throw new IOException(waiting ? $"Ninguém respondeu em {name}." : $"{name} não respondeu. Veja se o Alvis Home está aberto lá e se a hora dos dois aparelhos está certa.");
                }
                switch (answer.Text("type"))
                {
                    case "deny": throw new IOException(answer.Text("reason") is { Length: > 0 } why ? why : $"{name} não liberou o acesso.");
                    case "wait": waiting = true; limit = Environment.TickCount64 + (long)options.AskLimit.TotalMilliseconds + 10_000; step($"Confirme em {name}. O pedido aparece na tela dele."); break;
                    case "welcome": welcome = answer; break;
                }
            }
            step("Conectando…");
            meeting.Know(welcome.Text("key"));
            var link = await meeting.Direct(welcome.Texts("at", 12), options.DirectLimit, stop);
            if (link is null)
            {
                step("Conectando pela internet…");
                var relay = await meeting.Relay(on.Line);
                link = relay;
                try
                {
                    await on.Signals.Send(device, new() { ["type"] = "relay", ["session"] = session });
                    using var pause = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    pause.CancelAfter(12_000);
                    if ((await relay.Receive(pause.Token)).Kind != Say.Ready) throw new IOException("A conexão foi alterada no caminho.");
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { await relay.DisposeAsync(); throw new IOException($"Não foi possível conectar a {name}. Tente de novo."); }
                catch { await relay.DisposeAsync(); throw; }
            }
            done = true;
            Grants.Trust(device);
            Settings.Used(device.Id);
            var rights = welcome["rights"];
            return (link, new(rights.Flag("screen"), rights.Flag("files"), rights.Flag("control")));
        }
        catch (Exception e) when (e is FormatException or System.Security.Cryptography.CryptographicException) { throw new IOException("A resposta do outro aparelho não é válida.", e); }
        finally
        {
            calls.TryRemove(device.Id + session, out _);
            if (!done) _ = Tell(device, new() { ["type"] = "bye", ["session"] = session });
        }
    }

    /// <summary>Abre a tela de um aparelho. No celular, espera a pessoa confirmar lá.</summary>
    public async Task<Viewing> View(Device device, Action<string>? step = null, CancellationToken stop = default)
    {
        if (device.Kind == DeviceKind.Phone)
        {
            if (!phones.TryGetValue(device.Id, out var phone)) throw new IOException("Este celular ainda não está pronto. Tente de novo em instantes.");
            var open = phone.Open();
            _ = Task.Run(async () => { while (open.Active) { open.Expire(); await Task.Delay(1000); } });
            Settings.Used(device.Id);
            _ = Log(open);
            return open;
        }
        try
        {
            var (link, rights) = await Open(device, "screen", step ?? (_ => { }), stop);
            var viewing = new PcViewing(device, link, rights, options.Clipboard, options.Sound, paths => Send(device, paths, true)) { Sound = Settings.Sound };
            _ = Log(viewing);
            return viewing;
        }
        catch (IOException e) when (e is not KeyChanged) { History.Add("view", device.Name, e.Message, false); throw; }
    }

    async Task Log(Viewing viewing)
    {
        var since = Environment.TickCount64;
        await viewing.Ended;
        if (viewing is PhoneViewing { Waiting: true }) return;
        var minutes = (Environment.TickCount64 - since) / 60000;
        History.Add("view", viewing.Device.Name, minutes < 1 ? "Você viu a tela por menos de um minuto" : $"Você viu a tela por {minutes} min");
    }

    /// <summary>Envia arquivos e pastas. O andamento fica na transferência devolvida.</summary>
    public Transfer Send(Device device, string[] paths, bool copy = false)
    {
        string title = paths.Length == 1 ? Path.GetFileName(paths[0].TrimEnd('\\', '/')) : $"{paths.Length} itens";
        var transfer = Add(new(device.Id, device.Name, true, title) { Many = paths.Length > 1 });
        Go(device, transfer, () => FileSender.Gather(paths), copy);
        return transfer;
    }

    /// <summary>Põe na área de transferência do outro aparelho o que foi copiado neste, sem abrir a tela dele.</summary>
    public Transfer SendCopied(Device device)
    {
        var clip = options.Clipboard.Read();
        if (clip is null || clip.Empty) throw new IOException("Não há nada copiado. Copie um texto, uma imagem ou arquivos e tente de novo.");
        if (clip.Files is { } paths) return Send(device, paths, true);
        string name = clip.Image is null ? "Texto copiado.txt" : "Imagem copiada.png"; var data = clip.Image ?? System.Text.Encoding.UTF8.GetBytes(clip.Text.ReplaceLineEndings("\n"));
        if (data.Length > ClipFlow.Largest) throw new IOException("O que você copiou é grande demais. Salve em um arquivo e envie o arquivo.");
        var transfer = Add(new(device.Id, device.Name, true, name));
        Go(device, transfer, () => ([new("", name, data.Length, DateTime.UtcNow, data)], []), true);
        return transfer;
    }

    void Go(Device device, Transfer transfer, Func<(Item[], string[])> gather, bool copy) =>
        _ = Task.Run(() => Carry(transfer, async () =>
        {
            transfer.Say("Preparando…");
            var (files, folders) = gather();
            (transfer.Count, transfer.Total) = (files.Length, files.Sum(f => f.Size));
            var (link, _) = await Open(device, "files", transfer.Say, transfer.Stop);
            await using (link) { transfer.Direct = link.Direct; await FileSender.Send(link, files, folders, transfer, copy); }
        }));

    Transfer Add(Transfer transfer)
    {
        transfer.Changed += () => Changed?.Invoke();
        lock (listing) { transfers.Insert(0, transfer); if (transfers.Count > 100 && transfers.FindLastIndex(t => !t.Active) is >= 0 and var old) transfers.RemoveAt(old); }
        Started?.Invoke(transfer);
        Changed?.Invoke();
        return transfer;
    }

    public void ClearTransfers() { lock (listing) transfers.RemoveAll(t => !t.Active); Changed?.Invoke(); }

    async Task Carry(Transfer transfer, Func<Task> work)
    {
        try { await work(); transfer.End(TransferState.Done); }
        catch (OperationCanceledException) { transfer.End(TransferState.Stopped); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { transfer.End(transfer.Stop.IsCancellationRequested ? TransferState.Stopped : TransferState.Failed, e.Message); }
        catch (Exception) { transfer.End(TransferState.Failed, "Algo deu errado neste envio. Tente de novo."); throw; }
        finally
        {
            var (kind, done) = transfer.Outgoing ? ("send", transfer.Did("enviado", "enviados")) : ("receive", transfer.Did("recebido", "recebidos"));
            if (transfer.State != TransferState.Stopped || transfer.Moved > 0)
                History.Add(kind, transfer.Device, transfer.State switch
                {
                    TransferState.Done => done, TransferState.Stopped => $"{transfer.Title}: cancelado", _ => $"{transfer.Title}: {transfer.Error}",
                }, transfer.State == TransferState.Done);
        }
    }

    // ---- Receber quem pede para entrar neste PC --------------------------------------------------------

    async Task Receive(Device guest, string session, JsonObject hello, Channel<JsonObject> orders, CancellationTokenSource stop)
    {
        string want = hello.Text("want"), here = Settings.Name;
        Task Deny(string reason) => Tell(guest, new() { ["type"] = "deny", ["session"] = session, ["reason"] = reason });
        bool relayed = false; var decided = new CancellationTokenSource();
        // Enquanto a conexão é feita, o outro lado pode pedir a internet ou desistir.
        var watching = Task.Run(async () =>
        {
            await foreach (var order in orders.Reader.ReadAllAsync())
            {
                if (order.Text("type") == "bye") stop.Cancel(); else relayed = true;
                decided.Cancel();
            }
        });
        try
        {
            if (now is not { } on || want is not ("screen" or "files")) return;
            if (want == "screen" && Locked) { await Deny($"{Here.Asleep} em {here}."); return; }
            var device = guest with { Name = Bare(guest.Name) };
            var rights = Grants.For(guest);
            if (rights is null || !(want == "screen" ? rights.Screen : rights.Files))
            {
                if (Recent(refused, guest.Id, Cooling)) { await Deny($"{here} não liberou o acesso. Espere um pouco para pedir de novo."); return; }
                if (!await asking.WaitAsync(0)) { await Deny($"{here} já está respondendo a outro pedido. Tente de novo em instantes."); return; }
                try
                {
                    await Tell(guest, new() { ["type"] = "wait", ["session"] = session });
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    limit.CancelAfter(options.AskLimit);
                    Rights? given; bool late = false;
                    try { given = await Ask(new(device, want == "screen" || rights?.Screen == true, want == "files" || rights?.Files == true), limit.Token); }
                    catch (OperationCanceledException) { (given, late) = (null, true); }
                    stop.Token.ThrowIfCancellationRequested();
                    if (given is not { Any: true }) { if (!late) refused[guest.Id] = Environment.TickCount64; await Deny(late ? $"Ninguém respondeu em {here}." : $"{here} não liberou o acesso."); return; }
                    Grants.Allow(device, given);
                    History.Add("grant", device.Name, $"Acesso liberado neste {Here.Pc}");
                    if (!(want == "screen" ? given.Screen : given.Files)) { await Deny(want == "screen" ? $"{here} não liberou a tela." : $"{here} não liberou o envio de arquivos."); return; }
                    rights = given;
                }
                finally { asking.Release(); }
            }
            if (want == "screen" && !options.MayShow())
            {
                await Deny($"Falta liberar a gravação de tela em {here}. O Alvis Home aberto lá mostra como.");
                Blocked?.Invoke(device);
                return;
            }
            using var meeting = new Meeting(session, false, on.Me, guest, options.Loopback);
            meeting.Know(hello.Text("key"));
            await Tell(guest, new()
            {
                ["type"] = "welcome", ["session"] = session, ["key"] = meeting.Public, ["at"] = Json.List(meeting.Addresses),
                ["rights"] = new JsonObject { ["screen"] = rights.Screen, ["files"] = rights.Files, ["control"] = Real(rights).Control },
            });
            ILink? link = null;
            using (var either = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, decided.Token))
                try { link = await meeting.Direct(hello.Texts("at", 12), TimeSpan.FromSeconds(20), either.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
            if (link is null)
            {
                if (!relayed) return;
                var relay = await meeting.Relay(on.Line);
                link = relay;
                try { await relay.Send(Say.Ready); } catch { await relay.DisposeAsync(); throw; }
            }
            if (want == "files")
            {
                await using (link)
                {
                    var transfer = Add(new(device.Id, device.Name, false, "Arquivos") { Direct = link.Direct });
                    using var tied = stop.Token.Register(transfer.Cancel);
                    await Carry(transfer, () => { _ = swept.Value; return FileReceiver.Receive(link, Settings.Folder, transfer, options.Clipboard); });
                }
                return;
            }
            var show = new Showing(device, link, Real(rights), options.Screen, options.Emit, options.Clipboard, options.Sound);
            try
            {
                // O aviso vem antes de qualquer leitura da tela.
                try { await Warn(show).WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (Exception e) when (e is not OutOfMemoryException) { await link.Bye($"{here} não conseguiu mostrar o aviso de transmissão."); await link.DisposeAsync(); return; }
                showing[show] = 0;
                if (Locked) show.Stop(Here.Locked);
                show.Set(Grants.For(guest) is { } current ? Real(current) : null);
                Changed?.Invoke();
                await show.Run();
            }
            finally { showing.TryRemove(show, out _); show.Stop(); Changed?.Invoke(); }
            var minutes = (int)(DateTimeOffset.Now - show.Since).TotalMinutes;
            History.Add("shown", device.Name, minutes < 1 ? "Viu esta tela por menos de um minuto" : $"Viu esta tela por {minutes} min");
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or FormatException or System.Security.Cryptography.CryptographicException or ObjectDisposedException) { }
        finally
        {
            orders.Writer.TryComplete();
            await watching;
            calls.TryRemove(guest.Id + session, out _);
            visits.TryRemove(guest.Id + session, out _);
        }
    }
}
