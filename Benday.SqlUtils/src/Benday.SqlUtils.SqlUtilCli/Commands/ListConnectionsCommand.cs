using Benday.CommandsFramework;
using Benday.CommandsFramework.DataFormatting;

namespace Benday.SqlUtils.ShovelCli.Commands;

[Command(Name = "listconnections",
    Description = "List all saved database connections",
    Category = "Connections")]
[RowAction("Test", Command = "testconnection", Arguments = ["connectionname={Name}"])]
[RowAction("Tables", Command = "listtables", Arguments = ["connectionname={Name}"])]
public class ListConnectionsCommand : Command
{
    public ListConnectionsCommand(CommandExecutionInfo info, ITextOutputProvider outputProvider)
        : base(info, outputProvider) { }

    public override ArgumentCollection GetArguments()
    {
        return new ArgumentCollection();
    }

    protected override Task OnExecute(CancellationToken cancellationToken)
    {
        var allValues = ExecutionInfo.Configuration.GetValues();
        var connections = allValues
            .Where(kvp => kvp.Key.StartsWith(DatabaseCommandBase.ConnectionConfigPrefix))
            .ToList();

        if (connections.Count == 0)
        {
            WriteLine("No saved connections. Use 'sqlutil addconnection' to add one.");
            return Task.CompletedTask;
        }

        var table = new CommandTable("Connections");

        table.AddColumn("Name").AsKey();
        table.AddColumn("Connection String");

        foreach (var kvp in connections.OrderBy(c => c.Key))
        {
            table.AddRow(
                kvp.Key.Substring(DatabaseCommandBase.ConnectionConfigPrefix.Length),
                kvp.Value);
        }

        WriteTable(table);

        WriteLine();
        WriteLine($"{connections.Count} connection(s).");

        return Task.CompletedTask;
    }
}
