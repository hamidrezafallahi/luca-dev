using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddHeroCopyAnchorAndMarqueeBackground : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CopyX",
                table: "HeroPresetMedia",
                type: "integer",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.AddColumn<int>(
                name: "CopyY",
                table: "HeroPresetMedia",
                type: "integer",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.AddCheckConstraint(
                name: "CK_HeroPresetMedia_CopyAnchor",
                table: "HeroPresetMedia",
                sql: "\"CopyX\" BETWEEN 0 AND 100 AND \"CopyY\" BETWEEN 0 AND 100");

            migrationBuilder.DropCheckConstraint(
                name: "CK_HeroPresetMedia_PresetRoleOrder",
                table: "HeroPresetMedia");

            migrationBuilder.AddCheckConstraint(
                name: "CK_HeroPresetMedia_PresetRoleOrder",
                table: "HeroPresetMedia",
                sql: "(\"Preset\" IN (1, 2, 6) AND \"Role\" = 0 AND \"DisplayOrder\" = 0)\nOR (\"Preset\" IN (3, 4) AND \"Role\" = 1 AND \"DisplayOrder\" = 0)\nOR (\"Preset\" = 3 AND \"Role\" = 2 AND \"DisplayOrder\" BETWEEN 0 AND 2)\nOR (\"Preset\" = 4 AND \"Role\" = 3 AND \"DisplayOrder\" BETWEEN 0 AND 9)\nOR (\"Preset\" = 5 AND \"Role\" = 4 AND \"DisplayOrder\" BETWEEN 0 AND 9)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_HeroPresetMedia_CopyAnchor",
                table: "HeroPresetMedia");

            migrationBuilder.DropCheckConstraint(
                name: "CK_HeroPresetMedia_PresetRoleOrder",
                table: "HeroPresetMedia");

            migrationBuilder.DropColumn(
                name: "CopyX",
                table: "HeroPresetMedia");

            migrationBuilder.DropColumn(
                name: "CopyY",
                table: "HeroPresetMedia");

            migrationBuilder.AddCheckConstraint(
                name: "CK_HeroPresetMedia_PresetRoleOrder",
                table: "HeroPresetMedia",
                sql: "(\"Preset\" IN (1, 2, 6) AND \"Role\" = 0 AND \"DisplayOrder\" = 0)\nOR (\"Preset\" = 3 AND \"Role\" = 1 AND \"DisplayOrder\" = 0)\nOR (\"Preset\" = 3 AND \"Role\" = 2 AND \"DisplayOrder\" BETWEEN 0 AND 2)\nOR (\"Preset\" = 4 AND \"Role\" = 3 AND \"DisplayOrder\" BETWEEN 0 AND 9)\nOR (\"Preset\" = 5 AND \"Role\" = 4 AND \"DisplayOrder\" BETWEEN 0 AND 9)");
        }
    }
}
