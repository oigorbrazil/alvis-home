using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>A janela principal: barra, trilho à esquerda e a página aberta.</summary>
sealed partial class MainWindow : FrameWindow
{
    const double Rail = 56;
    internal const string Site = "https://github.com/oigorbrazil/alvis-home/releases/latest";
    internal HomeNode Node { get; }
    internal Pictures Pictures { get; }
    readonly Dictionary<string, (Button Button, string Icon)> places = [];
    readonly Border main = new(); readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly Dictionary<string, ViewerWindow> viewers = [];
    readonly TextBox search; readonly Control searchBox, brand; readonly Button add;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(15) };
    internal string Route { get; private set; } = "";
    Action? update; bool waiting; NodeState seen = NodeState.Connecting;
    /// <summary>Quando existe, fechar a janela só a esconde.</summary>
    internal Func<bool>? Hidden;
    /// <summary>Fecha o app e o abre de novo.</summary>
    internal Action Reopen = () => { };
    internal ViewerWindow[] Viewers => [.. viewers.Values];

    internal MainWindow(HomeNode node)
    {
        (Node, Pictures) = (node, new(node));
        Title = "Alvis Home"; Width = 1120; Height = 740; WindowStartupLocation = WindowStartupLocation.CenterScreen;

        (searchBox, search) = Search("Buscar aparelho");
        searchBox.MaxWidth = 380; searchBox.Margin = new(0, 0, 4, 0);
        search.TextChanged += (_, _) => { if ((search.Text ?? "") != "" && Route != "home") Go("home"); else update?.Invoke(); };
        search.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape && !Busy && (search.Text ?? "") != "") { search.Text = ""; e.Handled = true; } }, RoutingStrategies.Tunnel);
        add = IconButton("plus", "Adicionar aparelho", () => _ = AddDevice());
        brand = Across(Brand(26).At(right: 9), Label("Alvis Home", 13.5, true).OneLine()).With(b => b.IsHitTestVisible = false).At(right: 16);
        Lead.Content = Between(brand, Between(null, searchBox, add).With(d => { d.MaxWidth = 430; d.VerticalAlignment = VerticalAlignment.Center; }).At(right: 16));

        var top = Stack(); var bottom = Stack();
        top.Margin = new(0, 8, 0, 0); bottom.Margin = new(0, 0, 0, 10);
        void Place(StackPanel where, string route, string name, string icon)
        {
            var button = IconButton(icon, name, () => Go(route), 40, 20); button.Margin = new(8, 0, 8, 4); button.CornerRadius = new(10);
            ToolTip.SetPlacement(button, PlacementMode.Right);
            places[route] = (button, icon); where.Children.Add(button);
        }
        Place(top, "home", "Início", "dashboard"); Place(top, "transfers", "Transferências", "transfer"); Place(top, "history", "Histórico", "clock"); Place(bottom, "settings", "Configurações", "gear");
        var rail = new Border { Width = Rail, BorderThickness = new(0, 0, 1, 0), Child = new DockPanel { LastChildFill = false, Children = { top.Docked(Dock.Top), bottom.Docked(Dock.Bottom) } } }
            .Tone(Border.BackgroundProperty, "Pane").Tone(Border.BorderBrushProperty, "Edge");
        main.Child = Between(rail, body);

        Look.Changed += Room; Closed += (_, _) => Look.Changed -= Room;
        SizeChanged += (_, _) => brand.IsVisible = Bounds.Width / Look.Scale >= 640;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (Busy || Page.Content != main) return;
            if (e.KeyModifiers == KeyModifiers.Meta && e.Key is Key.F or Key.K) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.KeyModifiers == KeyModifiers.Meta && e.Key == Key.R || e.Key == Key.F5) { _ = Node.Refresh(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        clock.Tick += (_, _) => Later(); clock.Start();
        node.Changed += Later; node.Settings.Changed += Later; node.Grants.Changed += Later; node.History.Changed += Later;
        Closed += (_, _) => { clock.Stop(); node.Changed -= Later; node.Settings.Changed -= Later; node.Grants.Changed -= Later; node.History.Changed -= Later; };
        Room(); Settle();
    }

    void Room()
    {
        var work = Screens.Primary is { } screen ? screen.WorkingArea.Size.ToSize(screen.Scaling) : new Size(1440, 800);
        MinWidth = Math.Min(work.Width, 560 * Look.Scale); MinHeight = Math.Min(work.Height, 440 * Look.Scale);
        Width = Math.Min(Width, work.Width); Height = Math.Min(Height, work.Height);
    }

    /// <summary>O nó avisa de qualquer linha de execução, às vezes muitas vezes por segundo. A tela junta os avisos.</summary>
    void Later()
    {
        if (Interlocked.Exchange(ref waiting, true)) return;
        Dispatcher.UIThread.Post(() => { Volatile.Write(ref waiting, false); Settle(); }, DispatcherPriority.Background);
    }

    void Settle()
    {
        var state = Node.State;
        if (state == NodeState.SignedOut) { if (seen != state || Page.Content is null) { BarLine.Margin = default; ShowLogin(); } }
        else if (Page.Content != main) { Hush(); Page.Content = main; BarLine.Margin = new(Rail - 1, 0, 0, 0); searchBox.IsVisible = add.IsVisible = true; Go("home"); }
        seen = state;
        if (Page.Content == main) { update?.Invoke(); Count(); }
    }

    internal void Redraw() => Later();

    /// <summary>Um ponto no trilho enquanto há arquivos em andamento.</summary>
    void Count()
    {
        var button = places["transfers"].Button; bool active = Node.Transfers.Any(t => t.Active);
        if ((bool?)button.Tag == active) return;
        button.Tag = active;
        button.Named(active ? "Transferências, em andamento" : "Transferências");
        Paint();
    }

    void Paint()
    {
        foreach (var (route, (button, icon)) in places)
        {
            bool on = route == Route;
            Pick(button, on);
            var face = new Panel { Width = 24, Height = 24, Children = { Symbol(icon, 20, on ? "Ink" : "Muted").With(s => s.HorizontalAlignment = HorizontalAlignment.Center) } };
            if (route == "transfers" && button.Tag is true) face.Children.Add(Dot("Good", 7).With(d => { d.HorizontalAlignment = HorizontalAlignment.Right; d.VerticalAlignment = VerticalAlignment.Top; }));
            button.Content = face;
            AutomationProperties.SetItemStatus(button, on ? "Página atual" : "");
        }
    }

    static void Pick(Button button, bool on) => button.Tone(BackgroundProperty, on ? "Selection" : "None");

    internal void Go(string route)
    {
        if (Page.Content != main) return;
        if (Route == route && update is not null) { update(); return; }
        Route = route; update = null;
        body.Content = route switch { "transfers" => TransfersPage(), "history" => HistoryPage(), "settings" => SettingsPage(), _ => HomePage() };
        Paint(); update?.Invoke();
    }

    static ScrollViewer Scroll(Control content, double most = 844) => new() { Content = new Border { MaxWidth = most, Padding = new(24, 24, 24, 32), Child = content } };

    // ---- Ações ------------------------------------------------------------------------------------------

    /// <summary>Abre a tela de um aparelho. Se já estiver aberta, traz a janela para a frente.</summary>
    internal async Task Open(Device device)
    {
        if (viewers.TryGetValue(device.Id, out var there)) { there.Front(); return; }
        if (device.Kind == DeviceKind.Alvis)
        {
            var steps = Steps($"Instale o Alvis Home em {device.Name}.", "Entre com a mesma conta.", "Libere o acesso quando o pedido aparecer lá.");
            if (await Sheet("monitor", "Usar " + device.Name, steps, "Abrir a página do app", "Fechar")) Launch(Site);
            return;
        }
        if (device.Kind == DeviceKind.Pocket)
        {
            var steps = Steps($"Abra o app Alvis em {device.Name}, com a mesma conta.", $"No menu dele, entre em Sessões e toque em “Mostrar minha tela em {Node.Listed}”.", "Confirme no celular.");
            await Sheet("phone", "Ver a tela de " + device.Name, steps, "Entendi", "");
            return;
        }
        var window = viewers[device.Id] = new(this, device);
        window.Closed += (_, _) => { viewers.Remove(device.Id); Later(); };
        window.Show();
    }

    /// <summary>A chave do outro aparelho mudou: só a pessoa sabe se foi ela que reinstalou.</summary>
    internal async Task<bool> Trust(Device device, FrameWindow where)
    {
        bool sure = await where.Confirm("shield", $"{device.Name} está diferente",
            "A chave de segurança deste aparelho mudou desde a última vez. Isso acontece quando o Alvis Home é reinstalado lá. Se você não reinstalou, não continue: outra pessoa pode estar no lugar dele.", "Eu reinstalei, continuar", true);
        if (sure) Node.Grants.Trust(device);
        return sure;
    }

    internal async Task Send(Device device, string[] paths, FrameWindow? from = null)
    {
        if (paths.Length == 0) return;
        if (!Node.Trusts(device) && !await Trust(device, from ?? this)) return;
        await Follow(Node.Send(device, paths), from ?? this);
    }

    /// <summary>O que está na área de transferência daqui fica pronto para colar no outro aparelho.</summary>
    internal async Task SendCopied(Device device) { if (Node.Trusts(device) || await Trust(device, this)) await Follow(Node.SendCopied(device), this); }

    static async Task Follow(Transfer transfer, FrameWindow from)
    {
        await transfer.Finished;
        if (transfer.State == TransferState.Done) from.Tell($"{transfer.Did("enviado", "enviados")} para {transfer.Device}.");
        else if (transfer.State == TransferState.Failed) from.Tell(transfer.Error, true);
    }

    /// <summary>Os itens que o Mac entregou como caminhos deste computador.</summary>
    internal static string[] Paths(IEnumerable<IStorageItem>? items) => [.. (items ?? []).Select(i => i.TryGetLocalPath()).OfType<string>()];

    internal async Task PickFiles(Device device, FrameWindow? from = null) =>
        await Send(device, Paths(await (from ?? this).StorageProvider.OpenFilePickerAsync(new() { AllowMultiple = true, Title = "Enviar para " + device.Name })), from);

    internal async Task PickFolder(Device device) =>
        await Send(device, Paths(await StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = true, Title = "Enviar pasta para " + device.Name })));

    internal async Task Forget(Device device)
    {
        if (await Confirm("trash", $"Tirar {device.Name} da conta?", $"{device.Name} sai da lista em todos os seus aparelhos e perde o acesso a este Mac. Para voltar, é preciso conectar de novo por lá.", "Tirar da conta", true, () => Node.Forget(device)))
            Tell($"{device.Name} saiu da conta.");
    }

    static StackPanel Steps(params string[] steps)
    {
        var list = Stack();
        for (int i = 0; i < steps.Length; i++)
        {
            var number = new Border { Width = 24, Height = 24, CornerRadius = new(12), Child = Label($"{i + 1}", 12.5, true).With(t => t.HorizontalAlignment = HorizontalAlignment.Center), VerticalAlignment = VerticalAlignment.Top }.Tone(Border.BackgroundProperty, "ButtonSurface");
            list.Children.Add(Between(number.At(right: 12), Label(steps[i], 14).At(top: 2)).At(bottom: 14));
        }
        return list;
    }

    internal async Task AddDevice()
    {
        if (Busy || Node.Account.Who is not { } person) return;
        var steps = Steps("No outro aparelho, instale o Alvis Home. A página do app tem as versões para Windows, Mac e Android.", $"Entre com a mesma conta: {person.Email}.", "O aparelho aparece aqui em alguns segundos.");
        steps.Children.Add(new Border { CornerRadius = new(10), Padding = new(12), Child = Between(Symbol("phone", 18).At(right: 10), Muted("O app Alvis do Android, com a mesma conta, também aparece aqui.", 13)) }.Tone(Border.BackgroundProperty, "ButtonSurface"));
        if (await Sheet("plus", "Adicionar aparelho", steps, "Abrir a página do app", "Fechar")) Launch(Site);
    }

    // ---- Permissões do macOS -----------------------------------------------------------------------------

    /// <summary>Leva a pessoa até o ajuste do macOS que falta. A gravação de tela só vale depois de reabrir o app.</summary>
    internal async Task Permit(bool screen, string why = "")
    {
        if (Busy) return;
        var steps = screen
            ? Steps("Toque em Abrir Ajustes.", "Em Gravação de Tela e Áudio do Sistema, ligue o Alvis Home. Se ele não estiver na lista, use o botão + e escolha o app.", "Reabra o Alvis Home para a permissão valer.")
            : Steps("Toque em Abrir Ajustes.", "Em Acessibilidade, ligue o Alvis Home. Se ele não estiver na lista, use o botão + e escolha o app.");
        if (why != "") steps.Children.Insert(0, Muted(why, 14).With(t => t.LineHeight = 21).At(bottom: 16));
        steps.Children.Add(Muted("Se ele já estiver ligado e não funcionar, remova-o da lista com o botão − e ligue de novo. Isso acontece depois de atualizar o app.", 12.5));
        if (!await Sheet("shield", screen ? "Mostrar a tela deste Mac" : "Usar mouse e teclado neste Mac", steps, "Abrir Ajustes", "Agora não")) return;
        Machine.Permit(screen);
        if (screen && await Sheet("refresh", "Reabrir o Alvis Home", Muted("Depois de ligar a permissão nos Ajustes, reabra o app. A conta e as permissões dos aparelhos continuam como estão.", 14).With(t => t.LineHeight = 21), "Reabrir agora", "Depois")) Reopen();
    }

    // ---- Pedidos dos outros aparelhos -------------------------------------------------------------------

    /// <summary>Um aparelho pediu para usar este Mac pela primeira vez. A pessoa escolhe o que ele pode fazer.</summary>
    internal async Task<Rights?> AskAccess(AccessRequest request, CancellationToken stop)
    {
        Bring();
        var rights = Node.Grants.For(request.Device) ?? new(true, true, true);
        // O que foi pedido já vem marcado; o que já estava liberado continua.
        rights = rights with { Screen = rights.Screen || request.Screen, Files = rights.Files || request.Files };
        var text = Muted($"Este aparelho entrou na sua conta e quer {(request.Files ? "enviar arquivos para este Mac" : "ver a tela deste Mac")}. Você só escolhe uma vez. Depois ele abre direto, sempre com um aviso na tela.", 14);
        text.LineHeight = 21;
        var choices = RightsBox(rights, now => rights = now);
        if (!await Sheet(Icon(request.Device), $"Liberar {request.Device.Name}?", Stack(text.At(bottom: 16), choices), "Liberar", "Não liberar", stop: stop)) return null;
        // O mouse depende de um ajuste do macOS; a tela, quando falta, é tratada por quem recebe o pedido.
        if (rights.Control && !Machine.UsesMouse && (Machine.SeesScreen || !request.Screen)) Dispatcher.UIThread.Post(() => _ = Permit(false, $"{request.Device.Name} já pode ver a tela. Para o mouse e o teclado dele funcionarem aqui, falta um ajuste do macOS."));
        return rights;
    }

    /// <summary>As três permissões, com os mesmos nomes em toda parte.</summary>
    static Border RightsBox(Rights rights, Action<Rights> change)
    {
        var now = rights; CheckBox control = null!;
        Control Line(string title, string detail, bool on, Func<bool, Rights> pick, out CheckBox box)
        {
            box = Switch(title, on, v => { now = pick(v); if (!now.Screen && now.Control) { now = now with { Control = false }; control.IsChecked = false; } control.IsEnabled = now.Screen; change(now); });
            return Setting(title, detail, box);
        }
        var screen = Line("Ver a tela", "O som vai junto. Um aviso fica visível enquanto a tela estiver aberta.", rights.Screen, v => now with { Screen = v }, out _);
        var files = Line("Enviar arquivos", "Eles vão para a sua pasta de recebidos.", rights.Files, v => now with { Files = v }, out _);
        var hands = Line("Usar mouse e teclado", "Inclui copiar e colar entre os dois. Desligue se for só para olhar.", rights.Control, v => now with { Control = v }, out control);
        control.IsEnabled = rights.Screen;
        return Card(Stack(screen, Rule(), files, Rule(), hands), "Surface", 0, 12).With(c => c.Padding = new(16, 3));
    }

    internal async Task EditAccess(Device device)
    {
        var rights = Node.Grants.For(device) ?? new(false, false, false);
        if (!await Sheet("shield", $"O que {device.Name} pode fazer neste Mac", RightsBox(rights, now => rights = now), "Salvar")) return;
        if (rights.Any) Node.Grants.Allow(device, rights); else Node.Grants.Remove(device.Id);
        Tell(rights.Any ? "Permissões salvas." : $"{device.Name} não tem mais acesso a este Mac.");
        await Lacking(rights);
    }

    /// <summary>Depois de liberar algo, lembra do ajuste do macOS que ainda falta para isso funcionar.</summary>
    Task Lacking(Rights rights) => rights.Screen && !Machine.SeesScreen ? Permit(true) : rights.Control && !Machine.UsesMouse ? Permit(false) : Task.CompletedTask;

    /// <summary>Traz a janela para a frente, mesmo escondida na barra de menus.</summary>
    internal void Bring() { Front(); Machine.Call(true); }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && e.CloseReason == WindowCloseReason.WindowClosing && Hidden?.Invoke() == true) { e.Cancel = true; Hide(); }
    }
}
