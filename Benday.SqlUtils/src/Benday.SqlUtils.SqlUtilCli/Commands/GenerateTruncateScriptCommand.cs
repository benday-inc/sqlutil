using Benday.CommandsFramework;
using Benday.SqlUtils.Api;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "generatetruncatescript",
    Description = "Generate a SQL script that truncates and shrinks overgrown transaction log files. The script is not run.",
    Category = "Export")]
public class GenerateTruncateScriptCommand : DatabaseCommandBase
{
    private const string ArgDatabase = "database";
    private const string ArgTargetSize = "targetsizemb";
    private const string ArgBackupPath = "backuppath";
    private const string ArgIncludeSystem = "includesystem";
    private const string ArgFilename = "filename";

    public GenerateTruncateScriptCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        var args = new ArgumentCollection();
        AddConnectionArguments(args);

        args.AddString(ArgDatabase)
            .AsNotRequired()
            .WithDescription("Database to generate the script for (default: all user databases on the server)");
        args.AddInt32(ArgTargetSize)
            .AsNotRequired()
            .WithDescription("Size in MB to shrink each log file to. Log files at or below this size are skipped.")
            .WithDefaultValue(LogTruncateScriptGenerator.DefaultTargetSizeInMegabytes);
        args.AddString(ArgBackupPath)
            .AsNotRequired()
            .WithDescription("Directory on the SQL Server for log backups of databases in the FULL or BULK_LOGGED recovery model. Without it, the BACKUP LOG statement is written as a comment.");
        args.AddBoolean(ArgIncludeSystem)
            .AsNotRequired()
            .AllowEmptyValue()
            .WithDescription("Include master, model, msdb and tempdb");
        args.AddString(ArgFilename)
            .AsNotRequired()
            .WithDescription("Output file path (default: stdout)");

        return args;
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var targetSize = Arguments.HasValue(ArgTargetSize)
            ? Arguments.GetInt32Value(ArgTargetSize)
            : LogTruncateScriptGenerator.DefaultTargetSizeInMegabytes;

        if (targetSize < 0)
        {
            throw new KnownException($"--{ArgTargetSize} cannot be negative.");
        }

        var databaseName = Arguments.HasValue(ArgDatabase)
            ? Arguments.GetStringValue(ArgDatabase)
            : null;

        var util = CreateDatabaseUtility();

        var unreachable = new List<string>();

        var files = DatabaseFileInfo.FromDataTable(util.GetDatabaseFiles(databaseName, unreachable));

        WriteUnreachableDatabases(unreachable);

        if (files.Count == 0)
        {
            throw new KnownException(databaseName == null
                ? "No database files found."
                : $"No database named '{databaseName}' was found.");
        }

        var generator = new LogTruncateScriptGenerator
        {
            TargetSizeInMegabytes = targetSize,
            BackupDirectory = Arguments.HasValue(ArgBackupPath)
                ? Arguments.GetStringValue(ArgBackupPath)
                : string.Empty,
            // naming a system database is asking for it
            IncludeSystemDatabases = databaseName != null ||
                (Arguments.HasValue(ArgIncludeSystem) && Arguments.GetBooleanValue(ArgIncludeSystem))
        };

        var script = generator.Generate(files);

        if (string.IsNullOrWhiteSpace(script))
        {
            WriteLine($"No log files larger than {targetSize} MB. Nothing to truncate.");
            return Task.CompletedTask;
        }

        if (Arguments.HasValue(ArgFilename))
        {
            var fullPath = Path.GetFullPath(Arguments.GetStringValue(ArgFilename));
            File.WriteAllText(fullPath, script);
            WriteLine($"Script written to '{fullPath}'.");
        }
        else
        {
            WriteLine(script);
        }

        return Task.CompletedTask;
    }
}
