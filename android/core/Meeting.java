package app.alvis.home;

import java.io.*;
import java.net.*;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicReference;

/** O lado de quem pede, em uma tentativa de conexão. As portas e a chave temporária só existem enquanto ela dura. */
final class Meeting implements Closeable {
    private static final Object DONE = new Object();
    private final String session, peer; private final boolean loopback;
    private final Crypto.Identity me, brief; private final ServerSocket door;
    private byte[] secret;

    Meeting(String session, Crypto.Identity me, String peer, boolean loopback) throws IOException {
        this.session = session; this.me = me; this.peer = peer; this.loopback = loopback;
        try { brief = new Crypto.Identity(); } catch (GeneralSecurityException e) { throw new IOException(e); }
        door = loopback ? new ServerSocket(0, 8, InetAddress.getByName("127.0.0.1")) : new ServerSocket(0, 8);
    }

    String open() { return brief.open(); }

    /** Onde este celular escuta, para o PC também tentar. */
    List<String> addresses() {
        List<String> all = new ArrayList<>();
        if (loopback) { all.add("127.0.0.1:" + door.getLocalPort()); return all; }
        try {
            for (NetworkInterface one : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!one.isUp() || one.isLoopback()) continue;
                for (InetAddress address : Collections.list(one.getInetAddresses()))
                    if (local(address, false) && all.size() < 12) {
                        String text = address.getHostAddress().split("%")[0];
                        // Os IPv4 primeiro: quase sempre é por eles que a rede da casa funciona.
                        if (address instanceof Inet4Address) all.add(0, text + ":" + door.getLocalPort()); else all.add("[" + text + "]:" + door.getLocalPort());
                    }
            }
        } catch (SocketException | NullPointerException ignored) { }
        return all;
    }

    /** Endereços da rede local e de VPN. Só eles valem como caminho direto. */
    static boolean local(InetAddress address, boolean loopback) {
        if (address.isLoopbackAddress()) return loopback;
        byte[] b = address.getAddress(); int first = b[0] & 255, second = b[1] & 255;
        if (b.length == 16) return (first & 0xFE) == 0xFC || (first & 0xE0) == 0x20;
        return first == 10 || first == 172 && second >= 16 && second <= 31 || first == 192 && second == 168 || first == 169 && second == 254 || first == 100 && second >= 64 && second <= 127;
    }

    /** Lê "1.2.3.4:5" ou "[::1]:5". Só números: um nome faria o celular consultar a internet. */
    static InetSocketAddress parse(String text) {
        int cut = text.lastIndexOf(':');
        if (cut < 1) return null;
        String host = text.substring(0, cut);
        boolean six = host.matches("\\[[0-9a-fA-F:.]+\\]") && host.contains(":");
        if (!six && !host.matches("\\d{1,3}(\\.\\d{1,3}){3}")) return null;
        try {
            int port = Integer.parseInt(text.substring(cut + 1));
            return port < 1 || port > 65535 ? null : new InetSocketAddress(InetAddress.getByName(six ? host.substring(1, host.length() - 1) : host), port);
        } catch (NumberFormatException | UnknownHostException e) { return null; }
    }

    /** A chave junta o segredo temporário, que some no fim, e o fixo, que prova quem é o outro aparelho. */
    void know(String theirs) throws IOException {
        try { secret = Crypto.join(brief.secret(theirs), me.secret(peer)); } catch (GeneralSecurityException e) { throw new IOException("A resposta do outro PC não é válida.", e); }
    }

    private byte[] key(String label) throws IOException {
        try { return Crypto.derive(secret, "alvis-home-v1|" + session, label); } catch (GeneralSecurityException e) { throw new IOException(e); }
    }

    /** Escuta e disca ao mesmo tempo. Nulo quando nenhum caminho direto abriu no prazo. */
    Link direct(List<String> at, int limit, Stop stop) throws IOException {
        if (limit <= 0) return null;
        byte[] mine = key("proof|viewer"), other = key("proof|host");
        AtomicReference<Object> winner = new AtomicReference<>();
        CountDownLatch over = new CountDownLatch(1);
        Set<Socket> open = ConcurrentHashMap.newKeySet();
        ExecutorService pool = Executors.newCachedThreadPool();
        long until = System.currentTimeMillis() + limit;

        class Prove {
            void run(Socket socket) {
                boolean kept = false;
                try {
                    socket.setTcpNoDelay(true);
                    socket.setSoTimeout((int) Math.max(1, until - System.currentTimeMillis()));
                    socket.getOutputStream().write(mine);
                    byte[] got = new byte[32];
                    new DataInputStream(socket.getInputStream()).readFully(got);
                    if (MessageDigest.isEqual(got, other) && winner.compareAndSet(null, socket)) { kept = true; over.countDown(); }
                } catch (IOException ignored) { }
                finally { if (!kept) shut(socket); }
            }
        }
        Prove prove = new Prove();
        pool.execute(() -> {
            try { for (int i = 0; i < 64; i++) { Socket guest = door.accept(); open.add(guest); pool.execute(() -> prove.run(guest)); } }
            catch (IOException | RejectedExecutionException ignored) { }
        });
        for (String text : at) {
            InetSocketAddress address = parse(text);
            if (address == null || !local(address.getAddress(), loopback)) continue;
            Socket socket = new Socket();
            open.add(socket);
            pool.execute(() -> {
                try { socket.connect(address, limit); } catch (IOException e) { shut(socket); return; }
                prove.run(socket);
            });
        }
        Runnable undo = stop.then(over::countDown);
        try { over.await(limit, TimeUnit.MILLISECONDS); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
        undo.run();
        // Quem ficar pronto depois daqui perde a vez e se fecha sozinho.
        Object chosen = winner.getAndSet(DONE);
        shut(door);
        for (Socket one : open) if (one != chosen) shut(one);
        pool.shutdown();
        if (stop.asked()) { if (chosen != null) shut((Socket) chosen); throw new Stop.Stopped(); }
        if (chosen == null) return null;
        // O PC espera este byte: ele chega só no caminho escolhido.
        try { ((Socket) chosen).getOutputStream().write(1); return new Link.Tcp((Socket) chosen, new Crypto.Sealer(key("direct|viewer")), new Crypto.Sealer(key("direct|host"))); }
        catch (IOException e) { shut((Socket) chosen); return null; }
    }

    /** O canal pela internet. O nome dele vem da chave da sessão, então só os dois lados o conhecem. */
    Link relay(Realtime line) throws IOException {
        String topic = "realtime:alvis-home-" + Crypto.hex(key("topic"));
        Link link = new Link.Relay(line, topic, true, new Crypto.Sealer(key("relay|viewer")), new Crypto.Sealer(key("relay|host")));
        try { line.ready(topic); return link; } catch (IOException e) { link.close(); throw e; }
    }

    private static void shut(Closeable one) { try { one.close(); } catch (IOException ignored) { } }
    @Override public void close() { shut(door); }
}
