namespace Document_Rag.Services.Infrastructure;

/// <summary>
/// The text-search configuration and the exact index expressions the full-text queries rely on.
/// The migration's GIN indexes must use the SQL below verbatim so Postgres can use them.
/// </summary>
public static class FullTextSearch
{
    public const string Config = "english";

    /// <summary>Index expression over rag."DocumentChunk": to_tsvector(Config, ...).</summary>
    public const string ChunkSearchSql = "to_tsvector('english', coalesce(\"HeadingPath\", '') || ' ' || \"Content\")";

    /// <summary>Index expression over rag."Document": to_tsvector(Config, ...).</summary>
    public const string DocumentSearchSql = "to_tsvector('english', \"FileName\" || ' ' || coalesce(\"Summary\", '') || ' ' || coalesce(\"Facts\", ''))";
}
