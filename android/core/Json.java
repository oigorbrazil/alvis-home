package app.alvis.home;

import java.util.ArrayList;
import java.util.Collection;
import java.util.List;
import org.json.*;

/** Atalhos para montar e ler JSON sem confiar no que veio de fora. */
final class Json {
    static JSONObject of(Object... pairs) {
        JSONObject made = new JSONObject();
        try { for (int i = 0; i < pairs.length; i += 2) made.put((String) pairs[i], pairs[i + 1]); }
        catch (JSONException e) { throw new IllegalArgumentException(e); }
        return made;
    }

    static JSONObject parse(String text) {
        try { return text == null || text.isEmpty() ? null : new JSONObject(text); } catch (JSONException e) { return null; }
    }

    /** Texto de um campo, ou vazio quando falta ou tem outro tipo. */
    static String text(JSONObject from, String key) { return text(from, key, 400); }
    static String text(JSONObject from, String key, int limit) {
        Object found = from == null ? null : from.opt(key);
        return !(found instanceof String) ? "" : ((String) found).length() > limit ? ((String) found).substring(0, limit) : (String) found;
    }

    static boolean flag(JSONObject from, String key) { return from != null && Boolean.TRUE.equals(from.opt(key)); }

    static double number(JSONObject from, String key) {
        Object found = from == null ? null : from.opt(key);
        return found instanceof Number ? ((Number) found).doubleValue() : 0;
    }

    static List<String> texts(JSONObject from, String key, int most) {
        List<String> all = new ArrayList<>();
        JSONArray items = from == null ? null : from.optJSONArray(key);
        for (int i = 0; items != null && i < items.length() && all.size() < most; i++)
            if (items.opt(i) instanceof String && !((String) items.opt(i)).isEmpty() && ((String) items.opt(i)).length() <= 400) all.add((String) items.opt(i));
        return all;
    }

    static JSONArray list(Collection<?> values) { return new JSONArray(values); }
}
