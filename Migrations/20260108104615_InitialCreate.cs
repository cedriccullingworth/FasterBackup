using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoboCopyBackup.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.CreateTable(
                name: "DirectoriesToBackup",
                columns: table => new
                {
                    Id = table.Column<int>( type: "int", nullable: false )
                        .Annotation( "SqlServer:Identity", "1, 1" ),
                    SourcePath = table.Column<string>( type: "nvarchar(max)", nullable: false ),
                    DestinationPath = table.Column<string>( type: "nvarchar(max)", nullable: false ),
                    StopSqlServer = table.Column<bool>( type: "bit", nullable: false ),
                    DayOfWeek = table.Column<int>( type: "int", nullable: true ),
                    Active = table.Column<bool>( type: "bit", nullable: false )
                },
                constraints: table =>
                {
                    table.PrimaryKey( "PK_DirectoriesToBackup", x => x.Id );
                } );

            migrationBuilder.CreateTable(
                name: "Settings",
                columns: table => new
                {
                    Id = table.Column<int>( type: "int", nullable: false )
                        .Annotation( "SqlServer:Identity", "1, 1" ),
                    Name = table.Column<string>( type: "nvarchar(max)", nullable: false ),
                    Value = table.Column<string>( type: "nvarchar(max)", nullable: false )
                },
                constraints: table =>
                {
                    table.PrimaryKey( "PK_Settings", x => x.Id );
                } );
        }

        /// <inheritdoc />
        protected override void Down( MigrationBuilder migrationBuilder )
        {
            migrationBuilder.DropTable(
                name: "DirectoriesToBackup" );

            migrationBuilder.DropTable(
                name: "Settings" );
        }
    }
}