using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Document_Rag.Services.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMessageSearchTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SearchTokens",
                schema: "rag",
                table: "Message",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SearchTokens",
                schema: "rag",
                table: "Message");
        }
    }
}
