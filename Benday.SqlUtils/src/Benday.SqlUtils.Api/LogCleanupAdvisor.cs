using System;
using System.Collections.Generic;
using System.Linq;

namespace Benday.SqlUtils.Api
{
    /// <summary>
    /// What can be done about one transaction log file.
    /// </summary>
    public enum LogCleanupAction
    {
        /// <summary>The log is under the size worth bothering with.</summary>
        None,

        /// <summary>The log can be truncated as it is, so a shrink will free the space.</summary>
        Shrink,

        /// <summary>The log is waiting for a log backup that nothing is taking.</summary>
        BackupLogOrSwitchToSimple,

        /// <summary>Something else is holding the log, and shrinking will not help yet.</summary>
        Blocked
    }

    /// <summary>
    /// One log file and what to do about it.
    /// </summary>
    public class LogCleanupSuggestion
    {
        public DatabaseFileInfo File { get; set; }
        public LogCleanupAction Action { get; set; }
        public string Suggestion { get; set; } = string.Empty;

        /// <summary>
        /// The most a shrink to the target size could give back. Zero when the log is
        /// blocked or already small.
        /// </summary>
        public decimal CanFreeInMegabytes { get; set; }
    }

    /// <summary>
    /// A volume that holds database files.
    /// </summary>
    public class VolumeUsage
    {
        public string MountPoint { get; set; } = string.Empty;
        public decimal TotalInMegabytes { get; set; }
        public decimal FreeInMegabytes { get; set; }
        public decimal DataInMegabytes { get; set; }
        public decimal LogInMegabytes { get; set; }

        public decimal FreePercent
        {
            get
            {
                return TotalInMegabytes <= 0
                    ? 0
                    : Math.Round(FreeInMegabytes * 100 / TotalInMegabytes, 1);
            }
        }
    }

    /// <summary>
    /// Works out which transaction logs are worth cleaning up and how.
    /// </summary>
    public class LogCleanupAdvisor
    {
        public const int DefaultMinimumSizeInMegabytes = 1024;

        /// <summary>
        /// A log waiting on a log backup that is no fuller than this has been backed up
        /// recently, so the advice is about where the log in use sits, not about backups.
        /// </summary>
        public const decimal MostlyEmptyPercent = 25;

        /// <summary>
        /// Logs at or below this size are left alone, and it is the size a shrink aims for.
        /// </summary>
        public int MinimumSizeInMegabytes { get; set; } = DefaultMinimumSizeInMegabytes;

        /// <summary>
        /// One suggestion per log file, largest first.
        /// </summary>
        public List<LogCleanupSuggestion> GetSuggestions(IEnumerable<DatabaseFileInfo> files)
        {
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            return files
                .Where(x => x.IsLogFile)
                .OrderByDescending(x => x.SizeInMegabytes)
                .ThenBy(x => x.DatabaseName, StringComparer.OrdinalIgnoreCase)
                .Select(GetSuggestion)
                .ToList();
        }

        private LogCleanupSuggestion GetSuggestion(DatabaseFileInfo file)
        {
            var returnValue = new LogCleanupSuggestion { File = file };

            if (file.SizeInMegabytes <= MinimumSizeInMegabytes)
            {
                return returnValue;
            }

            if (string.Equals(file.State, "ONLINE", StringComparison.OrdinalIgnoreCase) == false)
            {
                return Blocked(returnValue, $"Database is {file.State}");
            }

            if (file.IsReadOnly)
            {
                return Blocked(returnValue, "Database is read-only");
            }

            var canFree = file.SizeInMegabytes - MinimumSizeInMegabytes;

            switch ((file.LogReuseWait ?? string.Empty).ToUpperInvariant())
            {
                case "":
                case "NOTHING":
                case "CHECKPOINT":
                    returnValue.Action = LogCleanupAction.Shrink;
                    returnValue.Suggestion = "Shrink it";
                    returnValue.CanFreeInMegabytes = canFree;
                    return returnValue;

                case "LOG_BACKUP":
                    returnValue.CanFreeInMegabytes = canFree;

                    if (file.HasManagedBackups)
                    {
                        returnValue.Action = LogCleanupAction.Shrink;
                        returnValue.Suggestion = "Shrink it (Azure backs up the log)";
                    }
                    else if (file.IsInAvailabilityGroup)
                    {
                        returnValue.Action = LogCleanupAction.BackupLogOrSwitchToSimple;
                        returnValue.Suggestion =
                            "No log backups: back up the log, then shrink (availability group, so it must stay FULL)";
                    }
                    else if (file.LogUsedPercent.HasValue &&
                        file.LogUsedPercent.Value <= MostlyEmptyPercent)
                    {
                        // already backed up, or it would not be this empty
                        returnValue.Action = LogCleanupAction.BackupLogOrSwitchToSimple;
                        returnValue.Suggestion =
                            "Mostly empty, but the part in use may be at the end of the file: " +
                            "check with cleanuplog --whatif";
                    }
                    else
                    {
                        returnValue.Action = LogCleanupAction.BackupLogOrSwitchToSimple;
                        returnValue.Suggestion =
                            "No log backups: back up the log or switch to SIMPLE, then shrink";
                    }

                    return returnValue;

                default:
                    return Blocked(returnValue, GetBlockingReason(file.LogReuseWait));
            }
        }

        /// <summary>
        /// Why a log that is waiting on this cannot be shrunk yet, or null when the wait
        /// is one a checkpoint or a log backup clears.
        /// </summary>
        public static string GetBlockingReason(string logReuseWait)
        {
            switch ((logReuseWait ?? string.Empty).ToUpperInvariant())
            {
                case "":
                case "NOTHING":
                case "CHECKPOINT":
                case "LOG_BACKUP":
                    return null;

                case "ACTIVE_TRANSACTION":
                    return "An open transaction is holding the log: find it with DBCC OPENTRAN";

                case "AVAILABILITY_REPLICA":
                    return "A secondary replica has not caught up: fix synchronization first";

                case "REPLICATION":
                    return "Replication or change data capture has not read the log yet";

                case "ACTIVE_BACKUP_OR_RESTORE":
                    return "A backup or restore is running: try again when it finishes";

                case "DATABASE_MIRRORING":
                    return "Database mirroring is behind: fix the mirror first";

                default:
                    return $"The log is waiting on {logReuseWait}: shrinking will not help yet";
            }
        }

        private static LogCleanupSuggestion Blocked(LogCleanupSuggestion suggestion, string text)
        {
            suggestion.Action = LogCleanupAction.Blocked;
            suggestion.Suggestion = text;
            suggestion.CanFreeInMegabytes = 0;

            return suggestion;
        }

        /// <summary>
        /// Adds up the data and log files on each volume. A file belongs to the volume
        /// with the longest mount point its path starts with.
        /// </summary>
        public static void AssignFilesToVolumes(
            IList<VolumeUsage> volumes, IEnumerable<DatabaseFileInfo> files)
        {
            foreach (var file in files)
            {
                var volume = GetVolume(volumes, file);

                if (volume == null)
                {
                    continue;
                }

                if (file.IsLogFile)
                {
                    volume.LogInMegabytes += file.SizeInMegabytes;
                }
                else
                {
                    volume.DataInMegabytes += file.SizeInMegabytes;
                }
            }
        }

        public static VolumeUsage GetVolume(IEnumerable<VolumeUsage> volumes, DatabaseFileInfo file)
        {
            return volumes
                .Where(x => string.IsNullOrEmpty(x.MountPoint) == false &&
                    file.PhysicalName.StartsWith(x.MountPoint, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.MountPoint.Length)
                .FirstOrDefault();
        }
    }
}
