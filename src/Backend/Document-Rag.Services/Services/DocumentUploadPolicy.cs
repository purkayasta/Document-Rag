namespace Document_Rag.Services.Services;

public enum UploadAction { Create, Duplicate, Replace }

public sealed record ExistingDocument(long Id, string FileName, string ContentHash);

/// <param name="ReplacedIds">The documents to delete once the new one is saved; empty unless <paramref name="Action"/> is Replace.</param>
public sealed record UploadDecision(UploadAction Action, IReadOnlyList<long> ReplacedIds);

/// <summary>Decides what an upload means given the documents already stored. Pure.</summary>
public static class DocumentUploadPolicy
{
    public static UploadDecision Decide(string hash, string fileName, IReadOnlyList<ExistingDocument> existing)
    {
        if (existing.Any(d => d.ContentHash == hash))
            return new UploadDecision(UploadAction.Duplicate, []);

        var sameName = existing.Where(d => d.FileName == fileName).Select(d => d.Id).ToList();
        return sameName.Count > 0
            ? new UploadDecision(UploadAction.Replace, sameName)
            : new UploadDecision(UploadAction.Create, []);
    }
}
