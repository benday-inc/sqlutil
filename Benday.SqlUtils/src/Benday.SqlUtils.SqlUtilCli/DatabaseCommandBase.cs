using System.Data;
using Benday.CommandsFramework;
using Benday.CommandsFramework.DataFormatting;
using Benday.SqlUtils.Api;

namespace Benday.SqlUtils.ShovelCli;

public abstract class DatabaseCommandBase : Command
{
    protected const string ArgConnectionName = "connectionname";
    protected const string ArgConnectionString = "connectionstring";
    public const string ConnectionConfigPrefix = "connection:";
    public const string DefaultConnectionName = "default";

    public DatabaseCommandBase(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    protected const string ArgMatch = "match";

    protected void AddConnectionArguments(ArgumentCollection args)
    {
        args.AddString(ArgConnectionName)
            .AsNotRequired()
            .WithDescription("Name of a saved connection");
        args.AddString(ArgConnectionString)
            .AsNotRequired()
            .WithDescription("SQL Server connection string");
    }

    protected void AddMatchArgument(ArgumentCollection args)
    {
        args.AddString(ArgMatch)
            .WithAllowedValues("contains", "exact", "startswith", "endswith")
            .AsNotRequired()
            .WithDescription("Match method: contains (default), exact, startswith, endswith")
            .WithDefaultValue("contains");
    }
    protected string ApplyMatchMethod(string value)
    {
        var method = Arguments.HasValue(ArgMatch)
            ? Arguments.GetStringValue(ArgMatch).ToLowerInvariant()
            : "contains";

        return method switch
        {
            "exact" => value,
            "startswith" => $"{value}%",
            "endswith" => $"%{value}",
            _ => $"%{value}%"
        };
    }

    protected void ValidateConnectionArguments()
    {
        if (!Arguments.HasValue(ArgConnectionName) && !Arguments.HasValue(ArgConnectionString))
        {
            var defaultKey = $"{ConnectionConfigPrefix}{DefaultConnectionName}";
            if (!ExecutionInfo.Configuration.HasValue(defaultKey))
            {
                throw new KnownException(
                    $"You must provide either --{ArgConnectionName} or --{ArgConnectionString}, " +
                    $"or set a default connection with 'sqlutil addconnection --default'.");
            }
        }
    }

    protected string GetConnectionString()
    {
        if (Arguments.HasValue(ArgConnectionString))
        {
            return Arguments.GetStringValue(ArgConnectionString);
        }

        var connectionName = Arguments.HasValue(ArgConnectionName)
            ? Arguments.GetStringValue(ArgConnectionName)
            : DefaultConnectionName;

        var configKey = $"{ConnectionConfigPrefix}{connectionName}";

        if (!ExecutionInfo.Configuration.HasValue(configKey))
        {
            throw new KnownException(
                $"No saved connection named '{connectionName}'. " +
                $"Use 'sqlutil addconnection' to create one or pass --{ArgConnectionString} directly.");
        }

        return ExecutionInfo.Configuration.GetValue(configKey);
    }

    protected SqlServerDatabaseUtility CreateDatabaseUtility()
    {
        ValidateConnectionArguments();
        var connString = GetConnectionString();
        var util = new SqlServerDatabaseUtility();
        util.Initialize(connString);
        return util;
    }

    protected bool GetFlag(string argumentName)
    {
        return Arguments.HasValue(argumentName) && Arguments.GetBooleanValue(argumentName);
    }

    /// <summary>
    /// The connection arguments as they were typed, to put in a command line that is
    /// shown to the user. A connection string is never repeated, since it can hold a
    /// password.
    /// </summary>
    protected string GetConnectionArgumentsForDisplay()
    {
        if (Arguments.HasValue(ArgConnectionString))
        {
            return $" --{ArgConnectionString} \"<connection string>\"";
        }

        return Arguments.HasValue(ArgConnectionName)
            ? $" --{ArgConnectionName} {Arguments.GetStringValue(ArgConnectionName)}"
            : string.Empty;
    }

    protected void WriteUnreachableDatabases(List<string> databaseNames)
    {
        foreach (var name in databaseNames)
        {
            WriteError($"warning: could not read the files of database '{name}'. It was left out.");
        }
    }

    /// <summary>
    /// Write the result of a query as a table.
    /// </summary>
    /// <remarks>
    /// The cells keep the values the query returned (DBNull becomes null), so whatever is
    /// showing the table can sort numbers and dates as what they are.
    ///
    /// A column's key is the SQL column name as returned, with any whitespace taken out:
    /// 'table_name' stays 'table_name' and 'Parameter Name' becomes 'ParameterName'. That
    /// is what a [RowAction] refers to, as in "table={table_name}".
    /// </remarks>
    /// <param name="dataTable">The rows</param>
    /// <param name="tableName">What the table is, for something that shows it a title</param>
    protected void WriteDataTable(DataTable? dataTable, string tableName = "Results")
    {
        if (dataTable == null || dataTable.Rows.Count == 0)
        {
            WriteLine("No results found.");
            return;
        }

        WriteTable(ToCommandTable(dataTable, tableName));

        WriteLine();
        WriteLine($"{dataTable.Rows.Count} row(s).");
    }

    public static CommandTable ToCommandTable(DataTable dataTable, string tableName)
    {
        var table = new CommandTable(tableName);

        for (var index = 0; index < dataTable.Columns.Count; index++)
        {
            var name = dataTable.Columns[index].ColumnName;

            table.AddColumn(name, GetUnusedColumnKey(table, name, index));
        }

        foreach (DataRow row in dataTable.Rows)
        {
            table.AddRow(row.ItemArray
                .Select(x => x is DBNull ? null : x)
                .ToArray());
        }

        return table;
    }

    private static string GetUnusedColumnKey(CommandTable table, string columnName, int index)
    {
        var key = string.Concat(columnName.Where(x => char.IsWhiteSpace(x) == false));

        if (key.Length == 0)
        {
            key = $"Column{index + 1}";
        }

        // 'a b' and 'ab' in one result would otherwise ask for the same key
        var candidate = key;
        var suffix = 2;

        while (table.TryGetColumn(candidate, out _))
        {
            candidate = $"{key}_{suffix}";
            suffix++;
        }

        return candidate;
    }
}
