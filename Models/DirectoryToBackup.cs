using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RoboCopyBackup.Models;

public partial class DirectoryToBackup
{
    public DirectoryToBackup( string sourcePath, string destinationPath, bool stopSqlServer = false, int? dayOfWeek = null )
    {
        this.SourcePath = sourcePath;
        this.DestinationPath = destinationPath;
        this.StopSqlServer = stopSqlServer;
        this.DayOfWeek = dayOfWeek;
    }

    [Key]
    [DatabaseGenerated( DatabaseGeneratedOption.Identity )]
    public int Id { get; set; }

    public string SourcePath { get; set; } = "";

    public string DestinationPath { get; set; } = "";

    public bool StopSqlServer { get; set; } = false;

    public int? DayOfWeek { get; set; } = null;

    public bool Active { get; set; } = true;
}