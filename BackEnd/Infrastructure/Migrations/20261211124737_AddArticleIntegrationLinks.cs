using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddArticleIntegrationLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ArticleIntegrationLinks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ClientId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExternalId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    IntentId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SnapshotHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DraftKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    BlogId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ApprovedBy = table.Column<int>(type: "integer", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ApprovedBlogUpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ApprovalExpiresAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    PublishKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PublishedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArticleIntegrationLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ArticleIntegrationLinks_Blogs_BlogId",
                        column: x => x.BlogId,
                        principalTable: "Blogs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArticleIntegrationLinks_BlogId",
                table: "ArticleIntegrationLinks",
                column: "BlogId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArticleIntegrationLinks_ClientId_DraftKey",
                table: "ArticleIntegrationLinks",
                columns: new[] { "ClientId", "DraftKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArticleIntegrationLinks_ClientId_ExternalId_Revision",
                table: "ArticleIntegrationLinks",
                columns: new[] { "ClientId", "ExternalId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArticleIntegrationLinks_ClientId_PublishKey",
                table: "ArticleIntegrationLinks",
                columns: new[] { "ClientId", "PublishKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArticleIntegrationLinks");
        }
    }
}
