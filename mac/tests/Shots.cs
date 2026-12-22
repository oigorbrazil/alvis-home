using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AlvisHome.Tests;

/// <summary>
/// Usa a interface de verdade com aparelhos de mentira: clica, confere o resultado e grava cada tela em PNG.
/// As janelas existem só na memória e nenhuma tela real é lida.
/// </summary>
static class Shots
{
    static string folder = "";
    static readonly List<string> opened = [];
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new() { UseHeadlessDrawing = false }).With(AlvisHome.Program.Fonts);

    internal static int Run(string where)
    {
        folder = Directory.CreateDirectory(where).FullName;
        Ui.Opener = words => opened.Add(string.Join(" ", words)); Machine.Stand = (true, true);
        LoginStart.Folder = Path.Combine(folder, "inicio");
        try
        {
            using var session = HeadlessUnitTestSession.StartNew(typeof(Shots));
            session.Dispatch(async () => { await All(); await Task.Delay(50); return 0; }, CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine("telas: tudo certo"); return 0;
        }
        catch (Exception e) { Console.WriteLine($"FALHA nas telas: {e}"); return 1; }
    }

    static async Task Calm(int time = 60) { await Task.Delay(time); await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }

    static async Task Shot(Window window, string name)
    {
        await Calm(260);
        using var frame = window.CaptureRenderedFrame() ?? throw new Exception("sem imagem de " + name);
        frame.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    static IEnumerable<T> Every<T>(Visual from) where T : Visual => from.GetVisualDescendants().OfType<T>().Where(v => v.IsEffectivelyVisible);
    static T Find<T>(Visual from, string name) where T : Control => Every<T>(from).LastOrDefault(b => AutomationProperties.GetName(b)?.StartsWith(name) == true) ?? throw new Exception($"não achei “{name}” na tela. Há: {Words(from)}");
    static void Click(Visual from, string name)
    {
        var button = Find<Button>(from, name);
        Check.That(button.IsEffectivelyEnabled, name + " disponível");
        if (button is CheckBox box) box.IsChecked = box.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static string Words(Visual from) => string.Join(" ", Every<TextBlock>(from).Select(t => t.Text));
    static Task Sees(Visual from, string text) => Check.Until(() => Words(from).Contains(text), $"“{text}” na tela. Há: {Words(from)}", 12);

    static MainWindow Home(Pc pc, double width = 1120, double height = 740)
    {
        var window = new MainWindow(pc.Node) { Width = width, Height = height };
        pc.Node.Ask = (request, stop) => Dispatcher.UIThread.InvokeAsync(() => window.AskAccess(request, stop));
        pc.Node.Warn = showing => Dispatcher.UIThread.InvokeAsync(() => HostBar.Show(pc.Node, showing));
        window.Show(); return window;
    }

    static async Task All()
    {
        using var service = new FakeService();
        Look.Apply("light", 1);

        // Login ---------------------------------------------------------------------------------------------
        await using (var fresh = new Pc(service, "NOVO", signed: false))
        {
            var login = Home(fresh, 980, 720); fresh.Node.Start();
            await Sees(login, "Continuar com Google"); await Shot(login, "01-entrar");
            Find<TextBox>(login, "Seu e-mail").Text = "ana@exemplo.test"; Click(login, "Receber um código");
            await Sees(login, "Digite o código"); await Shot(login, "02-codigo");
            Find<TextBox>(login, "Código do e-mail").Text = "111111"; Click(login, "Entrar"); await Sees(login, "não aceitou este código");
            Find<TextBox>(login, "Código do e-mail").Text = FakeService.Pin; Click(login, "Entrar");
            await Sees(login, "A casa ainda está vazia"); await Check.Until(() => !Words(login).Contains("não aceitou"), "erro do login some"); await Shot(login, "03-vazio");
            Click(login, "Adicionar aparelho"); await Sees(login, "ana@exemplo.test"); await Shot(login, "04-adicionar"); Click(login, "Fechar"); login.Close();
            await fresh.Node.Leave();
        }

        // Painel --------------------------------------------------------------------------------------------
        await using var a = new Pc(service, "MacBook da Ana"); await using var b = new Pc(service, "ESTÚDIO", monitors: 2); await using var c = new Pc(service, "NOTEBOOK DA ANA", net: "outra");
        void Row(string name, string system, double minutes) { lock (service.Rows) service.Rows.Add(new() { ["id"] = Guid.NewGuid().ToString(), ["user_id"] = Users.Ana, ["name"] = name, ["system"] = system, ["seen_at"] = DateTimeOffset.UtcNow.AddMinutes(-minutes).ToString("O") }); }
        Row("Celular da Ana", "Android|op1|" + new Identity().Public, 1); Row("ESCRITÓRIO", "Windows Home|auto|op1|" + new Identity().Public, 190); Row("Computador antigo com um nome bem comprido", "Windows 11", 9000);
        a.Node.Start(); b.Node.Start(); c.Node.Start();
        var home = Home(a); var studio = Home(b, 900, 700);
        await Check.Until(() => a.Node.Devices.Length == 5 && b.Node.Devices.Length == 5 && a.Node.State == NodeState.Online, "painel completo");
        await a.Node.Refresh(); await Sees(home, "Disponível · na sua rede");
        await Shot(home, "05-painel-sem-previas");

        // Sem as permissões do macOS -------------------------------------------------------------------------
        Machine.Stand = (false, false); studio.Redraw(); await Sees(studio, "o macOS pede uma permissão"); await Shot(studio, "05b-falta-permissao");
        Click(studio, "Liberar"); await Sees(studio, "Mostrar a tela deste Mac"); await Shot(studio, "05c-como-liberar");
        Click(studio, "Abrir Ajustes"); await Sees(studio, "Reabrir o Alvis Home"); Check.That(opened.Last().EndsWith("Privacy_ScreenCapture"), "abre o ajuste certo"); Click(studio, "Depois");
        Click(studio, "Agora não"); await Check.Until(() => !Words(studio).Contains("pede uma permissão"), "lembrete some"); Machine.Stand = (true, true);

        // Pedir, liberar e ver --------------------------------------------------------------------------------
        Click(home, "ESTÚDIO. ");
        await Check.Until(() => home.Viewers.Length == 1, "janela da tela"); var viewer = home.Viewers[0]; await Sees(viewer, "Confirme em ESTÚDIO"); await Shot(viewer, "06-esperando");
        await Sees(studio, "Liberar MacBook da Ana?"); await Shot(studio, "07-pedido");
        Click(studio, "Liberar");
        await Check.Until(() => viewer.Shown is not null, "imagem do outro aparelho"); await Sees(viewer, "Direto na rede"); await Task.Delay(1200);
        await Shot(viewer, "08-vendo"); await Shot(HostBar.Open!, "09-aviso");
        Check.That(b.Node.Grants.All.Single().Rights == new Rights(true, true, true), "tudo já vem liberado"); Check.That(!Words(viewer).Contains("Mouse e teclado"), "sem o botão antigo");
        // Cursor do outro aparelho e quadros por segundo -------------------------------------------------------
        b.Screen.Spot = new(true, 960, 540, 100); await Check.Until(() => viewer.Ghosted.IsVisible, "o cursor de lá aparece"); await Calm(200);
        Check.That(Math.Abs(Canvas.GetLeft(viewer.Ghosted) + viewer.Ghosted.Width / 32 - viewer.Screen.Bounds.Width / 2) < 2 && viewer.Ghosted.Width >= 32, "no meio da imagem e em tamanho visível"); Check.That(viewer.Screen.Cursor is not null, "o daqui vira um ponto");
        await Shot(viewer, "08b-cursor");
        Find<ComboBox>(viewer, "Quadros por segundo").SelectedIndex = 3; Check.That(a.Node.Settings.Fps == 60 && viewer.Viewing is PcViewing { Limit: 60 }, "60 fps escolhido e guardado");
        b.Screen.Rolling = true; await Task.Delay(2600); double rate = ((PcViewing)viewer.Viewing!).Fps; Console.WriteLine($"  janela a {rate:0} quadros por segundo, tela inteira rolando");
        Check.That(rate > 8, "ritmo na janela"); await Shot(viewer, "08c-60fps"); b.Screen.Rolling = false; b.Screen.Step++; await Task.Delay(300);
        await Control(viewer, b);
        Click(viewer, "Desligar o som"); Check.That(!a.Node.Settings.Sound && viewer.Viewing is PcViewing { Sound: false }, "som desligado"); await Shot(viewer, "08d-sem-som"); Click(viewer, "Ligar o som"); Check.That(a.Node.Settings.Sound, "e ligado");
        b.Node.Grants.Change(a.Node.Id, new(true, true, false)); await Sees(viewer, "Só a imagem e o som"); await Shot(viewer, "08e-sem-controle");
        b.Node.Grants.Change(a.Node.Id, new(true, true, true)); await Check.Until(() => !Words(viewer).Contains("Só a imagem"), "controle de volta");
        Click(viewer, "Monitor"); await Task.Delay(500);
        await Sees(studio, "MacBook da Ana está vendo esta tela"); await Shot(studio, "10-sendo-visto");
        Click(studio, "Parar"); await Sees(viewer, "A tela foi encerrada"); await Shot(viewer, "11-encerrada");
        await Check.Until(() => HostBar.Open is null, "aviso some"); viewer.Close();

        // Celular -------------------------------------------------------------------------------------------
        Click(home, "Celular da Ana"); await Check.Until(() => home.Viewers.Length == 1, "janela do celular"); var phone = home.Viewers[0]; await Sees(phone, "Mostrar minha tela em MacBook da Ana · Home”"); await Shot(phone, "12-celular"); phone.Close();

        // Arquivos ------------------------------------------------------------------------------------------
        var film = a.Make("Viagem para a praia.mp4", new byte[41_000_000]); var note = a.Make("notas.txt", [1, 2, 3]);
        await home.Send(a.See("ESTÚDIO"), [note]); await Sees(home, "notas.txt enviado");
        a.Board.Write(new("um texto copiado")); await home.SendCopied(a.See("ESTÚDIO")); await Sees(home, "Texto copiado.txt enviado"); Check.Same("um texto copiado", b.Board.Read()!.Text, "pronto para colar lá");
        c.Answer = null; await home.Send(a.See("NOTEBOOK DA ANA"), [note]); await Sees(home, "não liberou o acesso");
        a.Node.ClearTransfers();
        _ = home.Send(a.See("ESTÚDIO"), [film, note]); await Check.Until(() => a.Node.Transfers.All(t => !t.Active), "envio");
        Click(home, "Transferências"); await Sees(home, "2 itens enviados para ESTÚDIO"); await Sees(home, "concluído"); await Shot(home, "13-transferencias");
        Click(studio, "Transferências"); await Sees(studio, "Mostrar na pasta"); await Shot(studio, "14-recebidos");
        Click(studio, "Mostrar"); Check.That(opened.Last().StartsWith("-R "), "mostra no Finder");

        // As outras páginas -----------------------------------------------------------------------------------
        Click(home, "Histórico"); await Sees(home, "Hoje"); await Shot(home, "15-historico");
        Machine.Stand = (true, false); Click(studio, "Configurações"); await Sees(studio, "Quem pode acessar este Mac"); await Shot(studio, "16-configuracoes");
        var scroll = Every<ScrollViewer>(studio).First(s => s.Extent.Height > s.Viewport.Height); scroll.Offset = new(0, 420); await Shot(studio, "16b-configuracoes"); scroll.Offset = new(0, 5000); await Shot(studio, "16c-configuracoes"); scroll.Offset = default; await Calm();
        Click(studio, "Mudar o acesso de MacBook da Ana"); await Sees(studio, "O que MacBook da Ana pode fazer"); Click(studio, "Cancelar"); Machine.Stand = (true, true);

        // Painel com prévias: favoritos, abas, busca e lista ---------------------------------------------------
        Click(home, "Início"); await Calm(200); Click(home, "Pôr ESTÚDIO nos favoritos"); home.Hush(); await Calm(700); await Shot(home, "17-painel");
        int Cards() => Every<DeviceCard>(home).Count();
        Click(home, "Favoritos, 1"); await Calm(200); Check.Same(1, Cards(), "um favorito");
        Click(home, "Na rede, 1"); await Calm(200); Check.Same(1, Cards(), "um na rede");
        Click(home, "Todos, 5"); Find<TextBox>(home, "Buscar").Text = "estudio"; await Calm(200); Check.Same("ESTÚDIO", Every<DeviceCard>(home).Single().Device.Name, "busca sem acento");
        Find<TextBox>(home, "Buscar").Text = "geladeira"; await Sees(home, "Nenhum aparelho com esse nome"); Find<TextBox>(home, "Buscar").Text = "";
        await Calm(200); var card = Every<DeviceCard>(home).First(d => d.Device.Name == "ESTÚDIO"); var menu = card.Menu(); menu.ShowAt(card); await Shot(home, "17b-menu"); menu.Hide();
        Click(home, "Ver em lista"); await Calm(200); await Shot(home, "18-lista");
        Look.Apply("dark", 1); await Shot(home, "19-lista-escuro"); Click(home, "Ver em cartões"); await Shot(home, "20-painel-escuro");
        Check.Same(0, ((Avalonia.Media.ISolidColorBrush)Find<Button>(home, "Histórico").Background!).Color.A, "só a página atual fica marcada");
        await Shot(studio, "21-configuracoes-escuro");
        home.Width = 560; await Shot(home, "22-estreito-escuro");
        Look.Apply("light", 1.5); home.Width = 1120; await Shot(home, "23-texto-150"); Look.Apply("light", 1);

        // Fechar esconde quando a pessoa quer; o próprio programa fecha de verdade -------------------------------
        // Mudança de chave e remoção ---------------------------------------------------------------------------
        lock (service.Rows) service.Rows.Single(r => (string)r["id"]! == b.Node.Id)["system"] = "Windows Home|auto|op1|" + new Identity().Public;
        await a.Node.Refresh(); _ = home.Send(a.See("ESTÚDIO"), [note]); await Sees(home, "ESTÚDIO está diferente"); await Shot(home, "24-chave-mudou"); Click(home, "Cancelar");
        lock (service.Rows) service.Rows.RemoveAll(r => (string)r["id"]! == a.Node.Id);
        await a.Node.Refresh(); await Sees(home, "foi tirado da conta"); await Shot(home, "25-removido"); Click(home, "Conectar de novo"); await Sees(home, "Disponível · ");
        home.Close(); studio.Close();
    }

    /// <summary>Mouse e teclado chegam ao outro aparelho nos códigos certos.</summary>
    static async Task Control(ViewerWindow viewer, Pc other)
    {
        viewer.Activate(); viewer.Screen.Focus(); other.Typed.Clear();
        async Task Got(string what, params (int, int, int, int)[] want)
        {
            await Check.Until(() => other.Typed.Count >= want.Length, $"{what}: chegou {string.Join(" ", other.Typed)}", 5); await Task.Delay(60);
            Check.That(other.Typed.ToArray().SequenceEqual(want), $"{what}: {string.Join(" ", want)}; veio {string.Join(" ", other.Typed)}"); other.Typed.Clear();
        }
        void Tap(Key key, PhysicalKey place, string? text, RawInputModifiers with = 0) { viewer.KeyPress(key, with, place, text); viewer.KeyRelease(key, with, place, text); }
        Tap(Key.A, PhysicalKey.A, "a"); await Got("letra", (9, 65, 0, 0), (10, 65, 0, 0));
        Tap(Key.D2, PhysicalKey.Digit2, "@", RawInputModifiers.Shift); viewer.KeyTextInput("@"); await Got("sinal", (11, '@', 0, 0));
        viewer.KeyPress(Key.LWin, RawInputModifiers.Meta, PhysicalKey.MetaLeft, null); viewer.KeyPress(Key.C, RawInputModifiers.Meta, PhysicalKey.C, "c"); viewer.KeyRelease(Key.LWin, 0, PhysicalKey.MetaLeft, null);
        await Got("copiar", (9, 0xA2, 0, 0), (9, 'C', 0, 0), (10, 'C', 0, 0), (10, 0xA2, 0, 0));
        viewer.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null); Tap(Key.C, PhysicalKey.C, "ç", RawInputModifiers.Alt); viewer.KeyTextInput("ç"); viewer.KeyRelease(Key.LeftAlt, 0, PhysicalKey.AltLeft, null); await Got("cedilha", (11, 'ç', 0, 0));
        viewer.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null); Tap(Key.Tab, PhysicalKey.Tab, "\t", RawInputModifiers.Alt); viewer.KeyRelease(Key.LeftAlt, 0, PhysicalKey.AltLeft, null); await Got("Alt+Tab", (9, 0xA4, 0, 0), (9, 9, 0, 0), (10, 9, 0, 0), (10, 0xA4, 0, 0));
        Tap(Key.OemTilde, PhysicalKey.Backquote, "~"); Tap(Key.ImeProcessed, PhysicalKey.A, "a"); viewer.KeyTextInput("ã"); await Got("acento", (11, 'ã', 0, 0));
        var middle = viewer.Screen.TranslatePoint(new(viewer.Screen.Bounds.Width / 2, viewer.Screen.Bounds.Height / 2), viewer)!.Value;
        viewer.MouseDown(middle, MouseButton.Left); viewer.MouseUp(middle, MouseButton.Left); await Check.Until(() => other.Typed.Count >= 4, "clique");
        Check.That(other.Typed.ToArray() is [(1, >= 958 and <= 962, >= 538 and <= 542, 0), (2, 0, 0, 0), .., (3, 0, 0, 0)], "clique no meio: " + string.Join(" ", other.Typed)); await Task.Delay(60); other.Typed.Clear();
        viewer.MouseWheel(middle, new(0, -1)); await Check.Until(() => other.Typed.Any(t => t.Op == 8), "roda"); Check.Same(-120, other.Typed.Last().Delta, "roda"); other.Typed.Clear();
        viewer.KeyPress(Key.W, RawInputModifiers.Meta, PhysicalKey.W, "w"); await Got("⌘W vai para lá", (9, 'W', 0, 0), (10, 'W', 0, 0));
        Tap(Key.Escape, PhysicalKey.Escape, null); await Got("Esc vai para lá", (9, 0x1B, 0, 0), (10, 0x1B, 0, 0));
    }
}
