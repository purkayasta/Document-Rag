namespace Document_Rag.Services.Models.Documents;

/// <param name="ReplacedIds">The documents to delete once the new one is saved; empty unless <paramref name="Action"/> is Replace.</param>
public sealed record UploadDecision(UploadAction Action, IReadOnlyList<long> ReplacedIds);
