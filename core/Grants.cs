using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>O que um aparelho pode fazer neste PC.</summary>
public sealed record Rights(bool Screen, bool Files, bool Control)
{
    public bool Any => Screen || Files;
}

public sealed record Grant(string Device, string Name, string Key, Rights Rights, DateTimeOffset Since);

/// <summary>
/// As permissões que a pessoa deu neste PC. Cada uma vale para uma conta, um aparelho e a chave dele:
/// um aparelho novo na conta, ou o mesmo com outra chave, começa sem nenhuma.
/// </summary>
public sealed class Grants(Vault vault)
{
    const string File = "permissoes";
    readonly Lock turn = new();
    string owner = "";
    Dictionary<string, Grant> all = [];
    Dictionary<string, string> known = [];
    public event Action? Changed;

    internal void Open(string person)
    {
        lock (turn)
        {
            owner = person;
            var kept = vault.Read(File + "-" + person[..8].ToLowerInvariant());
            all = []; known = [];
            if (kept.Text("owner") != person) return;
            foreach (var row in (kept!["grants"] as JsonArray ?? []).OfType<JsonObject>())
                all[row.Text("device")] = new(row.Text("device"), row.Text("name"), row.Text("key"), new(row.Flag("screen"), row.Flag("files"), row.Flag("control")),
                    DateTimeOffset.FromUnixTimeSeconds((long)row.Number("since")));
            foreach (var (device, key) in kept["known"] as JsonObject ?? []) known[device] = (string?)key ?? "";
        }
    }

    public Grant[] All { get { lock (turn) return [.. all.Values.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)]; } }

    public Rights? For(Device device) { lock (turn) return all.TryGetValue(device.Id, out var grant) && grant.Key == device.Key ? grant.Rights : null; }

    public void Allow(Device device, Rights rights) => Change(() => all[device.Id] = new(device.Id, device.Name, device.Key, rights, DateTimeOffset.UtcNow));
    public void Change(string device, Rights rights) => Change(() => { if (all.TryGetValue(device, out var grant)) all[device] = grant with { Rights = rights }; });
    public void Remove(string device) => Change(() => all.Remove(device));

    /// <summary>A chave de um PC que esta pessoa já viu. Se ela muda, alguém pode estar no lugar dele.</summary>
    internal bool Trusts(Device device) { lock (turn) return !known.TryGetValue(device.Id, out var key) || key == device.Key; }
    public void Trust(Device device) { lock (turn) if (known.TryGetValue(device.Id, out var key) && key == device.Key) return; Change(() => known[device.Id] = device.Key); }

    void Change(Action change)
    {
        lock (turn)
        {
            change();
            vault.Save(File + "-" + owner[..8].ToLowerInvariant(), new JsonObject
            {
                ["owner"] = owner,
                ["grants"] = new JsonArray([.. all.Values.Select(g => (JsonNode)new JsonObject
                {
                    ["device"] = g.Device, ["name"] = g.Name, ["key"] = g.Key, ["screen"] = g.Rights.Screen, ["files"] = g.Rights.Files, ["control"] = g.Rights.Control, ["since"] = g.Since.ToUnixTimeSeconds(),
                })]),
                ["known"] = new JsonObject([.. known.Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value))]),
            });
        }
        Changed?.Invoke();
    }
}
