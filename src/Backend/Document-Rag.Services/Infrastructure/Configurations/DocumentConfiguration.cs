using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Infrastructure.Configurations;

public sealed class DocumentConfiguration(string schema) : BaseEntityConfiguration<Document>(schema)
{
    protected override string TableName => "Document";

    protected override void ConfigureEntity(EntityTypeBuilder<Document> builder)
    {
        builder.Property(d => d.Tags).HasColumnType("jsonb");
        builder.Property(d => d.TagsEmbedding).HasColumnType("vector(768)");
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(d => d.ContentHash).IsUnique();
        builder.HasMany(d => d.Chunks)
            .WithOne(c => c.Document)
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
