package app.alvis.home;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.math.BigInteger;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.*;
import java.security.interfaces.ECPublicKey;
import java.security.spec.*;
import java.util.Arrays;
import java.util.Base64;
import javax.crypto.Cipher;
import javax.crypto.KeyAgreement;
import javax.crypto.Mac;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** A mesma cifra do Home do Windows (core/Crypto.cs): P-256, HKDF-SHA-256 e AES-256-GCM. */
final class Crypto {
    static final SecureRandom random = new SecureRandom();

    static byte[] bytes(String text) { return text.getBytes(StandardCharsets.UTF_8); }
    static String encode(byte[] raw) { return Base64.getUrlEncoder().encodeToString(raw); }
    static byte[] decode(String text) { return Base64.getUrlDecoder().decode(text.replace('+', '-').replace('/', '_')); }
    static byte[] draw(int size) { byte[] made = new byte[size]; random.nextBytes(made); return made; }

    static String hex(byte[] raw) {
        StringBuilder text = new StringBuilder();
        for (byte b : raw) text.append(Character.forDigit(b >> 4 & 15, 16)).append(Character.forDigit(b & 15, 16));
        return text.toString();
    }

    static byte[] sha(byte[] body) throws GeneralSecurityException { return MessageDigest.getInstance("SHA-256").digest(body); }

    static byte[] join(byte[]... parts) {
        ByteArrayOutputStream all = new ByteArrayOutputStream();
        for (byte[] part : parts) all.write(part, 0, part.length);
        return all.toByteArray();
    }

    private static byte[] mac(byte[] key, byte[] body) throws GeneralSecurityException {
        Mac mac = Mac.getInstance("HmacSHA256");
        mac.init(new SecretKeySpec(key, "HmacSHA256"));
        return mac.doFinal(body);
    }

    static byte[] derive(byte[] secret, String salt, String label) throws GeneralSecurityException {
        return mac(mac(bytes(salt), secret), join(bytes(label), new byte[] {1}));
    }

    static Cipher box(int mode, byte[] key, byte[] nonce) throws GeneralSecurityException {
        Cipher box = Cipher.getInstance("AES/GCM/NoPadding");
        box.init(mode, new SecretKeySpec(key, "AES"), new GCMParameterSpec(128, nonce));
        return box;
    }

    /** Mensagem avulsa, com número sorteado e texto associado. */
    static byte[] seal(byte[] key, byte[] plain, String about) throws GeneralSecurityException {
        byte[] nonce = draw(12);
        Cipher box = box(Cipher.ENCRYPT_MODE, key, nonce);
        box.updateAAD(bytes(about));
        return join(nonce, box.doFinal(plain));
    }

    static byte[] open(byte[] key, byte[] packet, String about) throws GeneralSecurityException {
        if (packet.length < 28) throw new GeneralSecurityException("Mensagem inválida.");
        Cipher box = box(Cipher.DECRYPT_MODE, key, Arrays.copyOf(packet, 12));
        box.updateAAD(bytes(about));
        return box.doFinal(packet, 12, packet.length - 12);
    }

    /** Uma direção de uma conexão, com contador. Registro fora de ordem ou alterado não abre. */
    static final class Sealer {
        private final byte[] key;
        private long count;
        Sealer(byte[] key) { this.key = key; }

        private byte[] next() { return ByteBuffer.allocate(12).putInt(0).putLong(count++).array(); }

        byte[] seal(int kind, byte[] body, int length) throws GeneralSecurityException {
            byte[] plain = new byte[length + 1];
            plain[0] = (byte) kind;
            System.arraycopy(body, 0, plain, 1, length);
            return box(Cipher.ENCRYPT_MODE, key, next()).doFinal(plain);
        }

        byte[] open(byte[] record) throws GeneralSecurityException {
            if (record.length < 17) throw new GeneralSecurityException("Registro inválido.");
            return box(Cipher.DECRYPT_MODE, key, next()).doFinal(record);
        }
    }

    /** Uma chave P-256: a fixa deste aparelho ou a temporária de uma conexão. */
    static final class Identity {
        private final KeyPair pair;

        Identity() throws GeneralSecurityException {
            KeyPairGenerator maker = KeyPairGenerator.getInstance("EC");
            maker.initialize(new ECGenParameterSpec("secp256r1"));
            pair = maker.generateKeyPair();
        }

        Identity(String kept) throws GeneralSecurityException {
            String[] parts = kept.split("\\|");
            KeyFactory maker = KeyFactory.getInstance("EC");
            pair = new KeyPair(maker.generatePublic(new X509EncodedKeySpec(decode(parts[1]))), maker.generatePrivate(new PKCS8EncodedKeySpec(decode(parts[0]))));
        }

        String export() { return encode(pair.getPrivate().getEncoded()) + "|" + encode(pair.getPublic().getEncoded()); }

        String open() {
            ECPoint point = ((ECPublicKey) pair.getPublic()).getW();
            byte[] x = point.getAffineX().toByteArray(), compact = new byte[33];
            int size = Math.min(32, x.length);
            System.arraycopy(x, x.length - size, compact, 33 - size, size);
            compact[0] = (byte) (point.getAffineY().testBit(0) ? 3 : 2);
            return encode(compact);
        }

        byte[] secret(String peer) throws GeneralSecurityException {
            KeyAgreement agree = KeyAgreement.getInstance("ECDH");
            agree.init(pair.getPrivate());
            agree.doPhase(expand(peer, ((ECPublicKey) pair.getPublic()).getParams()), true);
            return agree.generateSecret();
        }
    }

    static PublicKey expand(String peer, ECParameterSpec shape) throws GeneralSecurityException {
        byte[] compact;
        try { compact = decode(peer); } catch (IllegalArgumentException e) { throw new GeneralSecurityException("Chave inválida."); }
        if (compact.length != 33 || compact[0] != 2 && compact[0] != 3) throw new GeneralSecurityException("Chave inválida.");
        EllipticCurve curve = shape.getCurve();
        BigInteger p = ((ECFieldFp) curve.getField()).getP(), x = new BigInteger(1, Arrays.copyOfRange(compact, 1, 33));
        BigInteger square = x.pow(3).add(curve.getA().multiply(x)).add(curve.getB()).mod(p), y = square.modPow(p.add(BigInteger.ONE).shiftRight(2), p);
        if (x.compareTo(p) >= 0 || !y.pow(2).mod(p).equals(square)) throw new GeneralSecurityException("Chave inválida.");
        if (y.testBit(0) != (compact[0] == 3)) y = p.subtract(y);
        return KeyFactory.getInstance("EC").generatePublic(new ECPublicKeySpec(new ECPoint(x, y), shape));
    }

    /** O que a cifra recusa chega a quem usa como queda da conexão. */
    static IOException broken(Exception cause) { return new IOException("A conexão foi alterada no caminho.", cause); }
}
