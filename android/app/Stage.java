package app.alvis.home;

import android.content.Context;
import android.graphics.*;
import android.os.Bundle;
import android.text.InputType;
import android.view.*;
import android.view.inputmethod.*;

/** A imagem do PC: mostra os quadros, aproxima com os dedos e, com o controle ligado, vira mouse e teclado. */
final class Stage extends View {
    interface Hand {
        void pointer(int action, double x, double y, int turn);
        void type(CharSequence text);
        void press(int code);
        void key(KeyEvent event);
        /** Um toque que não foi para o PC. */
        void tapped();
    }
    private static final int NONE = 0, HELD = 1, DRAG = 2, PAN = 3, TWO = 4, PINCH = 5, WHEEL = 6, SPENT = 7;

    private final Hand hand; private final float slop, notch; private final Paint paint = new Paint(Paint.FILTER_BITMAP_FLAG), ring = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Object turn = new Object();
    private Bitmap image, spare;
    boolean control, typing;
    private float zoom = 1, shiftX, shiftY;
    private int state, button = 2;
    private float startX, startY, lastX, lastY, span, tapX, tapY, rolled; private long tapped;
    private double spotX = -1, spotY;
    private final Runnable hold = this::held, single = this::single;

    Stage(Context context, Hand hand) {
        super(context);
        this.hand = hand; slop = ViewConfiguration.get(context).getScaledTouchSlop(); notch = getResources().getDisplayMetrics().density * 40;
        ring.setStyle(Paint.Style.STROKE);
        setFocusable(true); setFocusableInTouchMode(true); setDefaultFocusHighlightEnabled(false);
    }

    boolean empty() { return image == null; }

    /** Falso quando o quadro não se encaixa no que está na tela e é preciso pedir a imagem inteira. Roda fora da linha da interface. */
    boolean show(Viewing.Frame frame) {
        BitmapFactory.Options how = new BitmapFactory.Options();
        how.inMutable = true;
        int length = frame.data.length - Viewing.Frame.HEAD;
        if (frame.whole) {
            // A imagem nova é montada à parte, então a tela nunca mostra um quadro pela metade.
            if (spare != null && spare.getWidth() == frame.width && spare.getHeight() == frame.height) how.inBitmap = spare;
            Bitmap made;
            try { made = BitmapFactory.decodeByteArray(frame.data, Viewing.Frame.HEAD, length, how); }
            catch (IllegalArgumentException e) { how.inBitmap = null; made = BitmapFactory.decodeByteArray(frame.data, Viewing.Frame.HEAD, length, how); }
            if (made == null) return false;
            synchronized (turn) { boolean resized = image == null || image.getWidth() != made.getWidth() || image.getHeight() != made.getHeight(); spare = image; image = made; if (resized) post(this::whole); }
        } else {
            Bitmap part = BitmapFactory.decodeByteArray(frame.data, Viewing.Frame.HEAD, length, how);
            synchronized (turn) {
                if (part == null || image == null || image.getWidth() != frame.width || image.getHeight() != frame.height || frame.x + part.getWidth() > frame.width || frame.y + part.getHeight() > frame.height) return false;
                new Canvas(image).drawBitmap(part, frame.x, frame.y, null);
            }
            part.recycle();
        }
        postInvalidateOnAnimation();
        return true;
    }

    /** Uma cópia pequena, para o cartão do painel. */
    byte[] small() {
        synchronized (turn) {
            if (image == null) return null;
            Bitmap made = Bitmap.createScaledBitmap(image, 480, Math.max(1, image.getHeight() * 480 / image.getWidth()), true);
            java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream(); made.compress(Bitmap.CompressFormat.JPEG, 78, out);
            return out.toByteArray();
        }
    }

    // ---- Enquadramento ----

    void whole() { zoom = 1; shiftX = shiftY = 0; invalidate(); }
    boolean zoomed() { return zoom > 1.01f; }
    private float scale() { return image == null ? 1 : Math.min((float) getWidth() / image.getWidth(), (float) getHeight() / image.getHeight()) * zoom; }
    private float left() { return (getWidth() - image.getWidth() * scale()) / 2 + shiftX; }
    private float top() { return (getHeight() - image.getHeight() * scale()) / 2 + shiftY; }
    private void clamp() {
        float overX = Math.max(0, (image.getWidth() * scale() - getWidth()) / 2), overY = Math.max(0, (image.getHeight() * scale() - getHeight()) / 2);
        shiftX = Math.max(-overX, Math.min(overX, shiftX)); shiftY = Math.max(-overY, Math.min(overY, shiftY));
    }
    private void near(float times, float x, float y) {
        float fromX = (x - left()) / scale(), fromY = (y - top()) / scale();
        zoom = Math.max(1, Math.min(8, zoom * times));
        shiftX += x - (left() + fromX * scale()); shiftY += y - (top() + fromY * scale());
        clamp(); invalidate();
    }
    @Override protected void onSizeChanged(int w, int h, int ow, int oh) { if (image != null) clamp(); }

    @Override protected void onDraw(Canvas canvas) {
        synchronized (turn) {
            if (image == null) return;
            canvas.save(); canvas.translate(left(), top()); canvas.scale(scale(), scale()); canvas.drawBitmap(image, 0, 0, paint); canvas.restore();
            if (!control || spotX < 0) return;
            // O ponto onde o PC recebeu o último comando: o dedo esconde o cursor.
            float x = left() + (float) spotX * image.getWidth() * scale(), y = top() + (float) spotY * image.getHeight() * scale(), size = notch / 6;
            ring.setColor(0x99000000); ring.setStrokeWidth(size * .75f); canvas.drawCircle(x, y, size, ring); ring.setColor(0xFFFFFFFF); ring.setStrokeWidth(size * .35f); canvas.drawCircle(x, y, size, ring);
        }
    }

    // ---- Dedos e mouse ----

    private void send(int action, float x, float y, int turn) {
        spotX = Math.max(0, Math.min(1, (x - left()) / (image.getWidth() * scale()))); spotY = Math.max(0, Math.min(1, (y - top()) / (image.getHeight() * scale())));
        hand.pointer(action, spotX, spotY, turn); invalidate();
    }
    private boolean inside(float x, float y) { return x >= left() && y >= top() && x <= left() + image.getWidth() * scale() && y <= top() + image.getHeight() * scale(); }
    private void click(int button, float x, float y) { send(button, x, y, 0); send(button + 1, x, y, 0); }
    private void held() { if (state != HELD) return; state = SPENT; performHapticFeedback(HapticFeedbackConstants.LONG_PRESS); if (control) click(4, startX, startY); }
    private void single() { hand.tapped(); }
    private static float span(MotionEvent e) { return (float) Math.hypot(e.getX(0) - e.getX(1), e.getY(0) - e.getY(1)); }
    private static float midX(MotionEvent e) { return (e.getX(0) + e.getX(1)) / 2; }
    private static float midY(MotionEvent e) { return (e.getY(0) + e.getY(1)) / 2; }

    @Override public boolean performClick() { super.performClick(); return true; }

    @Override public boolean onTouchEvent(MotionEvent e) {
        if (image == null) { if (e.getActionMasked() == MotionEvent.ACTION_UP) hand.tapped(); return true; }
        float x = e.getX(), y = e.getY();
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                requestFocus();
                button = (e.getButtonState() & MotionEvent.BUTTON_SECONDARY) != 0 ? 4 : (e.getButtonState() & MotionEvent.BUTTON_TERTIARY) != 0 ? 6 : 2;
                startX = lastX = x; startY = lastY = y; state = control && !inside(x, y) ? SPENT : HELD;
                if (button == 2 && e.getToolType(0) != MotionEvent.TOOL_TYPE_MOUSE) postDelayed(hold, ViewConfiguration.getLongPressTimeout());
                break;
            case MotionEvent.ACTION_POINTER_DOWN:
                removeCallbacks(hold);
                if (state == DRAG) send(button + 1, lastX, lastY, 0);
                if (e.getPointerCount() == 2) { state = TWO; span = span(e); startX = lastX = midX(e); startY = lastY = midY(e); rolled = 0; } else state = SPENT;
                break;
            case MotionEvent.ACTION_MOVE:
                if (e.getPointerCount() >= 2) two(e);
                else if (state == HELD && Math.hypot(x - startX, y - startY) > slop) {
                    removeCallbacks(hold); state = control ? DRAG : PAN;
                    if (control) { send(button, startX, startY, 0); send(1, x, y, 0); }
                    lastX = x; lastY = y;
                } else if (state == DRAG) { send(1, x, y, 0); lastX = x; lastY = y; }
                else if (state == PAN) { shiftX += x - lastX; shiftY += y - lastY; lastX = x; lastY = y; clamp(); invalidate(); }
                break;
            case MotionEvent.ACTION_POINTER_UP: state = SPENT; break;
            case MotionEvent.ACTION_UP:
                removeCallbacks(hold);
                if (state == DRAG) send(button + 1, x, y, 0); else if (state == HELD) { performClick(); tap(x, y, e.getEventTime()); }
                state = NONE; break;
            case MotionEvent.ACTION_CANCEL: removeCallbacks(hold); if (state == DRAG) send(button + 1, lastX, lastY, 0); state = NONE; break;
            default:
        }
        return true;
    }

    private void tap(float x, float y, long time) {
        if (control) { click(button, startX, startY); return; }
        // Só olhando: dois toques aproximam, e um mostra ou esconde a barra.
        if (time - tapped < 300 && Math.hypot(x - tapX, y - tapY) < slop * 6) { tapped = 0; removeCallbacks(single); if (zoomed()) whole(); else near(2.5f, x, y); return; }
        tapped = time; tapX = x; tapY = y; postDelayed(single, 300);
    }

    /** Dois dedos: abrir ou fechar aproxima; andar juntos rola a página do PC, ou arrasta a imagem quando é só para ver. */
    private void two(MotionEvent e) {
        float now = span(e), x = midX(e), y = midY(e);
        if (state == TWO) {
            if (Math.abs(now - span) > slop * 1.5f) state = PINCH; else if (Math.hypot(x - startX, y - startY) > slop) state = control ? WHEEL : PINCH;
            if (state == TWO) return;
            span = now; lastX = x; lastY = y; return;
        }
        if (state == PINCH) { shiftX += x - lastX; shiftY += y - lastY; near(span > 0 ? now / span : 1, x, y); span = now; }
        else if (state == WHEEL) { rolled += (y - lastY) / notch * 120; int step = (int) rolled; if (Math.abs(step) >= 30) { send(8, startX, startY, step); rolled -= step; } }
        lastX = x; lastY = y;
    }

    @Override public boolean onGenericMotionEvent(MotionEvent e) {
        if (image == null || !e.isFromSource(InputDevice.SOURCE_CLASS_POINTER)) return super.onGenericMotionEvent(e);
        if (e.getActionMasked() == MotionEvent.ACTION_SCROLL) {
            float roll = e.getAxisValue(MotionEvent.AXIS_VSCROLL);
            if (control) send(8, e.getX(), e.getY(), Math.round(roll * 120)); else near(roll > 0 ? 1.2f : 1 / 1.2f, e.getX(), e.getY());
            return true;
        }
        if (e.getActionMasked() == MotionEvent.ACTION_HOVER_MOVE && control && inside(e.getX(), e.getY())) { send(1, e.getX(), e.getY(), 0); return true; }
        return super.onGenericMotionEvent(e);
    }

    // ---- Teclado ----

    @Override public boolean onCheckIsTextEditor() { return typing; }

    @Override public InputConnection onCreateInputConnection(EditorInfo about) {
        if (!typing) return null;
        // Sem sugestões nem correção: o que a pessoa escreve vai para o PC, e o teclado não deve guardar.
        about.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS | InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD;
        about.imeOptions = EditorInfo.IME_FLAG_NO_FULLSCREEN | EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING | EditorInfo.IME_ACTION_NONE;
        return new BaseInputConnection(this, false) {
            private String draft = "";
            /** Alguns teclados corrigem a palavra inteira. Só a diferença vai para o PC. */
            private void become(String text) {
                int same = 0;
                while (same < draft.length() && same < text.length() && draft.charAt(same) == text.charAt(same)) same++;
                for (int i = same; i < draft.length(); i++) hand.press(8);
                String fresh = text.substring(same);
                for (int cut; (cut = fresh.indexOf('\n')) >= 0; fresh = fresh.substring(cut + 1)) { hand.type(fresh.substring(0, cut)); hand.press(13); }
                hand.type(fresh);
            }
            @Override public boolean commitText(CharSequence text, int at) { become(text.toString()); draft = ""; return true; }
            @Override public boolean setComposingText(CharSequence text, int at) { become(text.toString()); draft = text.toString(); return true; }
            @Override public boolean finishComposingText() { draft = ""; return true; }
            @Override public boolean deleteSurroundingText(int before, int after) { for (int i = 0; i < Math.min(before, 200); i++) hand.press(8); for (int i = 0; i < Math.min(after, 200); i++) hand.press(46); return true; }
            @Override public boolean performEditorAction(int action) { hand.press(13); return true; }
            @Override public boolean sendKeyEvent(KeyEvent event) { hand.key(event); return true; }
            @Override public boolean performPrivateCommand(String action, Bundle data) { return false; }
        };
    }
}
