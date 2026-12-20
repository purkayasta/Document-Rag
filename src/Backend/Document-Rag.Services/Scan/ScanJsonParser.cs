using System.Text.Json;
using Document_Rag.Services.Models.Scan;

namespace Document_Rag.Services.Scan;

/// <summary>Parses the classifier's and verifier's JSON replies. Pure.</summary>
public static class ScanJsonParser
{
    /// <summary>True when the reply says answering requires reading documents; anything unparseable means false (presence only).</summary>
    public static bool ParseNeedsReading(string? raw) =>
        TryParseObject(raw, out var root)
        && root.TryGetProperty("needsReading", out var flag)
        && flag.ValueKind == JsonValueKind.True;

    /// <summary>Parses <c>{ "matches": bool, "evidence": "...", "value": ... }</c>; null when unusable.</summary>
    public static ScanVerdict? ParseVerdict(string? raw)
    {
        if (!TryParseObject(raw, out var root)
            || !root.TryGetProperty("matches", out var matches)
            || matches.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return null;

        return new ScanVerdict(matches.GetBoolean(), ReadText(root, "evidence"), ReadText(root, "value"));
    }

    private static string? ReadText(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element)) return null;

        var text = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    // Tolerates code fences and prose around the JSON object. The returned element belongs to a document that is never disposed;
    // replies are small and short-lived so the GC reclaims it.
    private static bool TryParseObject(string? raw, out JsonElement root)
    {
        root = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return false;

        try
        {
            root = JsonDocument.Parse(raw[start..(end + 1)]).RootElement;
            return root.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
