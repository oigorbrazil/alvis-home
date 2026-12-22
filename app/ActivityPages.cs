using System.Windows;
using System.Windows.Controls;
using static AlvisHome.Ui;

namespace AlvisHome;

sealed partial class MainWindow
{
    // ---- Transferências ---------------------------------------------------------------------------------

    sealed class TransferRow : Border
    {
        readonly TextBlock about = Muted("", 12.5); readonly ProgressBar bar = new() { Height = 5, Margin = new(0, 9, 0, 0) }; readonly ContentControl action = new() { Focusable = false };
        readonly MainWindow window; readonly Transfer transfer; TransferState? state;
        internal TransferRow(MainWindow window, Transfer transfer)
        {
            (this.window, this.transfer) = (window, transfer);
            Padding = new(14, 12, 12, 12); bar.Tone(Control.ForegroundProperty, "Accent");
            Child = Between(Badge(transfer.Outgoing ? "send" : "arrow-down").At(right: 14), Stack(Label(transfer.Title, 14, true).OneLine().With(t => t.ToolTip = transfer.Title), about.At(top: 2), bar).With(s => s.VerticalAlignment = VerticalAlignment.Center), action.At(left: 14));
            Update();
        }

        internal void Update()
        {
            string who = (transfer.Outgoing ? "Para " : "De ") + transfer.Device;
            string count = transfer.Count > 1 ? $" · {transfer.Count} arquivos" : "";
            about.Text = transfer.State switch
            {
                TransferState.Connecting => $"{who} · {transfer.Step}",
                TransferState.Running => $"{who} · {Size(transfer.Moved)} de {Size(transfer.Total)}" + (transfer.Speed > 0 ? $" · {Size(transfer.Speed)}/s · {Left()}" : "") + (transfer.Direct ? "" : " · pela internet"),
                TransferState.Done => $"{who} · {Size(transfer.Total)}{count} · concluído",
                TransferState.Stopped => $"{who} · cancelado",
                _ => $"{who} · {transfer.Error}",
            };
            about.Tone(TextBlock.ForegroundProperty, transfer.State == TransferState.Failed ? "Danger" : "Muted");
            bar.Visibility = transfer.State == TransferState.Running ? Visibility.Visible : Visibility.Collapsed;
            if (transfer.Total > 0) bar.Value = 100.0 * transfer.Moved / transfer.Total;
            if (state == transfer.State) return;
            state = transfer.State;
            action.Content = transfer.Active ? IconButton("close", "Cancelar " + transfer.Title, transfer.Cancel, 32, 15)
                : transfer.State == TransferState.Done && !transfer.Outgoing && transfer.Saved.Length > 0 ? Button("Mostrar na pasta", () => Reveal(transfer.Saved[0])) : Symbol(transfer.State == TransferState.Done ? "check" : "alert", 17, transfer.State == TransferState.Done ? "Good" : "Muted").At(right: 8);
        }

        string Left()
        {
            double left = (transfer.Total - transfer.Moved) / Math.Max(1, transfer.Speed);
            return left < 60 ? $"faltam {Math.Max(1, (int)left)} s" : left < 3600 ? $"faltam {(int)(left / 60)} min" : $"faltam {(int)(left / 3600)} h";
        }
    }

    UIElement TransfersPage()
    {
        var place = new ContentControl { Focusable = false }; var rows = new Dictionary<Transfer, TransferRow>(); string shown = "-";
        var clear = Button("Limpar terminadas", Node.ClearTransfers); var actions = Across(IconButton("folder", "Abrir a pasta de recebidos", OpenInbox, 34, 17).At(right: 6), clear);
        update = () =>
        {
            var all = Node.Transfers; clear.IsEnabled = all.Any(t => !t.Active);
            string now = string.Join(",", all.Select(t => t.GetHashCode()));
            if (now != shown)
            {
                shown = now; var list = new StackPanel(); var fresh = new Dictionary<Transfer, TransferRow>();
                foreach (var row in rows.Values) (row.Parent as Panel)?.Children.Remove(row);
                foreach (var transfer in all)
                {
                    if (list.Children.Count > 0) list.Children.Add(Rule());
                    list.Children.Add(fresh[transfer] = rows.TryGetValue(transfer, out var old) ? old : new(this, transfer));
                }
                rows = fresh;
                place.Content = all.Length > 0 ? Card(list, "Surface", 0, 12) : Blank("transfer", "Nenhuma transferência", "Arraste arquivos ou pastas para o cartão de um PC na página inicial. O andamento aparece aqui.");
            }
            foreach (var row in rows.Values) row.Update();
        };
        return Scroll(Stack(Heading("Transferências", "O que está indo e chegando desde que o Alvis Home abriu.", actions), place));
    }

    // ---- Histórico --------------------------------------------------------------------------------------

    UIElement HistoryPage()
    {
        var place = new ContentControl { Focusable = false }; string shown = "-";
        var clear = Button("Limpar histórico", async () => { if (await Confirm("trash", "Limpar o histórico?", "A lista é apagada deste PC. Os arquivos recebidos continuam na pasta.", "Limpar", true)) Node.History.Clear(); });
        update = () =>
        {
            var all = Node.History.All; clear.IsEnabled = all.Length > 0;
            string now = $"{all.Length}|{all.FirstOrDefault()?.When}|{DateTime.Today}";
            if (now == shown) return;
            shown = now; var list = Stack();
            foreach (var day in all.GroupBy(e => e.When.LocalDateTime.Date))
            {
                var rows = Stack();
                foreach (var entry in day)
                {
                    if (rows.Children.Count > 0) rows.Children.Add(Rule());
                    string icon = entry.Kind switch { "view" => "monitor", "shown" => "alert", "send" => "send", "receive" => "arrow-down", _ => "shield" };
                    if (entry.Kind == "shown") icon = "devices";
                    rows.Children.Add(Between(Symbol(icon, 17, entry.Good ? "Muted" : "Danger").At(right: 13), Stack(Label(entry.Text, 13.5), Muted(entry.Device, 12.5).At(top: 2)), Muted(entry.When.LocalDateTime.ToString("HH:mm"), 12.5).At(left: 14)).At(14, 10, 14, 10));
                }
                list.Children.Add(Label(Day(day.Key), 13, true, "Muted").At(2, list.Children.Count == 0 ? 0 : 20, 0, 8));
                list.Children.Add(Card(rows, "Surface", 0, 12));
            }
            place.Content = all.Length > 0 ? list : Blank("clock", "Nada por aqui ainda", "Fica registrado quem viu este PC, o que você abriu e os arquivos enviados e recebidos.");
        };
        return Scroll(Stack(Heading("Histórico", "Guardado só neste PC.", clear), place));
    }
}
