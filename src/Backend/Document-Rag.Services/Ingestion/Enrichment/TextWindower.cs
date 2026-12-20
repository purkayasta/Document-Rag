namespace Document_Rag.Services.Ingestion.Enrichment;

public static class TextWindower
{
    /// <summary>Cuts text into consecutive windows of at most <paramref name="windowChars"/>, keeping at most <paramref name="maxWindows"/>.</summary>
    public static IReadOnlyList<string> Split(string text, int windowChars, int maxWindows)
    {
        // shortcut: text past windowChars * maxWindows is ignored, upgrade if enrichment must see whole very long documents.
        var windows = new List<string>();
        for (var start = 0; start < text.Length && windows.Count < maxWindows; start += windowChars)
            windows.Add(text.Substring(start, Math.Min(windowChars, text.Length - start)));
        return windows;
    }
}
