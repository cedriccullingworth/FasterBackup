// This is only for backing up non-binary folders, i.e. executables and related files are deliberately excluded
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

using SBS.Utilities;

DateTime startTimeUtc = DateTime.UtcNow;

// Expected args: <Source folder> <Target folder> <Log file path>
if ( args.Length == 3 )
{
    Console.WriteLine( "RocoCopyBackup is running..." );
    string sourceArg = args[ 0 ];
    string targetArg = args[ 1 ];
    string logFileArg = args[ 2 ];
    Logger.LogPath = logFileArg;
    RenameExistingLog( );

    List<DirectoryToBackup> directories = GetDirectories( sourceArg, targetArg );
    DoRoboCopy( sourceArg, targetArg, true );
    // Consider running this per main folder to give more control when run manually? See /LEV:n :: only copy the top n LEVels of the source directory tree. Then no /E switch for the header folder
    foreach ( var mainDirectory in directories )
    {
        DoRoboCopy( mainDirectory.sourcePath, mainDirectory.destinationPath );
    }

    return;
}
else // Help if no arguments were provided
{
    Console.WriteLine( "RoboCopyBackup.exe <Source folder> <Target folder> <Log file path>" );
    Console.WriteLine( "e.g.    RoboCopyBackup.exe \"D:\\Projects\" \"E:\\Projects (Backup)\" \"C:\\Program Files\\SyncToy 2.1\\Projects.log\"" );
    Console.ReadLine( );
}

return;


// Local functions

List<DirectoryToBackup> GetDirectories( string sourceRoot, string destinationRoot )
{
    List<DirectoryToBackup> directoryList = new List<DirectoryToBackup>( );
//    DirectoryInfo diSourceRoot = new DirectoryInfo( sourceRoot );
//    DirectoryInfo diDestinationRoot = new DirectoryInfo( destinationRoot );
    foreach ( string directory in Directory.GetDirectories( sourceRoot, "*", SearchOption.TopDirectoryOnly ) )
    {
        string sourcePath = directory;
        string destinationPath = destinationRoot + directory[ directory.LastIndexOf( "\\" ).. ];
        directoryList.Add( new DirectoryToBackup( sourcePath, destinationPath ) );
    }

    return directoryList;
}


bool DoRoboCopy( string source, string destination, bool sourceContentsOnly = false )
{
    try
    {
        List<string> roboCopyArguments =
            [
                $"\"{source}\"",
                $"\"{destination}\"",
                sourceContentsOnly ? "" : "/E",   // copy subdirectories, including Empty ones
                "/B",           // copy files in Backup mode
                "/COMPRESS",    // Request network compression during file transfer, if applicable
                "/COPY:DAT",    // D=Data, A=Attributes, T=Timestamps
                $"/LOG+:\"{Logger.LogPath}\"",  // Output status to LOG file // Any existing log file is renamed above
                // "/MT:8",     // Do multi-threaded copies with 8 threads // There was no significant benefit from using this
                "/NDL",         // Don't log details of individual directories
                // "/NFL",      // Don't log details of individual files
                "/NP",          // Don't display percentage copied
                "/R:1",         // Retry once only
                "/XD bin obj packages", // Exclude bin and obj directories // Consider adding "packages"
                $"/XF {Logger.LogPath} synctoy*", // Don't copy the log file if its in the path being copied
                "/XO",          // EXclude Older
                "/XX",          // Trying to prevent the “extra file” message from being logged
            ];

        using ( Process process = new Process( ) )
        {
            process.StartInfo.FileName = "robocopy.exe";
            process.StartInfo.Arguments = string.Join( " ", roboCopyArguments ); // $"/E /B /R:1 /XO {source} {destination} /LOG+:{Logger.LogPath} /NFL";
            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardError = false;
            process.StartInfo.RedirectStandardInput = false;
            process.StartInfo.RedirectStandardOutput = false;
            process.Start( );
            process.WaitForExit( );
        }

        var timeTaken = DateTime.UtcNow - startTimeUtc;
        string timeTakenString = timeTaken.Hours > 0 ? $"{ timeTaken.Hours } hours, " : "" + $"{timeTaken.Minutes} minutes and {timeTaken.Seconds} seconds";
        Logger.Log( "RoboCopyBackup", $"Run took {timeTakenString}." ); // .{timeTaken.Milliseconds.ToString( "D3" )}

        return true;
    }
    catch ( Exception ex )
    {
        string errorDetails = StringUtilities.ExceptionMessage( "", ex );
        Logger.Log( $"DoRoboCopy Failed: {source}", errorDetails );
    }

    return false;
}

static void RenameExistingLog( )
{
    // Rename any existing log file
    if ( File.Exists( Logger.LogPath ) )
    {
        FileSystemInfo fsi = new FileInfo( Logger.LogPath );
        string newName = Logger.LogPath.Replace( ".log", $"_{fsi.LastWriteTimeUtc.ToString( "yyyyMMddTHHmmss" )}.log" );
        try
        {
            File.Move( Logger.LogPath, newName );
        }
        catch { }
    }
}

record DirectoryToBackup( string sourcePath, string destinationPath );
