using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>A moldura das janelas do Alvis: a barra de 44 px, os avisos no alto e as folhas que abrem dentro da janela.</summary>
class FrameWindow : Window, ITell
{
    internal const double BarHeight = 44, Lights = 78;
    readonly Panel root = new(), layer = new() { IsVisible = false };
    readonly LayoutTransformControl zoom = new();
    readonly StackPanel toasts = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(16, 12, 16, 0) };
    readonly Panel bar = new() { Height = BarHeight };
    /// <summary>O conteúdo da janela, abaixo da barra.</summary>
    protected ContentControl Page { get; } = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    protected ContentControl Lead { get; } = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    protected readonly Border BarLine = Rule().With(l => l.VerticalAlignment = VerticalAlignment.Bottom);
    internal Control? Current => Page.Content as Control;

    protected FrameWindow()
    {
        ExtendClientAreaToDecorationsHint = true; ExtendClientAreaTitleBarHeightHint = BarHeight;
        FontFamily = new("avares://AlvisHome/Assets/Fonts#Inter"); FontSize = 14;
        this.Tone(BackgroundProperty, "Surface").Tone(ForegroundProperty, "Ink");

        // A barra move a janela. Os três botões do macOS ficam à esquerda dela.
        var grip = new Border { Background = Brushes.Transparent };
        WindowDecorationProperties.SetElementRole(grip, WindowDecorationsElementRole.TitleBar);
        bar.Tone(Panel.BackgroundProperty, "Pane");
        bar.Children.Add(grip); bar.Children.Add(Lead); bar.Children.Add(BarLine);
        var body = new Panel { ClipToBounds = true, Children = { Page, toasts } };
        root.Children.Add(new DockPanel { Children = { bar.Docked(Dock.Top), body } });
        root.Children.Add(layer);
        zoom.Child = root;
        Content = zoom;

        void Fit() => zoom.LayoutTransform = Look.Scale == 1 ? null : new ScaleTransform(Look.Scale, Look.Scale);
        Look.Changed += Fit; Closed += (_, _) => Look.Changed -= Fit; Fit();
        void Center() => Machine.Lights(TryGetPlatformHandle()?.Handle ?? 0, WindowState != WindowState.FullScreen);
        Opened += (_, _) => Center();
        void Edge() => Lead.Margin = new(WindowState == WindowState.FullScreen ? 8 : Lights / Look.Scale, 0, 0, 0);
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) { Edge(); Center(); } }; Look.Changed += Edge; Closed += (_, _) => Look.Changed -= Edge; Edge();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && sheets.Count > 0) { e.Handled = true; sheets[^1].TrySetResult(false); }
            else if (Grabs) { }
            else if (e.KeyModifiers == KeyModifiers.Meta && e.Key == Key.W) { e.Handled = true; Close(); }
            else if (e.KeyModifiers == KeyModifiers.Meta && e.Key == Key.M) { e.Handled = true; WindowState = WindowState.Minimized; }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>O teclado está em outro aparelho.</summary>
    protected virtual bool Grabs => false;
    /// <summary>A barra some na tela cheia.</summary>
    protected bool Bare { set => bar.IsVisible = !value; }

    // ---- Avisos -----------------------------------------------------------------------------------------

    /// <summary>O que está escrito nos avisos agora.</summary>
    internal string[] Notices => [.. toasts.Children.Select(c => c.Tag as string ?? "")];

    /// <summary>Um cartão pequeno no alto da janela. A página não se move para dar lugar a ele.</summary>
    public void Tell(string text, bool bad = false) => Tell(text, bad ? "alert" : "check", bad ? "Danger" : "Good");
    internal void Tell(string text, string icon, string tone, string action = "", Action? go = null)
    {
        if (text == "") return;
        foreach (var same in toasts.Children.Where(b => (string?)b.Tag == text).ToList()) toasts.Children.Remove(same);
        Border card = null!;
        var close = IconButton("close", "Dispensar aviso", () => _ = Fade(card), 26, 12).At(left: 8);
        var right = go is null ? (Control)close : Across(Button(action, () => { _ = Fade(card); go(); }).At(left: 12), close);
        var words = Label(text, 13.5); words.MaxHeight = 120; words.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        card = new Border
        {
            Tag = text, Child = Between(Symbol(icon, 16, tone).At(right: 10), words, right), BorderThickness = new(1), CornerRadius = new(14), Padding = new(14, 8, 8, 8), Margin = new(0, 0, 0, 8), MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = BoxShadows.Parse("0 4 22 0 #3D000000"),
            Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(220) }],
        }.Tone(Border.BackgroundProperty, "Popup").Tone(Border.BorderBrushProperty, "Edge").Named(text);
        toasts.Children.Insert(0, card);
        while (toasts.Children.Count > 3) toasts.Children.RemoveAt(3);
        _ = Later();
        async Task Later()
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp((tone == "Danger" || go is not null ? 6 : 3) + text.Length / 18.0, 4, 14)));
            while (card.IsPointerOver || card.IsKeyboardFocusWithin) await Task.Delay(500);
            await Fade(card);
        }
    }

    /// <summary>Os avisos de uma etapa não acompanham a pessoa para a seguinte.</summary>
    internal void Hush() { foreach (var card in toasts.Children.OfType<Border>().ToList()) _ = Fade(card); }

    async Task Fade(Border card)
    {
        if (!toasts.Children.Contains(card) || !card.IsHitTestVisible) return;
        card.IsHitTestVisible = false; card.Opacity = 0;
        await Task.Delay(240);
        toasts.Children.Remove(card);
    }

    // ---- Folhas -----------------------------------------------------------------------------------------

    readonly List<TaskCompletionSource<bool>> sheets = [];
    internal bool Busy => sheets.Count > 0;

    /// <summary>Abre uma folha sobre a janela e espera a resposta. Esc cancela e Enter confirma.</summary>
    internal async Task<bool> Sheet(string icon, string title, Control body, string main, string cancel = "Cancelar", bool danger = false, Func<Task>? work = null, CancellationToken stop = default)
    {
        var from = FocusManager?.GetFocusedElement();
        var done = new TaskCompletionSource<bool>();
        var problem = Label("", 13, false, "Danger").At(top: 12); problem.IsVisible = false;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        Button accept = null!;
        accept = Button(main, async () =>
        {
            if (work is not null)
            {
                accept.IsEnabled = false; problem.IsVisible = false;
                try { await work(); }
                catch (Exception e) when (e is IOException or ServiceError or UnauthorizedAccessException) { problem.Text = e.Message; problem.IsVisible = true; return; }
                finally { accept.IsEnabled = true; }
            }
            done.TrySetResult(true);
        }, true);
        accept.IsDefault = true;
        if (danger) accept.Tone(BackgroundProperty, "Danger").Tone(BorderBrushProperty, "Danger");
        var buttons = Across(accept); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        if (cancel != "") buttons.Children.Insert(0, Button(cancel, () => { done.TrySetResult(false); }).At(right: 8));

        var name = Label(title, 19, true); AutomationProperties.SetHeadingLevel(name, 1);
        var inside = new DockPanel
        {
            Children =
            {
                Between(Badge(icon).At(right: 14), name).At(24, 24, 24, 16).Docked(Dock.Top),
                Stack(Rule(), buttons.At(24, 14, 24, 14)).Docked(Dock.Bottom),
                new ScrollViewer { Content = Stack(body, problem).At(24, 0, 24, 20) },
            },
        };
        var shade = new Border { Background = new SolidColorBrush(Colors.Black, .45) };
        var card = new Border { Child = inside, Width = 520, BorderThickness = new(1), CornerRadius = new(16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new(16) }
            .Tone(Border.BackgroundProperty, "Pane").Tone(Border.BorderBrushProperty, "Edge").Named(title);
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        void Size() { if (root.Bounds.Width < 1) return; card.Width = Math.Min(520, Math.Max(280, root.Bounds.Width - 32)); card.MaxHeight = Math.Max(220, root.Bounds.Height - 32); }
        EventHandler<SizeChangedEventArgs> resize = (_, _) => Size(); root.SizeChanged += resize; Size();

        sheets.Add(done); layer.Children.Add(shade); layer.Children.Add(card); layer.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (done.Task.IsCompleted || card.IsKeyboardFocusWithin) return;
            if (danger) (buttons.Children[0] as Button)?.Focus(); else accept.Focus();
        }, DispatcherPriority.Input);
        try { using (stop.Register(() => done.TrySetCanceled(stop))) return await done.Task; }
        finally
        {
            root.SizeChanged -= resize; sheets.Remove(done); layer.Children.Remove(shade); layer.Children.Remove(card);
            if (sheets.Count == 0) layer.IsVisible = false;
            if (from is Control { IsEffectivelyVisible: true } control) control.Focus();
        }
    }

    internal Task<bool> Confirm(string icon, string title, string text, string main, bool danger = false, Func<Task>? work = null) =>
        Sheet(icon, title, Muted(text, 14).With(t => t.LineHeight = 21), main, danger: danger, work: work);

    /// <summary>Mostra a janela de novo, também depois de minimizada.</summary>
    internal void Front()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
}
