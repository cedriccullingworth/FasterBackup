using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FasterBackup.Models;

public partial class DirectoryToBackup
{
    public DirectoryToBackup( string sourcePath, string destinationPath, /*bool stopSqlServer = false, */int dayOfWeek = 0 )
    {
        this.SourcePath = sourcePath;
        this.DestinationPath = destinationPath;
        //        this.StopSqlServer = stopSqlServer;
        this.DayOfWeek = dayOfWeek;
        this.Active = 1;
    }

    [Key]
    [DatabaseGenerated( DatabaseGeneratedOption.Identity )]
    [Column( TypeName = "INTEGER" )]
    public int Id { get; set; }

    [Column( TypeName = "TEXT" )]
    public string SourcePath { get; set; } = "";

    [Column( TypeName = "TEXT" )]
    public string DestinationPath { get; set; } = "";

    //    public bool StopSqlServer { get; set; } = false;

    /* Usage was 0 for every day, now changed to match DayOfWeek values:
	 * 0 = Sunday
	 * 1 = Monday
	 * 2 = Tuesday
	 * 3 = Wednesday
	 * 4 = Thursday
	 * 5 = Friday
	 * 6 = Saturday
	 * 7 = Weekdays (Monday to Friday)
	 * 8 = Weekends (Saturday and Sunday)
	 * 9 = Every day
	 */

    [Column( TypeName = "INTEGER" )]
    public int DayOfWeek { get; set; } = 9;

    [Column( TypeName = "INTEGER" )]
    public int Active { get; set; } = 1;

    [Column( TypeName = "TEXT" )]
    public string? LastTimeStarted { get; set; } = Functions.GetUtcNowAsSqliteDateString( );

    [Column( TypeName = "TEXT" )]
    public string? LastTimeCompleted { get; set; } = Functions.GetUtcNowAsSqliteDateString( );
}