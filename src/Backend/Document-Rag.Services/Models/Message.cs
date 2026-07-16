namespace Document_Rag.Services.Models;

public class Message : BaseEntity
{
    public long SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public MessageRole Role { get; set; }
    public string Content { get; set; } = string.Empty;
}
