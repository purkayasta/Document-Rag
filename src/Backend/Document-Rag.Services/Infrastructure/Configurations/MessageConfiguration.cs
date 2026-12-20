using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Document_Rag.Services.Infrastructure.Entities;

namespace Document_Rag.Services.Infrastructure.Configurations;

public sealed class MessageConfiguration(string schema) : BaseEntityConfiguration<Message>(schema)
{
    protected override string TableName => "Message";

    protected override void ConfigureEntity(EntityTypeBuilder<Message> builder) { }
}
