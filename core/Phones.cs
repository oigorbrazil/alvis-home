using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>
/// O canal do app Android com este PC, igual ao do Alvis: o celular pergunta, o PC responde.
/// Só recebe a tela, e só depois de a pessoa pedir aqui e confirmar no celular.
/// </summary>
sealed class PhoneLink : IDisposable
{
    readonly Realtime line; readonly string topic; readonly byte[] requests, replies;
    readonly Dictionary<string, DateTimeOffset> seen = [];
    readonly Lock turn = new();
    PhoneViewing? viewing;
    internal Device Device { get; }

    internal PhoneLink(Realtime line, Identity me, string owner, string pc, Device phone)
    {
        (this.line, Device) = (line, phone);
        byte[] secret = me.Secret(phone.Key); string salt = $"opus-v1/{owner}/{pc}/{phone.Id}";
        topic = "realtime:opus-" + Convert.ToHexStringLower(Identity.Derive(secret, salt, "topic"));
        (requests, replies) = (Identity.Derive(secret, salt, "request"), Identity.Derive(secret, salt, "reply"));
        _ = line.Join(topic, Heard);
    }

    internal PhoneViewing Open()
    {
        lock (turn) { viewing?.End("Outra janela abriu este celular."); return viewing = new(Device); }
    }

    void Heard(string name, JsonNode body)
    {
        if (name != "request") return;
        var data = JsonNode.Parse(Envelope.Open(requests, Identity.Decode(body.Text("data", 400_000)), "")) as JsonObject;
        var now = DateTimeOffset.UtcNow; string id = data.Text("id");
        if (id.Length != 36 || Math.Abs(now.ToUnixTimeSeconds() - data.Number("time")) > 90 || data?["body"] is not JsonObject request) return;
        foreach (var old in seen.Where(s => s.Value < now).Select(s => s.Key).ToArray()) seen.Remove(old);
        if (seen.Count >= 1200 || !seen.TryAdd(id, now.AddSeconds(185))) return;
        _ = Reply(id, Answer(request));
    }

    JsonObject Answer(JsonObject request)
    {
        static JsonObject Wrong(string text) => new() { ["error"] = text };
        if (request.Text("action") != "phone-screen") return Wrong("Este é o Alvis Home. Aqui você pode mostrar a tela deste celular.");
        lock (turn)
        {
            if (viewing is not { Active: true } open) return Wrong("No PC, abra o Alvis Home e clique em Ver tela neste celular.");
            string op = request.Text("op");
            if (op == "ready" && open.Waiting) return new() { ["ticket"] = open.Ticket };
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Text("ticket")), Encoding.UTF8.GetBytes(open.Ticket))) return Wrong("No PC, abra o Alvis Home e clique em Ver tela neste celular.");
            if (op == "stop") { open.End("O celular parou de mostrar a tela."); return new() { ["ok"] = true }; }
            string jpeg = request.Text("jpeg", 90_001);
            if (op != "frame" || jpeg.Length > 90_000 || jpeg != "" && !jpeg.StartsWith("/9j/")) return Wrong("Transmissão inválida.");
            try { open.Take(jpeg == "" ? [] : Convert.FromBase64String(jpeg)); } catch (FormatException) { return Wrong("Transmissão inválida."); }
            return new() { ["ok"] = true };
        }
    }

    async Task Reply(string id, JsonObject answer)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, true)) gzip.Write(Encoding.UTF8.GetBytes(answer.ToJsonString()));
        var data = Envelope.Seal(replies, packed.ToArray(), $"{id}/0/{packed.Length}");
        try { await line.Send(topic, "reply", new JsonObject { ["id"] = id, ["offset"] = 0, ["total"] = packed.Length, ["data"] = Identity.Encode(data) }); }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
    }

    public void Dispose() { line.Leave(topic); lock (turn) viewing?.End("O celular saiu da conta."); }
}
