# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

**sqlutil** (`Benday.SqlUtil`) is a .NET 10.0 global CLI tool for SQL Server database introspection, comparison, data export, and connection management. It is published to NuGet as a global tool.

## Build & Test Commands

All commands run from the repo root. The solution file is at `Benday.SqlUtils/Benday.SqlUtils.slnx`.

```bash
# Build entire solution
dotnet build Benday.SqlUtils/

# Run all tests
dotnet test Benday.SqlUtils/test/Benday.SqlUtils.UnitTests/

# Run a single test method
dotnet test Benday.SqlUtils/test/Benday.SqlUtils.UnitTests/ --filter "FullyQualifiedName~TestMethodName"

# Pack CLI tool as NuGet package
dotnet pack Benday.SqlUtils/src/Benday.SqlUtils.SqlUtilCli/ --output ./artifacts
```

## Install / Uninstall (PowerShell)

```powershell
# Build and install as global tool
.\Benday.SqlUtils\install.ps1

# Reinstall (rebuild + reinstall)
.\Benday.SqlUtils\install.ps1 -reinstall

# Uninstall
.\Benday.SqlUtils\uninstall.ps1
```

## Architecture

The solution has three projects:

1. **`Benday.SqlUtils.Api`** — Reusable library. Key classes:
   - `SqlServerDatabaseUtility` — Core SQL Server query execution
   - `DatabaseConnectionString` — Connection string parsing/building
   - `SqlDataExporter` — Exports query results as INSERT/MERGE scripts
   - `DatabaseFileQueries` / `DatabaseFileInfo` — Data and log file sizes per database
   - `LogTruncateScriptGenerator` — Generates the log truncate/shrink script
   - `LogCleanupAdvisor` — Decides what to suggest for each transaction log (used by `suggestcleanup`)
   - `LogShrinkPlanner` — Decides whether one log file can be shrunk and builds the statements (used by `cleanuplog`, the only command that changes a database)

2. **`Benday.SqlUtils.SqlUtilCli`** — CLI executable. Key classes:
   - `Program.cs` — Entry point using `Benday.CommandsFramework`'s `DefaultProgram`, which auto-discovers commands via `[Command]` attributes. Sets `TuiHost` (from `Benday.CommandsFramework.Tui`) so `sqlutil tui` works
   - `DatabaseCommandBase` — Abstract base for all commands; handles connection resolution, argument management, and DataTable display
   - `Commands/` — 23 concrete command implementations

3. **`Benday.SqlUtils.UnitTests`** — MSTest unit tests

## Command Framework Pattern

Commands use the `Benday.CommandsFramework` library (v6.1):
- Decorate command classes with `[Command(Name = "commandname", ...)]`
- Override `Task OnExecute(CancellationToken cancellationToken)` to implement logic
- Arguments are declared with the fluent API in an override of `GetArguments()` (e.g., `args.AddString("server")`, `args.AddBoolean("flag")`)
- `DatabaseCommandBase.CreateDatabaseUtility()` handles resolving the connection string from named connections or direct arguments
- Tabular output goes through `WriteDataTable(dataTable, tableName)`, which builds a `CommandTable` and calls `WriteTable()`. Cells stay typed. A column's key is the SQL column name as returned with whitespace removed (`table_name`, `ParameterName`)
- `[RowAction]` on a listing command says which command enter runs on a row in `sqlutil tui`, e.g. `Arguments = ["table={table_name}"]`. The first action runs with no confirmation, so it must be read-only. `connectionname`/`connectionstring` carry over on their own
- `SqlUtilConsoleOutputProvider` draws tables on the console (two-space gutter, dashed underline); the TUI draws its own

## Connection String Storage

Named connections are stored by the framework's configuration manager in `~/sqlutil/config.json` under key `connection:{name}`, as plain text. The default connection uses key `connection:default`. At runtime, commands accept either `--connectionname <name>` (looks up a saved connection) or `--connectionstring <connection string>`.

## Adding a New Command

1. Create a class in `Benday.SqlUtils.SqlUtilCli/Commands/` inheriting `DatabaseCommandBase`
2. Add `[Command]` attribute with `Name`, `Description`, `Category`
3. Declare arguments by overriding `GetArguments()`
4. Override `Task OnExecute(CancellationToken)` (return `Task.CompletedTask` when the work is synchronous) — call `CreateDatabaseUtility()` for DB access, use `WriteDataTable(result, "Table name")` to display results

## CI/CD

`.github/workflows/dotnet.yml` builds, tests and packs on pushes and pull requests to `main` that touch `Benday.SqlUtils/src`, `Benday.SqlUtils/test` or the workflow. On a push to `main` the `deploy` job then publishes to NuGet.org and creates a `v{version}` tag and GitHub release with the package attached.

Publishing uses NuGet trusted publishing (OIDC): `NuGet/login` exchanges the GitHub token for a short-lived key, so there is no stored API key. It needs the `NUGET_USER` secret (the nuget.org username) in the `nuget-deploy` environment and a trusted publishing policy on nuget.org for this workflow file.

A version already on NuGet is skipped and gets no new release, so bump `<Version>` in `Benday.SqlUtils.SqlUtilCli.csproj` to ship. `Program.cs` reads the version from the assembly.

## Sample Data

`misc/sample-data.sql` and `misc/sample-data-v2.sql` contain scripts for creating a sample SQL Server database used for manual testing.
