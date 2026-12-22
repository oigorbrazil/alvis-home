using System.Text.Json;
using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>As escolhas da pessoa neste PC. Nada aqui é segredo.</summary>
public sealed class Settings
{
    readonly string path;
    readonly Lock turn = new();
    JsonObject data;
    public event Action? Changed;

    public Settings(string home)
    {
        path = Path.Combine(home, "config.json");
        try { data = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { data = []; }
    }

    public string Theme { get => Read("theme") is "light" or "dark" or "system" ? Read("theme") : ""; set => Write("theme", value); }
    public double Scale { get { lock (turn) return data.Number("scale") is >= .8 and <= 1.5 and var s ? s : 1; } set => Write("scale", value); }
    public string Name { get => Read("name").Trim() is { Length: > 0 } name ? name : Environment.MachineName; set => Write("name", value.Trim()); }
    public string Folder { get => Path.IsPathFullyQualified(Read("folder")) ? Read("folder") : Path.Combine(Downloads(), "Alvis Home"); set => Write("folder", value); }
    public bool List { get => Flag("list"); set => Write("list", value); }
    /// <summary>Continuar recebendo com a janela fechada.</summary>
    public bool Tray { get { lock (turn) return data["tray"] is null || data.Flag("tray"); } set => Write("tray", value); }
    public bool TrayTold { get => Flag("trayTold"); set => Write("trayTold", value); }
    public string[] Favorites { get { lock (turn) return data.Texts("favorites", 500); } }
    /// <summary>Aparelhos usados, do mais novo para o mais antigo.</summary>
    public string[] Recent { get { lock (turn) return data.Texts("recent", 50); } }

    public void Star(string id, bool on) => Write("favorites", Json.List(Favorites.Where(f => f != id).Concat(on ? [id] : [])));
    public void Used(string id) => Write("recent", Json.List(Recent.Where(r => r != id).Prepend(id).Take(50)));

    string Read(string key) { lock (turn) return data.Text(key, 1000); }
    bool Flag(string key) { lock (turn) return data.Flag(key); }

    void Write(string key, JsonNode? value)
    {
        lock (turn)
        {
            data[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", data.ToJsonString());
            File.Move(path + ".new", path, true);
        }
        Changed?.Invoke();
    }

    static string Downloads()
    {
        // A pasta Downloads pode ter sido movida pela pessoa.
        try { return SHGetKnownFolderPath(new("374DE290-123F-4565-9164-39C4925E467B"), 0, 0); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, PreserveSig = false)]
    static extern string SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid folder, uint flags, nint token);
}

public sealed record Entry(DateTimeOffset When, string Kind, string Device, string Text, bool Good);

/// <summary>O que aconteceu neste PC: quem viu, o que foi enviado. Fica só aqui, protegido pelo Windows.</summary>
public sealed class History(Vault vault)
{
    const string File = "historico"; const int Most = 300;
    readonly Lock turn = new();
    List<Entry>? all;
    public event Action? Changed;

    List<Entry> Load() => all ??= vault.Read(File)?["entries"] is JsonArray rows
        ? [.. rows.OfType<JsonObject>().Select(r => new Entry(DateTimeOffset.FromUnixTimeSeconds((long)r.Number("when")), r.Text("kind"), r.Text("device"), r.Text("text"), r.Flag("good")))] : [];

    public Entry[] All { get { lock (turn) return [.. Load()]; } }

    public void Add(string kind, string device, string text, bool good = true)
    {
        lock (turn)
        {
            Load().Insert(0, new(DateTimeOffset.UtcNow, kind, device, text, good));
            if (all!.Count > Most) all.RemoveRange(Most, all.Count - Most);
            Save();
        }
        Changed?.Invoke();
    }

    public void Clear() { lock (turn) { all = []; Save(); } Changed?.Invoke(); }

    void Save()
    {
        var rows = new JsonArray([.. all!.Select(e => (JsonNode)new JsonObject { ["when"] = e.When.ToUnixTimeSeconds(), ["kind"] = e.Kind, ["device"] = e.Device, ["text"] = e.Text, ["good"] = e.Good })]);
        try { vault.Save(File, new JsonObject { ["entries"] = rows }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
