using System.Diagnostics;
using System.Security;

namespace AlvisHome;

/// <summary>O que o app pede ao macOS. Os testes no Windows usam respostas fixas.</summary>
static class Machine
{
    /// <summary>As permissões que os testes fingem ter: tela e mouse.</summary>
    internal static (bool Screen, bool Mouse)? Stand;
    static bool Real => OperatingSystem.IsMacOS();

    internal static bool SeesScreen => Stand?.Screen ?? (!Real || Apple.SeesScreen);
    internal static bool UsesMouse => Stand?.Mouse ?? (!Real || Apple.UsesMouse);
    internal static bool Locked => Real && Apple.Locked();
    internal static void StayAwake() { if (Real) Apple.StayAwake(); }
    internal static void Call(bool insist) { if (Real) Apple.Call(insist); }
    internal static void Hide(bool others) { if (Real) Apple.Tell(Apple.Tell(Apple.Class("NSApplication"), "sharedApplication"), others ? "hideOtherApplications:" : "hide:", 0); }
    static object? hearing;
    /// <summary>Entrega a uma janela as teclas que o macOS guardaria para si. Só uma por vez.</summary>
    internal static void Hear(object who, Func<ushort, ulong, bool, bool>? take)
    {
        if (take is null && hearing != who) return;
        hearing = take is null ? null : who;
        if (Real) Apple.Hear(take);
    }
    /// <summary>Centraliza os três botões do macOS na barra de 44 px. Uma barra de ferramentas vazia faz isso, mas atrapalha a tela cheia.</summary>
    internal static void Lights(nint window, bool on)
    {
        if (!Real || window == 0) return;
        nint tools = on ? Apple.Tell(Apple.Tell(Apple.Class("NSToolbar"), "new"), "autorelease") : 0;
        if (on) Apple.Tell(tools, "setShowsBaselineSeparator:", 0);
        Apple.Tell(window, "setToolbar:", tools);
        if (on) Apple.Tell(window, "setToolbarStyle:", 4);
    }
    internal static void Float(nint window) { if (Real && window != 0) Apple.Float(window); }

    /// <summary>Põe o app na lista de Ajustes e abre a página certa.</summary>
    internal static void Permit(bool screen)
    {
        if (Real && Stand is null) { if (screen) Apple.AskScreen(); else Apple.AskMouse(); }
        Ui.Launch("x-apple.systempreferences:com.apple.preference.security?Privacy_" + (screen ? "ScreenCapture" : "Accessibility"));
    }

    /// <summary>A pasta “Alvis Home.app”, ou nulo quando o programa roda fora de um pacote.</summary>
    internal static string? Bundle
    {
        get
        {
            var folder = new FileInfo(Environment.ProcessPath ?? "").Directory;
            // Aberto direto da pasta Transferências, o macOS roda uma cópia em um lugar que muda.
            if (folder?.FullName.Contains("/AppTranslocation/") == true) return null;
            while (folder is not null && !folder.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) folder = folder.Parent;
            return folder?.FullName;
        }
    }

    /// <summary>Abre o app outra vez assim que este terminar.</summary>
    internal static void Again()
    {
        if (Bundle is not { } bundle) return;
        // O caminho vai como argumento, fora do texto do comando.
        using var _ = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "while kill -0 \"$1\" 2>/dev/null; do sleep 0.2; done; exec /usr/bin/open \"$2\"", "alvis-home", $"{Environment.ProcessId}", bundle]) { UseShellExecute = false });
    }
}

/// <summary>Abrir junto com o Mac: um arquivo na pasta de itens de início desta pessoa.</summary>
static class LoginStart
{
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");
    static string Place => Path.Combine(Folder, "app.alvis.home.inicio.plist");
    internal static bool On => File.Exists(Place);

    static string Text(string bundle) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
        <key>Label</key><string>app.alvis.home.inicio</string>
        <key>ProgramArguments</key><array><string>/usr/bin/open</string><string>-g</string><string>-a</string><string>{SecurityElement.Escape(bundle)}</string><string>--args</string><string>--tray</string></array>
        <key>RunAtLoad</key><true/>
        </dict></plist>
        """;

    internal static bool Set(bool on)
    {
        try
        {
            if (!on) { File.Delete(Place); return true; }
            if (Machine.Bundle is not { } bundle) return false;
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Place, Text(bundle));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>O app pode ter mudado de pasta.</summary>
    internal static void Follow()
    {
        try { if (On && Machine.Bundle is { } bundle && File.ReadAllText(Place) != Text(bundle)) Set(true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
