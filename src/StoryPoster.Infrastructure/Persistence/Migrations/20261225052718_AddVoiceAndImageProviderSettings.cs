using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StoryPoster.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVoiceAndImageProviderSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActiveImageProvider",
                table: "AutomationSettings",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Mock");

            migrationBuilder.AddColumn<string>(
                name: "ActiveVoiceProvider",
                table: "AutomationSettings",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Mock");

            migrationBuilder.AddColumn<string>(
                name: "DefaultEnglishVoiceId",
                table: "AutomationSettings",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "en-IN-PrabhatNeural");

            migrationBuilder.AddColumn<string>(
                name: "DefaultHindiVoiceId",
                table: "AutomationSettings",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "hi-IN-MadhurNeural");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActiveImageProvider",
                table: "AutomationSettings");

            migrationBuilder.DropColumn(
                name: "ActiveVoiceProvider",
                table: "AutomationSettings");

            migrationBuilder.DropColumn(
                name: "DefaultEnglishVoiceId",
                table: "AutomationSettings");

            migrationBuilder.DropColumn(
                name: "DefaultHindiVoiceId",
                table: "AutomationSettings");
        }
    }
}
