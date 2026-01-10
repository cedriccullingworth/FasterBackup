// This is only for backing up non-binary folders, i.e. executables and related files are deliberately excluded
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

using RoboCopyBackup.Models;

// using SBS.Utilities;

using static RoboCopyBackup.Functions;

DateTime startTimeUtc = DateTime.UtcNow;

ApplicationDirectory = GetSetting( "ApplicationDirectory" ); // "D:\\Projects\\RoboCopyBackup\\Production";
List <DirectoryToBackup> backupList = ReadBackupList( /*applicationDirectory, "RoboCopyBackupList.csv"*/ );
DateTime oldestDateToKeep = DateTime.Today.AddDays( -1 ); // 24 hours before midnight last night

Console.WriteLine( "RocoCopyBackup is running..." );
// Delete older log files
DeleteOldLogFiles( oldestDateToKeep );

// Later...keep everything in a LocalDb
foreach ( DirectoryToBackup directory in backupList )
{
    startTimeUtc = DateTime.UtcNow;
    string logPath = GetLogFilePath( directory );
    DateTime lastRun = File.GetCreationTimeUtc( logPath ).Date;
    // Logger.LogPath = logPath;

    if ( File.Exists( logPath ) )
    {
        // Rename existing log file
        ArchiveExistingFile( logPath );
    }

    // If DayOfWeek has been set for the entry, only run if its that day or hasn't run for more than a week
    if ( directory.DayOfWeek > 0 )
    {
        if ( ( (int)DateTime.Today.DayOfWeek ) != ( (int)directory.DayOfWeek ) && ( DateTime.Today - lastRun ).TotalDays < 7 )
        {
            WriteLog( logPath, $"Skipping backup from \"{directory.SourcePath}\" to \"{directory.DestinationPath}\" as it is scheduled to run on {(DayOfWeek)directory.DayOfWeek}s and was last run on {lastRun.DayOfWeek} {lastRun.ToString( "dd MMM" )}." );
            continue;
        }
    }

    if ( directory.StopSqlServer )
    {
        WriteLog( logPath, $"Stopping SQL Server service prior to backup of \"{directory.SourcePath}\" to \"{directory.DestinationPath}\"." );
        StopService( "MSSQLSERVER", logPath );
    }

    DoRoboCopy( logPath, directory.SourcePath, directory.DestinationPath, true );
    List<DirectoryToBackup> directories = GetDirectories( directory.SourcePath, directory.DestinationPath );
    foreach ( var mainDirectory in directories )
    {
        DoRoboCopy( logPath, mainDirectory.SourcePath, mainDirectory.DestinationPath );
    }

    var timeTaken = DateTime.UtcNow - startTimeUtc;
    string timeTakenString = timeTaken.Hours > 0 ? $"{timeTaken.Hours} hours, " : "" + $"{timeTaken.Minutes} minutes and {timeTaken.Seconds} seconds";
    WriteLog( logPath, $"Run took {timeTakenString}." ); // .{timeTaken.Milliseconds.ToString( "D3" )}
    if ( directory.StopSqlServer && !IsServiceRunning( "MSSQLSERVER" ) )
    {
        WriteLog( logPath, $"Starting SQL Server service." );
        StartService( "MSSQLSERVER", logPath );
    }
}
