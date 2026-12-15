using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    public partial class AddArticleLifecycleEvidence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "LifecycleExpectedSlug", table: "ArticleIntegrationLinks",
                type: "character varying(200)", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(name: "LifecycleImportedSlug", table: "ArticleIntegrationLinks",
                type: "character varying(200)", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(name: "LifecycleRequestHash", table: "ArticleIntegrationLinks",
                type: "character varying(64)", maxLength: 64, nullable: true);
            migrationBuilder.AddColumn<int>(name: "ReplacedArticleId", table: "ArticleIntegrationLinks", type: "integer", nullable: true);
            migrationBuilder.AddColumn<int>(name: "SupersededByArticleId", table: "ArticleIntegrationLinks", type: "integer", nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "ArticleIntegrationLinks" WHERE "LifecycleExpectedSlug" IS NOT NULL
                        OR "LifecycleImportedSlug" IS NOT NULL OR "LifecycleRequestHash" IS NOT NULL
                        OR "ReplacedArticleId" IS NOT NULL OR "SupersededByArticleId" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Article lifecycle evidence exists; reconcile before schema rollback';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(name: "LifecycleExpectedSlug", table: "ArticleIntegrationLinks");
            migrationBuilder.DropColumn(name: "LifecycleImportedSlug", table: "ArticleIntegrationLinks");
            migrationBuilder.DropColumn(name: "LifecycleRequestHash", table: "ArticleIntegrationLinks");
            migrationBuilder.DropColumn(name: "ReplacedArticleId", table: "ArticleIntegrationLinks");
            migrationBuilder.DropColumn(name: "SupersededByArticleId", table: "ArticleIntegrationLinks");
        }
    }
}
