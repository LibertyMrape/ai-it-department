using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiItDepartment.Api.Platform.Migrations
{
    /// <inheritdoc />
    public partial class AiAnswersAndDemo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDemo",
                table: "Organisations",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AiAnswered",
                table: "HelpRequests",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsDemo",
                table: "Organisations");

            migrationBuilder.DropColumn(
                name: "AiAnswered",
                table: "HelpRequests");
        }
    }
}
