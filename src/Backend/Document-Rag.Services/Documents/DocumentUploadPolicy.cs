using Document_Rag.Services.Models.Documents;

namespace Document_Rag.Services.Documents;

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
