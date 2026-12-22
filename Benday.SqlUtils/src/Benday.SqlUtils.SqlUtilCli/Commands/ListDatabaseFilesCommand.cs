using System.Globalization;
using Benday.CommandsFramework;
using Benday.SqlUtils.Api;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "listdatabasefiles",
    Description = "List the data and log files and their sizes for one or all databases",
    Category = "Schema")]
public class ListDatabaseFilesCommand : DatabaseCommandBase
{
    private const string ArgDatabase = "database";

    public ListDatabaseFilesCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        var args = new ArgumentCollection();
        AddConnectionArguments(args);

        args.AddString(ArgDatabase)
            .AsNotRequired()
            .WithDescription("Database to list files for (default: all databases on the server)");

        return args;
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var util = CreateDatabaseUtility();

        var databaseName = Arguments.HasValue(ArgDatabase)
            ? Arguments.GetStringValue(ArgDatabase)
            : null;

        var unreachable = new List<string>();

        var result = util.GetDatabaseFiles(databaseName, unreachable);

        var files = DatabaseFileInfo.FromDataTable(result);

        // these two are there for script generation and are noise in a listing
        foreach (var column in new[] {
            DatabaseFileQueries.ColumnIsReadOnly, DatabaseFileQueries.ColumnEngineEdition })
        {
            if (result != null && result.Columns.Contains(column))
            {
                result.Columns.Remove(column);
            }
        }

        WriteDataTable(result, "Database files");

        if (files.Count > 0)
        {
            var logSize = files.Where(x => x.IsLogFile).Sum(x => x.SizeInMegabytes);
            var totalSize = files.Sum(x => x.SizeInMegabytes);

            WriteLine(
                $"Total: {FormatSize(totalSize)} MB " +
                $"(data: {FormatSize(totalSize - logSize)} MB, log: {FormatSize(logSize)} MB)");
        }

        WriteUnreachableDatabases(unreachable);

        return Task.CompletedTask;
    }

    private static string FormatSize(decimal value)
    {
        return value.ToString("N2", CultureInfo.InvariantCulture);
    }
}
