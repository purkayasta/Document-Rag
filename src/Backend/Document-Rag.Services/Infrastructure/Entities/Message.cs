namespace Document_Rag.Services.Infrastructure.Entities;

public class Message : BaseEntity
{
    public long SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public MessageRole Role { get; set; }
    public string Content { get; set; } = string.Empty;
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public int? SearchTokens { get; set; }
    public ICollection<MessageCitation> Citations { get; set; } = [];
}
