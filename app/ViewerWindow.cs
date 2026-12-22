using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>A tela de outro aparelho, em uma janela própria.</summary>
sealed class ViewerWindow : FrameWindow
{
    readonly MainWindow home; readonly Device device; readonly HomeNode node;
    readonly Image image = new() { Focusable = true, FocusVisualStyle = null, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
    readonly ScrollViewer view = new() { Background = Brushes.Black, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly Grid stage = new() { Background = Brushes.Black }; readonly ContentControl cover = new() { Focusable = false }; readonly ContentControl light = new() { Focusable = false };
    readonly TextBlock status = Muted("", 12.5).OneLine(); readonly Border tools; readonly Button send, monitor, sound, shoot, wide, leaveWide; readonly TextBlock tip = Muted("", 12.5);
    readonly ComboBox quality, zoom, pace; readonly Canvas over = new() { IsHitTestVisible = false, ClipToBounds = true }; readonly Image ghost = new() { Visibility = Visibility.Collapsed, Stretch = Stretch.Fill }; readonly HashSet<int> held = [];
    CancellationTokenSource stop = new(); Viewing? viewing; WriteableBitmap? canvas; int count = 1, place; bool closed, kept; long saved; WindowState before; Point? hand; PointerShape? drawn; readonly System.Windows.Threading.DispatcherTimer settle;
    internal Viewing? Viewing => viewing;
    internal BitmapSource? Shown => canvas;
    internal Image Screen => image;
    internal Image Ghosted => ghost;

    internal ViewerWindow(MainWindow home, Device device)
    {
        (this.home, this.device, node) = (home, device, home.Node);
        Title = $"{device.Name} · Alvis Home"; Width = device.Kind == DeviceKind.Phone ? 520 : 1180; Height = device.Kind == DeviceKind.Phone ? 860 : 780;
        MinWidth = 420; MinHeight = 320; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var work = SystemParameters.WorkArea; Width = Math.Min(Width, work.Width - 40); Height = Math.Min(Height, work.Height - 40);
        Lead.Content = Between(Symbol(Icon(device), 17, "Ink").At(16, 0, 10, 0), Across(Label(device.Name, 13.5, true).OneLine().With(t => t.MaxWidth = 260), light.At(12, 0, 7, 0), status).With(p => p.HorizontalAlignment = HorizontalAlignment.Left));

        // Ferramentas ---------------------------------------------------------------------------------------
        quality = Choice("Qualidade", ["Automática", "Econômica", "Equilibrada", "Alta"], 0, i => { if (viewing is PcViewing pc) { pc.Quality = (Quality)i; } }, 124);
        pace = Choice("Quadros por segundo", [.. FrameRequest.Choices.Select(f => f == 0 ? "FPS automático" : $"{f} fps")], Array.IndexOf(FrameRequest.Choices, node.Settings.Fps), i => { node.Settings.Fps = FrameRequest.Choices[i]; if (viewing is PcViewing pc) pc.Limit = FrameRequest.Choices[i]; }, 134);
        zoom = Choice("Tamanho da imagem", ["Ajustar", "100%", "150%", "200%"], 0, _ => Fit(), 96);
        monitor = Button("Monitor", () => { if (viewing is PcViewing pc) { pc.Monitor = (byte)((pc.Monitor + 1) % count); } }, false, "monitor");
        sound = IconButton("sound", "Som", () => { bool on = !node.Settings.Sound; node.Settings.Sound = on; if (viewing is PcViewing pc) pc.Sound = on; Words(); image.Focus(); }, 34, 17);
        send = IconButton("send", "Enviar arquivos", () => _ = Run(this, () => home.PickFiles(device, this)), 34, 16);
        shoot = IconButton("image", "Salvar imagem", Shoot, 34, 17);
        wide = IconButton("fit", "Tela cheia (F11)", Wide, 34, 17);
        var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (FrameworkElement one in new FrameworkElement[] { quality, pace, zoom, monitor, tip }) left.Children.Add(one.At(0, 3, 10, 3));
        tools = new Border { Padding = new(12, 5, 8, 5), BorderThickness = new(0, 0, 0, 1), Child = Between(null, left, Across(sound, send, shoot, wide)) }.Tone(Border.BackgroundProperty, "Pane").Tone(Border.BorderBrushProperty, "Edge");
        leaveWide = Button("Sair da tela cheia · F11", Wide); leaveWide.HorizontalAlignment = HorizontalAlignment.Right; leaveWide.VerticalAlignment = VerticalAlignment.Top; leaveWide.Margin = new(14); leaveWide.Opacity = .85; leaveWide.Visibility = Visibility.Collapsed; leaveWide.Focusable = false;

        over.Children.Add(ghost); RenderOptions.SetBitmapScalingMode(ghost, BitmapScalingMode.HighQuality);
        view.Content = new Grid { Children = { image, over } }; stage.Children.Add(view); stage.Children.Add(cover); stage.Children.Add(leaveWide);
        // Depois de uma escolha na barra, o teclado volta para o outro aparelho.
        foreach (var one in new[] { quality, pace, zoom }) one.DropDownClosed += (_, _) => image.Focus();
        Page.Content = new DockPanel { Children = { tools.Docked(Dock.Top), stage } };
        image.Named("Tela de " + device.Name);
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

        // Arquivos soltos na imagem vão para o outro PC -------------------------------------------------------
        stage.AllowDrop = device.Kind == DeviceKind.Home;
        stage.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        stage.Drop += async (_, e) => { e.Handled = true; if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) await Run(this, () => home.Send(device, paths, this)); };

        // Mouse e teclado -------------------------------------------------------------------------------------
        image.PreviewMouseDown += (_, e) =>
        {
            image.Focus();
            int op = e.ChangedButton switch { MouseButton.Left => 2, MouseButton.Right => 4, MouseButton.Middle => 6, _ => 0 };
            if (!Hands || op == 0) { if (e.ClickCount == 2 && !Hands) Wide(); return; }
            if (Point(op, e)) { image.CaptureMouse(); e.Handled = true; }
        };
        image.PreviewMouseUp += (_, e) =>
        {
            int op = e.ChangedButton switch { MouseButton.Left => 3, MouseButton.Right => 5, MouseButton.Middle => 7, _ => 0 };
            if (!Hands || op == 0 || !image.IsMouseCaptured) return;
            if (!Point(op, e)) Release();
            if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released && e.MiddleButton == MouseButtonState.Released) image.ReleaseMouseCapture();
            e.Handled = true;
        };
        image.PreviewMouseMove += (_, e) => { if (!Hands) return; if (Point(1, e)) { hand = e.GetPosition(image); settle!.Stop(); settle.Start(); } else hand = null; Ghost(); };
        image.SizeChanged += (_, _) => Ghost();
        // Enquanto a mão se move, o cursor de lá acompanha sem esperar a viagem de ida e volta. Logo depois, vale o lugar que o outro aparelho diz.
        settle = new(TimeSpan.FromMilliseconds(300), System.Windows.Threading.DispatcherPriority.Input, (_, _) => { settle!.Stop(); hand = null; Ghost(); }, Dispatcher); settle.Stop();
        view.PreviewMouseWheel += (_, e) => { if (Hands) e.Handled = Point(8, e, e.Delta); };
        image.PreviewKeyDown += (_, e) => Press(e, true); image.PreviewKeyUp += (_, e) => Press(e, false);
        image.GotKeyboardFocus += (_, _) => Guard(); image.LostKeyboardFocus += (_, _) => Release(); Activated += (_, _) => Guard(); Deactivated += (_, _) => Release();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F11) { e.Handled = true; if (!e.IsRepeat) Wide(); } else if (e.Key == Key.Escape && !Hands && WindowStyle == WindowStyle.None) { e.Handled = true; Wide(); } };

        node.Changed += Later; node.Settings.Changed += Later;
        Loaded += (_, _) => _ = Connect();
        Words();
    }

    bool Hands => viewing?.Rights.Control == true && canvas is not null && cover.Content is null;
    void Said(string text) => Dispatcher.BeginInvoke(() => { if (!closed) Tell(text); });
    void Later() => Dispatcher.BeginInvoke(Words);
    void Pointed() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, Ghost);

    // ---- Conexão ------------------------------------------------------------------------------------------

    async Task Connect()
    {
        stop.Dispose(); stop = new(); var mine = stop; count = 1; kept = false;
        Cover("Conectando…", "", Button("Cancelar", Close));
        try
        {
            if (!node.Trusts(device) && !await home.Trust(device, this)) { Close(); return; }
            var open = await node.View(device, step => Dispatcher.BeginInvoke(() => { if (!closed && viewing is null && stop == mine) { int cut = step.IndexOf(". ", StringComparison.Ordinal); Cover(cut < 0 ? step : step[..cut], cut < 0 ? "" : step[(cut + 2)..], Button("Cancelar", Close)); } }), stop.Token);
            if (closed) { await open.DisposeAsync(); return; }
            viewing = open; open.Changed += Later;
            if (open is PcViewing pc) { pc.Pointed += Pointed; pc.Told += Said; pc.Limit = node.Settings.Fps; if (quality.SelectedIndex > 0) pc.Quality = (Quality)quality.SelectedIndex; }
            if (open is PhoneViewing) Cover("Agora, no celular", $"No menu do Alvis, entre em Sessões e toque em “Mostrar minha tela em {node.Listed}”. A imagem aparece aqui.", Button("Cancelar", Close));
            open.Show = Draw; Words();
            string why = await open.Ended;
            open.Changed -= Later; viewing = null; Release();
            if (closed) return;
            if (canvas is not null) Save(canvas, true);
            Cover("A tela foi encerrada", why, Across(Button("Fechar", Close).At(right: 8), Button("Abrir de novo", () => _ = Connect(), true)));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or ServiceError)
        {
            if (!closed) Cover($"Não deu para abrir {device.Name}", e.Message, Across(Button("Fechar", Close).At(right: 8), Button("Tentar de novo", () => _ = Connect(), true)));
        }
        if (!closed) Words();
    }

    void Cover(string title, string text, FrameworkElement action)
    {
        action.HorizontalAlignment = HorizontalAlignment.Center;
        var head = Label(title, 16, true); head.TextAlignment = TextAlignment.Center; AutomationProperties.SetLiveSetting(head, AutomationLiveSetting.Polite);
        var words = Muted(text, 14); words.TextAlignment = TextAlignment.Center; TextBlock.SetLineHeight(words, 21);
        var column = Stack(Badge(Icon(device), 52).With(b => b.HorizontalAlignment = HorizontalAlignment.Center), head.At(top: 16));
        if (text != "") column.Children.Add(words.At(top: 6));
        column.Children.Add(action.At(top: 20)); column.MaxWidth = 400; column.VerticalAlignment = VerticalAlignment.Center;
        cover.Content = new Border { Child = column, Padding = new(24) }.Tone(Border.BackgroundProperty, "Surface");
        Release(); Words();
    }

    /// <summary>Lê o JPEG fora da tela e desenha só a parte que mudou.</summary>
    async Task Draw(Frame frame)
    {
        if (frame.Jpeg.IsEmpty) return;
        int w, h; byte[] pixels;
        try
        {
            var data = new JpegBitmapDecoder(new MemoryStream(frame.Jpeg.ToArray()), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            (w, h) = (data.PixelWidth, data.PixelHeight);
            if (w < 1 || h < 1 || w > 8192 || h > 8192) return;
            pixels = new byte[w * h * 4];
            new FormatConvertedBitmap(data, PixelFormats.Bgr32, null, 0).CopyPixels(pixels, w * 4, 0);
        }
        catch (Exception e) when (e is FileFormatException or NotSupportedException or ArgumentException or OverflowException) { return; }
        await Dispatcher.InvokeAsync(() =>
        {
            if (closed || viewing is null) return;
            if (frame.Whole) { if (canvas is null || canvas.PixelWidth != w || canvas.PixelHeight != h) { canvas = new(w, h, 96, 96, PixelFormats.Bgr32, null); image.Source = canvas; Fit(); } }
            else if (canvas is null || frame.X + w > canvas.PixelWidth || frame.Y + h > canvas.PixelHeight) { (viewing as PcViewing)?.Refresh(); return; }
            canvas.WritePixels(new(frame.X, frame.Y, w, h), pixels, w * 4, 0);
            if (frame.Count != count || frame.Monitor != place) { (count, place) = (frame.Count, frame.Monitor); Words(); Ghost(); }
            if (cover.Content is not null) { cover.Content = null; Words(); if (IsActive) image.Focus(); }
            if (!kept || Environment.TickCount64 - saved > 30_000) Save(canvas, false);
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    /// <summary>A prévia do cartão: a última imagem vista, pequena e cifrada neste PC.</summary>
    void Save(BitmapSource from, bool now)
    {
        kept = true; saved = Environment.TickCount64;
        double scale = Math.Min(1, 480.0 / from.PixelWidth);
        var small = new WriteableBitmap(new TransformedBitmap(from, new ScaleTransform(scale, scale))); small.Freeze();
        var coder = new JpegBitmapEncoder { QualityLevel = 78, Frames = { BitmapFrame.Create(small) } };
        using var data = new MemoryStream(); coder.Save(data);
        home.Pictures.Keep(device.Id, data.ToArray()); if (now) home.Redraw();
    }

    // ---- Barra --------------------------------------------------------------------------------------------

    void Words()
    {
        if (closed) return;
        bool live = viewing is not null && cover.Content is null, pc = device.Kind == DeviceKind.Home;
        light.Content = live ? Dot("Good", 7) : null;
        status.Text = !live ? "" : viewing is PcViewing now ? (now.Direct ? "Direto na rede" : "Pela internet") + (now.Fps >= 2 ? $" · {now.Fps:0} fps" : "") : "Ao vivo";
        // Com a tela parada quase nada é enviado; o número só ajuda quando há movimento.
        status.ToolTip = viewing is PcViewing { Rate: > 0 } rate ? Size(rate.Rate) + "/s" : null;
        pace.Visibility = pc ? Visibility.Visible : Visibility.Collapsed;
        pace.ToolTip = viewing is PcViewing { Direct: false } ? $"Quadros por segundo. Pela internet, o máximo é {FrameRequest.Online}." : "Quadros por segundo";
        Ghost();
        quality.Visibility = pc ? Visibility.Visible : Visibility.Collapsed;
        monitor.Visibility = pc && count > 1 ? Visibility.Visible : Visibility.Collapsed;
        monitor.ToolTip = $"Este PC tem {count} monitores. Clique para ver o próximo.";
        if (monitor.Content is StackPanel { Children: [.., TextBlock label] }) label.Text = $"Monitor {place + 1} de {count}";
        monitor.Named($"Monitor {place + 1} de {count}. Ver o próximo");
        send.Visibility = pc ? Visibility.Visible : Visibility.Collapsed;
        bool may = viewing?.Rights.Control == true;
        tip.Text = live && pc && !may ? "Só a imagem e o som" : ""; tip.ToolTip = ($"Para usar o mouse e o teclado daqui, abra o Alvis Home em {device.Name} e libere em “O que pode fazer”, no menu do cartão deste aparelho.");
        sound.Visibility = send.Visibility; string voice = node.Settings.Sound ? "Desligar o som" : "Ligar o som";
        if (!Equals(sound.ToolTip, voice)) { sound.Content = Symbol(node.Settings.Sound ? "sound" : "mute", 17); sound.ToolTip = voice; sound.Named(voice); }
        Guard();
        tip.Visibility = tip.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        shoot.IsEnabled = canvas is not null; zoom.IsEnabled = canvas is not null; wide.IsEnabled = live || WindowStyle == WindowStyle.None;
    }

    void Fit()
    {
        if (canvas is null) return;
        double factor = zoom.SelectedIndex switch { 1 => 1, 2 => 1.5, 3 => 2, _ => 0 };
        var dpi = VisualTreeHelper.GetDpi(image);
        image.Width = factor == 0 ? double.NaN : canvas.PixelWidth * factor / dpi.DpiScaleX / Theme.Scale;
        image.Height = factor == 0 ? double.NaN : canvas.PixelHeight * factor / dpi.DpiScaleY / Theme.Scale;
        view.HorizontalScrollBarVisibility = view.VerticalScrollBarVisibility = factor == 0 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    void Wide()
    {
        bool full = WindowStyle != WindowStyle.None;
        if (full && cover.Content is not null) return;
        if (full) { before = WindowState; WindowState = WindowState.Normal; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowState = WindowState.Maximized; }
        else { WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; WindowState = before; }
        Bare = full; tools.Visibility = full ? Visibility.Collapsed : Visibility.Visible; leaveWide.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        image.Focus(); Words();
    }

    void Shoot()
    {
        if (canvas is null) return;
        var copy = canvas.Clone(); copy.Freeze();
        var dialog = new SaveFileDialog { Filter = "Imagem PNG|*.png", FileName = $"{device.Name} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png" };
        if (dialog.ShowDialog(this) != true) return;
        _ = Run(this, () => { using var file = File.Create(dialog.FileName); new PngBitmapEncoder { Frames = { BitmapFrame.Create(copy) } }.Save(file); Tell("Imagem salva."); return Task.CompletedTask; });
    }

    // ---- Cursor -------------------------------------------------------------------------------------------

    /// <summary>Um ponto discreto no lugar do cursor deste PC, para o do outro aparelho sobressair.</summary>
    static readonly Lazy<Cursor> dot = new(() =>
    {
        const int size = 32; var data = new byte[62 + size * size * 4 + size * 4]; using var file = new MemoryStream(data); using var write = new BinaryWriter(file);
        foreach (short v in new short[] { 0, 2, 1 }) write.Write(v);
        write.Write(new byte[] { size, size, 0, 0 }); write.Write((short)(size / 2)); write.Write((short)(size / 2)); write.Write(data.Length - 22); write.Write(22);
        write.Write(40); write.Write(size); write.Write(size * 2); write.Write((short)1); write.Write((short)32); write.Write(new byte[24]);
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            double far = Math.Sqrt(Math.Pow(x - size / 2 + .5, 2) + Math.Pow(y - size / 2 + .5, 2)), ink = Math.Clamp(4.5 - far, 0, 1), light = Math.Clamp(3 - far, 0, 1);
            byte tone = (byte)(255 * light); write.Write(new[] { tone, tone, tone, (byte)(200 * ink) });
        }
        return new(new MemoryStream(data));
    });

    /// <summary>Põe o cursor do outro aparelho sobre a imagem e tira o deste PC do caminho.</summary>
    void Ghost()
    {
        if (closed) return;
        var there = (viewing as PcViewing)?.Pointer;
        bool live = canvas is not null && viewing is PcViewing && cover.Content is null, seen = live && there is { Visible: true } && there.Monitor == place;
        image.Cursor = !live || !Hands && !seen ? null : Hands && seen ? Cursors.None : dot.Value;
        ghost.Visibility = seen ? Visibility.Visible : Visibility.Collapsed;
        if (!seen) return;
        double fit = Math.Min(image.ActualWidth / canvas!.PixelWidth, image.ActualHeight / canvas.PixelHeight), wide = canvas.PixelWidth * fit, tall = canvas.PixelHeight * fit;
        if (!(fit > 0)) return;
        var shape = there!.Shape ?? PointerShape.Arrow;
        if (!ReferenceEquals(shape, drawn))
        {
            drawn = shape;
            var made = BitmapSource.Create(shape.Width, shape.Height, 96, 96, PixelFormats.Pbgra32, null, shape.Data, shape.Width * 4); made.Freeze(); ghost.Source = made;
        }
        // No tamanho em que aparece lá, mas nunca menor do que um cursor comum daqui: em uma imagem reduzida, ele sumiria.
        double size = Math.Max(wide / there.Across, 32d / Math.Max(shape.Width, shape.Height));
        var at = hand ?? new((image.ActualWidth - wide) / 2 + there.X * wide, (image.ActualHeight - tall) / 2 + there.Y * tall);
        at = image.TranslatePoint(at, over);
        (ghost.Width, ghost.Height) = (shape.Width * size, shape.Height * size);
        Canvas.SetLeft(ghost, at.X - shape.HotX * size); Canvas.SetTop(ghost, at.Y - shape.HotY * size);
    }

    // ---- Controle -----------------------------------------------------------------------------------------

    /// <summary>A posição na imagem, de 0 a 1. Nulo fora dela.</summary>
    internal static (double X, double Y)? Map(Point at, Size area, int width, int height)
    {
        double scale = Math.Min(area.Width / width, area.Height / height);
        if (!(scale > 0) || double.IsInfinity(scale)) return null;
        double w = width * scale, h = height * scale, x = (at.X - (area.Width - w) / 2) / w, y = (at.Y - (area.Height - h) / 2) / h;
        return x is < 0 or > 1 || y is < 0 or > 1 ? null : (x, y);
    }

    bool Point(int op, MouseEventArgs e, int delta = 0)
    {
        if (canvas is null || viewing is null || Map(e.GetPosition(image), image.RenderSize, canvas.PixelWidth, canvas.PixelHeight) is not var (x, y)) return false;
        viewing.Input(RemoteInput.Pointer(op, x, y, delta));
        return true;
    }

    void Press(KeyEventArgs e, bool down)
    {
        if (!Hands) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key == Key.DeadCharProcessed ? e.DeadCharProcessedKey : e.Key;
        if (key == Key.F11) return;
        int code = KeyInterop.VirtualKeyFromKey(key);
        if (code is < 8 or >= 255 or (>= 0xAD and <= 0xAF)) return;
        if (down) held.Add(code); else held.Remove(code);
        viewing!.Input([(byte)(down ? 9 : 10), (byte)code]); e.Handled = true;
    }

    /// <summary>Nada fica apertado no outro PC quando o controle volta para cá.</summary>
    void Release()
    {
        if (image.IsMouseCaptured) image.ReleaseMouseCapture();
        held.Clear(); viewing?.Input([0]); Guard();
    }

    // ---- Teclas do Windows --------------------------------------------------------------------------------

    KeyHook? hook; volatile bool grabs;
    /// <summary>Com a tela em uso, todas as teclas vão para lá, até as que o Windows guardaria para si. Clicar fora devolve o teclado.</summary>
    void Guard()
    {
        grabs = !closed && IsActive && Hands && image.IsKeyboardFocused;
        if (grabs) hook ??= new(Taken); else { hook?.Dispose(); hook = null; }
    }
    internal bool Taken(int key, bool down)
    {
        if (viewing is not { } there || down && !grabs) return false;
        there.Input([(byte)(down ? 9 : 10), (byte)key]);
        return true;
    }
    internal bool Grabs => grabs && hook is { Working: true };

    protected override void OnClosed(EventArgs e)
    {
        closed = true; Guard(); stop.Cancel(); node.Changed -= Later; node.Settings.Changed -= Later;
        if (canvas is not null) Save(canvas, true);
        if (viewing is { } open) _ = open.DisposeAsync().AsTask();
        base.OnClosed(e);
    }
}
