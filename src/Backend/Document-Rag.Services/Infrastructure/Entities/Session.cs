namespace Document_Rag.Services.Infrastructure.Entities;

public class Session : BaseEntity
{
    public string Title { get; set; } = "New Conversation";
    public ICollection<Message> Messages { get; set; } = [];
}
