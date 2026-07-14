using Microsoft.EntityFrameworkCore;
using Document_Rag.Services.Models;
using Document_Rag.Services.Infrastructure.Configurations;

namespace Document_Rag.Services.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public const string Schema = "rag";   // single source of truth; mirrors the DbUp scripts (1.2.1)

    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // DbUp owns the schema; HasPostgresExtension just declares the extension in EF's model (no-op here).
        modelBuilder.HasPostgresExtension("vector");

        // Declare the Postgres enum type (created by DbUp) so EF knows about it.
        // Runtime serialization is wired on the data source with MapEnum (see ServiceCollectionExtensions).
        modelBuilder.HasPostgresEnum<MessageRole>(Schema, "message_role");

        modelBuilder.ApplyConfiguration(new DocumentConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new DocumentChunkConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new SessionConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new MessageConfiguration(Schema));
    }

    public override int SaveChanges()
    {
        StampTimestamps();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void StampTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
                entry.Property(e => e.CreatedAt).IsModified = false;   // preserve the original insert time
            }
        }
    }
}
