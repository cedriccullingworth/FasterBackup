// This is only for backing up non-binary folders, i.e. executables and related files are deliberately excluded
using System.Diagnostics;
using System.Reflection;

using SBS.Utilities;

// The objective is to beat how long it takes SyncToy to back up project folders:
// SyncToy run took 00:48:24:930. ( 1 Jan 2026 )

DateTime startTimeUtc = DateTime.UtcNow;

string appPath = Assembly.GetExecutingAssembly( ).Location;
appPath = appPath[ ..appPath.LastIndexOf( "." ) ] + $"{DateTime.UtcNow.ToString("yyyyMMddTHHmmss")}.log";
Logger.LogPath = appPath;
//Console.WriteLine( $"Log file is {Logger.LogPath}" );
string sourceDirectory = "D:\\Projects";
string targetDirectory = "E:\\TestBackup\\Projects";
//targetDirectory = "E:\\TestBackup";

//if ( !targetDirectory.EndsWith( sourceDirectory.Substring(sourceDirectory.LastIndexOf("\\") )))
//{
//    targetDirectory += sourceDirectory.Substring( sourceDirectory.LastIndexOf( "\\" ) );
//}

DoRoboCopy( sourceDirectory, targetDirectory );

DateTime endTimeUtc = DateTime.UtcNow;

var timeTaken = endTimeUtc - startTimeUtc;
Logger.Log( "RoboCopyBackup", $"RoboCopyBackup run took {timeTaken.Hours}:{timeTaken.Minutes}:{timeTaken.Seconds}:{timeTaken.Milliseconds}. ( 2 Jan 2026 )" );
// Without /MT
// 2026-01-02 13:04:49:624UTC 	RoboCopyBackup	RoboCopyBackup run took 0:21:26:923. ( 2 Jan 2026 )

// Now with /MT
return;

// Local functions

bool DoRoboCopy( string source, string destination )
{
    //string command = $"\"C:\\Program Files\\TeraCopy>teracopy.exe\" copy {source} {destination} /OverwriteAll";
    try
    {
        List<string> roboCopyArguments =
            [
                source,
                destination,
                "/E",   // copy subdirectories, including Empty ones
                "/B",   // copy files in Backup mode
                "/COMPRESS",    // Request network compression during file transfer, if applicable
                "/COPY:DAT",    // D=Data, A=Attributes, T=Timestamps
                $"/LOG+:{Logger.LogPath}",  // Apeend to our log file (replace with one file per execution of this app)
                // "/MT:8",  // Do multi-threaded copies with 8 threads // There was no significant benefit from using this
                "/NFL", // Don't log details of individual files
                "/NP",  // Don't display percentage copied
                "/R:1", // Retry once only
                "/XD bin obj", // Exclude bin and obj directories
                "/XO"  // EXclude Older
            ];
        using ( Process process = new Process( ) )
        {
            //process.StartInfo.WorkingDirectory = "C:\\Program Files\\TeraCopy";
            process.StartInfo.FileName = "robocopy.exe";
            process.StartInfo.Arguments = string.Join( " ", roboCopyArguments ); // $"/E /B /R:1 /XO {source} {destination} /LOG+:{Logger.LogPath} /NFL";
            //process.StartInfo.ArgumentList = roboCopyArguments;
            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.RedirectStandardError = false;
            process.StartInfo.RedirectStandardInput = false;
            process.StartInfo.RedirectStandardOutput = false;
            process.Start( );
            process.WaitForExit( );
        }

        Logger.Log( $"DoRoboCopy", $"Copied {source} to {destination} Successfully" );

        return true;
    }
    catch ( Exception ex )
    {
        Logger.Log( $"DoRoboCopy Failed: {source}", ex.Message );
    }

    return false;
}

//DirectoryInfo rootDir = new DirectoryInfo( sourceDirectory );
//EnumerationOptions options = new EnumerationOptions()
//{
//    RecurseSubdirectories = false,
//    IgnoreInaccessible = true,
//};

////var test = rootDir.GetDirectories("*", options );
//List<string> fileList = [];
//List<DirectoryInfo> test = new List<DirectoryInfo>( rootDir.GetDirectories( "*", options ).Distinct( ));
//test.Add( rootDir );

//foreach ( DirectoryInfo info  in test )
//{
//    DirectoryInfo target = new DirectoryInfo( info.FullName.Replace( sourceDirectory, targetDirectory ) );

//    DoRoboCopy( info.FullName, target.FullName );
//    //var sourceFiles = info.GetFiles( "*", options );
//    //FileInfo[] targetFiles = [];

//    //if ( !Directory.Exists( target.FullName ) )
//    //    Directory.CreateDirectory( target.FullName );

//    //targetFiles = target.GetFiles( "*", options );

//    //var filesToUpdate = sourceFiles.LeftOuterJoin(
//    //                                                                    targetFiles,
//    //                                                                    l => new { l.Name/*, l.LastWriteTimeUtc, l.Length, MD5 = LinqExt.CalculateMD5( l.FullName )*/ },
//    //                                                                    r => new { r.Name/*, r.LastWriteTimeUtc, r.Length, MD5 = LinqExt.CalculateMD5( r.FullName )*/ },
//    //                                                                    ( l, r ) => new { l, r }
//    //                                                                    )
//    //                                                                    .Where( w => w.r is null 
//    //                                                                                                     ||  w.l.Name == w.r.Name 
//    //                                                                          )
//    //                                                                    .Where( w => w.r is null
//    //                                                                                                       || w.l.Length != w.r.Length
//    //                                                                                                       // I suspect that this is a performance hog
//    //                                                                                                       || LinqExt.CalculateMD5( w.l.FullName ) != LinqExt.CalculateMD5( w.r.FullName ) 
//    //                                                                          )
//    //                                                                    .Select( s => new 
//    //                                                                    { 
//    //                                                                        Source = s.l.FullName, 
//    //                                                                        Destination = s.r == null ? s.l.DirectoryName!.Replace( sourceDirectory, targetDirectory ) : s.r.FullName, 
//    //                                                                        LeftSize = s.l.Length,
//    //                                                                        RightSize = s.r == null ? 0 : s.r.Length,
//    //                                                                        LeftDate = s.l.LastWriteTimeUtc,
//    //                                                                        RightDate = s.r == null ? new DateTime( 1901, 1, 1 ) : s.r.LastWriteTimeUtc,
//    //                                                                    } )
//    //                                                                    .ToList();


//    //// Try Teracopy per item
//    //foreach ( var fileToCopy in filesToUpdate )
//    //{
//    //    if ( !DoBackup( fileToCopy.Source, fileToCopy.Destination ) )
//    //        Logger.Log( "RoboCopyBackup", $"Copying {fileToCopy.Source} to {fileToCopy.Destination} failed" );
//    //    else
//    //        Logger.Log( "RoboCopyBackup", $"{fileToCopy.Source} - Copied {FileSize( fileToCopy.LeftSize )}" );
//    //}
//}



// Local functions

//string FileSize( long sizeInBytes )
//{
//    const long KB = 1024, MB = 1024 * 1024, GB = 1024 * 1024 * 1024;
//    return sizeInBytes switch
//    {
//        > GB => ( (double)sizeInBytes / GB ).ToString( "N3" ) + "GB",
//        > MB => ( (double)sizeInBytes / MB ).ToString( "N2" ) + "MB",
//        > KB => ( (double)sizeInBytes / KB ).ToString( "N" ) + "KB",
//        _ => sizeInBytes.ToString( "N0" ) + "B"
//    };
//}

//bool DoBackup ( string source, string destination )
//{
//    //string command = $"\"C:\\Program Files\\TeraCopy>teracopy.exe\" copy {source} {destination} /OverwriteAll";
//    try
//    {
//        using ( Process process = new Process( ) )
//        {
//            process.StartInfo.WorkingDirectory = "C:\\Program Files\\TeraCopy";
//            process.StartInfo.FileName = "C:\\Program Files\\TeraCopy\\teracopy.exe";
//            process.StartInfo.Arguments = $"copy {source} {destination} /OverwriteAll /Close";
//            process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
//            process.StartInfo.CreateNoWindow = true;
//            process.StartInfo.UseShellExecute = false;
//            process.StartInfo.RedirectStandardError = false;
//            process.StartInfo.RedirectStandardInput = false;
//            process.StartInfo.RedirectStandardOutput = false;
//            process.Start( );
//            process.WaitForExit( );
//        }

//        Logger.Log( $"DoBackup {source}", $"Copied Contents to {destination} Successfully" );

//        return true;
//    }
//    catch (Exception ex)
//    {
//        Logger.Log( $"DoBackup {source}", ex.Message );
//    }

//    return false;
//}

