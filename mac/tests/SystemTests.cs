using System.Diagnostics;
using System.Drawing;
using Avalonia.Input;

namespace AlvisHome.Tests;

/// <summary>O que só existe no macOS. No Windows, estes testes passam sem conferir nada.</summary>
static class SystemTests
{
    #pragma warning disable CA1416
    static bool Skip(string why = "só no Mac") { if (OperatingSystem.IsMacOS()) return false; Console.WriteLine($"  ({why}: não conferido)"); return true; }

    static Task Nomes()
    {
        foreach (var (from, to) in new[] { ("a:b?.txt", "a_b_.txt"), ("fim. ", "fim"), ("CON.txt", "_CON.txt"), ("Café.txt", "Café.txt"), ("  ", "_") }) Check.Same(to, Here.Portable(from), from);
        Check.That(Here.Litter(".DS_Store") && Here.Litter("._foto.jpg") && !Here.Litter(".env"), "arquivos do Finder");
        return Task.CompletedTask;
    }

    static Task CaminhosDaConta()
    {
        string? policy = Environment.GetEnvironmentVariable("CODING_OPUS_POLICY"), test = Environment.GetEnvironmentVariable("ALVIS_HOME_TESTE");
        try
        {
            Environment.SetEnvironmentVariable("ALVIS_HOME_TESTE", "http://exemplo.test|chave|/tmp/x"); Environment.SetEnvironmentVariable("CODING_OPUS_POLICY", null);
            var places = App.Places(); Check.That(!places.Loopback && places.AccountHome.EndsWith(Path.Combine("coding-opus", "opus-account")), "endereço de fora é ignorado: " + places.AccountHome);
        }
        finally { Environment.SetEnvironmentVariable("CODING_OPUS_POLICY", policy); Environment.SetEnvironmentVariable("ALVIS_HOME_TESTE", test); }
        return Task.CompletedTask;
    }

    static Task SobreEsteMac()
    {
        if (Skip()) return Task.CompletedTask;
        Check.That(Apple.ComputerName() != "" && Here.Name == Apple.ComputerName(), "nome do Mac"); Check.That(!Apple.Locked(), "tela desbloqueada");
        Console.WriteLine($"  tela {Apple.SeesScreen}, mouse {Apple.UsesMouse}, telas {string.Join(" ", Apple.Displays().Select(d => Apple.Pixels(d)))}, macOS {Environment.OSVersion.Version}");
        Apple.StayAwake();
        return Task.CompletedTask;
    }

    static Task ArquivosSoDaPessoa()
    {
        if (Skip()) return Task.CompletedTask;
        string folder = Path.Combine(Path.GetTempPath(), "alvis-home-cofre-" + Guid.NewGuid().ToString("N"));
        try
        {
            var vault = new Vault(folder); vault.Save("sessao", new() { ["a"] = 1 });
            Check.Same(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(folder, "sessao.key")), "arquivo fechado"); Check.Same(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder), "pasta fechada");
            Check.That(File.ReadAllText(Path.Combine(folder, "sessao.key")).StartsWith('{'), "mesmo formato do Alvis para Mac");
            // Outro programa, com o SQLite dele, espera a mesma trava.
            string Other() { using var run = Process.Start(new ProcessStartInfo("/usr/bin/sqlite3", [Path.Combine(folder, "turn.sqlite3"), "BEGIN IMMEDIATE; SELECT 'livre'; ROLLBACK;"]) { RedirectStandardOutput = true, RedirectStandardError = true })!; return run.StandardOutput.ReadToEnd() + run.StandardError.ReadToEnd(); }
            using (vault.Take()) Check.That(Other().Contains("locked"), "trava vale para outro programa");
            Check.That(Other().Contains("livre"), "trava solta");
        }
        finally { Directory.Delete(folder, true); }
        return Task.CompletedTask;
    }

    static Task Rede()
    {
        Check.That(Network.Physical("? (192.168.0.1) at a0:b:c:1:2:3 on en0 ifscope [ethernet]") is { Length: > 0 }, "endereço do roteador"); Check.That(Network.Physical("? (10.0.0.9) at (incomplete) on en0") is null or [], "sem resposta");
        if (Skip()) return Task.CompletedTask;
        Console.WriteLine($"  marcas da rede: {Network.Marks("conta").Length}");
        return Task.CompletedTask;
    }

    static Task Imagens()
    {
        if (Skip()) return Task.CompletedTask;
        using var image = new Pixels(320, 200);
        for (int y = 0; y < 200; y++) for (int x = 0; x < 320; x++) image.Data[y * 320 + x] = y < 100 ? x < 160 ? 0xE02010 : 0x10C020 : x < 160 ? 0x2030E0 : 0xF0F0F0;
        void Right(Pixels from, string what)
        {
            foreach (var (x, y, want) in new[] { (.2, .2, 0xE02010), (.8, .2, 0x10C020), (.2, .8, 0x2030E0), (.8, .8, 0xF0F0F0) })
            {
                int got = from.Data[(int)(y * from.Height) * from.Width + (int)(x * from.Width)];
                Check.That(Enumerable.Range(0, 3).All(i => Math.Abs((got >> i * 8 & 255) - (want >> i * 8 & 255)) < 12), $"{what}: cor em {x};{y} era {want:X6} e veio {got & 0xFFFFFF:X6}");
            }
        }
        using var small = new Pixels(160, 100); Shrink.Run(image.Data, 320, 200, small.Data, 160, 100); Right(small, "reduzir");
        using var part = new MemoryStream(); Images.Save(image.Data, 320, new(0, 0, 160, 100), 80, part); using var whole = new MemoryStream(); Images.Save(image.Data, 320, new(0, 0, 320, 200), 80, whole);
        Check.That(part.Length < whole.Length && part.ToArray() is [0xFF, 0xD8, ..], "recortar");
        using var data = new MemoryStream(); Images.Save(image.Data, 320, new(0, 0, 320, 200), 80, data); Check.That(data.Length is > 500 and < 60000 && data.ToArray() is [0xFF, 0xD8, ..], "JPEG");
        return Task.CompletedTask;
    }

    static async Task Captura()
    {
        if (Skip()) return;
        if (!Apple.SeesScreen) { Console.WriteLine("  (sem permissão de gravação de tela: não conferido)"); return; }
        var screen = new DesktopScreen(); var clock = Stopwatch.StartNew();
        using var image = screen.Capture(0) ?? throw new Exception("sem imagem: " + screen.Problem);
        long first = clock.ElapsedMilliseconds; clock.Restart();
        for (int i = 0; i < 20; i++) { using var again = screen.Capture(0); Check.That(again is not null, "leituras seguidas: " + screen.Problem); }
        Console.WriteLine($"  {image.Width}×{image.Height}, primeira em {first} ms, depois {clock.ElapsedMilliseconds / 20} ms cada");
        Check.That(image.Data.Take(image.Width * image.Height).Distinct().Take(20).Count() == 20, "a imagem tem conteúdo");
        var bounds = screen.Bounds(0); Check.That(Math.Abs((double)image.Width / image.Height - (double)bounds.Width / bounds.Height) < .02, "proporção");
        Console.WriteLine($"  {(screen.Flowing ? "fluxo contínuo" : "fotos: " + screen.Problem)}");
        if (screen.Pointer is { } at) { var shape = screen.Shape(at.Shape); Console.WriteLine($"  cursor {(at.Visible ? "visível" : "escondido")} em {at.X};{at.Y}, desenho {(shape is null ? "desconhecido" : $"{shape.Width}×{shape.Height}, ponta {shape.HotX};{shape.HotY}, {shape.Data.Count(p => p != 0)} pontos pintados")}"); }
        using (var bare = screen.Capture(0, 0, false)) Check.That(bare is not null && bare.Size == image.Size, "sem o cursor");
        clock.Restart(); var frame = new ScreenEncoder(true).Encode(image, new(Quality.High), 1); Check.That(frame.Whole && frame.Jpeg.Length > 5000, "quadro"); Console.WriteLine($"  quadro de {frame.Jpeg.Length / 1024} KB em {clock.ElapsedMilliseconds} ms");
        Check.That(screen.Capture(9) is not null, "monitor que não existe cai no último"); screen.Rest(); await Task.Delay(500);
    }

    /// <summary>Os atalhos do macOS, com o aviso do ⌘ chegando antes ou depois da outra tecla.</summary>
    static Task AtalhosDoMac()
    {
        const ulong command = 0x100000, control = 0x40000;
        void Case(string what, string want, Action<RemoteKeys> act)
        {
            var sent = new List<string>(); act(new(p => sent.Add((p[0] == 9 ? "+" : "-") + p[1].ToString("X2")))); Check.Same(want, string.Join(" ", sent), what);
        }
        void Hold(RemoteKeys k) => k.Down(Key.LWin, KeyModifiers.Meta, null); void Free(RemoteKeys k) => k.Up(Key.LWin);
        foreach (bool late in new[] { false, true })
        {
            string on = late ? "" : "+A2 -A2 ";
            void Do(RemoteKeys k, bool mac, params ushort[] places) { if (!late) Hold(k); foreach (var place in places) { Check.That(k.Taken(place, command, true, mac) && k.Taken(place, command, false, mac), "fica com a tecla"); } if (late) Hold(k); }
            Case("⌘Tab em um PC", on + "+A4 +09 -09 -A4", k => { Do(k, false, 48); Free(k); });
            Case("⌘Tab Tab em um PC", on + "+A4 +09 -09 +09 -09 -A4", k => { Do(k, false, 48, 48); Free(k); });
            Case("⌘Espaço em um PC", on + "+5B -5B", k => { Do(k, false, 49); Free(k); });
            Case("⌘Tab em outro Mac", "+A2 +09 -09 -A2", k => { Do(k, true, 48); Free(k); });
            Case("⌘Q", "+A2 +51 -51 -A2", k => { Do(k, false, 12); Free(k); });
            Case("⌘Tab e depois ⌘C, sem soltar", on + "+A4 +09 -09 -A4 +A2 +43 -43 -A2", k => { Do(k, false, 48); k.Down(Key.C, KeyModifiers.Meta, "c"); Free(k); });
            Case("dois ⌘Tab", on + "+A4 +09 -09 -A4 " + on + "+A4 +09 -09 -A4", k => { Do(k, false, 48); Free(k); Do(k, false, 48); Free(k); });
        }
        Case("Control e seta", "+A3 +25 -25 -A3", k => { k.Taken(123, control, true, true); k.Down(Key.LeftCtrl, KeyModifiers.Control, null); k.Up(Key.LeftCtrl); });
        Case("o resto fica com o Mac", "", k => Check.That(!k.Taken(48, 0, true, false) && !k.Taken(3, command | control, true, false) && !k.Taken(8, command, true, false) && !k.Taken(123, command, true, false), "não pega"));
        return Task.CompletedTask;
    }

    static Task AreaDeTransferencia()
    {
        if (Skip()) return Task.CompletedTask;
        if (Environment.GetEnvironmentVariable("CI") is null) { Console.WriteLine("  (usa a área de transferência de verdade: só no GitHub)"); return Task.CompletedTask; }
        var board = new SystemClipboard(); long before = board.Version;
        Check.That(board.Write(new("ação €😀\nsegunda linha")), "grava texto"); Check.That(board.Version != before, "a versão muda");
        Check.That(board.Read() is { Secret: false, Text: "ação €😀\nsegunda linha" }, "lê texto");
        string Other(string program, string input, params string[] with) { using var run = Process.Start(new ProcessStartInfo(program, with) { RedirectStandardInput = true, RedirectStandardOutput = true, Environment = { ["LC_CTYPE"] = "UTF-8" } })!; run.StandardInput.Write(input); run.StandardInput.Close(); string said = run.StandardOutput.ReadToEnd(); run.WaitForExit(); return said; }
        Check.Same("ação €😀\nsegunda linha", Other("/usr/bin/pbpaste", ""), "outro programa cola"); Other("/usr/bin/pbcopy", "de outro programa"); Check.Same("de outro programa", board.Read()!.Text, "e copia");
        Check.That(board.Write(new Clip("senha-de-teste") { Secret = true }) && board.Read() is { Secret: true, Text: "senha-de-teste" }, "segredo continua marcado");
        string file = Path.Combine(Path.GetTempPath(), "olá mundo.txt"), photo = Path.Combine(Path.GetTempPath(), "alvis-home-foto.png"); File.WriteAllText(file, "x");
        Check.That(board.Write(new(Files: [file])) && board.Read()!.Files is [var got] && Path.GetFileName(got).Normalize() == "olá mundo.txt" && File.Exists(got), "arquivos");
        // Uma imagem que outro programa pôs lá.
        Other("/usr/sbin/screencapture", "", "-x", "-R0,0,40,30", photo);
        if (File.Exists(photo)) { var data = File.ReadAllBytes(photo); Check.That(board.Write(new(Image: data)) && board.Read()!.Image!.AsSpan().SequenceEqual(data), "imagem igual"); }
        Other("/usr/sbin/screencapture", "", "-x", "-c", "-R0,0,40,30"); Check.That(board.Read()!.Image is { Length: > 60 } shot && Clip.IsPng(shot), "imagem de outro programa"); File.Delete(file); File.Delete(photo);
        return Task.CompletedTask;
    }

    static async Task Som()
    {
        if (Skip()) return;
        if (!Apple.SeesScreen) { Console.WriteLine("  (sem permissão de gravação de tela: não conferido)"); return; }
        // Outro programa toca: o que o próprio Alvis Home toca fica de fora da leitura.
        string file = Path.Combine(Path.GetTempPath(), "alvis-home-tom.wav"); int many = 48000 * 3;
        using (var wav = new BinaryWriter(File.Create(file))) { wav.Write("RIFF"u8); wav.Write(36 + many * 4); wav.Write("WAVEfmt "u8); wav.Write(16); wav.Write((short)1); wav.Write((short)2); wav.Write(48000); wav.Write(192000); wav.Write((short)4); wav.Write((short)16); wav.Write("data"u8); wav.Write(many * 4); for (int i = 0; i < many; i++) { short v = (short)(Math.Sin(i * 440 * Math.Tau / 48000) * 9000); wav.Write(v); wav.Write(v); } }
        var sound = new SystemSound(); var heard = new List<short>(); using var ear = sound.Listen(p => { lock (heard) heard.AddRange(p); }); Check.That(ear is not null, "o macOS abre o som");
        using (var play = Process.Start(new ProcessStartInfo("/usr/bin/afplay", [file]) { RedirectStandardError = true })!) { if (!play.WaitForExit(10000)) play.Kill(); } await Task.Delay(300); File.Delete(file);
        short[] all; lock (heard) all = [.. heard]; int start = Array.FindIndex(all, v => Math.Abs((int)v) > 1000) & ~1;
        if (start < 0 || all.Length - start < 115200) Console.WriteLine($"  (chegaram {all.Length} amostras, sem o tom; este Mac pode não ter saída de som: não conferido)");
        else { double pure = SoundTests.Purity(all.AsSpan(start + 9600, 96000), 440); Console.WriteLine($"  tom ouvido, pureza {pure:0.000}"); Check.That(pure > .95, "a mesma nota"); }
        var queue = new SoundQueue(60, 2000); queue.Write(new short[48000 * 2]); using (var mouth = sound.Play(queue)) { await Task.Delay(700); Console.WriteLine($"  saída {(mouth is null ? "não existe" : $"aberta, faltam {queue.Waiting} ms de 1000")}"); Check.That(mouth is null || queue.Waiting < 900, "a saída toca"); }
    }

    static async Task Mouse()
    {
        if (Skip()) return;
        if (!Apple.UsesMouse) { Console.WriteLine("  (sem permissão de Acessibilidade: não conferido)"); return; }
        var input = new RemoteInput(RemoteInput.Deliver); var bounds = new DesktopScreen().Bounds(0);
        foreach (var (x, y) in new[] { (.25, .5), (.75, .4) })
        {
            input.Accept(RemoteInput.Pointer(1, x, y), bounds); await Task.Delay(150);
            var now = Apple.Mouse(); Check.That(Math.Abs(now.X - bounds.Width * x) < 3 && Math.Abs(now.Y - bounds.Height * y) < 3, $"ponteiro em {x};{y}: {now}");
        }
    }
}
