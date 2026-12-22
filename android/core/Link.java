package app.alvis.home;

import java.io.*;
import java.net.*;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.security.GeneralSecurityException;
import java.util.concurrent.*;
import org.json.JSONObject;

/** Uma conexão cifrada entre dois aparelhos, direta ou pela internet. */
abstract class Link implements Closeable {
    /** Os tipos de registro, iguais aos de core/Files.cs. */
    static final int NEXT = 1, INPUT = 2, FRAME = 3, INFO = 4, END = 5, BEGIN = 6, READY = 7, FILE = 8, DATA = 9, CLOSE = 10, ACK = 11, SAVED = 12, SOUND = 15;
    static final int LARGEST = 4 << 20;

    static final class Record {
        final int kind; final byte[] body;
        Record(byte[] plain) { kind = plain[0]; body = java.util.Arrays.copyOfRange(plain, 1, plain.length); }
        /** O motivo escrito em um END. */
        String reason(String other) { String why = Json.text(object(), "reason"); return why.isEmpty() ? other : why; }
        JSONObject object() { return Json.parse(new String(body, java.nio.charset.StandardCharsets.UTF_8)); }
    }
    static final class Late extends IOException { Late() { super("O outro PC parou de responder."); } }

    private final Crypto.Sealer sending, receiving;
    Link(Crypto.Sealer sending, Crypto.Sealer receiving) { this.sending = sending; this.receiving = receiving; }

    abstract boolean direct();
    abstract void write(byte[] record) throws IOException;
    /** Espera até <code>limit</code> milissegundos. Zero espera sem prazo. */
    abstract byte[] read(int limit) throws IOException;

    void send(int kind) throws IOException { send(kind, new byte[0], 0); }
    void send(int kind, byte[] body) throws IOException { send(kind, body, body.length); }
    void send(int kind, JSONObject body) throws IOException { send(kind, Crypto.bytes(body.toString())); }
    synchronized void send(int kind, byte[] body, int length) throws IOException {
        if (length > LARGEST) throw new IOException("Registro grande demais.");
        try { write(sending.seal(kind, body, length)); } catch (GeneralSecurityException e) { throw Crypto.broken(e); }
    }

    /** O próximo registro. Depois de um prazo vencido a conexão não serve mais. */
    Record receive(int limit) throws IOException {
        try { return new Record(receiving.open(read(limit))); } catch (GeneralSecurityException e) { throw Crypto.broken(e); }
    }

    /** Avisa o motivo sem esperar por um aparelho que já saiu. */
    void bye(String reason) {
        Thread last = new Thread(() -> { try { send(END, Json.of("reason", reason)); } catch (IOException ignored) { } });
        last.start();
        try { last.join(1000); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
    }

    @Override public abstract void close();

    static final class Tcp extends Link {
        private final Socket socket; private final DataInputStream in; private final OutputStream out;

        Tcp(Socket socket, Crypto.Sealer sending, Crypto.Sealer receiving) throws IOException {
            super(sending, receiving);
            this.socket = socket; in = new DataInputStream(new BufferedInputStream(socket.getInputStream(), 1 << 16)); out = socket.getOutputStream();
        }
        @Override boolean direct() { return true; }

        @Override void write(byte[] record) throws IOException {
            byte[] packet = ByteBuffer.allocate(4 + record.length).order(ByteOrder.LITTLE_ENDIAN).putInt(record.length).put(record).array();
            try { out.write(packet); } catch (IOException e) { throw new IOException("A conexão caiu.", e); }
        }

        @Override byte[] read(int limit) throws IOException {
            try {
                socket.setSoTimeout(limit);
                byte[] head = new byte[4];
                in.readFully(head);
                int length = ByteBuffer.wrap(head).order(ByteOrder.LITTLE_ENDIAN).getInt();
                if (length < 17 || length > LARGEST + 17) throw Crypto.broken(null);
                byte[] record = new byte[length];
                in.readFully(record);
                return record;
            }
            catch (SocketTimeoutException e) { throw new Late(); }
            catch (SocketException | EOFException e) { throw new IOException("A conexão caiu.", e); }
        }

        /** Fecha em ordem: com dados ainda na fila, o outro lado perderia o último registro, que diz por que ela acabou. */
        @Override public void close() {
            Thread last = new Thread(() -> {
                try {
                    socket.shutdownOutput();
                    socket.setSoTimeout(1000);
                    byte[] rest = new byte[1 << 16];
                    for (long limit = System.currentTimeMillis() + 5000; System.currentTimeMillis() < limit && in.read(rest) > 0; ) { }
                } catch (IOException ignored) { }
                try { socket.close(); } catch (IOException ignored) { }
            }, "alvis-fechar");
            last.start();
            try { last.join(1000); } catch (InterruptedException e) { Thread.currentThread().interrupt(); }
        }
    }

    /** Reserva pela internet. Cada registro vai em partes de até 110 KB, em ordem e com ritmo limitado. */
    static final class Relay extends Link {
        static final int PART = 110_000;
        private static final Object ENDED = new Object();
        private final Realtime line; private final String topic, side;
        private final BlockingQueue<Object> records = new LinkedBlockingQueue<>();
        private volatile boolean closed;
        private long next, expected, waiting; private byte[] building; private int filled;

        Relay(Realtime line, String topic, boolean viewer, Crypto.Sealer sending, Crypto.Sealer receiving) {
            super(sending, receiving);
            this.line = line; this.topic = topic; side = viewer ? "v" : "h";
            line.join(topic, this::hear);
        }
        @Override boolean direct() { return false; }

        private void hear(String event, JSONObject body) {
            if (!event.equals("r") || Json.text(body, "s").equals(side)) return;
            byte[] piece;
            try { piece = Crypto.decode(Json.text(body, "d", 200_000)); } catch (IllegalArgumentException e) { piece = new byte[0]; }
            long number = (long) Json.number(body, "n"); int offset = (int) Json.number(body, "o"), total = (int) Json.number(body, "t");
            synchronized (records) {
                if (piece.length == 0 || number != expected || offset != filled || total < 17 || total > LARGEST + 17 || offset + piece.length > total
                    || offset > 0 && (building == null || building.length != total) || waiting + total > 24 << 20) { records.add(ENDED); return; }
                if (building == null) building = new byte[total];
                System.arraycopy(piece, 0, building, offset, piece.length);
                filled += piece.length;
                if (filled < total) return;
                waiting += total;
                records.add(building);
                building = null; filled = 0; expected++;
            }
        }

        @Override void write(byte[] record) throws IOException {
            for (int offset = 0; offset < record.length; offset += PART) {
                if (closed) throw new IOException("A conexão caiu.");
                byte[] piece = java.util.Arrays.copyOfRange(record, offset, Math.min(record.length, offset + PART));
                line.send(topic, "r", Json.of("s", side, "n", next, "o", offset, "t", record.length, "d", Crypto.encode(piece)));
                // O plano gratuito aceita 100 mensagens por segundo, contando quem manda e quem recebe.
                if (piece.length > 8192) try { Thread.sleep(30); } catch (InterruptedException e) { throw new IOException("A conexão caiu.", e); }
            }
            next++;
        }

        @Override byte[] read(int limit) throws IOException {
            try {
                Object found = limit == 0 ? records.take() : records.poll(limit, TimeUnit.MILLISECONDS);
                if (found == null) throw new Late();
                if (found == ENDED) { records.add(ENDED); throw new IOException(closed ? "A conexão caiu." : "A internet perdeu parte da transmissão."); }
                synchronized (records) { waiting -= ((byte[]) found).length; }
                return (byte[]) found;
            } catch (InterruptedException e) { throw new IOException("A conexão caiu.", e); }
        }

        @Override public void close() { closed = true; line.leave(topic); records.add(ENDED); }
    }
}
