using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace AlvisHome;

public partial class App : Application
{
    IClassicDesktopStyleApplicationLifetime? desktop; FileStream? alone; HomeNode? node; MainWindow? window; TrayIcon? tray; string call = ""; bool leaving, again, mouse;
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(1) };

    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        AvaloniaXamlLoader.Load(this);
        Look.Start(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime life) return;
        desktop = life; life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var options = Places();
        Directory.CreateDirectory(options.Home);
        // Um Home por pasta de dados: abrir de novo traz o que já está aberto.
        call = Path.Combine(options.Home, "abrir");
        try { alone = new(Path.Combine(options.Home, "aberto.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { File.WriteAllText(call, ""); Dispatcher.UIThread.Post(() => life.Shutdown()); return; }
        File.Delete(call);

        node = new(options);
        Look.Apply(node.Settings.Theme, node.Settings.Scale);
        LoginStart.Follow();
        window = new(node) { Hidden = Hide, Reopen = () => { again = true; life.Shutdown(); } };
        window.Closed += (_, _) => { if (!leaving) life.Shutdown(); };
        node.Ask = (request, stop) => Dispatcher.UIThread.InvokeAsync(() => window.AskAccess(request, stop));
        node.Warn = showing => Dispatcher.UIThread.InvokeAsync(() => HostBar.Show(node, showing));
        node.Started += transfer => { if (!transfer.Outgoing) _ = Received(transfer); };
        node.Blocked += device => Dispatcher.UIThread.Post(() => { window.Bring(); _ = window.Permit(true, $"{device.Name} quer ver esta tela, e o macOS ainda não deixa o Alvis Home lê-la."); });
        life.ShutdownRequested += (_, _) => Leave();
        life.Exit += (_, _) => { alone?.Dispose(); if (again) Machine.Again(); };
        if (this.TryGetFeature<IActivatableLifetime>() is { } dock) dock.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen && !leaving) window.Bring(); };
        watch.Tick += (_, _) => Watch(); watch.Start();
        Machine.StayAwake(); Tray(); Menu();
        node.Start();
        if (!(life.Args ?? []).Contains("--tray")) window.Show();
    }

    /// <summary>
    /// As pastas do Home e da conta, que é a mesma do Alvis para Mac. Para testes, um serviço local e pastas próprias podem
    /// ser indicados no ambiente; só um endereço deste Mac é aceito, para que a sessão nunca vá a outro lugar.
    /// </summary>
    internal static NodeOptions Places()
    {
        if (Environment.GetEnvironmentVariable("ALVIS_HOME_TESTE") is { Length: > 0 } test && test.Split('|') is [var url, var key, var home]
            && Uri.TryCreate(url, UriKind.Absolute, out var at) && at.Host == "127.0.0.1")
            return new() { Home = Path.Combine(home, "home"), AccountHome = Path.Combine(home, "conta"), Service = new(url, key), Loopback = true, Clipboard = new QuietClipboard(), Sound = new QuietSound() };
        string folder = Environment.GetEnvironmentVariable("CODING_OPUS_POLICY") is { Length: > 0 } policy && Path.GetDirectoryName(Path.GetFullPath(policy)) is { } place ? place
            : Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"), "coding-opus");
        return new() { Home = Path.Combine(folder, "home"), AccountHome = Path.Combine(folder, "opus-account") };
    }

    /// <summary>O macOS não avisa quando a tela é bloqueada nem quando uma permissão muda; é preciso perguntar.</summary>
    void Watch()
    {
        if (leaving) return;
        if (Machine.Locked != node!.Locked) node.Locked = !node.Locked;
        if (Machine.UsesMouse != mouse) { mouse = !mouse; node.Review(); window!.Redraw(); }
        if (File.Exists(call)) { File.Delete(call); window!.Bring(); }
    }

    async Task Received(Transfer transfer)
    {
        await transfer.Finished;
        Dispatcher.UIThread.Post(() =>
        {
            if (leaving) return;
            if (transfer.State == TransferState.Failed) window!.Tell($"{transfer.Title}, de {transfer.Device}: {transfer.Error}", true);
            else if (transfer.Copied) { window!.Tell($"{transfer.Did("chegou", "chegaram")} de {transfer.Device}. É só colar.", "copy", "Good"); Machine.Call(false); }
            else if (transfer.State == TransferState.Done)
            {
                window!.Tell($"{transfer.Did("chegou", "chegaram")} de {transfer.Device}.", "arrow-down", "Good", "Mostrar", () => _ = Ui.Run(window, () => { Ui.Reveal(transfer.Saved.FirstOrDefault() ?? node!.Settings.Folder); return Task.CompletedTask; }));
                Machine.Call(false);
            }
        });
    }

    // ---- Barra de menus -----------------------------------------------------------------------------------

    static NativeMenuItem Entry(string text, Action action, KeyGesture? keys = null)
    {
        var item = new NativeMenuItem(text) { Gesture = keys };
        item.Click += (_, _) => action();
        return item;
    }

    void Tray()
    {
        tray = new()
        {
            Icon = new(Ui.Glyph()), ToolTipText = "Alvis Home",
            Menu = new() { Entry("Abrir o Alvis Home", () => window!.Bring()), Entry("Pasta de recebidos", () => _ = Ui.Run(window!, () => { window!.OpenInbox(); return Task.CompletedTask; })), new NativeMenuItemSeparator(), Entry("Sair", () => desktop!.Shutdown()) },
        };
        MacOSProperties.SetIsTemplateIcon(tray, true);
        TrayIcon.SetIcons(this, [tray]);
    }

    void Menu()
    {
        NativeMenu.SetMenu(this, new()
        {
            Entry("Configurações…", () => { window!.Bring(); window.Go("settings"); }, new(Key.OemComma, KeyModifiers.Meta)), new NativeMenuItemSeparator(),
            Entry("Ocultar o Alvis Home", () => Machine.Hide(false), new(Key.H, KeyModifiers.Meta)), Entry("Ocultar os Outros", () => Machine.Hide(true), new(Key.H, KeyModifiers.Meta | KeyModifiers.Alt)), new NativeMenuItemSeparator(),
            Entry("Sair do Alvis Home", () => desktop!.Shutdown(), new(Key.Q, KeyModifiers.Meta)),
        });
    }

    /// <summary>Fechar a janela deixa o Home na barra de menus, se a pessoa quiser.</summary>
    bool Hide()
    {
        if (leaving || !node!.Settings.Tray || node.State == NodeState.SignedOut) return false;
        return true;
    }

    /// <summary>Roda também quando o Mac é desligado, então tem de ser curto.</summary>
    void Leave()
    {
        if (leaving) return;
        leaving = true; watch.Stop();
        HostBar.Quit();
        foreach (var other in window!.Viewers) other.Close();
        window.Close();
        try { Task.Run(async () => await node!.DisposeAsync()).Wait(TimeSpan.FromSeconds(4)); } catch (AggregateException) { }
        tray?.Dispose();
    }
}

static class Program
{
    [STAThread]
    public static int Main(string[] args) => Build().StartWithClassicDesktopLifetime(args);

    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect().With(Fonts).With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true });
    internal static FontManagerOptions Fonts => new() { DefaultFamilyName = "avares://AlvisHome/Assets/Fonts#Inter" };
}
