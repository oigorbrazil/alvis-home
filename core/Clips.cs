using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace AlvisHome;

/// <summary>O que foi copiado: um texto, uma imagem em PNG ou arquivos deste aparelho.</summary>
public sealed record Clip(string Text = "", byte[]? Image = null, string[]? Files = null)
{
    /// <summary>Um gerenciador de senhas pediu para ninguém guardar isto. Só vai quando a pessoa manda colar.</summary>
    public bool Secret { get; init; }
    public bool Empty => Text == "" && Image is null && Files is not { Length: > 0 };

    /// <summary>Um byte de marcas (1 imagem, 2 segredo) e o conteúdo. Arquivos têm o caminho deles.</summary>
    internal byte[] Pack() => [(byte)((Image is null ? 0 : 1) | (Secret ? 2 : 0)), .. Image ?? Encoding.UTF8.GetBytes(Text.ReplaceLineEndings("\n"))];
    internal static Clip Unpack(ReadOnlySpan<byte> data) => new Clip() with
    {
        Secret = (data[0] & 2) != 0,
        Text = (data[0] & 1) != 0 ? "" : Encoding.UTF8.GetString(data[1..]),
        Image = (data[0] & 1) == 0 ? null : IsPng(data[1..]) ? data[1..].ToArray() : throw new IOException("A conexão foi alterada no caminho."),
    };
    internal static bool IsPng(ReadOnlySpan<byte> data) => data.Length > 8 && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
}

/// <summary>A área de transferência do sistema.</summary>
public interface IClipboard
{
    /// <summary>Muda a cada cópia. Consultar não lê o conteúdo.</summary>
    long Version { get; }
    /// <summary>Nulo quando outro programa está com ela aberta.</summary>
    Clip? Read();
    bool Write(Clip clip);
}

/// <summary>
/// Copiar e colar entre os dois lados de uma tela aberta com controle. O primeiro byte de cada registro diz o que ele é:
/// 0, quem vê quer copiar e colar; 2, o outro lado também sabe; 1, uma parte de uma cópia. As versões até a 1.3 ignoram os três.
/// </summary>
sealed class ClipFlow(ILink link, IClipboard board, Action<string>? tell = null)
{
    internal const byte Hello = 0, Part = 1, Yes = 2;
    internal const int Largest = 32 << 20, Online = 4 << 20;
    readonly Lock turn = new();
    long known = board.Version, waiting = -1; byte[]? building; int filled; byte[] arrived = []; long when;

    /// <summary>Conta também a cópia que já estava aqui antes de a tela abrir.</summary>
    internal ClipFlow Older() { known = -1; return this; }

    /// <summary>
    /// Manda a última cópia, uma vez só. Segredos e arquivos esperam a pessoa mandar colar; os arquivos voltam daqui,
    /// porque vão por um envio próprio.
    /// </summary>
    internal async Task<string[]?> Offer(bool paste, CancellationToken stop)
    {
        long now = board.Version;
        lock (turn) if (now == known && !(paste && now == waiting)) return null;
        if (board.Read() is not { } clip) return null;
        byte[] data;
        lock (turn)
        {
            (known, waiting) = (now, -1);
            if (clip.Empty) return null;
            if (!paste && (clip.Secret || clip.Files is not null)) { waiting = now; return null; }
            if (clip.Files is not null) return clip.Files;
            data = clip.Pack();
            // Um organizador de cópias pode gravar de novo o que acabou de chegar. Isso não volta.
            if (Environment.TickCount64 - when < 3000 && arrived.AsSpan().SequenceEqual(SHA256.HashData(data))) return null;
        }
        if (data.Length > (link.Direct ? Largest : Online)) { tell?.Invoke($"O que você copiou é grande demais para colar {(link.Direct ? "no outro aparelho" : "pela internet")}. Envie como arquivo."); return null; }
        int most = link.Direct ? 128 << 10 : RelayLink.Part - 64;
        for (int at = 0; at < data.Length; at += most)
        {
            var piece = data.AsSpan(at, Math.Min(most, data.Length - at)); var record = new byte[9 + piece.Length];
            record[0] = Part; BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(1), at); BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(5), data.Length);
            piece.CopyTo(record.AsSpan(9));
            await link.Send(Say.Clip, record, stop);
        }
        return null;
    }

    /// <summary>Uma parte que chegou. A última põe a cópia na área de transferência daqui.</summary>
    internal void Take(ReadOnlySpan<byte> body)
    {
        if (body.Length < 10) throw new IOException("A conexão foi alterada no caminho.");
        int at = BinaryPrimitives.ReadInt32LittleEndian(body[1..]), total = BinaryPrimitives.ReadInt32LittleEndian(body[5..]); var piece = body[9..];
        if (at == 0) (building, filled) = (total is > 1 and <= Largest ? new byte[total] : null, 0);
        if (building is null || at != filled || total != building.Length || piece.Length > total - at) throw new IOException("A conexão foi alterada no caminho.");
        piece.CopyTo(building.AsSpan(at)); filled += piece.Length;
        if (filled < total) return;
        var clip = Clip.Unpack(building);
        lock (turn)
        {
            (arrived, when, building) = (SHA256.HashData(building), Environment.TickCount64, null);
            board.Write(clip);
            // O que veio de lá não volta para lá.
            (known, waiting) = (board.Version, -1);
        }
    }
}

/// <summary>Uma área de transferência só deste programa. Os testes nunca tocam na da pessoa.</summary>
public sealed class QuietClipboard : IClipboard
{
    readonly Lock turn = new(); Clip now = new(); long version = 1;
    public long Version { get { lock (turn) return version; } }
    public Clip? Read() { lock (turn) return now; }
    public bool Write(Clip clip) { lock (turn) { now = clip; version++; return true; } }
}
