using System.Text;
using Benday.CommandsFramework;
using Benday.CommandsFramework.DataFormatting;

namespace Benday.SqlUtils.ShovelCli;

/// <summary>
/// Console output that draws a table the way sqlutil always has: two spaces between
/// columns and a dashed line under the headings.
/// </summary>
/// <remarks>
/// The framework's own text layout puts one space between columns and no line under the
/// headings, which is hard to read when the values themselves have spaces in them, as
/// dates and connection strings do. Only the console is affected: the terminal interface
/// is handed the rows and draws them itself.
/// </remarks>
public class SqlUtilConsoleOutputProvider : ConsoleTextOutputProvider, ITextOutputProvider
{
    public void WriteTable(CommandTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        Write(FormatTable(table));
    }

    public static string FormatTable(CommandTable table)
    {
        var columns = table.VisibleColumns.ToList();

        var text = table.Rows
            .Select(row => columns.Select(column => row.GetText(column)).ToArray())
            .ToList();

        var widths = columns
            .Select((column, index) => text
                .Select(row => row[index].Length)
                .Append(column.Name.Length)
                .Max())
            .ToArray();

        var builder = new StringBuilder();

        AppendLine(builder, columns, widths, columns.Select(x => x.Name).ToArray());
        AppendLine(builder, columns, widths, widths.Select(x => new string('-', x)).ToArray());

        foreach (var row in text)
        {
            AppendLine(builder, columns, widths, row);
        }

        return builder.ToString();
    }

    private static void AppendLine(
        StringBuilder builder, List<CommandTableColumn> columns, int[] widths, string[] values)
    {
        for (var index = 0; index < values.Length; index++)
        {
            if (index > 0)
            {
                builder.Append("  ");
            }

            builder.Append(columns[index].Alignment == CommandTableAlignment.Right
                ? values[index].PadLeft(widths[index])
                : values[index].PadRight(widths[index]));
        }

        builder.AppendLine();
    }
}
