using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>
/// O aviso sobre as outras janelas enquanto alguém vê este Mac. Nenhuma imagem é lida antes de ele aparecer,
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
        Title = "Alvis Home: tela em uso"; WindowDecorations = WindowDecorations.None; CanResize = false;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; Background = Brushes.Transparent;
        FontFamily = new("avares://AlvisHome/Assets/Fonts#Inter"); FontSize = 14;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; SizeToContent = SizeToContent.WidthAndHeight;
        text.MaxWidth = 340;
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Assertive);
        var stop = Button("Parar", () => node.StopShowing(), true, "stop"); stop.Focusable = false;
        var card = new Border
        {
            Child = Between(Dot("Warn", 9).At(4, 0, 12, 0), Stack(text, more.At(top: 1)).With(s => s.VerticalAlignment = VerticalAlignment.Center), stop.At(left: 18)), Padding = new(12, 8, 8, 8), CornerRadius = new(14), BorderThickness = new(1), Margin = new(18, 10, 18, 26),
            Cursor = new Cursor(StandardCursorType.SizeAll), BoxShadow = BoxShadows.Parse("0 4 20 0 #4D000000"),
        }.Tone(Border.BackgroundProperty, "Popup").Tone(Border.BorderBrushProperty, "Edge");
        Content = new LayoutTransformControl { Child = card, LayoutTransform = new ScaleTransform(Look.Scale, Look.Scale) };
        card.PointerPressed += (_, e) => { if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        // No alto da tela principal, no meio. Se o texto muda de tamanho, o aviso cresce para os dois lados.
        SizeChanged += (_, e) =>
        {
            if (Screens.Primary is not { } screen) return;
            var work = screen.WorkingArea; int wide = (int)(e.NewSize.Width * screen.Scaling);
            Position = e.PreviousSize.Width == 0 ? new(work.X + (work.Width - wide) / 2, work.Y + 2) : new(Position.X - (int)((e.NewSize.Width - e.PreviousSize.Width) * screen.Scaling / 2), Position.Y);
        };
        keep.Tick += (_, _) => Update();
        node.Changed += Later;
    }

    static HostBar? open;
    /// <summary>Mostra o aviso e só volta quando ele já foi desenhado.</summary>
    internal static async Task Show(HomeNode node, Showing showing)
    {
        if (open is not null) { open.watching.Add(showing); open.Update(); return; }
        var bar = open = new(node); bar.watching.Add(showing);
        bar.Update(); bar.Show(); bar.keep.Start();
        Machine.Float(bar.TryGetPlatformHandle()?.Handle ?? 0);
        // Dois quadros: o primeiro monta a janela e o segundo confirma que ela foi para a tela. Com o monitor apagado eles não vêm.
        var drawn = new TaskCompletionSource();
        bar.RequestAnimationFrame(_ => bar.RequestAnimationFrame(_ => drawn.TrySetResult()));
        await Task.WhenAny(drawn.Task, Task.Delay(1500));
    }
    internal static HostBar? Open => open;
    internal string Text => text.Text ?? "";
    /// <summary>O programa está saindo e leva o aviso junto.</summary>
    internal static void Quit() => open?.Finish();

    void Later() => Dispatcher.UIThread.Post(Update);

    void Update()
    {
        if (over) return;
        var shown = node.Shown;
        // Quem acabou de entrar ainda não está na lista do nó.
        watching.RemoveWhere(s => !shown.Contains(s) && DateTimeOffset.Now - s.Since > TimeSpan.FromSeconds(12));
        var all = shown.Union(watching.Where(w => !shown.Contains(w) && !w.Over)).ToArray();
        if (all.Length == 0) { Finish(); return; }
        text.Text = all.Length == 1 ? $"{all[0].Viewer.Name} está vendo esta tela" : $"{all.Length} aparelhos estão vendo esta tela";
        text.Hint(string.Join("\n", all.Select(s => s.Viewer.Name)));
        more.Text = all.Any(s => s.Control) ? "Mouse e teclado liberados" : "Só a imagem e o som";
    }

    void Finish() { over = true; keep.Stop(); node.Changed -= Later; if (open == this) open = null; Close(); }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Fechar o aviso para a transmissão; ele sai junto com ela.
        if (!over) { e.Cancel = true; node.StopShowing(); }
        base.OnClosing(e);
    }
}
