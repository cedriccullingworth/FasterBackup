using System;
using System.IO;

using FasterBackup.Models;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace FasterBackup.Data;

internal class DatabaseContext : DbContext
{
	private static string _applicationDirectory => AppDomain.CurrentDomain.BaseDirectory;

	private static string _connectionString = string.Empty;

	internal static string ConnectionString
	{
		get
		{
			if ( string.IsNullOrEmpty( _connectionString ) )
			{
				var builder = new ConfigurationBuilder( );
				builder.AddJsonFile( Path.Combine( _applicationDirectory, "appsettings.json" ), optional: true, reloadOnChange: true );
				IConfigurationRoot configuration = builder.Build( );
				_connectionString = configuration.GetConnectionString( "SqliteConnection" ) ?? string.Empty;
			}

			return _connectionString;
		}
	}

	public DatabaseContext( ) : base( new DbContextOptionsBuilder( ).UseSqlite( ConnectionString ).Options )
	{
		//DbContextOptions options = new DbContextOptionsBuilder( ).UseSqlServer( DatabaseContext.ConnectionString ).Options;
		this.Database.SetConnectionString( ConnectionString );
	}

	public DatabaseContext( DbContextOptions options ) : base( options )
	{
		this.Database.SetConnectionString( ConnectionString );
	}

	public DbSet<DirectoryToBackup> DirectoriesToBackup { get; set; }

	public DbSet<Setting> Settings { get; set; }

	protected override void OnConfiguring( DbContextOptionsBuilder optionsBuilder )
	{
		optionsBuilder.UseSqlite( ConnectionString );
	}
}