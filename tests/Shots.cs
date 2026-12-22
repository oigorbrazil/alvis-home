using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AlvisHome.Tests;

/// <summary>
/// Usa a interface de verdade com aparelhos de mentira: clica, confere o resultado e grava cada tela em PNG.
/// As janelas ficam fora da área visível e nenhuma tela real é lida.
/// </summary>
static class Shots
{
    static string folder = "";

    internal static int Run(string where)
    {
        folder = Directory.CreateDirectory(where).FullName;
        // Uma Application simples: a do programa abriria a conta real.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new() { Source = new("pack://application:,,,/AlvisHome;component/Styles.xaml") });
        HostBar.Away = -30000; MainWindow.Placing = w => Away(w);
        int code = 1; var frame = new DispatcherFrame();
        app.Dispatcher.UnhandledException += (_, e) => { Console.WriteLine("FALHA na interface: " + e.Exception); e.Handled = true; frame.Continue = false; };
        app.Dispatcher.BeginInvoke(async () =>
        {
            try { await All(); Console.WriteLine("telas: tudo certo"); code = 0; }
            catch (Exception e) { Console.WriteLine($"FALHA nas telas: {e}"); }
            frame.Continue = false;
        });
        Dispatcher.PushFrame(frame);
        return code;
    }

    static T Away<T>(T window, double width = 0, double height = 0) where T : Window
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -30000; window.Top = 0; window.ShowInTaskbar = false; window.ShowActivated = false;
        if (width > 0) (window.Width, window.Height) = (width, height);
        return window;
    }

    static async Task Calm(int time = 60) { await Task.Delay(time); await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }

    static async Task Shot(Window window, string name)
    {
        await Calm(260);
        var view = window is HostBar ? window : (FrameworkElement)window.Content; const double dense = 1.5;
        var target = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * dense), (int)Math.Ceiling(view.ActualHeight * dense), 96 * dense, 96 * dense, PixelFormats.Pbgra32);
        var pen = new DrawingVisual();
        using (var ink = pen.RenderOpen()) { ink.DrawRectangle(window is HostBar ? new SolidColorBrush(Color.FromRgb(90, 110, 130)) : window.Background, null, new(0, 0, view.ActualWidth, view.ActualHeight)); ink.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, view.ActualWidth, view.ActualHeight) }, null, new(0, 0, view.ActualWidth, view.ActualHeight)); }
        target.Render(pen);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(target) } }.Save(file);
    }

    static T Find<T>(DependencyObject from, string name) where T : FrameworkElement =>
        Ui.Descendants<T>(from).FirstOrDefault(b => b.IsVisible && AutomationProperties.GetName(b).StartsWith(name)) ?? throw new Exception($"não achei “{name}” na tela");
    static void Click(DependencyObject from, string name)
    {
        var button = Find<ButtonBase>(from, name);
        Check.That(button.IsEnabled, name + " disponível");
        if (button is CheckBox box) box.IsChecked = box.IsChecked != true;
        button.RaiseEvent(new(ButtonBase.ClickEvent));
    }
    static string Words(DependencyObject from) => string.Join(" ", Ui.Descendants<TextBlock>(from).Where(t => t.IsVisible).Select(t => t.Text));
    static Task Sees(DependencyObject from, string text) => Check.Until(() => Words(from).Contains(text), $"“{text}” na tela. Há: {Words(from)}", 12);

    static MainWindow Home(Pc pc, double width = 1120, double height = 740)
    {
        var window = Away(new MainWindow(pc.Node), width, height);
        pc.Node.Ask = (request, stop) => window.Dispatcher.InvokeAsync(() => window.AskAccess(request, stop)).Task.Unwrap();
        pc.Node.Warn = showing => window.Dispatcher.InvokeAsync(() => HostBar.Show(pc.Node, showing)).Task.Unwrap();
        window.Show(); return window;
    }

    static async Task All()
    {
        using var service = new FakeService();
        Theme.Apply("light", 1);

        // Login ---------------------------------------------------------------------------------------------
        await using (var fresh = new Pc(service, "NOVO", signed: false))
        {
            var login = Home(fresh, 980, 720); fresh.Node.Start();
            Check.That(new Typeface(login.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal).TryGetGlyphTypeface(out var face) && face.FontUri.ToString().Contains("inter-semibold", StringComparison.OrdinalIgnoreCase), "fonte Inter");
            await Sees(login, "Continuar com Google"); await Shot(login, "01-entrar");
            Find<TextBox>(login, "Seu e-mail").Text = "ana@exemplo.test"; Click(login, "Receber um código");
            await Sees(login, "Digite o código"); await Shot(login, "02-codigo");
            Find<TextBox>(login, "Código do e-mail").Text = "111111"; Click(login, "Entrar"); await Sees(login, "não aceitou este código");
            Find<TextBox>(login, "Código do e-mail").Text = FakeService.Pin; Click(login, "Entrar");
            await Sees(login, "A casa ainda está vazia"); await Check.Until(() => !Words(login).Contains("não aceitou"), "erro do login some"); await Shot(login, "03-vazio");
            Click(login, "Adicionar aparelho"); await Sees(login, "ana@exemplo.test"); await Shot(login, "04-adicionar"); Click(login, "Fechar"); login.Close();
            Click(Home(fresh).With(w => { }), "Início");
            foreach (var w in Application.Current.Windows.OfType<MainWindow>().ToArray()) w.Close();
            await fresh.Node.Leave();
        }

        // Painel --------------------------------------------------------------------------------------------
        await using var a = new Pc(service, "SALA"); await using var b = new Pc(service, "ESTÚDIO", monitors: 2); await using var c = new Pc(service, "NOTEBOOK DA ANA", net: "outra");
        void Row(string name, string system, double minutes) { lock (service.Rows) service.Rows.Add(new() { ["id"] = Guid.NewGuid().ToString(), ["user_id"] = Users.Ana, ["name"] = name, ["system"] = system, ["seen_at"] = DateTimeOffset.UtcNow.AddMinutes(-minutes).ToString("O") }); }
        Row("Celular da Ana", "Android|op1|" + new Identity().Public, 1); Row("ESCRITÓRIO", "Windows Home|auto|op1|" + new Identity().Public, 190); Row("Computador antigo com um nome bem comprido", "Windows 11", 9000);
        a.Node.Start(); b.Node.Start(); c.Node.Start();
        var home = Home(a); var studio = Home(b, 900, 700);
        await Check.Until(() => a.Node.Devices.Length == 5 && b.Node.Devices.Length == 5 && a.Node.State == NodeState.Online, "painel completo");
        await a.Node.Refresh(); await Sees(home, "Disponível · na sua rede");
        await Shot(home, "05-painel-sem-previas");

        // Pedir, liberar e ver --------------------------------------------------------------------------------
        Click(home, "ESTÚDIO. ");
        var viewer = await Window<ViewerWindow>(); await Sees(viewer, "Confirme em ESTÚDIO"); await Shot(viewer, "06-esperando");
        await Sees(studio, "Liberar SALA?"); await Shot(studio, "07-pedido");
        Click(studio, "Liberar");
        await Check.Until(() => viewer.Shown is not null, "imagem do outro PC"); await Sees(viewer, "Direto na rede"); await Task.Delay(1200);
        await Shot(viewer, "08-vendo"); await Shot(HostBar.Open!, "09-aviso");
        Check.That(b.Node.Grants.All.Single().Rights == new Rights(true, true, true), "tudo já vem liberado"); Check.That(!Words(viewer).Contains("Mouse e teclado"), "sem o botão antigo");
        // Cursor do outro aparelho e quadros por segundo -------------------------------------------------------
        b.Screen.Spot = new(true, 960, 540, 100); await Check.Until(() => viewer.Ghosted.IsVisible, "o cursor de lá aparece"); await Calm(200);
        Check.That(Math.Abs(Canvas.GetLeft(viewer.Ghosted) + viewer.Ghosted.Width / 32 - viewer.Screen.ActualWidth / 2) < 2 && viewer.Ghosted.Width >= 32, "no meio da imagem e em tamanho visível"); Check.That(viewer.Screen.Cursor == System.Windows.Input.Cursors.None, "no controle, só o cursor de lá");
        await Shot(viewer, "08b-cursor");
        Find<ComboBox>(viewer, "Quadros por segundo").SelectedIndex = 3; Check.That(a.Node.Settings.Fps == 60 && viewer.Viewing is PcViewing { Limit: 60 }, "60 fps escolhido e guardado");
        b.Screen.Rolling = true; await Task.Delay(2600); double rate = ((PcViewing)viewer.Viewing!).Fps; Console.WriteLine($"  janela a {rate:0} quadros por segundo, tela inteira rolando");
        Check.That(rate > 45 || Environment.GetEnvironmentVariable("CI") is not null, "ritmo na janela"); await Shot(viewer, "08c-60fps"); b.Screen.Rolling = false; b.Screen.Step++; await Task.Delay(300);
        Click(viewer, "Desligar o som"); Check.That(!a.Node.Settings.Sound && viewer.Viewing is PcViewing { Sound: false }, "som desligado"); await Shot(viewer, "08d-sem-som"); Click(viewer, "Ligar o som"); Check.That(a.Node.Settings.Sound, "e ligado");
        b.Node.Grants.Change(a.Node.Id, new(true, true, false)); await Sees(viewer, "Só a imagem e o som"); await Shot(viewer, "08e-sem-controle"); Check.That(viewer.Screen.Cursor != System.Windows.Input.Cursors.None, "olhando, o daqui vira um ponto");
        b.Node.Grants.Change(a.Node.Id, new(true, true, true)); await Check.Until(() => !Words(viewer).Contains("Só a imagem"), "controle de volta");
        Click(viewer, "Monitor"); await Task.Delay(500);
        await Sees(studio, "SALA está vendo esta tela"); await Shot(studio, "10-sendo-visto");
        Click(studio, "Parar"); await Sees(viewer, "A tela foi encerrada"); await Shot(viewer, "11-encerrada");
        await Check.Until(() => HostBar.Open is null, "aviso some"); viewer.Close();

        // Celular -------------------------------------------------------------------------------------------
        Click(home, "Celular da Ana"); var phone = await Window<ViewerWindow>(); await Sees(phone, "Mostrar minha tela em SALA · Home”"); await Shot(phone, "12-celular"); phone.Close();

        // Arquivos ------------------------------------------------------------------------------------------
        var film = a.Make("Viagem para a praia.mp4", new byte[41_000_000]); var note = a.Make("notas.txt", [1, 2, 3]);
        await home.Send(a.See("ESTÚDIO"), [note]); await Sees(home, "notas.txt enviado");
        a.Board.Write(new("um texto copiado")); await home.SendCopied(a.See("ESTÚDIO")); await Sees(home, "Texto copiado.txt enviado"); Check.Same("um texto copiado", b.Board.Read()!.Text, "pronto para colar lá");
        c.Answer = null; await home.Send(a.See("NOTEBOOK DA ANA"), [note]); await Sees(home, "não liberou o acesso");
        a.Node.ClearTransfers();
        _ = home.Send(a.See("ESTÚDIO"), [film, note]); await Check.Until(() => a.Node.Transfers.All(t => !t.Active), "envio");
        Click(home, "Transferências"); await Sees(home, "2 itens enviados para ESTÚDIO"); await Sees(home, "concluído"); await Shot(home, "13-transferencias");
        Click(studio, "Transferências"); await Sees(studio, "Mostrar na pasta"); await Shot(studio, "14-recebidos");

        // As outras páginas -----------------------------------------------------------------------------------
        Click(home, "Histórico"); await Sees(home, "Hoje"); await Shot(home, "15-historico");
        Click(studio, "Configurações"); await Sees(studio, "Quem pode acessar este PC"); await Shot(studio, "16-configuracoes");
        Click(studio, "Mudar o acesso de SALA"); await Sees(studio, "O que SALA pode fazer"); Click(studio, "Cancelar");

        // Painel com prévias: favoritos, abas, busca e lista ---------------------------------------------------
        Click(home, "Início"); await Calm(200); Click(home, "Pôr ESTÚDIO nos favoritos"); home.Hush(); await Calm(700); await Shot(home, "17-painel");
        Click(home, "Favoritos, 1"); await Calm(200); Check.Same(1, Ui.Descendants<DeviceCard>(home).Count(), "um favorito");
        Click(home, "Na rede, 1"); await Calm(200); Check.Same(1, Ui.Descendants<DeviceCard>(home).Count(), "um na rede");
        Click(home, "Todos, 5"); Find<TextBox>(home, "Buscar").Text = "estudio"; await Calm(200); Check.Same("ESTÚDIO", Ui.Descendants<DeviceCard>(home).Single().Device.Name, "busca sem acento");
        Find<TextBox>(home, "Buscar").Text = "geladeira"; await Sees(home, "Nenhum aparelho com esse nome"); Find<TextBox>(home, "Buscar").Text = "";
        Click(home, "Ver em lista"); await Calm(200); await Shot(home, "18-lista");
        Theme.Apply("dark", 1); await Shot(home, "19-lista-escuro"); Click(home, "Ver em cartões"); await Shot(home, "20-painel-escuro");
        await Shot(studio, "21-configuracoes-escuro");
        home.Width = 560; await Shot(home, "22-estreito-escuro");
        Theme.Apply("light", 1.5); home.Width = 1120; await Shot(home, "23-texto-150"); Theme.Apply("light", 1);

        // Mudança de chave e remoção ---------------------------------------------------------------------------
        lock (service.Rows) service.Rows.Single(r => (string)r["id"]! == b.Node.Id)["system"] = "Windows Home|auto|op1|" + new Identity().Public;
        await a.Node.Refresh(); _ = home.Send(a.See("ESTÚDIO"), [note]); await Sees(home, "ESTÚDIO está diferente"); await Shot(home, "24-chave-mudou"); Click(home, "Cancelar");
        lock (service.Rows) service.Rows.RemoveAll(r => (string)r["id"]! == a.Node.Id);
        await a.Node.Refresh(); await Sees(home, "foi tirado da conta"); await Shot(home, "25-removido"); Click(home, "Conectar de novo"); await Sees(home, "Disponível · ");
        home.Close(); studio.Close();
    }

    static async Task<T> Window<T>() where T : Window { await Check.Until(() => Application.Current.Windows.OfType<T>().Any(w => w.IsLoaded), typeof(T).Name); return Application.Current.Windows.OfType<T>().First(w => w.IsLoaded); }
}
