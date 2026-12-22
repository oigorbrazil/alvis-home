using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AlvisHome;

/// <summary>
/// Arquivos só desta pessoa. O Windows os cifra; no Mac, ninguém além dela pode abri-los. O formato é o mesmo de `Keys`, do Alvis.
/// </summary>
public sealed partial class Vault(string home)
{
    public string Home => home;

    [GeneratedRegex("^[a-z0-9-]{1,64}$")]
    private static partial Regex Name();

    string PathOf(string name) => Name().IsMatch(name)
        ? Path.Combine(home, name + ".key")
        : throw new ArgumentException("Nome inválido.", nameof(name));

    public byte[]? ReadBytes(string name)
    {
        try { return Unlock(File.ReadAllBytes(PathOf(name))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    public JsonObject? Read(string name)
    {
        var data = ReadBytes(name);
        if (data is null) return null;
        try { return JsonNode.Parse(data) as JsonObject; }
        catch (JsonException) { return null; }
    }

    public void Save(string name, JsonObject value) => SaveBytes(name, Encoding.UTF8.GetBytes(value.ToJsonString()));

    public void SaveBytes(string name, byte[] value)
    {
        Make(home);
        string path = PathOf(name), fresh = $"{path}.{Guid.NewGuid():N}"[..^24];
        try
        {
            Write(fresh, Lock(value));
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(fresh, path, true); break; }
                // Outro processo está lendo o arquivo.
                catch (Exception e) when (attempt < 9 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
            }
        }
        finally { File.Delete(fresh); }
    }

    public void Remove(string name) => File.Delete(PathOf(name));

    /// <summary>
    /// A vez de renovar a sessão. O Alvis usa a mesma trava: o serviço encerra a conta quando um token é renovado duas vezes.
    /// </summary>
    public IDisposable Take()
    {
        Make(home);
        return new Turn(Path.Combine(home, "turn.sqlite3"));
    }

    sealed partial class Turn : IDisposable
    {
        IntPtr db;

        internal Turn(string path)
        {
            const int ReadWriteCreate = 6;
            if (sqlite3_open_v2(path, out db, ReadWriteCreate, null) != 0) { Close(); throw new IOException("Não foi possível abrir a trava da conta."); }
            _ = sqlite3_busy_timeout(db, 60000);
            if (sqlite3_exec(db, "BEGIN IMMEDIATE", 0, 0, 0) != 0) { Close(); throw new IOException("O Alvis está ocupado com a conta. Tente de novo."); }
        }

        public void Dispose()
        {
            if (db != 0) _ = sqlite3_exec(db, "ROLLBACK", 0, 0, 0);
            Close();
        }

        void Close() { if (db != 0) _ = sqlite3_close_v2(db); db = 0; }

        // O sistema já traz o SQLite.
        [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)]
        private static partial int sqlite3_open_v2(string path, out IntPtr db, int flags, string? vfs);
        [LibraryImport(Sqlite)]
        private static partial int sqlite3_busy_timeout(IntPtr db, int milliseconds);
        [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)]
        private static partial int sqlite3_exec(IntPtr db, string sql, IntPtr callback, IntPtr argument, IntPtr error);
        [LibraryImport(Sqlite)]
        private static partial int sqlite3_close_v2(IntPtr db);
    }
}
