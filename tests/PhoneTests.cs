using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace AlvisHome.Tests;

static class PhoneTests
{
    /// <summary>O lado do celular, com os mesmos passos de `CloudLink.java` e `ScreenShare.java`.</summary>
    internal sealed class Phone : IAsyncDisposable
    {
        internal readonly string Id = Guid.NewGuid().ToString(); readonly Identity key = new(); readonly Realtime line; readonly FakeService service;
        readonly Dictionary<string, TaskCompletionSource<JsonObject>> waiting = []; byte[] send = [], read = []; string topic = "";
        internal Phone(FakeService service)
        {
            (this.service, line) = (service, new(service.Service)); line.Start();
            lock (service.Rows) service.Rows.Add(new() { ["id"] = Id, ["user_id"] = Users.Ana, ["name"] = "Celular da Ana", ["system"] = "Android|op1|" + key.Public, ["seen_at"] = DateTimeOffset.UtcNow.ToString("O") });
        }
        internal async Task Link(string pc)
        {
            JsonObject row; lock (service.Rows) row = service.Rows.Single(r => (string)r["id"]! == pc);
            var system = (string)row["system"]!;
            Check.That(system.Contains("|auto|op1|"), "o Android considera o PC disponível");
            var secret = key.Secret(system[(system.IndexOf("|op1|") + 5)..].Split('|')[0]); var salt = $"opus-v1/{Users.Ana}/{pc}/{Id}";
            (send, read, topic) = (Identity.Derive(secret, salt, "request"), Identity.Derive(secret, salt, "reply"), "realtime:opus-" + Convert.ToHexStringLower(Identity.Derive(secret, salt, "topic")));
            await line.Join(topic, (name, body) =>
            {
                if (name != "reply") return;
                string id = (string)body["id"]!; int offset = (int)body["offset"]!, total = (int)body["total"]!;
                var data = Envelope.Open(read, Identity.Decode((string)body["data"]!), $"{id}/{offset}/{total}");
                Check.Same(total, data.Length, "resposta em uma parte");
                using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress); using var text = new StreamReader(gzip);
                lock (waiting) if (waiting.Remove(id, out var one)) one.SetResult(JsonNode.Parse(text.ReadToEnd())!.AsObject());
            });
        }
        internal async Task<JsonObject> Call(JsonObject body, double limit = 10)
        {
            var id = Guid.NewGuid().ToString(); var done = new TaskCompletionSource<JsonObject>(); lock (waiting) waiting[id] = done;
            var raw = new JsonObject { ["id"] = id, ["time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["body"] = body }.ToJsonString();
            await line.Send(topic, "request", new JsonObject { ["data"] = Identity.Encode(Envelope.Seal(send, Encoding.UTF8.GetBytes(raw), "")) });
            return await done.Task.WaitAsync(TimeSpan.FromSeconds(limit));
        }
        /// <summary>O PC pode ainda estar entrando no canal, e um pedido feito antes disso se perde. O celular insiste.</summary>
        internal async Task<JsonObject> First(JsonObject body)
        {
            for (int i = 0; ; i++) try { return await Call((JsonObject)body.DeepClone(), 2); } catch (TimeoutException) when (i < 5) { }
        }
        public ValueTask DisposeAsync() => line.DisposeAsync();
    }

    static async Task TelaDoCelular()
    {
        using var service = new FakeService(); await using var pc = new Pc(service, "SALA"); pc.Node.Start();
        await Check.Until(() => pc.Node.State == NodeState.Online, "na conta");
        await using var phone = new Phone(service); await pc.Node.Refresh(); await phone.Link(pc.Node.Id);
        var device = pc.See("Celular da Ana"); Check.Same(DeviceKind.Phone, device.Kind, "tipo");
        Check.That(((string)(await phone.First(new() { ["action"] = "catalog" }))["error"]!).Contains("Alvis Home"), "outros pedidos têm explicação");
        Check.That((await phone.Call(new() { ["action"] = "phone-screen", ["op"] = "ready" }))["error"] is not null, "sem alguém vendo, o PC não aceita");
        await using var view = (PhoneViewing)await pc.Node.View(device);
        Check.That(view.Waiting, "espera o celular");
        string ticket = (string)(await phone.Call(new() { ["action"] = "phone-screen", ["op"] = "ready" }))["ticket"]!;
        byte[] shown = []; view.Show = f => { shown = f.Jpeg.ToArray(); return Task.CompletedTask; };
        var jpeg = new byte[60_000]; RandomNumberGenerator.Fill(jpeg); (jpeg[0], jpeg[1], jpeg[2]) = (255, 216, 255);
        JsonObject Frame(string t) => new() { ["action"] = "phone-screen", ["op"] = "frame", ["ticket"] = t, ["jpeg"] = Convert.ToBase64String(jpeg) };
        Check.That((await phone.Call(Frame("errado")))["error"] is not null, "bilhete errado");
        Check.That((bool)(await phone.Call(Frame(ticket)))["ok"]!, "quadro aceito");
        await Check.Until(() => shown.Length > 0, "imagem"); Check.That(shown.AsSpan().SequenceEqual(jpeg) && !view.Waiting, "imagem igual");
        await phone.Call(new() { ["action"] = "phone-screen", ["op"] = "stop", ["ticket"] = ticket });
        Check.Same("O celular parou de mostrar a tela.", await view.Ended.WaitAsync(TimeSpan.FromSeconds(5)), "fim");
    }
}
