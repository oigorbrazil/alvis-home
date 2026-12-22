using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using static AlvisHome.Ui;

namespace AlvisHome;

/// <summary>Uma grade que divide a largura em colunas iguais e nunca deixa um cartão estreito demais.</summary>
sealed class CardGrid : Panel
{
    const double Least = 200, Most = 340, Gap = 14;
    int columns = 1; double wide = Least, tall;

    protected override Size MeasureOverride(Size room)
    {
        double width = double.IsInfinity(room.Width) ? 900 : room.Width;
        columns = Math.Max(1, (int)((width + Gap) / (Least + Gap)));
        // Em uma coluna só, o cartão ocupa a largura toda.
        wide = Math.Min(columns == 1 ? width : Most, Math.Max(0, (width - Gap * (columns - 1)) / columns)); tall = 0;
        foreach (var child in Children) { child.Measure(new(wide, double.PositiveInfinity)); tall = Math.Max(tall, child.DesiredSize.Height); }
        int rows = (Children.Count + columns - 1) / columns;
        return new(width, Math.Max(0, rows * (tall + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size size)
    {
        for (int i = 0; i < Children.Count; i++) Children[i].Arrange(new(i % columns * (wide + Gap), i / columns * (tall + Gap), wide, tall));
        return size;
    }
}

/// <summary>Um aparelho no painel, em cartão ou em linha. Clicar abre a tela; soltar arquivos envia.</summary>
sealed class DeviceCard : Panel
{
    readonly MainWindow window; readonly bool line;
    readonly Button open; readonly Border picture = new() { CornerRadius = new(9), ClipToBounds = true }, drop; readonly Panel face = new();
    readonly ContentControl light = new(), mark = new();
    readonly TextBlock name = Label("", 14, true).OneLine(), about = Muted("", 12.5).OneLine();
    readonly Button star, more; readonly ProgressBar progress = new() { Height = 4, MinHeight = 4, IsVisible = false, IsHitTestVisible = false };
    string shown = "", pictured = "-"; Transfer? carrying;
    internal Device Device { get; private set; }

    internal DeviceCard(MainWindow window, Device device, bool line)
    {
        (this.window, Device, this.line) = (window, device, line);
        progress.Tone(Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty, "Accent");
        star = IconButton("star", "Favorito", () => window.Node.Settings.Star(Device.Id, !Starred), 28, 15);
        more = IconButton("more", "Mais ações", () => { }, 28, 16);
        more.Click += (_, _) => Menu().ShowAt(more);
        ContextRequested += (_, e) => { e.Handled = true; Menu().ShowAt(this, true); };

        open = Button("", () => window.Open(Device));
        open.HorizontalAlignment = HorizontalAlignment.Stretch; open.HorizontalContentAlignment = HorizontalAlignment.Stretch; open.VerticalContentAlignment = VerticalAlignment.Stretch; open.Padding = new(0);
        open.CornerRadius = new(line ? 12 : 14);
        open.Tone(Avalonia.Controls.Button.BackgroundProperty, line ? "Surface" : "Pane");
        if (line) open.BorderThickness = new(0);
        Children.Add(open);

        picture.Tone(Border.BackgroundProperty, "InputSurface"); picture.Child = face;
        if (line)
        {
            picture.Width = 64; picture.Height = 40; picture.CornerRadius = new(7);
            name.Margin = new(8, 0, 0, 0);
            open.Content = Between(picture.At(10, 8, 14, 8), Stack(Between(light, name), about.At(top: 2)).With(s => s.VerticalAlignment = VerticalAlignment.Center).At(right: 84));
            Children.Add(Across(star, more).At(right: 10).With(p => p.HorizontalAlignment = HorizontalAlignment.Right));
            progress.VerticalAlignment = VerticalAlignment.Bottom; progress.Margin = new(12, 0, 12, 2);
        }
        else
        {
            picture.Margin = new(6, 6, 6, 0); picture.Height = 132;
            var foot = Stack(Between(light, name.At(left: 8, right: 60)), Between(mark, about.At(left: 6)).At(top: 4)).At(12, 10, 8, 12);
            open.Content = new DockPanel { Children = { picture.Docked(Dock.Top), foot } };
            Children.Add(Across(star, more).At(right: 7, bottom: 28).With(p => { p.HorizontalAlignment = HorizontalAlignment.Right; p.VerticalAlignment = VerticalAlignment.Bottom; }));
            progress.VerticalAlignment = VerticalAlignment.Bottom; progress.Margin = new(14, 0, 14, 4);
        }
        Children.Add(progress);

        drop = new Border { CornerRadius = new(line ? 12 : 14), BorderThickness = new(2), IsVisible = false, IsHitTestVisible = false, Child = Across(Symbol("send", 16, "Ink").At(right: 8), Label("Soltar para enviar", 13, true)).With(p => p.HorizontalAlignment = HorizontalAlignment.Center) }
            .Tone(Border.BackgroundProperty, "Selection").Tone(Border.BorderBrushProperty, "Accent");
        Children.Add(drop);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, Over); AddHandler(DragDrop.DragOverEvent, Over); AddHandler(DragDrop.DragLeaveEvent, (_, _) => drop.IsVisible = false);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            drop.IsVisible = false; e.Handled = true;
            if (Accepts(e)) { var paths = MainWindow.Paths(e.DataTransfer.TryGetFiles()); await Run(this, () => window.Send(Device, paths)); }
        });
        Update(device);
    }

    bool Starred => window.Node.Settings.Favorites.Contains(Device.Id);
    bool Accepts(DragEventArgs e) => Device.Kind == DeviceKind.Home && e.DataTransfer.Contains(DataFormat.File);

    void Over(object? sender, DragEventArgs e)
    {
        bool good = Accepts(e);
        e.DragEffects = good ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true;
        drop.IsVisible = good;
    }

    /// <summary>Muda só o que mudou: o painel é atualizado várias vezes por segundo durante um envio.</summary>
    internal void Update(Device device)
    {
        Device = device;
        var node = window.Node;
        bool online = node.Online(device), near = node.Near(device), starred = Starred;
        carrying = node.Transfers.FirstOrDefault(t => t.Active && t.DeviceId == device.Id);
        progress.IsVisible = carrying is { State: TransferState.Running };
        if (carrying is { Total: > 0 } moving) progress.Value = 100.0 * moving.Moved / moving.Total;
        string text = carrying is not null ? (carrying.State == TransferState.Connecting ? carrying.Step : $"{(carrying.Outgoing ? "Enviando" : "Recebendo")} {Size(carrying.Moved)} de {Size(carrying.Total)}")
            : device.Kind == DeviceKind.Alvis ? "Instale o Alvis Home para usar" : device.Kind == DeviceKind.Pocket ? online ? "Com o Alvis Home aberto" : "Visto " + Ago(device.Seen) : online ? near ? "Disponível · na sua rede" : "Disponível" : device.Kind == DeviceKind.Phone ? "Abra o Alvis no celular" : "Visto " + Ago(device.Seen);
        string now = $"{device.Name}|{online}|{near}|{starred}|{text}";
        if (now != shown)
        {
            shown = now;
            name.Text = device.Name; about.Text = text; name.Hint(device.Name);
            light.Content = Dot(online ? "Good" : "SwitchOff", 8); mark.Content = Symbol(Icon(device), 13);
            star.Content = Symbol("star", 15, starred ? "Ink" : "Muted", starred);
            star.Named(starred ? $"Tirar {device.Name} dos favoritos" : $"Pôr {device.Name} nos favoritos").Hint(starred ? "Tirar dos favoritos" : "Pôr nos favoritos");
            more.Named("Mais ações de " + device.Name);
            open.Named($"{device.Name}. {text}. Ver tela");
            face.Opacity = online ? 1 : .55;
        }
        Paint();
    }

    void Paint()
    {
        string key = window.Pictures.Key(Device.Id);
        if (key == pictured) return;
        pictured = key; face.Children.Clear();
        if (window.Pictures.Of(Device.Id) is { } image) face.Children.Add(new Border { Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top }, CornerRadius = picture.CornerRadius });
        else face.Children.Add(Symbol(Icon(Device), line ? 20 : 36).With(s => s.HorizontalAlignment = HorizontalAlignment.Center));
    }

    internal MenuFlyout Menu()
    {
        var node = window.Node; var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        void Add(string text, string icon, Func<Task> action, string tone = "Ink") => menu.Items.Add(Item(text, icon, this, action, tone));
        if (Device.Kind == DeviceKind.Alvis) Add("Como usar este aparelho", "monitor", () => window.Open(Device));
        else if (Device.Kind == DeviceKind.Pocket) Add("Ver a tela deste celular", "phone", () => window.Open(Device));
        else Add("Ver tela", "monitor", () => window.Open(Device));
        if (Device.Kind == DeviceKind.Home)
        {
            Add("Enviar arquivos…", "file", () => window.PickFiles(Device));
            Add("Enviar uma pasta…", "folder", () => window.PickFolder(Device));
            Add("Enviar o que copiei", "copy", () => window.SendCopied(Device));
        }
        menu.Items.Add(new Separator());
        Add(Starred ? "Tirar dos favoritos" : "Pôr nos favoritos", "star", () => { node.Settings.Star(Device.Id, !Starred); return Task.CompletedTask; });
        if (Device.Kind is DeviceKind.Home or DeviceKind.Pocket)
        {
            Add("O que pode fazer neste Mac", "shield", () => window.EditAccess(Device));
            menu.Items.Add(new Separator());
            Add("Tirar da conta…", "trash", () => window.Forget(Device), "Danger");
        }
        return menu;
    }
}

/// <summary>A última imagem vista de cada aparelho. Fica só neste Mac.</summary>
sealed class Pictures(HomeNode node)
{
    readonly Dictionary<string, (int Version, Photo? Image)> all = [];
    internal string Key(string device) => Load(device).Version.ToString();
    internal Photo? Of(string device) => Load(device).Image;
    (int Version, Photo? Image) Load(string device) => all.TryGetValue(device, out var one) ? one : all[device] = (0, Picture(node.Preview(device), 480));
    internal void Keep(string device, byte[] jpeg) { node.Keep(device, jpeg); all[device] = (Load(device).Version + 1, Picture(jpeg, 480)); }
}
