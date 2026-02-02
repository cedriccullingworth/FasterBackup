// This is only for backing up non-binary folders, i.e. executables and related files are deliberately excluded

// Replaced backing up SQLData and SQLLogs with database dumps of all attached databases to all running SQL Server instances
// Remove \\SBSNB1\DatabasesSBSNB2\SQLData and \\SBSNB1\DatabasesSBSNB2\SQLLogs once done as SBSNB1 is low on disk space

// This program MUST be run as Administrator: Find out why this doesn't currently seem to do so
using System;
using System.Collections.Generic;
using System.IO;

using FasterBackup.Models;

using static FasterBackup.Functions;

#region Read Settings
ApplicationDirectory = GetSetting( "ApplicationDirectory" ); // "D:\\Projects\\FasterBackup\\Production";
LogFileDirectory = GetSetting( "LogFileDirectory" ); // "D:\\Projects\\FasterBackup\\Production\\Logs";
LogFileDaysToKeep = Convert.ToInt32( GetSetting( "LogFileDaysToKeep" ) );

if ( !Directory.Exists( LogFileDirectory ) )
{
	Directory.CreateDirectory( LogFileDirectory );
}

#endregion Read Settings

#region Delete older log files

DateTime oldestLogFileDateToKeep = DateTime.Today.AddDays( -LogFileDaysToKeep ); // LogFileDaysToKeep * 24 hours before midnight last night
DeleteOldLogFiles( oldestLogFileDateToKeep );

#endregion Delete older log files

//ArchiveExistingLogFiles( );

#region Back Up All User Databases on All SQL Server Instances
/* 
 * Databases are backed up into the folder specified in Setting DbBackupDirectory. The same directory or its parent needs to be included in DirectoriesToBackup for RoboCopy to back them up to their final destination.
 * The backup files are named <DatabaseName>.bak
*/
/*
LogPath = $"{LogFileDirectory}\\Databases.log"; // Log file for database backups

DateTime startTimeUtc = DateTime.UtcNow;
WriteLog( LogPath, $"Finding SQL Server instances" );
List<SqlServerInstance> servers = ListSqlServerInstances( );
servers.AddRange( ListLocalDBInstances( out string error ) );
WriteLog( LogPath, "Finished finding SQL Server instances\r\n" );

BackupAllDatabases( ref servers );

WriteLog( LogPath, $"Finished all database backups" );
*/
#endregion Back Up All User Databases on All SQL Server Instances

#region Back up all directories in DbSet DirectoriesToBackup

List<DirectoryToBackup> backupList = ReadBackupList( /*applicationDirectory, "FasterBackup.csv"*/ );
BackupDirectories( ref backupList, LogPath );

#endregion Back up all directories in DbSet DirectoriesToBackup

//var timeTaken = DateTime.UtcNow - startTimeUtc;
//string timeTakenString = timeTaken.Hours > 0 ? $"{timeTaken.Hours} hours, " : "" + $"{timeTaken.Minutes} minutes and {timeTaken.Seconds} seconds";
//WriteLog( LogPath, $"Backups Completed in {timeTakenString}." ); // .{timeTaken.Milliseconds.ToString( "D3" )}
