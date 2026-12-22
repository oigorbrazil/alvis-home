package app.alvis.home;

import java.io.*;
import java.net.*;
import java.security.GeneralSecurityException;
import java.util.*;
import org.json.*;

/** A conta Alvis neste celular: entrar, renovar a sessão e falar com o serviço. Segue core/Account.cs. */
class Account {
    static final String FILE = "sessao";
    /** Os logins do navegador que o Alvis conhece. O serviço diz quais estão ligados. */
    static final String[][] OUTSIDE = {{"google", "Google"}, {"azure", "Microsoft"}, {"github", "GitHub"}, {"apple", "Apple"}, {"discord", "Discord"}};
    private static final Set<String> over = new HashSet<>(Arrays.asList("refresh_token_not_found", "refresh_token_already_used", "session_not_found",
        "session_expired", "user_not_found", "user_banned", "invalid_grant"));
    private static final Map<String, String> words = new HashMap<>();
    static {
        String mail = "Confira o e-mail e tente de novo.", off = "A entrada por e-mail está desligada no serviço de contas.";
        words.put("email_address_not_authorized", "O serviço ainda não envia e-mail para este endereço.");
        words.put("email_address_invalid", mail); words.put("validation_failed", mail);
        words.put("over_email_send_rate_limit", "O serviço atingiu o limite de e-mails por hora. Tente mais tarde.");
        words.put("over_request_rate_limit", "O serviço pediu uma pausa por excesso de pedidos. Tente daqui a pouco.");
        words.put("signup_disabled", "O serviço de contas não está aceitando contas novas.");
        words.put("email_provider_disabled", off); words.put("otp_disabled", off);
        words.put("provider_disabled", "Este login está desligado no serviço de contas.");
        words.put("otp_expired", "O código ou o link expirou. Peça outro.");
        words.put("flow_state_expired", "O link expirou. Peça outro.");
        words.put("flow_state_not_found", "Este link já foi usado. Peça outro.");
        words.put("bad_code_verifier", "O link não pertence a este pedido. Peça outro.");
        words.put("user_banned", "Esta conta está bloqueada no serviço.");
    }

    /** Volta quando o app está na tela. Fora dela o Android pode negar a rede. */
    interface Front { void await() throws InterruptedException; }
    volatile Front front = () -> { };

    final String url, key;
    private final Store store;

    Account(String url, String key, Store store) { this.url = url.replaceAll("/+$", ""); this.key = key; this.store = store; }

    /** Nulo quando ninguém entrou. */
    JSONObject session() {
        JSONObject kept = Json.parse(store.read(FILE));
        return !Json.text(kept, "refresh", 4000).isEmpty() && Json.text(kept, "project").equals(url) ? kept : null;
    }
    String owner() { JSONObject kept = session(); return kept == null ? "" : Json.text(kept.optJSONObject("user"), "id"); }
    String email() { JSONObject kept = session(); return kept == null ? "" : Json.text(kept.optJSONObject("user"), "email"); }

    protected HttpURLConnection dial(String path, String method) throws IOException {
        HttpURLConnection line = (HttpURLConnection) new URL(url + path).openConnection();
        line.setRequestMethod(method);
        return line;
    }

    /** Devolve JSONObject, JSONArray ou nulo. */
    private Object call(String path, JSONObject body, String access, String method, String prefer) throws IOException {
        int status; String text;
        HttpURLConnection line = null;
        try {
            line = dial(path, !method.isEmpty() ? method : body == null ? "GET" : "POST");
            line.setInstanceFollowRedirects(false);
            line.setConnectTimeout(12_000); line.setReadTimeout(20_000);
            line.setRequestProperty("apikey", key);
            line.setRequestProperty("Accept", "application/json");
            if (!access.isEmpty()) line.setRequestProperty("Authorization", "Bearer " + access);
            if (!prefer.isEmpty()) line.setRequestProperty("Prefer", prefer);
            if (body != null) {
                line.setDoOutput(true);
                line.setRequestProperty("Content-Type", "application/json");
                try (OutputStream out = line.getOutputStream()) { out.write(Crypto.bytes(body.toString())); }
            }
            status = line.getResponseCode();
            try (InputStream in = status < 400 ? line.getInputStream() : line.getErrorStream()) { text = in == null ? "" : read(in); }
        } catch (IOException e) { throw new ServiceError("Sem conexão com o serviço de contas. Confira a internet.", "offline", false); }
        finally { if (line != null) line.disconnect(); }
        Object found = null; boolean clear = true;
        try { found = text.trim().isEmpty() ? null : new JSONTokener(text).nextValue(); } catch (JSONException e) { clear = false; }
        if (status >= 200 && status < 300 && clear) return found;
        String code = "";
        if (found instanceof JSONObject) for (String name : new String[] {"error_code", "code", "error"}) if (code.isEmpty()) code = Json.text((JSONObject) found, name);
        String known = words.get(code);
        if (status == 400 || status == 401 || status == 403) throw new ServiceError(known != null ? known : "O serviço de contas não aceitou o pedido.", code, true);
        throw new ServiceError(known != null ? known : status == 429 ? words.get("over_request_rate_limit") : "O serviço de contas não respondeu como esperado. Tente de novo.", code, false);
    }

    private static String read(InputStream in) throws IOException {
        ByteArrayOutputStream all = new ByteArrayOutputStream(); byte[] part = new byte[8192];
        for (int n; (n = in.read(part)) > 0; ) { all.write(part, 0, n); if (all.size() > 4 << 20) throw new IOException("Resposta grande demais."); }
        return all.toString("UTF-8");
    }

    private JSONObject keep(Object answer, JSONObject before) throws IOException {
        JSONObject reply = answer instanceof JSONObject ? (JSONObject) answer : null, user = reply == null ? null : reply.optJSONObject("user");
        if (Json.text(user, "id").isEmpty() || Json.text(reply, "access_token", 8000).isEmpty() || Json.text(reply, "refresh_token", 4000).isEmpty())
            throw new ServiceError("O serviço de contas não concluiu o login. Tente de novo.");
        if (before != null && !Json.text(before.optJSONObject("user"), "id").equals(Json.text(user, "id"))) throw new ServiceError("A conta mudou. Entre de novo.", "signed_out", true);
        double lasts = Json.number(reply, "expires_in");
        JSONObject kept = Json.of("project", url, "access", Json.text(reply, "access_token", 8000), "refresh", Json.text(reply, "refresh_token", 4000),
            "until", System.currentTimeMillis() / 1000 + (long) (lasts > 0 ? lasts : 3600), "user", Json.of("id", Json.text(user, "id"), "email", Json.text(user, "email")));
        store.save(FILE, kept.toString());
        return kept;
    }

    /** Uma sessão que vale agora. O serviço encerra a conta se o mesmo token for renovado duas vezes, por isso a vez é de um só. */
    private synchronized String access(String stale) throws IOException {
        JSONObject kept = session();
        if (kept == null) throw new ServiceError("Entre na sua conta do Alvis.", "signed_out", true);
        if (!Json.text(kept, "access", 8000).equals(stale) && Json.number(kept, "until") > System.currentTimeMillis() / 1000 + 60) return Json.text(kept, "access", 8000);
        try { return Json.text(keep(call("/auth/v1/token?grant_type=refresh_token", Json.of("refresh_token", Json.text(kept, "refresh", 4000)), "", "", ""), kept), "access", 8000); }
        catch (ServiceError e) {
            if (!e.refused || !over.contains(e.code)) throw e;
            store.remove(FILE);
            throw new ServiceError("A sessão deste celular foi encerrada. Entre de novo.", "signed_out", true);
        }
    }

    /** Um pedido em nome da pessoa. */
    Object mine(String path, JSONObject body, String method, String prefer) throws IOException {
        String access = access("");
        try { return call(path, body, access, method, prefer); }
        catch (ServiceError e) {
            if (!e.refused || e.code.equals("42501") || e.code.equals("validation_failed")) throw e;
            return call(path, body, access(access), method, prefer);
        }
    }

    // ---- Entrar e sair ----

    /** Os logins ligados no serviço, na ordem em que aparecem. */
    List<String> offers() throws IOException {
        Object found = call("/auth/v1/settings", null, "", "", "");
        JSONObject outside = found instanceof JSONObject ? ((JSONObject) found).optJSONObject("external") : null;
        List<String> all = new ArrayList<>();
        for (String[] one : OUTSIDE) if (Json.flag(outside, one[0])) all.add(one[0]);
        if (Json.flag(outside, "email")) all.add("email");
        return all;
    }

    /** Uma tentativa de login. O navegador volta para este celular com um código que só ela sabe usar. */
    final class Entry implements Closeable {
        final String email, page;
        private final String verifier = Crypto.hex(Crypto.draw(48)), path = "/conta/" + Crypto.hex(Crypto.draw(16));
        private final ServerSocket door;
        private volatile boolean closed;

        private Entry(String kind, String email) throws IOException {
            this.email = email;
            door = new ServerSocket(0, 4, InetAddress.getByName("127.0.0.1"));
            try {
                String back = escape("http://127.0.0.1:" + door.getLocalPort() + path), challenge = Crypto.encode(Crypto.sha(Crypto.bytes(verifier))).replace("=", "");
                if (kind.equals("email")) {
                    page = "";
                    call("/auth/v1/otp?redirect_to=" + back, Json.of("email", email, "create_user", true, "data", new JSONObject(), "code_challenge", challenge, "code_challenge_method", "s256"), "", "", "");
                } else page = url + "/auth/v1/authorize?provider=" + escape(kind) + "&redirect_to=" + back + "&code_challenge=" + challenge + "&code_challenge_method=s256"
                    + (kind.equals("google") ? "&prompt=select_account" : kind.equals("azure") ? "&scopes=email" : "");
            } catch (GeneralSecurityException e) { close(); throw new IOException(e); }
            catch (IOException e) { close(); throw e; }
        }

        /** Espera a volta do navegador ou do link do e-mail. Falso quando a tentativa foi abandonada. */
        boolean follow() throws IOException {
            Map<String, String> answer = null;
            long limit = System.currentTimeMillis() + (page.isEmpty() ? 3_600_000 : 600_000);
            try {
                while (answer == null) {
                    door.setSoTimeout((int) Math.max(1, limit - System.currentTimeMillis()));
                    try (Socket guest = door.accept()) { answer = greet(guest); }
                    catch (SocketTimeoutException e) { if (System.currentTimeMillis() >= limit) throw e; }
                }
            } catch (IOException e) {
                if (closed) return false;
                throw new ServiceError("O login não foi concluído a tempo. Tente de novo.");
            } finally { door.close(); }
            String code = answer.getOrDefault("code", "");
            if (code.isEmpty()) {
                String known = words.get(answer.getOrDefault("error_code", ""));
                throw new ServiceError(known != null ? known : "access_denied".equals(answer.get("error")) ? "O login foi cancelado." : "O serviço não concluiu o login. Tente de novo.");
            }
            for (int left = 4; ; left--) try {
                front.await();
                if (closed) return false;
                keep(call("/auth/v1/token?grant_type=pkce", Json.of("auth_code", code, "code_verifier", verifier), "", "", ""), null);
                closed = true;
                return true;
            } catch (ServiceError e) {
                // Logo depois da volta a rede ainda pode estar fechada para o app.
                if (left == 0 || !e.code.equals("offline")) throw e;
                try { Thread.sleep(1000); } catch (InterruptedException stop) { return false; }
            } catch (InterruptedException e) { return false; }
        }

        /** O navegador ainda pode voltar para este celular. */
        boolean waiting() { return !closed && !door.isClosed(); }

        private Map<String, String> greet(Socket guest) throws IOException {
            try {
                guest.setSoTimeout(5000);
                BufferedReader in = new BufferedReader(new InputStreamReader(guest.getInputStream(), "ISO-8859-1"));
                String[] line = String.valueOf(in.readLine()).split(" ");
                for (String more; (more = in.readLine()) != null && !more.isEmpty(); ) { }
                String[] parts = line.length > 1 && line[0].equals("GET") ? line[1].split("\\?", 2) : new String[] {""};
                Map<String, String> fields = new HashMap<>();
                boolean mine = java.security.MessageDigest.isEqual(Crypto.bytes(parts[0]), Crypto.bytes(path));
                if (mine && parts.length > 1) for (String pair : parts[1].split("&")) {
                    String[] field = pair.split("=", 2);
                    if (field.length == 2 && !fields.containsKey(field[0])) fields.put(field[0], URLDecoder.decode(field[1], "UTF-8"));
                }
                boolean good = !fields.getOrDefault("code", "").isEmpty(), done = good || fields.containsKey("error") || fields.containsKey("error_code");
                String title = good ? "Login concluído" : "O login não foi feito", text = good ? "Volte ao Alvis Home para terminar de entrar. Você já pode fechar esta aba." : "Volte ao Alvis Home para tentar de novo.";
                byte[] page = Crypto.bytes(!mine ? "" : "<!doctype html><html lang=pt-BR><meta charset=utf-8><meta name=viewport content=\"width=device-width\"><title>" + title
                    + "</title><body style=\"font:16px system-ui;margin:20vh 24px;text-align:center\"><h1 style=\"font-size:22px\">" + title + "</h1><p>" + text + "</p>");
                OutputStream out = guest.getOutputStream();
                out.write(Crypto.bytes("HTTP/1.1 " + (mine ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + page.length
                    + "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n"));
                out.write(page); out.flush();
                return done ? fields : null;
            } catch (IOException | IllegalArgumentException e) { return null; }
        }

        /** O código que veio no e-mail. */
        void code(String value) throws IOException {
            value = value.replaceAll("\\s", "");
            if (!value.matches("\\d{6,10}")) throw new ServiceError("Digite o código que está no e-mail, só com números.");
            try { keep(call("/auth/v1/verify", Json.of("type", "email", "email", email, "token", value), "", "", ""), null); }
            catch (ServiceError e) { throw e.refused ? new ServiceError("O serviço não aceitou este código. Confira ou peça outro e-mail.") : e; }
            close();
        }

        @Override public void close() { closed = true; try { door.close(); } catch (IOException ignored) { } }
    }

    Entry begin(String kind, String email) throws IOException { return new Entry(kind, email.trim()); }

    static String escape(String text) throws UnsupportedEncodingException { return URLEncoder.encode(text, "UTF-8"); }

    /** Sai da conta só neste celular. */
    void leave() {
        try { if (session() != null) call("/auth/v1/logout?scope=local", new JSONObject(), access(""), "", ""); } catch (IOException ignored) { }
        store.remove(FILE);
    }
}
