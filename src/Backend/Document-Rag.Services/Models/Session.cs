namespace Document_Rag.Services.Models;

public class Session : BaseEntity
{
    public string Title { get; set; } = "New Conversation";
    public ICollection<Message> Messages { get; set; } = [];
}
