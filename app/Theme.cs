using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AlvisHome;

/// <summary>As cores do Alvis. Os controles apontam para o nome da cor, então trocar o tema muda o que já está na tela.</summary>
static class Theme
{
    static readonly Dictionary<string, (string Light, string Dark)> tones = new()
    {
        ["Backdrop"] = ("#E9E9E7", "#101011"), ["Pane"] = ("#F5F5F4", "#1F1F22"), ["Surface"] = ("#FFFFFF", "#18181A"),
        ["InputSurface"] = ("#FAFAF9", "#28282B"), ["ButtonSurface"] = ("#ECECEA", "#3D3D41"), ["Popup"] = ("#FFFFFF", "#1F1F22"),
        ["Edge"] = ("#E2E2DF", "#313135"), ["Selection"] = ("#E3E3E0", "#3D3D41"), ["Ink"] = ("#1D1D1F", "#F1F1EF"), ["Muted"] = ("#636366", "#A9A9AC"),
        ["Primary"] = ("#1D1D1F", "#F1F1EF"), ["PrimaryText"] = ("#FFFFFF", "#18181A"), ["Accent"] = ("#1D1D1F", "#F1F1EF"),
        ["SwitchOn"] = ("#1D1D1F", "#F1F1EF"), ["SwitchOff"] = ("#848484", "#4B4B4B"), ["SwitchThumb"] = ("#FFFFFF", "#FFFFFF"), ["SwitchThumbOn"] = ("#FFFFFF", "#18181A"),
        ["Good"] = ("#4F7F52", "#8CBB8B"), ["Warn"] = ("#9A6A12", "#DDB056"), ["Danger"] = ("#B3372F", "#F09A8E"),
    };
    static readonly FontFamily font = new(new Uri("pack://application:,,,/AlvisHome;component/"), "./Fonts/#Inter Text");
    internal static bool Dark { get; private set; }
    internal static double Scale { get; private set; } = 1;
    internal static event Action? Changed;

    internal static void Apply(string mode, double scale)
    {
        if (mode == "") mode = FromAlvis();
        bool contrast = SystemParameters.HighContrast;
        Dark = !contrast && (mode == "dark" || mode == "system"
            && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0);
        var all = Application.Current.Resources;
        foreach (var (key, (light, dark)) in tones) all[key] = Paint(Dark ? dark : light);
        if (contrast)
        {
            foreach (var key in new[] { "Backdrop", "Pane", "Surface", "InputSurface", "ButtonSurface", "Popup", "SwitchThumb" }) all[key] = SystemColors.WindowBrush;
            foreach (var key in new[] { "Edge", "Ink", "Muted", "Accent", "SwitchOff", "Good", "Warn", "Danger" }) all[key] = SystemColors.WindowTextBrush;
            foreach (var key in new[] { "Primary", "SwitchOn" }) all[key] = SystemColors.HighlightBrush;
            foreach (var key in new[] { "PrimaryText", "SwitchThumbOn" }) all[key] = SystemColors.HighlightTextBrush;
            all["Selection"] = SystemColors.ControlBrush;
        }
        all["Font"] = font;
        Scale = scale;
        // Menus e dicas abrem em janelas próprias, fora do conteúdo ampliado.
        all["Zoom"] = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        Changed?.Invoke();
    }

    internal static SolidColorBrush Paint(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>Enquanto a pessoa não escolhe aqui, vale a aparência que ela usa no Alvis.</summary>
    internal static string FromAlvis()
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Alvis", "appearance.json");
            return JsonNode.Parse(File.ReadAllText(file)).Text("theme") switch { "dark" => "dark", "system" => "system", _ => "light" };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return "light"; }
    }
}
