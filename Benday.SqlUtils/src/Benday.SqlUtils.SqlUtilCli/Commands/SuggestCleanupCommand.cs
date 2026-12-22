using System.Data;
using System.Globalization;
using Benday.CommandsFramework;
using Benday.CommandsFramework.DataFormatting;
using Benday.SqlUtils.Api;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "suggestcleanup",
    Description = "Show how full the disks are, which transaction logs are using the space, and what to do about each. Changes nothing.",
    Category = "Schema")]
[RowAction("Check shrink", Command = "cleanuplog",
    Arguments = ["database={database_name}", "whatif=true"], Table = LogFilesTableName)]
[RowAction("Truncate script", Command = "generatetruncatescript",
    Arguments = ["database={database_name}"], Table = LogFilesTableName)]
public class SuggestCleanupCommand : DatabaseCommandBase
{
    public const string LogFilesTableName = "Log files";

    private const string ArgMinSize = "minsizemb";
    private const string ArgDrive = "drive";

    public SuggestCleanupCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        var args = new ArgumentCollection();
        AddConnectionArguments(args);

        args.AddInt32(ArgMinSize)
            .AsNotRequired()
            .WithDescription("Log files larger than this many MB get a suggestion, and it is the size a shrink would aim for")
            .WithDefaultValue(LogCleanupAdvisor.DefaultMinimumSizeInMegabytes);
        args.AddString(ArgDrive)
            .AsNotRequired()
            .WithDescription("Only log files on this drive or under this folder (e.g. E or E:\\sql-log)");

        return args;
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var minimumSize = Arguments.HasValue(ArgMinSize)
            ? Arguments.GetInt32Value(ArgMinSize)
            : LogCleanupAdvisor.DefaultMinimumSizeInMegabytes;

        if (minimumSize < 0)
        {
            throw new KnownException($"--{ArgMinSize} cannot be negative.");
        }

        var drive = Arguments.HasValue(ArgDrive) ? Arguments.GetStringValue(ArgDrive) : string.Empty;

        var util = CreateDatabaseUtility();

        var unreachable = new List<string>();

        var allFiles = DatabaseFileInfo.FromDataTable(util.GetDatabaseFiles(null, unreachable));

        if (allFiles.Count == 0)
        {
            throw new KnownException("No database files found.");
        }

        var usedPercent = util.GetLogUsedPercentByDatabase();

        foreach (var file in allFiles.Where(x => x.IsLogFile))
        {
            if (usedPercent.TryGetValue(file.DatabaseName, out var value))
            {
                file.LogUsedPercent = value;
            }
        }

        var volumes = GetVolumes(util, allFiles);

        WriteVolumes(volumes, drive);

        var advisor = new LogCleanupAdvisor { MinimumSizeInMegabytes = minimumSize };

        var suggestions = advisor.GetSuggestions(allFiles.Where(x => x.IsOnDrive(drive)));

        if (suggestions.Count == 0)
        {
            WriteLine(string.IsNullOrWhiteSpace(drive)
                ? "No log files found."
                : $"No log files found on '{drive}'.");
        }
        else
        {
            WriteLogFiles(suggestions, volumes);
            WriteNextSteps(suggestions, minimumSize, drive);
        }

        WriteUnreachableDatabases(unreachable);

        return Task.CompletedTask;
    }

    private static List<VolumeUsage> GetVolumes(
        SqlServerDatabaseUtility util, List<DatabaseFileInfo> files)
    {
        var returnValue = new List<VolumeUsage>();

        var table = util.GetVolumes();

        if (table == null)
        {
            return returnValue;
        }

        foreach (DataRow row in table.Rows)
        {
            returnValue.Add(new VolumeUsage
            {
                MountPoint = row[DatabaseFileQueries.ColumnVolumeMountPoint].ToString() ?? string.Empty,
                TotalInMegabytes = Convert.ToDecimal(
                    row[DatabaseFileQueries.ColumnVolumeTotalMegabytes], CultureInfo.InvariantCulture),
                FreeInMegabytes = Convert.ToDecimal(
                    row[DatabaseFileQueries.ColumnVolumeFreeMegabytes], CultureInfo.InvariantCulture)
            });
        }

        LogCleanupAdvisor.AssignFilesToVolumes(returnValue, files);

        return returnValue;
    }

    private void WriteVolumes(List<VolumeUsage> volumes, string drive)
    {
        var shown = volumes
            .Where(x => DatabaseFileInfo.IsPathOnDrive(x.MountPoint, drive))
            .OrderBy(x => x.FreePercent)
            .ToList();

        if (shown.Count == 0)
        {
            if (volumes.Count == 0)
            {
                WriteLine("Disk free space is not available from this server.");
                WriteLine();
            }

            return;
        }

        WriteLine("Volumes holding database files, fullest first:");
        WriteLine();

        WriteTable(CommandTable.From(shown, "Volumes")
            .Column("volume", x => x.MountPoint).AsKey()
            .Column("total_mb", x => x.TotalInMegabytes).WithFormat("0.00")
            .Column("free_mb", x => x.FreeInMegabytes).WithFormat("0.00")
            .Column("free_pct", x => x.FreePercent).WithFormat("0.0")
            .Column("data_mb", x => x.DataInMegabytes).WithFormat("0.00")
            .Column("log_mb", x => x.LogInMegabytes).WithFormat("0.00"));

        WriteLine();
    }

    private void WriteLogFiles(List<LogCleanupSuggestion> suggestions, List<VolumeUsage> volumes)
    {
        WriteLine("Transaction log files, largest first:");
        WriteLine();

        var table = new CommandTable(LogFilesTableName);

        table.AddColumn("database_name");
        table.AddColumn("file_name");
        table.AddColumn("size_mb").WithFormat("0.00");
        table.AddColumn("used_pct").WithFormat("0.0");
        table.AddColumn("can_free_mb").WithFormat("0.00");
        table.AddColumn("recovery_model");
        table.AddColumn("log_reuse_wait");
        table.AddColumn("volume");
        table.AddColumn("suggestion");
        table.AddColumn("physical_name").Hidden();

        foreach (var item in suggestions)
        {
            table.AddRow(
                item.File.DatabaseName,
                item.File.FileName,
                item.File.SizeInMegabytes,
                item.File.LogUsedPercent,
                item.CanFreeInMegabytes,
                item.File.RecoveryModel,
                item.File.LogReuseWait,
                LogCleanupAdvisor.GetVolume(volumes, item.File)?.MountPoint,
                item.Suggestion,
                item.File.PhysicalName);
        }

        WriteTable(table);

        WriteLine();
    }

    private void WriteNextSteps(List<LogCleanupSuggestion> suggestions, int minimumSize, string drive)
    {
        var actionable = suggestions
            .Where(x => x.Action == LogCleanupAction.Shrink ||
                x.Action == LogCleanupAction.BackupLogOrSwitchToSimple)
            .ToList();

        var blocked = suggestions.Count(x => x.Action == LogCleanupAction.Blocked);

        if (actionable.Count == 0)
        {
            WriteLine(blocked == 0
                ? $"No log file is larger than {minimumSize} MB. Nothing to clean up."
                : $"{blocked} log file(s) over {minimumSize} MB cannot be shrunk yet. See the suggestion column.");

            return;
        }

        var canFree = actionable.Sum(x => x.CanFreeInMegabytes);

        WriteLine(
            $"Up to {canFree.ToString("N2", CultureInfo.InvariantCulture)} MB can be freed " +
            $"from {actionable.Count} log file(s) by shrinking them to {minimumSize} MB.");

        if (blocked > 0)
        {
            WriteLine($"{blocked} more cannot be shrunk yet. See the suggestion column.");
        }

        WriteLine();

        var command =
            $"sqlutil generatetruncatescript{GetConnectionArgumentsForDisplay()} --targetsizemb {minimumSize}";

        if (string.IsNullOrWhiteSpace(drive) == false)
        {
            command += $" --drive {drive}";
        }

        if (actionable.All(x => x.Action == LogCleanupAction.Shrink))
        {
            WriteLine("Generate the script (it is not run for you):");
            WriteLine($"  {command}");
            WriteLine();
            WriteLine("Or check one log and shrink it from here:");
            WriteLine($"  sqlutil cleanuplog{GetConnectionArgumentsForDisplay()} --database <name> --targetsizemb {minimumSize} --whatif");

            return;
        }

        WriteLine("These databases are in FULL recovery and nothing is backing up their logs,");
        WriteLine("so a log has to be truncated before a shrink frees anything. Two ways to");
        WriteLine("generate the script (it is not run for you):");
        WriteLine();
        WriteLine("  Keep point-in-time recovery. Needs backup space on another drive:");
        WriteLine($"    {command} --backuppath <directory> --compressbackup");
        WriteLine();
        WriteLine("  Fastest, needs no space. Discards the log, so take a full backup afterwards:");
        WriteLine($"    {command} --switchtosimple");
        WriteLine();
        WriteLine("The logs will grow back unless log backups are scheduled or the databases");
        WriteLine("stay in SIMPLE (--keepsimple).");
        WriteLine();
        WriteLine("Or check one log and shrink it from here:");
        WriteLine($"    sqlutil cleanuplog{GetConnectionArgumentsForDisplay()} --database <name> --targetsizemb {minimumSize} --whatif");
    }
}
