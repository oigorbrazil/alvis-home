using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AlvisHome;

public partial class App : Application
{
    Mutex? alone; EventWaitHandle? call; Forms.NotifyIcon? tray; HomeNode? node; MainWindow? window; bool leaving;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var options = Places();
        // Um Home por pasta de dados: abrir de novo traz o que já está aberto.
        string name = @"Local\AlvisHome-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(options.Home.ToLowerInvariant())))[..24];
        alone = new(true, name, out bool first); call = new(false, EventResetMode.AutoReset, name + "-abrir");
        if (!first) { call.Set(); Shutdown(); return; }

        node = new(options);
        Theme.Apply(node.Settings.Theme, node.Settings.Scale);
        WindowsStart.Follow();
        window = new(node) { Hidden = Hide };
        window.Closed += (_, _) => _ = Leave();
        node.Ask = (request, stop) => Dispatcher.InvokeAsync(() => Ask(request, stop)).Task.Unwrap();
        node.Warn = showing => Dispatcher.InvokeAsync(() => HostBar.Show(node, showing)).Task.Unwrap();
        node.Started += transfer => { if (!transfer.Outgoing) _ = Received(transfer); };
        SystemEvents.SessionSwitch += Switched; SystemEvents.UserPreferenceChanged += Preferred;
        SessionEnding += (_, _) => node.StopShowing();
        ThreadPool.RegisterWaitForSingleObject(call, (_, _) => Dispatcher.BeginInvoke(() => window.Bring()), null, -1, false);
        Tray();
        node.Start();
        if (!e.Args.Contains("--tray")) window.Show();
    }

    /// <summary>
    /// As pastas do Home e da conta. Para testes, um serviço local e pastas próprias podem ser indicados no ambiente;
    /// só um endereço deste PC é aceito, para que a sessão nunca vá a outro lugar.
    /// </summary>
    static NodeOptions Places()
    {
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder = Path.Combine(user, ".alvis");
        if (!Directory.Exists(folder) && Directory.Exists(Path.Combine(user, ".coding-opus"))) folder = Path.Combine(user, ".coding-opus");
        if (Environment.GetEnvironmentVariable("ALVIS_HOME_TESTE") is { Length: > 0 } test && test.Split('|') is [var url, var key, var home]
            && Uri.TryCreate(url, UriKind.Absolute, out var at) && at.Host == "127.0.0.1")
            return new() { Home = Path.Combine(home, "home"), AccountHome = Path.Combine(home, "conta"), Service = new(url, key), Loopback = true, Clipboard = new QuietClipboard(), Sound = new QuietSound() };
        return new() { Home = Path.Combine(folder, "home"), AccountHome = Path.Combine(folder, "opus-account") };
    }

    async Task<Rights?> Ask(AccessRequest request, CancellationToken stop)
    {
        if (!window!.IsActive) tray?.ShowBalloonTip(8000, $"{request.Device.Name} quer acessar este PC", "Abra o Alvis Home para responder.", Forms.ToolTipIcon.None);
        return await window.AskAccess(request, stop);
    }

    async Task Received(Transfer transfer)
    {
        await transfer.Finished;
        await Dispatcher.InvokeAsync(() =>
        {
            if (leaving) return;
            if (transfer.State == TransferState.Failed) window!.Tell($"{transfer.Title}, de {transfer.Device}: {transfer.Error}", true);
            else if (transfer.Copied && window!.IsActive) window.Tell($"{transfer.Did("chegou", "chegaram")} de {transfer.Device}. É só colar.", "copy", "Good");
            else if (transfer.Copied) tray?.ShowBalloonTip(5000, "Pronto para colar", $"{transfer.Did("chegou", "chegaram")} de {transfer.Device}.", Forms.ToolTipIcon.None);
            else if (transfer.State == TransferState.Done && window!.IsActive) window.Tell($"{transfer.Did("chegou", "chegaram")} de {transfer.Device}.", "arrow-down", "Good", "Mostrar", () => _ = Ui.Run(window, () => { Ui.Reveal(transfer.Saved.FirstOrDefault() ?? node!.Settings.Folder); return Task.CompletedTask; }));
            else if (transfer.State == TransferState.Done) tray?.ShowBalloonTip(5000, "Arquivos recebidos", $"{transfer.Did("chegou", "chegaram")} de {transfer.Device}.", Forms.ToolTipIcon.None);
        });
    }

    // ---- Bandeja ------------------------------------------------------------------------------------------

    void Tray()
    {
        using var icon = GetResourceStream(new("pack://application:,,,/AlvisHome;component/AlvisHome.ico")).Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Abrir o Alvis Home", null, (_, _) => window!.Bring());
        menu.Items.Add("Pasta de recebidos", null, (_, _) => _ = Ui.Run(window!, () => { Directory.CreateDirectory(node!.Settings.Folder); Ui.Launch(node.Settings.Folder); return Task.CompletedTask; }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => _ = Leave());
        tray = new() { Icon = new(icon, Forms.SystemInformation.SmallIconSize), Text = "Alvis Home", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) window!.Bring(); };
        tray.BalloonTipClicked += (_, _) => window!.Bring();
    }

    /// <summary>Fechar a janela deixa o Home na bandeja, se a pessoa quiser.</summary>
    bool Hide()
    {
        if (leaving || !node!.Settings.Tray || node.State == NodeState.SignedOut) return false;
        if (!node.Settings.TrayTold)
        {
            node.Settings.TrayTold = true;
            tray?.ShowBalloonTip(6000, "O Alvis Home continua aberto", "Este PC segue disponível para os seus aparelhos. Para fechar, use Sair neste ícone.", Forms.ToolTipIcon.None);
        }
        return true;
    }

    async Task Leave()
    {
        if (leaving) return;
        leaving = true;
        if (tray is not null) tray.Visible = false;
        foreach (var other in Windows.OfType<ViewerWindow>().ToArray()) other.Close();
        window!.Close();
        SystemEvents.SessionSwitch -= Switched; SystemEvents.UserPreferenceChanged -= Preferred;
        // O aviso de saída aos outros aparelhos tem um prazo curto.
        try { await node!.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)); } catch (TimeoutException) { }
        tray?.Dispose();
        Shutdown();
    }

    void Switched(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) node!.Locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect) node!.Locked = false;
    }

    void Preferred(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility) Dispatcher.BeginInvoke(() => { if (!leaving) Theme.Apply(node!.Settings.Theme, node.Settings.Scale); });
    }
}
