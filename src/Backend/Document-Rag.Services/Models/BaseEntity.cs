namespace Document_Rag.Services.Models;

public abstract class BaseEntity
{
    public long Id { get; set; }             // DB-generated identity (bigint) — never set in code
    public DateTime CreatedAt { get; set; }  // set once, on insert (AppDbContext)
    public DateTime UpdatedAt { get; set; }  // set on insert and every update (AppDbContext)
}
