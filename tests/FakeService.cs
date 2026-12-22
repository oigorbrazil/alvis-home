using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace AlvisHome.Tests;

/// <summary>Um Supabase de mentira em 127.0.0.1: contas, tabela `devices` com uma pessoa por linha e Realtime.</summary>
sealed class FakeService : IDisposable
{
    sealed class Line(WebSocket socket, HttpListenerContext call) { internal readonly WebSocket Socket = socket; internal readonly HashSet<string> Topics = []; internal readonly SemaphoreSlim Turn = new(1);
        // Fora do Windows, o Abort do WebSocket deixa a conexão aberta.
        internal void Drop() { Socket.Abort(); if (!OperatingSystem.IsWindows()) try { call.Response.Abort(); } catch (ObjectDisposedException) { } }
    }

    // Fora do Windows, um endereço em números faz o HttpListener esperar 5 s pelo DNS.
    HttpListener door = null!;
    readonly ConcurrentDictionary<string, string> access = new(), refresh = new();
    readonly HashSet<string> used = [];
    readonly ConcurrentDictionary<Line, byte> lines = new();
    internal readonly List<JsonObject> Rows = [];
    internal readonly List<(string Topic, string Event, JsonNode Payload)> Heard = [];
    internal int Renewals, Refusals, Largest;
    internal string Challenge = "", Back = "";
    internal const string Pin = "482913";
    /// <summary>Derruba as próximas mensagens que o teste escolher.</summary>
    internal Func<string, string, JsonNode, bool>? Drop;

    internal Service Service { get; }

    internal FakeService(int only = 0)
    {
        for (int port = only > 0 ? only : 47000 + RandomNumberGenerator.GetInt32(900); ; port++)
            try { door = new(); door.Prefixes.Add($"http://{(OperatingSystem.IsWindows() ? "127.0.0.1" : "*")}:{port}/"); door.Start(); Service = new($"http://127.0.0.1:{port}", "sb_publishable_teste_local"); break; }
            catch (HttpListenerException) when (port < 48900 && only == 0) { }
        _ = Task.Run(async () => { while (door.IsListening) try { var call = await door.GetContextAsync(); _ = Task.Run(() => Serve(call)); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; } });
    }

    static string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));

    internal JsonObject Login(string user, int lasts = 3600)
    {
        string a = Token(), r = Token();
        access[a] = user; refresh[r] = user;
        return new()
        {
            ["access_token"] = a, ["refresh_token"] = r, ["expires_in"] = lasts,
            ["user"] = new JsonObject { ["id"] = user, ["email"] = "ana@exemplo.test", ["created_at"] = "2026-01-01T00:00:00Z", ["user_metadata"] = new JsonObject { ["name"] = "Ana" } },
        };
    }

    async Task Serve(HttpListenerContext call)
    {
        try
        {
            var path = call.Request.Url!.AbsolutePath;
            if (path == "/realtime/v1/websocket" && call.Request.IsWebSocketRequest) { await Talk((await call.AcceptWebSocketAsync(null)).WebSocket, call); return; }
            using var reader = new StreamReader(call.Request.InputStream);
            var text = await reader.ReadToEndAsync();
            var body = text == "" ? null : JsonNode.Parse(text);
            var (status, answer) = call.Request.Headers["apikey"] != Service.Key ? (401, new JsonObject { ["code"] = "no_key" }) : Answer(call.Request, path, body);
            var data = answer is null ? [] : Encoding.UTF8.GetBytes(answer.ToJsonString());
            call.Response.StatusCode = status;
            call.Response.ContentType = "application/json";
            await call.Response.OutputStream.WriteAsync(data);
            call.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or WebSocketException or ObjectDisposedException or OperationCanceledException) { }
    }

    (int, JsonNode?) Answer(HttpListenerRequest request, string path, JsonNode? body)
    {
        static (int, JsonNode?) No(int status, string code) => (status, new JsonObject { ["error_code"] = code });
        var query = request.QueryString;
        switch (path)
        {
            case "/auth/v1/settings": return (200, new JsonObject { ["external"] = new JsonObject { ["email"] = true, ["google"] = true, ["github"] = false } });
            case "/auth/v1/otp": (Challenge, Back) = ((string)body!["code_challenge"]!, query["redirect_to"]!); return (200, new JsonObject());
            case "/auth/v1/verify": return (string)body!["token"]! == Pin ? (200, Login(Users.Ana)) : No(403, "otp_expired");
            case "/auth/v1/logout": return (204, null);
            case "/auth/v1/token" when query["grant_type"] == "pkce":
                var hash = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes((string)body!["code_verifier"]!))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                return hash == Challenge && (string)body["auth_code"]! == "codigo-do-navegador" ? (200, Login(Users.Ana)) : No(400, "bad_code_verifier");
            case "/auth/v1/token":
                lock (used)
                {
                    var old = (string)body!["refresh_token"]!;
                    // Um token renovado duas vezes encerra a conta, como no serviço real.
                    if (!used.Add(old)) { Refusals++; return No(400, "refresh_token_already_used"); }
                    if (!refresh.TryGetValue(old, out var user)) return No(400, "refresh_token_not_found");
                    Renewals++;
                    return (200, Login(user));
                }
            case "/rest/v1/devices":
                if (!access.TryGetValue((request.Headers["Authorization"] ?? "").Replace("Bearer ", ""), out var who)) return (401, new JsonObject { ["code"] = "PGRST301" });
                lock (Rows)
                {
                    bool Mine(JsonObject r) => (string)r["user_id"]! == who && (query["id"] is not { } id || id == "eq." + r["id"]) && (query["user_id"] is not { } u || u == "eq." + r["user_id"]);
                    var found = Rows.Where(Mine).ToArray();
                    switch (request.HttpMethod)
                    {
                        case "GET": return (200, new JsonArray([.. found.Select(r => r.DeepClone())]));
                        case "DELETE": Rows.RemoveAll(r => found.Contains(r)); return (204, null);
                        case "PATCH": foreach (var row in found) foreach (var (k, v) in body!.AsObject()) row[k] = v?.DeepClone(); return (200, new JsonArray([.. found.Select(r => r.DeepClone())]));
                        default:
                            var fresh = body!.DeepClone().AsObject();
                            if (((string)fresh["name"]!).Length is 0 or > 80 || ((string)fresh["system"]!).Length > 80) return (400, new JsonObject { ["code"] = "23514" });
                            Rows.RemoveAll(r => (string)r["id"]! == (string)fresh["id"]! && (string)r["user_id"]! == who);
                            fresh["user_id"] = who; Rows.Add(fresh);
                            return (201, null);
                    }
                }
        }
        return (404, new JsonObject());
    }

    async Task Talk(WebSocket socket, HttpListenerContext call)
    {
        var line = new Line(socket, call); lines[line] = 0;
        var buffer = new byte[1 << 20];
        try
        {
            while (true)
            {
                int size = 0; ValueWebSocketReceiveResult part;
                do { part = await socket.ReceiveAsync(buffer.AsMemory(size), default); size += part.Count; } while (!part.EndOfMessage);
                if (part.MessageType == WebSocketMessageType.Close) return;
                Largest = Math.Max(Largest, size);
                if (size > 256 * 1024) continue; // O serviço descarta em silêncio.
                var message = JsonNode.Parse(buffer.AsSpan(0, size))!;
                string topic = (string)message["topic"]!, name = (string)message["event"]!;
                Task Reply(string status) => Send(line, new JsonObject { ["topic"] = topic, ["event"] = "phx_reply", ["ref"] = message["ref"]?.DeepClone(), ["payload"] = new JsonObject { ["status"] = status, ["response"] = new JsonObject() } });
                if (name == "phx_join") { lock (line.Topics) line.Topics.Add(topic); await Reply("ok"); }
                else if (name == "phx_leave") { lock (line.Topics) line.Topics.Remove(topic); await Reply("ok"); }
                else if (name == "heartbeat") await Reply("ok");
                else if (name == "broadcast")
                {
                    bool inside; lock (line.Topics) inside = line.Topics.Contains(topic);
                    if (!inside) { await Reply("error"); continue; }
                    var payload = message["payload"]!; var what = (string)payload["event"]!;
                    lock (Heard) Heard.Add((topic, what, payload["payload"]!.DeepClone()));
                    if (Drop?.Invoke(topic, what, payload["payload"]!) == true) continue;
                    foreach (var other in lines.Keys)
                    {
                        bool there; lock (other.Topics) there = other != line && other.Topics.Contains(topic);
                        if (there) await Send(other, new JsonObject { ["topic"] = topic, ["event"] = "broadcast", ["ref"] = null, ["payload"] = payload.DeepClone() });
                    }
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { lines.TryRemove(line, out _); }
    }

    static async Task Send(Line line, JsonObject message)
    {
        await line.Turn.WaitAsync();
        try { if (line.Socket.State == WebSocketState.Open) await line.Socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, default); }
        catch (WebSocketException) { }
        finally { line.Turn.Release(); }
    }

    /// <summary>Repete uma mensagem já enviada, como faria alguém que gravou o tráfego.</summary>
    internal async Task Replay(string topic, string name, JsonNode payload)
    {
        foreach (var other in lines.Keys)
            await Send(other, new JsonObject { ["topic"] = topic, ["event"] = "broadcast", ["ref"] = null, ["payload"] = new JsonObject { ["type"] = "broadcast", ["event"] = name, ["payload"] = payload.DeepClone() } });
    }

    internal void Cut() { foreach (var line in lines.Keys) line.Drop(); }
    public void Dispose() { Cut(); door.Close(); }
}

static class Users { internal const string Ana = "a1a1a1a1-0000-4000-8000-000000000001", Beto = "b2b2b2b2-0000-4000-8000-000000000002"; }
