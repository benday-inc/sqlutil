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

        private bool _SwitchedADatabaseToSimple;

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

        /// <summary>
        /// Truncate the log by switching the database to the SIMPLE recovery model
        /// instead of backing the log up. Needs no backup space, and discards the log:
        /// point-in-time recovery is lost until the next full backup.
        /// </summary>
        public bool SwitchToSimple { get; set; }

        /// <summary>
        /// With <see cref="SwitchToSimple"/>, leave the database in SIMPLE rather than
        /// switching it back to the recovery model it had.
        /// </summary>
        public bool KeepSimple { get; set; }

        /// <summary>
        /// Add WITH COMPRESSION to the backups. Not every edition supports it.
        /// </summary>
        public bool CompressBackup { get; set; }

        /// <summary>
        /// Only log files on this drive or under this folder. Blank for all of them.
        /// </summary>
        public string Drive { get; set; } = string.Empty;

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

            _SwitchedADatabaseToSimple = false;

            var databases = files
                .Where(x => x.IsLogFile && x.IsOnDrive(Drive))
                .GroupBy(x => x.DatabaseName, StringComparer.OrdinalIgnoreCase)
                .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var database in databases)
            {
                AppendDatabase(builder, database.Key, database.ToList());
            }

            if (_SwitchedADatabaseToSimple)
            {
                builder.Insert(0,
                    "-- This script truncates logs by switching databases to the SIMPLE recovery model." + Environment.NewLine +
                    "-- That discards the log: point-in-time recovery is lost until the next full backup," + Environment.NewLine +
                    "-- and it breaks log shipping and database mirroring. Do not run it on a database" + Environment.NewLine +
                    "-- that uses either." + Environment.NewLine + Environment.NewLine);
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

            var viaSimple = SwitchToSimple && isSimple == false &&
                first.HasManagedBackups == false && first.IsInAvailabilityGroup == false;

            if (SwitchToSimple && isSimple == false && first.IsInAvailabilityGroup)
            {
                builder.AppendLine(
                    "-- In an availability group, which needs FULL recovery, so the log is " +
                    "backed up rather than switching to SIMPLE.");
            }

            if (viaSimple)
            {
                _SwitchedADatabaseToSimple = true;

                builder.AppendLine("USE [master];");
                builder.AppendLine($"ALTER DATABASE {QuoteName(databaseName)} SET RECOVERY SIMPLE;");
                builder.AppendLine("GO");
            }

            builder.AppendLine($"USE {QuoteName(databaseName)};");

            if (first.HasManagedBackups)
            {
                builder.AppendLine(
                    "-- Azure takes the log backups, so there is no BACKUP LOG to run first.");
            }
            else if (isSimple == false && viaSimple == false)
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

            if (isSimple == false && viaSimple == false && first.HasManagedBackups == false)
            {
                builder.AppendLine(
                    "-- If the file barely shrinks, run the BACKUP LOG and DBCC SHRINKFILE again: " +
                    "the part of the log in use is often at the end of the file.");
            }

            builder.AppendLine("GO");

            if (viaSimple)
            {
                AppendAfterSimple(builder, databaseName, first.RecoveryModel);
            }

            builder.AppendLine();
        }

        private void AppendAfterSimple(StringBuilder builder, string databaseName, string recoveryModel)
        {
            if (KeepSimple)
            {
                builder.AppendLine(
                    $"-- Left in SIMPLE (it was {recoveryModel}). The log now truncates on its own, " +
                    "and restores are to the last full or differential backup only.");
                return;
            }

            builder.AppendLine("USE [master];");
            builder.AppendLine(
                $"ALTER DATABASE {QuoteName(databaseName)} SET RECOVERY {recoveryModel};");
            builder.AppendLine("GO");
            builder.AppendLine(
                $"-- Take a full backup now. Until then {recoveryModel} recovery protects nothing, " +
                "and without log backups afterwards the log will grow again.");

            var directory = string.IsNullOrWhiteSpace(BackupDirectory)
                ? "<backup directory>"
                : GetBackupDirectoryWithSeparator();

            var fileName = GetBackupFileName(databaseName).Replace("_log.trn", ".bak");

            builder.AppendLine(
                $"-- BACKUP DATABASE {QuoteName(databaseName)} TO DISK = " +
                $"{QuoteString(directory + fileName)}{GetBackupOptions()};");
        }

        private string GetBackupOptions()
        {
            return CompressBackup ? " WITH COMPRESSION" : string.Empty;
        }

        private string GetBackupDirectoryWithSeparator()
        {
            var directory = BackupDirectory.Trim();
            var separator = directory.Contains("/") ? "/" : "\\";

            if (directory.EndsWith("/") == false && directory.EndsWith("\\") == false)
            {
                directory += separator;
            }

            return directory;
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
                    $"{QuoteString("<backup directory>" + GetBackupFileName(databaseName))}{GetBackupOptions()};");
            }
            else
            {
                builder.AppendLine(
                    $"BACKUP LOG {QuoteName(databaseName)} TO DISK = " +
                    $"{QuoteString(GetBackupDirectoryWithSeparator() + GetBackupFileName(databaseName))}{GetBackupOptions()};");
            }
        }

        private static string GetBackupFileName(string databaseName)
        {
            return GetSafeFileName(databaseName) + "_log.trn";
        }

        /// <summary>
        /// A database name with anything a file name might not allow replaced.
        /// </summary>
        public static string GetSafeFileName(string databaseName)
        {
            return new string((databaseName ?? string.Empty)
                .Select(x => char.IsLetterOrDigit(x) || x == '-' || x == '_' || x == '.' ? x : '_')
                .ToArray());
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
