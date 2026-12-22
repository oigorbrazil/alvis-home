package app.alvis.home;

import java.io.*;
import java.net.*;

/** Só no APK de conferência: leva 127.0.0.1:47000 deste aparelho até o serviço falso do PC. */
public final class Trial extends App {
    @Override public void onCreate() {
        try {
            ServerSocket door = new ServerSocket(47000, 50, InetAddress.getByName("127.0.0.1"));
            go(() -> { while (true) { Socket in = door.accept(); go(() -> { Socket out = new Socket("10.0.2.2", 47000); go(() -> { copy(in, out); return 0; }); copy(out, in); return 0; }); } });
        } catch (IOException e) { throw new IllegalStateException(e); }
        super.onCreate();
    }
    static void go(java.util.concurrent.Callable<?> work) { Thread made = new Thread(() -> { try { work.call(); } catch (Exception ignored) { } }); made.setDaemon(true); made.start(); }
    private static void copy(Socket from, Socket to) {
        try { InputStream in = from.getInputStream(); OutputStream out = to.getOutputStream(); byte[] part = new byte[1 << 16]; for (int n; (n = in.read(part)) > 0; ) out.write(part, 0, n); }
        catch (IOException ignored) { } finally { try { from.close(); to.close(); } catch (IOException ignored) { } }
    }
}
