package app.alvis.home;

import java.io.*;
import java.lang.reflect.Field;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import org.json.*;

/** O núcleo do app no Java do PC, comandado por tests/AndroidTests.cs: uma ordem por linha, uma resposta em JSON por linha. */
public final class Probe {
    static final PrintStream out = new PrintStream(new FileOutputStream(FileDescriptor.out), true, StandardCharsets.UTF_8);
    static synchronized void tell(Object... pairs) { out.println(Json.of(pairs)); }

    static final class Memory implements Store {
        final Map<String, String> kept = new java.util.concurrent.ConcurrentHashMap<>();
        public String read(String name) { return kept.get(name); }
        public void save(String name, String text) { kept.put(name, text); }
        public void remove(String name) { kept.remove(name); }
    }

    static final class FileItem implements Transfer.Item {
        final Path path;
        FileItem(String path) { this.path = Paths.get(path); }
        public String name() { return path.getFileName().toString().replace("_doispontos_", ":"); }
        public long size() { return path.toFile().length(); }
        public long written() { return path.toFile().lastModified(); }
        public InputStream open() throws IOException { return Files.newInputStream(path); }
    }

    /** Com o navegador na frente, o Android recusa a rede do app. */
    static volatile boolean away;

    public static void main(String[] args) throws Exception {
        Memory store = new Memory();
        // O Java do PC não conhece PATCH; o do Android conhece.
        Account account = new Account(args[0], args[1], store) {
            @Override protected HttpURLConnection dial(String path, String method) throws IOException {
                if (away) throw new UnknownHostException(path);
                HttpURLConnection line = super.dial(path, method.equals("PATCH") ? "POST" : method);
                if (method.equals("PATCH")) try { Field field = HttpURLConnection.class.getDeclaredField("method"); field.setAccessible(true); field.set(line, method); } catch (ReflectiveOperationException e) { throw new IOException(e); }
                return line;
            }
        };
        account.front = () -> { while (away) Thread.sleep(20); };
        if (!args[2].isEmpty()) store.save(Account.FILE, new String(Crypto.decode(args[2]), StandardCharsets.UTF_8));
        Home home = new Home(account, store, "Celular da Ana", true);
        Viewing[] open = new Viewing[1]; Stop[] stop = {new Stop()}; Account.Entry[] entry = new Account.Entry[1];
        home.changed = () -> { };
        BufferedReader in = new BufferedReader(new InputStreamReader(System.in, StandardCharsets.UTF_8));
        for (String line; (line = in.readLine()) != null; ) {
            String[] order = line.split("\t");
            try { switch (order[0]) {
                case "start": home.start(); break;
                case "rest": home.rest(); break;
                case "relay": home.patience = 0; break;
                case "state": tell("state", home.state().name(), "problem", home.problem()); break;
                case "devices": {
                    JSONArray all = new JSONArray();
                    for (Device one : home.devices()) all.put(Json.of("name", one.name, "kind", one.kind.name(), "online", home.online(one)));
                    tell("devices", all); break;
                }
                case "view": {
                    Device device = see(home, order[1]); Stop mine = stop[0] = new Stop();
                    new Thread(() -> {
                        try {
                            open[0] = home.view(device, step -> tell("step", step), mine, new Viewing.Screen() {
                                public void show(Viewing.Frame f) {
                                    boolean jpeg = f.data[12] == (byte) 0xFF && f.data[13] == (byte) 0xD8;
                                    tell("frame", f.whole, "jpeg", jpeg, "x", f.x, "y", f.y, "w", f.width, "h", f.height, "monitor", f.monitor, "count", f.count, "size", f.data.length);
                                }
                                int many, peak, crossings; short last;
                                public void hear(short[] s) {
                                    int before = many / 48000; for (int i = 0; i < s.length; i += 2) { peak = Math.max(peak, s[i]); if (last < 0 && s[i] >= 0) crossings++; last = s[i]; many++; }
                                    if (many / 48000 != before) { tell("sound", many, "peak", peak, "hertz", crossings * 48000L / many); }
                                }
                                public void changed() { tell("changed", true, "control", open[0] != null && open[0].control); }
                                public void ended(String reason) { tell("ended", reason); }
                            });
                            tell("open", true, "direct", open[0].direct(), "control", open[0].control);
                        } catch (Exception e) { tell("failed", String.valueOf(e.getMessage()), "type", e.getClass().getSimpleName()); }
                    }).start();
                    break;
                }
                case "stop": stop[0].ask(); break;
                case "end": open[0].end(); break;
                case "sound": open[0].sound(order[1].equals("1")); break;
                case "monitor": open[0].monitor = Integer.parseInt(order[1]); break;
                case "point": open[0].pointer(Integer.parseInt(order[1]), Double.parseDouble(order[2]), Double.parseDouble(order[3]), order.length > 4 ? Integer.parseInt(order[4]) : 0); break;
                case "type": open[0].type(order[1]); break;
                case "press": open[0].press(Integer.parseInt(order[1])); break;
                case "send": {
                    List<Transfer.Item> items = new ArrayList<>();
                    for (int i = 2; i < order.length; i++) items.add(new FileItem(order[i]));
                    Transfer made = home.send(see(home, order[1]), items);
                    new Thread(() -> {
                        while (made.active()) try { Thread.sleep(20); } catch (InterruptedException e) { return; }
                        tell("sent", made.state.name(), "error", made.error, "moved", made.moved, "total", made.total);
                    }).start();
                    break;
                }
                case "cancel": home.transfers().get(0).stop.ask(); break;
                case "history": tell("history", Json.list(home.history())); break;
                case "trust": home.trust(see(home, order[1])); break;
                case "offers": tell("offers", Json.list(account.offers())); break;
                case "email": entry[0] = account.begin("email", order[1]); tell("asked", true); break;
                case "code": entry[0].code(order[1]); home.refresh(); tell("in", account.email()); break;
                case "browser": {
                    Account.Entry mine = entry[0] = account.begin("google", "");
                    tell("page", mine.page);
                    new Thread(() -> { try { tell("back", mine.follow(), "email", account.email()); } catch (IOException e) { tell("failed", e.getMessage()); } }).start();
                    break;
                }
                case "away": away = true; tell("away", true); break;
                case "front": away = false; tell("front", true); break;
                case "rejoin": home.rejoin(); break;
                case "leave": home.leave(); tell("out", true); break;
                default: tell("failed", "ordem desconhecida");
            } } catch (Exception e) { tell("failed", String.valueOf(e.getMessage()), "type", e.getClass().getSimpleName()); }
        }
        home.rest();
        Thread.sleep(300);
        System.exit(0);
    }

    static Device see(Home home, String name) {
        for (Device one : home.devices()) if (one.name.equals(name)) return one;
        throw new IllegalStateException("não está na lista: " + name);
    }
}
