# FasterBackup

FasterBackup is a command-line/Task Scheduler app I've written to speed up backing up my SQL Server databases, documents, projects etc.
Because it's fully data-driven and easy to customise, I've decided to add it to my GitHub repo so that other developers with similar requirements can use and modify it to meet their needs.

I previously used a batch file to stop SQL Server services, call SyncToyCmd with saved folder pairs, and then restart the SQL Server services. This started to take too long to run (I back up about 20GB to an external HDD and another computer).

# Features
	** This application only works on Windows computers
	** The application backs up all user databases on all running SQL Server instances on the machine (or VM) it runs on, including any LocalDB instances. System databases are intentionally excluded.
	** Note that the application does not stop or start MS SQL Server.** It does SQL Server database backups instead of copying data and log files.
	** This application calls Windows RoboCopy to back up directories.** RoboCopy is a great tool to use for this!
	** This application must be allowed to run as Administrator.**
	** Sets permissions on created directories for the current user and, when necessary, SQL Server service accounts
	** NEW October 2026: Added code the create a Windows 11 restore point before performing backups.
		(It's nice to have a recent restore poiunt when things go wrong e.g. a software update)

## Application settings are stored in a Sqlite database (Data\FasterBackup.sqlite) to simplify customisation.
	It backs up all existing SQL Server and SqlLocalDb databases to the DB backup directory specified in the Settings table, you need to ensure that a directory backup is created for this in table DirectoriesToBackup, e.g.
	8	D:\SQLDumps	E:\SQLDumps (Backup)	0	0	1

	The Settings table contains the application settings, change these to suit your requirements:
	Id	Name				Value
	2	LogFileDirectory	D:\Projects\FasterBackup\Production\Logs
	3	DbBackupDirectory	D:\SQLDumps\FasterBackup
	4	DbBackupLifeDays	2
	5	LogFileDaysToKeep	3

	Notes:
	DbBackupLifeDays sets the expiry date for database backup files. Files older than DbBackupLifeDays are deleted when the application runs.
	Log files older than LogFileDaysToKeep are deleted when the application runs.

	The DirectoriesToBackup table contains all folder details for backup, for example:
	Id	SourcePath		DestinationPath						Active	DayOfWeek	LastTimeStarted				LastTimeCompleted
	1	D:\Documents	E:\Documents (Backup)					1		7		2026-02-03 14:32:59.071		2026-02-03 14:33:35.839
	2	D:\Exchange		E:\Exchange (Backup)					1		7		2026-02-03 14:33:35.857		2026-02-03 14:33:35.926
	3	D:\GitRepos		E:\GitRepos (Backup)					1		7		2026-02-03 14:33:35.942		2026-02-03 14:33:36.076
	4	D:\Music		E:\Music (Backup)						1		7		2026-02-03 14:33:36.098		2026-02-03 14:33:42.638
	5	D:\Pictures		E:\Pictures (Backup)					1		7		2026-02-03 14:33:42.659		2026-02-03 14:33:45.115
	6	D:\Projects		E:\Projects (Backup)					1		9		2026-02-03 14:33:45.141		2026-02-03 14:34:41.646
	8	D:\SQLDumps		E:\SQLDumps (Backup)					1		7		2026-02-03 14:34:41.658		2026-02-03 14:41:09.690
	10	D:\VirtualBox	E:\VirtualBox (Backup)					1		7		2026-02-03 14:41:09.731		2026-02-03 14:41:10.094
	11	D:\Documents	\\SBSNB1\DocumentsSBSNB2				1		7		2026-02-03 06:55:58.209		2026-02-03 06:56:40.119
	12	D:\GitRepos		\\SBSNB1\GitRepos (Backup)				1		7		2026-02-03 06:56:40.146		2026-02-03 06:56:40.760
	13	D:\Music		\\SBSNB1\DocumentsSBSNB2\Music			1		7		2026-02-03 06:56:40.804		2026-02-03 06:56:58.996
	14	D:\Pictures		\\SBSNB1\DocumentsSBSNB2\Pictures		1		7		2026-02-03 06:56:59.017		2026-02-03 06:57:05.301
	15	D:\Projects		\\SBSNB1\Projects (Backup)				1		7		2026-02-03 06:57:05.334		2026-02-03 06:59:13.616
	20	D:\SQLDumps		\\SBSNB1\DatabasesSBSNB2\SQLDumps		1		7		2026-02-03 06:59:13.653		2026-02-03 07:52:50.183
	22	D:\VirtualBox	\\SBSNB1\DatabasesSBSNB2\VirtualBox		1		7		2026-02-03 07:52:50.270		2026-02-03 07:52:51.072

*Note: Possible DayOfWeek values:*
	* 0 = Sunday*
	* 1 = Monday*
	* 2 = Tuesday*
	* 3 = Wednesday*
	* 4 = Thursday*
	* 5 = Friday*
	* 6 = Saturday*
	* 7 = Weekdays (Monday to Friday)*
	* 8 = Weekends (Saturday and Sunday)*
	* 9 = Every day*

