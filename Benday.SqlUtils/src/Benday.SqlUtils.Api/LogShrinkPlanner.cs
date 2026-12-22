using System;
using System.Collections.Generic;
using System.Globalization;

namespace Benday.SqlUtils.Api
{
    /// <summary>
    /// Where the part of a transaction log that is in use sits inside the file. A log
    /// file is made of virtual log files (VLFs), and a shrink can only cut the file
    /// back to the end of the last one in use.
    /// </summary>
    public class LogLayout
    {
        public int VirtualLogFileCount { get; set; }
        public int ActiveVirtualLogFileCount { get; set; }

        /// <summary>
        /// How far into the file the last VLF in use ends.
        /// </summary>
        public decimal LastActiveEndInMegabytes { get; set; }
    }

    public enum LogShrinkVerdict
    {
        /// <summary>The file is already at or under the target size.</summary>
        NothingToDo,

        /// <summary>A shrink run now should reach the target.</summary>
        ShrinkNow,

        /// <summary>
        /// The log in use is too far into the file. It has to move to the start, by a
        /// log backup or a checkpoint, before a shrink can release the rest.
        /// </summary>
        MoveActiveLogFirst,

        /// <summary>Something is holding the log, and nothing here will free it.</summary>
        Blocked
    }

    public class LogShrinkOptions
    {
        public const int DefaultMaximumPasses = 4;

        public int TargetSizeInMegabytes { get; set; } = LogCleanupAdvisor.DefaultMinimumSizeInMegabytes;
        public string BackupDirectory { get; set; } = string.Empty;
        public bool CompressBackup { get; set; }
        public bool SwitchToSimple { get; set; }
        public bool KeepSimple { get; set; }
        public int MaximumPasses { get; set; } = DefaultMaximumPasses;

        /// <summary>
        /// Goes into the log backup file names, so two runs do not write to the same file.
        /// </summary>
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// Whether one log file can be shrunk, and the statements that would do it.
    /// </summary>
    public class LogShrinkPlan
    {
        public DatabaseFileInfo File { get; set; }
        public LogLayout Layout { get; set; }
        public LogShrinkOptions Options { get; set; }

        public LogShrinkVerdict Verdict { get; set; }

        /// <summary>What was found, in a sentence or two.</summary>
        public string Finding { get; set; } = string.Empty;

        /// <summary>
        /// The size a shrink run right now could reach, or null when the server does
        /// not say where the log in use is.
        /// </summary>
        public decimal? ShrinkNowWouldReachInMegabytes { get; set; }

        /// <summary>
        /// Why the plan cannot be run as asked, or empty when it can.
        /// </summary>
        public string Problem { get; set; } = string.Empty;

        public bool CanRun
        {
            get
            {
                return string.IsNullOrEmpty(Problem) &&
                    (Verdict == LogShrinkVerdict.ShrinkNow ||
                     Verdict == LogShrinkVerdict.MoveActiveLogFirst);
            }
        }

        /// <summary>The database is switched to SIMPLE for the shrink.</summary>
        public bool UsesSimpleRecovery { get; set; }

        /// <summary>Later passes take a log backup to move the log in use.</summary>
        public bool UsesLogBackup { get; set; }

        /// <summary>How many times the pass may run. One when nothing can move the log in use.</summary>
        public int MaximumPasses { get; set; } = 1;

        /// <summary>Run once, before the first pass.</summary>
        public List<string> Before { get; } = new List<string>();

        /// <summary>Run once, after the last pass, even when a pass fails.</summary>
        public List<string> After { get; } = new List<string>();

        public List<string> Notes { get; } = new List<string>();

        /// <summary>
        /// The statements for one pass, counted from 1.
        /// </summary>
        public List<string> GetPass(int pass)
        {
            var returnValue = new List<string> { "CHECKPOINT;" };

            // the first pass of a log that can shrink as it is needs no backup
            if (UsesLogBackup && (pass > 1 || Verdict == LogShrinkVerdict.MoveActiveLogFirst))
            {
                returnValue.Add(GetLogBackupStatement(pass));
            }

            returnValue.Add(
                $"DBCC SHRINKFILE ({LogTruncateScriptGenerator.QuoteString(File.FileName)}, " +
                $"{Options.TargetSizeInMegabytes});");

            return returnValue;
        }

        private string GetLogBackupStatement(int pass)
        {
            var directory = Options.BackupDirectory.Trim();
            var separator = directory.Contains("/") ? "/" : "\\";

            if (directory.EndsWith("/") == false && directory.EndsWith("\\") == false)
            {
                directory += separator;
            }

            var fileName =
                $"{LogTruncateScriptGenerator.GetSafeFileName(File.DatabaseName)}_log_" +
                $"{Options.Timestamp.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}_{pass}.trn";

            return
                $"BACKUP LOG {LogTruncateScriptGenerator.QuoteName(File.DatabaseName)} TO DISK = " +
                $"{LogTruncateScriptGenerator.QuoteString(directory + fileName)}" +
                (Options.CompressBackup ? " WITH COMPRESSION;" : ";");
        }

        /// <summary>
        /// Has the file reached the target? A shrink stops at a VLF boundary, so a file
        /// a little over the target counts.
        /// </summary>
        public bool HasReachedTarget(decimal sizeInMegabytes)
        {
            return sizeInMegabytes <= Options.TargetSizeInMegabytes * 1.1m;
        }
    }

    /// <summary>
    /// Works out whether a log file can be shrunk and what it takes.
    /// </summary>
    public class LogShrinkPlanner
    {
        public LogShrinkPlan CreatePlan(DatabaseFileInfo file, LogLayout layout, LogShrinkOptions options)
        {
            if (file == null)
            {
                throw new ArgumentNullException(nameof(file));
            }

            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            var plan = new LogShrinkPlan { File = file, Layout = layout, Options = options };

            SetVerdict(plan);

            if (plan.Verdict == LogShrinkVerdict.ShrinkNow ||
                plan.Verdict == LogShrinkVerdict.MoveActiveLogFirst)
            {
                SetSteps(plan);
            }

            return plan;
        }

        private static void SetVerdict(LogShrinkPlan plan)
        {
            var file = plan.File;
            var target = plan.Options.TargetSizeInMegabytes;

            if (file.SizeInMegabytes <= target)
            {
                plan.Verdict = LogShrinkVerdict.NothingToDo;
                plan.Finding = $"The file is already at or under {target} MB.";
                return;
            }

            if (string.Equals(file.State, "ONLINE", StringComparison.OrdinalIgnoreCase) == false)
            {
                plan.Verdict = LogShrinkVerdict.Blocked;
                plan.Finding = $"The database is {file.State}.";
                return;
            }

            if (file.IsReadOnly)
            {
                plan.Verdict = LogShrinkVerdict.Blocked;
                plan.Finding = "The database is read-only.";
                return;
            }

            var blockedBy = LogCleanupAdvisor.GetBlockingReason(file.LogReuseWait);

            if (blockedBy != null)
            {
                plan.Verdict = LogShrinkVerdict.Blocked;
                plan.Finding = blockedBy + ".";
                return;
            }

            if (plan.Layout != null)
            {
                var reach = Math.Max(plan.Layout.LastActiveEndInMegabytes, target);

                plan.ShrinkNowWouldReachInMegabytes = reach;

                if (plan.HasReachedTarget(reach))
                {
                    plan.Verdict = LogShrinkVerdict.ShrinkNow;
                    plan.Finding =
                        $"The log in use ends {Format(plan.Layout.LastActiveEndInMegabytes)} MB into the file, " +
                        $"so a shrink can cut it back to about {Format(reach)} MB now.";
                }
                else
                {
                    plan.Verdict = LogShrinkVerdict.MoveActiveLogFirst;
                    plan.Finding =
                        $"The log in use ends {Format(plan.Layout.LastActiveEndInMegabytes)} MB into the file. " +
                        $"A shrink can only cut back to that point, so right now it would reach about " +
                        $"{Format(reach)} MB, not {target} MB. The log in use has to move to the start of the file first.";
                }

                return;
            }

            // no layout: go by what the log is waiting on
            if (string.Equals(file.LogReuseWait, "LOG_BACKUP", StringComparison.OrdinalIgnoreCase) &&
                file.HasManagedBackups == false)
            {
                plan.Verdict = LogShrinkVerdict.MoveActiveLogFirst;
                plan.Finding =
                    "The log is waiting for a log backup. This server does not say where the log in use " +
                    "sits in the file, so how far a shrink would get is not known.";
            }
            else
            {
                plan.Verdict = LogShrinkVerdict.ShrinkNow;
                plan.Finding =
                    "Nothing is holding the log. This server does not say where the log in use sits in " +
                    "the file, so how far a shrink would get is not known.";
            }
        }

        private static void SetSteps(LogShrinkPlan plan)
        {
            var file = plan.File;
            var options = plan.Options;

            var isSimple = string.Equals(file.RecoveryModel, "SIMPLE", StringComparison.OrdinalIgnoreCase);

            // in SIMPLE, and on Azure, a checkpoint is enough to let the log in use move
            var checkpointMovesLog = isSimple || file.HasManagedBackups;

            var maximumPasses = Math.Max(1, options.MaximumPasses);

            if (checkpointMovesLog)
            {
                plan.MaximumPasses = maximumPasses;
                return;
            }

            var databaseName = LogTruncateScriptGenerator.QuoteName(file.DatabaseName);

            if (options.SwitchToSimple || options.KeepSimple)
            {
                if (file.IsInAvailabilityGroup)
                {
                    plan.Problem =
                        "The database is in an availability group, which needs FULL recovery, so it " +
                        "cannot be switched to SIMPLE. Use --backuppath instead.";
                    return;
                }

                plan.UsesSimpleRecovery = true;
                plan.MaximumPasses = maximumPasses;
                plan.Before.Add($"ALTER DATABASE {databaseName} SET RECOVERY SIMPLE;");

                plan.Notes.Add(
                    "Switching to SIMPLE discards the log: point-in-time recovery is lost until the next " +
                    "full backup, and it breaks log shipping and database mirroring.");

                if (options.KeepSimple)
                {
                    plan.Notes.Add(
                        $"The database stays in SIMPLE (it was {file.RecoveryModel}), so the log will not grow back.");
                }
                else
                {
                    plan.After.Add($"ALTER DATABASE {databaseName} SET RECOVERY {file.RecoveryModel};");
                    plan.Notes.Add(
                        $"Take a full backup afterwards. Until then {file.RecoveryModel} recovery protects " +
                        "nothing, and without log backups the log will grow again.");
                }

                return;
            }

            if (string.IsNullOrWhiteSpace(options.BackupDirectory) == false)
            {
                plan.UsesLogBackup = true;
                plan.MaximumPasses = maximumPasses;
                plan.Notes.Add(
                    "Each log backup is kept: together with the last full backup they are what a " +
                    "point-in-time restore needs.");
                return;
            }

            if (plan.Verdict == LogShrinkVerdict.MoveActiveLogFirst)
            {
                plan.Problem =
                    $"Recovery model is {file.RecoveryModel}, so only a log backup moves the log in use. " +
                    "Pass --backuppath <directory on the server> to back the log up, or --switchtosimple " +
                    "to discard it.";
                return;
            }

            // one shrink and nothing else: it can work as things stand
            plan.MaximumPasses = 1;
            plan.Notes.Add(
                "If this does not reach the target, run it again with --backuppath or --switchtosimple.");
        }

        private static string Format(decimal value)
        {
            return value.ToString("N2", CultureInfo.InvariantCulture);
        }
    }
}
