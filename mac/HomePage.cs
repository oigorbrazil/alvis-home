using System.Globalization;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using static AlvisHome.Ui;

namespace AlvisHome;

sealed partial class MainWindow
{
    string tab = "all";

    Control HomePage()
    {
        var settings = Node.Settings;
        ContentControl notice = new(), here = new(), place = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var tabs = Across();
        var cards = new Dictionary<string, DeviceCard>();
        string noticed = "-", hereShown = "-", tabbed = "-", placed = "-";

        Button View(string icon, string name, bool list) => IconButton(icon, name, () => settings.List = list, 30, 16);
        Button grid = View("dashboard", "Ver em cartões", false), rows = View("list", "Ver em lista", true);
        var tools = Across(IconButton("refresh", "Atualizar a lista (⌘R)", () => _ = Node.Refresh(), 30, 16).At(right: 8), grid, rows);

        update = () =>
        {
            // Este aparelho -------------------------------------------------------------------------------
            var shown = Node.Shown; var grants = Node.Grants.All.Where(g => g.Rights.Any).ToArray(); var state = Node.State;
            string now = $"{settings.Name}|{state}|{grants.Length}|{string.Join(",", shown.Select(s => s.Viewer.Name))}";
            if (now != hereShown) { hereShown = now; here.Content = Here(shown, grants.Length, state); }

            // Sem a permissão do macOS, os outros aparelhos não veem esta tela.
            bool blind = state == NodeState.Online && !settings.Reminded && !Machine.SeesScreen;
            now = $"{state}|{Node.Problem}|{blind}";
            if (now != noticed) { noticed = now; notice.Content = Notice(state, blind); }

            // Abas ----------------------------------------------------------------------------------------
            var all = Node.Devices; string[] stars = settings.Favorites, recent = settings.Recent;
            var kinds = new (string Key, string Name, Device[] List)[]
            {
                ("all", "Todos", [.. all.OrderByDescending(d => stars.Contains(d.Id)).ThenByDescending(Node.Online).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)]),
                ("stars", "Favoritos", [.. all.Where(d => stars.Contains(d.Id)).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)]),
                ("recent", "Recentes", [.. all.Where(d => recent.Contains(d.Id)).OrderBy(d => Array.IndexOf(recent, d.Id))]),
                ("near", "Na rede", [.. all.Where(Node.Near).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)]),
            };
            now = tab + string.Join(",", kinds.Select(k => k.List.Length));
            if (now != tabbed)
            {
                bool held = tabs.IsKeyboardFocusWithin; tabbed = now; tabs.Children.Clear();
                foreach (var (key, name, list) in kinds)
                {
                    bool on = key == tab;
                    var button = Button(name, () => { tab = key; update?.Invoke(); }); button.MinHeight = 30; button.Padding = new(11, 5); button.BorderThickness = new(0); button.Margin = new(0, 0, 4, 0);
                    Pick(button, on);
                    var words = Label(name, 13, on, on ? "Ink" : "Muted");
                    button.Content = list.Length == 0 ? words : Across(words, Muted($"{list.Length}", 12).At(left: 7));
                    button.Named($"{name}, {list.Length}"); AutomationProperties.SetItemStatus(button, on ? "Aba atual" : "");
                    tabs.Children.Add(button); if (on && held) button.Focus();
                }
            }
            Pick(grid, !settings.List); Pick(rows, settings.List);

            // Aparelhos -----------------------------------------------------------------------------------
            string find = (search.Text ?? "").Trim();
            var chosen = find == "" ? kinds.First(k => k.Key == tab).List : [.. kinds[0].List.Where(d => Plain(d.Name).Contains(Plain(find)))];
            now = $"{settings.List}|{string.Join(",", chosen.Select(d => d.Id))}|{(chosen.Length == 0 ? $"{tab}|{find}|{all.Length}|{state}" : "")}";
            if (now != placed)
            {
                placed = now;
                foreach (var card in cards.Values) (card.Parent as Panel)?.Children.Remove(card);
                if (chosen.Length == 0) { cards.Clear(); place.Content = Empty(find, all.Length, state); }
                else
                {
                    Panel panel = settings.List ? new StackPanel() : new CardGrid(); var fresh = new Dictionary<string, DeviceCard>();
                    foreach (var device in chosen)
                    {
                        // O cartão continua o mesmo quando a ordem muda.
                        var card = fresh[device.Id] = cards.TryGetValue(device.Id, out var old) && (string?)old.Tag == $"{settings.List}" ? old : new DeviceCard(this, device, settings.List) { Tag = $"{settings.List}" };
                        if (settings.List && panel.Children.Count > 0) panel.Children.Add(Rule());
                        panel.Children.Add(card);
                    }
                    cards = fresh;
                    place.Content = settings.List ? Card(panel, "Surface", 0, 12) : panel;
                }
            }
            foreach (var device in chosen) if (cards.TryGetValue(device.Id, out var card)) card.Update(device);
            tabs.Opacity = find == "" ? 1 : 0; tabs.IsHitTestVisible = find == "";
        };
        return Scroll(Stack(notice, here, Between(null, tabs, tools).At(0, 22, 0, 14), place), 1440);
    }

    static string Plain(string text) => new([.. text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Select(char.ToLowerInvariant)]);

    Border Here(Showing[] shown, int trusted, NodeState state)
    {
        bool ready = state == NodeState.Online;
        string status = shown.Length == 1 ? $"{shown[0].Viewer.Name} está vendo esta tela" : shown.Length > 1 ? $"{shown.Length} aparelhos estão vendo esta tela"
            : !ready ? (state == NodeState.Connecting ? "Conectando…" : "Fora do ar") : trusted == 0 ? "Disponível · nenhum aparelho tem acesso ainda" : $"Disponível · visível para {trusted} {(trusted == 1 ? "aparelho" : "aparelhos")}";
        var text = Stack(Muted("Este aparelho", 12.5), Label(Node.Settings.Name, 17, true).OneLine().At(top: 1),
            Between(Dot(shown.Length > 0 ? "Warn" : ready ? "Good" : "SwitchOff").At(right: 7), Muted(status, 13)).At(top: 4));
        Control buttons = shown.Length > 0 ? Button("Parar", () => Node.StopShowing(), true, "stop").With(b => b.VerticalAlignment = VerticalAlignment.Center)
            : Across(IconButton("folder", "Abrir a pasta de recebidos", OpenInbox, 34, 17).At(right: 4), IconButton("shield", "Quem pode acessar este Mac", () => Go("settings"), 34, 17));
        return Card(Between(Badge("monitor", 48).At(right: 16), text.At(right: 16), buttons), "Pane", 18, 16);
    }

    internal void OpenInbox() { Directory.CreateDirectory(Node.Settings.Folder); Launch(Node.Settings.Folder); }

    Control? Notice(NodeState state, bool blind)
    {
        Border Line(string icon, string text, params Control[] actions) => new Border { CornerRadius = new(12), Padding = new(14, 9, 9, 9), Margin = new(0, 0, 0, 16), Child = Between(Symbol(icon, 17, "Warn").At(right: 11), Label(text, 13.5), Across(actions).At(left: 14)) }.Tone(Border.BackgroundProperty, "ButtonSurface");
        return state switch
        {
            NodeState.Offline => Line("alert", (Node.Problem == "" ? "Sem conexão com a conta." : Node.Problem) + " Nova tentativa em instantes.", Button("Tentar agora", Node.Refresh)),
            NodeState.Removed => Line("alert", "Este Mac foi tirado da conta em outro aparelho. Ninguém consegue acessá-lo.", Button("Conectar de novo", Node.Rejoin)),
            _ when blind => Line("monitor", "Para os outros aparelhos verem esta tela, o macOS pede uma permissão.", Quiet("Agora não", () => { Node.Settings.Reminded = true; return Task.CompletedTask; }).At(right: 4), Button("Liberar", () => Permit(true))),
            _ => null,
        };
    }

    Control Empty(string find, int all, NodeState state)
    {
        if (state == NodeState.Connecting && all == 0) return Muted("Procurando os seus aparelhos…", 14).At(top: 40).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
        if (state == NodeState.Removed) return Blank("devices", "Este Mac está fora da casa", "Conecte de novo para ver os outros aparelhos. As permissões que você deu aqui continuam guardadas.");
        (string icon, string title, string text, Button? action) = find != "" ? ("search", "Nenhum aparelho com esse nome", $"Nada parecido com “{find}” na sua conta.", null)
            : all == 0 ? ("devices", "A casa ainda está vazia", "Abra o Alvis Home em outro aparelho com a mesma conta. Ele aparece aqui.", Button("Adicionar aparelho", AddDevice, true, "plus"))
            : tab == "stars" ? ("star", "Nenhum favorito", "Use a estrela de um aparelho para deixá-lo aqui e no começo da lista.", null)
            : tab == "recent" ? ("clock", "Nada aberto ainda", "Os aparelhos que você abrir ou para onde enviar arquivos aparecem aqui.", null)
            : ("globe", "Nenhum aparelho nesta rede", "Aparecem aqui os aparelhos ligados ao mesmo roteador. Entre eles, a tela e os arquivos não passam pela internet.", (Button?)null);
        return Blank(icon, title, text, action);
    }

    static StackPanel Blank(string icon, string title, string text, Button? action = null)
    {
        var words = Muted(text, 14); words.TextAlignment = TextAlignment.Center; words.LineHeight = 21;
        var column = Stack(Badge(icon, 52, "Muted").With(b => b.HorizontalAlignment = HorizontalAlignment.Center), Label(title, 16, true).At(top: 16).With(t => t.TextAlignment = TextAlignment.Center), words.At(top: 6));
        if (action is not null) { action.HorizontalAlignment = HorizontalAlignment.Center; column.Children.Add(action.At(top: 18)); }
        column.MaxWidth = 420; column.Margin = new(0, 44, 0, 24);
        return column;
    }
}
