using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace AlvisHome;

public static class Corner
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Corner), new PropertyMetadata(new CornerRadius(8)));
    public static CornerRadius GetRadius(DependencyObject target) => (CornerRadius)target.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject target, CornerRadius value) => target.SetValue(RadiusProperty, value);
}

/// <summary>Uma janela que sabe avisar a pessoa sobre o que aconteceu.</summary>
interface ITell { void Tell(string text, bool bad = false); }

/// <summary>As peças da interface. As cores entram pelo nome, para acompanhar o tema.</summary>
static class Ui
{
    static readonly CultureInfo Here = CultureInfo.GetCultureInfo("pt-BR");

    internal static T With<T>(this T element, Action<T> change) { change(element); return element; }
    internal static T Tone<T>(this T element, DependencyProperty property, string key) where T : FrameworkElement { element.SetResourceReference(property, key); return element; }
    internal static T Named<T>(this T element, string name) where T : DependencyObject { AutomationProperties.SetName(element, name); return element; }
    internal static T At<T>(this T element, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement { element.Margin = new(left, top, right, bottom); return element; }
    internal static T Docked<T>(this T element, Dock side) where T : UIElement { DockPanel.SetDock(element, side); return element; }
    internal static T Cell<T>(this T element, int column, int row = 0) where T : UIElement { Grid.SetColumn(element, column); Grid.SetRow(element, row); return element; }

    // ---- Texto ------------------------------------------------------------------------------------------

    internal static TextBlock Label(string text, double size = 14, bool bold = false, string tone = "Ink") =>
        new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Tone(TextBlock.ForegroundProperty, tone);
    internal static TextBlock Muted(string text, double size = 13) => Label(text, size, false, "Muted");
    internal static TextBlock OneLine(this TextBlock text) { text.TextWrapping = TextWrapping.NoWrap; text.TextTrimming = TextTrimming.CharacterEllipsis; return text; }

    internal static string Size(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int i = 0;
        for (; bytes >= 1000 && i < units.Length - 1; i++) bytes /= 1024;
        return bytes.ToString(i == 0 || bytes >= 100 ? "0" : "0.#", Here) + " " + units[i];
    }

    internal static string Ago(DateTimeOffset when)
    {
        if (when == default) return "há muito tempo";
        var gone = DateTimeOffset.UtcNow - when;
        return gone.TotalMinutes < 2 ? "agora há pouco" : gone.TotalMinutes < 60 ? $"há {(int)gone.TotalMinutes} min" : gone.TotalHours < 24 ? $"há {(int)gone.TotalHours} h"
            : gone.TotalDays < 2 ? "ontem" : gone.TotalDays < 30 ? $"há {(int)gone.TotalDays} dias" : when.LocalDateTime.ToString("d 'de' MMMM", Here);
    }

    internal static string Day(DateTime day) => day.Date == DateTime.Today ? "Hoje" : day.Date == DateTime.Today.AddDays(-1) ? "Ontem" : day.ToString("d 'de' MMMM", Here);

    // ---- Ícones -----------------------------------------------------------------------------------------

    static readonly Dictionary<string, Geometry> shapes = [];
    static Geometry Shape(string data) { if (shapes.TryGetValue(data, out var shape)) return shape; shape = Geometry.Parse(data); shape.Freeze(); return shapes[data] = shape; }

    internal static FrameworkElement Symbol(string name, double size = 18, string tone = "Muted", bool filled = false)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        if (Marks.All.TryGetValue(name, out var parts))
            foreach (var (color, shape) in parts)
            {
                var part = new System.Windows.Shapes.Path { Data = Shape("F1 " + shape) };
                if (color == "") part.Tone(System.Windows.Shapes.Shape.FillProperty, "Ink"); else part.Fill = Theme.Paint(color);
                canvas.Children.Add(part);
            }
        else
        {
            var line = new System.Windows.Shapes.Path
            {
                Data = Shape(Icons.Paths.GetValueOrDefault(name, Icons.Paths["minus"])), StrokeThickness = Icons.Stroke(size),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            }.Tone(System.Windows.Shapes.Shape.StrokeProperty, tone);
            if (filled) line.Tone(System.Windows.Shapes.Shape.FillProperty, tone);
            canvas.Children.Add(line);
        }
        return new Viewbox { Child = canvas, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }

    internal static string Icon(Device device) => device.Kind is DeviceKind.Phone or DeviceKind.Pocket ? "phone" : "monitor";

    static readonly Lazy<ImageBrush> stencil = new(() =>
    {
        // A marca de dois tons vira um molde: a letra fica e o quadrado some.
        var source = new BitmapImage();
        source.BeginInit(); source.UriSource = new("pack://application:,,,/AlvisHome;component/Alvis.png"); source.DecodePixelWidth = 384; source.EndInit();
        var pixels = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = pixels.PixelWidth * 4;
        var data = new byte[stride * pixels.PixelHeight];
        pixels.CopyPixels(data, stride, 0);
        for (int i = 0; i < data.Length; i += 4) data[i + 3] = (byte)Math.Clamp(((data[i + 2] - 16) * 255 + 116) / 232, 0, 255);
        var mask = new ImageBrush(BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96, PixelFormats.Bgra32, null, data, stride)) { Viewbox = new(.16, .17, .66, .66) };
        mask.Freeze();
        return mask;
    });
    internal static Border Brand(double size) => new Border { Width = size, Height = size, OpacityMask = stencil.Value, VerticalAlignment = VerticalAlignment.Center }.Tone(Border.BackgroundProperty, "Ink");

    /// <summary>Um ícone em um quadrado arredondado, no começo de uma linha ou de uma folha.</summary>
    internal static Border Badge(string symbol, double size = 38, string tone = "Ink") => new Border
    {
        Width = size, Height = size, CornerRadius = new(size >= 36 ? 11 : 9), Child = Symbol(symbol, size * .5, tone).With(s => s.HorizontalAlignment = HorizontalAlignment.Center), VerticalAlignment = VerticalAlignment.Center,
    }.Tone(Border.BackgroundProperty, "ButtonSurface");

    internal static FrameworkElement Dot(string tone, double size = 8) => new System.Windows.Shapes.Ellipse { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center }.Tone(System.Windows.Shapes.Shape.FillProperty, tone);

    // ---- Grupos -----------------------------------------------------------------------------------------

    internal static StackPanel Stack(params UIElement[] children) { var panel = new StackPanel(); foreach (var child in children) panel.Children.Add(child); return panel; }
    internal static StackPanel Across(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    /// <summary>O texto ocupa a sobra da linha e encolhe; o que vem à direita mantém o tamanho.</summary>
    internal static DockPanel Between(FrameworkElement? left, FrameworkElement middle, FrameworkElement? right = null)
    {
        var line = new DockPanel();
        if (left is not null) line.Children.Add(left.Docked(Dock.Left));
        if (right is not null) line.Children.Add(right.Docked(Dock.Right));
        line.Children.Add(middle);
        return line;
    }

    internal static Border Card(UIElement child, string tone = "Pane", double padding = 16, double radius = 14) => new ShadedCard
    {
        Lifted = tone == "Pane", Child = child, BorderThickness = new(1), CornerRadius = new(radius), Padding = new(padding),
    }.Tone(Border.BackgroundProperty, tone).Tone(Border.BorderBrushProperty, "Edge");

    internal static Border Rule() => new Border { Height = 1 }.Tone(Border.BackgroundProperty, "Edge");

    internal static FrameworkElement Heading(string title, string subtitle, UIElement? actions = null)
    {
        var head = new Grid().At(bottom: 18);
        head.ColumnDefinitions.Add(new()); head.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var name = Label(title, 22, true);
        AutomationProperties.SetHeadingLevel(name, AutomationHeadingLevel.Level1);
        head.Children.Add(Stack(name, Muted(subtitle, 13.5).At(top: 4)));
        if (actions is not null) { if (actions is FrameworkElement box) box.At(left: 16).VerticalAlignment = VerticalAlignment.Center; head.Children.Add(actions.Cell(1)); }
        return head;
    }

    /// <summary>Uma escolha: o texto à esquerda e o controle à direita.</summary>
    internal static Border Setting(string title, string detail, FrameworkElement control)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        var text = Stack(Label(title, 14)); text.VerticalAlignment = VerticalAlignment.Center;
        if (detail != "") text.Children.Add(Muted(detail, 13).At(top: 3));
        return new() { Padding = new(0, 11, 0, 11), Child = Between(null, text.At(right: 20), control) };
    }

    // ---- Controles ----------------------------------------------------------------------------------------

    /// <summary>Um clique por vez. O erro vira aviso na janela em que o botão está.</summary>
    internal static async Task Run(FrameworkElement from, Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ServiceError or System.ComponentModel.Win32Exception)
        {
            ((from is Window here ? here : Window.GetWindow(from)) as ITell)?.Tell(e.Message, true);
        }
    }

    internal static Button Button(string text, Func<Task> action, bool primary = false, string icon = "")
    {
        string tone = primary ? "PrimaryText" : "Ink";
        var label = Label(text, 13, false, tone);
        var button = new Button { Content = icon == "" ? label : Across(Symbol(icon, 16, tone).At(right: 8), label), FontSize = 13, MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0) }.Named(text);
        if (primary) { button.Tone(Control.BackgroundProperty, "Primary"); button.Tone(Control.BorderBrushProperty, "Primary"); }
        bool busy = false;
        button.Click += async (_, _) => { if (busy) return; busy = true; try { await Run(button, action); } finally { busy = false; } };
        return button;
    }
    internal static Button Button(string text, Action action, bool primary = false, string icon = "") => Button(text, () => { action(); return Task.CompletedTask; }, primary, icon);

    internal static Button Quiet(string text, Func<Task> action)
    {
        var button = Button(text, action);
        button.Content = Muted(text, 13); button.Background = Brushes.Transparent; button.BorderThickness = new(0); button.MinHeight = 30; button.Padding = new(10, 5, 10, 5);
        return button;
    }

    internal static Button IconButton(string symbol, string name, Action action, double size = 32, double icon = 17)
    {
        var button = Button(name, action);
        button.Content = Symbol(symbol, icon); button.Width = button.Height = button.MinHeight = size; button.Padding = new(0);
        button.Background = Brushes.Transparent; button.BorderThickness = new(0); button.HorizontalContentAlignment = HorizontalAlignment.Center; button.VerticalAlignment = VerticalAlignment.Center;
        button.ToolTip = name; ToolTipService.SetShowOnDisabled(button, true);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    internal static CheckBox Switch(string name, bool on, Action<bool> change, UIElement? content = null)
    {
        var box = new CheckBox { Style = (Style)Application.Current.FindResource("SettingSwitch"), IsChecked = on, Content = content, Margin = new(0) }.Named(name);
        box.Click += (_, _) => change(box.IsChecked == true);
        return box;
    }

    internal static ComboBox Choice(string name, string[] items, int selected, Action<int> change, double width = 130)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = selected, MinWidth = width, Margin = new(0), FontSize = 13, ToolTip = name }.Named(name);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(box.SelectedIndex); };
        return box;
    }

    internal static TextBox Field(string name, string value = "", int most = 200) => new TextBox { Text = value, MaxLength = most, MinHeight = 36, Margin = new(0), VerticalContentAlignment = VerticalAlignment.Center }.Named(name);

    internal static (FrameworkElement Box, TextBox Input) Search(string hint)
    {
        var input = new TextBox { BorderThickness = new(0), Padding = new(0), Margin = new(0), MinHeight = 0, VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent }.Named(hint);
        var shown = Muted(hint, 13).OneLine(); shown.IsHitTestVisible = false;
        input.TextChanged += (_, _) => shown.Visibility = input.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        var field = new Grid(); field.Children.Add(input); field.Children.Add(shown);
        var box = new Border { Height = 30, CornerRadius = new(9), BorderThickness = new(1), Padding = new(9, 0, 9, 0), Child = Between(Symbol("search", 14).At(right: 8), field), VerticalAlignment = VerticalAlignment.Center }
            .Tone(Border.BackgroundProperty, "InputSurface").Tone(Border.BorderBrushProperty, "Edge");
        input.IsKeyboardFocusedChanged += (_, _) => box.Tone(Border.BorderBrushProperty, input.IsKeyboardFocused ? "Accent" : "Edge");
        WindowChrome.SetIsHitTestVisibleInChrome(box, true);
        return (box, input);
    }

    internal static MenuItem Item(string text, string icon, FrameworkElement from, Func<Task> action, string tone = "Ink")
    {
        var item = new MenuItem { Header = Label(text, 14, false, tone).OneLine(), Icon = Symbol(icon, 15, tone == "Ink" ? "Muted" : tone) }.Named(text);
        item.Click += async (_, _) => await Run(from, action);
        return item;
    }

    internal static void Open(this ContextMenu menu, FrameworkElement target, bool below = true)
    {
        menu.PlacementTarget = target;
        menu.Placement = below ? PlacementMode.Bottom : PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    internal static IEnumerable<T> Descendants<T>(DependencyObject from) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is T found) yield return found;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    internal static BitmapSource? Picture(byte[]? jpeg, int width = 0)
    {
        if (jpeg is null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; if (width > 0) image.DecodePixelWidth = width; image.StreamSource = new MemoryStream(jpeg); image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or ArgumentException or IOException) { return null; }
    }

    /// <summary>Abre uma pasta ou uma página no programa padrão do Windows.</summary>
    internal static void Launch(string target) { using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
    internal static void Reveal(string file)
    {
        if (File.Exists(file)) { var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false, Arguments = $"/select,\"{file}\"" }; using var _ = System.Diagnostics.Process.Start(start); }
        else Launch(Directory.Exists(file) ? file : Path.GetDirectoryName(file)!);
    }
}
