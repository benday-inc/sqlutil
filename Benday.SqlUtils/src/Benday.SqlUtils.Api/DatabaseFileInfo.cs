using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;

namespace Benday.SqlUtils.Api
{
    /// <summary>
    /// One data or log file belonging to a database, as returned by
    /// <see cref="DatabaseFileQueries"/>.
    /// </summary>
    public class DatabaseFileInfo
    {
        public const string FileTypeLog = "LOG";

        public string DatabaseName { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FileType { get; set; } = string.Empty;
        public decimal SizeInMegabytes { get; set; }
        public string RecoveryModel { get; set; } = string.Empty;
        public string LogReuseWait { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public bool IsReadOnly { get; set; }
        public string PhysicalName { get; set; } = string.Empty;

        /// <summary>
        /// SERVERPROPERTY('EngineEdition'): 5 is Azure SQL Database, 8 is Azure SQL
        /// Managed Instance. 0 when unknown.
        /// </summary>
        public int EngineEdition { get; set; }

        /// <summary>
        /// Azure takes the log backups itself, and BACKUP LOG is not allowed.
        /// </summary>
        public bool HasManagedBackups
        {
            get
            {
                return EngineEdition == 5 || EngineEdition == 8;
            }
        }

        /// <summary>
        /// An availability group needs FULL recovery, so the database cannot be
        /// switched to SIMPLE.
        /// </summary>
        public bool IsInAvailabilityGroup { get; set; }

        /// <summary>
        /// How full the database's log is, 0 to 100, or null when not known.
        /// </summary>
        public decimal? LogUsedPercent { get; set; }

        /// <summary>
        /// Is the file on this drive or under this folder? 'E', 'E:' and 'E:\' all mean
        /// drive E. A blank drive matches every file.
        /// </summary>
        public bool IsOnDrive(string drive)
        {
            return IsPathOnDrive(PhysicalName, drive);
        }

        public static bool IsPathOnDrive(string path, string drive)
        {
            if (string.IsNullOrWhiteSpace(drive))
            {
                return true;
            }

            var prefix = drive.Trim();

            if (prefix.Length == 1 && char.IsLetter(prefix[0]))
            {
                prefix += ":";
            }

            return (path ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        public bool IsLogFile
        {
            get
            {
                return string.Equals(FileType, FileTypeLog, StringComparison.OrdinalIgnoreCase);
            }
        }

        public static List<DatabaseFileInfo> FromDataTable(DataTable table)
        {
            var returnValue = new List<DatabaseFileInfo>();

            if (table == null)
            {
                return returnValue;
            }

            foreach (DataRow row in table.Rows)
            {
                returnValue.Add(new DatabaseFileInfo
                {
                    DatabaseName = GetString(row, DatabaseFileQueries.ColumnDatabaseName),
                    FileName = GetString(row, DatabaseFileQueries.ColumnFileName),
                    FileType = GetString(row, DatabaseFileQueries.ColumnFileType),
                    SizeInMegabytes = GetDecimal(row, DatabaseFileQueries.ColumnSizeInMegabytes),
                    RecoveryModel = GetString(row, DatabaseFileQueries.ColumnRecoveryModel),
                    LogReuseWait = GetString(row, DatabaseFileQueries.ColumnLogReuseWait),
                    State = GetString(row, DatabaseFileQueries.ColumnState),
                    IsReadOnly = GetDecimal(row, DatabaseFileQueries.ColumnIsReadOnly) != 0,
                    PhysicalName = GetString(row, DatabaseFileQueries.ColumnPhysicalName),
                    EngineEdition = (int)GetDecimal(row, DatabaseFileQueries.ColumnEngineEdition),
                    IsInAvailabilityGroup = GetDecimal(row, DatabaseFileQueries.ColumnIsInAvailabilityGroup) != 0
                });
            }

            return returnValue;
        }

        private static string GetString(DataRow row, string columnName)
        {
            if (row.Table.Columns.Contains(columnName) == false || row.IsNull(columnName))
            {
                return string.Empty;
            }

            return Convert.ToString(row[columnName], CultureInfo.InvariantCulture);
        }

        private static decimal GetDecimal(DataRow row, string columnName)
        {
            if (row.Table.Columns.Contains(columnName) == false || row.IsNull(columnName))
            {
                return 0;
            }

            return Convert.ToDecimal(row[columnName], CultureInfo.InvariantCulture);
        }
    }
}
