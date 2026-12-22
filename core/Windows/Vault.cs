using System.Security.Cryptography;

namespace AlvisHome;

public sealed partial class Vault
{
    const string Sqlite = "winsqlite3";
    static byte[] Lock(byte[] value) => ProtectedData.Protect(value, null, DataProtectionScope.CurrentUser);
    static byte[] Unlock(byte[] value) => ProtectedData.Unprotect(value, null, DataProtectionScope.CurrentUser);
    static void Make(string folder) => Directory.CreateDirectory(folder);
    static void Write(string path, byte[] value) => File.WriteAllBytes(path, value);
}
