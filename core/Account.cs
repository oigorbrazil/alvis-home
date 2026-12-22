using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AlvisHome;

public class ServiceError(string message, string code = "") : Exception(message) { public string Code => code; }
/// <summary>O serviço respondeu e não aceitou.</summary>
public sealed class Refused(string message, string code = "") : ServiceError(message, code);

/// <summary>O projeto Supabase das contas Alvis e a chave pública dele.</summary>
public sealed record Service(string Url, string Key)
{
    public static Service Official()
    {
        using var stream = typeof(Service).Assembly.GetManifestResourceStream("conta.json")!;
        var data = JsonNode.Parse(stream)!;
        return new((string)data["url"]!, (string)data["key"]!);
    }
    internal string Socket => Url.Replace("https://", "wss://").Replace("http://", "ws://") + "/realtime/v1/websocket?vsn=1.0.0&apikey=" + Uri.EscapeDataString(Key);
}

public sealed record Person(string Id, string Email, string Name)
{
    public string Shown => Name != "" ? Name : Email;
}

/// <summary>A conta Alvis. A sessão fica no mesmo arquivo do aplicativo Alvis, então entrar em um vale para o outro.</summary>
public sealed partial class Account(Vault keys, Service service)
{
    const string File = "sessao";
    public static readonly (string Kind, string Name)[] Outside =
        [("google", "Google"), ("azure", "Microsoft"), ("github", "GitHub"), ("apple", "Apple"), ("discord", "Discord")];

    static readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(20) };
    static readonly string[] over = ["refresh_token_not_found", "refresh_token_already_used", "session_not_found", "session_expired", "user_not_found", "user_banned", "invalid_grant"];
    static readonly Dictionary<string, string> words = new()
    {
        ["email_address_not_authorized"] = "O serviço ainda não envia e-mail para este endereço.",
        ["email_address_invalid"] = "Confira o e-mail e tente de novo.",
        ["validation_failed"] = "Confira o e-mail e tente de novo.",
        ["over_email_send_rate_limit"] = "O serviço atingiu o limite de e-mails por hora. Tente mais tarde.",
        ["over_request_rate_limit"] = "O serviço pediu uma pausa por excesso de pedidos. Tente daqui a pouco.",
        ["signup_disabled"] = "O serviço de contas não está aceitando contas novas.",
        ["email_provider_disabled"] = "A entrada por e-mail está desligada no serviço de contas.",
        ["otp_disabled"] = "A entrada por e-mail está desligada no serviço de contas.",
        ["provider_disabled"] = "Este login está desligado no serviço de contas.",
        ["otp_expired"] = "O código ou o link expirou. Peça outro.",
        ["flow_state_expired"] = "O link expirou. Peça outro.",
        ["flow_state_not_found"] = "Este link já foi usado. Peça outro.",
        ["bad_code_verifier"] = "O link não pertence a este pedido. Peça outro.",
        ["user_banned"] = "Esta conta está bloqueada no serviço.",
    };

    public Service Service => service;

    public JsonObject? Session => keys.Read(File) is { } kept && kept.Text("refresh", 4000) != "" && kept.Text("project") == service.Url ? kept : null;
    public Person? Who => Session?["user"] is { } user && user.Text("id") != "" ? new(user.Text("id"), user.Text("email"), user.Text("name")) : null;
    /// <summary>A linha do próprio Alvis nesta conta, que não precisa aparecer no painel.</summary>
    public string AlvisDevice => Session.Text("device");

    async Task<JsonNode?> Call(string path, JsonNode? body, string access = "", string method = "", string prefer = "", CancellationToken stop = default)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method != "" ? method : body is null ? "GET" : "POST"), service.Url + path);
        request.Headers.Add("apikey", service.Key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (access != "") request.Headers.Authorization = new("Bearer", access);
        if (prefer != "") request.Headers.Add("Prefer", prefer);
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpStatusCode status; JsonNode? found = null; bool clear = true;
        try
        {
            using var answer = await http.SendAsync(request, stop);
            status = answer.StatusCode;
            var text = await answer.Content.ReadAsStringAsync(stop);
            try { found = text == "" ? null : JsonNode.Parse(text); } catch (JsonException) { clear = false; }
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is TaskCanceledException && !stop.IsCancellationRequested)
        { throw new ServiceError("Sem conexão com o serviço de contas. Confira a internet.", "offline"); }
        if ((int)status is >= 200 and < 300 && clear) return found;
        var code = new[] { "error_code", "code", "error" }.Select(k => found.Text(k)).FirstOrDefault(t => t != "") ?? "";
        var known = words.GetValueOrDefault(code);
        if (status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new Refused(known ?? "O serviço de contas não aceitou o pedido.", code);
        throw new ServiceError(known ?? (status == HttpStatusCode.TooManyRequests ? words["over_request_rate_limit"] : "O serviço de contas não respondeu como esperado. Tente de novo."), code);
    }

    JsonObject Keep(JsonNode? reply, JsonObject? before = null)
    {
        var user = reply?["user"];
        if (user.Text("id") == "" || reply.Text("access_token", 8000) == "" || reply.Text("refresh_token", 4000) == "")
            throw new ServiceError("O serviço de contas não concluiu o login. Tente de novo.");
        var about = user!["user_metadata"];
        var name = new[] { "display_name", "name", "full_name" }.Select(k => about.Text(k, 80).Trim()).FirstOrDefault(t => t != "") ?? "";
        double lasts = reply.Number("expires_in") is > 0 and var seconds ? seconds : 3600;
        var kept = before?.DeepClone().AsObject() ?? new JsonObject
        {
            // Os campos que o Alvis espera de um login novo: ele registra a linha dele quando abrir.
            ["device"] = Guid.NewGuid().ToString(), ["pendingRegistration"] = true, ["project"] = service.Url,
            ["entered"] = DateTimeOffset.UtcNow.ToString("O"),
        };
        kept["access"] = reply.Text("access_token", 8000);
        kept["refresh"] = reply.Text("refresh_token", 4000);
        kept["until"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d + lasts;
        kept["user"] = new JsonObject { ["id"] = user.Text("id", 64), ["email"] = user.Text("email", 320), ["name"] = name, ["since"] = user.Text("created_at", 64) };
        keys.Save(File, kept);
        return kept;
    }

    /// <summary>Uma sessão que vale agora. Só um processo renova por vez.</summary>
    internal async Task<JsonObject> Current(string stale = "", CancellationToken stop = default)
    {
        bool Good(JsonObject? kept) => kept is not null && kept.Text("access", 8000) != stale && kept.Number("until") > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60;
        var kept = Session;
        if (Good(kept)) return kept!;
        using var turn = await Task.Run(keys.Take, stop);
        kept = Session;
        if (Good(kept)) return kept!;
        if (kept is null) throw new Refused("Entre na sua conta do Alvis.", "signed_out");
        try
        {
            // Sem cancelamento: parar no meio perderia o token novo e encerraria a conta também no Alvis.
            return Keep(await Call("/auth/v1/token?grant_type=refresh_token", new JsonObject { ["refresh_token"] = kept.Text("refresh", 4000) }), kept);
        }
        catch (Refused e) when (over.Contains(e.Code))
        {
            keys.Save(File, new JsonObject { ["ended"] = true, ["email"] = kept["user"].Text("email") });
            throw new Refused("A sessão deste aparelho foi encerrada. Entre de novo.", "signed_out");
        }
    }

    /// <summary>Um pedido em nome da pessoa.</summary>
    internal async Task<JsonNode?> Mine(string path, JsonNode? body = null, string method = "", string prefer = "", CancellationToken stop = default)
    {
        var access = (await Current(stop: stop)).Text("access", 8000);
        try { return await Call(path, body, access, method, prefer, stop); }
        catch (Refused e) when (e.Code is not ("42501" or "validation_failed"))
        { return await Call(path, body, (await Current(access, stop)).Text("access", 8000), method, prefer, stop); }
    }

    // ---- Entrar e sair ------------------------------------------------------------------------------

    public async Task<string[]> Offers()
    {
        var outside = (await Call("/auth/v1/settings", null))?["external"];
        return [.. Outside.Select(o => o.Kind).Append("email").Where(k => outside.Flag(k))];
    }

    /// <summary>Uma tentativa de login. O navegador volta para este PC com um código que só ela sabe usar.</summary>
    public sealed class Entry : IDisposable
    {
        internal readonly string Verifier = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(48));
        internal readonly string Path = "/conta/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        internal readonly TcpListener Door = new(IPAddress.Loopback, 0);
        internal readonly CancellationTokenSource Ended = new();
        internal string Challenge => Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        internal string Back => $"http://127.0.0.1:{((IPEndPoint)Door.LocalEndpoint).Port}{Path}";
        public string Email { get; internal init; } = "";
        /// <summary>A página de login a abrir no navegador, quando não é por e-mail.</summary>
        public string Page { get; internal set; } = "";
        /// <summary>Termina quando a pessoa entra. Falha com o motivo em palavras.</summary>
        public Task Done { get; internal set; } = Task.CompletedTask;
        public void Dispose() { Ended.Cancel(); Door.Stop(); }
    }

    public async Task<Entry> Begin(string kind, string email = "")
    {
        if (Session is not null) throw new ServiceError("Você já entrou. Saia da conta para usar outra.");
        var entry = new Entry { Email = email.Trim() };
        entry.Door.Start();
        try
        {
            if (kind == "email")
                await Call("/auth/v1/otp?redirect_to=" + Uri.EscapeDataString(entry.Back), new JsonObject
                {
                    ["email"] = entry.Email, ["create_user"] = true, ["data"] = new JsonObject(),
                    ["code_challenge"] = entry.Challenge, ["code_challenge_method"] = "s256",
                });
            else
                entry.Page = $"{service.Url}/auth/v1/authorize?provider={Uri.EscapeDataString(kind)}&redirect_to={Uri.EscapeDataString(entry.Back)}"
                    + $"&code_challenge={entry.Challenge}&code_challenge_method=s256" + kind switch { "google" => "&prompt=select_account", "azure" => "&scopes=email", _ => "" };
        }
        catch { entry.Dispose(); throw; }
        entry.Done = Follow(entry, kind == "email" ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(10));
        return entry;
    }

    async Task Follow(Entry entry, TimeSpan limit)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(entry.Ended.Token);
        stop.CancelAfter(limit);
        Dictionary<string, string> answer;
        try { answer = await Answer(entry, stop.Token); }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException or IOException)
        {
            if (entry.Ended.IsCancellationRequested) throw new OperationCanceledException();
            throw new ServiceError("O login não foi concluído a tempo. Tente de novo.");
        }
        finally { entry.Door.Stop(); }
        if (!answer.TryGetValue("code", out var code) || code == "")
            throw new ServiceError(words.GetValueOrDefault(answer.GetValueOrDefault("error_code", "")) ??
                (answer.GetValueOrDefault("error") == "access_denied" ? "O login foi cancelado." : "O serviço não concluiu o login. Tente de novo."));
        Keep(await Call("/auth/v1/token?grant_type=pkce", new JsonObject { ["auth_code"] = code, ["code_verifier"] = entry.Verifier }));
    }

    static async Task<Dictionary<string, string>> Answer(Entry entry, CancellationToken stop)
    {
        while (true)
        {
            using var client = await entry.Door.AcceptTcpClientAsync(stop);
            using var each = CancellationTokenSource.CreateLinkedTokenSource(stop);
            each.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[8192]; int size = 0;
                while (size < buffer.Length && !buffer.AsSpan(0, size).EndsWith("\r\n\r\n"u8))
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(size), each.Token);
                    if (read == 0) break;
                    size += read;
                }
                var line = Encoding.ASCII.GetString(buffer, 0, size).Split("\r\n")[0].Split(' ');
                var parts = line.Length > 1 && line[0] == "GET" ? line[1].Split('?', 2) : [""];
                bool mine = CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[0]), Encoding.ASCII.GetBytes(entry.Path));
                var fields = new Dictionary<string, string>();
                if (mine && parts.Length > 1)
                    foreach (var pair in parts[1].Split('&'))
                        if (pair.Split('=', 2) is [var key, var value]) fields.TryAdd(key, Uri.UnescapeDataString(value.Replace('+', ' ')));
                bool good = fields.GetValueOrDefault("code", "") != "", over = good || fields.ContainsKey("error") || fields.ContainsKey("error_code");
                var (title, text) = good ? ("Login concluído", "Volte ao Alvis Home. Você já pode fechar esta aba.") : ("O login não foi feito", "Volte ao Alvis Home para tentar de novo.");
                var page = mine ? $"<!doctype html><html lang=pt-BR><meta charset=utf-8><title>{title}</title><body style=\"font:16px system-ui;margin:20vh auto;max-width:26em;text-align:center\"><h1 style=\"font-size:22px\">{title}</h1><p>{text}</p>" : "";
                var body = Encoding.UTF8.GetBytes(page);
                var head = $"HTTP/1.1 {(mine ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head).Concat(body).ToArray(), each.Token);
                if (over) return fields;
            }
            catch (Exception e) when (e is IOException or OperationCanceledException && !stop.IsCancellationRequested) { }
        }
    }

    [GeneratedRegex(@"^\d{6,10}$")]
    private static partial Regex Digits();

    public async Task Code(Entry entry, string value)
    {
        value = new string([.. value.Where(c => !char.IsWhiteSpace(c))]);
        if (!Digits().IsMatch(value)) throw new ServiceError("Digite o código que está no e-mail, só com números.");
        try { Keep(await Call("/auth/v1/verify", new JsonObject { ["type"] = "email", ["email"] = entry.Email, ["token"] = value })); }
        catch (Refused) { throw new ServiceError("O serviço não aceitou este código. Confira ou peça outro e-mail."); }
        entry.Dispose();
    }

    /// <summary>Sai da conta neste PC, também no Alvis. A linha do Home é apagada por quem chama.</summary>
    public async Task Leave()
    {
        var kept = Session;
        if (kept is null) return;
        try
        {
            var access = (await Current()).Text("access", 8000);
            try { await Call("/rest/v1/devices?id=eq." + Uri.EscapeDataString(kept.Text("device")), null, access, "DELETE"); } catch (ServiceError) { }
            await Call("/auth/v1/logout?scope=local", new JsonObject(), access);
        }
        catch (ServiceError) { }
        finally { keys.Remove(File); }
    }
}
