using System.Text.Json.Nodes;

namespace AlvisHome;

/// <summary>Home: este programa. Phone: o app Alvis no Android. Pocket: o Alvis Home no Android, que vê telas e envia arquivos. Alvis: um PC só com o Alvis.</summary>
public enum DeviceKind { Home, Phone, Pocket, Alvis }

public sealed record Device(string Id, string Name, string System, DateTimeOffset Seen, DeviceKind Kind, string Key)
{
    internal const string Prefix = "Windows Home|auto|op1|", Android = "Android|op1|", Pocket = "Android Home|op1|";
    /// <summary>
    /// O Home do Mac usa o mesmo começo, para as versões antigas o verem como um PC, e põe esta marca no fim.
    /// O serviço aceita até 80 caracteres neste campo.
    /// </summary>
    internal const string Apple = "|mac";
    public bool Mac => Kind == DeviceKind.Home && System.EndsWith(Apple);
    /// <summary>Conversa com este programa pelos sinais do Home.</summary>
    internal bool Speaks => Kind is DeviceKind.Home or DeviceKind.Pocket;
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(75);

    internal static Device? From(JsonNode? row)
    {
        string id = row.Text("id"), system = row.Text("system");
        if (!Guid.TryParse(id, out _)) return null;
        var kind = system.StartsWith(Prefix) ? DeviceKind.Home : system.StartsWith(Android) ? DeviceKind.Phone : system.StartsWith(Pocket) ? DeviceKind.Pocket : DeviceKind.Alvis;
        var key = kind == DeviceKind.Alvis ? "" : system[(kind switch { DeviceKind.Home => Prefix, DeviceKind.Phone => Android, _ => Pocket }).Length..].Split('|')[0];
        if (key != "" && !Identity.Valid(key)) return null;
        _ = DateTimeOffset.TryParse(row.Text("seen_at"), global::System.Globalization.CultureInfo.InvariantCulture, out var seen);
        var name = new string([.. row.Text("name", 80).Where(c => !char.IsControl(c))]).Trim();
        return new(id, name == "" ? "Aparelho" : name, system, seen, kind, key);
    }
}

/// <summary>A linha deste programa na conta e a lista dos outros aparelhos.</summary>
sealed class DeviceList(Account account)
{
    const string Columns = "select=id,name,system,seen_at";
    static string Now => DateTimeOffset.UtcNow.ToString("O");

    internal Task Register(string id, string name, string key) =>
        account.Mine("/rest/v1/devices?on_conflict=id", new JsonObject { ["id"] = id, ["name"] = name, ["system"] = Device.Prefix + key + Here.Mark, ["seen_at"] = Now },
            "POST", "resolution=merge-duplicates,return=minimal");

    /// <summary>Avisa que está aqui. Falso quando a linha foi apagada em outro aparelho.</summary>
    internal async Task<bool> Beat(string id, string name) =>
        await account.Mine($"/rest/v1/devices?id=eq.{id}&select=id", new JsonObject { ["name"] = name, ["seen_at"] = Now }, "PATCH", "return=representation") is JsonArray { Count: > 0 };

    internal async Task<Device[]> List(string owner) =>
        await account.Mine($"/rest/v1/devices?{Columns}&user_id=eq.{Uri.EscapeDataString(owner)}&order=created_at") is JsonArray rows
            ? [.. rows.Select(Device.From).OfType<Device>()] : [];

    internal Task Forget(string id) => account.Mine($"/rest/v1/devices?id=eq.{id}", null, "DELETE", "return=minimal");
}
