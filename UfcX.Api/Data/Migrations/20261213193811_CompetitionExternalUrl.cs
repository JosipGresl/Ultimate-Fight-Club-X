using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UfcX.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class CompetitionExternalUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "external_url",
                table: "competitions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "external_url",
                table: "competitions");
        }
    }
}
