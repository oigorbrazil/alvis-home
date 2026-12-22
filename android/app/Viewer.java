package app.alvis.home;

import android.content.*;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.view.*;
import android.widget.*;
import java.util.*;

/** A tela de um PC. */
public class Viewer extends Page {
    private static final int PICK = 1;
    private Device device; private Stage stage; private FrameLayout screen; private LinearLayout bar, keys; private FrameLayout cover; private TextView about, coverTitle, coverText; private LinearLayout coverButtons;
    private ImageView hands, board;
    private volatile Viewing viewing; private Stop stop = new Stop();
    private volatile int count = 1, place; private boolean control, kept, gone, offered, sound = true; private Speaker speaker; private int quality, pace;
    private final Set<Integer> held = new LinkedHashSet<>(); private final Map<Integer, TextView> sticky = new HashMap<>();
    private final Runnable away = () -> { if (viewing != null) { finishWith("A tela foi fechada porque você saiu do app."); } };

    @Override boolean night() { return true; }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        ui = new Ui(this, true);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON); getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        device = App.device(getIntent().getStringExtra("device"));
        if (device == null) { finish(); return; }
        setTitle(device.name);
        String chosen = App.home.setting("fps", ""); for (int one : Viewing.PACES) if (String.valueOf(one).equals(chosen)) pace = one;
        sound = !App.home.setting("sound", "").equals("0");
        build(); connect();
    }

    private void build() {
        screen = new FrameLayout(this); screen.setBackgroundColor(0xFF000000);
        stage = new Stage(this, new Stage.Hand() {
            @Override public void pointer(int action, double x, double y, int turn) { Viewing on = viewing; if (on != null) on.pointer(action, x, y, turn); }
            @Override public void type(CharSequence text) { Viewer.this.type(text); }
            @Override public void press(int code) { Viewer.this.press(code); }
            @Override public void key(KeyEvent event) { Viewer.this.key(event); }
            @Override public void tapped() { bars(bar.getVisibility() != View.VISIBLE); }
        });
        stage.setContentDescription("Tela de " + device.name);
        LinearLayout page = ui.column(); screen.addView(page, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));

        bar = ui.row(); bar.setBackgroundColor(ui.pane); ui.pad(bar, 4, 2); page.addView(bar, new LinearLayout.LayoutParams(Ui.FILL, Ui.WRAP));
        ui.put(bar, ui.iconButton("back", "Voltar", ui.ink, this::finish), 48, 48, 0, 0, 0, 0);
        LinearLayout words = ui.rest(bar, ui.column()); ui.pad(words, 4, 0); words.addView(Ui.one(ui.strong(device.name, 16))); about = Ui.one(ui.quiet("", 12.5f)); ui.wide(words, about, 3);
        hands = ui.put(bar, ui.iconButton("mouse", "Usar mouse e teclado", ui.muted, () -> control(!control)), 48, 48, 0, 0, 0, 0);
        board = ui.put(bar, ui.iconButton("keyboard", "Teclado", ui.ink, () -> board(!stage.typing)), 48, 48, 0, 0, 0, 0);
        ui.put(bar, ui.iconButton("more", "Mais opções", ui.ink, this::menu), 48, 48, 0, 0, 0, 0);

        FrameLayout middle = new FrameLayout(this); page.addView(middle, new LinearLayout.LayoutParams(Ui.FILL, 0, 1)); middle.addView(stage, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
        cover = new FrameLayout(this); cover.setBackgroundColor(ui.surface); cover.setClickable(true); middle.addView(cover, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
        ScrollView scroll = new ScrollView(this); scroll.setFillViewport(true); cover.addView(scroll, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
        LinearLayout box = ui.column(); box.setGravity(Gravity.CENTER); ui.pad(box, 28, 20); scroll.addView(box);
        ui.put(box, ui.icon("monitor", ui.muted), 40, 40, 0, 0, 0, 16);
        coverTitle = Ui.middle(ui.heading("", 20)); coverTitle.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE); coverTitle.setMaxWidth(ui.dp(380)); box.addView(coverTitle, new LinearLayout.LayoutParams(Ui.WRAP, Ui.WRAP));
        coverText = Ui.middle(ui.quiet("", 15)); coverText.setMaxWidth(ui.dp(380)); ui.put(box, coverText, Ui.WRAP, Ui.WRAP, 0, 8, 0, 0);
        coverButtons = ui.row(); ui.put(box, coverButtons, Ui.WRAP, Ui.WRAP, 0, 22, 0, 0);

        HorizontalScrollView strip = new HorizontalScrollView(this); strip.setBackgroundColor(ui.pane); strip.setHorizontalScrollBarEnabled(false); strip.setVisibility(View.GONE);
        keys = ui.row(); ui.pad(keys, 6, 5); strip.addView(keys); page.addView(strip, new LinearLayout.LayoutParams(Ui.FILL, Ui.WRAP));
        Object[][] all = {{"Esc", 27}, {"Tab", 9}, {"Ctrl", 17}, {"Alt", 18}, {"Shift", 16}, {"Win", 91}, {"←", 37}, {"↑", 38}, {"↓", 40}, {"→", 39}, {"Del", 46}, {"Home", 36}, {"End", 35}, {"F5", 116}, {"F11", 122}};
        String[] says = {null, null, null, null, null, "Windows", "Seta para a esquerda", "Seta para cima", "Seta para baixo", "Seta para a direita", "Apagar à frente", "Início", "Fim", null, null};
        for (int i = 0; i < all.length; i++) {
            int code = (Integer) all[i][1]; boolean holds = code >= 16 && code <= 18; TextView[] key = new TextView[1];
            key[0] = ui.put(keys, ui.button((String) all[i][0], false, () -> { if (holds) hold(code, !held.contains(code)); else press(code); }), Ui.WRAP, Ui.WRAP, 3, 0, 3, 0);
            key[0].setMinWidth(ui.dp(48)); ui.pad(key[0], 12, 10); if (says[i] != null) key[0].setContentDescription(says[i]);
            if (holds) sticky.put(code, key[0]);
        }
        place(screen, false); words();
    }

    @Override void fit(int left, int top, int right, int bottom) { if (screen != null) screen.setPadding(left, top, right, bottom); }

    // ---- Conexão ----

    private void cover(String title, String text, View... buttons) {
        hush(); cover.setVisibility(View.VISIBLE); coverTitle.setText(title); coverText.setText(text); coverText.setVisibility(text.isEmpty() ? View.GONE : View.VISIBLE);
        coverButtons.removeAllViews(); for (View one : buttons) ui.put(coverButtons, one, Ui.WRAP, Ui.WRAP, 5, 0, 5, 0);
        bars(true); words();
    }

    private void connect() {
        cover("Conectando…", "", ui.button("Cancelar", false, this::finish));
        if (!App.home.trusts(device)) { trusted(device, this::connect); onClose(this::finish); return; }
        Stop mine = stop = new Stop(); kept = offered = false; count = 1;
        Viewing.Screen show = new Viewing.Screen() {
            @Override public void show(Viewing.Frame frame) {
                if (!stage.show(frame)) { Viewing on = viewing; if (on != null) on.refresh(); return; }
                if (frame.count != count || frame.monitor != place) { count = frame.count; place = frame.monitor; runOnUiThread(Viewer.this::words); }
                if (!kept) { kept = true; runOnUiThread(() -> { if (viewing != null) { cover.setVisibility(View.GONE); words(); } }); App.later(() -> keep(), 1500); }
            }
            @Override public void hear(short[] piece) { Speaker on = speaker; if (on != null) on.play(piece); }
            @Override public void changed() { runOnUiThread(Viewer.this::words); }
            @Override public void ended(String reason) { runOnUiThread(() -> { if (stop == mine && !gone && !reason.isEmpty()) { viewing = null; over(reason); } }); }
        };
        App.work(() -> {
            Viewing made = App.home.view(device, step -> runOnUiThread(() -> {
                if (stop != mine || viewing != null || gone) return;
                int cut = step.indexOf(". "); cover(cut < 0 ? step : step.substring(0, cut), cut < 0 ? "" : step.substring(cut + 2), ui.button("Cancelar", false, this::finish));
            }), mine, show);
            made.quality = quality; made.limit = pace; viewing = made; speaker = new Speaker(made.direct()); made.sound(sound);
            return made;
        }, made -> { if (gone || stop != mine) { silence(); made.end(); return; } words(); }, e -> { if (!gone && stop == mine) over(e instanceof Stop.Stopped ? "A conexão foi cancelada." : why(e)); });
    }

    private void over(String reason) {
        control(false); keep(); silence();
        cover("A tela foi encerrada", reason, ui.button("Fechar", false, this::finish), ui.button("Conectar de novo", true, this::connect));
    }

    private void finishWith(String reason) { Viewing on = viewing; control(false); keep(); viewing = null; stop = new Stop(); if (on != null) on.end(); over(reason); }
    private void silence() { Speaker on = speaker; speaker = null; if (on != null) on.close(); }

    private void keep() { if (stage == null || stage.empty()) return; App.work(() -> { byte[] small = stage.small(); if (small != null) App.vault.picture(device.id, small); return true; }, done -> { }, e -> { }); }

    @Override protected void onStart() { super.onStart(); root.removeCallbacks(away); }
    @Override protected void onStop() { super.onStop(); release(); if (!isFinishing()) root.postDelayed(away, 30_000); }
    @Override protected void onDestroy() {
        super.onDestroy(); gone = true; root.removeCallbacks(away); stop.ask();
        Viewing on = viewing; viewing = null; silence();
        if (on != null) { on.release(); keep(); on.end(); }
    }

    // ---- Barra ----

    private void words() {
        Viewing on = viewing; boolean live = on != null && cover.getVisibility() != View.VISIBLE, may = live && on.control;
        if (control && !may) control(false);
        // O PC liberou o mouse e o teclado: eles já começam ligados. O botão deixa só mover a imagem.
        if (may && !offered) { offered = true; control(true); return; }
        about.setText(!live ? "Alvis Home" : (control ? "Controlando" : on.direct() ? "Conexão direta" : "Pela internet") + (count > 1 ? " · monitor " + (place + 1) : ""));
        hands.setVisibility(live ? View.VISIBLE : View.GONE); hands.setAlpha(may ? 1 : .5f); ui.icon(hands, "mouse", control ? ui.good : ui.ink); hands.setSelected(control);
        hands.setContentDescription(control ? "Parar de usar mouse e teclado" : "Usar mouse e teclado");
        board.setVisibility(control ? View.VISIBLE : View.GONE);
    }

    private void bars(boolean show) {
        bar.setVisibility(show ? View.VISIBLE : View.GONE);
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsetsController system = root.getWindowInsetsController(); if (system == null) return;
            if (show) system.show(WindowInsets.Type.systemBars()); else { system.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE); system.hide(WindowInsets.Type.systemBars()); }
        }
    }

    private void control(boolean on) {
        Viewing now = viewing;
        if (on && (now == null || !now.control)) { tell("Para usar o mouse e o teclado, abra o Alvis Home em " + device.name + ", vá em “O que pode fazer neste PC” e libere o controle para " + App.home.name() + ".", false); return; }
        if (control == on) return;
        if (!on) { release(); board(false); }
        control = stage.control = on; stage.invalidate(); words();
        if (on) { stage.requestFocus(); if (App.home.setting("hint", "").isEmpty()) { App.home.set("hint", "1"); tell("Toque para clicar, segure para o botão direito e arraste para arrastar. Dois dedos rolam ou aproximam.", false); } }
    }

    private void menu() {
        Viewing on = viewing; LinearLayout sheet = sheet("monitor", device.name, ""); ui.put(sheet, new Space(this), 1, 8, 0, 0, 0, 0);
        if (on != null) {
            if (stage.zoomed()) option(sheet, "monitor", "Ver a tela inteira", "", ui.ink, () -> { close(); stage.whole(); });
            for (int i = 0; count > 1 && i < count; i++) { int one = i; option(sheet, one == place ? "check" : "blank", "Monitor " + (one + 1), "", ui.ink, () -> { close(); on.monitor = one; on.refresh(); stage.whole(); }); }
            option(sheet, "image", "Qualidade", QUALITY[quality], ui.ink, this::quality);
            option(sheet, "play", "Quadros por segundo", pace(pace) + (on.fps >= 1 ? " · agora em " + Math.round(on.fps) : ""), ui.ink, this::pace);
            option(sheet, sound ? "sound" : "mute", "Som", sound ? "Ligado" : "Desligado", ui.ink, () -> { close(); sound = !sound; App.home.set("sound", sound ? "1" : "0"); on.sound(sound); });
            option(sheet, "chevron-up", "Esconder a barra", control ? "O botão Voltar do celular traz a barra de novo" : "Toque na imagem para trazer a barra de novo", ui.ink, () -> { close(); bars(false); });
        }
        option(sheet, "send", "Enviar arquivos…", "", ui.ink, () -> { close(); trusted(device, () -> {
            try { startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true), PICK); }
            catch (ActivityNotFoundException e) { tell("Este celular não tem um app para escolher arquivos.", true); } }); });
        if (on != null) option(sheet, "power", "Fechar a tela", "", ui.danger, this::finish);
    }
    private static final String[] QUALITY = {"Automática", "Econômica", "Equilibrada", "Alta"};
    private void quality() {
        LinearLayout sheet = sheet("image", "Qualidade da imagem", "A automática acompanha a velocidade da conexão."); ui.put(sheet, new Space(this), 1, 8, 0, 0, 0, 0);
        for (int i = 0; i < QUALITY.length; i++) { int one = i; option(sheet, one == quality ? "check" : "blank", QUALITY[one], "", ui.ink, () -> { close(); quality = one; Viewing on = viewing; if (on != null) { on.quality = one; on.refresh(); } }); }
    }

    private static String pace(int fps) { return fps == 0 ? "Automático" : fps + " fps"; }
    private void pace() {
        Viewing now = viewing;
        LinearLayout sheet = sheet("play", "Quadros por segundo", now != null && !now.direct() ? "Pela internet, o máximo é " + Viewing.ONLINE + "." : "Mais quadros deixam o movimento mais suave e usam mais a rede."); ui.put(sheet, new Space(this), 1, 8, 0, 0, 0, 0);
        for (int one : Viewing.PACES) option(sheet, one == pace ? "check" : "blank", pace(one), "", ui.ink, () -> { close(); pace = one; App.home.set("fps", String.valueOf(one)); Viewing on = viewing; if (on != null) on.limit = one; });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != PICK || result != RESULT_OK || data == null) return;
        List<Uri> all = Main.chosen(data);
        App.work(() -> App.gather(all), items -> { App.send(device, items); tell("Enviando. O andamento aparece em Envios.", false); }, e -> tell(why(e), true));
    }

    @SuppressWarnings("deprecation") @Override public void onBackPressed() {
        if (sheeted()) close(); else if (stage != null && stage.typing) board(false); else if (bar != null && bar.getVisibility() != View.VISIBLE) bars(true); else super.onBackPressed();
    }

    // ---- Teclado ----

    private void board(boolean open) {
        if (stage.typing == open) return;
        stage.typing = open; ((View) keys.getParent()).setVisibility(open ? View.VISIBLE : View.GONE);
        getSystemService(android.view.inputmethod.InputMethodManager.class).restartInput(stage);
        if (open) showKeys(stage); else { hideKeys(); release(); }
        ui.icon(board, "keyboard", open ? ui.good : ui.ink);
    }

    /** Ctrl, Alt e Shift ficam apertados até a próxima tecla. */
    private void hold(int code, boolean down) {
        Viewing on = viewing; if (on == null || down == held.contains(code)) return;
        if (down) held.add(code); else held.remove(code);
        on.key(code, down);
        TextView key = sticky.get(code); key.setBackground(ui.box(down ? ui.primary : ui.soft, 12, 0)); key.setTextColor(down ? ui.onPrimary : ui.ink); key.setSelected(down);
    }
    private void loosen() { for (Integer code : new ArrayList<>(held)) hold(code, false); }
    private void release() { loosen(); Viewing on = viewing; if (on != null) on.release(); }

    private void press(int code) { Viewing on = viewing; if (on == null || !control) return; on.press(code); loosen(); }

    private void type(CharSequence text) {
        Viewing on = viewing; if (on == null || !control || text.length() == 0) return;
        char first = Character.toUpperCase(text.charAt(0));
        // Um atalho, como Ctrl+C, precisa da tecla de verdade. Texto comum vai como letra pronta.
        if (!held.isEmpty() && text.length() == 1 && (first >= 'A' && first <= 'Z' || first >= '0' && first <= '9' || first == ' ')) press(first);
        else { loosen(); on.type(text); }
    }

    private static final Map<Integer, Integer> CODES = new HashMap<>();
    static {
        int[][] all = {{KeyEvent.KEYCODE_ENTER, 13}, {KeyEvent.KEYCODE_NUMPAD_ENTER, 13}, {KeyEvent.KEYCODE_DEL, 8}, {KeyEvent.KEYCODE_FORWARD_DEL, 46}, {KeyEvent.KEYCODE_TAB, 9}, {KeyEvent.KEYCODE_ESCAPE, 27}, {KeyEvent.KEYCODE_SPACE, 32},
            {KeyEvent.KEYCODE_DPAD_LEFT, 37}, {KeyEvent.KEYCODE_DPAD_UP, 38}, {KeyEvent.KEYCODE_DPAD_RIGHT, 39}, {KeyEvent.KEYCODE_DPAD_DOWN, 40}, {KeyEvent.KEYCODE_PAGE_UP, 33}, {KeyEvent.KEYCODE_PAGE_DOWN, 34},
            {KeyEvent.KEYCODE_MOVE_END, 35}, {KeyEvent.KEYCODE_MOVE_HOME, 36}, {KeyEvent.KEYCODE_INSERT, 45}, {KeyEvent.KEYCODE_CAPS_LOCK, 20}, {KeyEvent.KEYCODE_SHIFT_LEFT, 0xA0}, {KeyEvent.KEYCODE_SHIFT_RIGHT, 0xA1},
            {KeyEvent.KEYCODE_CTRL_LEFT, 0xA2}, {KeyEvent.KEYCODE_CTRL_RIGHT, 0xA3}, {KeyEvent.KEYCODE_ALT_LEFT, 0xA4}, {KeyEvent.KEYCODE_ALT_RIGHT, 0xA5}, {KeyEvent.KEYCODE_META_LEFT, 0x5B}, {KeyEvent.KEYCODE_META_RIGHT, 0x5C}};
        for (int[] one : all) CODES.put(one[0], one[1]);
        for (int i = 0; i < 26; i++) CODES.put(KeyEvent.KEYCODE_A + i, 0x41 + i);
        for (int i = 0; i < 10; i++) CODES.put(KeyEvent.KEYCODE_0 + i, 0x30 + i);
        for (int i = 0; i < 12; i++) CODES.put(KeyEvent.KEYCODE_F1 + i, 0x70 + i);
    }

    private boolean key(KeyEvent e) {
        Viewing on = viewing; if (on == null || !control) return false;
        if (e.getAction() == KeyEvent.ACTION_MULTIPLE) { if (e.getCharacters() != null) type(e.getCharacters()); return true; }
        boolean down = e.getAction() == KeyEvent.ACTION_DOWN; int letter = e.getUnicodeChar();
        if (letter > 32 && !e.isCtrlPressed() && !e.isMetaPressed() && (letter & android.view.KeyCharacterMap.COMBINING_ACCENT) == 0) { if (down) type(new String(Character.toChars(letter))); return true; }
        Integer code = CODES.get(e.getKeyCode()); if (code == null) return false;
        on.key(code, down); if (!down) loosen();
        return true;
    }

    /** Um teclado de verdade, ligado ao celular ou ao emulador. */
    @Override public boolean dispatchKeyEvent(KeyEvent e) {
        if (control && !sheeted() && stage.isFocused() && e.getKeyCode() != KeyEvent.KEYCODE_BACK && key(e)) return true;
        return super.dispatchKeyEvent(e);
    }
}
