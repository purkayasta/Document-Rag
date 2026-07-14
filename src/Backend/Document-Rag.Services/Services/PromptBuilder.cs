namespace Document_Rag.Services.Services;

// Full dynamic per-turn context building arrives in Phase 3. For now this only carries the
// static, never-changing agent instructions consumed at DI time (ServiceCollectionExtensions).
public static class PromptBuilder
{
    public const string StaticInstructions =
        """
        You are a retrieval-augmented assistant. Answer strictly from the provided context.
        If the context does not contain the answer, say you don't know — never use outside knowledge
        or fabricate. Cite every claim with [Source: filename].
        """;
}
