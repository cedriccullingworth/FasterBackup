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

	[Column( TypeName = "INTEGER" )]
	public int DayOfWeek { get; set; } = 0;

	[Column( TypeName = "INTEGER" )]
	public int Active { get; set; } = 1;
}