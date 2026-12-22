package app.alvis.home;

import com.neovisionaries.ws.client.*;
import java.io.IOException;
import java.net.URLEncoder;
import java.util.Map;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicLong;
import org.json.JSONObject;

/** Uma conexão com o Supabase Realtime, dividida por todos os canais. Volta sozinha quando cai. */
final class Realtime {
    interface Ear { void hear(String event, JSONObject body) throws Exception; }

    private static final class Channel {
        final Ear ear;
        volatile String ref = "";
        volatile CountDownLatch ready = new CountDownLatch(1);
        Channel(Ear ear) { this.ear = ear; }
    }

    private final String address;
    private final Map<String, Channel> channels = new ConcurrentHashMap<>();
    private final AtomicLong counter = new AtomicLong();
    private final ScheduledExecutorService clock = Executors.newSingleThreadScheduledExecutor();
    private final CountDownLatch ended = new CountDownLatch(1);
    private volatile WebSocket socket;
    private volatile long last;

    Realtime(String url, String key) throws IOException {
        address = url.replaceFirst("^http", "ws") + "/realtime/v1/websocket?vsn=1.0.0&apikey=" + URLEncoder.encode(key, "UTF-8");
    }

    boolean connected() { return socket != null; }

    void start() { new Thread(this::run, "alvis-realtime").start(); }

    /** Escuta um canal. */
    void join(String topic, Ear ear) {
        Channel channel = new Channel(ear);
        channels.put(topic, channel);
        ask(topic, channel);
    }

    /** Entra em um canal só para falar nele: o serviço recusa mensagem de quem não entrou. */
    void reach(String topic) throws IOException {
        if (!channels.containsKey(topic)) join(topic, (event, body) -> { });
        ready(topic);
    }

    /** Espera o serviço confirmar a entrada no canal. */
    void ready(String topic) throws IOException {
        Channel channel = channels.get(topic);
        try { if (channel != null && channel.ready.await(8, TimeUnit.SECONDS)) return; }
        catch (InterruptedException e) { Thread.currentThread().interrupt(); }
        throw new IOException("Sem conexão com a internet.");
    }

    void leave(String topic) { if (channels.remove(topic) != null) quiet(topic, "phx_leave", new JSONObject(), null); }

    void send(String topic, String event, JSONObject body) throws IOException {
        emit(topic, "broadcast", Json.of("type", "broadcast", "event", event, "payload", body), null);
    }

    private void ask(String topic, Channel channel) {
        channel.ref = String.valueOf(counter.incrementAndGet());
        quiet(topic, "phx_join", Json.of("config", Json.of("private", false, "broadcast", Json.of("self", false, "ack", false))), channel.ref);
    }

    private void quiet(String topic, String event, JSONObject body, String ref) { try { emit(topic, event, body, ref); } catch (IOException ignored) { } }

    private void emit(String topic, String event, JSONObject body, String ref) throws IOException {
        WebSocket open = socket;
        if (open == null || !open.isOpen()) throw new IOException("Sem conexão com a internet.");
        open.sendText(Json.of("topic", topic, "event", event, "payload", body, "ref", ref != null ? ref : String.valueOf(counter.incrementAndGet())).toString());
    }

    private void run() {
        long pause = 1;
        while (ended.getCount() > 0) {
            CountDownLatch fell = new CountDownLatch(1);
            WebSocket fresh = null;
            try {
                fresh = new WebSocketFactory().createSocket(address, 10_000);
                fresh.setFrameQueueSize(64);
                fresh.addListener(new WebSocketAdapter() {
                    @Override public void onTextMessage(WebSocket from, String text) { last = System.nanoTime(); hear(text); }
                    @Override public void onDisconnected(WebSocket from, WebSocketFrame server, WebSocketFrame client, boolean byServer) { fell.countDown(); }
                });
                fresh.connect();
                last = System.nanoTime();
                socket = fresh;
                if (ended.getCount() == 0) break;
                pause = 1;
                for (Map.Entry<String, Channel> one : channels.entrySet()) ask(one.getKey(), one.getValue());
                // O serviço responde ao sinal de vida. Silêncio longo quer dizer que a rede caiu sem avisar.
                while (!fell.await(25, TimeUnit.SECONDS) && System.nanoTime() - last < TimeUnit.SECONDS.toNanos(60)) emit("phoenix", "heartbeat", new JSONObject(), null);
            } catch (WebSocketException | IOException | InterruptedException ignored) { }
            finally {
                socket = null;
                if (fresh != null) fresh.disconnect();
                for (Channel channel : channels.values()) if (channel.ready.getCount() == 0) channel.ready = new CountDownLatch(1);
            }
            try { if (ended.await(pause, TimeUnit.SECONDS)) break; } catch (InterruptedException e) { break; }
            pause = Math.min(30, pause * 2);
        }
        clock.shutdownNow();
    }

    private void hear(String text) {
        JSONObject message = text.length() > 1 << 20 ? null : Json.parse(text);
        String topic = Json.text(message, "topic"), event = Json.text(message, "event");
        Channel channel = channels.get(topic);
        if (channel == null) return;
        JSONObject payload = message.optJSONObject("payload");
        switch (event) {
            case "phx_reply":
                if (!Json.text(message, "ref").equals(channel.ref)) break;
                if (Json.text(payload, "status").equals("ok")) channel.ready.countDown(); else again(topic, channel);
                break;
            case "phx_error": case "phx_close": again(topic, channel); break;
            case "broadcast":
                JSONObject body = payload == null ? null : payload.optJSONObject("payload");
                // O que outro aparelho mandou errado não pode derrubar os demais canais.
                if (body != null) try { channel.ear.hear(Json.text(payload, "event"), body); } catch (Exception ignored) { }
                break;
            default:
        }
    }

    private void again(String topic, Channel channel) {
        try { clock.schedule(() -> { if (channels.get(topic) == channel) ask(topic, channel); }, 3, TimeUnit.SECONDS); } catch (RejectedExecutionException ignored) { }
    }

    void stop() {
        ended.countDown();
        WebSocket open = socket;
        // Um segundo para o último aviso sair.
        if (open != null) open.disconnect(WebSocketCloseCode.NORMAL, null, 1000);
    }
}
