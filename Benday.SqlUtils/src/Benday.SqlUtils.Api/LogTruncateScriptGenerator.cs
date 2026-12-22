using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Benday.SqlUtils.Api
{
    /// <summary>
    /// Generates a T-SQL script that truncates and shrinks overgrown transaction
    /// log files. The script is only generated, never run.
    /// </summary>
    public class LogTruncateScriptGenerator
    {
        public const int DefaultTargetSizeInMegabytes = 64;

        private static readonly string[] _SystemDatabases =
            new[] { "master", "model", "msdb", "tempdb" };

        /// <summary>
        /// Size each log file is shrunk to. Log files at or below this size are left alone.
        /// </summary>
        public int TargetSizeInMegabytes { get; set; } = DefaultTargetSizeInMegabytes;

        /// <summary>
        /// Directory, as the SQL Server sees it, for log backups of databases that are
        /// not in the SIMPLE recovery model. When blank, the BACKUP LOG statement is
        /// written as a comment with a placeholder.
        /// </summary>
        public string BackupDirectory { get; set; } = string.Empty;

        /// <summary>
        /// Include master, model, msdb and tempdb.
        /// </summary>
        public bool IncludeSystemDatabases { get; set; }

        public string Generate(IEnumerable<DatabaseFileInfo> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            if (TargetSizeInMegabytes < 0)
            {
                throw new InvalidOperationException(
                    $"{nameof(TargetSizeInMegabytes)} cannot be negative.");
            }

            var builder = new StringBuilder();

            var databases = files
                .Where(x => x.IsLogFile)
                .GroupBy(x => x.DatabaseName, StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var database in databases)
            {
                AppendDatabase(builder, database.Key, database.ToList());
            }

            return builder.ToString();
        }

        private void AppendDatabase(
            StringBuilder builder, string databaseName, List<DatabaseFileInfo> logFiles)
        {
            if (IncludeSystemDatabases == false &&
                _SystemDatabases.Contains(databaseName, StringComparer.OrdinalIgnoreCase))
            {
                return;
            }

            var first = logFiles[0];

            if (string.Equals(first.State, "ONLINE", StringComparison.OrdinalIgnoreCase) == false)
            {
                builder.AppendLine($"-- Skipped {QuoteName(databaseName)}: database is {first.State}.");
                builder.AppendLine();
                return;
            }

            if (first.IsReadOnly)
            {
                builder.AppendLine($"-- Skipped {QuoteName(databaseName)}: database is read-only.");
                builder.AppendLine();
                return;
            }

            var oversized = logFiles
                .Where(x => x.SizeInMegabytes > TargetSizeInMegabytes)
                .ToList();

            if (oversized.Count == 0)
            {
                return;
            }

            var isSimple = string.Equals(
                first.RecoveryModel, "SIMPLE", StringComparison.OrdinalIgnoreCase);

            builder.AppendLine(
                $"-- {QuoteName(databaseName)}: recovery model {first.RecoveryModel}, " +
                $"log reuse wait {first.LogReuseWait}");

            if (first.EngineEdition == 5)
            {
                builder.AppendLine(
                    "-- Azure SQL Database: USE cannot switch databases, so run this batch " +
                    "while connected to this database.");
            }

            builder.AppendLine($"USE {QuoteName(databaseName)};");

            if (first.HasManagedBackups)
            {
                builder.AppendLine(
                    "-- Azure takes the log backups, so there is no BACKUP LOG to run first.");
            }
            else if (isSimple == false)
            {
                AppendLogBackup(builder, databaseName, first.RecoveryModel);
            }

            builder.AppendLine("CHECKPOINT;");

            foreach (var file in oversized)
            {
                builder.AppendLine(
                    $"DBCC SHRINKFILE ({QuoteString(file.FileName)}, {TargetSizeInMegabytes}); " +
                    $"-- currently {file.SizeInMegabytes.ToString("0.00", CultureInfo.InvariantCulture)} MB");
            }

            builder.AppendLine("GO");
            builder.AppendLine();
        }

        private void AppendLogBackup(StringBuilder builder, string databaseName, string recoveryModel)
        {
            builder.AppendLine(
                $"-- Recovery model is {recoveryModel}: the log is only truncated by a log backup.");

            if (string.IsNullOrWhiteSpace(BackupDirectory))
            {
                builder.AppendLine(
                    "-- Set a backup path and uncomment, or the shrink will free little or nothing.");
                builder.AppendLine(
                    $"-- BACKUP LOG {QuoteName(databaseName)} TO DISK = " +
                    $"{QuoteString("<backup directory>" + GetBackupFileName(databaseName))};");
            }
            else
            {
                var directory = BackupDirectory.Trim();
                var separator = directory.Contains("/") ? "/" : "\\";

                if (directory.EndsWith("/") == false && directory.EndsWith("\\") == false)
                {
                    directory += separator;
                }

                builder.AppendLine(
                    $"BACKUP LOG {QuoteName(databaseName)} TO DISK = " +
                    $"{QuoteString(directory + GetBackupFileName(databaseName))};");
            }
        }

        private static string GetBackupFileName(string databaseName)
        {
            var safeName = new string(databaseName
                .Select(x => char.IsLetterOrDigit(x) || x == '-' || x == '_' || x == '.' ? x : '_')
                .ToArray());

            return safeName + "_log.trn";
        }

        /// <summary>
        /// Quote an identifier the way T-SQL's QUOTENAME() does.
        /// </summary>
        public static string QuoteName(string name)
        {
            return "[" + (name ?? string.Empty).Replace("]", "]]") + "]";
        }

        /// <summary>
        /// Quote a value as a T-SQL unicode string literal.
        /// </summary>
        public static string QuoteString(string value)
        {
            return "N'" + (value ?? string.Empty).Replace("'", "''") + "'";
        }
    }
}
