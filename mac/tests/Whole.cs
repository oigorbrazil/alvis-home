using System.Diagnostics;
using System.Drawing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace AlvisHome.Tests;

/// <summary>Os testes com o macOS de verdade: o app pronto, falando com outro aparelho, e as janelas reais recebendo teclas reais.</summary>
static class Whole
{
    static string shots = "";
    static void Keep(Pixels image, string name)
    {
        using var data = new MemoryStream(); Images.Save(image.Data, image.Width, new(0, 0, image.Width, image.Height), 85, data);
        File.WriteAllBytes(Path.Combine(shots, name + ".jpg"), data.ToArray());
    }
    static void Snap(string name) { using var image = new DesktopScreen().Capture(0); if (image is not null) Keep(image, name); }

    /// <summary>Abre o app pronto, com o serviço falso e pastas próprias. É a tela do Mac do GitHub que aparece no outro lado.</summary>
    internal static async Task<int> Run(string file)
    {
        shots = Directory.CreateDirectory(Environment.GetEnvironmentVariable("ALVIS_HOME_IMAGENS") ?? Path.Combine(Path.GetTempPath(), "alvis-home-imagens")).FullName;
        string folder = Path.Combine(Path.GetTempPath(), "alvis-home-programa-" + Guid.NewGuid().ToString("N"));
        using var service = new FakeService(); Process? program = null;
        try
        {
            await using var other = new Pc(service, "OUTRO"); other.Node.Start();
            await Check.Until(() => other.Node.State == NodeState.Online, "o outro aparelho conecta");

            // Prepara as pastas do programa como se a pessoa já tivesse entrado e liberado o outro aparelho.
            string home = Path.Combine(folder, "home"), inbox = Path.Combine(folder, "recebidos");
            new Vault(Path.Combine(folder, "conta")).Save("sessao", Pc.Session(service, Users.Ana));
            new Settings(home) { Name = "PROGRAMA", Folder = inbox };
            var grants = new Grants(new Vault(home)); grants.Open(Users.Ana);
            await other.Node.Refresh();
            var me = service.Rows.Single(r => ((string)r["name"]!).StartsWith("OUTRO"));
            grants.Allow(new Device((string)me["id"]!, "OUTRO", (string)me["system"]!, DateTimeOffset.UtcNow, DeviceKind.Home, ((string)me["system"]!).Split('|')[3]), new(true, true, true));

            var clock = Stopwatch.StartNew();
            program = Open("--tray");
            await Check.Until(() => program.HasExited || other.Node.Devices.Any(d => d.Name == "PROGRAMA"), "o programa entra na conta", 60);
            Check.That(!program.HasExited, "o programa continua aberto");
            Console.WriteLine($"ok    abre e entra na conta em {clock.Elapsed.TotalSeconds:0.0} s");

            var data = new byte[9_000_000]; Random.Shared.NextBytes(data);
            var send = other.Node.Send(other.See("PROGRAMA"), [other.Make("foto da praia.jpg", data)]);
            await send.Finished.WaitAsync(TimeSpan.FromSeconds(40));
            Check.Same(TransferState.Done, send.State, "envio ao programa: " + send.Error);
            Check.That(File.ReadAllBytes(Path.Combine(inbox, "foto da praia.jpg")).AsSpan().SequenceEqual(data), "arquivo igual");
            Console.WriteLine($"ok    recebe um arquivo ({(send.Direct ? "direto" : "pelo serviço")})");

            if (Apple.SeesScreen)
            {
                await using var view = (PcViewing)await other.Node.View(other.See("PROGRAMA"), _ => { }, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
                int frames = 0; Frame? whole = null; view.Show = f => { if (!f.Jpeg.IsEmpty) { frames++; if (f.Whole) whole = f; } return Task.CompletedTask; };
                view.Quality = Quality.High; view.Refresh();
                await Check.Until(() => whole is not null, "a tela do Mac chega", 20);
                await Task.Delay(1500); whole = null; view.Refresh(); await Check.Until(() => whole is not null, "a tela do Mac chega outra vez", 20);
                File.WriteAllBytes(Path.Combine(shots, "programa-tela-no-outro-aparelho.jpg"), whole!.Value.Jpeg.ToArray());
                Console.WriteLine($"ok    mostra a tela: {whole.Value.Width}×{whole.Value.Height}, {whole.Value.Jpeg.Length / 1024} KB");
                if (Apple.UsesMouse)
                {
                    await Check.Until(() => view.Rights.Control, "mouse liberado");
                    var bounds = new DesktopScreen().Bounds(0); int before = 0; view.Pointed += () => Interlocked.Increment(ref before); clock.Restart();
                    for (int i = 0; i <= 60; i++) { view.Input(RemoteInput.Pointer(1, .2 + i * .005, .6)); await Task.Delay(25); }
                    await Task.Delay(200); var now = Apple.Mouse();
                    Check.That(Math.Abs(now.X - bounds.Width * .5) < 3 && Math.Abs(now.Y - bounds.Height * .6) < 3, $"ponteiro no lugar: {now}");
                    Console.WriteLine($"ok    move o mouse ({before / clock.Elapsed.TotalSeconds:0} posições do cursor por segundo, {(view.Pointer.Shape is null ? "sem desenho" : "com desenho")})");
                }
            }
            else Console.WriteLine("      sem permissão de gravação de tela: a imagem não foi conferida");

            using (var second = Open("--tray")) Check.That(second.WaitForExit(20000) && second.ExitCode == 0, "o segundo se fecha");
            Check.That(!program.HasExited, "o primeiro continua aberto");
            await Task.Delay(2500); Snap("programa-janela"); Console.WriteLine("ok    abrir de novo traz o que já estava aberto");

            Check.That(Apple.Tell(Apple.Tell(Apple.Class("NSRunningApplication"), "runningApplicationWithProcessIdentifier:", program.Id), "terminate") != 0, "o macOS conhece o programa");
            Check.That(program.WaitForExit(15000), "sai quando o macOS pede"); Check.Same(0, program.ExitCode, "código de saída");
            Console.WriteLine("ok    sai sem deixar nada aberto");
            return 0;
        }
        catch (Exception e) { Console.WriteLine("FALHA " + e); Snap("programa-falha"); return 1; }
        finally
        {
            if (program is { HasExited: false }) program.Kill();
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { }
        }

        Process Open(string how)
        {
            var start = new ProcessStartInfo(file, how) { UseShellExecute = false };
            start.Environment["ALVIS_HOME_TESTE"] = $"{service.Service.Url}|{service.Service.Key}|{folder}";
            return Process.Start(start)!;
        }
    }

    /// <summary>Janelas reais: o que chega de outro aparelho é digitado aqui, e o que se digita aqui chega ao outro.</summary>
    internal static int Real(string where)
    {
        shots = Directory.CreateDirectory(where).FullName; int code = 1;
        if (!Apple.UsesMouse) { Console.WriteLine("sem permissão de Acessibilidade: não conferido"); return 0; }
        AlvisHome.Program.Build().SetupWithoutStarting();
        using var over = new CancellationTokenSource();
        Dispatcher.UIThread.Post(async () =>
        {
            try { await Typing(); await Viewer(); Console.WriteLine("janelas: tudo certo"); code = 0; }
            catch (Exception e) { Console.WriteLine($"FALHA nas janelas: {e}"); Snap("janela-falha"); }
            over.Cancel();
        });
        Dispatcher.UIThread.MainLoop(over.Token);
        return code;
    }

    static void Tap(params int[] keys) { foreach (int key in keys) RemoteInput.Deliver(9, key, 0, 0); foreach (int key in keys.Reverse()) RemoteInput.Deliver(10, key, 0, 0); }
    static void Write(string text) { foreach (char c in text) RemoteInput.Deliver(11, c, 0, 0); }
    static void Press(PixelPoint at, int times = 1) { RemoteInput.Deliver(1, at.X, at.Y, 0); for (int i = 0; i < times; i++) { RemoteInput.Deliver(2, 0, 0, 0); RemoteInput.Deliver(3, 0, 0, 0); } }

    static async Task Typing()
    {
        var box = new TextBox { Width = 500, Height = 200, AcceptsReturn = true, FontSize = 24 };
        var window = new Window { Width = 560, Height = 280, Content = box, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen }; window.Show(); Machine.Call(true); await Task.Delay(1500);
        // No Mac, a posição das janelas e a do mouse usam a mesma medida.
        Press(box.PointToScreen(new(60, 30))); await Task.Delay(400); Check.That(box.IsFocused, "clique põe o foco no campo");
        async Task Reads(string want, string what) { await Check.Until(() => box.Text == want, $"{what}: “{want}”; está “{box.Text}”", 6); Console.WriteLine($"ok    {what}"); }
        Tap('O'); Tap(0xA0, 'L'); Tap(0x20); await Reads("oL ", "letras, Shift e espaço");
        Write("ação €"); await Reads("oL ação €", "letras prontas"); Write("😀"); await Reads("oL ação €😀", "emoji");
        Tap(0xA2, 'A'); await Task.Delay(200); Tap(0xA2, 'C'); await Task.Delay(200); Tap(0x27); Tap(0xA2, 'V'); await Reads("oL ação €😀oL ação €😀", "Ctrl vira Command: selecionar, copiar e colar");
        Tap(0xA2, 'A'); Tap(0x08); await Reads("", "apagar"); Write("uma palavra"); await Task.Delay(300); Press(box.PointToScreen(new(100, 25)), 2); await Task.Delay(300); Check.That(box.SelectedText.Trim() is "palavra", $"clique duplo escolhe a palavra: “{box.SelectedText}”"); Console.WriteLine("ok    clique duplo");
        Snap("janela-digitando"); window.Close();
    }

    static async Task Viewer()
    {
        using var service = new FakeService(); await using var a = new Pc(service, "MacBook da Ana"); await using var b = new Pc(service, "ESTÚDIO", monitors: 2); b.Answer = new(true, true, true);
        a.Node.Start(); b.Node.Start(); await Check.Until(() => a.Node.State == NodeState.Online && b.Node.State == NodeState.Online && a.Node.Devices.Length == 1, "aparelhos");
        var home = new MainWindow(a.Node); home.Show(); Machine.Call(true); await Task.Delay(1200); Snap("janela-painel");
        var search = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(home).OfType<TextBox>().First(); Press(search.PointToScreen(new(60, search.Bounds.Height / 2))); await Task.Delay(400);
        Check.That(search.IsFocused, "a busca, dentro da barra de título, recebe o clique"); Console.WriteLine("ok    clique na barra de título");
        await home.Open(a.See("ESTÚDIO")); var viewer = home.Viewers.Single(); await Check.Until(() => viewer.Shown is not null, "imagem"); await Task.Delay(800);
        viewer.Activate(); viewer.Screen.Focus(); await Task.Delay(500);
        async Task Got(string what, Action act, params (int, int, int, int)[] want)
        {
            b.Typed.Clear(); act(); (int, int, int, int)[] Now() => [.. b.Typed.Where(t => t.Op != 1).Select(t => (t.Op, t.X, 0, 0))];
            try { await Check.Until(() => Now().Length >= want.Length, "", 5); } catch (Exception) { }
            await Task.Delay(120); Check.That(Now().SequenceEqual(want), $"{what}: {string.Join(" ", want)}; veio {string.Join(" ", b.Typed)}"); Console.WriteLine($"ok    {what}");
        }
        await Got("tecla comum", () => Tap('A'), (9, 65, 0, 0), (10, 65, 0, 0));
        await Got("Shift e número viram o sinal", () => Tap(0xA0, '2'), (9, 0xA0, 0, 0), (11, '@', 0, 0), (10, 0xA0, 0, 0));
        await Got("⌘C vira Ctrl+C", () => Tap(0xA2, 'C'), (9, 0xA2, 0, 0), (9, 'C', 0, 0), (10, 'C', 0, 0), (10, 0xA2, 0, 0));
        await Got("Option+C escreve ç", () => Tap(0xA4, 'C'), (11, 'ç', 0, 0));
        await Got("acento e letra", () => { Tap(0xA4, 'E'); Tap('A'); }, (11, 'á', 0, 0));
        await Got("acento sozinho", () => { Tap(0xA4, 'E'); Tap(0x20); }, (11, '´', 0, 0));
        await Got("seta", () => Tap(0x25), (9, 0x25, 0, 0), (10, 0x25, 0, 0));
        await Got("clique", () => Press(viewer.Screen.PointToScreen(new(viewer.Screen.Bounds.Width / 2, viewer.Screen.Bounds.Height / 2))), (2, 0, 0, 0), (3, 0, 0, 0));
        await Got("Esc vai para lá", () => Tap(0x1B), (9, 0x1B, 0, 0), (10, 0x1B, 0, 0));
        // O que o macOS guardaria para si: trocar de programa, o Spotlight, esconder e sair.
        await Got("⌘Tab vira Alt+Tab", () => Tap(0xA2, 0x09), (9, 0xA2, 0, 0), (10, 0xA2, 0, 0), (9, 0xA4, 0, 0), (9, 9, 0, 0), (10, 9, 0, 0), (10, 0xA4, 0, 0));
        await Got("⌘Espaço abre o Iniciar", () => Tap(0xA2, 0x20), (9, 0xA2, 0, 0), (10, 0xA2, 0, 0), (9, 0x5B, 0, 0), (10, 0x5B, 0, 0));
        await Got("⌘Q não fecha o app daqui", () => Tap(0xA2, 'Q'), (9, 0xA2, 0, 0), (9, 'Q', 0, 0), (10, 'Q', 0, 0), (10, 0xA2, 0, 0));
        Check.That(viewer.IsActive, "a janela continua na frente"); Snap("janela-vendo-outro");

        // O aviso de que esta tela está sendo vista fica por cima de tudo.
        await HostBar.Show(b.Node, b.Node.Shown.Single()); var bar = HostBar.Open!; nint handle = bar.TryGetPlatformHandle()!.Handle;
        Check.Same(25, (int)Apple.Tell(handle, "level"), "aviso acima das janelas"); Check.That((Apple.Tell(handle, "collectionBehavior") & 1) == 1, "aviso em todas as mesas");
        await Task.Delay(300); Snap("janela-aviso"); Console.WriteLine("ok    aviso por cima das outras janelas");
        viewer.WindowState = WindowState.FullScreen; await Task.Delay(2500); Snap("janela-tela-cheia"); viewer.WindowState = WindowState.Normal; await Task.Delay(2000);
        b.Node.StopShowing(); await Check.Until(() => HostBar.Open is null, "aviso some"); viewer.Close();
        home.Go("settings"); await Task.Delay(600); Snap("janela-configuracoes"); home.Close(); Console.WriteLine("ok    tela cheia e configurações");
    }
}
