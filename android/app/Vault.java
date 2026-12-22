package app.alvis.home;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import java.io.*;
import java.nio.file.Files;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.util.Arrays;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Tudo o que fica no celular passa por uma chave que o Android guarda e não entrega a ninguém. */
final class Vault implements Store {
    private static final String ALIAS = "alvis-home";
    private final SharedPreferences kept; private final File folder;

    Vault(Context context) { kept = context.getSharedPreferences("casa", Context.MODE_PRIVATE); folder = context.getFilesDir(); }

    private static synchronized SecretKey key() throws GeneralSecurityException, IOException {
        KeyStore store = KeyStore.getInstance("AndroidKeyStore");
        store.load(null);
        SecretKey found = (SecretKey) store.getKey(ALIAS, null);
        if (found != null) return found;
        KeyGenerator maker = KeyGenerator.getInstance("AES", "AndroidKeyStore");
        maker.init(new KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT).setKeySize(256)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
        return maker.generateKey();
    }

    private static byte[] seal(byte[] plain) throws IOException {
        try {
            Cipher box = Cipher.getInstance("AES/GCM/NoPadding");
            box.init(Cipher.ENCRYPT_MODE, key());
            return Crypto.join(box.getIV(), box.doFinal(plain));
        } catch (GeneralSecurityException e) { throw new IOException("O Android não conseguiu proteger os dados.", e); }
    }

    private static byte[] open(byte[] packet) {
        try {
            Cipher box = Cipher.getInstance("AES/GCM/NoPadding");
            box.init(Cipher.DECRYPT_MODE, key(), new GCMParameterSpec(128, Arrays.copyOf(packet, 12)));
            return box.doFinal(packet, 12, packet.length - 12);
        } catch (GeneralSecurityException | IOException | RuntimeException e) { return null; }
    }

    @Override public String read(String name) {
        String text = kept.getString(name, null);
        byte[] plain = null;
        try { if (text != null) plain = open(Crypto.decode(text)); } catch (IllegalArgumentException ignored) { }
        return plain == null ? null : new String(plain, java.nio.charset.StandardCharsets.UTF_8);
    }
    @Override public void save(String name, String text) throws IOException {
        if (!kept.edit().putString(name, Crypto.encode(seal(Crypto.bytes(text)))).commit()) throw new IOException("O celular está sem espaço.");
    }
    @Override public void remove(String name) { kept.edit().remove(name).commit(); }

    /** A última imagem vista de um PC, para o cartão dele. */
    byte[] picture(String device) { File file = new File(folder, "previa-" + device); try { return file.exists() ? open(Files.readAllBytes(file.toPath())) : null; } catch (IOException e) { return null; } }
    void picture(String device, byte[] jpeg) { try { Files.write(new File(folder, "previa-" + device).toPath(), seal(jpeg)); } catch (IOException ignored) { } }
    long pictured(String device) { return new File(folder, "previa-" + device).lastModified(); }
    void clear() { File[] all = folder.listFiles((at, name) -> name.startsWith("previa-")); if (all != null) for (File one : all) one.delete(); }
    void clear(String device) { new File(folder, "previa-" + device).delete(); }
}
