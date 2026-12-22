using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>A janela principal: barra, trilho à esquerda e a página aberta.</summary>
sealed partial class MainWindow : FrameWindow
{
    const double Rail = 56;
    internal HomeNode Node { get; }
    internal Pictures Pictures { get; }
    readonly Dictionary<string, (Button Button, string Icon)> places = [];
    readonly Border main = new(); readonly ContentControl body = new() { Focusable = false };
    readonly Dictionary<string, ViewerWindow> viewers = [];
    readonly TextBox search; readonly FrameworkElement searchBox, brand; readonly Button add;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(15) };
    internal string Route { get; private set; } = "";
    Action? update; bool waiting; NodeState seen = NodeState.Connecting;
    /// <summary>Quando existe, fechar a janela só a esconde.</summary>
    internal Func<bool>? Hidden;

    internal MainWindow(HomeNode node)
    {
        (Node, Pictures) = (node, new(node));
        Title = "Alvis Home"; Width = 1120; Height = 740; WindowStartupLocation = WindowStartupLocation.CenterScreen;

        (searchBox, search) = Search("Buscar aparelho");
        searchBox.MaxWidth = 380; searchBox.Margin = new(16, 0, 4, 0);
        search.TextChanged += (_, _) => { if (search.Text != "" && Route != "home") Go("home"); else update?.Invoke(); };
        search.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && search.Text != "") { search.Text = ""; e.Handled = true; } };
        add = IconButton("plus", "Adicionar aparelho", () => _ = AddDevice());
        brand = Label("Alvis Home", 13.5, true).OneLine().At(left: 2);
        Lead.Content = Between(Across(new Grid { Width = Rail, Children = { Brand(26).With(b => b.HorizontalAlignment = HorizontalAlignment.Center) } }, brand), new Grid { Children = { Between(null, searchBox, add).With(d => { d.MaxWidth = 430; }) } });

        var top = Stack(); var bottom = Stack();
        top.Margin = new(0, 8, 0, 0); bottom.Margin = new(0, 0, 0, 10);
        void Place(StackPanel where, string route, string name, string icon)
        {
            var button = IconButton(icon, name, () => Go(route), 40, 20); button.Margin = new(8, 0, 8, 4); Corner.SetRadius(button, new(10));
            places[route] = (button, icon); where.Children.Add(button);
        }
        Place(top, "home", "Início", "dashboard"); Place(top, "transfers", "Transferências", "transfer"); Place(top, "history", "Histórico", "clock"); Place(bottom, "settings", "Configurações", "gear");
        var rail = new Border { Width = Rail, BorderThickness = new(0, 0, 1, 0), Child = new DockPanel { LastChildFill = false, Children = { top.Docked(Dock.Top), bottom.Docked(Dock.Bottom) } } }
            .Tone(Border.BackgroundProperty, "Pane").Tone(Border.BorderBrushProperty, "Edge");
        BarLine.Margin = new(Rail - 1, 0, 0, 0);
        main.Child = Between(rail, body);

        Theme.Changed += Room; Closed += (_, _) => Theme.Changed -= Room;
        SizeChanged += (_, _) => { bool small = ActualWidth / Theme.Scale < 640; brand.Visibility = small ? Visibility.Collapsed : Visibility.Visible; };
        PreviewKeyDown += (_, e) =>
        {
            if (Busy || Page.Content != main) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.F or Key.K) { search.Focus(); search.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.F5) { _ = Node.Refresh(); e.Handled = true; }
        };
        clock.Tick += (_, _) => Later(); clock.Start();
        node.Changed += Later; node.Settings.Changed += Later; node.Grants.Changed += Later; node.History.Changed += Later;
        Closed += (_, _) => { clock.Stop(); node.Changed -= Later; node.Settings.Changed -= Later; node.Grants.Changed -= Later; node.History.Changed -= Later; };
        Room(); Settle();
    }

    void Room()
    {
        var work = SystemParameters.WorkArea;
        MinWidth = Math.Min(work.Width, 560 * Theme.Scale); MinHeight = Math.Min(work.Height, 440 * Theme.Scale);
    }

    /// <summary>O nó avisa de qualquer linha de execução, às vezes muitas vezes por segundo. A tela junta os avisos.</summary>
    void Later()
    {
        if (Interlocked.Exchange(ref waiting, true)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { Volatile.Write(ref waiting, false); Settle(); });
    }

    void Settle()
    {
        var state = Node.State;
        if (state == NodeState.SignedOut) { if (seen != state || Page.Content is null) ShowLogin(); }
        else if (Page.Content != main) { Hush(); Page.Content = main; searchBox.Visibility = add.Visibility = Visibility.Visible; Go("home"); }
        seen = state;
        if (Page.Content == main) { update?.Invoke(); Count(); }
    }

    internal void Redraw() => Later();

    /// <summary>Um ponto no trilho enquanto há arquivos em andamento.</summary>
    void Count()
    {
        var (button, icon) = places["transfers"]; bool active = Node.Transfers.Any(t => t.Active);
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
            if (on) button.Tone(BackgroundProperty, "Selection"); else button.Background = Brushes.Transparent;
            var face = new Grid { Width = 24, Height = 24, Children = { Symbol(icon, 20, on ? "Ink" : "Muted").With(s => s.HorizontalAlignment = HorizontalAlignment.Center) } };
            if (route == "transfers" && button.Tag is true) face.Children.Add(Dot("Good", 7).With(d => { d.HorizontalAlignment = HorizontalAlignment.Right; d.VerticalAlignment = VerticalAlignment.Top; }));
            button.Content = face;
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, on ? "Página atual" : "");
        }
    }

    internal void Go(string route)
    {
        if (Page.Content != main) return;
        if (Route == route && update is not null) { update(); return; }
        Route = route; update = null;
        body.Content = route switch { "transfers" => TransfersPage(), "history" => HistoryPage(), "settings" => SettingsPage(), _ => HomePage() };
        Paint(); update?.Invoke();
    }

    static ScrollViewer Scroll(UIElement content, double most = 844) => new() { Content = new Border { MaxWidth = most, Padding = new(24, 24, 24, 32), Child = content } };

    // ---- Ações ------------------------------------------------------------------------------------------

    /// <summary>Abre a tela de um aparelho. Se já estiver aberta, traz a janela para a frente.</summary>
    internal async Task Open(Device device)
    {
        if (viewers.TryGetValue(device.Id, out var there)) { there.WindowState = there.WindowState == WindowState.Minimized ? WindowState.Normal : there.WindowState; there.Activate(); return; }
        if (device.Kind == DeviceKind.Alvis)
        {
            var steps = Steps($"Abra o Alvis Home em {device.Name}. O programa é um arquivo só.", "Entre com a mesma conta.", "Libere o acesso quando o pedido aparecer lá.");
            if (await Sheet("monitor", "Usar " + device.Name, steps, "Salvar o programa…", "Fechar")) SaveProgram();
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
        Placing?.Invoke(window);
        window.Show();
    }
    /// <summary>Os testes abrem as janelas fora da tela.</summary>
    internal static Action<Window>? Placing;

    /// <summary>A chave do outro PC mudou: só a pessoa sabe se foi ela que reinstalou.</summary>
    internal async Task<bool> Trust(Device device, FrameWindow where)
    {
        bool sure = await where.Confirm("shield", $"{device.Name} está diferente",
            $"A chave de segurança deste PC mudou desde a última vez. Isso acontece quando o Alvis Home é reinstalado lá. Se você não reinstalou, não continue: outra pessoa pode estar no lugar dele.", "Eu reinstalei, continuar", true);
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

    internal Task PickFiles(Device device, FrameWindow? from = null)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = "Enviar para " + device.Name };
        return dialog.ShowDialog(from ?? this) == true ? Send(device, dialog.FileNames, from) : Task.CompletedTask;
    }

    internal Task PickFolder(Device device)
    {
        var dialog = new OpenFolderDialog { Multiselect = true, Title = "Enviar pasta para " + device.Name };
        return dialog.ShowDialog(this) == true ? Send(device, dialog.FolderNames) : Task.CompletedTask;
    }

    internal async Task Forget(Device device)
    {
        if (await Confirm("trash", $"Tirar {device.Name} da conta?", $"{device.Name} sai da lista em todos os seus aparelhos e perde o acesso a este PC. Para voltar, é preciso conectar de novo por lá.", "Tirar da conta", true, () => Node.Forget(device)))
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
        var steps = Steps("No outro aparelho, instale o Alvis Home. Para um PC, salve uma cópia deste programa. As versões para Mac e Android estão em github.com/oigorbrazil/alvis-home.", $"Entre com a mesma conta: {person.Email}.", "O aparelho aparece aqui em alguns segundos.");
        steps.Children.Add(new Border { CornerRadius = new(10), Padding = new(12), Child = Between(Symbol("phone", 18).At(right: 10), Muted("O app Alvis do Android, com a mesma conta, também aparece aqui.", 13)) }.Tone(Border.BackgroundProperty, "ButtonSurface"));
        if (await Sheet("plus", "Adicionar aparelho", steps, "Salvar o programa…", "Fechar")) SaveProgram();
    }

    void SaveProgram()
    {
        var dialog = new SaveFileDialog { FileName = "AlvisHome.exe", Filter = "Programa|*.exe", Title = "Salvar uma cópia do Alvis Home" };
        if (dialog.ShowDialog(this) != true) return;
        _ = Run(this, async () =>
        {
            string from = Environment.ProcessPath!;
            if (!string.Equals(Path.GetFullPath(from), Path.GetFullPath(dialog.FileName), StringComparison.OrdinalIgnoreCase)) await Task.Run(() => File.Copy(from, dialog.FileName, true));
            Tell("Cópia salva.");
        });
    }

    // ---- Pedidos dos outros aparelhos -------------------------------------------------------------------

    /// <summary>Um aparelho pediu para usar este PC pela primeira vez. A pessoa escolhe o que ele pode fazer.</summary>
    internal async Task<Rights?> AskAccess(AccessRequest request, CancellationToken stop)
    {
        Bring();
        var rights = Node.Grants.For(request.Device) ?? new(true, true, true);
        var before = rights;
        // O que foi pedido já vem marcado; o que já estava liberado continua.
        rights = rights with { Screen = rights.Screen || request.Screen, Files = rights.Files || request.Files };
        var text = Muted($"Este aparelho entrou na sua conta e quer {(request.Files ? "enviar arquivos para este PC" : "ver a tela deste PC")}. Você só escolhe uma vez. Depois ele abre direto, sempre com um aviso na tela.", 14);
        TextBlock.SetLineHeight(text, 21);
        var choices = RightsBox(rights, now => rights = now);
        if (!await Sheet(Icon(request.Device), $"Liberar {request.Device.Name}?", Stack(text.At(bottom: 16), choices), "Liberar", "Não liberar", stop: stop)) return null;
        return rights;
    }

    /// <summary>As três permissões, com os mesmos nomes em toda parte.</summary>
    static Border RightsBox(Rights rights, Action<Rights> change)
    {
        var now = rights; CheckBox control = null!;
        FrameworkElement Line(string title, string detail, bool on, Func<bool, Rights> pick, out CheckBox box)
        {
            box = Switch(title, on, v => { now = pick(v); if (!now.Screen && now.Control) { now = now with { Control = false }; control.IsChecked = false; } control.IsEnabled = now.Screen; change(now); });
            return Setting(title, detail, box);
        }
        var screen = Line("Ver a tela", "O som vai junto. Um aviso fica visível enquanto a tela estiver aberta.", rights.Screen, v => now with { Screen = v }, out _);
        var files = Line("Enviar arquivos", "Eles vão para a sua pasta de recebidos.", rights.Files, v => now with { Files = v }, out _);
        var hands = Line("Usar mouse e teclado", "Inclui copiar e colar entre os dois. Desligue se for só para olhar.", rights.Control, v => now with { Control = v }, out control);
        control.IsEnabled = rights.Screen;
        return Card(Stack(screen, Rule(), files, Rule(), hands), "Surface", 0, 12).With(c => c.Padding = new(16, 3, 16, 3));
    }

    internal async Task EditAccess(Device device)
    {
        var rights = Node.Grants.For(device) ?? new(false, false, false);
        if (!await Sheet("shield", $"O que {device.Name} pode fazer neste PC", RightsBox(rights, now => rights = now), "Salvar")) return;
        if (rights.Any) Node.Grants.Allow(device, rights); else Node.Grants.Remove(device.Id);
        Tell(rights.Any ? "Permissões salvas." : $"{device.Name} não tem mais acesso a este PC.");
    }

    /// <summary>Traz a janela para a frente, mesmo escondida na bandeja.</summary>
    internal void Bring()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // O Windows não deixa roubar o foco: ficar um instante por cima garante que a pessoa veja.
        if (!IsActive) { Topmost = true; Topmost = false; }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && Hidden?.Invoke() == true) { e.Cancel = true; Hide(); }
    }
}
