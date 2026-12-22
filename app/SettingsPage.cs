using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using static AlvisHome.Ui;

namespace AlvisHome;

sealed partial class MainWindow
{
    static readonly (string Key, string Name)[] themes = [("light", "Claro"), ("dark", "Escuro"), ("system", "Igual ao Windows")];
    static readonly double[] sizes = [.9, 1, 1.1, 1.25, 1.5];

    static StackPanel Section(string title, params UIElement[] rows)
    {
        var list = Stack();
        foreach (var row in rows) { if (list.Children.Count > 0) list.Children.Add(Rule()); list.Children.Add(row); }
        return Stack(Label(title, 15, true).At(2, 0, 0, 10), Card(list, "Surface", 0, 12).With(c => c.Padding = new(16, 3, 16, 3))).At(bottom: 26);
    }

    UIElement SettingsPage()
    {
        var settings = Node.Settings;

        // Este aparelho -----------------------------------------------------------------------------------
        var name = Field("Nome deste PC", settings.Name, 60); name.Width = 220;
        void Rename() { if (name.Text.Trim() == settings.Name) return; settings.Name = name.Text; name.Text = settings.Name; _ = Node.Refresh(); Tell("Nome salvo."); }
        name.LostKeyboardFocus += (_, _) => Rename(); name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Rename(); } };
        var folder = Muted(settings.Folder, 13);
        var pick = Button("Escolher…", () =>
        {
            var dialog = new OpenFolderDialog { Title = "Pasta de recebidos", InitialDirectory = settings.Folder };
            if (dialog.ShowDialog(this) == true) { settings.Folder = dialog.FolderName; folder.Text = settings.Folder; }
        });
        var inbox = new Border { Padding = new(0, 11, 0, 11), Child = Between(null, Stack(Label("Pasta de recebidos", 14), folder.At(top: 3)).At(right: 20), Across(IconButton("folder", "Abrir a pasta", OpenInbox, 34, 17).At(right: 4), pick)) };

        // Quem pode acessar ---------------------------------------------------------------------------------
        var people = new ContentControl { Focusable = false }; string shown = "-";

        // Aparência -----------------------------------------------------------------------------------------
        string mode = settings.Theme == "" ? Theme.FromAlvis() : settings.Theme;
        void Look() => Theme.Apply(settings.Theme, settings.Scale);
        var theme = Choice("Tema", [.. themes.Select(t => t.Name)], Math.Max(0, Array.FindIndex(themes, t => t.Key == mode)), i => { settings.Theme = themes[i].Key; Look(); }, 170);
        var size = Choice("Tamanho do texto", [.. sizes.Select(s => $"{s * 100:0}%")], Math.Max(0, Array.FindIndex(sizes, s => Math.Abs(s - settings.Scale) < .01)), i => { settings.Scale = sizes[i]; Look(); }, 110);

        var person = Node.Account.Who;
        var leave = Button("Sair da conta", async () =>
        {
            if (await Confirm("user", "Sair da conta neste PC?", "O Alvis deste PC usa a mesma conta e também sai. Os outros aparelhos deixam de ver este PC. As permissões que você deu aqui continuam guardadas.", "Sair", true, Node.Leave)) Tell("Você saiu da conta.");
        });

        var version = typeof(MainWindow).Assembly.GetName().Version!;
        update = () =>
        {
            var grants = Node.Grants.All; string now = string.Join("|", grants.Select(g => $"{g.Device}{g.Name}{g.Rights}"));
            if (now == shown) return;
            shown = now;
            people.Content = Section("Quem pode acessar este PC", grants.Length == 0
                ? [new Border { Padding = new(0, 13, 0, 13), Child = Muted("Ninguém. Quando outro aparelho da conta tentar abrir este PC, você decide aqui.", 13.5) }]
                : [.. grants.Select(g => Setting(g.Name, Words(g.Rights) + $" · desde {g.Since.LocalDateTime:dd/MM/yyyy}", Across(Button("Mudar", () => Edit(g)).Named("Mudar o acesso de " + g.Name).At(right: 6), IconButton("trash", "Retirar o acesso de " + g.Name, () => { Node.Grants.Remove(g.Device); Tell($"{g.Name} não tem mais acesso a este PC."); }, 34, 16))))]);
        };
        return Scroll(Stack(Heading("Configurações", "Valem só para este PC."),
            Section("Este aparelho", Setting("Nome", "É assim que os outros aparelhos veem este PC.", name), inbox,
                Setting("Abrir com o Windows", "Começa na bandeja, pronto para receber.", Switch("Abrir com o Windows", WindowsStart.On, on => { if (!WindowsStart.Set(on)) Tell("O Windows não deixou mudar a inicialização.", true); })),
                Setting("Continuar na bandeja", "Ao fechar a janela, este PC continua disponível.", Switch("Continuar na bandeja", settings.Tray, on => settings.Tray = on))),
            people,
            Section("Aparência", Setting("Tema", "", theme), Setting("Tamanho", "Aumenta textos e botões juntos.", size)),
            Section("Conta", Setting(person?.Shown ?? "", person is { Name.Length: > 0 } ? person.Email : "Conta Alvis", leave)),
            Section("Sobre", Setting($"Alvis Home {version.Major}.{version.Minor}.{version.Build}", "", Button("Licenças", ShowLicences)))));
    }

    static string Words(Rights rights) => string.Join(", ", new[] { rights.Screen ? "vê a tela" : "", rights.Files ? "envia arquivos" : "", rights.Control ? "usa mouse e teclado" : "" }.Where(t => t != "")) is { Length: > 0 } text ? char.ToUpper(text[0]) + text[1..] : "Sem acesso";

    async Task Edit(Grant grant)
    {
        var rights = grant.Rights;
        if (!await Sheet("shield", $"O que {grant.Name} pode fazer", RightsBox(rights, now => rights = now), "Salvar")) return;
        if (rights.Any) Node.Grants.Change(grant.Device, rights); else Node.Grants.Remove(grant.Device);
        Tell("Permissões salvas.");
    }

    async Task ShowLicences()
    {
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Licencas.txt")!);
        await Sheet("file", "Licenças", Muted(await reader.ReadToEndAsync(), 12.5), "Fechar", "");
    }
}

/// <summary>A entrada do usuário atual em Executar, do Windows.</summary>
static class WindowsStart
{
    const string Place = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Alvis Home";
    static string Line => $"\"{Environment.ProcessPath}\" --tray";
    internal static bool On { get { using var key = Registry.CurrentUser.OpenSubKey(Place); return key?.GetValue(Name) is string; } }
    internal static bool Set(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Place);
            if (on) key.SetValue(Name, Line); else key.DeleteValue(Name, false);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException) { return false; }
    }
    /// <summary>O programa é um arquivo só e pode ter mudado de lugar.</summary>
    internal static void Follow() { using var key = Registry.CurrentUser.OpenSubKey(Place); if (key?.GetValue(Name) is string old && old != Line) Set(true); }
}
