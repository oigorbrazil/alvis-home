namespace AlvisHome.Tests;

/// <summary>Uma placa de som de mentira: toca o que o teste manda e guarda o que sairia pela caixa.</summary>
sealed class FakeSound : ISound
{
    readonly List<Action<short[]>> ears = []; internal readonly List<short> Heard = []; internal int Mouths;
    internal int Ears { get { lock (ears) return ears.Count; } }
    sealed class Undo(Action what) : IDisposable { public void Dispose() => what(); }
    public IDisposable? Listen(Action<short[]> heard) { lock (ears) ears.Add(heard); return new Undo(() => { lock (ears) ears.Remove(heard); }); }
    public IDisposable? Play(SoundQueue queue)
    {
        Interlocked.Increment(ref Mouths); var over = new CancellationTokenSource();
        _ = Task.Run(async () => { var block = new short[960]; while (!over.IsCancellationRequested) { await Task.Delay(10); while (queue.Waiting > 0) { queue.Read(block); if (SoundWire.Silent(block)) break; lock (Heard) Heard.AddRange(block); } } });
        return new Undo(() => { Interlocked.Decrement(ref Mouths); over.Cancel(); });
    }
    internal void Emit(short[] piece) { lock (ears) foreach (var ear in ears) ear([.. piece]); }
    /// <summary>Um tom, em pedaços de 10 ms.</summary>
    internal async Task Tone(double hertz, int time, double loud = .5)
    {
        for (int at = 0; at < time / 10; at++) { var piece = new short[960]; for (int i = 0; i < 480; i++) piece[i * 2] = piece[i * 2 + 1] = (short)(Math.Sin((at * 480 + i) * hertz * Math.Tau / 48000) * loud * 32767); Emit(piece); await Task.Delay(8); }
    }
}

static class SoundTests
{
    /// <summary>Quanto do som está nesta nota, de 0 a 1.</summary>
    internal static double Purity(ReadOnlySpan<short> sound, double hertz)
    {
        double a = 0, b = 0, all = 0; int many = sound.Length / 2;
        for (int i = 0; i < many; i++) { double v = sound[i * 2]; a += v * Math.Cos(i * hertz * Math.Tau / 48000); b += v * Math.Sin(i * hertz * Math.Tau / 48000); all += v * v; }
        return all == 0 ? 0 : (a * a + b * b) * 2 / many / all;
    }

    static async Task Direto() => await Through(null);
    static async Task PelaInternet() => await Through(TimeSpan.Zero);
    static async Task Through(TimeSpan? limit)
    {
        var (service, a, b) = await HomeTests.Two(limit); using var _ = service; await using var __ = a; await using var ___ = b; b.Answer = new(true, true, false);
        await using var view = (PcViewing)await a.Node.View(a.See("ESTÚDIO"));
        await Check.Until(() => b.Sound.Ears == 1, "começa a ouvir com a tela aberta"); await b.Sound.Tone(440, 1500);
        short[] Now() { lock (a.Sound.Heard) return [.. a.Sound.Heard]; }
        await Check.Until(() => Now().Length > 48000 * 2 * 1.3, "o som chega inteiro: " + Now().Length, 6);
        var middle = Now().AsSpan(4800, 48000); double pure = Purity(middle, 440), peak = 0; foreach (short v in middle) peak = Math.Max(peak, v);
        Console.WriteLine($"  {(view.Direct ? "direto" : "pela internet")}: pureza {pure:0.000}, volume {peak / 32767:0.00}"); Check.That(pure > .95 && peak is > 15000 and < 18500, "a mesma nota e o mesmo volume");
        view.Sound = false; await Check.Until(() => b.Sound.Ears == 0, "desligar para a leitura lá"); view.Sound = true; await Check.Until(() => b.Sound.Ears == 1, "e volta");
        await view.DisposeAsync(); await Check.Until(() => b.Sound.Ears == 0 && a.Sound.Mouths == 0, "fechar a tela solta o som nos dois lados");
        Check.That(service.Largest < 256 * 1024, "dentro do limite do serviço");
    }

    static async Task DesligadoFicaDesligado()
    {
        var (service, a, b) = await HomeTests.Two(); using var _ = service; await using var __ = a; await using var ___ = b; a.Node.Settings.Sound = false;
        await using var view = (PcViewing)await a.Node.View(a.See("ESTÚDIO")); await Task.Delay(500); Check.Same(0, b.Sound.Ears, "ninguém ouve");
    }

    static async Task SilencioNaoGastaRede()
    {
        var (service, a, b) = await HomeTests.Two(TimeSpan.Zero); using var _ = service; await using var __ = a; await using var ___ = b;
        await using var view = (PcViewing)await a.Node.View(a.See("ESTÚDIO")); await Check.Until(() => b.Sound.Ears == 1, "ouvindo"); for (int i = 0; i < 100; i++) b.Sound.Emit(new short[960]);
        await Task.Delay(500); Check.Same(0, a.Sound.Mouths, "nada foi mandado");
    }

    static Task Fila()
    {
        var queue = new SoundQueue(50, 200); var out1 = new short[960]; short[] Ten(short v) { var p = new short[960]; Array.Fill(p, v); return p; }
        queue.Write(Ten(1)); queue.Read(out1); Check.Same((short)0, out1[0], "espera juntar"); for (short i = 2; i <= 5; i++) queue.Write(Ten(i));
        for (short i = 1; i <= 5; i++) { queue.Read(out1); Check.That(out1.All(v => v == i), $"em ordem, {i}"); }
        for (short i = 1; i <= 50; i++) { queue.Write(Ten(i)); Check.That(queue.Waiting <= 200, "nunca passa do limite"); }
        int guard = 0; do queue.Read(out1); while (queue.Waiting > 0 && guard++ < 30); Check.Same((short)50, out1[0], "o mais novo fica");
        queue.Write(Ten(9)); Thread.Sleep(130); queue.Read(out1); Check.Same((short)9, out1[0], "um som curtinho também toca");
        return Task.CompletedTask;
    }
}
