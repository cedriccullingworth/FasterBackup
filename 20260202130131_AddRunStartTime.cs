using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FasterBackup.Migrations
{
    /// <inheritdoc />
    public partial class AddRunStartTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "LastTimeRun",
                table: "DirectoriesToBackup",
                newName: "LastTimeStarted");

            migrationBuilder.AddColumn<string>(
                name: "LastTimeCompleted",
                table: "DirectoriesToBackup",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastTimeCompleted",
                table: "DirectoriesToBackup");

            migrationBuilder.RenameColumn(
                name: "LastTimeStarted",
                table: "DirectoriesToBackup",
                newName: "LastTimeRun");
        }
    }
}
