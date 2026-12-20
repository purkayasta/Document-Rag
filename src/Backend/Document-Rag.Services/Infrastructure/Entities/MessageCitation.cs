namespace Document_Rag.Services.Infrastructure.Entities;

public class MessageCitation : BaseEntity
{
    public long MessageId { get; set; }
    public Message Message { get; set; } = null!;
    public long? DocumentId { get; set; }
    public Document? Document { get; set; }
    public string FileName { get; set; } = string.Empty;
    public double Relevance { get; set; }
}
