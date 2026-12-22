package app.alvis.home;

import java.io.IOException;

/** Onde o celular guarda o que é da pessoa. No Android, tudo passa pela chave do sistema. */
interface Store {
    /** Nulo quando não existe ou não pode mais ser lido. */
    String read(String name);
    void save(String name, String text) throws IOException;
    void remove(String name);
}
