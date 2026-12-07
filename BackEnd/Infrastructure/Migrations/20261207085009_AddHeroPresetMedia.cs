using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHeroPresetMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HeroPresetMedia",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SlideId = table.Column<int>(type: "integer", nullable: false),
                    Preset = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    DesktopImageUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    MobileImageUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DesktopVideoUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    MobileVideoUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LinkUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AltFa = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    AltEn = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    CaptionFa = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    CaptionEn = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    FocalX = table.Column<int>(type: "integer", nullable: false),
                    FocalY = table.Column<int>(type: "integer", nullable: false),
                    ScrollStrength = table.Column<int>(type: "integer", nullable: true),
                    ExtendSections = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<int>(type: "integer", nullable: true),
                    UpdatedBy = table.Column<int>(type: "integer", nullable: true),
                    DeletedBy = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HeroPresetMedia", x => x.Id);
                    table.CheckConstraint("CK_HeroPresetMedia_ExtendSections", "\"ExtendSections\" IS NULL OR (\"Role\" = 1 AND \"ExtendSections\" BETWEEN 2 AND 3)");
                    table.CheckConstraint("CK_HeroPresetMedia_FocalPoint", "\"FocalX\" BETWEEN 0 AND 100 AND \"FocalY\" BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_HeroPresetMedia_ImageRequired", "\"DesktopImageUrl\" IS NOT NULL OR \"MobileImageUrl\" IS NOT NULL");
                    table.CheckConstraint("CK_HeroPresetMedia_PresetRoleOrder", "(\"Preset\" IN (1, 2, 6) AND \"Role\" = 0 AND \"DisplayOrder\" = 0)\nOR (\"Preset\" = 3 AND \"Role\" = 1 AND \"DisplayOrder\" = 0)\nOR (\"Preset\" = 3 AND \"Role\" = 2 AND \"DisplayOrder\" BETWEEN 0 AND 2)\nOR (\"Preset\" = 4 AND \"Role\" = 3 AND \"DisplayOrder\" BETWEEN 0 AND 9)\nOR (\"Preset\" = 5 AND \"Role\" = 4 AND \"DisplayOrder\" BETWEEN 0 AND 9)");
                    table.CheckConstraint("CK_HeroPresetMedia_ScrollStrength", "\"ScrollStrength\" IS NULL OR (\"Role\" = 2 AND \"ScrollStrength\" BETWEEN -100 AND 100)");
                    table.CheckConstraint("CK_HeroPresetMedia_VideoByPreset", "(\"Preset\" = 2 AND (\"DesktopVideoUrl\" IS NOT NULL OR \"MobileVideoUrl\" IS NOT NULL))\nOR (\"Preset\" <> 2 AND \"DesktopVideoUrl\" IS NULL AND \"MobileVideoUrl\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_HeroPresetMedia_Slides_SlideId",
                        column: x => x.SlideId,
                        principalTable: "Slides",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HeroPresetMedia_SlideId_Preset_Role_DisplayOrder",
                table: "HeroPresetMedia",
                columns: new[] { "SlideId", "Preset", "Role", "DisplayOrder" },
                unique: true,
                filter: "\"IsDeleted\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HeroPresetMedia");
        }
    }
}
