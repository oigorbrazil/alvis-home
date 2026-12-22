using Avalonia.Controls;
using Avalonia.Input;
using static AlvisHome.Ui;

namespace AlvisHome;

sealed partial class MainWindow
{
    static readonly (string Key, string Name)[] themes = [("light", "Claro"), ("dark", "Escuro"), ("system", "Igual ao Mac")];
    static readonly double[] sizes = [.9, 1, 1.1, 1.25, 1.5];

    static StackPanel Section(string title, params Control[] rows)
    {
        var list = Stack();
        foreach (var row in rows) { if (list.Children.Count > 0) list.Children.Add(Rule()); list.Children.Add(row); }
        return Stack(Label(title, 15, true).At(2, 0, 0, 10), Card(list, "Surface", 0, 12).With(c => c.Padding = new(16, 3))).At(bottom: 26);
    }

    Control SettingsPage()
    {
        var settings = Node.Settings;

        // Este aparelho -----------------------------------------------------------------------------------
        var name = Field("Nome deste Mac", settings.Name, 60); name.Width = 220;
        void Rename() { if ((name.Text ?? "").Trim() == settings.Name) return; settings.Name = name.Text ?? ""; name.Text = settings.Name; _ = Node.Refresh(); Tell("Nome salvo."); }
        name.LostFocus += (_, _) => Rename(); name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Rename(); } };
        var folder = Muted(settings.Folder, 13);
        var pick = Button("Escolher…", async () =>
        {
            var start = await StorageProvider.TryGetFolderFromPathAsync(new Uri(settings.Folder));
            if (Paths(await StorageProvider.OpenFolderPickerAsync(new() { Title = "Pasta de recebidos", SuggestedStartLocation = start })) is [var chosen, ..]) { settings.Folder = chosen; folder.Text = settings.Folder; }
        });
        var inbox = new Border { Padding = new(0, 11), Child = Between(null, Stack(Label("Pasta de recebidos", 14), folder.At(top: 3)).At(right: 20), Across(IconButton("folder", "Abrir a pasta", OpenInbox, 34, 17).At(right: 4), pick)) };

        // Quem pode acessar ---------------------------------------------------------------------------------
        var people = new ContentControl(); string shown = "-";

        // Permissões do macOS ----------------------------------------------------------------------------------
        var system = new ContentControl(); string granted = "-";
        Control Granted(bool yes, bool screen) => yes ? Across(Symbol("check", 16, "Good").At(right: 6), Muted("Liberada", 13)) : Button("Liberar", () => Permit(screen)).Named(screen ? "Liberar a gravação de tela" : "Liberar o mouse e o teclado");

        // Aparência -----------------------------------------------------------------------------------------
        string mode = settings.Theme == "" ? Look.FromAlvis() : settings.Theme;
        void Dress() => Look.Apply(settings.Theme, settings.Scale);
        var theme = Choice("Tema", [.. themes.Select(t => t.Name)], Math.Max(0, Array.FindIndex(themes, t => t.Key == mode)), i => { settings.Theme = themes[i].Key; Dress(); }, 170);
        var size = Choice("Tamanho do texto", [.. sizes.Select(s => $"{s * 100:0}%")], Math.Max(0, Array.FindIndex(sizes, s => Math.Abs(s - settings.Scale) < .01)), i => { settings.Scale = sizes[i]; Dress(); }, 110);

        var person = Node.Account.Who;
        var leave = Button("Sair da conta", async () =>
        {
            if (await Confirm("user", "Sair da conta neste Mac?", "O Alvis deste Mac usa a mesma conta e também sai. Os outros aparelhos deixam de ver este Mac. As permissões que você deu aqui continuam guardadas.", "Sair", true, Node.Leave)) Tell("Você saiu da conta.");
        });

        var version = typeof(MainWindow).Assembly.GetName().Version!;
        update = () =>
        {
            bool sees = Machine.SeesScreen, moves = Machine.UsesMouse;
            if (granted != $"{sees}{moves}")
            {
                granted = $"{sees}{moves}";
                system.Content = Section("Permissões do macOS", Setting("Gravação de tela", "Para os aparelhos com acesso verem esta tela.", Granted(sees, true)), Setting("Acessibilidade", "Para o mouse e o teclado deles funcionarem aqui.", Granted(moves, false)));
            }
            var grants = Node.Grants.All; string now = string.Join("|", grants.Select(g => $"{g.Device}{g.Name}{g.Rights}"));
            if (now == shown) return;
            shown = now;
            people.Content = Section("Quem pode acessar este Mac", grants.Length == 0
                ? [new Border { Padding = new(0, 13), Child = Muted("Ninguém. Quando outro aparelho da conta tentar abrir este Mac, você decide aqui.", 13.5) }]
                : [.. grants.Select(g => Setting(g.Name, Words(g.Rights) + $" · desde {g.Since.LocalDateTime:dd/MM/yyyy}", Across(Button("Mudar", () => Edit(g)).Named("Mudar o acesso de " + g.Name).At(right: 6), IconButton("trash", "Retirar o acesso de " + g.Name, () => { Node.Grants.Remove(g.Device); Tell($"{g.Name} não tem mais acesso a este Mac."); }, 34, 16))))]);
        };
        return Scroll(Stack(Heading("Configurações", "Valem só para este Mac."),
            Section("Este aparelho", Setting("Nome", "É assim que os outros aparelhos veem este Mac.", name), inbox,
                Setting("Abrir com o Mac", "Começa na barra de menus, pronto para receber.", Switch("Abrir com o Mac", LoginStart.On, on => { if (!LoginStart.Set(on)) Tell("Coloque o Alvis Home na pasta Aplicativos para usar esta opção.", true); })),
                Setting("Continuar na barra de menus", "Ao fechar a janela, este Mac continua disponível.", Switch("Continuar na barra de menus", settings.Tray, on => settings.Tray = on))),
            people, system,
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
        await Lacking(rights);
    }

    async Task ShowLicences()
    {
        // O texto é montado junto com o app, com as licenças do que foi dentro dele.
        var file = Path.Combine(Machine.Bundle ?? "", "Contents", "Resources", "Licencas.txt");
        await Sheet("file", "Licenças", Muted(File.Exists(file) ? await File.ReadAllTextAsync(file) : "As licenças ficam dentro do app instalado.", 12.5), "Fechar", "");
    }
}
