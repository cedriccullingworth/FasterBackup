using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;

using FasterBackup.Data;
using FasterBackup.Models;

using Microsoft.Data.Sql;
using Microsoft.Data.SqlClient;

namespace FasterBackup;

internal static class Functions
{
    /* DayOfWeek values expand on System.IO's DayOfWeek:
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

    #region Properties

    internal static string ApplicationDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

    internal static string DatabaseBackupDirectory { get; set; } = "";

    internal static int LogFileDaysToKeep { get; set; } = 7;

    internal static string LogFileDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

    internal static List<WindowsUser> ServiceAccounts { get; set; } = [];

    internal static string LogPath { get; set; } = $"{LogFileDirectory}\\Databases.log"; // Log file for database backups;

    private static readonly string[] _doNotBackupList = [ "master", "tempdb", "msdb", "model" ];

    #endregion Properties

    #region Methods

    internal static void ArchiveExistingLogFile( string fileName )
    {
        if ( File.Exists( fileName ) )
        {
            string renamedFileName = fileName.Replace( ".log", $"_{DateTime.UtcNow:yyyyMMddTHHmmss}.log" );
            File.Move( fileName, renamedFileName, true );
        }
    }

    internal static void ArchiveExistingLogFiles( )
    {
        DirectoryInfo logDirectory = new DirectoryInfo( LogFileDirectory );

        // All of this to exclude previously archived files!
        FileInfo[] logFiles = logDirectory.GetFiles( "*.log" )
                                          .Where( w => w.Name.Length < 15
                                                            || !IsNumeric( w.Name[ ( w.Name.IndexOf( ".log" ) - 15 ).. ].Replace( ".log", "" ).Replace( "T", "" ) ) )
                                          .ToArray( );
        foreach ( FileInfo logFile in logFiles )
        {
            string renamedFileName = logFile.FullName.Replace( ".log", $"_{DateTime.UtcNow:yyyyMMddTHHmmss}.log" );
            File.Move( logFile.FullName, renamedFileName, true );
        }
    }

    internal static bool BackupAllDatabases( SqlServerInstance instance, string serverIdentifier )
    {
        bool succeeded = false;
        //		string serverIdentifier = "";
        int lifeTimeDays = Convert.ToInt32( GetSetting( "DbBackupLifeDays" ) ?? "30" );
        DateTime startTimeUtc = DateTime.UtcNow;
        string connectionString = $"Server={serverIdentifier};Integrated Security=true;TrustServerCertificate=True;";
        List<string> databases = ListUserDatabaseNames( connectionString );
        if ( databases.Count < 1 )
        {
            WriteLog( LogPath, $"No user databases were found on instance \"{serverIdentifier}\". Nothing to back up.\r\n" );
            return true;
        }

        NameLogFileForInstance( instance );

        using ( SqlConnection connection = new SqlConnection( connectionString ) )
        {
            foreach ( string database in databases )
            {
                string message = string.Empty;
                WriteLog( LogPath, $"{serverIdentifier} {database}: SQL Server Backup started" );

                // Actual backup logic is in BackupDatabase
                BackupDatabase( connection, serverIdentifier, database, lifeTimeDays, ref message );
                if ( !string.IsNullOrEmpty( message ) )
                    WriteLog( LogPath, message );
            }

            succeeded = true;
            connection.Close( );
            LogPath = $"{LogFileDirectory}\\Databases.log"; // Log file for database backups
            LogElapsedTime( LogPath, startTimeUtc, serverIdentifier );
        }

        return succeeded;
    }

    internal static bool BackupDatabase( SqlConnection connection, string serverIdentifier, string databaseName, int lifeTimeDays, ref string error )
    {
        try
        {
            if ( connection.State != ConnectionState.Open )
                connection.Open( );

            string backupFilePath = $"{DatabaseBackupDirectory}\\{serverIdentifier.Replace( '\\', '-' )} {databaseName}.bak";
            if ( serverIdentifier.StartsWith( "(LocalDB)" ) )
                backupFilePath = $"{DatabaseBackupDirectory}\\{serverIdentifier.Replace( "\\", "" )} {databaseName}.bak";
            string backupCommand = $"use master;\r\n";
            backupCommand += $"BACKUP DATABASE [{databaseName}] TO  DISK = N'{backupFilePath}' ";
            backupCommand += $"WITH  DESCRIPTION = N'{databaseName} scheduled database backup',  ";
            backupCommand += $"RETAINDAYS = {lifeTimeDays}, NOFORMAT, ";

            if ( File.Exists( $"{backupFilePath}" ) )
                backupCommand += $"NOINIT, ";
            else
                backupCommand += $"INIT, ";

            backupCommand += $"NAME = N'{databaseName} Full Backup {DateTime.Today:yyyy-MM-dd}', SKIP, NOREWIND, NOUNLOAD, ";

            if ( serverIdentifier.ToLower( ).Contains( "(localdb)" ) )
                backupCommand += "STATS = 10"; // SQLLocalDB does not support compression
            else
                backupCommand += "COMPRESSION,  STATS = 10";

            string verifyCommand = "DECLARE @backupSetId as int\r\n";
            verifyCommand += $"SELECT @backupSetId = position FROM msdb..backupset WHERE database_name=N'{databaseName}' AND backup_set_id=(SELECT MAX(backup_set_id) FROM msdb..backupset WHERE database_name=N'{databaseName}' )\r\n";
            verifyCommand += $"IF @backupSetId IS NULL BEGIN RAISERROR(N'Verify failed. Backup information for database ''{databaseName}'' not found.', 16, 1) end\r\n";
            verifyCommand += $"RESTORE VERIFYONLY FROM  DISK = N'{backupFilePath}' WITH  FILE = @backupSetId,  NOUNLOAD,  NOREWIND;";

            using ( SqlCommand command = new SqlCommand( backupCommand, connection ) )
            {
                command.CommandTimeout = 600; // Allow up to 10 minutes
                int result = command.ExecuteNonQuery( );
                if ( result < 0 )
                {
                    WriteLog( LogPath, $"{databaseName}: SQL Server Backup succeeded" );
                    // Backup succeeded, now verify
                    command.CommandText = verifyCommand;
                    result = command.ExecuteNonQuery( );
                    if ( result < 0 )
                    {
                        WriteLog( LogPath, $"{databaseName}: SQL Server Backup Verification succeeded\r\n" );
                        connection.Close( );
                        // Verify succeeded
                        return true;
                    }
                    else
                        WriteLog( LogPath, $"{databaseName}: SQL Server Backup Verification FAILED\r\n" );
                }
                else
                    WriteLog( LogPath, $"{databaseName}: SQL Server Backup FAILED\r\n" );
            }

            connection.Close( );
        }
        catch ( Exception ex )
        {
            string errorDetails = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            WriteLog( LogPath, $"{databaseName}: SQL Server Backup FAILED with error: {errorDetails}\r\n" );
        }

        return false;
    }

    internal static void BackupDirectories( ref List<DirectoryToBackup> backupList, string LogPath )
    {
        foreach ( DirectoryToBackup directoryToBackup in backupList )
        {
            LogPath = GetLogFilePath( directoryToBackup );
            //DateTime lastRun = File.GetCreationTimeUtc( LogPath ).Date; // Working with only the date portion, returns 1601-01-01 00:00:00 if file doesn't exist
            DateTime lastRun = GetDateTimeFromSqliteDateString( directoryToBackup.LastTimeCompleted );
            ArchiveExistingLogFile( LogPath );

            bool bothAvailable = directoryToBackup.SourcePath.StartsWith( @"\\" ) || directoryToBackup.DestinationPath.StartsWith( @"\\" )
                ? ConfirmAvailabilityOfSourceAndDestination( directoryToBackup )
                : EnsureDirectoryExists( directoryToBackup.DestinationPath ) && ConfirmAvailabilityOfSourceAndDestination( directoryToBackup );
            // If either source or destination directory doesn't exist, log and skip
            if ( !bothAvailable )
            {
                WriteLog( LogPath, $"BackupDirectories: Source or Destination directory not found from \"{directoryToBackup.SourcePath}\" to \"{directoryToBackup.DestinationPath}\"" );
                continue;
            }

            // If DayOfWeek has been set for the entry, only run if its that day or hasn't run for more than a week
            // 0=Sunday to 6=Saturday, 7 = Weekdays (Monday to Friday), 8 = Weekends( Saturday and Sunday ), 9 = Every day, otherwise standard DayOfWeek values
            int[] weekDays = [ 1, 2, 3, 4, 5 ]; // Monday to Friday
            int[] weekEnds = [ 6, 0 ]; // Saturday and Sunday
            int[] everyDay = [ 0, 1, 2, 3, 4, 5, 6 ]; // Every day
            int[] daysToSkip = directoryToBackup.DayOfWeek switch
            {
                7 => weekEnds, // Weekdays
                8 => weekDays, // Weekends
                9 => [], // Every day
                _ => everyDay.Where( w => w != directoryToBackup.DayOfWeek ).ToArray( ), // Specific day
            };

            // Log the fact that we're backing up this directory because it doesn't have a current backup, not because of the day of week
            if ( ( DateTime.Today - lastRun ).TotalDays > 7 )
                WriteLog( LogPath, $"{directoryToBackup.SourcePath} will be backed up because no current backup log was found" );
            else if ( daysToSkip.Contains( (int)DateTime.Today.DayOfWeek ) && ( DateTime.Today - lastRun ).TotalDays < 7 )
            {
                WriteLog( LogPath, $"Skipping backup from \"{directoryToBackup.SourcePath}\" to \"{directoryToBackup.DestinationPath}\" as it is only scheduled to run on {(DayOfWeek)directoryToBackup.DayOfWeek}s" + ( ( lastRun.Year >= DateTime.Now.Year - 1 ) ? $" and was last run on {lastRun.DayOfWeek} {lastRun:m}." : "" ) );
                continue;
            }

            //EnsureDirectoryExists( directory.DestinationPath );
            if ( !BackupDirectory( directoryToBackup ) )
                WriteLog( LogPath, $"BackupDirectories: Directory backup failed from \"{directoryToBackup.SourcePath}\" to \"{directoryToBackup.DestinationPath}\"" );
        }
    }

    private static bool BackupDirectory( DirectoryToBackup directoryToBackup )
    {
        string LogPath = GetLogFilePath( directoryToBackup );
        DateTime startTimeUtc = DateTime.UtcNow;
        UpdateRunStartTime( directoryToBackup );
        WriteLog( LogPath, $"Backing up \"{directoryToBackup.SourcePath}\" to \"{directoryToBackup.DestinationPath}\"" );

        try
        {
            DoRoboCopy( LogPath, directoryToBackup.SourcePath, directoryToBackup.DestinationPath, true );

            List<DirectoryToBackup> directories = GetSubdirectories( directoryToBackup.SourcePath, directoryToBackup.DestinationPath );

            foreach ( var mainDirectory in directories )
            {
                DoRoboCopy( LogPath, mainDirectory.SourcePath, mainDirectory.DestinationPath );
            }

            WriteLog( LogPath, $"Backup of from \"{directoryToBackup.SourcePath}\" to \"{directoryToBackup.DestinationPath}\" completed successfully" );
            LogElapsedTime( LogPath, startTimeUtc );

            UpdateRunCompletionTime( directoryToBackup );
        }
        catch ( Exception ex )
        {
            string errorDetails = "DoDirectoryBackups: " + ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            WriteLog( LogPath, errorDetails );
            WriteLog( LogPath, $"Backup FAILED from \"{directoryToBackup.SourcePath}\" to \"{directoryToBackup.DestinationPath}\"" );
            File.Move( LogPath, LogPath.Replace( ".log", " - FAILED.log" ), true );
            return false;
        }

        return true;
    }

    internal static void BackupSqlServerInstances( ref List<SqlServerInstance> sqlServers )
    {
        /* sqlServers Example:
         * MSSQLSERVER,"SQL Server (MSSQLSERVER)",SBSNB2,"",False           // Default instance (Instance name is empty)
         * MSSQL$MSSQL2025,"SQL Server (MSSQL2025)",SBSNB2,MSSQL2025,False  // Named instance MSSQL2025
         * "","",(LocalDB),MSSQLLocalDB,False                               // LocalDB with default name
         * "","",(LocalDB),ProjectModels,False                              // LocalDB with other name
		 */
        string messages = EnsureDirectoryExists( ref sqlServers, !string.IsNullOrEmpty( DatabaseBackupDirectory ) ? DatabaseBackupDirectory : "D:\\SQLDumps" );
        if ( !string.IsNullOrEmpty( messages ) )
            WriteLog( LogPath, messages );

        foreach ( SqlServerInstance sqlServer in sqlServers )
        {
            LogPath = $"{LogFileDirectory}\\Databases.log"; // Log file for database backups
            string serverIdentifier = "";

            if ( string.IsNullOrEmpty( sqlServer.InstanceName ) )
            {
                // Default instance
                serverIdentifier = sqlServer.ServerName;
            }
            else
            {
                serverIdentifier = $"{sqlServer.ServerName}\\{sqlServer.InstanceName}";
            }

            if ( CanConnect( serverIdentifier ) )
            {
                if ( string.IsNullOrEmpty( sqlServer.InstanceName ) )
                    WriteLog( LogPath, $"SQL Server Backup of user databases on the {sqlServer.ServerName} default instance is starting" );
                else
                    WriteLog( LogPath, $"SQL Server Backup of user databases on the {sqlServer.ServerName}\\{sqlServer.InstanceName} instance is starting" );

                if ( !BackupAllDatabases( sqlServer, serverIdentifier ) )
                {
                    WriteLog( LogPath, $"BackupAllDatabases: A SQL Server backup failed for SQL Server instance: {sqlServer.ServerName}\\{sqlServer.InstanceName}" );
                    File.Move( LogPath, LogPath.Replace( ".log", " - FAILED.log" ), true );
                }
            }
            else
                WriteLog( LogPath, $"Cannot connect to SQL Server instance: {serverIdentifier}. Skipping database backup." );
        }
    }

    internal static bool CanConnect( string serverIdentifier )
    {
        try
        {
            using SqlConnection connection = new SqlConnection( $"Server={serverIdentifier};Integrated Security=true;Connection Timeout=5;TrustServerCertificate=True;" );
            connection.Open( );
            connection.Close( );
            connection.Dispose( );
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool ConfirmAvailabilityOfSourceAndDestination( DirectoryToBackup directoryPair )
    {
        return Directory.Exists( directoryPair.SourcePath ) && Directory.Exists( directoryPair.DestinationPath );
    }

    internal static bool ConfirmSqlLocalDbAvailability( out string sqlLocalDBFullName )
    {
        // First look in %ProgramFiles%\Microsoft SQL Server
        string sqlServerMain = Environment.GetFolderPath( Environment.SpecialFolder.ProgramFiles ) + "\\Microsoft SQL Server";
        bool result = FindSqlLocalDBExecutable( out sqlLocalDBFullName, sqlServerMain );

        if ( !result || string.IsNullOrEmpty( sqlLocalDBFullName ) )
        {
            // If not found, look in %ProgramFiles(x86)%\Microsoft SQL Server
            // Not tested - I only use 64-bit installations
            sqlServerMain = Environment.GetFolderPath( Environment.SpecialFolder.ProgramFilesX86 ) + "\\Microsoft SQL Server";
            result = FindSqlLocalDBExecutable( out sqlLocalDBFullName, sqlServerMain );
        }

        return result;
    }

    // oldestDateToKeep is calculated using the setting "LogFileDaysToKeep" in table Settings
    internal static void DeleteOldLogFiles( DateTime oldestDateToKeep )
    {
        FileInfo[] logFilesToDelete = new DirectoryInfo( LogFileDirectory )
                                            .GetFiles( "*.log" )
                                            .Where( w => w.LastWriteTimeUtc < oldestDateToKeep )
                                            .ToArray( );
        foreach ( FileInfo file in logFilesToDelete )
            file.Delete( );
    }

    // TODO: Change to async? e.g. https://writeasync.net/?p=1141
    internal static bool DoRoboCopy( string LogPath, string source, string destination, bool sourceContentsOnly = false )
    {
        EnsureDirectoryExists( destination );

        try
        {
            List<string> roboCopyArguments = DoRoboCopyArguments( LogPath, source, destination, sourceContentsOnly );

            using Process process = new Process( );
            process.StartInfo.FileName = "robocopy.exe";
            process.StartInfo.Arguments = string.Join( " ", roboCopyArguments ); // $"/E /B /R:1 /XO {source} {destination} /LOG+:{Logger.LogPath} /NFL";
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.RedirectStandardError = false;
            process.StartInfo.RedirectStandardInput = false;
            process.StartInfo.RedirectStandardOutput = false;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            process.Start( );
            process.WaitForExit( );

            return true;
        }
        catch ( Exception ex )
        {
            //string errorDetails = StringUtilities.ExceptionMessage( "", ex );
            //Logger.Log( $"DoRoboCopy Failed: {source}", errorDetails );
            string errorDetails = "DoRoboCopy: " + ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            WriteLog( LogPath, errorDetails );
            WriteLog( LogPath, $"Backup FAILED from \"{source}\" to \"{destination}\"" );
        }

        return false;
    }

    private static List<string> DoRoboCopyArguments( string LogPath, string source, string destination, bool sourceContentsOnly )
    {
        List<string> roboCopyArguments =
            [
                $"\"{source}\"",
                $"\"{destination}\"",
                sourceContentsOnly ? "" : "/E",   // copy subdirectories, including Empty ones
                "/B",           // copy files in Backup mode
                "/COMPRESS",    // Request network compression during file transfer, if applicable
                "/COPY:DAT",    // D=Data, A=Attributes, T=Timestamps
                $"/LOG+:\"{LogPath}\"",  // Output status to LOG file // Any existing log file is renamed above
                "/MT:4",		// Do multi-threaded copies with 4 threads // There were no significant benefit from increasing this
                "/NDL",         // Don't log details of individual directories
                // "/NFL",      // Don't log details of individual files
                "/NP",          // Don't display percentage copied
                "/R:1",         // Retry once only
                //"/W:30        // Wait time between retries, using default setting
                $"/XD {LogFileDirectory} bin obj packages", // Exclude bin, obj and packages directories
                $"/XF synctoy* *.vsidx *.log", // Don't copy any log files etc.
				// These didn't help to resolve "ERROR : You do not have the Backup and Restore Files user rights."
				//"/XJD",			// eXclude Junction Points for Directories
				//"/XJF",			// eXclude Junction Points for Files
                "/XO",          // EXclude Older
                "/XX",          // Trying to prevent the “extra file” message from being logged
            ];

        return roboCopyArguments;
    }

    // Creates the directory if it doesn't exist, and sets permissions for all SQL Server service accounts plus the current user
    internal static string EnsureDirectoryExists( ref List<SqlServerInstance> allInstances, string directory )
    {
        List<string> statusMessages = [];
        if ( !Directory.Exists( directory ) )
        {
            Directory.CreateDirectory( directory );
            // Take ownership of the new directory
            // "takeown /F D:\SQLDumps\FasterBackup /R /D Y"
            TakeOwnership( directory, out string takeOwnError );
            if ( takeOwnError != string.Empty )
                statusMessages.Add( $"TakeOwnership error: {takeOwnError}" );

            // Get the service account user name
            // "icacls \"D:\\SQLDumps\\FasterBackup\" /GRANT \"NT SERVICE\\MSSQLSERVER\":(OI)(CI)(F)"

            // Identify all accounts needing access for database dumps
            List<WindowsUser> serviceAccounts = allInstances.Select( s => s.ServiceAccount ).Distinct( ).ToList( );
            foreach ( WindowsUser account in serviceAccounts )
            {
                if ( !SetDirectoryPermissions( directory, account.Domain, account.UserName, out string setPermissionError1 ) )
                    statusMessages.Add( $"Failed to set permissions on {directory}: {setPermissionError1}" );
            }

            //string currentUser = IdentifyCurrentUser( out string WhoAmIError );
            //if ( currentUser.Contains( '\\' ) )
            //{
            //	if ( !SetDirectoryPermissions( backupDirectory, currentUser.Split( '\\', StringSplitOptions.RemoveEmptyEntries )[ 0 ], currentUser.Split( '\\', StringSplitOptions.RemoveEmptyEntries )[ 1 ], out string setPermissionError1 ) )
            //		statusMessages.Add( $"Failed to set permission on {backupDirectory}: {setPermissionError1}" );
            //}
            //else
            //{
            //	if ( !SetDirectoryPermissions( backupDirectory, Environment.MachineName, currentUser, out string setPermissionError2 ) )
            //		statusMessages.Add( $"Failed to set permission on {backupDirectory}: {setPermissionError2}" );
            //}
        }

        return string.Join( "\r\n", statusMessages );
    }

    // Creates the directory if it doesn't exist, and sets ownership and permissions for the current user
    internal static bool EnsureDirectoryExists( string directory )
    {
        List<string> statusMessages = [];
        string error = string.Empty;

        if ( !Directory.Exists( directory ) )
        {
            Directory.CreateDirectory( directory );
            // Take ownership of the new directory
            // "takeown /F D:\SQLDumps\FasterBackup /R /D Y"
            WindowsUser? account = ServiceAccounts.FirstOrDefault( f => f.Domain == Environment.MachineName );
            TakeOwnership( directory, out string takeOwnError );
            if ( takeOwnError != string.Empty )
                statusMessages.Add( $"TakeOwnership error: {takeOwnError}" );

            if ( account is null )
                account = new WindowsUser( Environment.MachineName, IdentifyCurrentUser( out error ) );

            if ( account is null )
            {
                WriteLog( LogPath, $"EnsureDirectoryExists: Could not identify account to set permissions on {directory}: {error}" );
                return false;
            }
            else
            {
                if ( !SetDirectoryPermissions( directory, account.Domain, account.UserName, out string setPermissionError1 ) )
                    WriteLog( LogPath, $"Failed to set permission on {directory}: {setPermissionError1}" );
                return false;
            }
        }

        return true;
    }

    // Find SqlLocalDb.exe
    private static bool FindSqlLocalDBExecutable( out string sqlLocalDBFullName, string sqlServerMain )
    {
        bool result = false;
        sqlLocalDBFullName = string.Empty;
        List<string> versionDirectories = [];
        if ( Directory.Exists( sqlServerMain ) )
        {
            DirectoryInfo sqlServerDirectory = new DirectoryInfo( sqlServerMain );
            try
            {
                sqlLocalDBFullName = sqlServerDirectory.GetDirectories( "binn", SearchOption.AllDirectories )
                                                    .Where( W => W.GetFiles( "SqlLocalDB.exe", SearchOption.AllDirectories ).Any( ) )
                                                    .Select( s => s.FullName ).Max( ) + "\\SqlLocalDB.exe";
                result = true;
            }
            catch { }
        }

        return result;
    }

    // The dateString MUST be formatted "YYYY-MM-DD HH:MM:SS.SSS" (Sqlite)
    // If dateString is null, return the date as one month before today
    internal static DateTime GetDateTimeFromSqliteDateString( string? dateString )
    {
        dateString = dateString is null || dateString == "NULL" ? DateTime.Today.AddMonths( -1 ).ToString( "yyyy-MM-dd HH:mm:ss.fff" ) : dateString;
        return DateTime.ParseExact( dateString, "yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture );
    }

    internal static string GetLogFilePath( DirectoryToBackup directory )
    {
        string remoteComputer = string.Empty;
        if ( directory.SourcePath.StartsWith( @"\\" ) )
            remoteComputer = "From" + directory.SourcePath[ 2..( directory.SourcePath[ 2.. ].IndexOf( @"\" ) + 2 ) ];
        if ( directory.DestinationPath.StartsWith( @"\\" ) )
            remoteComputer = "To" + directory.DestinationPath[ 2..( directory.DestinationPath[ 2.. ].IndexOf( @"\" ) + 2 ) ];
        return GetLogFilePath( directory.SourcePath, remoteComputer );
    }

    internal static string GetLogFilePath( string sourcePath, string remoteComputer = "" )
    {
        string LogPath = LogFileDirectory + sourcePath[ sourcePath.LastIndexOf( '\\' ).. ];
        if ( LogPath.EndsWith( "\"" ) )
            LogPath = LogPath[ ..( LogPath.Length - 1 ) ];
        LogPath += remoteComputer + ".log";
        return LogPath;
    }

    // Retrieve the account name under which a service is running
    internal static WindowsUser GetServiceAccount( string serviceName, out string error )
    {
        ManagementObjectSearcher theSearcher = new ManagementObjectSearcher( "SELECT * FROM Win32_Service where Name='" + serviceName + "'" );
        ManagementObjectCollection CollectionOfResults = theSearcher.Get( );
        error = string.Empty;
        string serviceAccount = IdentifyCurrentUser( out error );

        try
        {
            foreach ( ManagementObject CurrentObject in CollectionOfResults )
            {
                // Get the service account by splitting CurrentObject.Properties[ "StartName" ].Value into domain and username
                serviceAccount = CurrentObject.Properties[ "StartName" ].Value.ToString( ) ?? "";
            }
        }
        catch ( Exception ex )
        {
            error = "GetServiceAccount: " + ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
        }

        string[] strings = serviceAccount.Split( '\\', StringSplitOptions.RemoveEmptyEntries );
        return new WindowsUser( strings.Length > 1 ? strings[ 0 ] : Environment.MachineName, strings.Length > 1 ? strings[ 1 ] : strings[ 0 ] );
    }

    internal static string GetSetting( string name )
    {
        using DatabaseContext dbContext = new DatabaseContext( );
        return dbContext.Settings.Any( f => f.Name == name )
            ? dbContext.Settings
                            .First( f => f.Name == name )
                            .Value
            : "";
    }

    internal static List<DirectoryToBackup> GetSubdirectories( string sourceRoot, string destinationRoot )
    {
        List<DirectoryToBackup> directoryList = [];
        //    DirectoryInfo diSourceRoot = new DirectoryInfo( sourceRoot );
        //    DirectoryInfo diDestinationRoot = new DirectoryInfo( destinationRoot );
        foreach ( string directory in Directory.GetDirectories( sourceRoot.Replace( "\"", "" ), "*", SearchOption.TopDirectoryOnly ) )
        {
            string sourcePath = directory;
            string destinationPath = destinationRoot + directory[ directory.LastIndexOf( "\\" ).. ];
            directoryList.Add( new DirectoryToBackup( sourcePath, destinationPath ) );
        }

        return directoryList;
    }

    private static List<string> GetUserDatabases( SqlConnection connection, string[] doNotBackupList )
    {
        DataTable databases = connection.GetSchema( "Databases" );
        /*List<string> databaseNames =*/
        return databases.AsEnumerable( )
             .Select( r => r.Field<string>( "database_name" ) ?? "" )
             .Where( w => !doNotBackupList.Contains( w ) )
             .OrderBy( o => o )
             .ToList( );
        //foreach ( string databaseName in databaseNames )
        //{
        //	//string databaseName = database.Field<string>( "database_name" ) ?? "";
        //	if ( doNotBackupList.Contains( databaseName ) )
        //		databaseNames.Remove( databaseName );
        //}

        //return databaseNames;
    }

    // The string MUST be formatted "YYYY-MM-DD HH:MM:SS.SSS"
    internal static string GetUtcNowAsSqliteDateString( )
    {
        return DateTime.UtcNow.ToString( "yyyy-MM-dd HH:mm:ss.fff" );
    }

    internal static string IdentifyCurrentUser( out string error )
    {
        error = "";
        string user = "";
        try
        {
            using Process process = new Process( );
            process.StartInfo.FileName = "WhoAmI";
            process.StartInfo.Arguments = "";
            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardError = false;
            process.StartInfo.RedirectStandardInput = false;
            process.StartInfo.RedirectStandardOutput = true;
            process.Start( );
            var id = process.Id;
            process.WaitForExit( );
            using StreamReader reader = process.StandardOutput;
            string[] results = reader.ReadToEnd( ).Split( "\r\n", StringSplitOptions.RemoveEmptyEntries );
            user = results[ 0 ];
        }
        catch ( Exception ex )
        {
            string errorDetails = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            WriteLog( LogPath, errorDetails );
        }

        return user;
    }

    internal static WindowsUser IdentifyProcessUser( int processId, out string error )
    {
        error = "";
        WindowsUser user = new WindowsUser( "", "" );
        string loggedInUser = IdentifyCurrentUser( out error ), domain = Environment.MachineName, userName = "";
        if ( loggedInUser != string.Empty )
        {
            string[] parts = loggedInUser.Split( '\\', StringSplitOptions.RemoveEmptyEntries );
            if ( parts.Length == 2 )
            {
                domain = parts[ 0 ];
                userName = parts[ 1 ];
            }
            else
            {
                userName = parts[ 0 ];
            }
        }

        user = new WindowsUser( domain, userName ); // This is simple the default if identifying the actual process user fails

        try
        {
            // WMI query to get the process by ID
            string query = $"SELECT * FROM Win32_Process WHERE ProcessId = {processId}";
            using ManagementObjectSearcher searcher = new ManagementObjectSearcher( query );
            foreach ( ManagementObject process in searcher.Get( ) )
            {
                // Invoke the GetOwner method on the WMI process object
                ManagementBaseObject outParams = process.InvokeMethod( "GetOwner", null, null );

                // Extract domain and username from the result
                if ( outParams[ "Domain" ] is not null )
                    domain = outParams[ "Domain" ]!.ToString( )!;

                if ( outParams[ "User" ] is not null )
                    userName = outParams[ "User" ]!.ToString( )!;

                user = new WindowsUser( domain, userName );
                process.Dispose( ); // Clean up WMI object
            }
        }
        catch ( ManagementException ex )
        {
            error = $"IdentifyProcessUser: WMI Error: {ex.Message}";
        }
        catch ( Exception ex )
        {
            error = $"IdentifyProcessUser: Error: {ex.Message}";
        }

        return user;
    }

    internal static bool IsNumeric( string value )
    {
        return long.TryParse( value, out long number );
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

    internal static List<SqlServerInstance> ListLocalDBInstances( out string error )
    {
        List<SqlServerInstance> localDBs = [];
        string SqlLocalDBPath = string.Empty;
        error = string.Empty;

        if ( ConfirmSqlLocalDbAvailability( out SqlLocalDBPath ) )
        {
            try
            {
                // Run "SqlLocalDb i" to identify LocalDbs
                using Process process = new Process( );
                process.StartInfo.FileName = SqlLocalDBPath;
                process.StartInfo.Arguments = "i";
                process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.RedirectStandardError = false;
                process.StartInfo.RedirectStandardInput = false;
                process.StartInfo.RedirectStandardOutput = true;
                process.Start( );
                process.WaitForExit( );
                using StreamReader reader = process.StandardOutput;
                string[] results = reader.ReadToEnd( ).Split( "\r\n", StringSplitOptions.RemoveEmptyEntries );
                foreach ( string result in results )
                    localDBs.Add( new SqlServerInstance( "", "", "(LocalDB)", $"{result}", new WindowsUser( Environment.MachineName, IdentifyCurrentUser( out error ) ), false ) );
            }
            catch ( Exception ex )
            {
                string errorDetails = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
                WriteLog( LogFileDirectory + "SqlLocalDB.log", errorDetails );
            }
        }

        string currentUser = IdentifyCurrentUser( out error );
        WindowsUser currentAccount = currentUser.Contains( '\\' ) ? new WindowsUser( currentUser.Split( '\\', StringSplitOptions.RemoveEmptyEntries )[ 0 ], currentUser.Split( '\\', StringSplitOptions.RemoveEmptyEntries )[ 1 ] )
            : new WindowsUser( Environment.MachineName, currentUser );
        foreach ( SqlServerInstance instance in localDBs )
        {
            instance.ServiceAccount = currentAccount;
        }

        return localDBs;
    }

    internal static List<SqlServerInstance> ListSqlServerInstances( )
    {
        SqlDataSourceEnumerator instance = SqlDataSourceEnumerator.Instance;
        DataTable table = instance.GetDataSources( );
        string ServerName = Environment.MachineName;
        List<SqlDataSource> dataSources = [];

        foreach ( DataRow row in table.Rows )
        {
            //			Console.WriteLine( ServerName + "\\" + row[ "InstanceName" ].ToString( ) );
            dataSources.Add( new SqlDataSource( ServerName: row[ "ServerName" ].ToString( ) ?? "",
                                                InstanceName: row[ "InstanceName" ].ToString( ) ?? "",
                                                IsClustered: row[ "IsClustered" ].ToString( ) == "Yes",
                                                Version: row[ "Version" ].ToString( ) ?? "" ) );
        }

        List<SqlServerInstance> results = [];
        // Data Sources
        // "SqlDataSource { ServerName = SBSNB2, InstanceName = , IsClustered = False, Version = 16.0.1000.6 }"
        // "SqlDataSource { ServerName = SBSNB2, InstanceName = MSSQL2025, IsClustered = False, Version = 17.0.1000.7 }"

        //return results;
        // https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-services?view=sql-server-ver16
        // https://learn.microsoft.com/en-us/dotnet/api/system.serviceprocess.servicecontroller.getservices?view=net-9.0
        IEnumerable<ServiceController> services = ServiceController.GetServices( )
                                            .Where( service => service.ServiceName.StartsWith( "MSSQL$" ) || service.ServiceName.Equals( "MSSQLSERVER", StringComparison.OrdinalIgnoreCase ) );

        // Note that sourcing services from the ServiceController results means that only Sql Server instances running on the same computer as this application is running will be backed up (regardless of what SqlDataSourceEnumerator returned)
        foreach ( ServiceController service in services )
        {
            if ( service.ServiceName.StartsWith( "MSSQL$" ) || service.ServiceName.Equals( "MSSQLSERVER", StringComparison.OrdinalIgnoreCase ) )
            {
                SqlDataSource sqlDataSource = dataSources.First( f => f.ServerName == Environment.MachineName && ( ( f.InstanceName == "" && service.ServiceName == "MSSQLSERVER" ) || service.ServiceName.Replace( "MSSQL$", "" ) == f.InstanceName ) );
                results.Add( new SqlServerInstance( service.ServiceName, service.DisplayName, sqlDataSource.ServerName, sqlDataSource.InstanceName, GetServiceAccount( service.ServiceName, out string error ), sqlDataSource.IsClustered ) );
            }
        }

        ServiceAccounts = results.Select( s => s.ServiceAccount ).Distinct( ).ToList( );

        return results;
    }

    internal static List<string> ListUserDatabaseNames( string connectionString )
    {
        List<string> userDatabases = [];
        using ( SqlConnection connection = new SqlConnection( connectionString ) )
        {
            if ( connection.State != ConnectionState.Open )
                connection.Open( );

            // Get list of databases
            userDatabases = GetUserDatabases( connection, _doNotBackupList );
            connection.Close( );
        }

        return userDatabases;
    }

    private static void LogElapsedTime( string LogPath, DateTime startTimeUtc, string serverIdentifier = "" )
    {
        var timeTaken = DateTime.UtcNow - startTimeUtc;
        string timeTakenString = timeTaken.Hours > 0 ? $"{timeTaken.Hours} hours, " : "" + $"{timeTaken.Minutes} minutes and {timeTaken.Seconds} seconds";

        if ( serverIdentifier == "" ) // Only SQL Server backups provide a server identifier
            WriteLog( LogPath, $"Directory Backups Completed in {timeTakenString}.\r\n" ); // .{timeTaken.Milliseconds.ToString( "D3" )}
        else
            WriteLog( LogPath, $"SQL Server Backup of user databases on the {serverIdentifier} instance completed in {timeTakenString}.\r\n" ); // .{timeTaken.Milliseconds.ToString( "D3" )}
    }

    private static void NameLogFileForInstance( SqlServerInstance instance )
    {
        // If we have user databases, log progress in an instance-specific log file
        string instanceFileName = $"Databases {instance.ServerName}.log";
        if ( instance.InstanceName != "" )
            instanceFileName = $"Databases {instance.ServerName.Replace( "(", "" ).Replace( ")", "" )}({instance.InstanceName}).log"; // Log file for database backups

        WriteLog( LogPath, $"Individual database backup details will be logged in {instanceFileName}" );
        LogPath = $"{LogFileDirectory}\\{instanceFileName}";
    }

    internal static List<DirectoryToBackup> ReadDirectoriesToBackup( )
    {
        using DatabaseContext dbContext = new DatabaseContext( );
        return dbContext.DirectoriesToBackup
                .Where( w => w.Active == 1 )
                .OrderBy( o => o.Id )
                .ToList( );
    }

    internal static bool SetDirectoryPermissions( string directoryName, string domain, string userName, out string error )
    {
        // icacls \"D:\\SQLDumps\\FasterBackup\" /GRANT \"NT SERVICE\\MSSQLSERVER\":(OI)(CI)(F)
        string arguments = $"\"{directoryName}\" /GRANT:R \"{domain}\\{userName}\":(OI)(CI)(F) /T";
        error = string.Empty;

        try
        {
            using Process process = new Process( );
            process.StartInfo.FileName = "ICACLS.exe";
            process.StartInfo.Arguments = arguments;
            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardError = false;
            process.StartInfo.RedirectStandardInput = false;
            process.StartInfo.RedirectStandardOutput = false;
            process.Start( );
            process.WaitForExit( );
        }
        catch ( Exception ex )
        {
            error = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            return false;
        }

        return true;
    }

    internal static void StartService( string serviceName, string LogPath, int timeoutMilliseconds = 10 * 1000 )
    {
        ServiceController service = new ServiceController( serviceName );
        try
        {
            if ( service.Status == ServiceControllerStatus.Running )
            {
                WriteLog( LogPath, $"{serviceName} service is already running." );
                return;
            }

            TimeSpan timeout = TimeSpan.FromMilliseconds( timeoutMilliseconds );

            service.Start( );
            service.WaitForStatus( ServiceControllerStatus.Running, timeout );

            WriteLog( LogPath, $"{serviceName} service started successfully." );
        }
        catch ( Exception ex )
        {
            WriteLog( LogPath, $"Error starting service: {ex.Message}" );
        }
    }

    internal static void StopService( string serviceName, string LogPath, int timeoutMilliseconds = 10 * 1000 )
    {
        ServiceController service = new ServiceController( serviceName );

        try
        {
            if ( service.Status == ServiceControllerStatus.Stopped )
            {
                WriteLog( LogPath, $"{serviceName} service is already stopped." );
                return;
            }

            TimeSpan timeout = TimeSpan.FromMilliseconds( timeoutMilliseconds );

            service.Stop( );
            service.WaitForStatus( ServiceControllerStatus.Stopped, timeout );

            WriteLog( LogPath, $"{serviceName} service stopped successfully." );
        }
        catch ( Exception ex )
        {
            WriteLog( LogPath, $"Error stopping service: {ex.Message}" );
        }
    }

    internal static bool TakeOwnership( string directoryName, out string error )
    {
        // takeown /F D:\SQLDumps\FasterBackup /R /D Y
        string arguments = $"/F \"{directoryName}\" /R /D Y";
        error = string.Empty;

        try
        {
            using Process process = new Process( );
            process.StartInfo.FileName = "TAKEOWN.exe";
            process.StartInfo.Arguments = arguments;
            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardError = false;
            process.StartInfo.RedirectStandardInput = false;
            process.StartInfo.RedirectStandardOutput = false;
            process.Start( );
            process.WaitForExit( );
        }
        catch ( Exception ex )
        {
            error = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
            return false;
        }

        return true;
    }

    private static void UpdateRunCompletionTime( DirectoryToBackup directory )
    {
        // New 2026-02-02: Record the date and time completed in the database
        using DatabaseContext dbContext = new DatabaseContext( );
        DirectoryToBackup entryToUpdate = dbContext.DirectoriesToBackup
                                            .First( f => f.Id == directory.Id );
        // Update the LastTimeRun field
        if ( entryToUpdate != null )
        {
            entryToUpdate.LastTimeCompleted = GetUtcNowAsSqliteDateString( );
            dbContext.SaveChanges( );
        }

        return;
    }

    private static void UpdateRunStartTime( DirectoryToBackup directory )
    {
        // New 2026-02-02: Record the date and time completed in the database
        using DatabaseContext dbContext = new DatabaseContext( );
        DirectoryToBackup entryToUpdate = dbContext.DirectoriesToBackup
                                            .First( f => f.Id == directory.Id );
        // Update the LastTimeRun field
        if ( entryToUpdate != null )
        {
            entryToUpdate.LastTimeStarted = GetUtcNowAsSqliteDateString( );
            entryToUpdate.LastTimeCompleted = null;
            dbContext.SaveChanges( );
        }

        return;
    }

    internal static void WriteLog( string LogPath, string message )
    {
        for ( int i = 0; i < 3; i++ )
        {
            try
            {
                using StreamWriter writer = new StreamWriter( LogPath, true );
                writer.WriteLine( $"{DateTime.UtcNow:G} GMT: " + message );
                writer.Close( );

                break; // Exit the loop if successful
            }
            catch
            {
                System.Threading.Thread.Sleep( 1000 ); // Wait a second...
                continue;
            }
        }
    }

    #endregion Methods

    #region Records

    internal record SqlServerInstance( string ServiceName, string ServiceDisplayName, string ServerName, string InstanceName, WindowsUser ServiceAccount, bool IsClustered )
    {
        internal WindowsUser ServiceAccount { get; set; } = ServiceAccount;
    }

    internal record SqlDataSource( string ServerName, string InstanceName, bool IsClustered, string Version = "" );

    internal record WindowsUser( string Domain, string UserName )
    {
        internal string Domain { get; set; } = Domain;

        internal string UserName { get; set; } = UserName;
    }

    #endregion Records
}