using System.Text;

namespace AlvisHome;

/// <summary>O que muda de um sistema para o outro: os nomes nas frases, as pastas e a marca na lista de aparelhos.</summary>
public static class Here
{
    public const string Pc = "Mac", System = "O macOS", Asleep = "A tela está bloqueada", Locked = "A tela do outro Mac foi bloqueada.";
    internal const string Mark = Device.Apple;

    static readonly Lazy<string> name = new(() => OperatingSystem.IsMacOS() && Apple.ComputerName() is { Length: > 0 } given ? given : Environment.MachineName);
    /// <summary>O nome dado ao Mac em Ajustes, como “MacBook de Ana”.</summary>
    public static string Name => name.Value;
    public static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>Um nome que o Windows e o Android também aceitam. O Mac deixa usar sinais que eles recusam.</summary>
    internal static string Portable(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (char c in name.Normalize(NormalizationForm.FormC)) text.Append(c < 32 || "<>:\"|?*\\".Contains(c) ? '_' : c);
        string clean = text.ToString().Trim(' ').TrimEnd('.', ' ');
        if (clean == "") return "_";
        string stem = clean.Split('.')[0].TrimEnd().ToUpperInvariant();
        bool device = stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && stem[..3] is "COM" or "LPT" && char.IsAsciiDigit(stem[3]) && stem[3] != '0';
        return device ? "_" + clean : clean;
    }

    /// <summary>Arquivos que o próprio Mac espalha e que não são da pessoa.</summary>
    internal static bool Litter(string name) => name == ".DS_Store" || name.StartsWith("._", StringComparison.Ordinal);
}
