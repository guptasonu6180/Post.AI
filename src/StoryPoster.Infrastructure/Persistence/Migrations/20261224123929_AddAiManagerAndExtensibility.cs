using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StoryPoster.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiManagerAndExtensibility : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ChannelId",
                table: "SocialAccounts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ChannelId",
                table: "Series",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LanguageCode",
                table: "Series",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "en-IN");

            migrationBuilder.CreateTable(
                name: "ActionLinkTokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EpisodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IntendedAction = table.Column<int>(type: "int", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UsedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActionLinkTokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ActionLinkTokens_Episodes_EpisodeId",
                        column: x => x.EpisodeId,
                        principalTable: "Episodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Trigger = table.Column<int>(type: "int", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GoalPrompt = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ProviderName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ModelName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    ErrorMessage = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    TotalCostUsd = table.Column<decimal>(type: "decimal(10,6)", precision: 10, scale: 6, nullable: false),
                    ToolCallCount = table.Column<int>(type: "int", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AiSpendLedger",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EpisodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AgentRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Category = table.Column<int>(type: "int", nullable: false),
                    ProviderName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ModelName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    InputUnits = table.Column<int>(type: "int", nullable: false),
                    OutputUnits = table.Column<int>(type: "int", nullable: false),
                    EstimatedCostUsd = table.Column<decimal>(type: "decimal(10,6)", precision: 10, scale: 6, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiSpendLedger", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AutomationSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    IsAutomationPaused = table.Column<bool>(type: "bit", nullable: false),
                    PausedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PausedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    DailyAiBudgetUsd = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false),
                    MonthlyAiBudgetUsd = table.Column<decimal>(type: "decimal(10,4)", precision: 10, scale: 4, nullable: false),
                    ActiveAgentProvider = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ActiveAgentModel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    MaxToolCallsPerRun = table.Column<int>(type: "int", nullable: false),
                    DailyDigestTimeLocal = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DigestChannel = table.Column<int>(type: "int", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AutomationSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Channels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Slug = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultLanguageCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DefaultTimeZoneId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultPostingTimesJson = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Channels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LanguageProfiles",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultVoiceId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    CaptionFontFamily = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    IsRtl = table.Column<bool>(type: "bit", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LanguageProfiles", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "VideoAnalyticsSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublishTargetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Views = table.Column<long>(type: "bigint", nullable: false),
                    Likes = table.Column<long>(type: "bigint", nullable: false),
                    Comments = table.Column<long>(type: "bigint", nullable: false),
                    Shares = table.Column<long>(type: "bigint", nullable: false),
                    WatchTimeSeconds = table.Column<double>(type: "float", nullable: false),
                    AverageViewPercentage = table.Column<double>(type: "float", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoAnalyticsSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VideoAnalyticsSnapshots_PublishTargets_PublishTargetId",
                        column: x => x.PublishTargetId,
                        principalTable: "PublishTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentActionLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgentRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToolName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ArgumentsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Outcome = table.Column<int>(type: "int", nullable: false),
                    BlockedReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ResultSummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DurationMs = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentActionLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgentActionLogs_AgentRuns_AgentRunId",
                        column: x => x.AgentRunId,
                        principalTable: "AgentRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WeeklyRecommendations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WeekStartLocal = table.Column<DateOnly>(type: "date", nullable: false),
                    SuggestedTopicsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SuggestedPostingTimesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Rationale = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WeeklyRecommendations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WeeklyRecommendations_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SocialAccounts_ChannelId",
                table: "SocialAccounts",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_Series_ChannelId",
                table: "Series",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_ActionLinkTokens_EpisodeId_ExpiresAtUtc",
                table: "ActionLinkTokens",
                columns: new[] { "EpisodeId", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ActionLinkTokens_TokenHash",
                table: "ActionLinkTokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentActionLogs_AgentRunId_CreatedAtUtc",
                table: "AgentActionLogs",
                columns: new[] { "AgentRunId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_StartedAtUtc",
                table: "AgentRuns",
                column: "StartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AiSpendLedger_Category_OccurredAtUtc",
                table: "AiSpendLedger",
                columns: new[] { "Category", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AiSpendLedger_OccurredAtUtc",
                table: "AiSpendLedger",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Channels_Slug",
                table: "Channels",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VideoAnalyticsSnapshots_PublishTargetId_CapturedAtUtc",
                table: "VideoAnalyticsSnapshots",
                columns: new[] { "PublishTargetId", "CapturedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_WeeklyRecommendations_ChannelId",
                table: "WeeklyRecommendations",
                column: "ChannelId");

            migrationBuilder.CreateIndex(
                name: "IX_WeeklyRecommendations_WeekStartLocal",
                table: "WeeklyRecommendations",
                column: "WeekStartLocal");

            migrationBuilder.AddForeignKey(
                name: "FK_Series_Channels_ChannelId",
                table: "Series",
                column: "ChannelId",
                principalTable: "Channels",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_SocialAccounts_Channels_ChannelId",
                table: "SocialAccounts",
                column: "ChannelId",
                principalTable: "Channels",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Series_Channels_ChannelId",
                table: "Series");

            migrationBuilder.DropForeignKey(
                name: "FK_SocialAccounts_Channels_ChannelId",
                table: "SocialAccounts");

            migrationBuilder.DropTable(
                name: "ActionLinkTokens");

            migrationBuilder.DropTable(
                name: "AgentActionLogs");

            migrationBuilder.DropTable(
                name: "AiSpendLedger");

            migrationBuilder.DropTable(
                name: "AutomationSettings");

            migrationBuilder.DropTable(
                name: "LanguageProfiles");

            migrationBuilder.DropTable(
                name: "VideoAnalyticsSnapshots");

            migrationBuilder.DropTable(
                name: "WeeklyRecommendations");

            migrationBuilder.DropTable(
                name: "AgentRuns");

            migrationBuilder.DropTable(
                name: "Channels");

            migrationBuilder.DropIndex(
                name: "IX_SocialAccounts_ChannelId",
                table: "SocialAccounts");

            migrationBuilder.DropIndex(
                name: "IX_Series_ChannelId",
                table: "Series");

            migrationBuilder.DropColumn(
                name: "ChannelId",
                table: "SocialAccounts");

            migrationBuilder.DropColumn(
                name: "ChannelId",
                table: "Series");

            migrationBuilder.DropColumn(
                name: "LanguageCode",
                table: "Series");
        }
    }
}
