using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Document_Rag.Services.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMessageTokenCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CompletionTokens",
                schema: "rag",
                table: "Message",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PromptTokens",
                schema: "rag",
                table: "Message",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompletionTokens",
                schema: "rag",
                table: "Message");

            migrationBuilder.DropColumn(
                name: "PromptTokens",
                schema: "rag",
                table: "Message");
        }
    }
}
