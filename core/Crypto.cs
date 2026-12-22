using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace AlvisHome;

/// <summary>Uma chave P-256. A parte pública viaja como o ponto comprimido em base64url, igual ao app Android.</summary>
public sealed class Identity : IDisposable
{
    static readonly BigInteger p = BigInteger.Parse("0ffffffff00000001000000000000000000000000ffffffffffffffffffffffff", System.Globalization.NumberStyles.HexNumber);
    static readonly BigInteger b = BigInteger.Parse("05ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b", System.Globalization.NumberStyles.HexNumber);

    readonly ECDiffieHellman key;
    public string Public { get; }

    public Identity(byte[]? kept = null)
    {
        key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        if (kept is not null) key.ImportPkcs8PrivateKey(kept, out _);
        var q = key.ExportParameters(false).Q;
        Public = Encode([(byte)(2 + (q.Y![^1] & 1)), .. q.X!]);
    }

    public byte[] Export() => key.ExportPkcs8PrivateKey();

    public static string Encode(byte[] raw) => Convert.ToBase64String(raw).Replace('+', '-').Replace('/', '_');
    public static byte[] Decode(string text) => Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));

    public static bool Valid(string peer) { try { _ = Point(peer); return true; } catch (Exception e) when (e is FormatException or CryptographicException) { return false; } }

    static ECPoint Point(string peer)
    {
        var raw = Decode(peer);
        if (raw.Length != 33 || raw[0] is not (2 or 3)) throw new CryptographicException("Chave inválida.");
        var x = new BigInteger(raw.AsSpan(1), true, true);
        if (x >= p) throw new CryptographicException("Chave inválida.");
        var square = (BigInteger.ModPow(x, 3, p) - 3 * x + b) % p;
        if (square < 0) square += p;
        var y = BigInteger.ModPow(square, (p + 1) / 4, p);
        if (y * y % p != square) throw new CryptographicException("Chave inválida.");
        if ((int)(y & 1) != raw[0] - 2) y = p - y;
        var bytes = y.ToByteArray(true, true);
        return new() { X = raw[1..], Y = [.. new byte[32 - bytes.Length], .. bytes] };
    }

    public byte[] Secret(string peer)
    {
        using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = Point(peer) });
        return key.DeriveRawSecretAgreement(other.PublicKey);
    }

    public void Dispose() => key.Dispose();

    internal static byte[] Derive(byte[] secret, string salt, string label) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, Encoding.UTF8.GetBytes(salt), Encoding.UTF8.GetBytes(label));
}

/// <summary>Uma direção de uma conexão: AES-256-GCM com contador. Registro fora de ordem ou alterado não abre.</summary>
sealed class Sealer(byte[] key) : IDisposable
{
    readonly AesGcm box = new(key, 16);
    ulong count;

    byte[] Next()
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), checked(count++));
        return nonce;
    }

    /// <summary>Cifra o tipo e o conteúdo em um registro só.</summary>
    internal byte[] Seal(byte kind, ReadOnlySpan<byte> body)
    {
        var plain = new byte[body.Length + 1];
        plain[0] = kind;
        body.CopyTo(plain.AsSpan(1));
        var record = new byte[plain.Length + 16];
        box.Encrypt(Next(), plain, record.AsSpan(0, plain.Length), record.AsSpan(plain.Length));
        return record;
    }

    internal byte[] Open(ReadOnlySpan<byte> record)
    {
        if (record.Length < 17) throw new CryptographicException("Registro inválido.");
        var plain = new byte[record.Length - 16];
        box.Decrypt(Next(), record[..^16], record[^16..], plain);
        return plain;
    }

    public void Dispose() => box.Dispose();
}

/// <summary>Mensagem avulsa, com número sorteado e texto associado.</summary>
static class Envelope
{
    internal static byte[] Seal(byte[] key, ReadOnlySpan<byte> plain, string about)
    {
        using var box = new AesGcm(key, 16);
        var packet = new byte[12 + plain.Length + 16];
        RandomNumberGenerator.Fill(packet.AsSpan(0, 12));
        box.Encrypt(packet.AsSpan(0, 12), plain, packet.AsSpan(12, plain.Length), packet.AsSpan(12 + plain.Length), Encoding.UTF8.GetBytes(about));
        return packet;
    }

    internal static byte[] Open(byte[] key, ReadOnlySpan<byte> packet, string about)
    {
        if (packet.Length < 28) throw new CryptographicException("Mensagem inválida.");
        using var box = new AesGcm(key, 16);
        var plain = new byte[packet.Length - 28];
        box.Decrypt(packet[..12], packet[12..^16], packet[^16..], plain, Encoding.UTF8.GetBytes(about));
        return plain;
    }
}
