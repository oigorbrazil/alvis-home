using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AlvisHome.Tests;

/// <summary>
/// Teclado, área de transferência e som de verdade do Windows. Mexe no que a pessoa está usando, então só roda nas máquinas
/// do GitHub, que são descartadas depois.
/// </summary>
static class Real
{
    internal static int Run(string where)
    {
        if (Environment.GetEnvironmentVariable("CI") is null) { Console.WriteLine("Só no GitHub: este teste usa o teclado e a área de transferência de verdade."); return 2; }
        shots = Directory.CreateDirectory(where).FullName; int code = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/AlvisHome;component/Styles.xaml") });
        var frame = new DispatcherFrame();
        app.Dispatcher.BeginInvoke(async () =>
        {
            try { await Task.Run(Board); await Task.Run(Sounds); await Keys(); Console.WriteLine("sistema: tudo certo"); code = 0; }
            catch (Exception e) { Console.WriteLine("FALHA no sistema: " + e); Snap("falha"); }
            frame.Continue = false;
        });
        Dispatcher.PushFrame(frame); return code;
    }
    static string shots = "";
    static void Snap(string name) { using var image = new DesktopScreen().Capture(0); if (image is null) return; using var data = new MemoryStream(); Images.Save(image.Data, image.Width, new(0, 0, image.Width, image.Height), 85, data); File.WriteAllBytes(Path.Combine(shots, name + ".jpg"), data.ToArray()); }

    static void Board()
    {
        var board = new SystemClipboard(); long before = board.Version;
        Check.That(board.Write(new("ação €😀\nsegunda linha")), "grava texto"); Check.That(board.Version != before, "a versão muda");
        Check.That(board.Read() is { Secret: false, Text: "ação €😀\r\nsegunda linha" }, "lê o texto, com o fim de linha do Windows");
        Check.That(board.Write(new Clip("senha-de-teste") { Secret = true }) && board.Read() is { Secret: true, Text: "senha-de-teste" }, "segredo continua marcado");
        using var data = new MemoryStream(); using (var draw = new Bitmap(40, 30)) { draw.SetPixel(3, 4, System.Drawing.Color.Red); draw.SetPixel(39, 29, System.Drawing.Color.Blue); draw.Save(data, ImageFormat.Png); }
        Check.That(board.Write(new(Image: data.ToArray())) && board.Read()!.Image!.AsSpan().SequenceEqual(data.ToArray()), "imagem igual");
        // Um programa que só conhece o formato antigo do Windows, nos dois sentidos.
        var thread = new Thread(() =>
        {
            var plain = System.Windows.Forms.Clipboard.GetImage() as Bitmap; Check.That(plain is { Width: 40, Height: 30 } && plain.GetPixel(3, 4).ToArgb() == System.Drawing.Color.Red.ToArgb(), "outro programa cola a imagem");
            using var other = new Bitmap(50, 20); other.SetPixel(7, 8, System.Drawing.Color.Lime); System.Windows.Forms.Clipboard.SetImage(other);
        }); thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        using (var back = new Bitmap(new MemoryStream(board.Read()!.Image!))) Check.That(back is { Width: 50, Height: 20 } && back.GetPixel(7, 8).ToArgb() == System.Drawing.Color.Lime.ToArgb(), "a imagem de outro programa");
        string file = Path.Combine(shots, "olá mundo.txt"); File.WriteAllText(file, "x");
        Check.That(board.Write(new(Files: [file])) && board.Read()!.Files is [var got] && got == file, "arquivos"); Console.WriteLine("ok    área de transferência");
    }

    static async Task Sounds()
    {
        var sound = new SystemSound(); var heard = new List<short>(); var queue = new SoundQueue(60, 5000);
        using var ear = sound.Listen(p => { lock (heard) heard.AddRange(p); });
        var tone = new short[48000 * 2 * 3]; for (int i = 0; i < tone.Length / 2; i++) tone[i * 2] = tone[i * 2 + 1] = (short)(Math.Sin(i * 440 * Math.Tau / 48000) * 9000);
        queue.Write(tone); using (sound.Play(queue)) await Task.Delay(3500);
        short[] all; lock (heard) all = [.. heard];
        // Estas máquinas podem não ter placa de som.
        if (all.Length < 48000) { Console.WriteLine($"      sem saída de som nesta máquina: não conferido ({all.Length} amostras)"); return; }
        int start = Array.FindIndex(all, v => Math.Abs((int)v) > 2000) & ~1; Check.That(start >= 0, "o som tocado foi ouvido");
        double pure = SoundTests.Purity(all.AsSpan(start + 9600, 96000), 440); Check.That(pure > .95, $"a mesma nota: {pure:0.000}"); Console.WriteLine($"ok    som tocado e ouvido pelo Windows (pureza {pure:0.000})");
    }

    static async Task Keys()
    {
        using var service = new FakeService(); await using var a = new Pc(service, "SALA"); await using var b = new Pc(service, "ESTÚDIO"); b.Answer = new(true, true, true); a.Node.Start(); b.Node.Start();
        await Check.Until(() => a.Node.State == NodeState.Online && a.Node.Devices.Length == 1 && b.Node.State == NodeState.Online, "aparelhos");
        var home = new MainWindow(a.Node); home.Show(); await home.Open(a.See("ESTÚDIO")); ViewerWindow? viewer = null;
        await Check.Until(() => (viewer = Application.Current.Windows.OfType<ViewerWindow>().FirstOrDefault())?.Shown is not null, "imagem"); await Task.Delay(500);
        void Tap(params int[] keys) { foreach (int key in keys) RemoteInput.Deliver(9, key, 0, 0); foreach (int key in keys.Reverse()) RemoteInput.Deliver(10, key, 0, 0); }
        var at = viewer!.Screen.PointToScreen(new(viewer.Screen.ActualWidth / 2, viewer.Screen.ActualHeight / 2)); RemoteInput.Deliver(1, (int)at.X, (int)at.Y, 0); RemoteInput.Deliver(2, 0, 0, 0); RemoteInput.Deliver(3, 0, 0, 0);
        await Check.Until(() => viewer.Grabs, $"o teclado está com a tela: ativa {viewer.IsActive}, foco {viewer.Screen.IsKeyboardFocused}"); await Task.Delay(300);
        async Task Got(string what, int[] keys, params (int, int)[] want)
        {
            b.Typed.Clear(); Tap(keys); (int, int)[] Now() => [.. b.Typed.Where(t => t.Op != 1).Select(t => (t.Op, t.X))];
            try { await Check.Until(() => Now().Length >= want.Length, "", 4); } catch (Exception) { }
            await Task.Delay(150); Check.That(Now().SequenceEqual(want), $"{what}: {string.Join(" ", want)}; veio {string.Join(" ", Now())}"); Check.That(viewer.IsActive, what + ": a janela continua na frente"); Console.WriteLine("ok    " + what);
        }
        await Got("letra", [65], (9, 65), (10, 65)); await Got("Esc", [0x1B], (9, 0x1B), (10, 0x1B));
        await Got("Win", [0x5B], (9, 0x5B), (10, 0x5B)); await Got("Win+D", [0x5B, 'D'], (9, 0x5B), (9, 'D'), (10, 'D'), (10, 0x5B));
        await Got("Shift e letra", [0xA0, 65], (9, 0xA0), (9, 65), (10, 65), (10, 0xA0)); await Got("Ctrl+V", [0xA2, 'V'], (9, 0xA2), (9, 'V'), (10, 'V'), (10, 0xA2));
        await Got("Alt+Tab", [0xA4, 0x09], (9, 0xA4), (9, 9), (10, 9), (10, 0xA4)); await Got("Alt+F4", [0xA4, 0x73], (9, 0xA4), (9, 0x73), (10, 0x73), (10, 0xA4));
        await Got("Ctrl+Esc", [0xA2, 0x1B], (9, 0xA2), (9, 0x1B), (10, 0x1B), (10, 0xA2)); await Got("Ctrl+Shift+Esc", [0xA2, 0xA0, 0x1B], (9, 0xA2), (9, 0xA0), (9, 0x1B), (10, 0x1B), (10, 0xA0), (10, 0xA2));
        Snap("teclas"); var note = new Window { Width = 300, Height = 200, Title = "outra", Content = new TextBox() }; note.Show(); note.Activate(); ((TextBox)note.Content).Focus(); await Task.Delay(500);
        Check.That(!viewer.Grabs, "fora da tela, o teclado é daqui"); b.Typed.Clear(); Tap(65); await Task.Delay(300); Check.Same(0, b.Typed.Count(t => t.Op == 9), "nada mais vai para lá"); Check.Same("a", ((TextBox)note.Content).Text.ToLowerInvariant(), "e chega aqui"); Console.WriteLine("ok    clicar fora devolve o teclado");
        note.Close(); viewer.Close(); home.Close();
    }
}
