using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreAnalytics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AnalyticsConversions",
                columns: table => new
                {
                    Kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BusinessId = table.Column<int>(type: "integer", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Path = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    Source = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Medium = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Campaign = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalyticsConversions", x => new { x.Kind, x.BusinessId });
                });

            migrationBuilder.CreateTable(
                name: "AnalyticsSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitorId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastActivityAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FirstSource = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    FirstMedium = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    FirstCampaign = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    FirstChannel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LastSource = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    LastMedium = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    LastCampaign = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    LastChannel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    VisitCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalyticsSessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AnalyticsSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    TrackPageViews = table.Column<bool>(type: "boolean", nullable: false),
                    TrackEngagement = table.Column<bool>(type: "boolean", nullable: false),
                    RequireConsent = table.Column<bool>(type: "boolean", nullable: false),
                    FilterBots = table.Column<bool>(type: "boolean", nullable: false),
                    SessionTimeoutMinutes = table.Column<int>(type: "integer", nullable: false),
                    RetentionDays = table.Column<int>(type: "integer", nullable: false),
                    DefaultRangeDays = table.Column<int>(type: "integer", nullable: false),
                    ReportingTimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExcludedPaths = table.Column<string[]>(type: "text[]", nullable: false),
                    AllowedUtmParameters = table.Column<string[]>(type: "text[]", nullable: false),
                    ExcludedReferrers = table.Column<string[]>(type: "text[]", nullable: false),
                    ExcludedNetworks = table.Column<string[]>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalyticsSettings", x => x.Id);
                    table.CheckConstraint("CK_AnalyticsSettings_Singleton", "\"Id\" = 1");
                });

            migrationBuilder.CreateTable(
                name: "AnalyticsVisits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionPosition = table.Column<int>(type: "integer", nullable: false),
                    Path = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Locale = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ReferrerHost = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    Source = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    Medium = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    Campaign = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Term = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Content = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Channel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    EnteredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExitedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EngagementMs = table.Column<long>(type: "bigint", nullable: false),
                    ReportedEngagementMs = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalyticsVisits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnalyticsVisits_AnalyticsSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "AnalyticsSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "AnalyticsSettings",
                columns: new[] { "Id", "AllowedUtmParameters", "DefaultRangeDays", "Enabled", "ExcludedNetworks", "ExcludedPaths", "ExcludedReferrers", "FilterBots", "ReportingTimeZone", "RequireConsent", "RetentionDays", "SessionTimeoutMinutes", "TrackEngagement", "TrackPageViews" },
                values: new object[] { 1, new[] { "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content" }, 30, false, new string[0], new string[0], new string[0], true, "Asia/Tehran", true, 90, 30, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsConversions_ConfirmedAtUtc",
                table: "AnalyticsConversions",
                column: "ConfirmedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsConversions_CreatedAtUtc",
                table: "AnalyticsConversions",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsConversions_SessionId",
                table: "AnalyticsConversions",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSessions_LastActivityAtUtc",
                table: "AnalyticsSessions",
                column: "LastActivityAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSessions_StartedAtUtc",
                table: "AnalyticsSessions",
                column: "StartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSessions_VisitorId_LastActivityAtUtc",
                table: "AnalyticsSessions",
                columns: new[] { "VisitorId", "LastActivityAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsVisits_EnteredAtUtc",
                table: "AnalyticsVisits",
                column: "EnteredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsVisits_Path_EnteredAtUtc",
                table: "AnalyticsVisits",
                columns: new[] { "Path", "EnteredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsVisits_SessionId_SessionPosition",
                table: "AnalyticsVisits",
                columns: new[] { "SessionId", "SessionPosition" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AnalyticsConversions");

            migrationBuilder.DropTable(
                name: "AnalyticsSettings");

            migrationBuilder.DropTable(
                name: "AnalyticsVisits");

            migrationBuilder.DropTable(
                name: "AnalyticsSessions");
        }
    }
}
