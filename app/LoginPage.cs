using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static AlvisHome.Ui;

namespace AlvisHome;

sealed partial class MainWindow
{
    string[] offers = []; Account.Entry? entry;

    /// <summary>A mesma conta do Alvis. Quem já entrou nele não vê esta página.</summary>
    void ShowLogin()
    {
        Route = ""; update = null; entry?.Dispose(); entry = null;
        searchBox.Visibility = add.Visibility = Visibility.Collapsed; search.Text = "";
        var ways = Stack(); var foot = Stack().At(top: 16); string mail = "";
        var title = Label("", 26, true); AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        var about = Muted("", 14); TextBlock.SetLineHeight(about, 21);
        var column = Stack(Across(Brand(30).At(right: 12), Label("Alvis Home", 19, true)).At(bottom: 22), title, about.At(top: 6, bottom: 18), Card(ways, "Pane", 20, 16), foot);
        column.VerticalAlignment = VerticalAlignment.Center; column.MaxWidth = 460; column.Margin = new(24);
        Page.Content = new ScrollViewer { Content = column };
        if (Node.Problem != "") Tell(Node.Problem, true);
        _ = Choose();

        static Button Wide(Button button, double height = 44) { button.HorizontalAlignment = HorizontalAlignment.Stretch; button.HorizontalContentAlignment = HorizontalAlignment.Center; button.MinHeight = height; Corner.SetRadius(button, new(10)); return button; }
        void Clear(string head, string text) { title.Text = head; about.Text = text; ways.Children.Clear(); foot.Children.Clear(); }
        void Back() => foot.Children.Add(Quiet("Voltar", Choose).With(b => b.HorizontalAlignment = HorizontalAlignment.Center));
        void Focus(UIElement on) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => on.Focus());

        async Task Choose()
        {
            entry?.Dispose(); entry = null;
            Clear("Entre na sua casa", "Use a conta Alvis. Os aparelhos com a mesma conta se encontram sozinhos.");
            if (offers.Length == 0)
            {
                ways.Children.Add(Muted("Conectando ao serviço…", 14));
                try { offers = await Node.Account.Offers(); }
                catch (ServiceError e)
                {
                    ways.Children.Clear(); ways.Children.Add(Label(e.Message, 14).At(bottom: 14)); ways.Children.Add(Wide(Button("Tentar de novo", Choose))); return;
                }
                ways.Children.Clear();
            }
            foreach (var kind in offers.Where(o => o != "email"))
            {
                string name = Account.Outside.First(o => o.Kind == kind).Name;
                var button = Wide(Button("Continuar com " + name, () => Browser(kind, name)), 46);
                button.Content = Across(Symbol(Marks.All.ContainsKey(kind) ? kind : "globe", 18, "Ink").At(right: 10), Label("Continuar com " + name, 14, true));
                ways.Children.Add(button.At(bottom: 10));
            }
            if (offers.Contains("email"))
            {
                if (ways.Children.Count > 0) ways.Children.Add(Between(null, Rule().With(r => r.VerticalAlignment = VerticalAlignment.Center), null).At(top: 6, bottom: 14));
                var field = Field("Seu e-mail", mail); field.MinHeight = 42;
                var send = Wide(Button("Receber um código por e-mail", async () => { mail = field.Text; var next = await Node.Account.Begin("email", mail); entry = next; Code(next); }, ways.Children.Count == 0));
                field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; send.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); } };
                ways.Children.Add(Label("Seu e-mail", 13).At(bottom: 6)); ways.Children.Add(field.At(bottom: 10)); ways.Children.Add(send);
            }
            foot.Children.Add(Muted("Entrar não dá acesso a nenhuma tela. Cada PC pergunta antes de se mostrar.", 12.5).With(t => t.TextAlignment = TextAlignment.Center));
        }

        async Task Browser(string kind, string name)
        {
            var next = entry = await Node.Account.Begin(kind);
            Clear("Termine no navegador", $"A página do {name} foi aberta. Volte para cá depois de entrar.");
            ways.Children.Add(Wide(Button("Abrir a página de novo", () => Launch(next.Page)))); Back();
            Launch(next.Page);
            try { await next.Done; await Node.Refresh(); if (Node.State != NodeState.SignedOut) Bring(); }
            catch (OperationCanceledException) { }
            catch (ServiceError e) { if (entry == next) { await Choose(); Tell(e.Message, true); } }
        }

        void Code(Account.Entry next)
        {
            Clear("Digite o código", $"Enviamos um código para {next.Email}. Ele pode levar um minuto e cair no spam.");
            var field = Field("Código do e-mail", "", 12); field.FontSize = 20; field.MinHeight = 46; field.TextAlignment = TextAlignment.Center;
            var enter = Wide(Button("Entrar", async () => { await Node.Account.Code(next, field.Text); await Node.Refresh(); }, true));
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; enter.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); } };
            ways.Children.Add(field.At(bottom: 12)); ways.Children.Add(enter); Back(); Focus(field);
            // O e-mail também traz um link, que volta para este PC.
            _ = Link();
            async Task Link()
            {
                try { await next.Done; await Node.Refresh(); Bring(); }
                catch (OperationCanceledException) { }
                catch (ServiceError e) { if (entry == next) Tell(e.Message, true); }
            }
        }
    }
}
