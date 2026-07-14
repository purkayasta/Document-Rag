namespace Document_Rag.Services.Models;

public class Session : BaseEntity
{
    public string Title { get; set; } = "New Conversation";
    public string? AgentThreadState { get; set; }               // serialized MAF AgentThread (jsonb) — see Phase 3
    public ICollection<Message> Messages { get; set; } = [];
}
