package app.alvis.home;

import java.io.IOException;
import java.util.concurrent.*;
import org.json.JSONObject;

/** A tela de um PC aberta neste celular. */
final class Viewing {
    /** Um quadro: a imagem inteira, a parte que mudou, ou nada quando a tela está parada. */
    static final class Frame {
        final boolean whole, empty; final int monitor, count, x, y, width, height; final byte[] data;
        static final int HEAD = 12;
        Frame(byte[] data) throws IOException {
            if (data.length < HEAD || data[0] < 0 || data[0] > 2) throw new IOException("Imagem inválida.");
            this.data = data;
            empty = data[0] == 0 || data.length == HEAD; whole = data[0] == 1; monitor = data[1] & 255; count = data[2] & 255;
            x = at(4); y = at(6); width = at(8); height = at(10);
        }
        private int at(int at) { return data[at] & 255 | (data[at + 1] & 255) << 8; }
    }

    /** Quem mostra a tela. Tudo é chamado fora da linha da interface. */
    interface Screen {
        /** O próximo quadro só é entregue depois que este termina. */
        void show(Frame frame);
        /** Um pedaço do som do PC, pronto para tocar. */
        void hear(short[] sound);
        /** Mudou a permissão ou a velocidade. */
        void changed();
        /** O motivo do fim. Vazio quando foi a própria pessoa. */
        void ended(String reason);
    }

    static final int AUTO = 0, LOW = 1, MEDIUM = 2, HIGH = 3;
    final Device device;
    private final Link link; private final Screen screen; private final Stop stop = new Stop();
    private final BlockingQueue<byte[]> inputs = new ArrayBlockingQueue<>(256);
    private static final byte[] LAST = new byte[0];
    volatile boolean control;
    /** Quadros por segundo. Zero é o automático. */
    static final int[] PACES = {0, 15, 30, 60, 120};
    /** O máximo pela internet, para caber no serviço de reserva. */
    static final int ONLINE = 15;
    volatile int quality, monitor, limit;
    volatile double fps;
    private volatile boolean sound;
    private volatile boolean whole = true;

    Viewing(Device device, Link link, JSONObject rights, Screen screen) {
        this.device = device; this.link = link; this.screen = screen;
        control = Json.flag(rights, "control");
    }

    boolean direct() { return link.direct(); }
    /** Pede a imagem inteira no próximo quadro. */
    void refresh() { whole = true; }
    /** Liga ou desliga o som do PC neste celular. As versões até a 1.3 não o mandam. */
    void sound(boolean on) {
        if (sound == on) return;
        sound = on;
        new Thread(() -> { try { link.send(Link.SOUND, new byte[] {0, (byte) (on ? 1 : 0)}); } catch (IOException ignored) { } }, "alvis-som").start();
    }
    void start() { new Thread(this::run, "alvis-tela").start(); }
    /** Pode ser chamado da interface: o aviso de saída vai por fora. */
    void end() { new Thread(stop::ask, "alvis-fim").start(); }

    void input(byte[] packet) { if (control) while (!inputs.offer(packet)) inputs.poll(); }

    /** Um ponto da imagem, de 0 a 1. Ações: 1 move, 2 e 3 botão esquerdo, 4 e 5 direito, 6 e 7 do meio, 8 roda. */
    void pointer(int action, double x, double y, int turn) {
        int along = place(x), down = place(y);
        byte[] packet = new byte[action == 8 ? 7 : 5];
        packet[0] = (byte) action; packet[1] = (byte) along; packet[2] = (byte) (along >> 8); packet[3] = (byte) down; packet[4] = (byte) (down >> 8);
        if (action == 8) { packet[5] = (byte) turn; packet[6] = (byte) (turn >> 8); }
        input(packet);
    }
    private static int place(double value) { return (int) Math.round(Math.max(0, Math.min(1, value)) * 65535); }
    void key(int code, boolean down) { input(new byte[] {(byte) (down ? 9 : 10), (byte) code}); }
    void press(int code) { key(code, true); key(code, false); }
    /** Texto pronto, sem depender do teclado configurado no PC. */
    void type(CharSequence text) { for (int i = 0; i < text.length(); i++) input(new byte[] {11, (byte) text.charAt(i), (byte) (text.charAt(i) >> 8)}); }
    /** Solta tudo o que ficou apertado. */
    void release() { input(new byte[] {0}); }

    private void ask() throws IOException {
        boolean all = whole; whole = false;
        link.send(Link.NEXT, new byte[] {(byte) quality, (byte) limit, (byte) (all ? 1 : 0), (byte) monitor});
    }

    private void run() {
        String reason = "";
        Runnable undo = stop.then(() -> { link.bye(""); link.close(); });
        Thread typing = new Thread(() -> {
            try {
                for (byte[] packet; (packet = inputs.take()) != LAST; ) {
                    // De vários movimentos seguidos, só o último importa.
                    byte[] next = inputs.peek();
                    if (packet[0] != 1 || next == null || next == LAST || next[0] != 1) link.send(Link.INPUT, packet);
                }
            } catch (IOException | InterruptedException ignored) { }
        }, "alvis-comandos");
        typing.start();
        try {
            // Dois pedidos abertos: enquanto um quadro viaja, o próximo já é preparado.
            ask(); ask();
            long since = System.nanoTime(); int frames = 0; Sound decoder = new Sound();
            while (true) {
                Link.Record found = link.receive(15_000);
                if (found.kind == Link.END) { reason = found.reason("O outro PC encerrou."); break; }
                if (found.kind == Link.INFO) { control = Json.flag(found.object(), "control"); screen.changed(); continue; }
                if (found.kind == Link.SOUND) { if (sound) screen.hear(decoder.open(found.body)); continue; }
                if (found.kind != Link.FRAME) continue;
                Frame frame = new Frame(found.body);
                if (!frame.empty) frames++;
                double took = (System.nanoTime() - since) / 1e9;
                if (took >= 1) { fps = frames / took; frames = 0; since = System.nanoTime(); screen.changed(); }
                // O próximo quadro já vem enquanto este é desenhado.
                ask();
                if (!frame.empty) screen.show(frame);
            }
        } catch (IOException e) { reason = e.getMessage(); }
        undo.run();
        while (!inputs.offer(LAST)) inputs.poll();
        if (!stop.asked()) { link.bye(""); link.close(); }
        screen.ended(stop.asked() ? "" : reason);
    }
}
