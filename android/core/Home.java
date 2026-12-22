package app.alvis.home;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.util.*;
import java.util.concurrent.*;
import org.json.*;

/** Este celular dentro da casa: conta, aparelhos e o que está aberto agora. Segue core/HomeNode.cs, só no papel de quem pede. */
final class Home {
    enum State { OUT, CONNECTING, ONLINE, OFFLINE, REMOVED }

    /** A chave do outro PC não é a que este celular conhecia. */
    static final class KeyChanged extends IOException {
        final Device device;
        KeyChanged(Device device) {
            super("A chave de " + device.name + " mudou desde a última vez. Isso acontece quando o Alvis Home é reinstalado, ou quando outra pessoa entra no lugar dele.");
            this.device = device;
        }
    }

    private static final String KEY = "aparelho", SETTINGS = "ajustes", HISTORY = "historico";
    private static final int ROUND = 30_000, WINDOW = 120;

    final Account account;
    private final Store store; private final String model; private final boolean loopback;
    private final ExecutorService pool = Executors.newCachedThreadPool();
    private final Map<String, Long> heard = new ConcurrentHashMap<>(), left = new ConcurrentHashMap<>(), seen = new ConcurrentHashMap<>();
    private final Map<String, BlockingQueue<JSONObject>> calls = new ConcurrentHashMap<>();
    private final List<Transfer> transfers = new CopyOnWriteArrayList<>();
    private final Object turn = new Object(), bell = new Object();
    private final JSONObject settings;
    private volatile List<Device> rows = Collections.emptyList();
    private volatile Running now;
    private volatile Thread round;
    private volatile State state = State.CONNECTING;
    private volatile String problem = "";
    private long met;
    /** Quanto esperar por um caminho direto antes de usar a internet. Zero vai logo pela internet. */
    volatile int patience = 2500;
    /** Chamado de qualquer linha quando algo muda. */
    volatile Runnable changed = () -> { };

    private static final class Running {
        final String owner, id, inbox; final Crypto.Identity me; final Realtime line;
        Running(String owner, String id, Crypto.Identity me, Realtime line) throws IOException { this.owner = owner; this.id = id; this.me = me; this.line = line; inbox = topic(owner, id); }
    }

    Home(Account account, Store store, String model, boolean loopback) {
        this.account = account; this.store = store; this.model = model.trim().isEmpty() ? "Android" : model.trim(); this.loopback = loopback;
        JSONObject kept = Json.parse(store.read(SETTINGS));
        settings = kept == null ? new JSONObject() : kept;
        if (account.session() == null) state = State.OUT;
    }

    State state() { return state; }
    String problem() { return problem; }
    List<Transfer> transfers() { return transfers; }

    // ---- Preferências ----

    String setting(String key, String other) { synchronized (settings) { String found = Json.text(settings, key); return found.isEmpty() ? other : found; } }
    void set(String key, Object value) {
        synchronized (settings) {
            try { settings.put(key, value); store.save(SETTINGS, settings.toString()); } catch (JSONException | IOException ignored) { }
        }
        changed.run();
    }
    private JSONObject group(String key) { JSONObject found = settings.optJSONObject(key); return found == null ? new JSONObject() : found; }
    private void put(String group, String key, Object value) {
        synchronized (settings) { JSONObject all = group(group); try { if (value == null) all.remove(key); else all.put(key, value); } catch (JSONException ignored) { } set(group, all); }
    }

    String name() { return setting("name", model); }
    void rename(String name) { String clean = name.replaceAll("\\p{Cntrl}", "").trim(); set("name", clean.length() > 60 ? clean.substring(0, 60).trim() : clean); ring(); }
    boolean starred(Device device) { synchronized (settings) { return Json.flag(group("stars"), device.id); } }
    void star(Device device, boolean on) { put("stars", device.id, on ? true : null); }
    /** Quando este aparelho foi usado pela última vez, ou zero. */
    long used(Device device) { synchronized (settings) { return (long) Json.number(group("used"), device.id); } }
    boolean trusts(Device device) { synchronized (settings) { String key = Json.text(group("known"), device.id); return key.isEmpty() || key.equals(device.key); } }
    void trust(Device device) { put("known", device.id, device.key); }

    /** Os envios já terminados, do mais novo para o mais antigo. */
    List<JSONObject> history() {
        List<JSONObject> all = new ArrayList<>();
        try { JSONArray kept = new JSONArray(String.valueOf(store.read(HISTORY))); for (int i = 0; i < kept.length(); i++) all.add(kept.getJSONObject(i)); } catch (JSONException ignored) { }
        return all;
    }
    private synchronized void remember(Transfer done) {
        List<JSONObject> all = history();
        all.add(0, Json.of("title", done.title, "device", done.device.name, "good", done.state == Transfer.State.DONE, "size", done.total,
            "text", done.state == Transfer.State.DONE ? "" : done.state == Transfer.State.STOPPED ? "Cancelado" : done.error, "at", System.currentTimeMillis()));
        try { store.save(HISTORY, Json.list(all.subList(0, Math.min(60, all.size()))).toString()); } catch (IOException ignored) { }
    }
    void forgetHistory() { store.remove(HISTORY); for (Transfer one : transfers) if (!one.active()) transfers.remove(one); changed.run(); }

    // ---- Aparelhos ----

    List<Device> devices() {
        List<Device> all = new ArrayList<>(rows);
        String me = now == null ? myId() : now.id;
        Set<String> homes = new HashSet<>(), phones = new HashSet<>();
        for (Device one : all) if (one.kind == Device.Kind.PC) homes.add(one.name.toLowerCase(Locale.ROOT)); else if (one.kind == Device.Kind.PHONE && !one.home) phones.add(one.name.toLowerCase(Locale.ROOT));
        // Cada máquina aparece uma vez, mesmo com o Alvis e o Home nela.
        all.removeIf(one -> { String name = one.name.toLowerCase(Locale.ROOT); return one.id.equals(me) || one.kind == Device.Kind.ALVIS && homes.contains(name)
            || one.kind == Device.Kind.PHONE && (one.home ? phones.contains(name) : name.equals(model.toLowerCase(Locale.ROOT))); });
        return all;
    }

    private String myId() { return Json.text(Json.parse(store.read(KEY)), "device"); }

    boolean online(Device device) {
        if (state != State.ONLINE) return false;
        Long at = heard.get(device.id), gone = left.get(device.id);
        long time = System.currentTimeMillis();
        return at != null && time - at < Device.FRESH || Math.abs(time - device.seen) < Device.FRESH && !(gone != null && device.seen <= gone);
    }

    /** Tira um aparelho antigo da conta. */
    void forget(Device device) throws IOException {
        account.mine("/rest/v1/devices?id=eq." + device.id, null, "DELETE", "return=minimal");
        star(device, false);
        refresh();
    }

    // ---- Vida ----

    /** Entra na casa. Chamado quando o app aparece. */
    synchronized void start() {
        if (round != null) return;
        Thread made = new Thread(() -> {
            while (round == Thread.currentThread()) {
                refresh();
                synchronized (bell) { try { if (round == Thread.currentThread()) bell.wait(now == null ? 5000 : ROUND); } catch (InterruptedException e) { return; } }
            }
        }, "alvis-casa");
        round = made;
        made.start();
    }

    /** Sai de cena sem sair da conta. Chamado um pouco depois que o app some da tela. */
    synchronized void rest() {
        round = null;
        ring();
        pool.execute(() -> { synchronized (turn) { if (round == null) { quit(); if (state == State.ONLINE) set(State.CONNECTING, ""); } } });
    }

    private void ring() { synchronized (bell) { bell.notifyAll(); } }

    private void set(State state, String problem) {
        if (this.state == state && this.problem.equals(problem)) return;
        this.state = state; this.problem = problem;
        changed.run();
    }

    /** Confere a conta, avisa que este celular está aqui e atualiza a lista. */
    void refresh() {
        synchronized (turn) {
            try {
                String owner = account.owner();
                if (owner.isEmpty()) { quit(); rows = Collections.emptyList(); set(State.OUT, ""); return; }
                if (now != null && !now.owner.equals(owner)) quit();
                if (now == null) { if (state == State.OUT) set(State.CONNECTING, ""); enter(owner); }
                Running on = now;
                if (on == null) return;
                Object mine = account.mine("/rest/v1/devices?id=eq." + on.id + "&select=id", Json.of("name", name() + Device.SUFFIX, "seen_at", time()), "PATCH", "return=representation");
                if (!(mine instanceof JSONArray) || ((JSONArray) mine).length() == 0) {
                    JSONObject kept = Json.parse(store.read(KEY));
                    if (kept != null) { kept.put("removed", true); store.save(KEY, kept.toString()); }
                    quit(); rows = Collections.emptyList(); set(State.REMOVED, "");
                    return;
                }
                Object found = account.mine("/rest/v1/devices?select=id,name,system,seen_at&user_id=eq." + Account.escape(owner) + "&order=created_at", null, "", "");
                List<Device> all = new ArrayList<>();
                if (found instanceof JSONArray) for (int i = 0; i < ((JSONArray) found).length(); i++) { Device one = Device.from(((JSONArray) found).optJSONObject(i)); if (one != null) all.add(one); }
                rows = all;
                if (state == State.ONLINE) changed.run(); else set(State.ONLINE, "");
                for (Device one : all) if (one.kind == Device.Kind.PC && online(one)) pool.execute(() -> greet(one, true));
            } catch (ServiceError e) {
                if (!e.code.equals("signed_out")) { set(State.OFFLINE, e.getMessage()); return; }
                quit(); rows = Collections.emptyList(); set(State.OUT, e.getMessage());
            } catch (IOException | JSONException | GeneralSecurityException e) { set(State.OFFLINE, "Este celular não conseguiu se conectar à conta. Tente de novo."); }
        }
    }

    private static String time() { return java.time.Instant.now().toString(); }

    private void enter(String owner) throws IOException, JSONException, GeneralSecurityException {
        JSONObject kept = Json.parse(store.read(KEY));
        boolean known = Json.text(kept, "owner").equals(owner) && !Json.text(kept, "device").isEmpty();
        // Apagado em outro aparelho: só volta quando a pessoa pedir aqui.
        if (known && Json.flag(kept, "removed")) { set(State.REMOVED, ""); return; }
        Crypto.Identity me = known ? new Crypto.Identity(Json.text(kept, "key", 4000)) : new Crypto.Identity();
        if (!known) kept = Json.of("owner", owner, "device", UUID.randomUUID().toString(), "key", me.export());
        String id = Json.text(kept, "device");
        if (!Json.flag(kept, "registered")) {
            // Guardado antes: se a resposta se perder, a próxima tentativa usa a mesma linha.
            store.save(KEY, kept.toString());
            account.mine("/rest/v1/devices?on_conflict=id", Json.of("id", id, "name", name() + Device.SUFFIX, "system", Device.HERE + me.open(), "seen_at", time()), "POST", "resolution=merge-duplicates,return=minimal");
            kept.put("registered", true);
            store.save(KEY, kept.toString());
        }
        Running on = new Running(owner, id, me, new Realtime(account.url, account.key));
        on.line.join(on.inbox, (event, body) -> hear(on, event, body));
        now = on;
        on.line.start();
    }

    private void quit() {
        Running on = now;
        if (on == null) return;
        for (Transfer one : transfers) one.stop.ask();
        List<Future<?>> last = new ArrayList<>();
        for (Device one : rows) if (one.kind == Device.Kind.PC && online(one)) last.add(pool.submit(() -> tell(one, Json.of("type", "off"))));
        for (Future<?> one : last) try { one.get(1500, TimeUnit.MILLISECONDS); } catch (Exception ignored) { }
        now = null;
        heard.clear(); left.clear();
        on.line.stop();
    }

    /** Volta para a conta depois de ter sido removido em outro aparelho, com identidade nova. */
    void rejoin() { store.remove(KEY); set(State.CONNECTING, ""); refresh(); }

    /** Sai da conta neste celular. */
    void leave() {
        synchronized (turn) {
            Running on = now;
            quit();
            if (on != null) try { account.mine("/rest/v1/devices?id=eq." + on.id, null, "DELETE", "return=minimal"); } catch (IOException ignored) { }
            account.leave();
            store.remove(KEY); rows = Collections.emptyList();
        }
        set(State.OUT, "");
    }

    // ---- Sinais, iguais aos de core/Signals.cs ----

    private static String topic(String owner, String device) throws IOException {
        try { return "realtime:alvis-home-" + Crypto.hex(Crypto.sha(Crypto.bytes("alvis-home-v1|" + owner + "|" + device))); } catch (GeneralSecurityException e) { throw new IOException(e); }
    }
    private static byte[] key(Running on, Device peer, String from, String to) throws GeneralSecurityException {
        return Crypto.derive(on.me.secret(peer.key), "alvis-home-v1|" + on.owner, "signal|" + from + "|" + to);
    }

    private void signal(Running on, Device peer, JSONObject data) throws IOException {
        try {
            data.put("id", Crypto.hex(Crypto.draw(16))).put("time", System.currentTimeMillis() / 1000);
            byte[] packet = Crypto.seal(key(on, peer, on.id, peer.id), Crypto.bytes(data.toString()), on.id + "|" + peer.id);
            String topic = topic(on.owner, peer.id);
            on.line.reach(topic);
            on.line.send(topic, "signal", Json.of("from", on.id, "data", Crypto.encode(packet)));
        } catch (GeneralSecurityException | JSONException e) { throw new IOException(e); }
    }
    private void tell(Device peer, JSONObject data) { Running on = now; if (on != null) try { signal(on, peer, data); } catch (IOException ignored) { } }
    private void greet(Device peer, boolean answer) { tell(peer, Json.of("type", "hi", "nets", new JSONArray(), "answer", answer)); }

    private void hear(Running on, String event, JSONObject body) throws Exception {
        if (!event.equals("signal")) return;
        String from = Json.text(body, "from");
        Device peer = null;
        for (Device one : rows) if (one.id.equals(from)) peer = one;
        if (peer == null) { meet(); return; }
        if (peer.kind != Device.Kind.PC) return;
        JSONObject data = Json.parse(new String(Crypto.open(key(on, peer, peer.id, on.id), Crypto.decode(Json.text(body, "data", 40_000)), peer.id + "|" + on.id), StandardCharsets.UTF_8));
        long time = System.currentTimeMillis();
        String number = Json.text(data, "id"), type = Json.text(data, "type"), session = Json.text(data, "session", 32);
        if (number.length() != 32 || Math.abs(time / 1000 - Json.number(data, "time")) > WINDOW) return;
        seen.values().removeIf(until -> until < time);
        if (seen.size() > 4000 || seen.putIfAbsent(peer.id + number, time + WINDOW * 2000L) != null) return;
        if (type.equals("off")) { heard.remove(peer.id); left.put(peer.id, time); changed.run(); return; }
        boolean was = online(peer);
        heard.put(peer.id, time);
        if (!was) changed.run();
        if (type.equals("hi") && Json.flag(data, "answer")) { Device to = peer; pool.execute(() -> greet(to, false)); }
        BlockingQueue<JSONObject> call = calls.get(peer.id + session);
        if (call != null && (type.equals("wait") || type.equals("deny") || type.equals("welcome"))) call.add(data);
    }

    /** Um PC novo aparece na hora, sem esperar a próxima conferência. */
    private void meet() {
        synchronized (bell) { long time = System.nanoTime(); if (met != 0 && time - met < 5_000_000_000L) return; met = time; bell.notifyAll(); }
    }

    // ---- Pedir para entrar em um PC ----

    interface Step { void say(String text); }
    private static final class Opened { final Link link; final JSONObject rights; Opened(Link link, JSONObject rights) { this.link = link; this.rights = rights; } }

    private Opened open(Device device, String want, Step step, Stop stop) throws IOException {
        Running on = now;
        String name = device.name;
        if (on == null) throw new IOException("Este celular ainda não está conectado à conta. Tente de novo em instantes.");
        if (device.kind != Device.Kind.PC) throw new IOException("Instale o Alvis Home em " + name + " para usar este PC.");
        if (!trusts(device)) throw new KeyChanged(device);
        String session = Crypto.hex(Crypto.draw(16));
        BlockingQueue<JSONObject> answers = new LinkedBlockingQueue<>();
        calls.put(device.id + session, answers);
        JSONObject free = new JSONObject();
        Runnable undo = stop.then(() -> answers.add(free));
        Link link = null; boolean done = false;
        try (Meeting meeting = new Meeting(session, on.me, device.key, loopback)) {
            step.say("Chamando " + name + "…");
            List<String> at = meeting.addresses();
            JSONObject welcome = null; boolean waiting = false;
            long limit = System.currentTimeMillis() + 14_000;
            while (welcome == null) {
                stop.check();
                // O PC responde só ao primeiro. Os outros valem quando um se perde.
                if (!waiting) signal(on, device, Json.of("type", "hello", "session", session, "key", meeting.open(), "at", Json.list(at), "want", want));
                JSONObject answer = answers.poll(waiting ? Math.max(1, limit - System.currentTimeMillis()) : 4000, TimeUnit.MILLISECONDS);
                if (answer == null) {
                    if (System.currentTimeMillis() < limit) continue;
                    throw new IOException(waiting ? "Ninguém respondeu em " + name + "." : name + " não respondeu. Veja se o Alvis Home está aberto lá e se a hora dos dois aparelhos está certa.");
                }
                switch (Json.text(answer, "type")) {
                    case "deny": String why = Json.text(answer, "reason"); throw new IOException(why.isEmpty() ? name + " não liberou o acesso." : why);
                    case "wait": waiting = true; limit = System.currentTimeMillis() + 70_000; step.say("Confirme em " + name + ". O pedido aparece na tela dele."); break;
                    case "welcome": welcome = answer; break;
                    default:
                }
            }
            step.say("Conectando…");
            meeting.know(Json.text(welcome, "key"));
            link = meeting.direct(Json.texts(welcome, "at", 12), patience, stop);
            if (link == null) {
                step.say("Conectando pela internet…");
                link = meeting.relay(on.line);
                Link relay = link;
                Runnable free2 = stop.then(relay::close);
                signal(on, device, Json.of("type", "relay", "session", session));
                try { if (link.receive(12_000).kind != Link.READY) throw Crypto.broken(null); }
                catch (Link.Late e) { throw new IOException("Não foi possível conectar a " + name + ". Tente de novo."); }
                free2.run();
            }
            stop.check();
            done = true;
            trust(device);
            put("used", device.id, System.currentTimeMillis());
            return new Opened(link, welcome.optJSONObject("rights"));
        } catch (InterruptedException e) { throw new Stop.Stopped(); }
        catch (IOException e) { if (stop.asked()) throw new Stop.Stopped(); throw e; }
        finally {
            undo.run();
            calls.remove(device.id + session);
            if (!done) { if (link != null) link.close(); pool.execute(() -> tell(device, Json.of("type", "bye", "session", session))); }
        }
    }

    /** Abre a tela de um PC. Espera a pessoa liberar lá, na primeira vez. */
    Viewing view(Device device, Step step, Stop stop, Viewing.Screen screen) throws IOException {
        Opened open = open(device, "screen", step, stop);
        Viewing viewing = new Viewing(device, open.link, open.rights, screen);
        viewing.start();
        return viewing;
    }

    /** Envia arquivos. O andamento fica na transferência devolvida. */
    Transfer send(Device device, List<Transfer.Item> items) {
        Transfer transfer = new Transfer(device, items, () -> changed.run());
        transfers.add(0, transfer);
        changed.run();
        pool.execute(() -> {
            try {
                transfer.carry(open(device, "files", transfer::say, transfer.stop).link);
                transfer.end(Transfer.State.DONE, "");
            } catch (Stop.Stopped e) { transfer.end(Transfer.State.STOPPED, ""); }
            catch (IOException e) { transfer.end(Transfer.State.FAILED, e.getMessage() == null ? "O envio parou." : e.getMessage()); }
            catch (RuntimeException e) { transfer.end(Transfer.State.FAILED, "O celular não conseguiu ler um dos arquivos."); }
            remember(transfer);
            changed.run();
        });
        return transfer;
    }
}
