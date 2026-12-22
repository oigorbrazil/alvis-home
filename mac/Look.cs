using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace AlvisHome;

/// <summary>As cores do Alvis. Os controles apontam para o nome da cor, então trocar o tema muda o que já está na tela.</summary>
static class Look
{
    static readonly (string Key, string Light, string Dark)[] tones =
    [
        ("Backdrop", "#E9E9E7", "#101011"), ("Pane", "#F5F5F4", "#1F1F22"), ("Surface", "#FFFFFF", "#18181A"),
        ("InputSurface", "#FAFAF9", "#28282B"), ("ButtonSurface", "#ECECEA", "#3D3D41"), ("Popup", "#FFFFFF", "#1F1F22"),
        ("Edge", "#E2E2DF", "#313135"), ("Selection", "#E3E3E0", "#3D3D41"), ("Ink", "#1D1D1F", "#F1F1EF"), ("Muted", "#636366", "#A9A9AC"),
        ("Primary", "#1D1D1F", "#F1F1EF"), ("PrimaryText", "#FFFFFF", "#18181A"), ("Accent", "#1D1D1F", "#F1F1EF"),
        ("SwitchOn", "#1D1D1F", "#F1F1EF"), ("SwitchOff", "#848484", "#4B4B4B"), ("SwitchThumb", "#FFFFFF", "#FFFFFF"), ("SwitchThumbOn", "#FFFFFF", "#18181A"),
        ("None", "#00FFFFFF", "#00FFFFFF"), ("Good", "#4F7F52", "#8CBB8B"), ("Warn", "#9A6A12", "#DDB056"), ("Danger", "#B3372F", "#F09A8E"),
    ];
    static Application app = null!;
    internal static bool Dark => app.ActualThemeVariant == ThemeVariant.Dark;
    internal static double Scale { get; private set; } = 1;
    internal static event Action? Changed;

    internal static void Start(Application application)
    {
        app = application;
        Paint();
        app.ActualThemeVariantChanged += (_, _) => { Paint(); Changed?.Invoke(); };
    }

    internal static void Apply(string mode, double scale)
    {
        app.RequestedThemeVariant = (mode == "" ? FromAlvis() : mode) switch { "light" => ThemeVariant.Light, "dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
        if (Scale == scale) return;
        Scale = scale;
        Changed?.Invoke();
    }

    static void Paint()
    {
        var all = app.Resources;
        foreach (var (key, light, dark) in tones) all[key] = Brush(Dark ? dark : light);
        // Os campos, os menus e as listas do Avalonia usam as mesmas cores.
        void Same(string tone, params string[] names) { foreach (var name in names) all[name] = all[tone]; }
        Same("Ink", "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused", "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed",
            "ComboBoxForeground", "ComboBoxForegroundPointerOver", "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxDropDownGlyphForeground", "ToolTipForeground", "TextControlBorderBrushFocused");
        Same("Muted", "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused");
        Same("InputSurface", "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed", "ComboBoxBackgroundUnfocused");
        Same("Edge", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed", "MenuFlyoutPresenterBorderBrush", "ComboBoxDropDownBorderBrush", "ToolTipBorderBrush", "MenuFlyoutSeparatorBackground");
        Same("Popup", "MenuFlyoutPresenterBackground", "FlyoutPresenterBackground", "ComboBoxDropDownBackground", "ToolTipBackground");
        Same("Selection", "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed", "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedUnfocused", "ComboBoxItemBackgroundPressed");
        all["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        all["OverlayCornerRadius"] = new CornerRadius(12);
        all["ControlCornerRadius"] = new CornerRadius(8);
        all["SystemAccentColor"] = ((SolidColorBrush)all["Ink"]!).Color;
        all["TextControlSelectionHighlightColor"] = Brush(Dark ? "#5A6E96" : "#B9CDF5");
    }

    internal static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    /// <summary>Enquanto a pessoa não escolhe aqui, vale a aparência que ela usa no Alvis para Mac.</summary>
    internal static string FromAlvis()
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Alvis", "appearance.json");
            return JsonNode.Parse(File.ReadAllText(file)).Text("theme") is { } mode && mode is "light" or "dark" ? mode : "system";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return "system"; }
    }
}
