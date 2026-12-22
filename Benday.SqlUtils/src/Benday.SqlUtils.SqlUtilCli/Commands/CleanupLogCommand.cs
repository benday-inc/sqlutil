using System.Globalization;
using Benday.CommandsFramework;
using Benday.SqlUtils.Api;
using Microsoft.Data.SqlClient;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "cleanuplog",
    Description = "Check whether a database's transaction log can be shrunk, then shrink it. With --whatif it only reports what it found and what it would run.",
    Category = "Schema")]
public class CleanupLogCommand : DatabaseCommandBase
{
    private const string ArgDatabase = "database";
    private const string ArgWhatIf = "whatif";
    private const string ArgTargetSize = "targetsizemb";
    private const string ArgBackupPath = "backuppath";
    private const string ArgCompressBackup = "compressbackup";
    private const string ArgSwitchToSimple = "switchtosimple";
    private const string ArgKeepSimple = "keepsimple";
    private const string ArgMaxPasses = "maxpasses";

    public CleanupLogCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        var args = new ArgumentCollection();
        AddConnectionArguments(args);

        args.AddString(ArgDatabase)
            .WithDescription("Database whose transaction log to clean up");
        args.AddBoolean(ArgWhatIf)
            .AsNotRequired()
            .AllowEmptyValue()
            .WithDescription("Only report what was found and what would be run. Changes nothing.");
        args.AddInt32(ArgTargetSize)
            .AsNotRequired()
            .WithDescription("Size in MB to shrink the log file to")
            .WithDefaultValue(LogCleanupAdvisor.DefaultMinimumSizeInMegabytes);
        args.AddString(ArgBackupPath)
            .AsNotRequired()
            .WithDescription("Directory on the SQL Server for log backups. Needed for a database in the FULL or BULK_LOGGED recovery model unless switchtosimple is used.");
        args.AddBoolean(ArgCompressBackup)
            .AsNotRequired()
            .AllowEmptyValue()
            .WithDescription("Take the log backups WITH COMPRESSION");
        args.AddBoolean(ArgSwitchToSimple)
            .AsNotRequired()
            .AllowEmptyValue()
            .WithDescription("Switch the database to SIMPLE recovery for the shrink and back afterwards, instead of backing up the log. Discards the log: point-in-time recovery is lost until the next full backup.");
        args.AddBoolean(ArgKeepSimple)
            .AsNotRequired()
            .AllowEmptyValue()
            .WithDescription("Like switchtosimple, but leave the database in SIMPLE recovery");
        args.AddInt32(ArgMaxPasses)
            .AsNotRequired()
            .WithDescription("How many times to back up (or checkpoint) and shrink before giving up")
            .WithDefaultValue(LogShrinkOptions.DefaultMaximumPasses);

        return args;
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var databaseName = Arguments.GetStringValue(ArgDatabase);
        var whatIf = GetFlag(ArgWhatIf);

        var options = new LogShrinkOptions
        {
            TargetSizeInMegabytes = Arguments.HasValue(ArgTargetSize)
                ? Arguments.GetInt32Value(ArgTargetSize)
                : LogCleanupAdvisor.DefaultMinimumSizeInMegabytes,
            BackupDirectory = Arguments.HasValue(ArgBackupPath)
                ? Arguments.GetStringValue(ArgBackupPath)
                : string.Empty,
            CompressBackup = GetFlag(ArgCompressBackup),
            SwitchToSimple = GetFlag(ArgSwitchToSimple),
            KeepSimple = GetFlag(ArgKeepSimple),
            MaximumPasses = Arguments.HasValue(ArgMaxPasses)
                ? Arguments.GetInt32Value(ArgMaxPasses)
                : LogShrinkOptions.DefaultMaximumPasses
        };

        if (options.TargetSizeInMegabytes < 1)
        {
            throw new KnownException($"--{ArgTargetSize} must be 1 or more.");
        }

        if (options.MaximumPasses < 1)
        {
            throw new KnownException($"--{ArgMaxPasses} must be 1 or more.");
        }

        var serverUtility = CreateDatabaseUtility();

        var logFiles = GetLogFiles(serverUtility, databaseName);

        // statements run while connected to the database itself, so there is no USE,
        // which Azure SQL Database does not allow
        var databaseUtility = serverUtility.ForDatabase(logFiles[0].DatabaseName);

        var planner = new LogShrinkPlanner();
        var failed = false;
        var anythingToRun = false;

        foreach (var file in logFiles)
        {
            var plan = planner.CreatePlan(file, databaseUtility.GetLogLayout(file.FileName), options);

            WriteFindings(plan);

            if (plan.CanRun == false)
            {
                WriteLine(string.IsNullOrEmpty(plan.Problem)
                    ? "Nothing to run."
                    : $"Cannot shrink as asked: {plan.Problem}");
                WriteLine();

                failed = failed || plan.Verdict != LogShrinkVerdict.NothingToDo;

                continue;
            }

            anythingToRun = true;

            WritePlan(plan, whatIf);

            if (whatIf)
            {
                continue;
            }

            if (Run(plan, serverUtility, databaseUtility) == false)
            {
                failed = true;
            }
        }

        if (whatIf)
        {
            WriteLine(anythingToRun
                ? "What-if: nothing was run. Run it again without --whatif to do it."
                : "What-if: nothing was run.");
        }
        else if (failed)
        {
            throw new KnownException("The log was not shrunk to the target size.");
        }

        return Task.CompletedTask;
    }

    private static List<DatabaseFileInfo> GetLogFiles(SqlServerDatabaseUtility utility, string databaseName)
    {
        var files = DatabaseFileInfo.FromDataTable(utility.GetDatabaseFiles(databaseName))
            .Where(x => x.IsLogFile)
            .ToList();

        if (files.Count == 0)
        {
            throw new KnownException($"Database '{databaseName}' was not found, or it has no log file.");
        }

        var usedPercent = utility.GetLogUsedPercentByDatabase();

        foreach (var file in files)
        {
            if (usedPercent.TryGetValue(file.DatabaseName, out var value))
            {
                file.LogUsedPercent = value;
            }
        }

        return files;
    }

    private void WriteFindings(LogShrinkPlan plan)
    {
        var file = plan.File;

        WriteLine($"{file.FileName} in database {file.DatabaseName}");
        WriteLine($"  File:            {file.PhysicalName}");

        var size = $"  Size:            {Format(file.SizeInMegabytes)} MB";

        if (file.LogUsedPercent.HasValue)
        {
            size +=
                $", {file.LogUsedPercent.Value.ToString("0.0", CultureInfo.InvariantCulture)}% in use " +
                $"(about {Format(file.SizeInMegabytes * file.LogUsedPercent.Value / 100)} MB)";
        }

        WriteLine(size);
        WriteLine($"  Recovery model:  {file.RecoveryModel}, log reuse wait {file.LogReuseWait}");

        if (plan.Layout != null)
        {
            WriteLine(
                $"  Log in use ends: {Format(plan.Layout.LastActiveEndInMegabytes)} MB into the file " +
                $"({plan.Layout.ActiveVirtualLogFileCount} of {plan.Layout.VirtualLogFileCount} virtual log files in use)");
        }

        WriteLine($"  Target size:     {plan.Options.TargetSizeInMegabytes} MB");
        WriteLine();
        WriteLine(plan.Finding);
        WriteLine();
    }

    private void WritePlan(LogShrinkPlan plan, bool whatIf)
    {
        WriteLine(whatIf ? "It would run:" : "Plan:");

        foreach (var statement in plan.Before)
        {
            WriteLine($"  {statement}");
        }

        if (plan.MaximumPasses == 1)
        {
            foreach (var statement in plan.GetPass(1))
            {
                WriteLine($"  {statement}");
            }
        }
        else
        {
            WriteLine(
                $"  Up to {plan.MaximumPasses} times, stopping when the file is down to about " +
                $"{plan.Options.TargetSizeInMegabytes} MB:");

            // the last pass has every statement a pass can have
            foreach (var statement in plan.GetPass(plan.MaximumPasses))
            {
                WriteLine($"    {statement}");
            }

            if (plan.UsesLogBackup)
            {
                WriteLine("    (each log backup goes to its own file, numbered by pass)");
            }
        }

        foreach (var statement in plan.After)
        {
            WriteLine($"  {statement}");
        }

        foreach (var note in plan.Notes)
        {
            WriteLine($"  Note: {note}");
        }

        WriteLine();
    }

    /// <summary>
    /// Runs the plan. True when the file reached the target.
    /// </summary>
    private bool Run(
        LogShrinkPlan plan, SqlServerDatabaseUtility serverUtility, SqlServerDatabaseUtility databaseUtility)
    {
        var size = plan.File.SizeInMegabytes;
        var reached = false;
        var atSmallest = false;
        var passesWithoutProgress = 0;
        var passesRun = 0;

        try
        {
            Execute(databaseUtility, plan.Before);

            try
            {
                for (var pass = 1; pass <= plan.MaximumPasses; pass++)
                {
                    if (plan.MaximumPasses > 1)
                    {
                        WriteLine($"Pass {pass} of up to {plan.MaximumPasses}:");
                    }

                    Execute(databaseUtility, plan.GetPass(pass));

                    passesRun = pass;

                    var sizeBefore = size;

                    size = GetCurrentSize(serverUtility, plan.File) ?? size;

                    WriteLine($"  Log file is now {Format(size)} MB.");

                    if (plan.HasReachedTarget(size))
                    {
                        reached = true;
                        break;
                    }

                    // a log file keeps at least two virtual log files, whatever the target
                    var layout = databaseUtility.GetLogLayout(plan.File.FileName);

                    if (layout != null && layout.VirtualLogFileCount <= 2)
                    {
                        atSmallest = true;
                        break;
                    }

                    passesWithoutProgress = size < sizeBefore ? 0 : passesWithoutProgress + 1;

                    // the first pass often frees nothing; two in a row means it is stuck
                    if (passesWithoutProgress >= 2)
                    {
                        break;
                    }
                }
            }
            finally
            {
                // put the recovery model back even when a pass failed
                Execute(databaseUtility, plan.After);
            }
        }
        catch (SqlException ex)
        {
            throw new KnownException($"SQL Server refused a statement: {ex.Message}");
        }

        WriteLine();

        var freed = plan.File.SizeInMegabytes - size;

        if (reached)
        {
            WriteLine(
                $"Done. {plan.File.FileName} went from {Format(plan.File.SizeInMegabytes)} MB to " +
                $"{Format(size)} MB ({Format(freed)} MB freed).");
        }
        else if (atSmallest)
        {
            reached = true;

            WriteLine(
                $"Done. {plan.File.FileName} went from {Format(plan.File.SizeInMegabytes)} MB to " +
                $"{Format(size)} MB ({Format(freed)} MB freed). That is as small as this file gets: " +
                "it is down to two virtual log files, the fewest a log can have.");
        }
        else
        {
            WriteLine(
                $"{plan.File.FileName} is at {Format(size)} MB after {passesRun} pass(es) " +
                $"({Format(freed)} MB freed), not the {plan.Options.TargetSizeInMegabytes} MB asked for.");
            WriteLine("Run it again with --whatif to see what is holding it.");
        }

        foreach (var note in plan.Notes)
        {
            WriteLine($"Note: {note}");
        }

        WriteLine();

        return reached;
    }

    private void Execute(SqlServerDatabaseUtility utility, List<string> statements)
    {
        if (statements.Count == 0)
        {
            return;
        }

        utility.ExecuteStatements(
            statements,
            statement => WriteLine($"  > {statement}"),
            message => WriteLine($"    {message}"));
    }

    private static decimal? GetCurrentSize(SqlServerDatabaseUtility utility, DatabaseFileInfo file)
    {
        return DatabaseFileInfo.FromDataTable(utility.GetDatabaseFiles(file.DatabaseName))
            .Where(x => x.IsLogFile &&
                string.Equals(x.FileName, file.FileName, StringComparison.OrdinalIgnoreCase))
            .Select(x => (decimal?)x.SizeInMegabytes)
            .FirstOrDefault();
    }

    private static string Format(decimal value)
    {
        return value.ToString("N2", CultureInfo.InvariantCulture);
    }
}
