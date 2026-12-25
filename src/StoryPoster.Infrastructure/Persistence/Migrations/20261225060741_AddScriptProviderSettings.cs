using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StoryPoster.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScriptProviderSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActiveScriptModel",
                table: "AutomationSettings",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "mock-script-v1");

            migrationBuilder.AddColumn<string>(
                name: "ActiveScriptProvider",
                table: "AutomationSettings",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Mock");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActiveScriptModel",
                table: "AutomationSettings");

            migrationBuilder.DropColumn(
                name: "ActiveScriptProvider",
                table: "AutomationSettings");
        }
    }
}
