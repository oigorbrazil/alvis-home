package app.alvis.home;

import java.security.GeneralSecurityException;
import java.time.DateTimeException;
import java.time.OffsetDateTime;
import java.util.UUID;
import org.json.JSONObject;

/** Um aparelho da conta. Os formatos são os de core/Devices.cs. */
final class Device {
    /** PC: tem o Home. ALVIS: um PC só com o Alvis. PHONE: um celular, com ou sem o Home. */
    enum Kind { PC, ALVIS, PHONE }

    static final String HERE = "Android Home|op1|", SUFFIX = " · Home";
    private static final String PC = "Windows Home|auto|op1|", ALVIS_PHONE = "Android|op1|";
    static final long FRESH = 75_000;

    final String id, name, key;
    final long seen;
    final Kind kind;
    final boolean home;

    private Device(String id, String name, String key, long seen, Kind kind, boolean home) {
        this.id = id; this.name = name; this.key = key; this.seen = seen; this.kind = kind; this.home = home;
    }

    static Device from(JSONObject row) {
        String id = Json.text(row, "id"), system = Json.text(row, "system"), key = "";
        try { if (id.length() != 36) return null; UUID.fromString(id); } catch (IllegalArgumentException e) { return null; }
        boolean pc = system.startsWith(PC), here = system.startsWith(HERE), phone = here || system.startsWith(ALVIS_PHONE);
        if (pc || phone) {
            key = system.substring((pc ? PC : here ? HERE : ALVIS_PHONE).length()).split("\\|")[0];
            if (!key.isEmpty() && !valid(key)) return null;
        }
        long seen = 0;
        try { seen = OffsetDateTime.parse(Json.text(row, "seen_at")).toInstant().toEpochMilli(); } catch (DateTimeException ignored) { }
        String name = Json.text(row, "name", 80).replaceAll("\\p{Cntrl}", "").trim();
        if (name.endsWith(SUFFIX)) name = name.substring(0, name.length() - SUFFIX.length());
        return new Device(id, name.isEmpty() ? "Aparelho" : name, key, seen, pc ? Kind.PC : phone ? Kind.PHONE : Kind.ALVIS, pc || here);
    }

    private static final Crypto.Identity curve;
    static { try { curve = new Crypto.Identity(); } catch (GeneralSecurityException e) { throw new IllegalStateException(e); } }
    static boolean valid(String key) { try { curve.secret(key); return true; } catch (GeneralSecurityException e) { return false; } }
}
