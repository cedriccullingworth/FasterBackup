using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;

using Microsoft.Data.Sql;
using Microsoft.Data.SqlClient;

using RoboCopyBackup.Models;

namespace RoboCopyBackup;

internal static class Functions
{
	// TODO: Consider adding more detail to the log files (e.g. start and end time, total files copied, total bytes copied, etc.)
	#region Properties
	internal static string ApplicationDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

	internal static int LogFileDaysToKeep { get; set; } = 7;

	internal static string LogFileDirectory { get; set; } = AppDomain.CurrentDomain.BaseDirectory;

	internal static List<WindowsUser> ServiceAccounts { get; set; } = [];

	internal static string LogPath { get; set; } = $"{LogFileDirectory}\\Databases.log"; // Log file for database backups;

	#endregion Properties

	#region Methods
	internal static void ArchiveExistingFile( string fileName )
	{
		string renamedFileName = fileName.Replace( ".log", $"_{DateTime.UtcNow:yyyyMMddTHHmmss}.log" );
		File.Move( fileName, renamedFileName, true );
	}

	internal static List<string> BackupAllDatabases( ref List<SqlServerInstance> sqlServers )
	{
		List<string> backupResults = [];
		EnsureSqlBackupFolderExists( ref sqlServers, GetSetting( "DbBackupDirectory" ) ?? "D:\\SQLDumps", ref backupResults );
		foreach ( SqlServerInstance sqlServer in sqlServers )
		{
			backupResults.AddRange( BackupAllDatabases( sqlServer ) );
		}

		return backupResults;
	}

	internal static List<string> BackupAllDatabases( SqlServerInstance instance )
	{
		string serverIdentifier = "";
		List<string> backupResults = [];
		string backupDirectory = GetSetting( "DbBackupDirectory" ) ?? "D:\\SQLDumps";
		int lifeTimeDays = Convert.ToInt32( GetSetting( "DbBackupLifeDays" ) ?? "30" );

		if ( string.IsNullOrEmpty( instance.InstanceName ) )
		{
			// Default instance
			serverIdentifier = instance.ServerName;
		}
		else
		{
			serverIdentifier = $"{instance.ServerName}\\{instance.InstanceName}";
		}

		if ( CanConnect( serverIdentifier ) )
		{
			backupResults.Add( $"Starting database backups on {serverIdentifier}" );
			using ( SqlConnection connection = new SqlConnection( $"Server={serverIdentifier};Integrated Security=true;TrustServerCertificate=True;" ) )
			{
				string[] doNotBackupList = [ "master", "tempdb", "msdb", "model" ];
				connection.Open( );
				// Get list of databases
				DataTable databases = connection.GetSchema( "Databases" );
				foreach ( DataRow database in databases.Rows )
				{
					string databaseName = database.Field<string>( "database_name" ) ?? "";

					// Skip system databases
					if ( doNotBackupList.Contains( databaseName ) )
						continue;

					backupResults.Add( $"Backing up database: {databaseName} on server: {serverIdentifier}" );

					// Actual backup logic is in BackupDatabase
					string message = string.Empty;
					if ( BackupDatabase( connection, serverIdentifier, databaseName, backupDirectory, lifeTimeDays, ref message ) )
						backupResults.Add( $"Backup and verification succeeded for database: {databaseName} on server: {serverIdentifier}" );
					else
						backupResults.Add( $"Backup or verification FAILED for database: {databaseName} on server: {serverIdentifier}" );

					if ( !string.IsNullOrEmpty( message ) )
						backupResults.Add( message );
				}

				connection.Close( );
				return backupResults;
			}
		}

		return backupResults;
	}

	internal static bool BackupDatabase( SqlConnection connection, string serverIdentifier, string databaseName, string backupDirectory, int lifeTimeDays, ref string error )
	{
		try
		{
			if ( connection.State != ConnectionState.Open )
			{
				connection.Open( );
			}

			string backupCommand = $"use master;\r\n";
			backupCommand += $"BACKUP DATABASE [{databaseName}] TO  DISK = N'{backupDirectory}\\{databaseName}.bak' ";
			backupCommand += $"WITH  DESCRIPTION = N'{databaseName} scheduled database backup',  ";
			backupCommand += $"RETAINDAYS = {lifeTimeDays}, NOFORMAT, ";

			if ( File.Exists( $"{backupDirectory}\\{databaseName}.bak" ) )
				backupCommand += $"NOINIT, ";
			else
				backupCommand += $"INIT, ";

			backupCommand += $"NAME = N'{databaseName} Full Backup {DateTime.Today.ToString( "yyyy-MM-dd" )}', SKIP, NOREWIND, NOUNLOAD, ";

			if ( serverIdentifier.ToLower( ).Contains( "(localdb)" ) )
				backupCommand += "STATS = 10"; // SQLLocalDB does not support compression
			else
				backupCommand += "COMPRESSION,  STATS = 10";

			string verifyCommand = "DECLARE @backupSetId as int\r\n";
			verifyCommand += $"SELECT @backupSetId = position FROM msdb..backupset WHERE database_name=N'{databaseName}' AND backup_set_id=(SELECT MAX(backup_set_id) FROM msdb..backupset WHERE database_name=N'{databaseName}' )\r\n";
			verifyCommand += $"IF @backupSetId IS NULL BEGIN RAISERROR(N'Verify failed. Backup information for database ''{databaseName}'' not found.', 16, 1) end\r\n";
			verifyCommand += $"RESTORE VERIFYONLY FROM  DISK = N'{backupDirectory}\\{databaseName}.bak' WITH  FILE = @backupSetId,  NOUNLOAD,  NOREWIND;";

			using ( SqlCommand command = new SqlCommand( backupCommand, connection ) )
			{
				command.CommandTimeout = 600; // Allow up to 10 minutes
				int result = command.ExecuteNonQuery( );
				if ( result < 0 )
				{
					// Backup succeeded, now verify
					command.CommandText = verifyCommand;
					result = command.ExecuteNonQuery( );
					if ( result < 0 )
					{
						connection.Close( );
						// Verify succeeded
						return true;
					}
				}
			}

			connection.Close( );
		}
		catch ( Exception ex )
		{
			error = $"BackupDatabase: Backup of {databaseName} Failed: " + ex.Message;
		}

		return false;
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

	internal static bool ConfirmAvailability( DirectoryToBackup directoryPair )
	{
		return Directory.Exists( directoryPair.SourcePath ) && Directory.Exists( directoryPair.DestinationPath );
	}

	internal static bool ConfirmSqlLocalDbAvailability( out string sqlLocalDBFullName )
	{
		string sqlServerMain = Environment.GetFolderPath( Environment.SpecialFolder.ProgramFiles ) + "\\Microsoft SQL Server";
		bool result = false;
		sqlLocalDBFullName = string.Empty;
		List<string> versionDirectories = [];
		if ( Directory.Exists( sqlServerMain ) )
		{
			DirectoryInfo sqlServerDirectory = new DirectoryInfo( sqlServerMain );
			try
			{
				sqlLocalDBFullName = sqlServerDirectory.GetDirectories( "binn", SearchOption.AllDirectories )
													.Where( W => W.GetFiles( "SqlLocalDB.exe", SearchOption.AllDirectories ).Count( ) > 0 )
													.Select( s => s.FullName ).Max( ) + "\\SqlLocalDB.exe";
				result = true;
			}
			catch { }
		}

		if ( !result || string.IsNullOrEmpty( sqlLocalDBFullName ) )
		{
			sqlServerMain = Environment.GetFolderPath( Environment.SpecialFolder.ProgramFilesX86 ) + "\\Microsoft SQL Server";
			if ( Directory.Exists( sqlServerMain ) )
			{
				DirectoryInfo sqlServerDirectory = new DirectoryInfo( sqlServerMain );
				try
				{
					sqlLocalDBFullName = sqlServerDirectory.GetDirectories( "binn", SearchOption.AllDirectories )
														.Where( W => W.GetFiles( "SqlLocalDB.exe", SearchOption.AllDirectories ).Count( ) > 0 )
														.Select( s => s.FullName ).Max( ) + "\\SqlLocalDB.exe";
				}
				catch { }
			}
		}

		return result;
	}

	internal static void DeleteOldLogFiles( DateTime oldestDateToKeep )
	{
		FileInfo[] logFilesToDelete = new DirectoryInfo( LogFileDirectory )
											.GetFiles( "*.log" )
											.Where( w => w.LastWriteTimeUtc < oldestDateToKeep )
											.ToArray( );
		foreach ( FileInfo file in logFilesToDelete )
			file.Delete( );
	}

	internal static void DoDirectoryBackups( ref List<DirectoryToBackup> backupList, string LogPath )
	{
		foreach ( DirectoryToBackup directory in backupList )
		{
			LogPath = GetLogFilePath( directory );
			DateTime lastRun = File.GetCreationTimeUtc( LogPath ).Date;

			if ( File.Exists( LogPath ) )
			{
				// Rename existing log file
				ArchiveExistingFile( LogPath );
			}

			// If DayOfWeek has been set for the entry, only run if its that day or hasn't run for more than a week
			if ( directory.DayOfWeek > 0 )
			{
				if ( ( (int)DateTime.Today.DayOfWeek ) != ( (int)directory.DayOfWeek ) && ( DateTime.Today - lastRun ).TotalDays < 7 )
				{
					WriteLog( LogPath, $"Skipping backup from \"{directory.SourcePath}\" to \"{directory.DestinationPath}\" as it is only scheduled to run on {(DayOfWeek)directory.DayOfWeek}s and was last run on {lastRun.DayOfWeek} {lastRun:dd MMM}." );
					continue;
				}
			}

			if ( ConfirmAvailability( directory ) )
			{
				DoRoboCopy( LogPath, directory.SourcePath, directory.DestinationPath, true );
				List<DirectoryToBackup> directories = GetDirectories( directory.SourcePath, directory.DestinationPath );

				foreach ( var mainDirectory in directories )
				{
					DoRoboCopy( LogPath, mainDirectory.SourcePath, mainDirectory.DestinationPath );
				}
			}
		}
	}

	// Change to async? e.g. https://writeasync.net/?p=1141
	internal static bool DoRoboCopy( string LogPath, string source, string destination, bool sourceContentsOnly = false )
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
                $"/LOG+:\"{LogPath}\"",  // Output status to LOG file // Any existing log file is renamed above
                "/MT:4",     // Do multi-threaded copies with 8 threads // There was no significant benefit from using this
                "/NDL",         // Don't log details of individual directories
                // "/NFL",      // Don't log details of individual files
                "/NP",          // Don't display percentage copied
                "/R:1",         // Retry once only
                "/XD bin obj packages", // Exclude bin and obj directories // Consider adding "packages"
                $"/XF {LogPath} synctoy* *.vsidx *.log", // Don't copy the log file if its in the path being copied // Simply excluded all log files - effective with the next release
                "/XO",          // EXclude Older
                "/XX",          // Trying to prevent the “extra file” message from being logged
            ];

			using Process process = new Process( );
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

			return true;
		}
		catch ( Exception ex )
		{
			//string errorDetails = StringUtilities.ExceptionMessage( "", ex );
			//Logger.Log( $"DoRoboCopy Failed: {source}", errorDetails );
			string errorDetails = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
			WriteLog( LogPath, errorDetails );
		}

		return false;
	}

	internal static void EnsureSqlBackupFolderExists( ref List<SqlServerInstance> allInstances, string backupDirectory, ref List<string> statusMessages )
	{
		if ( !Directory.Exists( backupDirectory ) )
		{
			Directory.CreateDirectory( backupDirectory );
			// Take ownership of the new directory
			// "takeown /F D:\SQLDumps\RoboCopyBackup /R /D Y"
			TakeOwnership( backupDirectory, out string takeOwnError );
			if ( takeOwnError != string.Empty )
				statusMessages.Add( $"TakeOwnership error: {takeOwnError}" );

			// Get the service account user name
			// "icacls \"D:\\SQLDumps\\RoboCopyBackup\" /GRANT \"NT SERVICE\\MSSQLSERVER\":(OI)(CI)(F)"

			// Identify all accounts needing access for database dumps
			List<WindowsUser> serviceAccounts = allInstances.Select( s => s.ServiceAccount ).Distinct( ).ToList( );
			foreach ( WindowsUser account in serviceAccounts )
			{
				if ( !SetDirectoryPermissions( backupDirectory, account.Domain, account.UserName, out string setPermissionError1 ) )
					statusMessages.Add( $"Failed to set permission on {backupDirectory}: {setPermissionError1}" );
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

	}

	internal static List<DirectoryToBackup> GetDirectories( string sourceRoot, string destinationRoot )
	{
		List<DirectoryToBackup> directoryList = [];
		//    DirectoryInfo diSourceRoot = new DirectoryInfo( sourceRoot );
		//    DirectoryInfo diDestinationRoot = new DirectoryInfo( destinationRoot );
		foreach ( string directory in Directory.GetDirectories( sourceRoot.Replace( "\"", "" ), "*", SearchOption.TopDirectoryOnly ) )
		{
			string sourcePath = directory;
			string destinationPath = destinationRoot + directory[ directory.LastIndexOf( "\\" ).. ];
			bool stopMSSQL = false;
			directoryList.Add( new DirectoryToBackup( sourcePath, destinationPath, stopMSSQL ) );
		}

		return directoryList;
	}

	internal static string GetLogFilePath( DirectoryToBackup directory )
	{
		string LogPath = LogFileDirectory + directory.SourcePath[ directory.SourcePath.LastIndexOf( '\\' ).. ];
		if ( LogPath.EndsWith( "\"" ) )
			LogPath = LogPath[ ..( LogPath.Length - 1 ) ];
		LogPath += ".log";
		return LogPath;
	}

	internal static string GetLogFilePath( string sourcePath )
	{
		string LogPath = ApplicationDirectory + sourcePath[ sourcePath.LastIndexOf( '\\' ).. ];
		if ( LogPath.EndsWith( "\"" ) )
			LogPath = LogPath[ ..( LogPath.Length - 1 ) ];
		LogPath += ".log";
		return LogPath;
	}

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
			using ( StreamReader reader = process.StandardOutput )
			{
				string[] results = reader.ReadToEnd( ).Split( "\r\n", StringSplitOptions.RemoveEmptyEntries );
				user = results[ 0 ];
			}
		}
		catch ( Exception ex )
		{
			string errorDetails = ex.Message + ( ex.InnerException == null ? "" : "; " + ex.InnerException.Message );
			WriteLog( LogFileDirectory + "SqlLocalDB.log", errorDetails );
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
			using ( ManagementObjectSearcher searcher = new ManagementObjectSearcher( query ) )
			{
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
				using ( StreamReader reader = process.StandardOutput )
				{
					string[] results = reader.ReadToEnd( ).Split( "\r\n", StringSplitOptions.RemoveEmptyEntries );
					foreach ( string result in results )
						localDBs.Add( new SqlServerInstance( "", "", "(LocalDB)", $"{result}", new WindowsUser( Environment.MachineName, IdentifyCurrentUser( out error ) ), false ) );
				}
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
												IsClustered: row[ "IsClustered" ].ToString( ) == "Yes" ? true : false,
												Version: row[ "Version" ].ToString( ) ?? "" ) );
		}

		List<SqlServerInstance> results = [];
		//var x = SmoApplication.EnumAvailableSqlServers( true );

		//foreach ( DataRow row in x.Rows )
		//{
		//	string serverName = row[ "Name" ]?.ToString( ) ?? "";
		//	string instanceName = row[ "Instance" ]?.ToString( ) ?? "MSSQLSERVER";
		//	bool isClustered = (bool)( row[ "IsClustered" ] ?? false );
		//	Server server = new Server( serverName + ( instanceName == "MSSQLSERVER" ? "" : "\\" + instanceName ) );
		//	results.Add( server );
		//}

		// Data Sources
		// "SqlDataSource { ServerName = SBSNB2, InstanceName = , IsClustered = False, Version = 16.0.1000.6 }"
		// "SqlDataSource { ServerName = SBSNB2, InstanceName = MSSQL2025, IsClustered = False, Version = 17.0.1000.7 }"


		//return results;
		// https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-services?view=sql-server-ver16
		// https://learn.microsoft.com/en-us/dotnet/api/system.serviceprocess.servicecontroller.getservices?view=net-9.0
		IEnumerable<ServiceController> services = ServiceController.GetServices( )
											.Where( service => service.ServiceName.StartsWith( "MSSQL$" ) || service.ServiceName.Equals( "MSSQLSERVER", StringComparison.OrdinalIgnoreCase ) );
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

	internal static List<DirectoryToBackup> ReadBackupList(/* string applicationDirectory, string fileName */)
	{
		using DatabaseContext dbContext = new DatabaseContext( );
		return dbContext.DirectoriesToBackup
				.Where( w => w.Active )
				.OrderBy( o => o.Id )
				.ToList( );
	}

	internal static bool SetDirectoryPermissions( string directoryName, string domain, string userName, out string error )
	{
		// TODO: Permissions have to be inheritable by subfolders and files

		// icacls \"D:\\SQLDumps\\RoboCopyBackup\" /GRANT \"NT SERVICE\\MSSQLSERVER\":(OI)(CI)(F)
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
		// takeown /F D:\SQLDumps\RoboCopyBackup /R /D Y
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

	internal static void WriteLog( string LogPath, string message )
	{
		for ( int i = 0; i < 3; i++ )
		{
			try
			{
				using StreamWriter writer = new StreamWriter( LogPath, true );
				writer.WriteLine( $"{DateTime.UtcNow.ToString( "G" )} GMT: " + message );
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