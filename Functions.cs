using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using System.IO;
using System.Linq;
using System.ServiceProcess;

using RoboCopyBackup.Models;

// using SBS.Utilities;

namespace RoboCopyBackup;

internal static class Functions
{
    internal static string ApplicationDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

    internal static List<DirectoryToBackup> GetDirectories( string sourceRoot, string destinationRoot )
    {
        List<DirectoryToBackup> directoryList = new List<DirectoryToBackup>( );
        //    DirectoryInfo diSourceRoot = new DirectoryInfo( sourceRoot );
        //    DirectoryInfo diDestinationRoot = new DirectoryInfo( destinationRoot );
        foreach ( string directory in Directory.GetDirectories( sourceRoot.Replace("\"", ""), "*", SearchOption.TopDirectoryOnly ) )
        {
            string sourcePath = directory;
            string destinationPath = destinationRoot + directory[ directory.LastIndexOf( "\\" ).. ];
            bool stopMSSQL = false;
            directoryList.Add( new DirectoryToBackup( sourcePath, destinationPath, stopMSSQL ) );
        }

        return directoryList;
    }

    // Change to async? e.g. https://writeasync.net/?p=1141
    internal static bool DoRoboCopy( string logPath, string source, string destination, bool sourceContentsOnly = false )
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
                $"/LOG+:\"{logPath}\"",  // Output status to LOG file // Any existing log file is renamed above
                "/MT:4",     // Do multi-threaded copies with 8 threads // There was no significant benefit from using this
                "/NDL",         // Don't log details of individual directories
                // "/NFL",      // Don't log details of individual files
                "/NP",          // Don't display percentage copied
                "/R:1",         // Retry once only
                "/XD bin obj packages", // Exclude bin and obj directories // Consider adding "packages"
                $"/XF {logPath} synctoy* *.vsidx *.log", // Don't copy the log file if its in the path being copied // Simply excluded all log files - effective with the next release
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

            return true;
        }
        catch ( Exception ex )
        {
            //string errorDetails = StringUtilities.ExceptionMessage( "", ex );
            //Logger.Log( $"DoRoboCopy Failed: {source}", errorDetails );
            string errorDetails = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            WriteLog( logPath, errorDetails );
        }

        return false;
    }

    //internal static void RenameExistingLog( )
    //{
    //    // Rename any existing log file
    //    if ( File.Exists( Logger.LogPath ) )
    //    {
    //        FileSystemInfo fsi = new FileInfo( Logger.LogPath );
    //        string newName = Logger.LogPath.Replace( ".log", $"_{fsi.LastWriteTimeUtc.ToString( "yyyyMMddTHHmmss" )}.log" );
    //        try
    //        {
    //            File.Move( Logger.LogPath, newName );
    //        }
    //        catch { }
    //    }
    //}

    internal static List<DirectoryToBackup> ReadBackupList(/* string applicationDirectory, string fileName */)
    {
        using ( DatabaseContext dbContext = new DatabaseContext( ) )
        {
            return dbContext.DirectoriesToBackup
                   .ToList( );
        }
        //return File.ReadAllLines( Path.Combine( applicationDirectory, fileName ) )
        //           .Select( s => s.Split( ',' ) )
        //           .Select( t => new DirectoryToBackup( t[ 0 ].Replace("\"", ""), t[ 1 ].Replace( "\"", "" ), t.Length > 2 ? Convert.ToBoolean( t[ 2 ] ) : false, t.Length > 3 ? Convert.ToInt16( t[ 3 ] ) : null ) )
        //           .ToList( );
    }

    internal static bool IsServiceRunning( string serviceName )
    {
        ServiceController service = new ServiceController( serviceName );
        try
        {
            return service.Status == ServiceControllerStatus.Running;
        }
        catch
        {
            return false;
        }
    }

    internal static void StopService( string serviceName, string logPath, int timeoutMilliseconds = 10 * 1000 )
    {
        ServiceController service = new ServiceController( serviceName );
        
        try
        {
            if ( service.Status == ServiceControllerStatus.Stopped )
            {
                WriteLog( logPath, $"{serviceName} service is already stopped." );
                return;
            }

            TimeSpan timeout = TimeSpan.FromMilliseconds( timeoutMilliseconds );

            service.Stop( );
            service.WaitForStatus( ServiceControllerStatus.Stopped, timeout );

            WriteLog( logPath, $"{serviceName} service stopped successfully." );
        }
        catch ( Exception ex )
        {
            WriteLog( logPath, $"Error stopping service: {ex.Message}" );
        }
    }

    internal static void StartService( string serviceName, string logPath, int timeoutMilliseconds = 10 * 1000 )
    {
        ServiceController service = new ServiceController( serviceName );
        try
        {
            if ( service.Status == ServiceControllerStatus.Running )
            {
                WriteLog( logPath, $"{serviceName} service is already running." );
                return;
            }

            TimeSpan timeout = TimeSpan.FromMilliseconds( timeoutMilliseconds );

            service.Start( );
            service.WaitForStatus( ServiceControllerStatus.Running, timeout );

            WriteLog( logPath, $"{serviceName} service started successfully." );
        }
        catch ( Exception ex )
        {
            WriteLog( logPath, $"Error starting service: {ex.Message}" );
        }
    }

    internal static void DeleteOldLogFiles( DateTime oldestDateToKeep )
    {
        FileInfo[] logFilesToDelete = new DirectoryInfo( ApplicationDirectory )
                                            .GetFiles( "*.log" )
                                            .Where( w => w.LastWriteTimeUtc < oldestDateToKeep )
                                            .ToArray( );
        foreach ( FileInfo file in logFilesToDelete )
            file.Delete( );
    }

    internal static void ArchiveExistingFile( string fileName )
    {
        string renamedFileName = fileName.Replace( ".log", $"_{DateTime.UtcNow.ToString( "yyyyMMddTHHmmss" )}.log" );
        File.Move( fileName, renamedFileName );
    }

    internal static string GetLogFilePath( DirectoryToBackup directory )
    {
        string logPath = ApplicationDirectory + directory.SourcePath[ directory.SourcePath.LastIndexOf( '\\' ).. ];
        if ( logPath.EndsWith( "\"" ) )
            logPath = logPath[ ..( logPath.Length - 1 ) ];
        logPath += ".log";
        return logPath;
    }

    internal static string GetLogFilePath( string sourcePath )
    {
        string logPath = ApplicationDirectory + sourcePath[ sourcePath.LastIndexOf( '\\' ).. ];
        if ( logPath.EndsWith( "\"" ) )
            logPath = logPath[ ..( logPath.Length - 1 ) ];
        logPath += ".log";
        return logPath;
    }

    //internal record DirectoryToBackup( string sourcePath, string destinationPath, bool StopSqlServer = false, int? dayOfWeek = null );

    internal static string GetSetting( string name )
    {
        using ( DatabaseContext dbContext = new DatabaseContext( ) )
        {
            if ( dbContext.Settings.Any( f => f.Name == name ) )
            {
                return dbContext.Settings
                                .First( f => f.Name == name )
                                .Value;
            }
        }

        return "";
    }

    internal static void WriteLog( string logPath, string message )
    {
        for ( int i = 0; i < 3; i++ )
        {
            try
            {
                using ( StreamWriter writer = new StreamWriter( logPath, true ) )
                {
                    writer.WriteLine( message );
                    writer.Close( );
                }

                break; // Exit the loop if successful
            }
            catch
            {
                System.Threading.Thread.Sleep( 1000 ); // Wait a second...
                continue;
            }
        }
    }

    //private static string ApplicationDirectory( )
    //{
    //    return AppDomain.CurrentDomain.BaseDirectory;
    //}

    //internal static string ConnectionString
    //{
    //    get
    //    {
    //        var builder = new ConfigurationBuilder();
    //        builder.AddJsonFile(Path.Combine(ApplicationDirectory(), "appsettings.json"), optional: true, reloadOnChange: true);
    //        IConfigurationRoot configuration = builder.Build();
    //        // Replace "ConnectionStrings:DefaultConnection" with your actual connection string key
    //        return configuration.GetConnectionString( "DefaultConnection" ) ?? string.Empty;
    //        //return configuration.GetSection("ConnectionStrings:DefaultConnection").Value;
    //    }
    //}
}
