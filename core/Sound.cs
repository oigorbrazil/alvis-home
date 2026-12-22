using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>O som do sistema: o que toca neste aparelho e a saída dele. Sempre 48 mil amostras por segundo, em dois canais. O microfone nunca é usado.</summary>
public interface ISound
{
    /// <summary>Entrega o que está tocando até ser solto. Nulo quando o sistema não deixa.</summary>
    IDisposable? Listen(Action<short[]> heard);
    /// <summary>Toca o que estiver na fila até ser solto. Nulo quando não há saída de som.</summary>
    IDisposable? Play(SoundQueue queue);
}

/// <summary>
/// O som que chegou e ainda não tocou. Junta um pouco antes de começar, para um atraso da rede não virar um estalo, e joga
/// fora o que passar do limite, para o som não ficar cada vez mais atrás da imagem.
/// </summary>
public sealed class SoundQueue(int ready, int most)
{
    internal const int Rate = 48000;
    readonly Lock turn = new(); readonly short[] ring = new short[most * (Rate / 1000) * 2];
    readonly int least = ready * Rate / 1000 * 2; int start, count; bool playing; long since;

    public int Waiting { get { lock (turn) return count / 2 * 1000 / Rate; } }

    public void Write(ReadOnlySpan<short> sound)
    {
        lock (turn)
        {
            if (sound.Length > ring.Length) sound = sound[^ring.Length..];
            if (count + sound.Length > ring.Length)
            {
                int drop = Math.Min(count, (count + sound.Length - Math.Max(least, sound.Length)) & ~1);
                start = (start + drop) % ring.Length; count -= drop;
            }
            if (count == 0) since = Environment.TickCount64;
            int end = (start + count) % ring.Length, first = Math.Min(sound.Length, ring.Length - end);
            sound[..first].CopyTo(ring.AsSpan(end)); sound[first..].CopyTo(ring); count += sound.Length;
        }
    }

    /// <summary>Enche tudo, com silêncio no que faltar.</summary>
    public void Read(Span<short> into)
    {
        lock (turn)
        {
            // Um som muito curto nunca enche a reserva; ele toca assim mesmo, pouco depois.
            if (!playing) playing = count >= least || count > 0 && Environment.TickCount64 - since > 2 * ready;
            int take = playing ? Math.Min(into.Length, count) : 0, first = Math.Min(take, ring.Length - start);
            ring.AsSpan(start, first).CopyTo(into); ring.AsSpan(0, take - first).CopyTo(into[first..]); into[take..].Clear();
            start = (start + take) % ring.Length; count -= take;
            if (take < into.Length) playing = false;
        }
    }
}

/// <summary>
/// O som em registros. De quem vê: 0 e se quer ouvir. De quem mostra: 1, o formato e o som. Formato 0, na rede local: as
/// amostras como são. Formato 1, pela internet: um canal, 24 mil amostras por segundo, 4 bits cada (IMA ADPCM), 12 KB por segundo.
/// </summary>
static class SoundWire
{
    static readonly int[] move = [-1, -1, -1, -1, 2, 4, 6, 8];
    static readonly int[] steps =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
        724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ];

    internal static byte[] Ask(bool on) => [0, (byte)(on ? 1 : 0)];
    internal static bool Silent(ReadOnlySpan<short> sound) => !sound.ContainsAnyExcept((short)0);

    static int Next(int code, ref int last, ref int index)
    {
        int step = steps[index], change = step >> 3;
        if ((code & 1) != 0) change += step >> 2; if ((code & 2) != 0) change += step >> 1; if ((code & 4) != 0) change += step;
        last = Math.Clamp(last + ((code & 8) != 0 ? -change : change), short.MinValue, short.MaxValue);
        index = Math.Clamp(index + move[code & 7], 0, steps.Length - 1);
        return last;
    }

    /// <summary>O passo da compressão continua de um registro para o outro.</summary>
    internal sealed class Packer(bool direct)
    {
        int last, index;
        internal byte[] Pack(ReadOnlySpan<short> sound)
        {
            if (direct) return [1, 0, .. MemoryMarshal.AsBytes(sound)];
            int many = sound.Length / 4 & ~1; var data = new byte[5 + many / 2];
            (data[0], data[1]) = (1, 1); BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(2), (short)last); data[4] = (byte)index;
            for (int i = 0; i < many; i++)
            {
                int now = (sound[i * 4] + sound[i * 4 + 1] + sound[i * 4 + 2] + sound[i * 4 + 3]) / 4, step = steps[index], far = now - last, code = far < 0 ? 8 : 0; far = Math.Abs(far);
                if (far >= step) { code |= 4; far -= step; } if (far >= step >> 1) { code |= 2; far -= step >> 1; } if (far >= step >> 2) code |= 1;
                Next(code, ref last, ref index);
                data[5 + i / 2] |= (byte)(code << (i % 2 * 4));
            }
            return data;
        }
    }

    internal sealed class Unpacker
    {
        int before;
        internal short[] Unpack(ReadOnlySpan<byte> body)
        {
            if (body is [1, 0, .. var plain] && plain.Length % 4 == 0) return MemoryMarshal.Cast<byte, short>(plain).ToArray();
            if (body.Length < 5 || body[0] != 1 || body[1] != 1 || body[4] >= steps.Length) throw new IOException("A conexão foi alterada no caminho.");
            int last = BinaryPrimitives.ReadInt16LittleEndian(body[2..]), index = body[4]; var made = new short[(body.Length - 5) * 8];
            for (int i = 0; i < made.Length / 4; i++)
            {
                int now = Next(body[5 + i / 2] >> (i % 2 * 4) & 15, ref last, ref index);
                made[i * 4] = made[i * 4 + 1] = (short)((before + now) / 2); made[i * 4 + 2] = made[i * 4 + 3] = (short)now; before = now;
            }
            return made;
        }
    }
}

/// <summary>Manda o som deste aparelho para quem vê a tela.</summary>
sealed class SoundFlow(ILink link, ISound sound) : IDisposable
{
    readonly System.Threading.Channels.Channel<short[]> heard = System.Threading.Channels.Channel.CreateBounded<short[]>(new System.Threading.Channels.BoundedChannelOptions(50) { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
    IDisposable? ear;

    internal async Task Run(CancellationToken over)
    {
        var packer = new SoundWire.Packer(link.Direct); var joined = new List<short>(); int quiet = SoundQueue.Rate;
        // Na rede local, a cada 10 ms ou mais. Pela internet, cinco registros por segundo, por causa do limite de mensagens.
        int block = SoundQueue.Rate / (link.Direct ? 100 : 5) * 2;
        ear = await Task.Run(() => sound.Listen(piece => heard.Writer.TryWrite(piece)), over);
        if (ear is null) return;
        await foreach (var piece in heard.Reader.ReadAllAsync(over))
        {
            // Silêncio não é enviado, mas o fim de um som vai inteiro.
            quiet = SoundWire.Silent(piece) ? Math.Min(quiet + piece.Length, SoundQueue.Rate) : 0;
            if (quiet > SoundQueue.Rate / 2) { joined.Clear(); continue; }
            joined.AddRange(piece);
            if (joined.Count < block) continue;
            int whole = joined.Count & ~7; var data = packer.Pack(CollectionsMarshal.AsSpan(joined)[..whole]); joined.RemoveRange(0, whole);
            await link.Send(Say.Sound, data, over);
        }
    }

    public void Dispose() { ear?.Dispose(); heard.Writer.TryComplete(); }
}

/// <summary>Nenhum som entra nem sai. Para os testes.</summary>
public sealed class QuietSound : ISound
{
    public IDisposable? Listen(Action<short[]> heard) => null;
    public IDisposable? Play(SoundQueue queue) => null;
}
