using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>Os tipos de registro que passam em uma conexão.</summary>
static class Say
{
    internal const byte Next = 1, Input = 2, Frame = 3, Info = 4, End = 5, Begin = 6, Ready = 7, File = 8, Data = 9, Close = 10, Ack = 11, Saved = 12, Pointer = 13, Clip = 14, Sound = 15;

    internal static Task Json(this ILink link, byte kind, JsonObject data) => link.Send(kind, Encoding.UTF8.GetBytes(data.ToJsonString()));
    internal static JsonObject Object(byte[] body)
    {
        try { return JsonNode.Parse(body) as JsonObject ?? throw new IOException("A conexão foi alterada no caminho."); }
        catch (JsonException) { throw new IOException("A conexão foi alterada no caminho."); }
    }
    /// <summary>Avisa o motivo e não espera por um aparelho que já saiu.</summary>
    internal static async Task Bye(this ILink link, string reason)
    {
        try { await link.Json(End, new JsonObject { ["reason"] = reason }).WaitAsync(TimeSpan.FromSeconds(1)); }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException) { }
    }
    /// <summary>Lê o que ainda vem, por pouco tempo. Fechar com dados na fila apagaria o motivo antes de ele chegar.</summary>
    internal static async Task Drain(this ILink link)
    {
        using var limit = new CancellationTokenSource(1500);
        try { while ((await link.Receive(limit.Token)).Kind != End) { } }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
    }
}

public enum TransferState { Connecting, Running, Done, Failed, Stopped }

/// <summary>Um envio ou recebimento, do jeito que o painel mostra.</summary>
public sealed class Transfer(string deviceId, string device, bool outgoing, string title)
{
    readonly CancellationTokenSource stop = new();
    readonly Stopwatch clock = new();
    long told;
    public string DeviceId => deviceId;
    public string Device => device;
    public bool Outgoing => outgoing;
    public string Title { get; internal set; } = title;
    /// <summary>O título é uma contagem ("3 itens"), e os verbos vão para o plural.</summary>
    public bool Many { get; internal set; }
    public string Did(string one, string many) => $"{Title} {(Many ? many : one)}";
    public int Count { get; internal set; }
    public long Total { get; internal set; }
    public long Moved { get; private set; }
    public bool Direct { get; internal set; }
    public string Step { get; internal set; } = "";
    public TransferState State { get; private set; }
    public string Error { get; private set; } = "";
    /// <summary>O que chegou está na área de transferência deste PC, pronto para colar.</summary>
    public bool Copied { get; internal set; }
    /// <summary>O que foi gravado neste PC.</summary>
    public string[] Saved { get; internal set; } = [];
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
    public bool Active => State is TransferState.Connecting or TransferState.Running;
    /// <summary>Bytes por segundo, contados desde o primeiro.</summary>
    public double Speed => clock.Elapsed.TotalSeconds > .5 ? Moved / clock.Elapsed.TotalSeconds : 0;
    public Task Finished => finished.Task;
    readonly TaskCompletionSource finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal CancellationToken Stop => stop.Token;
    public event Action? Changed;

    public void Cancel() => stop.Cancel();

    internal void Say(string step) { Step = step; Changed?.Invoke(); }
    internal void Run() { State = TransferState.Running; Step = ""; clock.Restart(); Changed?.Invoke(); }
    internal void Move(long bytes)
    {
        Moved += bytes;
        // A tela não precisa de mais de dez avisos por segundo.
        if (Environment.TickCount64 - told < 100) return;
        told = Environment.TickCount64;
        Changed?.Invoke();
    }
    internal void End(TransferState state, string error = "")
    {
        if (!Active) return;
        clock.Stop();
        (State, Error, Step) = (state, error, "");
        Changed?.Invoke();
        finished.TrySetResult();
    }
}

/// <summary>Um arquivo a enviar. O que foi copiado, como um texto, vem pronto em <see cref="Data"/> e nunca passa pelo disco daqui.</summary>
sealed record Item(string Local, string Path, long Size, DateTime Written, byte[]? Data = null);

static class FileSender
{
    internal const int Most = 5000;

    /// <summary>Tudo o que vai ser enviado, com o caminho que cada arquivo terá no outro PC. Atalhos de pasta não são seguidos.</summary>
    internal static (Item[] Files, string[] Folders) Gather(IEnumerable<string> paths)
    {
        var files = new List<Item>(); var folders = new List<string>(); HashSet<string> names = new(StringComparer.OrdinalIgnoreCase), inside = new(StringComparer.OrdinalIgnoreCase);
        void Add(FileSystemInfo info, string path)
        {
            if (info.LinkTarget is not null) return;
            if (files.Count + folders.Count >= Most) throw new IOException($"São mais de {Most:N0} arquivos. Compacte a pasta antes de enviar.");
            if (info is FileInfo file) { files.Add(new(file.FullName, path, file.Length, file.LastWriteTimeUtc)); return; }
            folders.Add(path);
            foreach (var child in ((DirectoryInfo)info).EnumerateFileSystemInfos())
            {
                if (Here.Litter(child.Name)) continue;
                // O outro lado não separa maiúsculas de minúsculas, e o Mac pode separar.
                string name = Here.Portable(child.Name), place = path + "/" + name;
                for (int n = 2; !inside.Add(place); n++) place = $"{path}/{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
                Add(child, place);
            }
        }
        foreach (var path in paths)
        {
            FileSystemInfo info = System.IO.Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists) throw new IOException($"“{info.Name}” não foi encontrado.");
            if (info is DirectoryInfo { Parent: null }) throw new IOException("Escolha uma pasta, não o disco inteiro.");
            // Dois itens com o mesmo nome, vindos de pastas diferentes.
            string name = Here.Portable(info.Name), full = name, bare = Path.GetFileNameWithoutExtension(name), tail = info is FileInfo ? Path.GetExtension(name) : "";
            for (int n = 2; !names.Add(name); n++) name = info is FileInfo ? $"{bare} ({n}){tail}" : $"{full} ({n})";
            try { Add(info, name); }
            catch (UnauthorizedAccessException) { throw new IOException($"{Here.System} não deixou ler “{info.Name}”."); }
        }
        if (files.Count + folders.Count == 0) throw new IOException("Não há nada para enviar. Atalhos de pasta não são enviados.");
        return ([.. files], [.. folders]);
    }

    internal static async Task Send(ILink link, Item[] files, string[] folders, Transfer transfer, bool copy = false)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(transfer.Stop);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long sent = 0, acked = 0;
        var pulse = new SemaphoreSlim(0);
        async Task Listen()
        {
            while (!saved.Task.IsCompleted)
            {
                var (kind, body) = await link.Receive(over.Token);
                switch (kind)
                {
                    case Say.Ready: ready.TrySetResult(); break;
                    case Say.Ack when body.Length == 8:
                        long now = BinaryPrimitives.ReadInt64LittleEndian(body);
                        if (now > Volatile.Read(ref sent) || now < acked) throw new IOException("A conexão foi alterada no caminho.");
                        transfer.Move(now - acked);
                        Volatile.Write(ref acked, now);
                        pulse.Release();
                        break;
                    case Say.Saved: saved.TrySetResult(); break;
                    case Say.End: throw new IOException(Say.Object(body).Text("reason") is { Length: > 0 } why ? why : "O outro aparelho parou o envio.");
                }
            }
        }
        var listening = Listen();
        async Task Wait(Task task, int seconds)
        {
            var first = await Task.WhenAny(task, listening, Task.Delay(TimeSpan.FromSeconds(seconds), over.Token));
            if (first == task) { await task; return; }
            if (first == listening) { await listening; if (task.IsCompleted) return; }
            over.Token.ThrowIfCancellationRequested();
            throw new IOException("O outro aparelho parou de responder.");
        }
        try
        {
            await link.Json(Say.Begin, new JsonObject
            {
                // Quem recebe põe na área de transferência. As versões até a 1.3 só guardam o arquivo.
                ["copy"] = copy, ["loose"] = files is [{ Data: not null }],
                ["files"] = new JsonArray([.. files.Select(f => (JsonNode)new JsonObject { ["p"] = f.Path, ["s"] = f.Size, ["t"] = new DateTimeOffset(f.Written).ToUnixTimeMilliseconds() })]),
                ["folders"] = Json.List(folders),
            });
            await Wait(ready.Task, 60);
            transfer.Run();
            // Um registro enche uma parte do canal da internet, ou um bom pedaço da rede local.
            var block = new byte[link.Direct ? 256 << 10 : RelayLink.Part - 64];
            long window = link.Direct ? 8 << 20 : 1_300_000;
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                await link.Send(Say.File, BitConverter.GetBytes(i));
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                try
                {
                    await using Stream source = file.Data is { } copied ? new MemoryStream(copied) : new FileStream(file.Local, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
                    for (long left = file.Size; left > 0;)
                    {
                        int read = await source.ReadAsync(block.AsMemory(0, (int)Math.Min(left, block.Length)), over.Token);
                        if (read == 0) throw new IOException($"“{Path.GetFileName(file.Local)}” mudou durante o envio.");
                        while (sent - Volatile.Read(ref acked) > window) await Wait(pulse.WaitAsync(over.Token), 40);
                        hash.AppendData(block, 0, read);
                        Volatile.Write(ref sent, sent + read);
                        await link.Send(Say.Data, block.AsMemory(0, read), over.Token);
                        left -= read;
                    }
                }
                catch (UnauthorizedAccessException) { throw new IOException($"{Here.System} não deixou ler “{Path.GetFileName(file.Local)}”."); }
                await link.Send(Say.Close, hash.GetHashAndReset());
            }
            await Wait(saved.Task, 120);
        }
        catch (OperationCanceledException) { await link.Bye("O envio foi cancelado."); throw; }
        catch (IOException e)
        {
            // O motivo que o outro PC mandou explica melhor do que a queda que veio depois.
            await Task.WhenAny(listening, Task.Delay(400));
            var first = listening.Exception?.InnerException as IOException ?? e;
            await link.Bye(first.Message);
            throw first == e ? e : new IOException(first.Message, e);
        }
        finally { over.Cancel(); try { await listening; } catch (Exception e) when (e is IOException or OperationCanceledException) { } }
    }
}

static class FileReceiver
{
    const string Staging = ".alvis-part-";
    static readonly HashSet<string> reserved = new(["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", .. "123456789¹²³".SelectMany(c => new[] { "COM" + c, "LPT" + c })], StringComparer.OrdinalIgnoreCase);
    // A mesma regra em todos os sistemas: o que chega ao Mac pode seguir dali para um PC.
    static readonly char[] invalid = [.. "\"<>|:*?\\/", .. Enumerable.Range(0, 32).Select(c => (char)c)];

    /// <summary>O caminho dentro da pasta de destino, ou erro quando ele tenta sair dela ou usa um nome que o Windows trata de outro jeito.</summary>
    internal static string Clean(string path)
    {
        var parts = path.Split('/');
        if (parts.Length > 32 || path.Length > 1000) throw new IOException("Um dos caminhos é longo demais.");
        foreach (var part in parts)
            if (part is "" or "." or ".." || part.Length > 240 || part.IndexOfAny(invalid) >= 0 || part[^1] is '.' or ' ' || part[0] == ' '
                || reserved.Contains(part.Split('.')[0].TrimEnd()) || part.StartsWith(Staging, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"Um dos arquivos tem um nome que este {Here.Pc} não aceita.");
        return Path.Combine(parts);
    }

    /// <summary>Apaga sobras de um recebimento que o programa não terminou.</summary>
    internal static void Sweep(string folder)
    {
        try
        {
            foreach (var left in new DirectoryInfo(folder).EnumerateDirectories(Staging + "*"))
                if (left.LinkTarget is null && Guid.TryParseExact(left.Name[Staging.Length..], "N", out _)) left.Delete(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string Free(string folder, string name, bool directory)
    {
        string bare = directory ? name : Path.GetFileNameWithoutExtension(name), tail = directory ? "" : Path.GetExtension(name);
        for (int n = 1; ; n++)
        {
            var path = Path.Combine(folder, n == 1 ? name : $"{bare} ({n}){tail}");
            if (!Path.Exists(path)) return path;
        }
    }

    static Clip? Loose(byte[] data, string name) => Clip.IsPng(data) ? new(Image: data) : name.EndsWith(".txt") ? new(Encoding.UTF8.GetString(data)) : null;

    internal static async Task Receive(ILink link, string folder, Transfer transfer, IClipboard board)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(transfer.Stop);
        string staging = "";
        async Task<(byte Kind, byte[] Body)> Next()
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(over.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                var found = await link.Receive(limit.Token);
                return found.Kind == Say.End ? throw new IOException(Say.Object(found.Body).Text("reason") is { Length: > 0 } why ? why : "O outro aparelho parou o envio.") : found;
            }
            catch (OperationCanceledException) when (!over.IsCancellationRequested) { throw new IOException("O outro aparelho parou de responder."); }
        }
        try
        {
            var (kind, body) = await Next();
            if (kind != Say.Begin) throw new IOException("A conexão foi alterada no caminho.");
            var about = Say.Object(body);
            var files = (about["files"] as JsonArray ?? []).Select(f => (Path: Clean(f.Text("p", 2000)), Size: (long)f.Number("s"), Written: (long)f.Number("t"))).ToArray();
            var folders = (about["folders"] as JsonArray ?? []).Select(f => Clean((string?)f ?? "")).ToArray();
            if (files.Length + folders.Length is 0 or > FileSender.Most || files.Any(f => f.Size < 0) || files.Select(f => f.Path).Concat(folders).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Length + folders.Length)
                throw new IOException("A lista de arquivos não é válida.");
            var tops = files.Select(f => f.Path).Concat(folders).Select(p => p.Split(Path.DirectorySeparatorChar)[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            transfer.Many = tops.Length > 1;
            transfer.Title = tops.Length == 1 ? tops[0] : $"{tops.Length} itens";
            (transfer.Count, transfer.Total) = (files.Length, files.Aggregate(0L, (all, f) => checked(all + f.Size)));
            System.IO.Directory.CreateDirectory(folder);
            try { if (new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder).AvailableFreeSpace < transfer.Total + (64 << 20)) throw new IOException("Não há espaço suficiente neste disco."); }
            catch (ArgumentException) { } // Uma pasta de rede não informa o espaço.
            staging = Path.Combine(folder, Staging + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(staging).Attributes |= FileAttributes.Hidden;
            foreach (var one in folders) System.IO.Directory.CreateDirectory(Path.Combine(staging, one));
            await link.Send(Say.Ready);
            transfer.Run();
            long got = 0, told = 0; int step = link.Direct ? 1 << 20 : 200_000;
            async Task Ack() { told = got; await link.Send(Say.Ack, BitConverter.GetBytes(got)); }
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                (kind, body) = await Next();
                if (kind != Say.File || body.Length != 4 || BitConverter.ToInt32(body) != i) throw new IOException("A conexão foi alterada no caminho.");
                var path = Path.Combine(staging, file.Path);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
                {
                    for (long left = file.Size; left > 0;)
                    {
                        (kind, body) = await Next();
                        if (kind != Say.Data || body.Length == 0 || body.Length > left) throw new IOException("A conexão foi alterada no caminho.");
                        await target.WriteAsync(body, over.Token);
                        hash.AppendData(body);
                        left -= body.Length; got += body.Length;
                        transfer.Move(body.Length);
                        if (got - told >= step) await Ack();
                    }
                    (kind, body) = await Next();
                    if (kind != Say.Close || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), body)) throw new IOException($"“{Path.GetFileName(file.Path)}” chegou com erro. Envie de novo.");
                }
                if (file.Written is > 0 and < 4102444800000) File.SetLastWriteTimeUtc(path, DateTimeOffset.FromUnixTimeMilliseconds(file.Written).UtcDateTime);
                if (got != told) await Ack();
            }
            over.Token.ThrowIfCancellationRequested();
            var saved = new List<string>();
            // Um texto ou uma imagem copiados vão direto para a área de transferência, sem virar arquivo aqui.
            if (about.Flag("copy") && about.Flag("loose") && files is [{ Size: > 0 and <= ClipFlow.Largest } only] && Loose(await File.ReadAllBytesAsync(Path.Combine(staging, only.Path), over.Token), only.Path) is { } clip && board.Write(clip))
                (transfer.Copied, tops) = (true, []);
            foreach (var top in tops)
            {
                string from = Path.Combine(staging, top); bool directory = System.IO.Directory.Exists(from);
                for (int attempt = 0; ; attempt++)
                {
                    var to = Free(folder, top, directory);
                    try { if (directory) System.IO.Directory.Move(from, to); else File.Move(from, to, false); saved.Add(to); break; }
                    catch (IOException) when (attempt < 5 && Path.Exists(to)) { } // Outro programa usou o mesmo nome agora.
                }
            }
            transfer.Saved = [.. saved];
            if (about.Flag("copy") && saved.Count > 0) transfer.Copied = board.Write(new(Files: transfer.Saved));
            await link.Send(Say.Saved);
        }
        catch (OperationCanceledException) { await link.Bye("O outro aparelho cancelou o recebimento."); throw; }
        catch (UnauthorizedAccessException) { const string why = Here.System + " não deixou gravar na pasta de destino."; await link.Bye(why); throw new IOException(why); }
        catch (Exception e) when (e is IOException or OverflowException) { await link.Bye(e is IOException ? e.Message : "A lista de arquivos não é válida."); throw; }
        finally { if (transfer.Saved.Length == 0 && !transfer.Copied) await link.Drain(); if (staging != "") try { System.IO.Directory.Delete(staging, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    }
}
