using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Path = Avalonia.Controls.Shapes.Path;

namespace AlvisHome;

/// <summary>Uma janela que sabe avisar a pessoa sobre o que aconteceu.</summary>
interface ITell { void Tell(string text, bool bad = false); }

/// <summary>As peças da interface, com os mesmos nomes do app do Windows. As cores entram pelo nome, para acompanhar o tema.</summary>
static class Ui
{
    static readonly CultureInfo here = CultureInfo.GetCultureInfo("pt-BR");

    internal static T With<T>(this T element, Action<T> change) { change(element); return element; }
    internal static T Tone<T>(this T element, AvaloniaProperty property, string key) where T : StyledElement { element[!property] = new DynamicResourceExtension(key); return element; }
    internal static T Named<T>(this T element, string name) where T : StyledElement { AutomationProperties.SetName(element, name); return element; }
    internal static T At<T>(this T element, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : Control { element.Margin = new(left, top, right, bottom); return element; }
    internal static T Docked<T>(this T element, Dock side) where T : Control { DockPanel.SetDock(element, side); return element; }
    internal static T Hint<T>(this T element, string text) where T : Control { ToolTip.SetTip(element, text == "" ? null : text); return element; }

    // ---- Texto ------------------------------------------------------------------------------------------

    internal static TextBlock Label(string text, double size = 14, bool bold = false, string tone = "Ink") =>
        new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Tone(TextBlock.ForegroundProperty, tone);
    internal static TextBlock Muted(string text, double size = 13) => Label(text, size, false, "Muted");
    internal static TextBlock OneLine(this TextBlock text) { text.TextWrapping = TextWrapping.NoWrap; text.TextTrimming = TextTrimming.CharacterEllipsis; return text; }

    internal static string Size(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int i = 0;
        for (; bytes >= 1000 && i < units.Length - 1; i++) bytes /= 1024;
        return bytes.ToString(i == 0 || bytes >= 100 ? "0" : "0.#", here) + " " + units[i];
    }

    internal static string Ago(DateTimeOffset when)
    {
        if (when == default) return "há muito tempo";
        var gone = DateTimeOffset.UtcNow - when;
        return gone.TotalMinutes < 2 ? "agora há pouco" : gone.TotalMinutes < 60 ? $"há {(int)gone.TotalMinutes} min" : gone.TotalHours < 24 ? $"há {(int)gone.TotalHours} h"
            : gone.TotalDays < 2 ? "ontem" : gone.TotalDays < 30 ? $"há {(int)gone.TotalDays} dias" : when.LocalDateTime.ToString("d 'de' MMMM", here);
    }

    internal static string Day(DateTime day) => day.Date == DateTime.Today ? "Hoje" : day.Date == DateTime.Today.AddDays(-1) ? "Ontem" : day.ToString("d 'de' MMMM", here);

    // ---- Ícones -----------------------------------------------------------------------------------------

    static readonly Dictionary<string, Geometry> shapes = [];
    static Geometry Shape(string data) => shapes.TryGetValue(data, out var shape) ? shape : shapes[data] = Geometry.Parse(data);

    internal static Control Symbol(string name, double size = 18, string tone = "Muted", bool filled = false)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        if (Marks.All.TryGetValue(name, out var parts))
            foreach (var (color, shape) in parts)
            {
                var part = new Path { Data = Shape("F1 " + shape) };
                if (color == "") part.Tone(Avalonia.Controls.Shapes.Shape.FillProperty, "Ink"); else part.Fill = Look.Brush(color);
                canvas.Children.Add(part);
            }
        else
        {
            var line = new Path { Data = Shape(Icons.Paths.GetValueOrDefault(name, Icons.Paths["minus"])), StrokeThickness = Icons.Stroke(size), StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round }.Tone(Avalonia.Controls.Shapes.Shape.StrokeProperty, tone);
            if (filled) line.Tone(Avalonia.Controls.Shapes.Shape.FillProperty, tone);
            canvas.Children.Add(line);
        }
        return new Viewbox { Child = canvas, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }

    internal static string Icon(Device device) => device.Kind is DeviceKind.Phone or DeviceKind.Pocket ? "phone" : "monitor";

    static readonly Lazy<WriteableBitmap> stencil = new(() => Stencil(384));
    /// <summary>A marca de dois tons vira um molde: a letra fica e o quadrado some.</summary>
    internal static unsafe WriteableBitmap Stencil(int size)
    {
        using var file = AssetLoader.Open(new Uri("avares://AlvisHome/Assets/Alvis.png"));
        using var source = Photo.DecodeToWidth(file, size);
        int w = source.PixelSize.Width, h = source.PixelSize.Height;
        var made = new WriteableBitmap(source.PixelSize, new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var into = made.Lock();
        source.CopyPixels(new PixelRect(0, 0, w, h), into.Address, into.RowBytes * h, into.RowBytes);
        for (int y = 0; y < h; y++)
        {
            byte* row = (byte*)into.Address + y * into.RowBytes;
            for (int x = 0; x < w; x++, row += 4) { byte strong = (byte)Math.Clamp(((row[2] - 16) * 255 + 116) / 232, 0, 255); (row[0], row[1], row[2], row[3]) = (0, 0, 0, strong); }
        }
        return made;
    }
    /// <summary>O mesmo molde, só com a letra, para a barra de menus.</summary>
    internal static WriteableBitmap Glyph(int size)
    {
        using var from = Stencil((int)(size / .66)); var made = new WriteableBitmap(new(size, size), new(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        int left = (int)(from.PixelSize.Width * .16), top = (int)(from.PixelSize.Height * .17);
        using var into = made.Lock();
        from.CopyPixels(new PixelRect(left, top, Math.Min(size, from.PixelSize.Width - left), Math.Min(size, from.PixelSize.Height - top)), into.Address, into.RowBytes * size, into.RowBytes);
        return made;
    }

    /// <summary>Os pontos de uma imagem: azul, verde, vermelho e opacidade.</summary>
    internal static unsafe int[] Pixels(Photo from)
    {
        int w = from.PixelSize.Width, h = from.PixelSize.Height; var all = new int[w * h];
        fixed (int* at = all) from.CopyPixels(new PixelRect(0, 0, w, h), (nint)at, all.Length * 4, w * 4);
        if (from.Format == PixelFormat.Rgba8888) for (int i = 0; i < all.Length; i++) { int c = all[i]; all[i] = c & unchecked((int)0xFF00FF00) | (c & 0xFF) << 16 | c >> 16 & 0xFF; }
        return all;
    }

    internal static Border Brand(double size) => new Border
    {
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        OpacityMask = new ImageBrush(stencil.Value) { SourceRect = new(.16, .17, .66, .66, RelativeUnit.Relative) },
    }.Tone(Border.BackgroundProperty, "Ink");

    /// <summary>Um ícone em um quadrado arredondado, no começo de uma linha ou de uma folha.</summary>
    internal static Border Badge(string symbol, double size = 38, string tone = "Ink") => new Border
    {
        Width = size, Height = size, CornerRadius = new(size >= 36 ? 11 : 9), Child = Symbol(symbol, size * .5, tone).With(s => s.HorizontalAlignment = HorizontalAlignment.Center), VerticalAlignment = VerticalAlignment.Center,
    }.Tone(Border.BackgroundProperty, "ButtonSurface");

    internal static Control Dot(string tone, double size = 8) => new Ellipse { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center }.Tone(Avalonia.Controls.Shapes.Shape.FillProperty, tone);

    // ---- Grupos -----------------------------------------------------------------------------------------

    internal static StackPanel Stack(params Control[] children) { var panel = new StackPanel(); panel.Children.AddRange(children); return panel; }
    internal static StackPanel Across(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.AddRange(children);
        return row;
    }

    /// <summary>O texto ocupa a sobra da linha e encolhe; o que vem à direita mantém o tamanho.</summary>
    internal static DockPanel Between(Control? left, Control middle, Control? right = null)
    {
        var line = new DockPanel();
        if (left is not null) line.Children.Add(left.Docked(Dock.Left));
        if (right is not null) line.Children.Add(right.Docked(Dock.Right));
        line.Children.Add(middle);
        return line;
    }

    internal static Border Card(Control child, string tone = "Pane", double padding = 16, double radius = 14) => new Border
    {
        Child = child, BorderThickness = new(1), CornerRadius = new(radius), Padding = new(padding), BoxShadow = tone == "Pane" ? BoxShadows.Parse("0 4 14 0 #14000000") : default,
    }.Tone(Border.BackgroundProperty, tone).Tone(Border.BorderBrushProperty, "Edge");

    internal static Border Rule() => new Border { Height = 1 }.Tone(Border.BackgroundProperty, "Edge");

    internal static Control Heading(string title, string subtitle, Control? actions = null)
    {
        var name = Label(title, 22, true);
        AutomationProperties.SetHeadingLevel(name, 1);
        return Between(null, Stack(name, Muted(subtitle, 13.5).At(top: 4)), actions?.At(left: 16).With(a => a.VerticalAlignment = VerticalAlignment.Center)).At(bottom: 18);
    }

    /// <summary>Uma escolha: o texto à esquerda e o controle à direita.</summary>
    internal static Border Setting(string title, string detail, Control control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        var text = Stack(Label(title, 14)); text.VerticalAlignment = VerticalAlignment.Center;
        if (detail != "") text.Children.Add(Muted(detail, 13).At(top: 3));
        return new() { Padding = new(0, 11), Child = Between(null, text.At(right: 20), control) };
    }

    // ---- Controles ----------------------------------------------------------------------------------------

    internal static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or ServiceError or System.ComponentModel.Win32Exception;

    /// <summary>Um clique por vez. O erro vira aviso na janela em que o botão está.</summary>
    internal static async Task Run(Visual from, Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (Expected(e)) { ((from as Window ?? TopLevel.GetTopLevel(from)) as ITell)?.Tell(e.Message, true); }
    }

    internal static Button Button(string text, Func<Task> action, bool primary = false, string icon = "")
    {
        string tone = primary ? "PrimaryText" : "Ink";
        var label = Label(text, 13, false, tone);
        var button = new Button { Content = icon == "" ? label : Across(Symbol(icon, 16, tone).At(right: 8), label), MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Left }.Named(text);
        if (primary) button.Tone(Avalonia.Controls.Button.BackgroundProperty, "Primary").Tone(Avalonia.Controls.Button.BorderBrushProperty, "Primary");
        bool busy = false;
        button.Click += async (_, _) => { if (busy) return; busy = true; try { await Run(button, action); } finally { busy = false; } };
        return button;
    }
    internal static Button Button(string text, Action action, bool primary = false, string icon = "") => Button(text, () => { action(); return Task.CompletedTask; }, primary, icon);

    internal static Button Quiet(string text, Func<Task> action)
    {
        var button = Button(text, action);
        button.Content = Muted(text, 13); button.Background = Brushes.Transparent; button.BorderThickness = new(0); button.MinHeight = 30; button.Padding = new(10, 5);
        return button;
    }

    internal static Button IconButton(string symbol, string name, Action action, double size = 32, double icon = 17)
    {
        var button = Button(name, action);
        button.Content = Symbol(symbol, icon); button.Width = button.Height = button.MinHeight = size; button.Padding = new(0);
        button.Background = Brushes.Transparent; button.BorderThickness = new(0); button.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetShowOnDisabled(button, true);
        return button.Hint(name);
    }

    internal static CheckBox Switch(string name, bool on, Action<bool> change, Control? content = null)
    {
        var box = new CheckBox { Theme = (ControlTheme)Application.Current!.FindResource("Switch")!, IsChecked = on, Content = content, VerticalAlignment = VerticalAlignment.Center }.Named(name);
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }

    internal static ComboBox Choice(string name, string[] items, int selected, Action<int> change, double width = 130)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = selected, MinWidth = width, MinHeight = 34, FontSize = 13, VerticalAlignment = VerticalAlignment.Center }.Named(name).Hint(name);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(box.SelectedIndex); };
        return box;
    }

    internal static TextBox Field(string name, string value = "", int most = 200) => new TextBox { Text = value, MaxLength = most, MinHeight = 36, FontSize = 14, Padding = new(10, 7), VerticalContentAlignment = VerticalAlignment.Center }.Named(name);

    internal static (Border Box, TextBox Input) Search(string hint)
    {
        var input = new TextBox { PlaceholderText = hint, FontSize = 13, MinHeight = 30, Height = 30, Padding = new(0, 5, 9, 5), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new(9), InnerLeftContent = Symbol("search", 14).At(9, 0, 8, 0) }.Named(hint);
        return (new Border { Child = input, VerticalAlignment = VerticalAlignment.Center }, input);
    }

    internal static MenuItem Item(string text, string icon, Visual from, Func<Task> action, string tone = "Ink")
    {
        var item = new MenuItem { Header = Label(text, 14, false, tone).OneLine(), Icon = Symbol(icon, 15, tone == "Ink" ? "Muted" : tone) }.Named(text);
        item.Click += async (_, _) => await Run(from, action);
        return item;
    }

    internal static Photo? Picture(byte[]? jpeg, int width = 0)
    {
        if (jpeg is null) return null;
        try { var data = new MemoryStream(jpeg); return width > 0 ? Photo.DecodeToWidth(data, width) : new Photo(data); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException) { return null; }
    }

    // ---- O Mac --------------------------------------------------------------------------------------------

    /// <summary>Abre uma pasta, um ajuste ou uma página no programa padrão. Os testes só anotam o pedido.</summary>
    internal static Action<string[]> Opener = words => { using var _ = Process.Start(new ProcessStartInfo("/usr/bin/open", words) { UseShellExecute = false }); };
    internal static void Launch(string target) => Opener([target]);
    internal static void Reveal(string file)
    {
        if (File.Exists(file)) Opener(["-R", file]);
        else Launch(Directory.Exists(file) ? file : System.IO.Path.GetDirectoryName(file)!);
    }
}
