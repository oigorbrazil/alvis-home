using System.Text.Json.Nodes;

namespace AlvisHome;

static class Json
{
    /// <summary>Texto de um campo, ou vazio quando falta ou tem outro tipo.</summary>
    internal static string Text(this JsonNode? node, string key, int limit = 400) =>
        node is JsonObject all && all[key] is JsonValue value && value.TryGetValue(out string? text) ? text.Length > limit ? text[..limit] : text : "";

    internal static bool Flag(this JsonNode? node, string key) =>
        node is JsonObject all && all[key] is JsonValue value && value.TryGetValue(out bool found) && found;

    internal static double Number(this JsonNode? node, string key)
    {
        if (node is not JsonObject all || all[key] is not JsonValue value) return 0;
        return value.TryGetValue(out double real) ? real : value.TryGetValue(out long whole) ? whole : value.TryGetValue(out int small) ? small : 0;
    }

    internal static string[] Texts(this JsonNode? node, string key, int most = 64) =>
        node is JsonObject all && all[key] is JsonArray items
            ? [.. items.Take(most).OfType<JsonValue>().Select(v => v.TryGetValue(out string? text) ? text : "").Where(t => t is { Length: > 0 and <= 400 })]
            : [];

    internal static JsonArray List(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v)!)]);
}
