// This is only for backing up non-binary folders, i.e. executables and related files are deliberately excluded

// Replaced backing up SQLData and SQLLogs with database dumps of all attached databases to all running SQL Server instances
// Remove \\SBSNB1\DatabasesSBSNB2\SQLData and \\SBSNB1\DatabasesSBSNB2\SQLLogs once done as SBSNB1 is low on disk space

// This program MUST be run as Administrator: Find out why this doesn't currently seem to do so
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

using FasterBackup.Models;

using static FasterBackup.Functions;

// TODO: Relative path for Sqlite db file?

Debug.Print( AppDomain.CurrentDomain.BaseDirectory );

#region Read Settings

ApplicationDirectory = Path.Combine( AppDomain.CurrentDomain.BaseDirectory[ 0..AppDomain.CurrentDomain.BaseDirectory.IndexOf( "bin" ) ], "Production" );  // Temporary, to allow the current value to be retrieved from the database
ApplicationDirectory = GetSetting( "ApplicationDirectory" );
DatabaseBackupDirectory = GetSetting( "DbBackupDirectory" );
LogFileDirectory = GetSetting( "LogFileDirectory" ); // "D:\\Projects\\FasterBackup\\Production\\Logs";
LogFileDaysToKeep = Convert.ToInt32( GetSetting( "LogFileDaysToKeep" ) );

if ( !Directory.Exists( LogFileDirectory ) )
{
    Directory.CreateDirectory( LogFileDirectory );
}

#endregion Read Settings

#region Delete expired log files

DateTime oldestLogFileDateToKeep = DateTime.Today.AddDays( -LogFileDaysToKeep ); // LogFileDaysToKeep * 24 hours before midnight last night
DeleteOldLogFiles( oldestLogFileDateToKeep );

#endregion Delete expired log files

//ArchiveExistingLogFiles( );

/* The master, msdb, model and tempdb databases are not backed up by this app */

#region Back Up All User Databases on All Running SQL Server Instances

/*
 * Databases are backed up into the folder specified in Setting DbBackupDirectory. The same directory or its parent needs to be included in DirectoriesToBackup for RoboCopy to back them up to their final destination.
 * The backup files are named <DatabaseName>.bak
*/
LogPath = $"{LogFileDirectory}\\Databases.log"; // Log file for database backups

DateTime startTimeUtc = DateTime.UtcNow;
WriteLog( $"Finding SQL Server instances" );
List<SqlServerInstance> servers = ListSqlServerInstances( );
servers.AddRange( ListLocalDBInstances( out string error ) );
WriteLog( "Finished finding SQL Server instances\r\n" );

BackupSqlServerInstances( ref servers );

WriteLog( $"Finished all database backups" );

#endregion Back Up All User Databases on All Running SQL Server Instances

#region Back up all directories marked as Active in DbSet DirectoriesToBackup

List<DirectoryToBackup> backupList = ReadDirectoriesToBackup( );
BackupDirectories( ref backupList );

#endregion Back up all directories marked as Active in DbSet DirectoriesToBackup