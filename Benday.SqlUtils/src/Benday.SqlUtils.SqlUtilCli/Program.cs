using Benday.CommandsFramework;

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
            UsesConfiguration = true
        };

        options.DisplayUsageOptions.ShowCategories = true;

        var program = new DefaultProgram(options, typeof(Program).Assembly);
        return await program.RunAsync(args);
    }
}
