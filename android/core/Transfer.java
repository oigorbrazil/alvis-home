package app.alvis.home;

import java.io.*;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.util.*;
import org.json.JSONArray;

/** Um envio de arquivos deste celular para um PC. */
final class Transfer {
    interface Item {
        String name();
        long size();
        /** Milissegundos desde 1970, ou zero. */
        long written();
        InputStream open() throws IOException;
    }
    enum State { CONNECTING, RUNNING, DONE, FAILED, STOPPED }

    final Device device; final String title; final boolean many; final int count; final long total;
    volatile long moved; volatile State state = State.CONNECTING; volatile String step = "Preparando…", error = "";
    final Stop stop = new Stop();
    private final List<Item> items; private final Runnable changed;
    private long told, since;

    Transfer(Device device, List<Item> items, Runnable changed) {
        this.device = device; this.items = items; this.changed = changed;
        many = items.size() > 1; count = items.size(); title = many ? count + " arquivos" : items.get(0).name();
        long all = 0; for (Item item : items) all += item.size(); total = all;
    }

    boolean active() { return state == State.CONNECTING || state == State.RUNNING; }
    String did(String one, String several) { return title + " " + (many ? several : one); }
    double speed() { double took = (System.nanoTime() - since) / 1e9; return state == State.RUNNING && took > .5 ? moved / took : 0; }
    void say(String step) { this.step = step; changed.run(); }
    void end(State state, String error) { if (!active()) return; this.state = state; this.error = error; step = ""; changed.run(); }

    private void move(long bytes) {
        moved += bytes;
        // A tela não precisa de mais de dez avisos por segundo.
        if (System.nanoTime() - told < 100_000_000L) return;
        told = System.nanoTime(); changed.run();
    }

    /** Nomes que o Windows aceita, sem repetir. O PC recusa a lista inteira quando um deles não serve. */
    static List<String> names(List<Item> items) {
        List<String> all = new ArrayList<>(); Set<String> used = new HashSet<>();
        for (Item item : items) {
            String name = item.name().replaceAll("[\\x00-\\x1f<>:\"/\\\\|?*]", "_").replaceAll("^[\\s]+|[.\\s]+$", "");
            if (name.isEmpty()) name = "arquivo";
            int dot = name.lastIndexOf('.');
            String bare = dot > 0 ? name.substring(0, dot) : name, tail = dot > 0 && name.length() - dot <= 20 ? name.substring(dot) : "";
            if (tail.isEmpty()) bare = name;
            if (bare.length() > 180) bare = bare.substring(0, 180);
            if (bare.split("\\.")[0].trim().matches("(?i)con|prn|aux|nul|conin\\$|conout\\$|(com|lpt)[1-9¹²³]") || bare.toLowerCase(Locale.ROOT).startsWith(".alvis-part-")) bare = "_" + bare;
            name = bare + tail;
            for (int n = 2; !used.add(name.toLowerCase(Locale.ROOT)); n++) name = bare + " (" + n + ")" + tail;
            all.add(name);
        }
        return all;
    }

    // ---- O envio, igual a FileSender em core/Files.cs ----

    private final Object pulse = new Object();
    private boolean ready, saved; private long sent, acked; private IOException broken;

    private void listen(Link link) {
        try {
            while (true) {
                Link.Record found = link.receive(0);
                synchronized (pulse) {
                    if (found.kind == Link.READY) ready = true;
                    else if (found.kind == Link.SAVED) { saved = true; pulse.notifyAll(); return; }
                    else if (found.kind == Link.END) throw new IOException(found.reason("O outro PC parou o envio."));
                    else if (found.kind == Link.ACK && found.body.length == 8) {
                        long now = ByteBuffer.wrap(found.body).order(ByteOrder.LITTLE_ENDIAN).getLong();
                        if (now > sent || now < acked) throw Crypto.broken(null);
                        move(now - acked);
                        acked = now;
                    }
                    pulse.notifyAll();
                }
            }
        } catch (IOException e) { synchronized (pulse) { if (broken == null) broken = e; pulse.notifyAll(); } }
    }

    private interface Until { boolean met(); }
    private void await(Until until, int seconds) throws IOException {
        long limit = System.nanoTime() + seconds * 1_000_000_000L;
        synchronized (pulse) {
            while (!until.met()) {
                stop.check();
                if (broken != null) throw broken;
                long left = (limit - System.nanoTime()) / 1_000_000;
                if (left <= 0) throw new Link.Late();
                try { pulse.wait(Math.max(1, left)); } catch (InterruptedException e) { throw new Stop.Stopped(); }
            }
        }
    }

    void carry(Link link) throws IOException {
        List<String> names = names(items);
        JSONArray files = new JSONArray();
        for (int i = 0; i < items.size(); i++) files.put(Json.of("p", names.get(i), "s", items.get(i).size(), "t", items.get(i).written()));
        Thread listening = new Thread(() -> listen(link), "alvis-envio");
        Runnable undo = stop.then(() -> { synchronized (pulse) { pulse.notifyAll(); } });
        listening.start();
        try {
            link.send(Link.BEGIN, Json.of("files", files, "folders", new JSONArray()));
            await(() -> ready, 60);
            state = State.RUNNING; step = ""; since = System.nanoTime(); changed.run();
            byte[] block = new byte[link.direct() ? 256 << 10 : Link.Relay.PART - 64];
            long window = link.direct() ? 8 << 20 : 1_300_000;
            for (int i = 0; i < items.size(); i++) {
                Item item = items.get(i);
                link.send(Link.FILE, ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN).putInt(i).array());
                MessageDigest sum = MessageDigest.getInstance("SHA-256");
                try (InputStream in = item.open()) {
                    for (long left = item.size(); left > 0; ) {
                        int read = in.read(block, 0, (int) Math.min(left, block.length));
                        if (read <= 0) throw new IOException("“" + item.name() + "” mudou durante o envio.");
                        await(() -> sent - acked <= window, 40);
                        stop.check();
                        sum.update(block, 0, read);
                        synchronized (pulse) { sent += read; }
                        link.send(Link.DATA, block, read);
                        left -= read;
                    }
                }
                link.send(Link.CLOSE, sum.digest());
            }
            await(() -> saved, 120);
        } catch (Stop.Stopped e) { link.bye("O envio foi cancelado."); throw e; }
        catch (IOException e) {
            // O motivo que o outro PC mandou explica melhor do que a queda que veio depois.
            try { listening.join(400); } catch (InterruptedException ignored) { }
            synchronized (pulse) { if (broken != null) e = broken; }
            link.bye(e.getMessage());
            throw e;
        } catch (GeneralSecurityException e) { throw new IOException(e); }
        finally { undo.run(); link.close(); }
    }
}
