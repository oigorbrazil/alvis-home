using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>
/// O aviso sobre as outras janelas enquanto alguém vê este PC. Nenhuma imagem é lida antes de ele aparecer,
/// e ele só some quando a transmissão termina.
/// </summary>
sealed class HostBar : Window
{
    readonly HomeNode node; readonly TextBlock text = Label("", 13.5, true).OneLine(), more = Muted("", 12.5).OneLine();
    readonly DispatcherTimer keep = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly HashSet<Showing> watching = []; bool over;

    HostBar(HomeNode node)
    {
        this.node = node;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "Alvis Home: tela em uso"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; SizeToContent = SizeToContent.WidthAndHeight;
        text.MaxWidth = 340;
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Assertive);
        var stop = Button("Parar", () => node.StopShowing(), true, "stop"); stop.Focusable = false;
        var card = new Border
        {
            Child = Between(Dot("Warn", 9).At(4, 0, 12, 0), Stack(text, more.At(top: 1)).With(s => s.VerticalAlignment = VerticalAlignment.Center), stop.At(left: 18)), Padding = new(12, 8, 8, 8), CornerRadius = new(14), BorderThickness = new(1), Margin = new(18, 10, 18, 26), Cursor = Cursors.SizeAll,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = .3 },
        }.Tone(Border.BackgroundProperty, "Popup").Tone(Border.BorderBrushProperty, "Edge").Tone(LayoutTransformProperty, "Zoom");
        Content = card;
        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        SizeChanged += (_, e) => { if (e.PreviousSize.Width == 0) { var work = SystemParameters.WorkArea; Left = Away ?? work.Left + (work.Width - ActualWidth) / 2; Top = work.Top + 2; } else if (e.WidthChanged) Left -= (e.NewSize.Width - e.PreviousSize.Width) / 2; };
        SourceInitialized += (_, _) =>
        {
            // Não recebe o foco e não entra no Alt+Tab.
            var window = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(window, -20, GetWindowLongPtr(window, -20) | 0x08000000 | 0x80);
        };
        keep.Tick += (_, _) => Update();
        node.Changed += Later;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);

    static HostBar? open;
    /// <summary>Os testes desenham o aviso fora da tela.</summary>
    internal static double? Away;
    /// <summary>Mostra o aviso e só volta quando ele já foi desenhado.</summary>
    internal static async Task Show(HomeNode node, Showing showing)
    {
        if (open is null)
        {
            open = new(node); open.watching.Add(showing);
            var drawn = new TaskCompletionSource();
            open.ContentRendered += (_, _) => drawn.TrySetResult();
            if (Away is { } x) (open.Left, open.Top) = (x, 0);
            open.Update(); open.Show(); open.keep.Start();
            await drawn.Task;
        }
        else { open.watching.Add(showing); open.Update(); }
    }
    internal static HostBar? Open => open;

    void Later() => Dispatcher.BeginInvoke(Update);

    void Update()
    {
        if (over) return;
        var shown = node.Shown;
        // Quem acabou de entrar ainda não está na lista do nó.
        watching.RemoveWhere(s => !shown.Contains(s) && DateTimeOffset.Now - s.Since > TimeSpan.FromSeconds(12));
        var all = shown.Union(watching.Where(w => !shown.Contains(w) && !w.Over)).ToArray();
        if (all.Length == 0) { over = true; keep.Stop(); node.Changed -= Later; open = null; Close(); return; }
        text.Text = all.Length == 1 ? $"{all[0].Viewer.Name} está vendo esta tela" : $"{all.Length} aparelhos estão vendo esta tela";
        text.ToolTip = string.Join("\n", all.Select(s => s.Viewer.Name));
        more.Text = all.Any(s => s.Control) ? "Mouse e teclado liberados" : "Só a imagem e o som";
        var window = new WindowInteropHelper(this).Handle;
        if (window != 0) SetWindowPos(window, -1, 0, 0, 0, 0, 0x13);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 para a transmissão; o aviso sai junto com ela.
        if (!over) { e.Cancel = true; node.StopShowing(); }
        base.OnClosing(e);
    }
}
