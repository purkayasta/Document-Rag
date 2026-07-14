using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Infrastructure.Configurations;

public abstract class BaseEntityConfiguration<TEntity>(string schema)
    : IEntityTypeConfiguration<TEntity> where TEntity : BaseEntity
{
    protected abstract string TableName { get; }   // singular, e.g. "Document"

    public void Configure(EntityTypeBuilder<TEntity> builder)
    {
        builder.ToTable(TableName, schema);                          // schema comes from the base — never "public"
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedOnAdd();           // Postgres identity — DB assigns it, EF reads it back
        builder.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
        ConfigureEntity(builder);
    }

    protected abstract void ConfigureEntity(EntityTypeBuilder<TEntity> builder);
}
