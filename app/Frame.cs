using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>A moldura das janelas do Alvis: a barra de 44 px, os avisos no alto e as folhas que abrem dentro da janela.</summary>
class FrameWindow : Window, ITell
{
    internal const double BarHeight = 44;
    readonly Grid root = new(), layer = new() { Visibility = Visibility.Collapsed };
    readonly StackPanel toasts = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new(16, 12, 16, 0) };
    readonly Button maximize;
    readonly Grid bar = new() { Height = BarHeight };
    /// <summary>O conteúdo da janela, abaixo da barra.</summary>
    protected ContentControl Page { get; } = new() { Focusable = false };
    protected ContentControl Lead { get; } = new() { Focusable = false };
    protected readonly Border BarLine = Rule().With(l => l.VerticalAlignment = VerticalAlignment.Bottom);
    internal FrameworkElement Root => root;

    protected FrameWindow()
    {
        WindowChrome.SetWindowChrome(this, new() { CaptionHeight = BarHeight, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), CornerRadius = new(0), UseAeroCaptionButtons = false });
        // O estilo implícito de Window não vale para as classes derivadas.
        Style = (Style)Application.Current.FindResource(typeof(Window));
        this.Tone(BackgroundProperty, "Surface");
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/AlvisHome;component/AlvisHome.ico"));

        var minimize = Caption("Minimizar", "M0,5 L10,5", () => WindowState = WindowState.Minimized);
        maximize = Caption("Maximizar", "M0,0 L10,0 L10,10 L0,10 Z", () => { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); });
        var close = Caption("Fechar", "M0,0 L10,10 M10,0 L0,10", Close);
        close.MouseEnter += (_, _) => { close.Background = Theme.Paint("#C42B1C"); ((System.Windows.Shapes.Path)close.Content).Stroke = Brushes.White; };
        close.MouseLeave += (_, _) => { close.Background = Brushes.Transparent; ((System.Windows.Shapes.Path)close.Content).Tone(System.Windows.Shapes.Shape.StrokeProperty, "Ink"); };

        bar.Tone(Panel.BackgroundProperty, "Pane");
        bar.Children.Add(Between(null, Lead, Across(minimize, maximize, close)));
        bar.Children.Add(BarLine);
        var body = new Grid { ClipToBounds = true };
        body.Children.Add(Page); body.Children.Add(toasts);
        root.Children.Add(new DockPanel { Children = { bar.Docked(Dock.Top), body } });
        root.Children.Add(layer);
        root.Tone(FrameworkElement.LayoutTransformProperty, "Zoom");
        Content = new Border { Child = root };

        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(Message);
        StateChanged += (_, _) => Fit(); DpiChanged += (_, _) => Fit();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && sheets.Count > 0) { e.Handled = true; sheets[^1].TrySetResult(false); } };
    }

    /// <summary>A barra some na tela cheia.</summary>
    protected bool Bare { set => bar.Visibility = value ? Visibility.Collapsed : Visibility.Visible; }

    static Button Caption(string name, string shape, Action action)
    {
        var button = IconButton("minus", name, action);
        button.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), StrokeThickness = 1, Width = 11, Height = 11, SnapsToDevicePixels = true }.Tone(System.Windows.Shapes.Shape.StrokeProperty, "Ink");
        button.Width = 46; button.Height = BarHeight - 1; button.VerticalAlignment = VerticalAlignment.Top; button.Focusable = false;
        Corner.SetRadius(button, new(0));
        return button;
    }

    void Fit()
    {
        bool full = WindowState == WindowState.Maximized;
        string name = full ? "Restaurar" : "Maximizar";
        maximize.ToolTip = name; maximize.Named(name);
        ((System.Windows.Shapes.Path)maximize.Content).Data = Geometry.Parse(full ? "M0,2.5 L7.5,2.5 L7.5,10 L0,10 Z M2.5,2.5 L2.5,0 L10,0 L10,7.5 L7.5,7.5" : "M0,0 L10,0 L10,10 L0,10 Z");
        // O Windows deixa a janela maximizada passar da tela pela espessura da borda.
        if (!full || WindowStyle == WindowStyle.None) { ((Border)Content).Padding = new(0); return; }
        var dpi = VisualTreeHelper.GetDpi(this); uint value = (uint)dpi.PixelsPerInchX; double over = GetSystemMetricsForDpi(92, value);
        double x = (GetSystemMetricsForDpi(32, value) + over) / dpi.DpiScaleX, y = (GetSystemMetricsForDpi(33, value) + over) / dpi.DpiScaleY;
        ((Border)Content).Padding = new(x, y, x, y);
    }
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);

    // O botão se apresenta como o do sistema, e o Windows 11 mostra nele os encaixes de janela.
    nint Message(nint window, int message, nint word, nint extra, ref bool handled)
    {
        const int HitTest = 0x84, Down = 0xA1, Up = 0xA2, Leave = 0x2A2, Hit = 9;
        if (!maximize.IsVisible || layer.IsVisible && message == HitTest) return 0;
        if (message == HitTest)
        {
            var point = maximize.PointFromScreen(new((short)(extra & 0xFFFF), (short)(extra >> 16 & 0xFFFF)));
            bool over = point.X >= 0 && point.Y >= 0 && point.X < maximize.ActualWidth && point.Y < maximize.ActualHeight && (WindowState == WindowState.Maximized || point.Y >= 6);
            if (over) maximize.Tone(Control.BackgroundProperty, "Selection"); else maximize.Background = Brushes.Transparent;
            if (over) { handled = true; return Hit; }
        }
        else if (message == Leave) maximize.Background = Brushes.Transparent;
        else if (message is Down or Up && word == Hit) { handled = true; if (message == Up) maximize.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        return 0;
    }

    // ---- Avisos -----------------------------------------------------------------------------------------

    /// <summary>Um cartão pequeno no alto da janela. A página não se move para dar lugar a ele.</summary>
    public void Tell(string text, bool bad = false) => Tell(text, bad ? "alert" : "check", bad ? "Danger" : "Good");
    internal void Tell(string text, string icon, string tone, string action = "", Action? go = null)
    {
        if (text == "") return;
        foreach (var same in toasts.Children.OfType<Border>().Where(b => (string)b.Tag == text).ToList()) toasts.Children.Remove(same);
        Border card = null!;
        var close = IconButton("close", "Dispensar aviso", () => _ = Fade(card), 26, 12).At(left: 8);
        var right = go is null ? (FrameworkElement)close : Across(Button(action, () => { _ = Fade(card); go(); }).At(left: 12), close);
        var words = Label(text, 13.5); words.MaxHeight = 120; words.TextTrimming = TextTrimming.CharacterEllipsis;
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        words.Loaded += (_, _) => (UIElementAutomationPeer.FromElement(words) ?? UIElementAutomationPeer.CreatePeerForElement(words))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        card = new Border
        {
            Tag = text, Child = Between(Symbol(icon, 16, tone).At(right: 10), words, right), BorderThickness = new(1), CornerRadius = new(14), Padding = new(14, 8, 8, 8), Margin = new(0, 0, 0, 8), MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 4, Direction = 270, Opacity = .24 }, RenderTransform = new TranslateTransform(),
        }.Tone(Border.BackgroundProperty, "Popup").Tone(Border.BorderBrushProperty, "Edge").Named(text);
        toasts.Children.Insert(0, card);
        while (toasts.Children.Count > 3) toasts.Children.RemoveAt(3);
        if (SystemParameters.ClientAreaAnimation) card.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase() });
        _ = Later();
        async Task Later()
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp((tone == "Danger" || go is not null ? 6 : 3) + text.Length / 18.0, 4, 14)));
            while (card.IsMouseOver || card.IsKeyboardFocusWithin) await Task.Delay(500);
            await Fade(card);
        }
    }

    /// <summary>Os avisos de uma etapa não acompanham a pessoa para a seguinte.</summary>
    internal void Hush() { foreach (var card in toasts.Children.OfType<Border>().ToList()) _ = Fade(card); }

    async Task Fade(Border card)
    {
        if (!toasts.Children.Contains(card) || !card.IsHitTestVisible) return;
        card.IsHitTestVisible = false;
        if (SystemParameters.ClientAreaAnimation)
        {
            var time = TimeSpan.FromMilliseconds(480);
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, time));
            card.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
            await Task.Delay(time);
        }
        toasts.Children.Remove(card);
    }

    // ---- Folhas -----------------------------------------------------------------------------------------

    readonly List<TaskCompletionSource<bool>> sheets = [];
    internal bool Busy => sheets.Count > 0;

    /// <summary>Abre uma folha sobre a janela e espera a resposta. Esc cancela e Enter confirma.</summary>
    internal async Task<bool> Sheet(string icon, string title, UIElement body, string main, string cancel = "Cancelar", bool danger = false, Func<bool>? check = null, Func<Task>? work = null, CancellationToken stop = default)
    {
        var from = Keyboard.FocusedElement as UIElement;
        var done = new TaskCompletionSource<bool>();
        var problem = Label("", 13, false, "Danger").At(top: 12); problem.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        Button accept = null!;
        accept = Button(main, async () =>
        {
            if (check?.Invoke() == false) return;
            if (work is not null)
            {
                accept.IsEnabled = false; problem.Visibility = Visibility.Collapsed;
                try { await work(); }
                catch (Exception e) when (e is IOException or ServiceError or UnauthorizedAccessException) { problem.Text = e.Message; problem.Visibility = Visibility.Visible; return; }
                finally { accept.IsEnabled = true; }
            }
            done.TrySetResult(true);
        }, true);
        accept.IsDefault = true;
        if (danger) { accept.Tone(BackgroundProperty, "Danger"); accept.Tone(BorderBrushProperty, "Danger"); }
        var buttons = Across(accept); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        if (cancel != "") buttons.Children.Insert(0, Button(cancel, () => { done.TrySetResult(false); }).At(right: 8));

        var name = Label(title, 19, true); AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level1);
        var scroll = new ScrollViewer { Content = Stack(body, problem).At(24, 0, 24, 20) };
        var inside = new DockPanel
        {
            Children =
            {
                Between(Badge(icon).At(right: 14), name).At(24, 24, 24, 16).Docked(Dock.Top),
                Stack(Rule(), buttons.At(24, 14, 24, 14)).Docked(Dock.Bottom), scroll,
            },
        };
        var shade = new Border { Background = new SolidColorBrush(Colors.Black) { Opacity = .45 } };
        var card = new Border { Child = inside, Width = 520, BorderThickness = new(1), CornerRadius = new(16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new(24) }
            .Tone(Border.BackgroundProperty, "Pane").Tone(Border.BorderBrushProperty, "Edge").Named(title);
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(card, KeyboardNavigationMode.Cycle);
        void Size() { card.Width = Math.Min(520, Math.Max(280, root.ActualWidth - 32)); card.MaxHeight = Math.Max(220, root.ActualHeight - 32); }
        SizeChangedEventHandler resize = (_, _) => Size(); root.SizeChanged += resize; Size();

        sheets.Add(done); layer.Children.Add(shade); layer.Children.Add(card); layer.Visibility = Visibility.Visible;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (done.Task.IsCompleted || card.IsKeyboardFocusWithin) return;
            if (Descendants<TextBox>(card).FirstOrDefault() is { } field) { field.Focus(); field.SelectAll(); } else if (danger) (buttons.Children[0] as Button)?.Focus(); else accept.Focus();
        });
        try { using (stop.Register(() => done.TrySetCanceled(stop))) return await done.Task; }
        finally
        {
            root.SizeChanged -= resize; sheets.Remove(done); layer.Children.Remove(shade); layer.Children.Remove(card);
            if (sheets.Count == 0) layer.Visibility = Visibility.Collapsed;
            if (from is { IsVisible: true }) from.Focus();
        }
    }

    internal Task<bool> Confirm(string icon, string title, string text, string main, bool danger = false, Func<Task>? work = null)
    {
        var words = Muted(text, 14); TextBlock.SetLineHeight(words, 21);
        return Sheet(icon, title, words, main, danger: danger, work: work);
    }
}
