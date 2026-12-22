package app.alvis.home;

import android.content.*;
import android.content.res.Configuration;
import android.graphics.*;
import android.net.Uri;
import android.os.*;
import android.text.InputType;
import android.view.*;
import android.view.inputmethod.EditorInfo;
import android.widget.*;
import java.util.*;
import java.util.concurrent.ConcurrentHashMap;
import org.json.JSONObject;

/** A entrada na conta, o painel dos aparelhos, os envios e os ajustes. */
public class Main extends Page {
    private static final int PICK = 1;
    private static final String DEVICES = "devices", SENDS = "transfer", SETTINGS = "gear";
    private static final String[][] PAGES = {{DEVICES, "Aparelhos"}, {SENDS, "Envios"}, {SETTINGS, "Ajustes"}};

    String route = DEVICES; private String tab = "Todos", query = "", shown = "", picking = "";
    private boolean broad;
    private LinearLayout shell, dock; private FrameLayout body; private ScrollView scroll;
    /** O que muda durante um envio, sem refazer a página. */
    private final List<Runnable> live = new ArrayList<>();
    private final Set<Transfer> told = Collections.newSetFromMap(new IdentityHashMap<>());
    private final Runnable watch = this::draw;
    private List<Uri> incoming; private Runnable targets;
    private static final Map<String, Bitmap> pictures = new ConcurrentHashMap<>();

    private String step = "ways"; private Account.Entry entry; private List<String> offers; private String mail = "", problem = "";

    @Override boolean night() { return Ui.night(this, App.home.setting("theme", "system")); }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        if (state != null) { route = state.getString("route", DEVICES); picking = state.getString("picking", ""); }
        for (Transfer one : App.home.transfers()) if (!one.active()) told.add(one);
        build();
        if (state == null) take(getIntent());
    }
    @Override protected void onSaveInstanceState(Bundle state) { super.onSaveInstanceState(state); state.putString("route", route); state.putString("picking", picking); }
    @Override protected void onStart() { super.onStart(); App.watch(watch); draw(); }
    @Override protected void onStop() { super.onStop(); App.forget(watch); }
    @Override protected void onDestroy() { super.onDestroy(); if (entry != null && isFinishing()) entry.close(); }
    @Override protected void onNewIntent(Intent intent) { super.onNewIntent(intent); take(intent); }
    @Override public void onConfigurationChanged(Configuration now) { super.onConfigurationChanged(now); build(); }

    // ---- Estrutura ----

    void build() {
        ui = new Ui(this, night()); broad = getResources().getConfiguration().screenWidthDp >= 700;
        shell = broad ? ui.row() : ui.column(); shell.setBackgroundColor(ui.pane); shell.setGravity(Gravity.TOP);
        body = new FrameLayout(this); dock = null;
        place(shell, !ui.dark);
        targets = null; shown = "";
        draw();
    }

    @Override void fit(int left, int top, int right, int bottom) { if (shell != null) shell.setPadding(left, top, right, bottom); }

    private boolean inside() { return App.home.state() != Home.State.OUT; }

    private void frame() {
        shell.removeAllViews(); dock = null;
        if (!inside()) { shell.addView(body, new LinearLayout.LayoutParams(Ui.FILL, Ui.FILL)); return; }
        dock = broad ? ui.column() : ui.row();
        dock.setGravity(broad ? Gravity.CENTER_HORIZONTAL : Gravity.CENTER);
        if (broad) {
            ui.pad(dock, 0, 10); dock.addView(brand(), new LinearLayout.LayoutParams(ui.dp(30), ui.dp(48)));
            shell.addView(dock, new LinearLayout.LayoutParams(ui.dp(76), Ui.FILL)); shell.addView(body, new LinearLayout.LayoutParams(0, Ui.FILL, 1));
        } else {
            shell.addView(body, new LinearLayout.LayoutParams(Ui.FILL, 0, 1));
            View line = new View(this); line.setBackgroundColor(ui.edge); shell.addView(line, new LinearLayout.LayoutParams(Ui.FILL, Math.max(1, ui.dp(1))));
            ui.pad(dock, 8, 6); shell.addView(dock, new LinearLayout.LayoutParams(Ui.FILL, Ui.WRAP));
        }
        for (String[] page : PAGES) {
            boolean here = page[0].equals(route);
            LinearLayout item = ui.column(); item.setGravity(Gravity.CENTER); ui.pad(item, 4, 7);
            item.addView(ui.icon(page[0], here ? ui.ink : ui.muted), new LinearLayout.LayoutParams(ui.dp(22), ui.dp(22)));
            TextView name = Ui.one(ui.label(page[1], 11.5f, here ? ui.ink : ui.muted, here ? "SemiBold" : "Medium")); name.setIncludeFontPadding(true);
            ui.put(item, name, Ui.WRAP, Ui.WRAP, 0, 3, 0, 0);
            if (here) item.setBackground(ui.box(ui.selection, 14, 0));
            item.setSelected(here); item.setContentDescription(page[1]);
            ui.tap(item, 14, () -> go(page[0]));
            item.setMinimumHeight(ui.dp(54));
            if (broad) ui.put(dock, item, 68, Ui.WRAP, 0, 6, 0, 0);
            else { LinearLayout.LayoutParams at = new LinearLayout.LayoutParams(0, Ui.WRAP, 1); at.setMargins(ui.dp(3), 0, ui.dp(3), 0); dock.addView(item, at); }
        }
    }

    /** O traço claro do ícone vira um desenho da cor do texto, como o Alvis faz com a mesma imagem. */
    ImageView brand() {
        ImageView made = new ImageView(this) {
            @Override protected void onSizeChanged(int w, int h, int ow, int oh) {
                float to = Math.min(w, h) / .68f, one = to / getDrawable().getIntrinsicWidth(); Matrix fit = new Matrix(); fit.setScale(one, one); fit.postTranslate(w / 2f - to * .484f, h / 2f - to * .49f); setImageMatrix(fit);
            }
        };
        made.setImageResource(getResources().getIdentifier("alvis_launcher", "drawable", getPackageName())); made.setScaleType(ImageView.ScaleType.MATRIX);
        float gain = 255f / (248 - 16);
        made.setColorFilter(new ColorMatrixColorFilter(new float[] {0, 0, 0, 0, Color.red(ui.ink), 0, 0, 0, 0, Color.green(ui.ink), 0, 0, 0, 0, Color.blue(ui.ink), gain, 0, 0, 0, -16 * gain}));
        return made;
    }

    void go(String page) { boolean same = page.equals(route); route = page; if (same) { if (scroll != null) scroll.smoothScrollTo(0, 0); return; } shown = ""; hideKeys(); draw(); }

    /** Refaz a página só quando o que ela mostra mudou. */
    void draw() {
        if (ui == null || body == null) return;
        for (Transfer one : App.home.transfers()) if (!one.active() && told.add(one)) finished(one);
        String now = what();
        if (now.equals(shown)) { for (Runnable one : live) one.run(); }
        else {
            boolean same = shown.startsWith(route + "|") && now.startsWith(route + "|"); int at = same && scroll != null ? scroll.getScrollY() : 0;
            View focus = getCurrentFocus(); boolean typing = focus instanceof EditText && same;
            // Trocar a página tiraria o teclado de quem está escrevendo na busca.
            if (typing && !route.equals(DEVICES)) return;
            shown = now; live.clear(); body.removeAllViews(); frame();
            View page = !inside() ? login() : App.home.state() == Home.State.REMOVED ? removed() : route.equals(SENDS) ? sends() : route.equals(SETTINGS) ? settings() : panel();
            body.addView(page, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
            if (at > 0) { ScrollView made = scroll; made.post(() -> made.scrollTo(0, at)); }
        }
        if (targets != null) targets.run();
        if (incoming != null && targets == null && !sheeted() && App.home.state() != Home.State.OUT) choose();
    }

    private String what() {
        Home home = App.home; StringBuilder all = new StringBuilder(route).append('|').append(home.state()).append('|').append(home.problem()).append('|').append(home.name());
        if (!inside()) return "login|" + step + "|" + offers + "|" + problem;
        if (route.equals(SETTINGS)) return all.append(home.setting("theme", "")).toString();
        if (route.equals(SENDS)) { for (Transfer one : home.transfers()) all.append('|').append(System.identityHashCode(one)).append(one.active()); return all.append(home.history().size()).toString(); }
        all.append('|').append(tab).append('|').append(query);
        for (Device one : home.devices()) all.append('|').append(one.id).append(one.name).append(home.online(one)).append(home.starred(one)).append(App.vault.pictured(one.id)).append(carrying(one) != null).append(home.online(one) ? "" : Ui.ago(one.seen));
        return all.toString();
    }

    private LinearLayout scrolled(View[] page) {
        ScrollView made = scroll = new ScrollView(this); made.setBackgroundColor(ui.surface); made.setFillViewport(true); made.setClipToPadding(false);
        FrameLayout center = new FrameLayout(this); LinearLayout column = ui.column(); ui.pad(column, broad ? 28 : 16, broad ? 24 : 16);
        int wide = getResources().getConfiguration().screenWidthDp - (broad ? 76 : 0);
        center.addView(column, new FrameLayout.LayoutParams(wide > 1100 ? ui.dp(1100) : Ui.FILL, Ui.WRAP, Gravity.CENTER_HORIZONTAL)); made.addView(center);
        page[0] = made;
        return column;
    }

    private void title(LinearLayout in, String title, View action) {
        LinearLayout line = ui.wide(in, ui.row(), 0); line.setMinimumHeight(ui.dp(44));
        ui.rest(line, ui.heading(title, 24)); if (action != null) line.addView(action);
    }

    // ---- Painel ----

    static Transfer carrying(Device device) { for (Transfer one : App.home.transfers()) if (one.active() && one.device.id.equals(device.id)) return one; return null; }

    private View panel() {
        Home home = App.home; View[] page = new View[1]; LinearLayout in = scrolled(page);
        List<Device> all = home.devices(); Collections.sort(all, Comparator.comparing((Device one) -> !home.starred(one)).thenComparing(one -> !home.online(one)).thenComparing(one -> one.name, java.text.Collator.getInstance(Ui.BR)));

        LinearLayout here = ui.wide(in, ui.row(), 0); here.setBackground(ui.box(ui.pane, 18, ui.edge)); ui.pad(here, 14, 14);
        ImageView tile = ui.put(here, ui.icon("phone", ui.ink), 48, 48, 0, 0, 14, 0); tile.setBackground(ui.box(ui.soft, 14, 0)); int gap = ui.dp(13); tile.setPadding(gap, gap, gap, gap);
        LinearLayout words = ui.rest(here, ui.column());
        words.addView(ui.quiet("Este celular", 13)); ui.wide(words, Ui.one(ui.strong(home.name(), 18)), 3);
        boolean on = home.state() == Home.State.ONLINE;
        LinearLayout line = ui.wide(words, ui.row(), 5); ui.put(line, ui.dot(on ? ui.good : ui.off), 8, 8, 0, 0, 8, 0);
        ui.rest(line, ui.quiet(on ? "Conectado à sua casa" : home.state() == Home.State.OFFLINE ? home.problem() : "Conectando…", 13.5f));
        if (home.state() == Home.State.OFFLINE) ui.put(here, ui.iconButton("refresh", "Tentar de novo", ui.muted, this::again), 48, 48, 0, 0, 0, 0);

        if (all.size() > 5 || !query.isEmpty()) {
            EditText find = ui.field("Buscar aparelho", query); find.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS); find.setImeOptions(EditorInfo.IME_ACTION_SEARCH);
            ui.wide(in, find, 14);
            LinearLayout list = ui.wide(in, ui.column(), 0);
            find.addTextChangedListener(new android.text.TextWatcher() {
                @Override public void beforeTextChanged(CharSequence s, int a, int b, int c) { }
                @Override public void onTextChanged(CharSequence s, int a, int b, int c) { }
                @Override public void afterTextChanged(android.text.Editable text) { query = text.toString(); live.clear(); list.removeAllViews(); shelf(list, all); shown = what(); }
            });
            shelf(list, all);
        } else shelf(ui.wide(in, ui.column(), 0), all);
        return page[0];
    }

    private void again() { App.work(() -> { App.home.refresh(); return true; }, done -> { }, e -> { }); }

    private void shelf(LinearLayout in, List<Device> all) {
        Home home = App.home;
        if (all.isEmpty()) {
            boolean ready = home.state() == Home.State.ONLINE;
            blank(in, "devices", ready ? "A casa ainda está vazia" : "Procurando seus aparelhos", ready ? "Abra o Alvis Home em um PC com a mesma conta. Ele aparece aqui na hora." : "A lista aparece assim que o celular se conectar.",
                ready ? ui.button("Como adicionar um PC", true, this::adding) : null);
            return;
        }
        List<Device> stars = new ArrayList<>(), recent = new ArrayList<>();
        for (Device one : all) { if (home.starred(one)) stars.add(one); if (home.used(one) > 0) recent.add(one); }
        recent.sort((a, b) -> Long.compare(home.used(b), home.used(a)));
        HorizontalScrollView strip = ui.put(in, new HorizontalScrollView(this), Ui.FILL, Ui.WRAP, 0, 16, 0, 0); strip.setHorizontalScrollBarEnabled(false);
        LinearLayout tabs = ui.row(); strip.addView(tabs);
        Object[][] kinds = {{"Todos", all}, {"Favoritos", stars}, {"Recentes", recent}};
        List<Device> chosen = all;
        for (Object[] kind : kinds) {
            List<?> found = (List<?>) kind[1]; boolean mine = kind[0].equals(tab);
            LinearLayout chip = ui.put(tabs, ui.row(), Ui.WRAP, 44, 0, 0, 4, 0); ui.pad(chip, 14, 0);
            chip.addView(ui.label((String) kind[0], 15, mine ? ui.ink : ui.muted, mine ? "SemiBold" : "Medium")); ui.put(chip, ui.label(String.valueOf(found.size()), 13, ui.muted, "Regular"), Ui.WRAP, Ui.WRAP, 7, 0, 0, 0);
            if (mine) { chip.setBackground(ui.box(ui.selection, 12, 0)); chosen = new ArrayList<>(); for (Object one : found) chosen.add((Device) one); }
            chip.setSelected(mine); ui.tap(chip, 12, () -> { tab = (String) kind[0]; draw(); });
        }
        String want = plain(query); if (!want.isEmpty()) { chosen = new ArrayList<>(chosen); chosen.removeIf(one -> !plain(one.name).contains(want)); }
        if (chosen.isEmpty()) {
            if (!want.isEmpty()) blank(in, "search", "Nenhum aparelho com esse nome", "Confira a busca ou veja a lista completa.", null);
            else if (tab.equals("Favoritos")) blank(in, "star", "Nenhum favorito ainda", "Toque nos três pontos de um aparelho para pôr nos favoritos.", null);
            else blank(in, "clock", "Nada usado ainda", "Os aparelhos que você abrir ficam aqui, do mais recente para o mais antigo.", null);
            return;
        }
        int room = Math.min(1100, getResources().getConfiguration().screenWidthDp - (broad ? 76 : 0)) - (broad ? 56 : 32), across = Math.max(room < 300 ? 1 : 2, room / 250);
        LinearLayout line = null;
        for (int i = 0; i < chosen.size(); i++) {
            if (i % across == 0) { line = ui.wide(in, ui.row(), 12); line.setGravity(Gravity.TOP); }
            LinearLayout.LayoutParams at = new LinearLayout.LayoutParams(0, Ui.FILL, 1); if (i % across > 0) at.leftMargin = ui.dp(12);
            line.addView(card(chosen.get(i)), at);
        }
        for (int i = chosen.size(); i % across != 0; i++) { LinearLayout.LayoutParams at = new LinearLayout.LayoutParams(0, Ui.FILL, 1); at.leftMargin = ui.dp(12); line.addView(new Space(this), at); }
    }

    private static String plain(String text) { return java.text.Normalizer.normalize(text.trim().toLowerCase(Locale.ROOT), java.text.Normalizer.Form.NFD).replaceAll("\\p{M}", ""); }

    private void blank(LinearLayout in, String icon, String title, String text, View action) {
        LinearLayout made = ui.wide(in, ui.column(), 56); made.setGravity(Gravity.CENTER_HORIZONTAL);
        ui.put(made, ui.icon(icon, ui.muted), 34, 34, 0, 0, 0, 14); made.addView(Ui.middle(ui.strong(title, 17)));
        TextView about = Ui.middle(ui.quiet(text, 14.5f)); about.setMaxWidth(ui.dp(320)); ui.put(made, about, Ui.WRAP, Ui.WRAP, 0, 7, 0, 0);
        if (action != null) ui.put(made, action, Ui.WRAP, Ui.WRAP, 0, 18, 0, 0);
    }

    private View card(Device device) {
        Home home = App.home; boolean online = home.online(device), pc = device.kind == Device.Kind.PC;
        LinearLayout card = ui.column(); card.setBackground(ui.box(ui.pane, 18, ui.edge)); int in = ui.dp(6); card.setPadding(in, in, in, in);
        FrameLayout face = new FrameLayout(this) {
            @Override protected void onMeasure(int width, int height) { super.onMeasure(width, MeasureSpec.makeMeasureSpec(MeasureSpec.getSize(width) * 9 / 16, MeasureSpec.EXACTLY)); }
        };
        face.setBackground(ui.box(ui.input, 13, 0)); face.setClipToOutline(true); face.setAlpha(online ? 1 : .55f);
        ImageView glyph = ui.icon(device.kind == Device.Kind.PHONE ? "phone" : "monitor", ui.muted); face.addView(glyph, new FrameLayout.LayoutParams(ui.dp(38), ui.dp(38), Gravity.CENTER));
        ImageView image = new ImageView(this); image.setScaleType(ImageView.ScaleType.CENTER_CROP); face.addView(image, new FrameLayout.LayoutParams(Ui.FILL, Ui.FILL));
        picture(device, image);
        FrameLayout top = new FrameLayout(this); top.addView(face, new FrameLayout.LayoutParams(Ui.FILL, Ui.WRAP)); card.addView(top, new LinearLayout.LayoutParams(Ui.FILL, Ui.WRAP));

        LinearLayout foot = ui.wide(card, ui.row(), 10); foot.setPadding(ui.dp(8), 0, ui.dp(8), ui.dp(6));
        LinearLayout words = ui.rest(foot, ui.column());
        LinearLayout first = ui.row(); words.addView(first);
        ui.put(first, ui.dot(online ? ui.good : ui.off), 8, 8, 0, 0, 7, 0); TextView name = Ui.one(ui.strong(device.name, 15)); first.addView(name, new LinearLayout.LayoutParams(0, Ui.WRAP, 1));
        if (home.starred(device)) ui.put(first, ui.icon("star_on", ui.ink), 14, 14, 5, 0, 0, 0);
        TextView about = ui.quiet("", 12.5f); about.setMaxLines(2); ui.wide(words, about, 4);
        // Em cima da imagem, para o nome ter a largura toda.
        FrameLayout.LayoutParams corner = new FrameLayout.LayoutParams(ui.dp(48), ui.dp(48), Gravity.TOP | Gravity.END);
        ImageView more = ui.iconButton("more", "Mais ações de " + device.name, ui.ink, () -> menu(device));
        more.setBackground(new android.graphics.drawable.InsetDrawable(ui.box(ui.pane, 16, ui.edge), ui.dp(8))); more.setPadding(ui.dp(15), ui.dp(15), ui.dp(15), ui.dp(15)); top.addView(more, corner);
        ProgressBar bar = ui.put(card, ui.bar(), Ui.FILL, 4, 8, 4, 8, 6);
        Runnable now = () -> {
            Transfer one = carrying(device);
            bar.setVisibility(one != null && one.state == Transfer.State.RUNNING ? View.VISIBLE : View.GONE);
            if (one != null && one.total > 0) bar.setProgress((int) (one.moved * 1000 / one.total));
            about.setText(one != null ? one.state == Transfer.State.CONNECTING ? one.step : "Enviando " + Ui.size(one.moved) + " de " + Ui.size(one.total)
                : device.kind == Device.Kind.ALVIS ? "Instale o Alvis Home para usar" : !pc ? "Celular" : online ? "Disponível" : "Visto " + Ui.ago(device.seen));
        };
        now.run(); live.add(now);
        ui.tap(card, 18, () -> open(device));
        card.setContentDescription(device.name + ". " + about.getText() + (pc ? ". Ver tela" : ""));
        return card;
    }

    /** A última imagem vista. Abrir a cifra leva um instante, então ela chega depois do cartão. */
    private void picture(Device device, ImageView at) {
        long made = App.vault.pictured(device.id); String key = device.id + made;
        if (made == 0) return;
        Bitmap kept = pictures.get(key);
        if (kept != null) { at.setImageBitmap(kept); return; }
        App.work(() -> { byte[] jpeg = App.vault.picture(device.id); return jpeg == null ? null : BitmapFactory.decodeByteArray(jpeg, 0, jpeg.length); },
            found -> { if (found == null) return; pictures.keySet().removeIf(old -> old.startsWith(device.id)); pictures.put(key, found); at.setImageBitmap(found); }, e -> { });
    }

    void menu(Device device) {
        Home home = App.home; boolean starred = home.starred(device);
        LinearLayout sheet = sheet(device.kind == Device.Kind.PHONE ? "phone" : "monitor", device.name, "");
        ui.put(sheet, new Space(this), 1, 8, 0, 0, 0, 0);
        if (device.kind == Device.Kind.PC) {
            option(sheet, "monitor", "Ver tela", "", ui.ink, () -> { close(); open(device); });
            option(sheet, "send", "Enviar arquivos…", "", ui.ink, () -> { close(); pick(device); });
        } else option(sheet, "monitor", device.kind == Device.Kind.ALVIS ? "Como usar este PC" : "Como ver este celular", "", ui.ink, () -> open(device));
        option(sheet, starred ? "star_on" : "star", starred ? "Tirar dos favoritos" : "Pôr nos favoritos", "", ui.ink, () -> { close(); home.star(device, !starred); });
        if (device.home) option(sheet, "trash", "Tirar da conta…", "", ui.danger, () -> confirm("trash", "Tirar " + device.name + " da conta?",
            device.name + " sai da lista em todos os seus aparelhos. Para voltar, é preciso conectar de novo lá.", "Tirar da conta", true,
            () -> App.work(() -> { home.forget(device); App.vault.clear(device.id); return true; }, done -> tell(device.name + " saiu da conta.", false), e -> tell(why(e), true))));
    }

    void open(Device device) {
        if (device.kind == Device.Kind.PC) { startActivity(new Intent(this, Viewer.class).putExtra("device", device.id)); return; }
        LinearLayout sheet;
        if (device.kind == Device.Kind.ALVIS) {
            sheet = sheet("monitor", "Usar " + device.name, "Este PC tem o Alvis, mas ainda não o Alvis Home.");
            steps(sheet, "Copie o Alvis Home para " + device.name + ". No outro PC, ele está em Adicionar aparelho.", "Abra o programa lá e entre com a mesma conta.", "Volte aqui e toque em " + device.name + ".");
        } else sheet = sheet("phone", device.name, "A tela de um celular aparece no Alvis Home do Windows. Daqui você abre a tela dos PCs e envia arquivos para eles.");
        ui.wide(sheet, ui.button("Entendi", true, this::close), 22);
    }

    private void adding() {
        LinearLayout sheet = sheet("monitor", "Adicionar um PC", "");
        steps(sheet, "Abra o Alvis Home no PC.", "Entre com a mesma conta: " + App.home.account.email() + ".", "O PC aparece aqui. Na primeira vez, ele pergunta se pode mostrar a tela.");
        ui.wide(sheet, ui.button("Entendi", true, this::close), 22);
    }

    // ---- Enviar ----

    private void pick(Device device) {
        trusted(device, () -> {
            picking = device.id;
            try { startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true), PICK); }
            catch (ActivityNotFoundException e) { tell("Este celular não tem um app para escolher arquivos.", true); }
        });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        Device device = App.device(picking);
        if (request != PICK || result != RESULT_OK || data == null) return;
        if (device == null) { tell("Este PC saiu da conta.", true); return; }
        send(device, chosen(data));
    }

    static List<Uri> chosen(Intent data) {
        List<Uri> all = new ArrayList<>(); ClipData many = data.getClipData();
        for (int i = 0; many != null && i < many.getItemCount(); i++) if (many.getItemAt(i).getUri() != null) all.add(many.getItemAt(i).getUri());
        if (all.isEmpty() && data.getData() != null) all.add(data.getData());
        return all;
    }

    private void send(Device device, List<Uri> uris) {
        // Só para mostrar o andamento fora do app. O envio funciona mesmo sem a permissão.
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission("android.permission.POST_NOTIFICATIONS") != android.content.pm.PackageManager.PERMISSION_GRANTED && App.home.setting("asked", "").isEmpty()) {
            App.home.set("asked", "1"); requestPermissions(new String[] {"android.permission.POST_NOTIFICATIONS"}, 0);
        }
        App.work(() -> App.gather(uris), items -> { App.send(device, items); if (!isFinishing()) tell(items.size() == 1 ? "Enviando 1 arquivo para " + device.name + "." : "Enviando " + items.size() + " arquivos para " + device.name + ".", false); }, e -> tell(why(e), true));
    }

    private void finished(Transfer one) {
        if (one.state == Transfer.State.DONE) tell(one.did("enviado", "enviados") + " para " + one.device.name + ".", false);
        else if (one.state == Transfer.State.FAILED) tell(one.error, true);
    }

    /** Outro app compartilhou arquivos com o Alvis Home. */
    private void take(Intent from) {
        String action = from == null ? null : from.getAction();
        if (!Intent.ACTION_SEND.equals(action) && !Intent.ACTION_SEND_MULTIPLE.equals(action)) return;
        List<Uri> all = chosen(from);
        if (all.isEmpty() && from.getExtras() != null) {
            Object found = from.getExtras().get(Intent.EXTRA_STREAM);
            for (Object one : found instanceof List ? (List<?>) found : Collections.singletonList(found)) if (one instanceof Uri) all.add((Uri) one);
        }
        setIntent(new Intent(this, Main.class));
        if (all.isEmpty()) { tell("O outro app não mandou nenhum arquivo. Texto e links ainda não são enviados.", true); return; }
        incoming = all;
        if (App.home.state() == Home.State.OUT) tell("Entre na sua conta para enviar.", false);
        draw();
    }

    private void choose() {
        LinearLayout sheet = sheet("send", incoming.size() == 1 ? "Enviar 1 arquivo" : "Enviar " + incoming.size() + " arquivos", "Escolha o PC que vai receber.");
        LinearLayout list = ui.wide(sheet, ui.column(), 12); String[] before = {""};
        targets = () -> {
            StringBuilder now = new StringBuilder(); List<Device> pcs = App.home.devices(); pcs.removeIf(one -> one.kind != Device.Kind.PC);
            pcs.sort((a, b) -> App.home.online(a) != App.home.online(b) ? App.home.online(a) ? -1 : 1 : Long.compare(App.home.used(b), App.home.used(a)));
            for (Device one : pcs) now.append(one.id).append(App.home.online(one));
            now.append(App.home.state());
            if (before[0].contentEquals(now)) return;
            before[0] = now.toString(); list.removeAllViews();
            if (pcs.isEmpty()) list.addView(ui.quiet(App.home.state() == Home.State.ONLINE ? "Nenhum PC da conta tem o Alvis Home ainda." : "Procurando seus aparelhos…", 14.5f));
            for (Device one : pcs) option(list, "monitor", one.name, App.home.online(one) ? "Disponível" : "Visto " + Ui.ago(one.seen), ui.ink, () -> { List<Uri> files = incoming; close(); trusted(one, () -> send(one, files)); });
        };
        onClose(() -> { incoming = null; targets = null; });
        targets.run();
        ui.wide(sheet, ui.button("Cancelar", false, this::close), 14);
    }

    // ---- Envios ----

    private View sends() {
        Home home = App.home; View[] page = new View[1]; LinearLayout in = scrolled(page);
        List<JSONObject> old = home.history(); boolean any = false;
        TextView clear = old.isEmpty() ? null : ui.button("Limpar", false, () -> confirm("trash", "Limpar os envios?", "A lista é apagada deste celular. Os arquivos continuam nos PCs.", "Limpar", false, () -> { home.forgetHistory(); shown = ""; draw(); }));
        title(in, "Envios", clear);
        LinearLayout list = ui.wide(in, ui.column(), 12);
        for (Transfer one : home.transfers()) if (one.active()) {
            any = true;
            LinearLayout line = item(list, "send", one.title); LinearLayout words = (LinearLayout) line.getChildAt(1);
            TextView about = ui.quiet("", 13); ui.wide(words, about, 4); ProgressBar bar = ui.put(words, ui.bar(), Ui.FILL, 4, 0, 9, 0, 2);
            ui.put(line, ui.iconButton("close", "Cancelar o envio de " + one.title, ui.muted, () -> { one.stop.ask(); tell("Cancelando…", false); }), 48, 48, 4, 0, 0, 0);
            Runnable now = () -> {
                bar.setIndeterminate(one.state == Transfer.State.CONNECTING); if (one.total > 0) bar.setProgress((int) (one.moved * 1000 / one.total));
                double speed = one.speed(); long left = speed > 0 ? (long) ((one.total - one.moved) / speed) : 0;
                about.setText(one.state == Transfer.State.CONNECTING ? one.step : Ui.size(one.moved) + " de " + Ui.size(one.total) + " para " + one.device.name + (speed > 0 ? " · " + Ui.size((long) speed) + "/s" + (left > 1 ? " · falta" + (left < 60 ? "m " + left + " s" : left < 120 ? " 1 min" : "m " + left / 60 + " min") : "") : ""));
            };
            now.run(); live.add(now);
        }
        for (JSONObject one : old) {
            any = true; boolean good = Json.flag(one, "good");
            LinearLayout line = item(list, good ? "check" : "close", Json.text(one, "title")); LinearLayout words = (LinearLayout) line.getChildAt(1);
            String text = good ? "Enviado para " + Json.text(one, "device") + " · " + Ui.size((long) Json.number(one, "size")) : "Para " + Json.text(one, "device") + " · " + Json.text(one, "text");
            ui.wide(words, ui.quiet(text + " · " + Ui.ago((long) Json.number(one, "at")), 13), 4);
        }
        if (!any) blank(in, "send", "Nada enviado ainda", "Toque nos três pontos de um PC, ou use Compartilhar em outro app e escolha o Alvis Home.", null);
        return page[0];
    }

    private LinearLayout item(LinearLayout in, String icon, String title) {
        LinearLayout line = ui.wide(in, ui.row(), 8); line.setBackground(ui.box(ui.pane, 16, ui.edge)); line.setPadding(ui.dp(14), ui.dp(12), ui.dp(6), ui.dp(12)); line.setMinimumHeight(ui.dp(64));
        ui.put(line, ui.icon(icon, ui.muted), 20, 20, 0, 0, 14, 0); LinearLayout words = ui.rest(line, ui.column()); words.addView(Ui.one(ui.strong(title, 15)));
        return line;
    }

    // ---- Ajustes ----

    private View settings() {
        Home home = App.home; View[] page = new View[1]; LinearLayout in = scrolled(page); title(in, "Ajustes", null);
        String theme = home.setting("theme", "system");
        LinearLayout one = section(in, "Este celular");
        option(one, "phone", "Nome", home.name(), ui.ink, this::rename);
        option(one, "palette", "Aparência", theme.equals("light") ? "Clara" : theme.equals("dark") ? "Escura" : "Igual à do celular", ui.ink, this::theme);
        LinearLayout two = section(in, "Conta Alvis");
        LinearLayout who = ui.row(); ui.pad(who, 10, 12); ui.put(who, ui.icon("user", ui.ink), 20, 20, 0, 0, 14, 0); ui.rest(who, ui.plain(home.account.email(), 15.5f)); ui.put(two, who, Ui.FILL, Ui.WRAP, -10, 0, -10, 0);
        option(two, "power", "Sair da conta neste celular", "", ui.danger, () -> confirm("power", "Sair da conta?", "Este celular sai da sua casa. Os PCs continuam conectados, e o app Alvis neste celular também.", "Sair", true,
            () -> App.work(() -> { home.leave(); App.vault.clear(); return true; }, done -> { step = "ways"; route = DEVICES; pictures.clear(); shown = ""; draw(); }, e -> tell(why(e), true))));
        LinearLayout three = section(in, "Sobre");
        option(three, "shield", "Como a sua casa é protegida", "", ui.ink, () -> { ui.wide(sheet("shield", "Como a sua casa é protegida",
            "A imagem e os arquivos vão cifrados de um aparelho ao outro. O serviço da conta só apresenta os dois e não consegue abrir o conteúdo.\n\nCada PC pergunta antes de se mostrar pela primeira vez. Enquanto você vê a tela, um aviso fica visível lá, com o botão Parar."), ui.button("Entendi", true, this::close), 20); });
        option(three, "file", "Licenças", "", ui.ink, this::licenses);
        String version = ""; try { version = getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (Exception ignored) { }
        ui.wide(in, Ui.middle(ui.quiet("Alvis Home " + version, 13)), 22);
        return page[0];
    }

    private LinearLayout section(LinearLayout in, String title) {
        ui.wide(in, ui.label(title, 13, ui.muted, "SemiBold"), 18);
        LinearLayout box = ui.wide(in, ui.column(), 8); box.setBackground(ui.box(ui.pane, 16, ui.edge)); ui.pad(box, 16, 6);
        return box;
    }

    private void rename() {
        LinearLayout sheet = sheet("phone", "Nome deste celular", "É assim que os PCs mostram este celular.");
        EditText field = ui.field("Nome", App.home.name()); field.setFilters(new android.text.InputFilter[] {new android.text.InputFilter.LengthFilter(60)}); ui.wide(sheet, field, 16); field.selectAll();
        Runnable save = () -> { String name = field.getText().toString().trim(); if (name.isEmpty()) { field.setError("Escreva um nome."); return; } close(); App.home.rename(name); };
        field.setImeOptions(EditorInfo.IME_ACTION_DONE); field.setOnEditorActionListener((v, id, e) -> { save.run(); return true; });
        ui.wide(sheet, ui.button("Salvar", true, save), 14); ui.wide(sheet, ui.button("Cancelar", false, this::close), 8); showKeys(field);
    }

    private void theme() {
        LinearLayout sheet = sheet("palette", "Aparência", ""); ui.put(sheet, new Space(this), 1, 8, 0, 0, 0, 0); String now = App.home.setting("theme", "system");
        for (String[] one : new String[][] {{"system", "Igual à do celular"}, {"light", "Clara"}, {"dark", "Escura"}})
            option(sheet, one[0].equals(now) ? "check" : "blank", one[1], "", ui.ink, () -> { close(); App.home.set("theme", one[0]); build(); }).setSelected(one[0].equals(now));
    }

    private void licenses() {
        LinearLayout sheet = sheet("file", "Licenças", ""); TextView text = ui.quiet("", 12); ui.wide(sheet, text, 12);
        try (java.io.InputStream in = getAssets().open("Licencas.txt")) { text.setText(new String(App.read(in, 1 << 20), java.nio.charset.StandardCharsets.UTF_8)); } catch (java.io.IOException ignored) { }
        ui.wide(sheet, ui.button("Fechar", true, this::close), 16);
    }

    // ---- Conta ----

    private View removed() {
        LinearLayout page = ui.column(); page.setBackgroundColor(ui.surface); ui.pad(page, 24, 24);
        blank(page, "phone", "Este celular saiu da casa", "Ele foi tirado da conta em outro aparelho. Para voltar, conecte de novo. Os PCs vão perguntar outra vez antes de se mostrar.",
            ui.button("Conectar de novo", true, () -> App.work(() -> { App.home.rejoin(); return true; }, done -> { }, e -> tell(why(e), true))));
        return page;
    }

    private void step(String now) { hush(); step = now; shown = ""; draw(); }

    private View login() {
        ScrollView made = scroll = new ScrollView(this); made.setFillViewport(true); made.setBackgroundColor(ui.surface);
        FrameLayout center = new FrameLayout(this); made.addView(center); LinearLayout in = ui.column(); ui.pad(in, 24, 32);
        center.addView(in, new FrameLayout.LayoutParams(getResources().getConfiguration().screenWidthDp > 500 ? ui.dp(460) : Ui.FILL, Ui.WRAP, Gravity.CENTER));
        LinearLayout logo = ui.wide(in, ui.row(), 0); ui.put(logo, brand(), 34, 34, 0, 0, 12, 0); logo.addView(ui.strong("Alvis Home", 19));
        boolean ways = step.equals("ways"), code = step.equals("code");
        ui.wide(in, ui.heading(ways ? "Entre na sua casa" : code ? "Confira o e-mail" : "Termine no navegador", 27), 26);
        ui.wide(in, ui.quiet(ways ? "Use a conta Alvis. Os aparelhos com a mesma conta se encontram sozinhos." : code ? "Pedimos uma mensagem para " + mail + ". Toque no link neste celular e volte para cá, ou digite o código, se ele vier. O envio é limitado e pode falhar: o Google é o caminho mais certo."
            : "A página de entrada foi aberta. Depois de entrar, volte para o Alvis Home.", 15.5f), 8);
        LinearLayout box = ui.wide(in, ui.column(), 22); box.setBackground(ui.box(ui.pane, 18, ui.edge)); ui.pad(box, 18, 18);
        String said = !problem.isEmpty() ? problem : ways ? App.home.problem() : "";
        if (!said.isEmpty()) { TextView bad = ui.label(said, 14, ui.danger, "Medium"); ui.put(box, bad, Ui.FILL, Ui.WRAP, 0, 0, 0, 14); bad.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE); }
        if (ways) ways(box); else if (code) code(box);
        else ui.wide(box, ui.button("Abrir a página de novo", true, () -> browse(entry.page)), 0);
        if (!ways) ui.wide(in, ui.button("Voltar", false, () -> { if (entry != null) entry.close(); entry = null; problem = ""; step("ways"); }), 12);
        else ui.wide(in, Ui.middle(ui.quiet("Entrar não dá acesso a nenhuma tela. Cada PC pergunta antes de se mostrar.", 13)), 18);
        return made;
    }

    private void ways(LinearLayout box) {
        if (offers == null) {
            if (problem.isEmpty()) { box.addView(ui.quiet("Conectando ao serviço…", 15)); App.work(() -> App.home.account.offers(), found -> { offers = found; draw(); }, e -> { problem = why(e); draw(); }); }
            else ui.wide(box, ui.button("Tentar de novo", true, () -> { problem = ""; draw(); }), 0);
            return;
        }
        boolean any = false;
        for (String kind : offers) {
            if (kind.equals("email")) continue;
            String name = kind; for (String[] one : Account.OUTSIDE) if (one[0].equals(kind)) name = one[1];
            TextView enter = ui.button("Continuar com " + name, !any, () -> begin(kind));
            ui.wide(box, enter, any ? 10 : 0); any = true;
        }
        if (!offers.contains("email")) return;
        ui.wide(box, ui.label("Seu e-mail", 13.5f, ui.ink, "Medium"), any ? 20 : 0);
        EditText field = ui.field("nome@exemplo.com", mail); field.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS); field.setAutofillHints(View.AUTOFILL_HINT_EMAIL_ADDRESS); ui.wide(box, field, 7);
        Runnable ask = () -> { mail = field.getText().toString().trim(); if (!mail.contains("@")) { field.setError("Escreva o seu e-mail."); return; } begin("email"); };
        field.setImeOptions(EditorInfo.IME_ACTION_GO); field.setOnEditorActionListener((v, id, e) -> { ask.run(); return true; });
        ui.wide(box, ui.button("Entrar por e-mail", !any, ask), 10);
    }

    private void code(LinearLayout box) {
        EditText field = ui.field("Código do e-mail", ""); field.setInputType(InputType.TYPE_CLASS_NUMBER); field.setTextSize(20); field.setGravity(Gravity.CENTER); ui.wide(box, field, 0);
        TextView[] enter = new TextView[1]; Account.Entry mine = entry;
        Runnable go = () -> { enter[0].setEnabled(false); enter[0].setAlpha(.5f); App.work(() -> { mine.code(field.getText().toString()); App.home.refresh(); return true; }, done -> entered(), e -> { enter[0].setEnabled(true); enter[0].setAlpha(1); field.setError(why(e)); field.requestFocus(); }); };
        field.setImeOptions(EditorInfo.IME_ACTION_GO); field.setOnEditorActionListener((v, id, e) -> { go.run(); return true; });
        enter[0] = ui.wide(box, ui.button("Entrar", true, go), 12); showKeys(field);
    }

    private void begin(String kind) {
        problem = ""; hideKeys(); tell("Um instante…", false);
        App.work(() -> App.home.account.begin(kind, kind.equals("email") ? mail : ""), made -> {
            if (entry != null) entry.close();
            entry = made; App.enter(made); step(kind.equals("email") ? "code" : "browser"); if (!made.page.isEmpty()) browse(made.page);
            // O e-mail também traz um link, que volta para este celular.
            App.work(() -> { boolean in = made.follow(); if (in) App.home.refresh(); return in; }, in -> { if (in) entered(); }, e -> { if (entry == made) { entry = null; problem = why(e); step("ways"); } });
        }, e -> { hush(); problem = why(e); shown = ""; draw(); });
    }

    private void entered() { hush(); entry = null; problem = ""; step = "ways"; hideKeys(); shown = ""; draw(); }

    private void browse(String page) {
        try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(page)).addCategory(Intent.CATEGORY_BROWSABLE)); } catch (ActivityNotFoundException e) { tell("Este celular não tem um navegador. Entre pelo código do e-mail.", true); }
    }

    @SuppressWarnings("deprecation") @Override public void onBackPressed() {
        if (sheeted()) close();
        else if (!inside() && !step.equals("ways")) { if (entry != null) entry.close(); entry = null; problem = ""; step("ways"); }
        else if (inside() && !route.equals(DEVICES)) go(DEVICES);
        else super.onBackPressed();
    }
}
