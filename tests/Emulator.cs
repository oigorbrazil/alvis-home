using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace AlvisHome.Tests;

/// <summary>
/// Usa o app Android de verdade em um emulador deste PC, com aparelhos de mentira. Precisa do APK de conferência
/// (android/build.py --teste) aberto no emulador. Toca, escreve, confere o resultado no PC e grava cada tela em PNG.
/// </summary>
static class Emulator
{
    static string folder = ""; static NetworkStream line = null!;

    static async Task<byte[]> Raw(params string[] order)
    {
        var text = Encoding.UTF8.GetBytes(string.Join('\t', order));
        byte[] head = [(byte)(text.Length >> 8), (byte)text.Length];
        await line.WriteAsync((byte[])[.. head, .. text]);
        var size = new byte[4]; using var limit = new CancellationTokenSource(30_000);
        await line.ReadExactlyAsync(size, limit.Token);
        var made = new byte[size[0] << 24 | size[1] << 16 | size[2] << 8 | size[3]];
        await line.ReadExactlyAsync(made, limit.Token);
        return made;
    }
    static async Task<string> Say(params string[] order) { var said = Encoding.UTF8.GetString(await Raw(order)); return said.StartsWith("FALHA") ? throw new Exception(said) : said; }
    static async Task Do(params string[] order) => Check.Same("ok", await Say(order), string.Join(' ', order));
    static async Task Sees(string text, bool yes = true)
    {
        var clock = Stopwatch.StartNew(); string said;
        while ((said = await Say("palavras")).Contains(text) != yes) { if (clock.Elapsed.TotalSeconds > 15) throw new Exception($"{(yes ? "não apareceu" : "não sumiu")}: “{text}”. Há: {said}"); await Task.Delay(120); }
    }
    static async Task Tap(string text) { await Sees(text); await Do("toca", text); }
    static async Task Shot(string name) => await File.WriteAllBytesAsync(Path.Combine(folder, name + ".png"), await Raw("foto"));

    internal static async Task<int> Run(string where)
    {
        folder = Directory.CreateDirectory(where).FullName;
        using var service = new FakeService(47000);
        var door = new TcpListener(IPAddress.Loopback, 47100); door.Start();
        Console.WriteLine("esperando o app de conferência"); 
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var phone = await door.AcceptTcpClientAsync(limit.Token); line = phone.GetStream(); door.Stop();
        try { await All(service); Console.WriteLine("celular: tudo certo"); return 0; }
        catch (Exception e) { Console.WriteLine("FALHA no celular: " + e.Message); try { await Shot("falha"); } catch (Exception) { } return 1; }
        finally { try { await Raw("limpa"); } catch (Exception) { } }
    }

    static async Task All(FakeService service)
    {
        void Row(string name, string system, double minutes) { lock (service.Rows) service.Rows.Add(new() { ["id"] = Guid.NewGuid().ToString(), ["user_id"] = Users.Ana, ["name"] = name, ["system"] = system, ["seen_at"] = DateTimeOffset.UtcNow.AddMinutes(-minutes).ToString("O") }); }
        Console.WriteLine(await Say("tamanho"));
        await Do("tema", "light"); await Do("guarda", "asked", "1"); await Do("medida", "390", "780"); await Task.Delay(1500);
        Console.WriteLine(await Say("tamanho"));

        // Entrar na conta
        await Sees("Continuar com Google"); await Shot("01-entrar");
        await Do("escreve", "ana@exemplo.test"); await Tap("Entrar por e-mail"); await Sees("Confira o e-mail"); await Shot("02-codigo");
        await Do("escreve", FakeService.Pin); await Do("toca", "Entrar"); await Sees("A casa ainda está vazia"); await Shot("03-vazio");

        // Painel
        await using var pc = new Pc(service, "ESTÚDIO", monitors: 2) { Answer = new(true, true, true) }; await using var room = new Pc(service, "SALA", net: "outra");
        Row("Celular do Beto", "Android|op1|" + new Identity().Public, 40); Row("ESCRITÓRIO", "Windows Home|auto|op1|" + new Identity().Public, 190); Row("Computador antigo com um nome bem comprido", "Windows 11", 9000);
        pc.Node.Start(); room.Node.Start();
        await Sees("ESTÚDIO. Disponível"); await Sees("SALA. Disponível"); await Sees("Computador antigo"); await Shot("04-painel");
        await Tap("Mais ações de ESTÚDIO"); await Sees("Enviar arquivos"); await Shot("05-menu"); await Tap("Pôr nos favoritos");

        // Ver a tela: o PC pergunta, a pessoa espera, a imagem chega
        var answer = new TaskCompletionSource(); var ask = pc.Node.Ask;
        pc.Node.Ask = async (request, stop) => { await answer.Task.WaitAsync(stop); return await ask!(request, stop); };
        await Tap("ESTÚDIO. "); await Sees("Confirme em ESTÚDIO"); await Shot("06-esperando"); answer.SetResult();
        await Sees("Cancelar", false); await Sees("monitor 1"); await Task.Delay(700); await Shot("07-tela"); Console.WriteLine((await Say("palavras"))[..80]);
        // Aproximar com dois toques e voltar
        await Do("dedos", "0:0.5:0.5", "1:0.5:0.5", "w:80", "0:0.5:0.5", "1:0.5:0.5"); await Task.Delay(400); await Shot("08-perto");
        await Do("dedos", "0:0.5:0.5", "1:0.5:0.5", "w:80", "0:0.5:0.5", "1:0.5:0.5"); await Task.Delay(400);
        // Mouse
        await Tap("Usar mouse e teclado"); await Task.Delay(300); Check.Same(0, pc.Typed.Count, "nada chega antes de um toque");
        async Task<(int Op, int X, int Y, int Delta)[]> Got(string what, Func<(int Op, int X, int Y, int Delta)[], bool> good, params string[] order)
        {
            pc.Typed.Clear(); await Do(order);
            await Check.Until(() => good([.. pc.Typed]), $"{what}. Chegou: {string.Join(" ", pc.Typed)}", 5); await Task.Delay(120); return [.. pc.Typed];
        }
        await Got("clique", t => t.Any(e => e.Op == 2) && t.Any(e => e.Op == 3), "dedos", "0:0.5:0.5", "1:0.5:0.5");
        await Got("botão direito", t => t.Any(e => e.Op == 4) && t.Any(e => e.Op == 5), "dedos", "0:0.5:0.5", "w:700", "1:0.5:0.5");
        await Got("arrastar", t => t.First(e => e.Op != 1).Op == 2 && t.Last().Op == 3, "dedos", "0:0.4:0.5", "2:0.5:0.5", "2:0.6:0.52", "1:0.6:0.52");
        await Got("rolagem", t => t.Any(e => e.Op == 8) && t.All(e => e.Op is 1 or 8), "dedos", "0:0.4:0.5", "261:0.4:0.5:0.6:0.5", "2:0.4:0.6:0.6:0.6", "2:0.4:0.7:0.6:0.7", "2:0.4:0.8:0.6:0.8", "262:0.4:0.8:0.6:0.8", "1:0.4:0.8");
        var none = await Got("aproximar", t => true, "dedos", "0:0.45:0.5", "261:0.45:0.5:0.55:0.5", "2:0.3:0.5:0.7:0.5", "2:0.2:0.5:0.8:0.5", "2:0.1:0.5:0.9:0.5", "262:0.1:0.5:0.9:0.5", "1:0.1:0.5");
        Check.Same(0, none.Length, "aproximar não mexe no PC"); await Shot("09-controle");
        // Teclado: letras prontas, correção da palavra, apagar, Enter e atalho
        await Tap("Teclado"); await Sees("Ctrl"); await Task.Delay(500); await Shot("10-teclado");
        string Typed((int Op, int X, int Y, int Delta)[] t) => string.Concat(t.Where(e => e.Op == 11).Select(e => (char)e.X));
        await Got("texto", t => Typed(t) == "ção €", "teclado", "ção €");
        await Got("palavra corrigida", t => Typed(t) == "nao" + "ão", "teclado", "~n/~na/~nao/não");
        await Got("apagar", t => t.Any(e => e.X == 8), "teclado", "<"); await Got("Enter", t => t.Any(e => e.X == 13), "teclado", "!");
        await Tap("Ctrl"); var copy = await Got("Ctrl+C", t => t.Count(e => e.X == 0x43) == 2, "teclado", "c"); Check.Same(0, copy.Count(e => e.Op == 11), "Ctrl+C vai como tecla");
        await Do("voltar"); await Sees("Ctrl", false);
        // Outro monitor
        await Tap("Mais opções"); await Shot("11-opcoes"); await Tap("Monitor 2"); await Sees("monitor 2"); await Task.Delay(500); await Shot("12-monitor");
        // O dono tira o controle e depois encerra
        pc.Node.Grants.Change(pc.Node.Grants.All.Single().Device, new(true, true, false)); await Sees("Pela internet");
        pc.Node.StopShowing(); await Sees("A tela foi encerrada"); await Shot("13-encerrada"); await Tap("Conectar de novo"); await Sees("A tela foi encerrada", false); await Sees("Pela internet"); await Task.Delay(600);
        await Tap("Voltar"); await Sees("Este celular"); await Task.Delay(900); await Shot("14-painel-com-previa");

        // Arquivos compartilhados por outro app. O segundo não informa o tamanho.
        await Do("compartilha"); await Sees("Escolha o PC que vai receber"); await Shot("15-compartilhar"); await Tap("ESTÚDIO");
        await Check.Until(() => Directory.Exists(pc.Inbox) && Directory.GetFiles(pc.Inbox).Length == 2, "arquivos no PC");
        var sizes = Directory.GetFiles(pc.Inbox).ToDictionary(f => Path.GetFileName(f)!, f => new FileInfo(f).Length);
        Check.Same(3_000_000L, sizes["foto da praia.jpg"], "foto inteira"); Check.Same(700_001L, sizes["sem-tamanho.bin"], "arquivo sem tamanho informado");
        await Tap("Envios"); await Sees("Enviado para ESTÚDIO"); await Shot("16-envios"); await Tap("Ajustes"); await Sees("ana@exemplo.test"); await Shot("17-ajustes");
        await Tap("Aparência"); await Tap("Escura"); await Tap("Aparelhos"); await Sees("Este celular"); await Task.Delay(500); await Shot("18-painel-escuro");
        await Tap("Mais ações de SALA"); await Tap("Tirar da conta"); await Sees("Tirar SALA da conta?"); await Shot("19-tirar"); await Tap("Cancelar");
        // A janela real do emulador, como a pessoa vê, e a largura de um tablet
        await Do("medida", "0", "0"); await Task.Delay(1500); await Sees("Este celular"); await Task.Delay(500); await Shot("20-janela"); await Tap("ESTÚDIO. "); await Sees("Pela internet"); await Task.Delay(900); await Shot("21-janela-tela");
        await Tap("Voltar"); await Sees("Este celular"); await Do("tema", "light"); await Task.Delay(500); await Shot("22-janela-claro"); await Do("medida", "1180", "760"); await Task.Delay(1500); await Sees("Este celular"); await Shot("23-tablet"); await Tap("Mais ações de ESTÚDIO"); await Shot("24-tablet-menu"); await Do("voltar");
        // Outro aparelho tira o celular da conta
        await room.Node.Forget(room.Node.Devices.Single(d => d.Kind == DeviceKind.Pocket)); await Do("atualiza"); await Sees("Este celular saiu da casa"); await Shot("25-saiu"); await Tap("Conectar de novo"); await Sees("ESTÚDIO. ");
        await Tap("Ajustes"); await Tap("Sair da conta neste celular"); await Tap("Sair"); await Sees("Entre na sua casa");
    }
}
