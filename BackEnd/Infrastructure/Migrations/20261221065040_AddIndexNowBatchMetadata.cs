using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIndexNowBatchMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptNumber",
                table: "IndexNowSubmissions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Endpoint",
                table: "IndexNowSubmissions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JobId",
                table: "IndexNowSubmissions",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);
















        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttemptNumber",
                table: "IndexNowSubmissions");

            migrationBuilder.DropColumn(
                name: "Endpoint",
                table: "IndexNowSubmissions");

            migrationBuilder.DropColumn(
                name: "JobId",
                table: "IndexNowSubmissions");
















        }
    }
}
