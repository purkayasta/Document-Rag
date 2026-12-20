using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Infrastructure.Entities;

namespace Document_Rag.Services.Infrastructure.Configurations;

public sealed class MessageCitationConfiguration(string schema) : BaseEntityConfiguration<MessageCitation>(schema)
{
    protected override string TableName => "MessageCitation";

    protected override void ConfigureEntity(EntityTypeBuilder<MessageCitation> builder)
    {
        builder.Property(c => c.FileName).HasMaxLength(500);

        builder.HasOne(c => c.Message)
            .WithMany(m => m.Citations)
            .HasForeignKey(c => c.MessageId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("FK_MessageCitation_Message");

        builder.HasOne(c => c.Document)
            .WithMany()
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.SetNull)
            .HasConstraintName("FK_MessageCitation_Document");
    }
}
