using Benday.CommandsFramework;
using Benday.CommandsFramework.Tui;

namespace Benday.SqlUtils.ShovelCli;

class Program
{
    static async Task<int> Main(string[] args)
    {
        var options = new DefaultProgramOptions()
        {
            ApplicationName = "sqlutil",
            Website = "https://github.com/benday-inc/sqlutil",
            // the <Version> in the csproj, so there is one place to change it
            Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? string.Empty,
            UsesConfiguration = true,
            OutputProvider = new SqlUtilConsoleOutputProvider(),
            // what 'sqlutil tui' runs
            TuiHost = new SpectreTuiHost()
        };

        options.DisplayUsageOptions.ShowCategories = true;

        var program = new DefaultProgram(options, typeof(Program).Assembly);
        return await program.RunAsync(args);
    }
}
