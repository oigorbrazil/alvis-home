using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>O que muda de um sistema para o outro: os nomes nas frases, as pastas e a marca na lista de aparelhos.</summary>
public static class Here
{
    public const string Pc = "PC", System = "O Windows", Asleep = "O Windows está bloqueado", Locked = "O Windows foi bloqueado no outro PC.";
    internal const string Mark = "";
    /// <summary>Um nome de arquivo que todos os aparelhos aceitam. Os do Windows já são assim.</summary>
    internal static string Portable(string name) => name;
    /// <summary>Arquivos que o próprio sistema espalha e que não são da pessoa.</summary>
    internal static bool Litter(string name) => false;
    public static string Name => Environment.MachineName;

    public static string Downloads
    {
        get
        {
            // A pasta Downloads pode ter sido movida pela pessoa.
            try { return SHGetKnownFolderPath(new("374DE290-123F-4565-9164-39C4925E467B"), 0, 0); }
            catch (Exception e) when (e is COMException or IOException) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
        }
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern string SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid folder, uint flags, nint token);
}
