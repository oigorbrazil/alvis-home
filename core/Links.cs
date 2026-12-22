using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace AlvisHome;

/// <summary>Uma conexão cifrada entre dois aparelhos, direta ou pela internet.</summary>
public interface ILink : IAsyncDisposable
{
    bool Direct { get; }
    Task Send(byte kind, ReadOnlyMemory<byte> body = default, CancellationToken stop = default);
    /// <summary>O próximo registro. Depois de um cancelamento a conexão não serve mais.</summary>
    Task<(byte Kind, byte[] Body)> Receive(CancellationToken stop = default);
}

abstract class Link(Sealer sending, Sealer receiving) : ILink
{
    internal const int Largest = 4 << 20;
    readonly SemaphoreSlim turn = new(1);
    public abstract bool Direct { get; }
    protected abstract Task Write(byte[] record);
    protected abstract Task<byte[]> Read(CancellationToken stop);

    public async Task Send(byte kind, ReadOnlyMemory<byte> body = default, CancellationToken stop = default)
    {
        if (body.Length > Largest) throw new ArgumentException("Registro grande demais.");
        await turn.WaitAsync(stop);
        try { await Write(sending.Seal(kind, body.Span)); }
        catch (Exception e) when (Fell(e)) { throw new IOException("A conexão caiu.", e); }
        finally { turn.Release(); }
    }

    public async Task<(byte Kind, byte[] Body)> Receive(CancellationToken stop = default)
    {
        try
        {
            var plain = receiving.Open(await Read(stop));
            return (plain[0], plain[1..]);
        }
        catch (Exception e) when (Fell(e)) { throw new IOException("A conexão caiu.", e); }
        catch (CryptographicException e) { throw new IOException("A conexão foi alterada no caminho.", e); }
    }

    static bool Fell(Exception e) => e is SocketException or ObjectDisposedException or EndOfStreamException || e is IOException { InnerException: SocketException };

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

sealed class TcpLink(TcpClient client, Sealer sending, Sealer receiving) : Link(sending, receiving)
{
    readonly NetworkStream stream = client.GetStream();
    public override bool Direct => true;

    protected override async Task Write(byte[] record)
    {
        var packet = new byte[4 + record.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, record.Length);
        record.CopyTo(packet, 4);
        await stream.WriteAsync(packet);
    }

    protected override async Task<byte[]> Read(CancellationToken stop)
    {
        var head = new byte[4];
        await stream.ReadExactlyAsync(head, stop);
        int length = BinaryPrimitives.ReadInt32LittleEndian(head);
        if (length is < 17 or > Largest + 17) throw new IOException("A conexão foi alterada no caminho.");
        var record = new byte[length];
        await stream.ReadExactlyAsync(record, stop);
        return record;
    }

    int closed;
    /// <summary>
    /// Fecha em ordem. Com dados ainda na fila, o Windows cortaria a conexão e o outro lado perderia o último registro,
    /// que diz por que ela acabou. Por isso este lado termina de ler antes. Quem chama espera no máximo um segundo;
    /// um aparelho lento tem mais quatro, por fora.
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closed, 1) == 1) return;
        await Task.WhenAny(Task.Run(Finish), Task.Delay(1000));
    }

    async Task Finish()
    {
        try
        {
            client.Client.Shutdown(SocketShutdown.Send);
            using var limit = new CancellationTokenSource(5000);
            var rest = new byte[64 << 10];
            while (await client.Client.ReceiveAsync(rest, limit.Token) > 0) { }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }
        client.Dispose();
    }
}

/// <summary>Reserva pela internet. Cada registro vai em partes de até 110 KB, em ordem e com ritmo limitado.</summary>
sealed class RelayLink : Link
{
    internal const int Part = 110_000;
    readonly Realtime line; readonly string topic, side;
    readonly Channel<byte[]> records = Channel.CreateUnbounded<byte[]>();
    readonly CancellationTokenSource ended = new();
    long next, expected; int waiting; byte[]? building; int filled;

    internal RelayLink(Realtime line, string topic, bool viewer, Sealer sending, Sealer receiving) : base(sending, receiving) =>
        (this.line, this.topic, side) = (line, topic, viewer ? "v" : "h");

    public override bool Direct => false;
    internal Task Join() => line.Join(topic, Hear);

    void Hear(string name, JsonNode body)
    {
        if (name != "r" || body.Text("s") == side) return;
        try
        {
            var piece = Identity.Decode(body.Text("d", 200_000));
            long number = (long)body.Number("n"); int offset = (int)body.Number("o"), total = (int)body.Number("t");
            if (number != expected || offset != filled || total is < 17 or > Largest + 17 || offset + piece.Length > total || offset > 0 && building?.Length != total)
                throw new IOException("A internet perdeu parte da transmissão.");
            building ??= new byte[total];
            piece.CopyTo(building, offset);
            filled += piece.Length;
            if (filled < total) return;
            if (Interlocked.Add(ref waiting, total) > 24 << 20) throw new IOException("Este PC não acompanhou a transmissão.");
            records.Writer.TryWrite(building);
            (building, filled) = (null, 0);
            expected++;
        }
        catch (Exception e) when (e is IOException or FormatException) { records.Writer.TryComplete(e as IOException ?? new IOException("A internet perdeu parte da transmissão.")); }
    }

    protected override async Task Write(byte[] record)
    {
        for (int offset = 0; offset < record.Length; offset += Part)
        {
            var piece = record.AsSpan(offset, Math.Min(Part, record.Length - offset)).ToArray();
            await line.Send(topic, "r", new JsonObject { ["s"] = side, ["n"] = next, ["o"] = offset, ["t"] = record.Length, ["d"] = Identity.Encode(piece) }, ended.Token);
            // O plano gratuito aceita 100 mensagens por segundo, contando quem manda e quem recebe.
            if (piece.Length > 8192) await Task.Delay(30, ended.Token);
        }
        next++;
    }

    protected override async Task<byte[]> Read(CancellationToken stop)
    {
        try
        {
            var record = await records.Reader.ReadAsync(stop);
            Interlocked.Add(ref waiting, -record.Length);
            return record;
        }
        catch (ChannelClosedException e) { throw e.InnerException as IOException ?? new IOException("A conexão caiu."); }
    }

    public override ValueTask DisposeAsync()
    {
        ended.Cancel();
        line.Leave(topic);
        records.Writer.TryComplete();
        return base.DisposeAsync();
    }
}

/// <summary>Um lado de uma tentativa de conexão. As portas e a chave temporária só existem enquanto ela dura.</summary>
sealed class Meeting : IDisposable
{
    readonly string session; readonly bool viewer, loopback;
    readonly Identity me, brief = new(); readonly Device peer;
    readonly TcpListener door;
    byte[]? secret;

    internal Meeting(string session, bool viewer, Identity me, Device peer, bool loopback)
    {
        (this.session, this.viewer, this.me, this.peer, this.loopback) = (session, viewer, me, peer, loopback);
        door = loopback ? new(IPAddress.Loopback, 0) : TcpListener.Create(0);
        door.Start(8);
        int port = ((IPEndPoint)door.LocalEndpoint).Port;
        Addresses = [.. (loopback ? [IPAddress.Loopback] : Network.Addresses()).Select(a => new IPEndPoint(a, port).ToString())];
    }

    internal string Public => brief.Public;
    internal string[] Addresses { get; }

    /// <summary>A chave junta o segredo temporário, que some no fim, e o fixo, que prova quem é o outro aparelho.</summary>
    internal void Know(string theirs) => secret = [.. brief.Secret(theirs), .. me.Secret(peer.Key)];

    byte[] Key(string label) => Identity.Derive(secret ?? throw new InvalidOperationException(), "alvis-home-v1|" + session, label);
    Sealer Side(string way, bool ofViewer) => new(Key(way + (ofViewer ? "|viewer" : "|host")));

    /// <summary>Escuta e disca ao mesmo tempo. Nulo quando nenhum caminho direto abriu no prazo.</summary>
    internal async Task<ILink?> Direct(string[] addresses, TimeSpan limit, CancellationToken stop)
    {
        if (limit <= TimeSpan.Zero) return null; // Sem prazo, uma conexão local ainda poderia ganhar por um instante.
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        over.CancelAfter(limit);
        var winner = new TaskCompletionSource<TcpClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] mine = Key(viewer ? "proof|viewer" : "proof|host"), other = Key(viewer ? "proof|host" : "proof|viewer");
        Sealer sending = Side("direct", viewer), receiving = Side("direct", !viewer);

        async Task Prove(TcpClient client)
        {
            bool kept = false;
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                var got = new byte[32];
                if (viewer) await stream.WriteAsync(mine, over.Token);
                await stream.ReadExactlyAsync(got, over.Token);
                if (!CryptographicOperations.FixedTimeEquals(got, other)) return;
                if (!viewer)
                {
                    await stream.WriteAsync(mine, over.Token);
                    // Quem vê escolhe um caminho só. O byte chega apenas na conexão escolhida.
                    if (await stream.ReadAsync(got.AsMemory(0, 1), over.Token) != 1 || got[0] != 1) return;
                }
                kept = winner.TrySetResult(client);
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            finally { if (!kept) client.Dispose(); }
        }
        async Task Accept()
        {
            var each = new List<Task>();
            try { while (each.Count < 64) each.Add(Prove(await door.AcceptTcpClientAsync(over.Token))); }
            catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
            await Task.WhenAll(each);
        }
        async Task Dial(IPEndPoint address)
        {
            var client = new TcpClient(address.AddressFamily);
            try { await client.ConnectAsync(address, over.Token); }
            catch (Exception e) when (e is SocketException or OperationCanceledException) { client.Dispose(); return; }
            await Prove(client);
        }

        var tries = addresses.Take(12).Select(a => IPEndPoint.TryParse(a, out var found) && found.Port > 0 && Network.Local(found.Address, loopback) ? Dial(found) : Task.CompletedTask)
            .Append(Accept()).ToArray();
        TcpClient? chosen = null;
        try { chosen = await winner.Task.WaitAsync(over.Token); } catch (OperationCanceledException) { }
        over.Cancel();
        await Task.WhenAll(tries);
        // Um caminho pode ter ficado pronto no mesmo instante em que o prazo acabou.
        if (chosen is null && winner.Task.IsCompletedSuccessfully) chosen = winner.Task.Result;
        if (stop.IsCancellationRequested) { chosen?.Dispose(); stop.ThrowIfCancellationRequested(); }
        if (chosen is null) { sending.Dispose(); receiving.Dispose(); return null; }
        if (viewer)
            try { await chosen.GetStream().WriteAsync(new byte[] { 1 }, stop); }
            catch (Exception e) when (e is IOException or SocketException) { chosen.Dispose(); return null; }
        return new TcpLink(chosen, sending, receiving);
    }

    /// <summary>O canal pela internet. O nome dele vem da chave da sessão, então só os dois lados o conhecem.</summary>
    internal async Task<RelayLink> Relay(Realtime line)
    {
        var link = new RelayLink(line, "realtime:alvis-home-" + Convert.ToHexStringLower(Key("topic")), viewer, Side("relay", viewer), Side("relay", !viewer));
        try { await link.Join().WaitAsync(TimeSpan.FromSeconds(8)); return link; }
        catch (TimeoutException) { await link.DisposeAsync(); throw new IOException("Sem conexão com a internet."); }
    }

    public void Dispose() { door.Stop(); brief.Dispose(); }
}

static partial class Network
{
    /// <summary>Endereços da rede local e de VPN. Só eles valem como caminho direto.</summary>
    internal static bool Local(IPAddress address, bool loopback)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return loopback;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6UniqueLocal || (address.GetAddressBytes()[0] & 0xE0) == 0x20;
        var b = address.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || b[0] == 100 && b[1] is >= 64 and <= 127;
    }

    static IEnumerable<IPInterfaceProperties> Up() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback).Select(n => n.GetIPProperties());

    internal static IPAddress[] Addresses()
    {
        try
        {
            return [.. Up().OrderByDescending(i => i.GatewayAddresses.Count).SelectMany(i => i.UnicastAddresses).Where(a => Local(a.Address, false))
                .OrderBy(a => a.Address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).Select(a => a.Address).Distinct().Take(12)];
        }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>Um resumo do endereço físico de cada roteador. Só aparelhos da mesma conta conseguem comparar.</summary>
    internal static string[] Marks(string owner)
    {
        try
        {
            var found = new List<string>();
            foreach (var gateway in Up().SelectMany(i => i.GatewayAddresses).Select(g => g.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any)).Distinct().Take(4))
            {
                var mac = new byte[8]; int length = mac.Length;
                if (SendARP(BitConverter.ToUInt32(gateway.GetAddressBytes()), 0, mac, ref length) != 0 || length < 6 || mac.All(b => b == 0)) continue;
                found.Add(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"alvis-home-rede|{owner}|{Convert.ToHexString(mac, 0, length)}")))[..32]);
            }
            return [.. found];
        }
        catch (NetworkInformationException) { return []; }
    }

    [LibraryImport("iphlpapi")]
    private static partial int SendARP(uint destination, uint source, [Out] byte[] mac, ref int length);
}
