using System.Data;
using System.Globalization;
using Benday.CommandsFramework;
using Benday.SqlUtils.Api;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "listdatabasefiles",
    Description = "List the data and log files and their sizes for one or all databases, largest first",
    Category = "Schema")]
[RowAction("Truncate script", Command = "generatetruncatescript",
    Arguments = ["database={database_name}"], When = "file_type=LOG")]
public class ListDatabaseFilesCommand : DatabaseCommandBase
{
    private const string ArgDatabase = "database";
    private const string ArgSortBy = "sortby";
    private const string ArgType = "type";
    private const string ArgDrive = "drive";

    public ListDatabaseFilesCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        var args = new ArgumentCollection();
        AddConnectionArguments(args);

        args.AddString(ArgDatabase)
            .AsNotRequired()
            .WithDescription("Database to list files for (default: all databases on the server)");
        args.AddString(ArgSortBy)
            .WithAllowedValues("size", "name")
            .AsNotRequired()
            .WithDescription("Sort order: size (default, largest first) or name (database, then file)")
            .WithDefaultValue("size");
        args.AddString(ArgType)
            .WithAllowedValues("all", "data", "log")
            .AsNotRequired()
            .WithDescription("Which files: all (default), data, or log")
            .WithDefaultValue("all");
        args.AddString(ArgDrive)
            .AsNotRequired()
            .WithDescription("Only files on this drive or under this folder (e.g. E or E:\\sql-log)");

        return args;
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var util = CreateDatabaseUtility();

        var databaseName = Arguments.HasValue(ArgDatabase)
            ? Arguments.GetStringValue(ArgDatabase)
            : null;

        var unreachable = new List<string>();

        var result = Filter(util.GetDatabaseFiles(databaseName, unreachable));

        var files = DatabaseFileInfo.FromDataTable(result);

        // these are there for script generation and are noise in a listing
        foreach (var column in new[] {
            DatabaseFileQueries.ColumnIsReadOnly,
            DatabaseFileQueries.ColumnEngineEdition,
            DatabaseFileQueries.ColumnIsInAvailabilityGroup })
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

    /// <summary>
    /// Applies the type and drive filters and the sort order.
    /// </summary>
    private DataTable? Filter(DataTable? table)
    {
        if (table == null || table.Rows.Count == 0)
        {
            return table;
        }

        var type = Arguments.HasValue(ArgType)
            ? Arguments.GetStringValue(ArgType).ToLowerInvariant()
            : "all";

        var drive = Arguments.HasValue(ArgDrive) ? Arguments.GetStringValue(ArgDrive) : string.Empty;

        var sortBySize = Arguments.HasValue(ArgSortBy) == false ||
            Arguments.GetStringValue(ArgSortBy).ToLowerInvariant() != "name";

        var rows = table.Rows.Cast<DataRow>().Where(row =>
        {
            var isLog = string.Equals(
                row[DatabaseFileQueries.ColumnFileType].ToString(),
                DatabaseFileInfo.FileTypeLog, StringComparison.OrdinalIgnoreCase);

            if ((type == "log" && isLog == false) || (type == "data" && isLog))
            {
                return false;
            }

            return DatabaseFileInfo.IsPathOnDrive(
                row[DatabaseFileQueries.ColumnPhysicalName].ToString(), drive);
        });

        if (sortBySize)
        {
            // the query already orders by database and file, which breaks ties
            rows = rows.OrderByDescending(row =>
                Convert.ToDecimal(row[DatabaseFileQueries.ColumnSizeInMegabytes], CultureInfo.InvariantCulture));
        }

        var returnValue = table.Clone();

        foreach (var row in rows.ToList())
        {
            returnValue.ImportRow(row);
        }

        return returnValue;
    }

    private static string FormatSize(decimal value)
    {
        return value.ToString("N2", CultureInfo.InvariantCulture);
    }
}
