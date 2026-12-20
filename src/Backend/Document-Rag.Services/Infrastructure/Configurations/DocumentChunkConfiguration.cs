using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Infrastructure.Entities;
using Document_Rag.Services.Options;

namespace Document_Rag.Services.Infrastructure.Configurations;

public sealed class DocumentChunkConfiguration(string schema) : BaseEntityConfiguration<DocumentChunk>(schema)
{
    protected override string TableName => "DocumentChunk";

    protected override void ConfigureEntity(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.Property(c => c.Embedding).HasColumnType($"vector({AiOptions.EmbeddingDimensions})");
        builder.HasIndex(c => c.Embedding)
            .HasMethod("hnsw")
            .HasOperators("vector_cosine_ops")
            .HasDatabaseName("IX_DocumentChunk_Embedding");

        // The full-text index over HeadingPath + Content is an expression index EF cannot model;
        // it is added with raw SQL in the migration (expression: FullTextSearch.ChunkSearchSql).
    }
}
