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
                    EngineEdition = (int)GetDecimal(row, DatabaseFileQueries.ColumnEngineEdition)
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
