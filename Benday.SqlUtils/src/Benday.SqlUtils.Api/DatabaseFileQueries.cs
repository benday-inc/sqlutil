namespace Benday.SqlUtils.Api
{
    /// <summary>
    /// Queries that list the data and log files of databases along with their sizes.
    /// </summary>
    public static class DatabaseFileQueries
    {
        public const string ColumnDatabaseName = "database_name";
        public const string ColumnFileName = "file_name";
        public const string ColumnFileType = "file_type";
        public const string ColumnSizeInMegabytes = "size_mb";
        public const string ColumnMaxSize = "max_size";
        public const string ColumnGrowth = "growth";
        public const string ColumnRecoveryModel = "recovery_model";
        public const string ColumnLogReuseWait = "log_reuse_wait";
        public const string ColumnState = "state";
        public const string ColumnIsReadOnly = "is_read_only";
        public const string ColumnPhysicalName = "physical_name";
        public const string ColumnEngineEdition = "engine_edition";
        public const string ColumnIsInAvailabilityGroup = "is_in_availability_group";

        public const string ColumnVolumeMountPoint = "volume_mount_point";
        public const string ColumnVolumeTotalMegabytes = "total_mb";
        public const string ColumnVolumeFreeMegabytes = "free_mb";

        public const string ParameterDatabaseName = "DATABASE_NAME";

        /// <summary>
        /// SQL Server error number for 'Invalid object name'. Azure SQL Database
        /// raises it for sys.master_files.
        /// </summary>
        public const int InvalidObjectNameErrorNumber = 208;

        // size, max_size and growth are stored as a count of 8 KB pages
        private const string _Columns = @"
    f.name AS file_name,
    f.type_desc AS file_type,
    CAST(f.size * 8.0 / 1024 AS decimal(18, 2)) AS size_mb,
    CASE
        WHEN f.max_size = -1 THEN 'unlimited'
        WHEN f.max_size = 0 THEN 'no growth'
        ELSE CAST(CAST(f.max_size * 8.0 / 1024 AS decimal(18, 2)) AS varchar(30)) + ' MB'
    END AS max_size,
    CASE
        WHEN f.growth = 0 THEN 'none'
        WHEN f.is_percent_growth = 1 THEN CAST(f.growth AS varchar(10)) + '%'
        ELSE CAST(CAST(f.growth * 8.0 / 1024 AS decimal(18, 2)) AS varchar(30)) + ' MB'
    END AS growth,
    d.recovery_model_desc AS recovery_model,
    d.log_reuse_wait_desc AS log_reuse_wait,
    d.state_desc AS state,
    CAST(d.is_read_only AS int) AS is_read_only,
    f.physical_name,
    CAST(SERVERPROPERTY('EngineEdition') AS int) AS engine_edition,
    CASE WHEN d.replica_id IS NULL THEN 0 ELSE 1 END AS is_in_availability_group";

        /// <summary>
        /// Files for every database on the instance.
        /// </summary>
        public const string AllDatabases = @"SELECT
    d.name AS database_name," + _Columns + @"
FROM sys.master_files f
JOIN sys.databases d ON d.database_id = f.database_id
ORDER BY d.name, f.type, f.file_id";

        /// <summary>
        /// Files for the database named by the @DATABASE_NAME parameter.
        /// </summary>
        public const string SingleDatabase = @"SELECT
    d.name AS database_name," + _Columns + @"
FROM sys.master_files f
JOIN sys.databases d ON d.database_id = f.database_id
WHERE d.name = @DATABASE_NAME
ORDER BY d.name, f.type, f.file_id";

        /// <summary>
        /// Files for the database the connection is using. This is the fallback for
        /// Azure SQL Database, which does not have sys.master_files. The join is on
        /// name because DB_ID() does not match sys.databases.database_id there.
        /// </summary>
        public const string CurrentDatabase = @"SELECT
    d.name AS database_name," + _Columns + @"
FROM sys.database_files f
JOIN sys.databases d ON d.name = DB_NAME()
ORDER BY f.type, f.file_id";

        /// <summary>
        /// Names of the online databases the connection can see.
        /// </summary>
        public const string OnlineDatabaseNames =
            "SELECT name FROM sys.databases WHERE state_desc = 'ONLINE' ORDER BY name";

        /// <summary>
        /// Where the log in use sits in the current database's log file. Needs SQL
        /// Server 2016 SP2 or later.
        /// </summary>
        public const string LogLayout = @"SELECT
    COUNT(*) AS vlf_count,
    SUM(CASE WHEN vlf_active = 1 THEN 1 ELSE 0 END) AS active_vlf_count,
    CAST(ISNULL(MAX(CASE WHEN vlf_active = 1 THEN vlf_begin_offset / 1048576.0 + vlf_size_mb END), 0) AS decimal(18, 2)) AS last_active_end_mb
FROM sys.dm_db_log_info(DB_ID())
WHERE file_id = @FILE_ID";

        /// <summary>
        /// The file id of one of the current database's files, by logical name.
        /// </summary>
        public const string FileId = "SELECT file_id FROM sys.database_files WHERE name = @FILE_NAME";

        /// <summary>
        /// How full each database's log is: Database Name, Log Size (MB), Log Space Used (%).
        /// </summary>
        public const string LogSpace = "DBCC SQLPERF(LOGSPACE)";

        /// <summary>
        /// Size and free space of every volume that holds a database file. Not available
        /// on Azure SQL Database.
        /// </summary>
        public const string Volumes = @"SELECT DISTINCT
    s.volume_mount_point,
    CAST(s.total_bytes / 1048576.0 AS decimal(18, 2)) AS total_mb,
    CAST(s.available_bytes / 1048576.0 AS decimal(18, 2)) AS free_mb
FROM sys.master_files f
CROSS APPLY sys.dm_os_volume_stats(f.database_id, f.file_id) s
ORDER BY s.volume_mount_point";
    }
}
