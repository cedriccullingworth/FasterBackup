using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

using RoboCopyBackup.Models;

namespace RoboCopyBackup;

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
                _connectionString = configuration.GetConnectionString( "DefaultConnection" ) ?? string.Empty;
            }

            return _connectionString;
        }
    }

    public DatabaseContext( ) : base( new DbContextOptionsBuilder( ).UseSqlServer( DatabaseContext.ConnectionString ).Options )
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
        optionsBuilder.UseSqlServer( ConnectionString );
    }
}
