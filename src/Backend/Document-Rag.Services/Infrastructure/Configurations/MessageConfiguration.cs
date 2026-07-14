using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Models;

namespace Document_Rag.Services.Infrastructure.Configurations;

public sealed class MessageConfiguration(string schema) : BaseEntityConfiguration<Message>(schema)
{
    protected override string TableName => "Message";

    protected override void ConfigureEntity(EntityTypeBuilder<Message> builder) =>
        builder.Property(m => m.Role).HasColumnType("rag.message_role");  // maps to the Postgres enum type
}
