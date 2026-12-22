package app.alvis.home;

import android.content.Context;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.graphics.*;
import android.graphics.drawable.*;
import android.os.Build;
import android.text.TextUtils;
import android.view.*;
import android.widget.*;
import java.util.HashMap;
import java.util.Locale;
import java.util.Map;

/** As cores e as peças do Alvis, com os mesmos valores de app/Theme.cs. */
final class Ui {
    static final int FILL = ViewGroup.LayoutParams.MATCH_PARENT, WRAP = ViewGroup.LayoutParams.WRAP_CONTENT;
    static final Locale BR = new Locale("pt", "BR");
    final Context context; final boolean dark; final float dense;
    final int pane, surface, input, soft, popup, edge, selection, ink, muted, primary, onPrimary, good, off, danger;
    private static final Map<String, Typeface> fonts = new HashMap<>();

    Ui(Context context, boolean dark) {
        this.context = context; this.dark = dark; dense = context.getResources().getDisplayMetrics().density;
        pane = dark ? 0xFF1F1F22 : 0xFFF5F5F4; surface = dark ? 0xFF18181A : 0xFFFFFFFF; input = dark ? 0xFF28282B : 0xFFFAFAF9; soft = dark ? 0xFF3D3D41 : 0xFFECECEA;
        popup = dark ? 0xFF1F1F22 : 0xFFFFFFFF; edge = dark ? 0xFF313135 : 0xFFE2E2DF; selection = dark ? 0xFF3D3D41 : 0xFFE3E3E0;
        ink = dark ? 0xFFF1F1EF : 0xFF1D1D1F; muted = dark ? 0xFFA9A9AC : 0xFF636366; primary = ink; onPrimary = dark ? 0xFF18181A : 0xFFFFFFFF;
        good = dark ? 0xFF8CBB8B : 0xFF4F7F52; off = dark ? 0xFF6B6B6E : 0xFF848484; danger = dark ? 0xFFF09A8E : 0xFFB3372F;
    }

    static boolean night(Context context, String mode) {
        return mode.equals("dark") || !mode.equals("light") && (context.getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES;
    }

    int dp(float size) { return Math.round(size * dense); }

    // ---- Texto ----

    private Typeface font(String weight) {
        return fonts.computeIfAbsent(weight, name -> Typeface.createFromAsset(context.getAssets(), "fonts/Inter-" + name + ".ttf"));
    }
    TextView label(CharSequence text, float size, int color, String weight) {
        TextView made = new TextView(context);
        made.setText(text); made.setTextSize(size); made.setTextColor(color); made.setTypeface(font(weight)); made.setLineSpacing(0, 1.12f); made.setIncludeFontPadding(false);
        return made;
    }
    TextView strong(CharSequence text, float size) { return label(text, size, ink, "SemiBold"); }
    TextView plain(CharSequence text, float size) { return label(text, size, ink, "Regular"); }
    TextView quiet(CharSequence text, float size) { return label(text, size, muted, "Regular"); }
    TextView heading(CharSequence text, float size) { TextView made = label(text, size, ink, "Bold"); if (Build.VERSION.SDK_INT >= 28) made.setAccessibilityHeading(true); return made; }
    static TextView one(TextView text) { text.setSingleLine(); text.setEllipsize(TextUtils.TruncateAt.END); return text; }
    static TextView middle(TextView text) { text.setGravity(Gravity.CENTER); return text; }

    EditText field(String hint, String text) {
        EditText made = new EditText(context);
        made.setHint(hint); made.setText(text); made.setTextSize(16); made.setTextColor(ink); made.setHintTextColor(muted); made.setTypeface(font("Regular"));
        made.setBackground(box(input, 12, edge)); made.setPadding(dp(14), 0, dp(14), 0); made.setMinimumHeight(dp(48)); made.setGravity(Gravity.CENTER_VERTICAL); made.setSingleLine();
        return made;
    }

    // ---- Formas ----

    GradientDrawable box(int color, float radius, int edge) {
        GradientDrawable made = new GradientDrawable();
        made.setColor(color); made.setCornerRadius(dp(radius)); if (edge != 0) made.setStroke(Math.max(1, dp(1)), edge);
        return made;
    }
    /** O toque e o foco do teclado aparecem sobre qualquer fundo. */
    <T extends View> T tap(T view, float radius, Runnable action) {
        GradientDrawable shape = box(0xFFFFFFFF, radius, 0);
        view.setForeground(new RippleDrawable(ColorStateList.valueOf(ink & 0xFFFFFF | 0x26000000), null, shape));
        view.setFocusable(true); view.setOnClickListener(v -> action.run());
        return view;
    }

    ImageView icon(String name, int color) {
        ImageView made = new ImageView(context);
        icon(made, name, color);
        return made;
    }
    void icon(ImageView at, String name, int color) {
        at.setImageResource(context.getResources().getIdentifier("ic_" + name.replace('-', '_'), "drawable", context.getPackageName()));
        at.setImageTintList(ColorStateList.valueOf(color));
    }
    ImageView iconButton(String name, String says, int color, Runnable action) {
        ImageView made = tap(icon(name, color), 24, action);
        made.setPadding(dp(13), dp(13), dp(13), dp(13)); made.setContentDescription(says); made.setTooltipText(says);
        return made;
    }

    TextView button(String text, boolean main, Runnable action) {
        TextView made = middle(label(text, 15, main ? onPrimary : ink, "SemiBold"));
        made.setBackground(box(main ? primary : soft, 12, 0)); made.setMinHeight(dp(48)); made.setPadding(dp(18), dp(12), dp(18), dp(12));
        made.setAccessibilityDelegate(new View.AccessibilityDelegate() {
            @Override public void onInitializeAccessibilityNodeInfo(View host, android.view.accessibility.AccessibilityNodeInfo info) { super.onInitializeAccessibilityNodeInfo(host, info); info.setClassName("android.widget.Button"); }
        });
        return tap(made, 12, action);
    }

    // ---- Arrumação ----

    LinearLayout column() { LinearLayout made = new LinearLayout(context); made.setOrientation(LinearLayout.VERTICAL); return made; }
    LinearLayout row() { LinearLayout made = new LinearLayout(context); made.setGravity(Gravity.CENTER_VERTICAL); return made; }
    /** Tamanhos em dp, ou FILL e WRAP. */
    <T extends View> T put(LinearLayout in, T view, float width, float height, float left, float top, float right, float bottom) {
        LinearLayout.LayoutParams at = new LinearLayout.LayoutParams(width < 0 ? (int) width : dp(width), height < 0 ? (int) height : dp(height));
        at.setMargins(dp(left), dp(top), dp(right), dp(bottom));
        in.addView(view, at);
        return view;
    }
    <T extends View> T wide(LinearLayout in, T view, float top) { return put(in, view, FILL, WRAP, 0, top, 0, 0); }
    /** Ocupa o que sobrar da linha. */
    <T extends View> T rest(LinearLayout in, T view) { LinearLayout.LayoutParams at = new LinearLayout.LayoutParams(0, WRAP, 1); in.addView(view, at); return view; }
    void pad(View view, float side, float top) { view.setPadding(dp(side), dp(top), dp(side), dp(top)); }

    View dot(int color) { View made = new View(context); GradientDrawable shape = new GradientDrawable(); shape.setShape(GradientDrawable.OVAL); shape.setColor(color); made.setBackground(shape); return made; }

    ProgressBar bar() {
        ProgressBar made = new ProgressBar(context, null, android.R.attr.progressBarStyleHorizontal);
        made.setMax(1000); made.setProgressTintList(ColorStateList.valueOf(ink)); made.setProgressBackgroundTintList(ColorStateList.valueOf(edge)); made.setIndeterminateTintList(ColorStateList.valueOf(ink));
        return made;
    }

    // ---- Palavras ----

    static String size(long bytes) {
        if (bytes < 1000) return bytes + " B";
        double value = bytes; int step = -1; String[] names = {"KB", "MB", "GB", "TB"};
        while (value >= 1000 && step < 3) { value /= 1000; step++; }
        return String.format(BR, value >= 100 || step == 0 ? "%.0f %s" : "%.1f %s", value, names[step]);
    }
    static String ago(long time) {
        long minutes = (System.currentTimeMillis() - time) / 60_000;
        return time == 0 ? "há muito tempo" : minutes < 1 ? "agora há pouco" : minutes < 60 ? "há " + minutes + " min" : minutes < 1440 ? "há " + minutes / 60 + " h" : minutes < 2880 ? "ontem" : "há " + minutes / 1440 + " dias";
    }
}
