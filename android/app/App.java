package app.alvis.home;

import android.app.*;
import android.content.*;
import android.net.Uri;
import android.os.*;
import android.provider.OpenableColumns;
import android.database.Cursor;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;
import org.json.JSONObject;

/** Existe enquanto o processo existe: guarda a casa e avisa as telas quando algo muda. */
public class App extends Application implements Application.ActivityLifecycleCallbacks {
    static Home home; static Vault vault;
    private static App me;
    private static final Handler main = new Handler(Looper.getMainLooper());
    private static final ExecutorService pool = Executors.newCachedThreadPool();
    private static final Set<Runnable> watching = new CopyOnWriteArraySet<>();
    private static boolean telling; private static int visible;
    private static final Object front = new Object();
    /** O login que espera a volta do navegador. */
    private static volatile Account.Entry entry;
    /** Um pouco de folga: escolher um arquivo ou entrar pelo navegador também tira o app da tela. */
    private static final int LEAVE = 20_000;
    private static final Runnable leaving = new Runnable() {
        @Override public void run() { if (busy()) main.postDelayed(this, LEAVE); else home.rest(); }
    };

    interface Work<T> { T run() throws Exception; }
    interface Then<T> { void run(T made); }

    @Override public void onCreate() {
        super.onCreate();
        me = this;
        try (InputStream in = getAssets().open("account.json")) {
            JSONObject service = new JSONObject(new String(read(in, 1 << 16), StandardCharsets.UTF_8));
            vault = new Vault(this);
            Account account = new Account(service.getString("url"), service.getString("key"), vault);
            account.front = () -> { synchronized (front) { while (visible == 0) front.wait(); } };
            home = new Home(account, vault, String.valueOf(Build.MODEL), false);
        } catch (Exception e) { throw new IllegalStateException("O app foi montado sem o endereço do serviço.", e); }
        // Durante um envio há muitos avisos por segundo. A tela só precisa de alguns.
        home.changed = () -> { synchronized (watching) { if (telling) return; telling = true; } main.postDelayed(App::tell, 60); };
        registerActivityLifecycleCallbacks(this);
    }

    private static void tell() { synchronized (watching) { telling = false; } for (Runnable one : watching) one.run(); }
    static void watch(Runnable changed) { watching.add(changed); }
    static void forget(Runnable changed) { watching.remove(changed); }

    static byte[] read(InputStream in, int most) throws IOException {
        ByteArrayOutputStream all = new ByteArrayOutputStream(); byte[] part = new byte[1 << 14];
        for (int n; (n = in.read(part)) > 0; ) { all.write(part, 0, n); if (all.size() > most) throw new IOException("Grande demais."); }
        return all.toByteArray();
    }

    /** Faz fora da linha da interface e volta para ela com o resultado ou com o motivo da falha. */
    static <T> void work(Work<T> work, Then<T> then, Then<Exception> failed) {
        pool.execute(() -> {
            try { T made = work.run(); main.post(() -> then.run(made)); }
            catch (Exception e) { main.post(() -> failed.run(e)); }
        });
    }
    static void later(Runnable action, long delay) { main.postDelayed(action, delay); }

    static boolean busy() { for (Transfer one : home.transfers()) if (one.active()) return true; return false; }

    static Device device(String id) { for (Device one : home.devices()) if (one.id.equals(id)) return one; return null; }

    /** Começa um envio e mantém o app vivo até ele terminar. */
    static Transfer send(Device device, List<Transfer.Item> items) {
        Transfer made = home.send(device, items);
        try { me.startForegroundService(new Intent(me, Moving.class)); } catch (IllegalStateException ignored) { } // O app já saiu da tela.
        return made;
    }

    static boolean entering() { Account.Entry now = entry; return now != null && now.waiting(); }

    /** Mantém o app acordado enquanto a pessoa entra pelo navegador. */
    static void enter(Account.Entry made) {
        entry = made;
        try { me.startForegroundService(new Intent(me, Moving.class)); } catch (IllegalStateException ignored) { } // O app já saiu da tela.
    }

    /** Os arquivos que a pessoa escolheu ou compartilhou. Só o que outro app oferece: um caminho direto poderia ser deste. */
    static List<Transfer.Item> gather(List<Uri> chosen) throws IOException {
        List<Transfer.Item> all = new ArrayList<>();
        for (Uri uri : chosen) {
            if (!"content".equals(uri.getScheme())) throw new IOException("Este app não compartilhou o arquivo de um jeito que o Alvis Home consiga ler.");
            String name = null; long size = -1, written = 0;
            try (Cursor row = me.getContentResolver().query(uri, null, null, null, null)) {
                if (row != null && row.moveToFirst()) {
                    int at = row.getColumnIndex(OpenableColumns.DISPLAY_NAME); if (at >= 0) name = row.getString(at);
                    at = row.getColumnIndex(OpenableColumns.SIZE); if (at >= 0 && !row.isNull(at)) size = row.getLong(at);
                    at = row.getColumnIndex("last_modified"); if (at >= 0 && !row.isNull(at)) written = row.getLong(at);
                }
            } catch (RuntimeException ignored) { }
            if (name == null || name.isEmpty()) name = uri.getLastPathSegment() == null ? "arquivo" : uri.getLastPathSegment();
            // O PC confere o tamanho antes de aceitar. Quando o app de origem não informa, a contagem é feita aqui.
            if (size < 0) try (InputStream in = stream(uri)) { size = 0; byte[] part = new byte[1 << 16]; for (int n; (n = in.read(part)) > 0; ) size += n; }
            all.add(new Shared(uri, name, size, written));
        }
        if (all.isEmpty()) throw new IOException("Não há nada para enviar.");
        return all;
    }

    private static InputStream stream(Uri uri) throws IOException {
        InputStream in;
        try { in = me.getContentResolver().openInputStream(uri); } catch (SecurityException e) { throw new IOException("O Android não deixou mais ler o arquivo. Escolha de novo."); }
        if (in == null) throw new IOException("O arquivo não está mais disponível.");
        return in;
    }

    private static final class Shared implements Transfer.Item {
        final Uri uri; final String name; final long size, written;
        Shared(Uri uri, String name, long size, long written) { this.uri = uri; this.name = name; this.size = size; this.written = written; }
        @Override public String name() { return name; }
        @Override public long size() { return size; }
        @Override public long written() { return written; }
        @Override public InputStream open() throws IOException { return stream(uri); }
    }

    @Override public void onActivityStarted(Activity one) { boolean first; synchronized (front) { first = visible++ == 0; front.notifyAll(); } if (first) { main.removeCallbacks(leaving); home.start(); } }
    @Override public void onActivityStopped(Activity one) { boolean last; synchronized (front) { last = --visible == 0; } if (last) main.postDelayed(leaving, LEAVE); }
    @Override public void onActivityCreated(Activity one, Bundle state) { }
    @Override public void onActivityResumed(Activity one) { }
    @Override public void onActivityPaused(Activity one) { }
    @Override public void onActivitySaveInstanceState(Activity one, Bundle state) { }
    @Override public void onActivityDestroyed(Activity one) { }
}
