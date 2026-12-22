using System.Diagnostics;
using System.Drawing;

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
