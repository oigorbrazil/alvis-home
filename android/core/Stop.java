package app.alvis.home;

import java.util.ArrayList;
import java.util.List;

/** Um pedido de parada. Quem está preso em uma espera registra aqui como se soltar. */
final class Stop {
    private final List<Runnable> freeing = new ArrayList<>();
    private boolean asked;

    synchronized boolean asked() { return asked; }

    /** Roda na hora quando a parada já foi pedida. Devolve o que desfaz o registro. */
    Runnable then(Runnable free) {
        synchronized (this) { if (!asked) { freeing.add(free); return () -> { synchronized (this) { freeing.remove(free); } }; } }
        free.run();
        return () -> { };
    }

    void ask() {
        List<Runnable> all;
        synchronized (this) { if (asked) return; asked = true; all = new ArrayList<>(freeing); freeing.clear(); }
        for (Runnable free : all) free.run();
    }

    static final class Stopped extends java.io.IOException { Stopped() { super(""); } }
    void check() throws Stopped { if (asked()) throw new Stopped(); }
}
