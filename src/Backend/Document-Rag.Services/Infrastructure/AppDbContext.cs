using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Document_Rag.Services.Infrastructure.Configurations;
using Document_Rag.Services.Infrastructure.Entities;

namespace Document_Rag.Services.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public const string Schema = "rag";

    private readonly string? connectionString;

    public AppDbContext(string? connectionString) : this(new DbContextOptionsBuilder<AppDbContext>().Options) =>
        this.connectionString = connectionString;

    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageCitation> MessageCitations => Set<MessageCitation>();

    public static void ConfigureProvider(NpgsqlDbContextOptionsBuilder npgsql)
    {
        npgsql.UseVector();
        npgsql.MapEnum<MessageRole>("message_role", "rag");
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
            optionsBuilder.UseNpgsql(connectionString, ConfigureProvider);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        RegisterEnums(modelBuilder);
        ApplyConfigurations(modelBuilder);
    }

    private static void RegisterEnums(ModelBuilder modelBuilder) =>
        modelBuilder.HasPostgresEnum<MessageRole>(Schema, "message_role");

    private static void ApplyConfigurations(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.ApplyConfiguration(new DocumentConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new DocumentChunkConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new SessionConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new MessageConfiguration(Schema));
        modelBuilder.ApplyConfiguration(new MessageCitationConfiguration(Schema));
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
                entry.Property(e => e.CreatedAt).IsModified = false;
            }
        }
    }
}
