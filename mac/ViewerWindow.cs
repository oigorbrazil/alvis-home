using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>A tela de outro aparelho, em uma janela própria.</summary>
sealed class ViewerWindow : FrameWindow
{
    readonly MainWindow home; readonly Device device; readonly HomeNode node;
    readonly Image image = new() { Focusable = true, FocusAdorner = null, Stretch = Stretch.Uniform };
    readonly ScrollViewer view = new() { Background = Brushes.Black, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly Panel stage = new() { Background = Brushes.Black };
    readonly ContentControl cover = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch }, light = new();
    readonly TextBlock status = Muted("", 12.5).OneLine(), tip = Muted("", 12.5); readonly Border tools; readonly Button send, monitor, sound, shoot, wide, leaveWide;
    readonly ComboBox quality, zoom, pace; readonly Canvas over = new() { IsHitTestVisible = false, ClipToBounds = true }; readonly Image ghost = new() { IsVisible = false, Stretch = Stretch.Fill }; readonly RemoteKeys keys;
    CancellationTokenSource stop = new(); Viewing? viewing; WriteableBitmap? canvas; IPointer? grip; int count = 1, place; bool closed, kept; long saved; double wheel; Point? hand; PointerShape? drawn; readonly DispatcherTimer settle;
    internal Viewing? Viewing => viewing;
    internal WriteableBitmap? Shown => canvas;
    internal Image Screen => image;
    internal Image Ghosted => ghost;

    internal ViewerWindow(MainWindow home, Device device)
    {
        (this.home, this.device, node) = (home, device, home.Node);
        keys = new(packet => viewing?.Input(packet));
        bool phone = device.Kind is DeviceKind.Phone;
        Title = $"{device.Name} · Alvis Home"; Width = phone ? 520 : 1180; Height = phone ? 860 : 780;
        MinWidth = 420; MinHeight = 320; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Screens.Primary is { } at) { var work = at.WorkingArea.Size.ToSize(at.Scaling); Width = Math.Min(Width, work.Width - 40); Height = Math.Min(Height, work.Height - 40); }
        Lead.Content = Between(Symbol(Icon(device), 17, "Ink").At(4, 0, 10, 0), Across(Label(device.Name, 13.5, true).OneLine().With(t => t.MaxWidth = 260), light.At(12, 0, 7, 0), status).With(p => { p.HorizontalAlignment = HorizontalAlignment.Left; p.IsHitTestVisible = false; }));

        // Ferramentas ---------------------------------------------------------------------------------------
        quality = Choice("Qualidade", ["Automática", "Econômica", "Equilibrada", "Alta"], 0, i => { if (viewing is PcViewing pc) { pc.Quality = (Quality)i; } }, 124);
        pace = Choice("Quadros por segundo", [.. FrameRequest.Choices.Select(f => f == 0 ? "FPS automático" : $"{f} fps")], Array.IndexOf(FrameRequest.Choices, node.Settings.Fps), i => { node.Settings.Fps = FrameRequest.Choices[i]; if (viewing is PcViewing pc) pc.Limit = FrameRequest.Choices[i]; }, 134);
        zoom = Choice("Tamanho da imagem", ["Ajustar", "100%", "150%", "200%"], 0, _ => Fit(), 96);
        monitor = Button("Monitor", () => { if (viewing is PcViewing pc) { pc.Monitor = (byte)((pc.Monitor + 1) % count); } }, false, "monitor");
        sound = IconButton("sound", "Som", () => { bool on = !node.Settings.Sound; node.Settings.Sound = on; if (viewing is PcViewing pc) pc.Sound = on; Words(); image.Focus(); }, 34, 17);
        send = IconButton("send", "Enviar arquivos", () => _ = Run(this, () => home.PickFiles(device, this)), 34, 16);
        shoot = IconButton("image", "Salvar imagem", () => _ = Run(this, Shoot), 34, 17);
        wide = IconButton("fit", "Tela cheia (⌃⌘F)", Wide, 34, 17);
        var left = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var one in new Control[] { quality, pace, zoom, monitor, tip }) left.Children.Add(one.At(0, 3, 10, 3));
        tools = new Border { Padding = new(12, 5, 8, 5), BorderThickness = new(0, 0, 0, 1), Child = Between(null, left, Across(sound, send, shoot, wide)) }.Tone(Border.BackgroundProperty, "Pane").Tone(Border.BorderBrushProperty, "Edge");
        leaveWide = Button("Sair da tela cheia · ⌃⌘F", Wide);
        leaveWide.HorizontalAlignment = HorizontalAlignment.Right; leaveWide.VerticalAlignment = VerticalAlignment.Top; leaveWide.Margin = new(14); leaveWide.Opacity = .85; leaveWide.IsVisible = leaveWide.Focusable = false;

        over.Children.Add(ghost); RenderOptions.SetBitmapInterpolationMode(ghost, BitmapInterpolationMode.HighQuality);
        view.Content = new Panel { Children = { image, over } }; stage.Children.Add(view); stage.Children.Add(cover); stage.Children.Add(leaveWide);
        // Depois de uma escolha na barra, o teclado volta para o outro aparelho.
        foreach (var one in new[] { quality, pace, zoom }) one.DropDownClosed += (_, _) => image.Focus();
        Page.Content = new DockPanel { Children = { tools.Docked(Dock.Top), stage } };
        image.Named("Tela de " + device.Name);
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);

        // Arquivos soltos na imagem vão para o outro aparelho -------------------------------------------------
        DragDrop.SetAllowDrop(stage, device.Kind == DeviceKind.Home);
        stage.AddHandler(DragDrop.DragOverEvent, (_, e) => { e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        stage.AddHandler(DragDrop.DropEvent, async (_, e) => { e.Handled = true; var paths = MainWindow.Paths(e.DataTransfer.TryGetFiles()); await Run(this, () => home.Send(device, paths, this)); });

        // Mouse e teclado -------------------------------------------------------------------------------------
        image.PointerPressed += (_, e) =>
        {
            image.Focus();
            int op = e.GetCurrentPoint(image).Properties.PointerUpdateKind switch { PointerUpdateKind.LeftButtonPressed => 2, PointerUpdateKind.RightButtonPressed => 4, PointerUpdateKind.MiddleButtonPressed => 6, _ => 0 };
            if (!Hands || op == 0) { if (e.ClickCount == 2 && !Hands) Wide(); return; }
            if (Point(op, e)) { e.Pointer.Capture(image); grip = e.Pointer; e.Handled = true; }
        };
        image.PointerReleased += (_, e) =>
        {
            var now = e.GetCurrentPoint(image).Properties;
            int op = now.PointerUpdateKind switch { PointerUpdateKind.LeftButtonReleased => 3, PointerUpdateKind.RightButtonReleased => 5, PointerUpdateKind.MiddleButtonReleased => 7, _ => 0 };
            if (!Hands || op == 0 || grip is null) return;
            if (!Point(op, e)) Release();
            if (!now.IsLeftButtonPressed && !now.IsRightButtonPressed && !now.IsMiddleButtonPressed) { grip?.Capture(null); grip = null; }
            e.Handled = true;
        };
        image.PointerMoved += (_, e) => { if (!Hands) return; if (Point(1, e)) { hand = e.GetPosition(image); settle!.Stop(); settle.Start(); } else hand = null; Ghost(); };
        image.SizeChanged += (_, _) => Ghost();
        // Enquanto a mão se move, o cursor de lá acompanha sem esperar a viagem de ida e volta. Logo depois, vale o lugar que o outro aparelho diz.
        settle = new() { Interval = TimeSpan.FromMilliseconds(300) }; settle.Tick += (_, _) => { settle.Stop(); hand = null; Ghost(); };
        view.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (!Hands) return;
            e.Handled = true;
            // O trackpad manda muitos passos pequenos; a sobra de cada um entra no seguinte.
            wheel += e.Delta.Y * 120; int step = (int)wheel;
            if (step != 0) { wheel -= step; Point(8, e, step); }
        }, RoutingStrategies.Tunnel);
        image.AddHandler(KeyDownEvent, Press, RoutingStrategies.Tunnel);
        image.KeyUp += (_, e) => { if (Hands) { keys.Up(e.Key); e.Handled = true; } };
        image.AddHandler(TextInputMethodClientRequestedEvent, (_, e) => e.Client = new Writer(image));
        image.TextInput += (_, e) => { if (Hands) { keys.Write(e.Text); e.Handled = true; } };
        image.GotFocus += (_, _) => Guard(); image.LostFocus += (_, _) => Release(); Activated += (_, _) => Guard(); Deactivated += (_, _) => Release();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F && e.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Control)) { e.Handled = true; Release(); Wide(); }
            else if (e.Key == Key.Escape && !Hands && !Busy && WindowState == WindowState.FullScreen) { e.Handled = true; Wide(); }
        }, RoutingStrategies.Tunnel);
        // O botão verde da janela também entra e sai da tela cheia.
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) { bool full = WindowState == WindowState.FullScreen; Bare = full; tools.IsVisible = !full; leaveWide.IsVisible = full; image.Focus(); Words(); } };

        node.Changed += Later; node.Settings.Changed += Later; Look.Changed += Fit;
        Opened += (_, _) => _ = Connect();
        Words();
    }

    bool Hands => viewing?.Rights.Control == true && canvas is not null && cover.Content is null;
    /// <summary>Com o teclado no outro aparelho, ⌘W e os outros atalhos vão para lá.</summary>
    protected override bool Grabs => Hands && image.IsFocused;
    void Said(string text) => Dispatcher.UIThread.Post(() => { if (!closed) Tell(text); });
    void Later() => Dispatcher.UIThread.Post(Words);
    void Pointed() => Dispatcher.UIThread.Post(Ghost, DispatcherPriority.Render);

    // ---- Conexão ------------------------------------------------------------------------------------------

    async Task Connect()
    {
        stop.Dispose(); stop = new(); var mine = stop; count = 1; kept = false;
        Cover("Conectando…", "", Button("Cancelar", Close));
        try
        {
            if (!node.Trusts(device) && !await home.Trust(device, this)) { Close(); return; }
            var open = await node.View(device, step => Dispatcher.UIThread.Post(() => { if (!closed && viewing is null && stop == mine) { int cut = step.IndexOf(". ", StringComparison.Ordinal); Cover(cut < 0 ? step : step[..cut], cut < 0 ? "" : step[(cut + 2)..], Button("Cancelar", Close)); } }), stop.Token);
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

    void Cover(string title, string text, Control action)
    {
        action.HorizontalAlignment = HorizontalAlignment.Center;
        var head = Label(title, 16, true); head.TextAlignment = TextAlignment.Center; AutomationProperties.SetLiveSetting(head, AutomationLiveSetting.Polite);
        var words = Muted(text, 14); words.TextAlignment = TextAlignment.Center; words.LineHeight = 21;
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
        int w, h; int[] pixels;
        try
        {
            using var data = new Photo(new MemoryStream(frame.Jpeg.ToArray()));
            (w, h) = (data.PixelSize.Width, data.PixelSize.Height);
            if (w < 1 || h < 1 || w > 8192 || h > 8192) return;
            pixels = Pixels(data);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or InvalidOperationException or OverflowException) { return; }
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (closed || viewing is null) return;
            if (frame.Whole) { if (canvas is null || canvas.PixelSize != new PixelSize(w, h)) { var old = canvas; canvas = new(new(w, h), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque); image.Source = canvas; old?.Dispose(); Fit(); } }
            else if (canvas is null || frame.X + w > canvas.PixelSize.Width || frame.Y + h > canvas.PixelSize.Height) { (viewing as PcViewing)?.Refresh(); return; }
            using (var into = canvas.Lock())
                for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(pixels, y * w, into.Address + (nint)(frame.Y + y) * into.RowBytes + frame.X * 4, w);
            image.InvalidateVisual();
            if (frame.Count != count || frame.Monitor != place) { (count, place) = (frame.Count, frame.Monitor); Words(); Ghost(); }
            if (cover.Content is not null) { cover.Content = null; Words(); if (IsActive) image.Focus(); }
            if (!kept || Environment.TickCount64 - saved > 30_000) Save(canvas, false);
        }, DispatcherPriority.Render);
    }

    /// <summary>A prévia do cartão: a última imagem vista, pequena e só neste Mac.</summary>
    void Save(Photo from, bool now)
    {
        kept = true; saved = Environment.TickCount64;
        double scale = Math.Min(1, 480.0 / from.PixelSize.Width);
        PixelSize size = new(Math.Max(1, (int)(from.PixelSize.Width * scale)), Math.Max(1, (int)(from.PixelSize.Height * scale)));
        using var small = new RenderTargetBitmap(size);
        using (var ink = small.CreateDrawingContext())
        using (ink.PushRenderOptions(new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
            ink.DrawImage(from, new(from.Size), new(0, 0, size.Width, size.Height));
        using var data = new MemoryStream(); small.Save(data, new JpegBitmapEncoderOptions { Quality = 78 });
        home.Pictures.Keep(device.Id, data.ToArray()); if (now) home.Redraw();
    }

    // ---- Barra --------------------------------------------------------------------------------------------

    void Words()
    {
        if (closed) return;
        bool live = viewing is not null && cover.Content is null, pc = device.Kind == DeviceKind.Home, full = WindowState == WindowState.FullScreen;
        light.Content = live ? Dot("Good", 7) : null;
        status.Text = !live ? "" : viewing is PcViewing now ? (now.Direct ? "Direto na rede" : "Pela internet") + (now.Fps >= 2 ? $" · {now.Fps:0} fps" : "") : "Ao vivo";
        // Com a tela parada quase nada é enviado; o número só ajuda quando há movimento.
        status.Hint(viewing is PcViewing { Rate: > 0 } rate ? Size(rate.Rate) + "/s" : "");
        quality.IsVisible = pace.IsVisible = pc; pace.Hint(viewing is PcViewing { Direct: false } ? $"Quadros por segundo. Pela internet, o máximo é {FrameRequest.Online}." : "Quadros por segundo"); Ghost(); monitor.IsVisible = pc && count > 1; send.IsVisible = pc;
        monitor.Hint($"Este aparelho tem {count} monitores. Clique para ver o próximo.");
        if (monitor.Content is StackPanel { Children: [.., TextBlock label] }) label.Text = $"Monitor {place + 1} de {count}";
        monitor.Named($"Monitor {place + 1} de {count}. Ver o próximo");
        bool may = viewing?.Rights.Control == true;
        bool deaf = live && pc && may && !Machine.UsesMouse;
        tip.Text = live && pc && !may ? "Só a imagem e o som" : deaf ? "⌘Tab fica neste Mac" : "";
        tip.Hint(deaf ? "Para ⌘Tab e ⌘Espaço também irem ao outro aparelho, libere o Alvis Home em Acessibilidade, nos Ajustes do macOS." : $"Para usar o mouse e o teclado daqui, abra o Alvis Home em {device.Name} e libere em “O que pode fazer”, no menu do cartão deste Mac.");
        sound.IsVisible = pc; string voice = node.Settings.Sound ? "Desligar o som" : "Ligar o som";
        if (!Equals(sound.Tag, voice)) { sound.Content = Symbol(node.Settings.Sound ? "sound" : "mute", 17); sound.Tag = voice; sound.Hint(voice).Named(voice); }
        Guard();
        tip.IsVisible = tip.Text != "";
        shoot.IsEnabled = canvas is not null; zoom.IsEnabled = canvas is not null; wide.IsEnabled = live || full;
    }

    void Fit()
    {
        if (canvas is null) return;
        double factor = zoom.SelectedIndex switch { 1 => 1, 2 => 1.5, 3 => 2, _ => 0 }, points = RenderScaling * Look.Scale;
        image.Width = factor == 0 ? double.NaN : canvas.PixelSize.Width * factor / points;
        image.Height = factor == 0 ? double.NaN : canvas.PixelSize.Height * factor / points;
        view.HorizontalScrollBarVisibility = view.VerticalScrollBarVisibility = factor == 0 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    void Wide()
    {
        bool full = WindowState != WindowState.FullScreen;
        if (full && cover.Content is not null) return;
        WindowState = full ? WindowState.FullScreen : WindowState.Normal;
    }

    async Task Shoot()
    {
        if (canvas is null) return;
        // A imagem é a do momento do clique, não a de quando a pessoa escolhe a pasta.
        using var data = new MemoryStream(); canvas.Save(data, new PngBitmapEncoderOptions());
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Salvar imagem", SuggestedFileName = $"{device.Name} {DateTime.Now:yyyy-MM-dd HH.mm.ss}", DefaultExtension = "png", FileTypeChoices = [FilePickerFileTypes.ImagePng] });
        if (file?.TryGetLocalPath() is not { } path) return;
        await File.WriteAllBytesAsync(path, data.ToArray());
        Tell("Imagem salva.");
    }

    // ---- Cursor -------------------------------------------------------------------------------------------

    /// <summary>Um ponto discreto no lugar do cursor deste Mac, para o do outro aparelho sobressair.</summary>
    static readonly Lazy<Cursor> dot = new(() =>
    {
        const int size = 16; using var picture = new RenderTargetBitmap(new(size, size));
        using (var ink = picture.CreateDrawingContext()) ink.DrawEllipse(Brushes.White, new Pen(new SolidColorBrush(Colors.Black, .8), 1.5), new(size / 2d, size / 2d), 3.2, 3.2);
        return new(picture, new(size / 2, size / 2));
    });
    static readonly Lazy<Cursor> none = new(() => new(StandardCursorType.None));

    /// <summary>Põe o cursor do outro aparelho sobre a imagem e tira o deste Mac do caminho.</summary>
    void Ghost()
    {
        if (closed) return;
        var there = (viewing as PcViewing)?.Pointer;
        bool live = canvas is not null && viewing is PcViewing && cover.Content is null, seen = live && there is { Visible: true } && there.Monitor == place;
        image.Cursor = !live || !Hands && !seen ? null : Hands && seen ? none.Value : dot.Value;
        ghost.IsVisible = seen;
        if (!seen) return;
        var room = image.Bounds.Size; double fit = Math.Min(room.Width / canvas!.PixelSize.Width, room.Height / canvas.PixelSize.Height), wide = canvas.PixelSize.Width * fit, tall = canvas.PixelSize.Height * fit;
        if (!(fit > 0)) return;
        var shape = there!.Shape ?? PointerShape.Arrow;
        if (!ReferenceEquals(shape, drawn))
        {
            drawn = shape;
            var made = new WriteableBitmap(new(shape.Width, shape.Height), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var into = made.Lock()) for (int y = 0; y < shape.Height; y++) System.Runtime.InteropServices.Marshal.Copy(shape.Data, y * shape.Width, into.Address + y * into.RowBytes, shape.Width);
            var old = ghost.Source as IDisposable; ghost.Source = made; old?.Dispose();
        }
        // No tamanho em que aparece lá, mas nunca menor do que um cursor comum daqui: em uma imagem reduzida, ele sumiria.
        double size = Math.Max(wide / there.Across, 32d / Math.Max(shape.Width, shape.Height));
        var at = hand ?? new((room.Width - wide) / 2 + there.X * wide, (room.Height - tall) / 2 + there.Y * tall);
        at = image.TranslatePoint(at, over) ?? at;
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

    bool Point(int op, PointerEventArgs e, int delta = 0)
    {
        if (canvas is null || viewing is null || Map(e.GetPosition(image), image.Bounds.Size, canvas.PixelSize.Width, canvas.PixelSize.Height) is not var (x, y)) return false;
        viewing.Input(RemoteInput.Pointer(op, x, y, delta));
        return true;
    }

    void Press(object? sender, KeyEventArgs e)
    {
        if (!Hands || e.Handled) return;
        e.Handled = keys.Down(e.Key, e.KeyModifiers, e.KeySymbol);
    }

    /// <summary>Nada fica apertado no outro aparelho quando o controle volta para cá.</summary>
    void Release()
    {
        grip?.Capture(null); grip = null; keys.Clear();
        viewing?.Input([0]); Guard();
    }

    /// <summary>Com a tela em uso, ⌘Tab, ⌘Espaço e os outros atalhos do macOS também vão para lá. Clicar fora devolve o teclado.</summary>
    void Guard() => Machine.Hear(this, !closed && IsActive && Grabs ? (place, with, down) => Grabs && keys.Taken(place, with, down, device.Mac) : null);

    protected override void OnClosed(EventArgs e)
    {
        closed = true; Guard(); stop.Cancel(); node.Changed -= Later; node.Settings.Changed -= Later; Look.Changed -= Fit;
        if (canvas is not null) Save(canvas, true);
        if (viewing is { } open) _ = open.DisposeAsync().AsTask();
        base.OnClosed(e);
    }

    /// <summary>Diz ao macOS que aqui se escreve. Sem isso, ele não junta o acento com a letra seguinte.</summary>
    sealed class Writer(Visual place) : TextInputMethodClient
    {
        public override Visual TextViewVisual => place;
        public override bool SupportsPreedit => false;
        public override bool SupportsSurroundingText => false;
        public override string SurroundingText => "";
        public override Rect CursorRectangle => default;
        public override TextSelection Selection { get; set; }
    }
}
