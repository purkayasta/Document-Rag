using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Infrastructure.Entities;

namespace Document_Rag.Services.Infrastructure.Configurations;

public abstract class BaseEntityConfiguration<TEntity>(string schema)
    : IEntityTypeConfiguration<TEntity> where TEntity : BaseEntity
{
    protected abstract string TableName { get; }

    /// <summary>Configures the table mapping, primary key, and shared audit columns before delegating to <see cref="ConfigureEntity"/>.</summary>
    public void Configure(EntityTypeBuilder<TEntity> builder)
    {
        builder.ToTable(TableName, schema);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).UseIdentityAlwaysColumn();
        builder.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
        builder.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
        ConfigureEntity(builder);
    }

    /// <summary>Configures entity-specific mapping not covered by the shared base configuration.</summary>
    protected abstract void ConfigureEntity(EntityTypeBuilder<TEntity> builder);
}
