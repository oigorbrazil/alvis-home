using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>Mensagens curtas e cifradas entre dois aparelhos da conta, pelo Realtime.</summary>
sealed class Signals(Realtime line, Identity me, string owner, string id, Func<string, Device?> find) : IDisposable
{
    static readonly TimeSpan Window = TimeSpan.FromSeconds(120);
    readonly ConcurrentDictionary<string, DateTimeOffset> seen = new();
    readonly string inbox = Topic(owner, id);

    internal event Action<Device, JsonObject>? Heard;
    /// <summary>Alguém que não está na lista falou. O conteúdo é ignorado; só vale como aviso para conferir a conta.</summary>
    internal event Action? Stranger;

    static string Topic(string owner, string device) => "realtime:alvis-home-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"alvis-home-v1|{owner}|{device}")));

    byte[] KeyFor(Device peer, bool sending)
    {
        var (from, to) = sending ? (id, peer.Id) : (peer.Id, id);
        return Identity.Derive(me.Secret(peer.Key), "alvis-home-v1|" + owner, $"signal|{from}|{to}");
    }

    internal Task Listen() => line.Join(inbox, (name, body) =>
    {
        if (name != "signal") return;
        if (find(body.Text("from")) is not { } peer) { Stranger?.Invoke(); return; }
        if (!peer.Speaks || peer.Id == id) return;
        var data = JsonNode.Parse(Envelope.Open(KeyFor(peer, false), Identity.Decode(body.Text("data", 40000)), $"{peer.Id}|{id}")) as JsonObject;
        var now = DateTimeOffset.UtcNow;
        string number = data.Text("id");
        var sent = DateTimeOffset.FromUnixTimeSeconds((long)Math.Clamp(data.Number("time"), 0, 253402300799));
        if (data is null || number.Length != 32 || (now - sent).Duration() > Window) return;
        foreach (var (old, until) in seen) if (until < now) seen.TryRemove(old, out _);
        if (seen.Count > 4000 || !seen.TryAdd(peer.Id + number, now + Window * 2)) return;
        Heard?.Invoke(peer, data);
    });

    internal async Task Send(Device peer, JsonObject data)
    {
        data["id"] = Guid.NewGuid().ToString("N");
        data["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var packet = Envelope.Seal(KeyFor(peer, true), Encoding.UTF8.GetBytes(data.ToJsonString()), $"{id}|{peer.Id}");
        var topic = Topic(owner, peer.Id);
        try { await line.Reach(topic).WaitAsync(TimeSpan.FromSeconds(8)); }
        catch (TimeoutException) { throw new IOException("Sem conexão com a internet."); }
        await line.Send(topic, "signal", new JsonObject { ["from"] = id, ["data"] = Identity.Encode(packet) });
    }

    public void Dispose() => line.Leave(inbox);
}
