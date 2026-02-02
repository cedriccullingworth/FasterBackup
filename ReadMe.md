# FasterBackup

FasterBackup is an app I've written to speed up backing up my SQL Server databases, documents, projects etc. Because it's fully data-driven and easy to customise, I've decided to add it to my GitHub repo so that other developers with similar requirements can use it.

I previously used a batch file to stop SQL Server services, call SyncToyCmd with saved folder pairs, and then restarting the SQL Server services. This started to take too long to run, apart from some other imperfections.

# Features
	**Note that the application does not stop or start MS SQL Server.** It does database backups instead of copying data and log files.

## Application settings are stored in an Sqlite database (Data\FasterBackup.sqlite) to simplify customisation.
	It backs up SQL Server databases to the DB backup directory specified in the Settings table, you need to ensure that a directory backup is created for this in table DirectoriesToBackup, e.g.
	8	D:\SQLDumps	E:\SQLDumps (Backup)	0	0	1

	The Settings table contains the application settings, e.g:
	Id	Name				Value
	2	LogFileDirectory	D:\Projects\FasterBackup\Production\Logs
	3	DbBackupDirectory	D:\SQLDumps\FasterBackup
	4	DbBackupLifeDays	2
	5	LogFileDaysToKeep	3

	The DirectoriesToBackup table contains all folder details for backup, e.g:
	Id	SourcePath		DestinationPath						DayOfWeek	Active
	2	D:\Exchange		E:\Exchange (Backup)				1			1
	3	D:\GitRepos		E:\GitRepos (Backup)				1			1
	4	D:\Music		E:\Music (Backup)					1			1
	5	D:\Pictures		E:\Pictures (Backup)				1			1
	6	D:\Projects		E:\Projects (Backup)				1			1
	8	D:\SQLDumps		E:\SQLDumps (Backup)				1			1
	10	D:\VirtualBox	E:\VirtualBox (Backup)				1			1
	11	D:\Documents	\\SBSNB1\DocumentsSBSNB2			0			1
	12	D:\GitRepos		\\SBSNB1\GitRepos (Backup)			0			1
	13	D:\Music		\\SBSNB1\DocumentsSBSNB2\Music		0			1
	14	D:\Pictures		\\SBSNB1\DocumentsSBSNB2\Pictures	0			1
	15	D:\Projects		\\SBSNB1\Projects (Backup)			0			1
	20	D:\SQLDumps		\\SBSNB1\DatabasesSBSNB2\SQLDumps	0			1
	22	D:\VirtualBox	\\SBSNB1\DatabasesSBSNB2\VirtualBox	0			1

