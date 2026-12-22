using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>Uma conexão com o Supabase Realtime, dividida por todos os canais do Home. Volta sozinha quando cai.</summary>
public sealed class Realtime(Service service) : IAsyncDisposable
{
    sealed class Channel(Action<string, JsonNode> heard)
    {
        internal readonly Action<string, JsonNode> Heard = heard;
        internal TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string Ref = "";
    }

    readonly ConcurrentDictionary<string, Channel> channels = new();
    readonly SemaphoreSlim turn = new(1);
    readonly CancellationTokenSource stop = new();
    ClientWebSocket? socket;
    Task? running;
    int counter;

    public bool Connected { get; private set; }
    public event Action? Changed;

    public void Start() => running ??= Task.Run(Run);

    /// <summary>Escuta um canal. A tarefa termina quando o serviço confirma.</summary>
    public Task Join(string topic, Action<string, JsonNode> heard)
    {
        var channel = channels[topic] = new(heard);
        if (Connected) _ = Ask(topic, channel);
        return channel.Ready.Task;
    }

    /// <summary>Entra em um canal só para falar nele: o serviço recusa mensagem de quem não entrou.</summary>
    public Task Reach(string topic) => channels.TryGetValue(topic, out var known) ? known.Ready.Task : Join(topic, (_, _) => { });

    public void Leave(string topic)
    {
        if (channels.TryRemove(topic, out _) && Connected) _ = Quiet(Emit(topic, "phx_leave", new JsonObject()));
    }

    public Task Send(string topic, string name, JsonNode payload, CancellationToken stop = default) =>
        Emit(topic, "broadcast", new JsonObject { ["type"] = "broadcast", ["event"] = name, ["payload"] = payload }, stop: stop);

    static async Task Quiet(Task task) { try { await task; } catch (Exception e) when (e is IOException or WebSocketException or OperationCanceledException or ObjectDisposedException) { } }

    Task Ask(string topic, Channel channel)
    {
        channel.Ref = Interlocked.Increment(ref counter).ToString();
        return Quiet(Emit(topic, "phx_join", new JsonObject
        {
            ["config"] = new JsonObject { ["private"] = false, ["broadcast"] = new JsonObject { ["self"] = false, ["ack"] = false } },
        }, channel.Ref));
    }

    async Task Emit(string topic, string name, JsonNode payload, string? reference = null, CancellationToken stop = default)
    {
        var data = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["topic"] = topic, ["event"] = name, ["payload"] = payload, ["ref"] = reference ?? Interlocked.Increment(ref counter).ToString(),
        }.ToJsonString());
        await turn.WaitAsync(stop);
        try
        {
            if (socket is not { State: WebSocketState.Open } open) throw new IOException("Sem conexão com a internet.");
            // Cancelar um envio no meio derruba o WebSocket inteiro, então ele sempre termina.
            await open.SendAsync(data, WebSocketMessageType.Text, true, this.stop.Token);
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException) { throw new IOException("Sem conexão com a internet.", e); }
        finally { turn.Release(); }
    }

    async Task Run()
    {
        var pause = TimeSpan.FromSeconds(1);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var fresh = new ClientWebSocket();
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(10));
                    await fresh.ConnectAsync(new Uri(service.Socket), limit.Token);
                }
                socket = fresh;
                Set(true);
                pause = TimeSpan.FromSeconds(1);
                foreach (var (topic, channel) in channels) _ = Ask(topic, channel);
                using var beating = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                var beats = Beat(beating.Token);
                try { await Listen(fresh); } finally { beating.Cancel(); await Quiet(beats); }
            }
            catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or JsonException or HttpRequestException or InvalidOperationException) { }
            finally { socket = null; Set(false); }
            try { await Task.Delay(pause, stop.Token); } catch (OperationCanceledException) { break; }
            pause = TimeSpan.FromSeconds(Math.Min(30, pause.TotalSeconds * 2));
        }
    }

    void Set(bool now)
    {
        if (Connected == now) return;
        Connected = now;
        if (!now) foreach (var channel in channels.Values) if (channel.Ready.Task.IsCompleted) channel.Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Changed?.Invoke();
    }

    async Task Beat(CancellationToken ended)
    {
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(25), ended);
            await Emit("phoenix", "heartbeat", new JsonObject(), stop: ended);
        }
    }

    async Task Listen(ClientWebSocket open)
    {
        var buffer = new byte[65536];
        using var whole = new MemoryStream();
        while (true)
        {
            whole.SetLength(0);
            ValueWebSocketReceiveResult part;
            do
            {
                // O serviço responde ao sinal de vida. Silêncio longo quer dizer que a rede caiu sem avisar.
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(60));
                part = await open.ReceiveAsync(buffer.AsMemory(), limit.Token);
                if (part.MessageType == WebSocketMessageType.Close) return;
                whole.Write(buffer, 0, part.Count);
                if (whole.Length > 1 << 20) return;
            } while (!part.EndOfMessage);
            JsonNode? message;
            try { message = JsonNode.Parse(whole.GetBuffer().AsSpan(0, (int)whole.Length)); } catch (JsonException) { continue; }
            var topic = message.Text("topic");
            if (!channels.TryGetValue(topic, out var channel)) continue;
            switch (message.Text("event"))
            {
                case "phx_reply" when message.Text("ref") == channel.Ref:
                    if (message!["payload"].Text("status") == "ok") channel.Ready.TrySetResult();
                    else _ = Again(topic, channel);
                    break;
                case "phx_error" or "phx_close":
                    _ = Again(topic, channel);
                    break;
                case "broadcast" when message!["payload"] is { } payload && payload["payload"] is { } body:
                    try { channel.Heard(payload.Text("event"), body); }
                    catch (Exception e) when (e is FormatException or InvalidOperationException or System.Security.Cryptography.CryptographicException or JsonException) { }
                    break;
            }
        }
    }

    async Task Again(string topic, Channel channel)
    {
        await Quiet(Task.Delay(TimeSpan.FromSeconds(3), stop.Token));
        if (Connected && channels.TryGetValue(topic, out var now) && now == channel) await Ask(topic, channel);
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        socket?.Abort();
        if (running is not null) await running;
    }
}
