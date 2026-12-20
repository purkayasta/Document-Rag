namespace Document_Rag.Services.Models.Ingestion;

public enum MarkdownBlockKind { Heading, Paragraph, List, Table, Code }

/// <summary>
/// A structural block of a markdown document. <paramref name="Lines"/> are the block's splittable parts:
/// heading = the heading line; paragraph = its lines; list = one entry per item (continuation lines included);
/// table = header, separator, then rows; code = every line including the opening and closing fences.
/// </summary>
public sealed record MarkdownBlock(MarkdownBlockKind Kind, IReadOnlyList<string> Lines, int HeadingLevel = 0)
{
    public string Text => string.Join('\n', Lines);
}
