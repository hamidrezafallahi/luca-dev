using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    public partial class AddArticleAssetEvidence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "AssetMediaHash", table: "ArticleIntegrationLinks",
                type: "character varying(64)", maxLength: 64, nullable: true);
            migrationBuilder.AddColumn<string>(name: "AssetTagHash", table: "ArticleIntegrationLinks",
                type: "character varying(64)", maxLength: 64, nullable: true);
            migrationBuilder.CreateTable(
                name: "ArticleIntegrationMedia",
                columns: table => new
                {
                    BlogId = table.Column<int>(type: "integer", nullable: false),
                    Bytes = table.Column<byte[]>(type: "bytea", nullable: false),
                    Height = table.Column<int>(type: "integer", nullable: false),
                    Sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Width = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArticleIntegrationMedia", x => x.BlogId);
                    table.ForeignKey("FK_ArticleIntegrationMedia_Blogs_BlogId", x => x.BlogId,
                        principalTable: "Blogs", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
                });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "ArticleIntegrationMedia") OR
                       EXISTS (SELECT 1 FROM "ArticleIntegrationLinks" WHERE "AssetMediaHash" IS NOT NULL OR "AssetTagHash" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Article asset evidence exists; reconcile before schema rollback';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(name: "ArticleIntegrationMedia");
            migrationBuilder.DropColumn(name: "AssetMediaHash", table: "ArticleIntegrationLinks");
            migrationBuilder.DropColumn(name: "AssetTagHash", table: "ArticleIntegrationLinks");
        }
    }
}
