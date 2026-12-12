using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDelegatedArticleApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovalKeyId",
                table: "ArticleIntegrationLinks",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovalSignatureHash",
                table: "ArticleIntegrationLinks",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalApprovalId",
                table: "ArticleIntegrationLinks",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalApproverId",
                table: "ArticleIntegrationLinks",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExternalPolicyRevision",
                table: "ArticleIntegrationLinks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ImportedBlogVersion",
                table: "ArticleIntegrationLinks",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ArticleIntegrationLinks_ClientId_ExternalApprovalId",
                table: "ArticleIntegrationLinks",
                columns: new[] { "ClientId", "ExternalApprovalId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ArticleIntegrationLinks_ClientId_ExternalApprovalId",
                table: "ArticleIntegrationLinks");

            migrationBuilder.DropColumn(
                name: "ApprovalKeyId",
                table: "ArticleIntegrationLinks");

            migrationBuilder.DropColumn(
                name: "ApprovalSignatureHash",
                table: "ArticleIntegrationLinks");

            migrationBuilder.DropColumn(
                name: "ExternalApprovalId",
                table: "ArticleIntegrationLinks");

            migrationBuilder.DropColumn(
                name: "ExternalApproverId",
                table: "ArticleIntegrationLinks");

            migrationBuilder.DropColumn(
                name: "ExternalPolicyRevision",
                table: "ArticleIntegrationLinks");

            migrationBuilder.DropColumn(
                name: "ImportedBlogVersion",
                table: "ArticleIntegrationLinks");
        }
    }
}
