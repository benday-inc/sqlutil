using Benday.CommandsFramework;
using Benday.CommandsFramework.DataFormatting;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "describetable",
    Description = "Show columns and types for a specific table",
    Category = "Schema")]
public class DescribeTableCommand : DatabaseCommandBase
{
    public DescribeTableCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        var args = new ArgumentCollection();
        AddConnectionArguments(args);

        args.AddString("table")
            .AsRequired()
            .WithDescription("Name of the table to describe");
        args.AddString("schema")
            .AsNotRequired()
            .WithDescription("Schema the table is in (default: any schema)");

        return args;
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var util = CreateDatabaseUtility();
        var tableName = Arguments.GetStringValue("table");

        var schemaName = Arguments.HasValue("schema")
            ? Arguments.GetStringValue("schema")
            : null;

        var description = util.DescribeTable(tableName, schemaName);

        if (description.Columns.Count == 0)
        {
            WriteLine($"Table '{tableName}' not found or has no columns.");
            return Task.CompletedTask;
        }

        if (!string.IsNullOrEmpty(description.PrimaryKeyColumnName))
        {
            WriteLine($"Primary Key: {description.PrimaryKeyColumnName}");
            WriteLine();
        }

        WriteTable(CommandTable.From(description.Columns, "Columns")
            .Column("Column", x => x.ColumnName).AsKey()
            .Column("Data Type", x => x.DataType)
            .Column("Nullable", x => x.IsNullable ? "Yes" : "No")
            .Column("Identity", x => x.IsIdentity ? "Yes" : "No"));

        WriteLine();
        WriteLine($"{description.Columns.Count} column(s).");

        return Task.CompletedTask;
    }
}
