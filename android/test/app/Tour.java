package app.alvis.home;

import android.app.*;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.*;
import android.os.*;
import android.view.*;
import android.widget.*;
import java.io.*;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.concurrent.*;

/** Só no APK de conferência: obedece ao roteiro do PC (tests/Android.cs), que toca, escreve e recebe fotos das telas. */
public final class Tour extends Main {
    static Page top; private static boolean running;
    /** Largura e altura em dp de um celular, dentro da janela larga do emulador. Zero usa a janela toda. */
    static int wide, high;

    static Context shape(Context base) {
        if (wide == 0) return base;
        Configuration as = new Configuration(base.getResources().getConfiguration());
        as.densityDpi = wide > high ? 160 : Math.min(480, base.getResources().getDisplayMetrics().heightPixels * 160 / (high + 20)); as.screenWidthDp = wide; as.screenHeightDp = high; as.smallestScreenWidthDp = Math.min(wide, high); as.orientation = wide > high ? Configuration.ORIENTATION_LANDSCAPE : Configuration.ORIENTATION_PORTRAIT;
        return base.createConfigurationContext(as);
    }
    static void size(Page page) {
        if (wide == 0) return;
        float dense = page.getResources().getDisplayMetrics().density;
        page.root.setLayoutParams(new FrameLayout.LayoutParams(Math.round(wide * dense), Math.round(high * dense), Gravity.CENTER));
    }
    @Override protected void attachBaseContext(Context base) { super.attachBaseContext(shape(base)); }
    @Override protected void onCreate(Bundle state) { super.onCreate(state); size(this); if (!running) { running = true; Trial.go(this::obey); } }
    @Override protected void onResume() { super.onResume(); top = this; }
    @Override public void startActivity(Intent intent) { super.startActivity(intent.getComponent() != null && intent.getComponent().getClassName().endsWith(".Viewer") ? new Intent(this, Watch.class).putExtras(intent) : intent); }

    public static final class Watch extends Viewer {
        @Override protected void attachBaseContext(Context base) { super.attachBaseContext(shape(base)); }
        @Override protected void onCreate(Bundle state) { super.onCreate(state); size(this); }
        @Override protected void onResume() { super.onResume(); top = this; }
    }

    private static <T> T ui(Callable<T> work) throws Exception { FutureTask<T> made = new FutureTask<>(work); new Handler(Looper.getMainLooper()).post(made); return made.get(20, TimeUnit.SECONDS); }

    private static void all(View from, List<View> into) {
        if (from.getVisibility() != View.VISIBLE) return;
        into.add(from);
        if (from instanceof ViewGroup) for (int i = 0; i < ((ViewGroup) from).getChildCount(); i++) all(((ViewGroup) from).getChildAt(i), into);
    }
    private static String says(View view) { return view.getContentDescription() != null ? view.getContentDescription().toString() : view instanceof TextView ? ((TextView) view).getText().toString() : ""; }

    private Object obey() throws Exception {
        try (Socket line = new Socket("10.0.2.2", 47100)) {
            DataInputStream in = new DataInputStream(line.getInputStream()); DataOutputStream out = new DataOutputStream(line.getOutputStream());
            while (true) {
                String[] order = in.readUTF().split("\t", -1); byte[] made;
                try { made = act(order); } catch (Throwable e) { StringWriter why = new StringWriter(); e.printStackTrace(new PrintWriter(why)); made = ("FALHA " + why).getBytes(StandardCharsets.UTF_8); }
                out.writeInt(made.length); out.write(made); out.flush();
            }
        }
    }

    /** O que a placa de vídeo mostra, com recortes e sombras. */
    private static Bitmap real(Page page) throws Exception {
        View view = page.getWindow().getDecorView(); Bitmap image = Bitmap.createBitmap(view.getWidth(), view.getHeight(), Bitmap.Config.ARGB_8888); CountDownLatch done = new CountDownLatch(1);
        PixelCopy.request(page.getWindow(), image, result -> done.countDown(), new Handler(Looper.getMainLooper())); done.await(5, TimeUnit.SECONDS); return image;
    }

    private byte[] act(String[] order) throws Exception {
        Page page = top; String text = order.length > 1 ? order[1] : "";
        switch (order[0]) {
            case "palavras": return ui(() -> { List<View> all = new ArrayList<>(); all(page.root, all); StringBuilder said = new StringBuilder(page.getClass().getSimpleName()); for (View one : all) if (!says(one).isEmpty()) said.append(" | ").append(says(one)); return said.toString(); }).getBytes(StandardCharsets.UTF_8);
            case "toca": return ui(() -> {
                List<View> all = new ArrayList<>(); all(page.root, all); Collections.reverse(all);
                for (View one : all) if (says(one).startsWith(text)) for (View at = one; at != null; at = at.getParent() instanceof View ? (View) at.getParent() : null) if (at.hasOnClickListeners()) { at.performClick(); return "ok"; }
                return "falta";
            }).getBytes();
            case "escreve": return ui(() -> { List<View> all = new ArrayList<>(); all(page.root, all); for (View one : all) if (one instanceof EditText) { ((EditText) one).setText(text); return "ok"; } return "falta"; }).getBytes();
            case "voltar": return ui(() -> { page.onBackPressed(); return "ok"; }).getBytes();
            case "tema": return ui(() -> { App.home.set("theme", text); ((Main) page).build(); return "ok"; }).getBytes();
            case "medida": return ui(() -> { wide = Integer.parseInt(text); high = Integer.parseInt(order[2]); page.recreate(); return "ok"; }).getBytes();
            case "tamanho": return ui(() -> page.root.getWidth() + "x" + page.root.getHeight() + " densidade " + page.getResources().getDisplayMetrics().density + " api " + Build.VERSION.SDK_INT).getBytes();
            case "compartilha": ui(() -> { page.startActivity(new Intent(Intent.ACTION_SEND_MULTIPLE).setClass(page, Tour.class).setType("*/*").putParcelableArrayListExtra(Intent.EXTRA_STREAM, new ArrayList<>(Arrays.asList(
                android.net.Uri.parse("content://app.alvis.home.teste/foto%20da%20praia.jpg"), android.net.Uri.parse("content://app.alvis.home.teste/sem-tamanho.bin"))))); return 0; }); return "ok".getBytes();
            case "dedos": { // ação x y ... em frações da imagem; cada ponto é "ação:x:y[:x2:y2]"
                View stage = ui(() -> { List<View> all = new ArrayList<>(); all(page.root, all); for (View one : all) if (one instanceof Stage) return one; return null; });
                long down = SystemClock.uptimeMillis();
                for (int i = 1; i < order.length; i++) {
                    String[] point = order[i].split(":"); if (point[0].equals("w")) { Thread.sleep(Long.parseLong(point[1])); continue; }
                    int action = Integer.parseInt(point[0]), count = (point.length - 1) / 2;
                    ui(() -> {
                        MotionEvent.PointerProperties[] who = new MotionEvent.PointerProperties[count]; MotionEvent.PointerCoords[] where = new MotionEvent.PointerCoords[count];
                        for (int f = 0; f < count; f++) { who[f] = new MotionEvent.PointerProperties(); who[f].id = f; who[f].toolType = MotionEvent.TOOL_TYPE_FINGER; where[f] = new MotionEvent.PointerCoords(); where[f].x = Float.parseFloat(point[1 + f * 2]) * stage.getWidth(); where[f].y = Float.parseFloat(point[2 + f * 2]) * stage.getHeight(); where[f].pressure = 1; where[f].size = 1; }
                        MotionEvent made = MotionEvent.obtain(down, SystemClock.uptimeMillis(), action, count, who, where, 0, 0, 1, 1, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0);
                        stage.dispatchTouchEvent(made); made.recycle(); return 0;
                    });
                }
                return "ok".getBytes();
            }
            case "teclado": return ui(() -> { // como um teclado de tela: escreve pela mesma conexão
                List<View> all = new ArrayList<>(); all(page.root, all); View stage = null; for (View one : all) if (one instanceof Stage) stage = one;
                android.view.inputmethod.InputConnection keys = stage.onCreateInputConnection(new android.view.inputmethod.EditorInfo()); if (keys == null) return "fechado";
                if (text.equals("<")) keys.deleteSurroundingText(1, 0); else if (text.equals("!")) keys.performEditorAction(0);
                else for (String step : text.split("/")) if (step.startsWith("~")) keys.setComposingText(step.substring(1), 1); else keys.commitText(step, 1);
                return "ok";
            }).getBytes();
            case "foto": {
                Thread.sleep(350);
                Bitmap made = wide == 0 ? real(page) : ui(() -> { Bitmap image = Bitmap.createBitmap(page.root.getWidth(), page.root.getHeight(), Bitmap.Config.ARGB_8888); page.root.draw(new Canvas(image)); return image; });
                ByteArrayOutputStream out = new ByteArrayOutputStream(); made.compress(Bitmap.CompressFormat.PNG, 100, out); return out.toByteArray();
            }
            case "guarda": App.home.set(text, order[2]); return "ok".getBytes();
            case "palco": return ui(() -> { List<View> all = new ArrayList<>(); all(page.root, all); for (View one : all) if (one instanceof Stage) { int[] at = new int[2]; one.getLocationInWindow(at); return at[0] + " " + at[1] + " " + one.getWidth() + " " + one.getHeight(); } return "falta"; }).getBytes();
            case "atualiza": App.home.refresh(); return "ok".getBytes();
            case "limpa": ui(() -> page.getSystemService(ActivityManager.class).clearApplicationUserData()); return "ok".getBytes();
            default: return "ordem desconhecida".getBytes();
        }
    }

    /** Os arquivos que "outro app" compartilha. Um deles não informa o tamanho, como alguns apps fazem. */
    public static final class Files extends ContentProvider {
        static byte[] body(android.net.Uri uri) { byte[] made = new byte[uri.getLastPathSegment().endsWith(".jpg") ? 3_000_000 : 700_001]; new Random(7).nextBytes(made); return made; }
        @Override public boolean onCreate() { return true; }
        @Override public android.database.Cursor query(android.net.Uri uri, String[] a, String b, String[] c, String d) {
            android.database.MatrixCursor made = new android.database.MatrixCursor(new String[] {"_display_name", "_size"});
            made.addRow(new Object[] {uri.getLastPathSegment(), uri.getLastPathSegment().endsWith(".jpg") ? 3_000_000 : null}); return made;
        }
        @Override public ParcelFileDescriptor openFile(android.net.Uri uri, String mode) throws FileNotFoundException {
            try { ParcelFileDescriptor[] pipe = ParcelFileDescriptor.createPipe(); Trial.go(() -> { try (OutputStream out = new ParcelFileDescriptor.AutoCloseOutputStream(pipe[1])) { out.write(body(uri)); } return 0; }); return pipe[0]; }
            catch (IOException e) { throw new FileNotFoundException(e.getMessage()); }
        }
        @Override public String getType(android.net.Uri uri) { return "application/octet-stream"; }
        @Override public android.net.Uri insert(android.net.Uri a, ContentValues b) { return null; }
        @Override public int delete(android.net.Uri a, String b, String[] c) { return 0; }
        @Override public int update(android.net.Uri a, ContentValues b, String c, String[] d) { return 0; }
    }
}
