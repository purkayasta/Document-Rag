using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Infrastructure.Entities;

namespace Document_Rag.Services.Infrastructure.Configurations;

public sealed class SessionConfiguration(string schema) : BaseEntityConfiguration<Session>(schema)
{
    protected override string TableName => "Session";

    protected override void ConfigureEntity(EntityTypeBuilder<Session> builder)
    {
        builder.Property(s => s.Title).HasMaxLength(500).HasDefaultValueSql("'New Conversation'");

        builder.HasMany(s => s.Messages)
            .WithOne(m => m.Session)
            .HasForeignKey(m => m.SessionId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("FK_Message_Session");
    }
}
