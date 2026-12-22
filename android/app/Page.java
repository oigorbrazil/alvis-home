package app.alvis.home;

import android.app.Activity;
import android.graphics.Color;
import android.os.Build;
import android.os.Bundle;
import android.view.*;
import android.view.accessibility.AccessibilityEvent;
import android.view.inputmethod.InputMethodManager;
import android.widget.*;

/** O que as duas telas do app têm em comum: as margens do sistema, as folhas que sobem e os avisos curtos. */
abstract class Page extends Activity {
    Ui ui; FrameLayout root;
    private FrameLayout shade; private View behind; private TextView note; private Runnable closed;
    private final Rect4 edges = new Rect4();
    private static final class Rect4 { int left, top, right, bottom; }

    abstract boolean night();
    /** Chamado quando as barras do sistema ou o teclado mudam de tamanho. */
    abstract void fit(int left, int top, int right, int bottom);

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        Window window = getWindow();
        window.setStatusBarColor(Color.TRANSPARENT); window.setNavigationBarColor(Color.TRANSPARENT);
        if (Build.VERSION.SDK_INT >= 29) window.setNavigationBarContrastEnforced(false);
        if (Build.VERSION.SDK_INT >= 28) window.getAttributes().layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        root = new FrameLayout(this);
        root.setOnApplyWindowInsetsListener((view, all) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets now = all.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                edges.left = now.left; edges.top = now.top; edges.right = now.right; edges.bottom = now.bottom;
            } else { edges.left = all.getSystemWindowInsetLeft(); edges.top = all.getSystemWindowInsetTop(); edges.right = all.getSystemWindowInsetRight(); edges.bottom = all.getSystemWindowInsetBottom(); }
            fit(edges.left, edges.top, edges.right, edges.bottom);
            if (shade != null) shade.setPadding(edges.left, edges.top, edges.right, edges.bottom);
            return all;
        });
        setContentView(root);
    }

    /** Conteúdo novo por baixo de tudo, com as cores de agora. */
    void place(View content, boolean lightBars) {
        root.removeAllViews(); shade = null; note = null; closed = null; behind = content;
        // Em algumas janelas o sistema não deixa o app desenhar atrás da barra de cima. A cor continua igual.
        getWindow().setBackgroundDrawable(new android.graphics.drawable.ColorDrawable(ui.pane));
        root.addView(content, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            int both = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            WindowInsetsController bars = root.getWindowInsetsController();
            if (bars != null) bars.setSystemBarsAppearance(lightBars ? both : 0, both); else root.post(() -> { if (root.getWindowInsetsController() != null) root.getWindowInsetsController().setSystemBarsAppearance(lightBars ? both : 0, both); });
        } else root.setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
            | (lightBars ? View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR : 0));
        fit(edges.left, edges.top, edges.right, edges.bottom);
    }

    // ---- Folhas ----

    boolean sheeted() { return shade != null; }

    /** Uma folha com título. Devolve a coluna onde entra o resto. */
    LinearLayout sheet(String icon, String title, String text) {
        close();
        FrameLayout dim = shade = new FrameLayout(this);
        dim.setBackgroundColor(0x80000000); dim.setPadding(edges.left, edges.top, edges.right, edges.bottom);
        dim.setOnClickListener(v -> close()); dim.setFocusable(false); dim.setContentDescription("Fechar");
        LinearLayout column = ui.column(); ui.pad(column, 22, 22);
        ScrollView card = new ScrollView(this); card.setBackground(ui.box(ui.popup, 22, ui.edge)); card.setClickable(true); card.setClipToOutline(true); card.setFillViewport(true);
        card.addView(column);
        boolean broad = getResources().getConfiguration().screenWidthDp >= 600;
        FrameLayout.LayoutParams at = new FrameLayout.LayoutParams(broad ? ui.dp(440) : Ui.FILL, Ui.WRAP, broad ? Gravity.CENTER : Gravity.BOTTOM);
        at.setMargins(ui.dp(10), ui.dp(24), ui.dp(10), ui.dp(10));
        dim.addView(card, at);
        LinearLayout head = ui.wide(column, ui.row(), 0);
        if (icon != null) ui.put(head, ui.icon(icon, ui.ink), 22, 22, 0, 0, 12, 0);
        TextView name = ui.rest(head, ui.heading(title, 19));
        if (!text.isEmpty()) ui.wide(column, ui.quiet(text, 14.5f), 10);
        behind.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
        root.addView(dim, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
        dim.setAlpha(0); dim.animate().alpha(1).setDuration(140); card.setTranslationY(ui.dp(24)); card.animate().translationY(0).setDuration(180);
        name.post(() -> name.sendAccessibilityEvent(AccessibilityEvent.TYPE_VIEW_FOCUSED));
        return column;
    }
    /** O que fazer se a folha for fechada sem resposta. */
    void onClose(Runnable action) { closed = action; }

    void close() {
        FrameLayout dim = shade; Runnable after = closed;
        if (dim == null) return;
        shade = null; closed = null; hideKeys();
        behind.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_AUTO);
        dim.animate().alpha(0).setDuration(120).withEndAction(() -> root.removeView(dim));
        if (after != null) after.run();
    }

    /** Uma linha tocável dentro de uma folha. */
    View option(LinearLayout sheet, String icon, String text, String about, int color, Runnable action) {
        LinearLayout line = ui.row(); ui.pad(line, 10, 8); line.setMinimumHeight(ui.dp(52));
        if (icon != null) ui.put(line, ui.icon(icon, color), 20, 20, 0, 0, 14, 0);
        LinearLayout words = ui.rest(line, ui.column());
        words.addView(ui.label(text, 15.5f, color, "Medium"));
        if (!about.isEmpty()) ui.wide(words, ui.quiet(about, 13), 3);
        ui.tap(line, 12, action);
        ui.put(sheet, line, Ui.FILL, Ui.WRAP, -10, 0, -10, 0);
        return line;
    }

    void confirm(String icon, String title, String text, String yes, boolean danger, Runnable action) {
        LinearLayout sheet = sheet(icon, title, text);
        TextView main = ui.button(yes, true, () -> { closed = null; close(); action.run(); });
        if (danger) main.setBackground(ui.box(ui.danger, 12, 0));
        ui.wide(sheet, main, 20);
        ui.wide(sheet, ui.button("Cancelar", false, this::close), 8);
    }

    void steps(LinearLayout sheet, String... all) {
        for (int i = 0; i < all.length; i++) {
            LinearLayout line = ui.wide(sheet, ui.row(), i == 0 ? 18 : 12); line.setGravity(Gravity.TOP);
            TextView number = ui.put(line, Ui.middle(ui.label(String.valueOf(i + 1), 13, ui.ink, "SemiBold")), 26, 26, 0, 0, 12, 0);
            number.setBackground(ui.box(ui.soft, 13, 0));
            TextView text = ui.rest(line, ui.plain(all[i], 15)); text.setPadding(0, ui.dp(4), 0, 0);
        }
    }

    /** A chave do outro PC mudou: só a pessoa sabe se foi ela que reinstalou. */
    void trusted(Device device, Runnable then) {
        if (App.home.trusts(device)) { then.run(); return; }
        confirm("shield", device.name + " está diferente", "A chave de segurança deste PC mudou desde a última vez. Isso acontece quando o Alvis Home é reinstalado lá. Se você não reinstalou, não continue: outra pessoa pode estar no lugar dele.",
            "Eu reinstalei, continuar", true, () -> { App.home.trust(device); then.run(); });
    }

    // ---- Avisos ----

    void hush() { if (note != null) root.removeView(note); note = null; }

    void tell(String text, boolean bad) {
        hush();
        TextView now = note = ui.label(text, 14.5f, bad ? 0xFFFFFFFF : ui.onPrimary, "Medium");
        now.setBackground(ui.box(bad ? 0xFFB3372F : ui.primary, 14, 0)); ui.pad(now, 18, 14); now.setMaxWidth(ui.dp(480));
        now.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE); now.setOnClickListener(v -> root.removeView(now));
        FrameLayout.LayoutParams at = new FrameLayout.LayoutParams(Ui.WRAP, Ui.WRAP, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        at.setMargins(ui.dp(16), 0, ui.dp(16), edges.bottom + ui.dp(84));
        root.addView(now, at);
        now.setAlpha(0); now.animate().alpha(1).setDuration(140);
        // Uma frase longa fica mais tempo.
        now.postDelayed(() -> { if (now == note) now.animate().alpha(0).setDuration(200).withEndAction(() -> root.removeView(now)); }, Math.max(3500, text.length() * 70L));
    }

    void showKeys(View on) { on.requestFocus(); on.postDelayed(() -> getSystemService(InputMethodManager.class).showSoftInput(on, 0), 120); }
    void hideKeys() { getSystemService(InputMethodManager.class).hideSoftInputFromWindow(root.getWindowToken(), 0); }
    static String why(Exception e) { return e instanceof java.io.IOException && e.getMessage() != null && !e.getMessage().isEmpty() ? e.getMessage() : "Algo deu errado. Tente de novo."; }
}
