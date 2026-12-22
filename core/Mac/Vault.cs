using System.Reflection;
using System.Runtime.InteropServices;

namespace AlvisHome;

public sealed partial class Vault
{
    const string Sqlite = "libsqlite3";

    // Os testes deste núcleo também rodam no Windows, que traz o SQLite com outro nome.
    static Vault() => NativeLibrary.SetDllImportResolver(typeof(Vault).Assembly, (name, assembly, search) => name != Sqlite ? 0
        : OperatingSystem.IsWindows() ? NativeLibrary.Load("winsqlite3", assembly, search) : NativeLibrary.Load("/usr/lib/libsqlite3.dylib"));

    // O Alvis para Mac guarda a mesma sessão assim: o arquivo é fechado para as outras pessoas do Mac.
    static byte[] Lock(byte[] value) => value;
    static byte[] Unlock(byte[] value) => value;

    static void Make(string folder)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    static void Write(string path, byte[] value)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
        file.Write(value);
    }
}
