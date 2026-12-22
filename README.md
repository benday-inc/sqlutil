# sqlutil
A collection of useful SQL Server database utilities.

[![NuGet](https://img.shields.io/nuget/v/Benday.SqlUtil.svg)](https://www.nuget.org/packages/Benday.SqlUtil/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Benday.SqlUtil.svg)](https://www.nuget.org/packages/Benday.SqlUtil/)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

Written by Benjamin Day
Pluralsight Author | Microsoft MVP
https://www.benday.com
https://www.honestcheetah.com
info@benday.com
YouTube: https://www.youtube.com/@_benday

*Got ideas for SQL Server utilities you'd like to see? Found a bug? Let us know by submitting an issue https://github.com/benday-inc/sqlutil/issues*. *Want to contribute? Submit a pull request.*

## Command Categories

<dl>

<dt>Connection Management</dt>
<dd>Commands for saving, listing, testing, and removing named database connections</dd>

<dt>Schema Introspection</dt>
<dd>Commands for listing databases, database file sizes, tables, and describing table columns</dd>

<dt>Search</dt>
<dd>Commands for searching tables, columns, column data, stored procedures, proc parameters, and proc source code by name or value pattern</dd>

<dt>Query & Export</dt>
<dd>Run ad-hoc SQL queries, export data as INSERT, INSERT with IDENTITY, or MERGE scripts, and generate a script that truncates and shrinks overgrown transaction logs</dd>

<dt>Database Comparison</dt>
<dd>Compare full schemas or specific objects (tables, views, stored procedures, functions) between two databases</dd>

<dt>Sessions</dt>
<dd>List active sessions on a SQL Server instance</dd>

</dl>

## Installing
sqlutil is distributed as a .NET Tool via NuGet. To install it go to the command prompt and type
`dotnet tool install Benday.SqlUtil -g`

### Prerequisites
- You'll need to install .NET 10+ from https://dotnet.microsoft.com/

## Getting Started
Everything starts with a connection. After you've installed sqlutil, run `sqlutil addconnection` to save a connection. A connection stores the server, database, and credentials so you don't have to supply them on every command.

Connections are named and you can have as many as you'd like.

### Set a Default Connection
There's one default connection. If you only work with one database, add it with `--default` and every command will use it automatically without needing `--connectionname`.

```bash
# SQL Server login
sqlutil addconnection --name mydb --server {server} --database {database} --username {username} --password {password} --default

# Windows integrated security
sqlutil addconnection --name mydb --server {server} --database {database} --integratedsecurity --default

# or hand it a whole connection string
sqlutil addconnection --name mydb --connectionstring "{connectionstring}" --default
```

### Additional Named Connections
To add additional named connections, run the same command with a different `--name` and without `--default`.

### Running Commands
Once you've set a default connection, you can run any sqlutil command without having to specify any additional connection info.

If you want to run a command against a connection that is NOT your default, supply `--connectionname {name}`.

You can also skip saved connections entirely and supply `--connectionstring {connectionstring}` on any command.

Arguments are written `--name value`. The older `/name:value` form still works but is deprecated and prints a warning.

### Managing Connections
To add or update a connection use `sqlutil addconnection`. To list connections use `sqlutil listconnections`. To delete a connection use `sqlutil removeconnection`. To check that one works use `sqlutil testconnection`.

Connections are saved in `config.json` in a `sqlutil` folder under your user profile. **Connection strings are stored as plain text, passwords included**, and `listconnections` prints them, so prefer integrated security or a low-privilege login where you can.

## Examples
```bash
# what is on this server, and how big is it?
sqlutil listdatabases
sqlutil listdatabasefiles
sqlutil listdatabasefiles --database Sales
sqlutil listdatabasefiles --type log --drive E

# a disk is filling up: what is using it, and what should I do?
sqlutil suggestcleanup
sqlutil suggestcleanup --drive E

# can this log be shrunk, and what would it take? then do it
sqlutil cleanuplog --database Sales --whatif
sqlutil cleanuplog --database Sales --backuppath D:\Backups --compressbackup

# find things
sqlutil searchtables --search customer
sqlutil searchcolumns --search email --datatype varchar
sqlutil searchproccode --search "UPDATE Orders"
sqlutil describetable --table Customers

# query and export
sqlutil runquery --query "select top 10 * from Customers" --filename customers.csv
sqlutil exportdata --query "select * from Lookup" --scripttype mergeinto --filename lookup.sql

# script out a cleanup of overgrown transaction logs (review before running it)
sqlutil generatetruncatescript --targetsizemb 1024 --backuppath D:\Backups --compressbackup --filename shrink-logs.sql
sqlutil generatetruncatescript --targetsizemb 1024 --switchtosimple --filename shrink-logs.sql

# compare two databases
sqlutil comparedb --connectionname1 dev --connectionname2 prod
```

Run `sqlutil` with no arguments for the command list, and `sqlutil {command} --help` for a command's arguments.

## Terminal UI
Run `sqlutil tui` to browse the commands, fill one in as a form, and run it without leaving the terminal. Nothing extra to install.

Where a command lists things, the result opens as a table you can move through, sort (`s`), filter (`/`) and refresh (`r`). Pressing enter on a row runs the natural next command for it, and `a` lists every action the row has:

| In the results of | Enter on a row runs | Also on `a` |
| --- | --- | --- |
| `listtables`, `searchtables`, `searchcolumns` | `describetable` for that row's schema and table | |
| `listdatabases` | `listdatabasefiles` for that database | |
| `suggestcleanup` | `cleanuplog --whatif` for that database | `generatetruncatescript` |
| `listdatabasefiles` (log rows) | `generatetruncatescript` for that database | |
| `listconnections` | `testconnection` for that connection | `listtables` for that connection |

The connection you ran the first command with carries over to the next one.

## GUI Option
> **Prefer a graphical interface?** Run `sqlutil gui` to launch the sqlutil GUI — a point-and-click interface for all the same functionality without the command line. It needs the cmdui tool, which is installed separately: `dotnet tool install Benday.CommandsFramework.CmdUi -g`

## Commands
| Category | Command Name | Description |
| --- | --- | --- |
| Connection Management | [addconnection](#addconnection) | Add or update a saved database connection |
| Connection Management | [listconnections](#listconnections) | List all saved database connections |
| Connection Management | [removeconnection](#removeconnection) | Remove a saved database connection |
| Connection Management | [testconnection](#testconnection) | Test connectivity to a database |
| Schema Introspection | [listdatabases](#listdatabases) | List all databases on a SQL Server instance |
| Schema Introspection | [listdatabasefiles](#listdatabasefiles) | List the data and log files and their sizes for one or all databases, largest first |
| Schema Introspection | [cleanuplog](#cleanuplog) | Check whether a database's transaction log can be shrunk, then shrink it |
| Schema Introspection | [suggestcleanup](#suggestcleanup) | Show how full the disks are, which transaction logs are using the space, and what to do about each |
| Schema Introspection | [listtables](#listtables) | List all tables in a database |
| Schema Introspection | [describetable](#describetable) | Show columns and types for a specific table |
| Search | [searchtables](#searchtables) | Search for tables by name pattern |
| Search | [searchcolumns](#searchcolumns) | Search for columns by name pattern, optionally filtered by data type |
| Search | [searchcolumndata](#searchcolumndata) | Search for text within table column data |
| Search | [searchprocs](#searchprocs) | Search for stored procedures by name pattern |
| Search | [searchproccode](#searchproccode) | Search stored procedure source code for text |
| Search | [searchprocparams](#searchprocparams) | Search for stored procedure parameters by name pattern |
| Query & Export | [runquery](#runquery) | Run a SQL query and display the results |
| Query & Export | [exportdata](#exportdata) | Export query results as INSERT or MERGE SQL statements |
| Query & Export | [generatetruncatescript](#generatetruncatescript) | Generate a SQL script that truncates and shrinks overgrown transaction log files |
| Database Comparison | [comparedb](#comparedb) | Full schema comparison between two databases |
| Database Comparison | [comparetables](#comparetables) | Compare table and view schemas between two databases |
| Database Comparison | [compareprocs](#compareprocs) | Compare stored procedure and function definitions between two databases |
| Sessions | [listsessions](#listsessions) | List active database sessions |

The tool also has `get-configuration`, `set-configuration`, `remove-configuration` and `check-configuration` for working with the stored values directly. Release notes for each version are on the [releases page](https://github.com/benday-inc/sqlutil/releases).

# Connection Management
## <a name="addconnection"></a> addconnection
**Add or update a saved database connection.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| name | Required | String | Name for the connection |
| connectionstring | Optional | String | Full SQL Server connection string (alternative to specifying individual fields) |
| server | Optional | String | SQL Server hostname or instance (e.g. `localhost` or `server\instance`) |
| database | Optional | String | Database name |
| integratedsecurity | Optional | Boolean | Use Windows integrated security instead of username/password |
| username | Optional | String | SQL Server login username |
| password | Optional | String | SQL Server login password |
| trustservercertificate | Optional | Boolean | Trust the server certificate (default: true) |
| default | Optional | Boolean | Also save this connection as the default |

## <a name="listconnections"></a> listconnections
**List all saved database connections.**

*No arguments.*

## <a name="removeconnection"></a> removeconnection
**Remove a saved database connection.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| name | Required | String | Name of the connection to remove |

## <a name="testconnection"></a> testconnection
**Test connectivity to a database.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |

# Schema Introspection
## <a name="listdatabases"></a> listdatabases
**List all databases on a SQL Server instance.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |

## <a name="listdatabasefiles"></a> listdatabasefiles
**List the data and log files and their sizes for one or all databases, largest first.**

Shows each file's size, max size and growth setting, along with the database's recovery model and what, if anything, is keeping its log from being reused. Ends with a total split into data and log.

On Azure SQL Database, where a connection only sees the files of its own database, sqlutil connects to each database on the server in turn. Any it cannot open are named in a warning and left out.
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| database | Optional | String | Database to list files for (default: all databases on the server) |
| sortby | Optional | String | Sort order: `size` (default, largest first) or `name` (database, then file) |
| type | Optional | String | Which files: `all` (default), `data`, or `log` |
| drive | Optional | String | Only files on this drive or under this folder (e.g. `E` or `E:\sql-log`) |

## <a name="cleanuplog"></a> cleanuplog
**Check whether a database's transaction log can be shrunk, then shrink it.** Unlike `generatetruncatescript`, this command runs the statements itself. With `--whatif` it changes nothing.

It first reports the file's size, how much of it is in use, what the log is waiting on, and how far into the file the log in use ends. A shrink can only cut a log file back to that point, so a log that is 2% full can still refuse to shrink when the part in use is at the end of the file. The command then says which case applies:

- **It can shrink now**: it runs `CHECKPOINT` and `DBCC SHRINKFILE`.
- **The log in use has to move first**: it repeats a log backup (or a checkpoint, in `SIMPLE` recovery) and a shrink, up to `--maxpasses` times, until the file reaches the target. A database in `FULL` or `BULK_LOGGED` recovery needs `--backuppath` or `--switchtosimple` for this, and the command says so and stops if neither is given.
- **Something is holding the log** (an open transaction, a lagging replica, replication, a running backup): it says what, and runs nothing.

Each log backup goes to its own file, `{database}_log_{timestamp}_{pass}.trn`, and is kept. `--switchtosimple` **discards the log**: point-in-time recovery is lost until the next full backup. The recovery model is put back afterwards, even when a shrink fails, unless `--keepsimple` is used. A database in an availability group cannot be switched to `SIMPLE`. A log file never gets smaller than two virtual log files, so a very small target may not be reached.

The exit code is 1 when the log could not be brought to the target. Where the log in use sits comes from `sys.dm_db_log_info`, which needs SQL Server 2016 SP2 or later; on older servers the command goes by what the log is waiting on.
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| database | Required | String | Database whose transaction log to clean up |
| whatif | Optional | Boolean | Only report what was found and what would be run. Changes nothing. |
| targetsizemb | Optional | Int32 | Size in MB to shrink the log file to (default: 1024) |
| backuppath | Optional | String | Directory on the SQL Server for log backups |
| compressbackup | Optional | Boolean | Take the log backups `WITH COMPRESSION` |
| switchtosimple | Optional | Boolean | Switch to `SIMPLE` recovery for the shrink and back afterwards, instead of backing up the log |
| keepsimple | Optional | Boolean | Like `switchtosimple`, but leave the database in `SIMPLE` recovery |
| maxpasses | Optional | Int32 | How many times to back up (or checkpoint) and shrink before giving up (default: 4) |

## <a name="suggestcleanup"></a> suggestcleanup
**Show how full the disks are, which transaction logs are using the space, and what to do about each.** It changes nothing.

The output has three parts: the volumes that hold database files, fullest first; every transaction log, largest first, with how full it is, what is stopping it being reused, and a suggestion; and the `generatetruncatescript` command to run next.

A log that is waiting for a log backup nobody is taking gets "back up the log or switch to SIMPLE, then shrink". A log held by an open transaction, a lagging replica, replication, or a running backup is marked as not shrinkable yet, with the reason. Disk free space is not available on Azure SQL Database.
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| minsizemb | Optional | Int32 | Log files larger than this many MB get a suggestion, and it is the size a shrink would aim for (default: 1024) |
| drive | Optional | String | Only log files on this drive or under this folder (e.g. `E` or `E:\sql-log`) |

## <a name="listtables"></a> listtables
**List all tables in a database.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| schema | Optional | String | Filter by schema name (e.g. `dbo`) |

## <a name="describetable"></a> describetable
**Show columns and types for a specific table.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| table | Required | String | Name of the table to describe |
| schema | Optional | String | Schema the table is in (default: any schema) |

# Search
## <a name="searchtables"></a> searchtables
**Search for tables by name pattern.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| search | Required | String | Table name search pattern |
| match | Optional | String | Match method: `contains` (default), `exact`, `startswith`, `endswith` |

## <a name="searchcolumns"></a> searchcolumns
**Search for columns by name pattern, optionally filtered by data type.** Supply `search`, `datatype`, or both.
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| search | Optional | String | Column name search pattern (supports `%` wildcards) |
| datatype | Optional | String | Data type filter pattern (e.g. `varchar`, `int`) |
| match | Optional | String | Match method: `contains` (default), `exact`, `startswith`, `endswith` |

## <a name="searchcolumndata"></a> searchcolumndata
**Search for text within table column data.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| table | Optional | String | Table name filter (supports `%` wildcards) |
| column | Optional | String | Column name filter (supports `%` wildcards) |
| search | Required | String | Text to search for in column data |

## <a name="searchprocs"></a> searchprocs
**Search for stored procedures by name pattern.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| search | Required | String | Stored procedure name search pattern |
| match | Optional | String | Match method: `contains` (default), `exact`, `startswith`, `endswith` |

## <a name="searchproccode"></a> searchproccode
**Search stored procedure source code for text.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| search | Required | String | Text to search for in stored procedure source code |
| match | Optional | String | Match method: `contains` (default), `exact`, `startswith`, `endswith` |

## <a name="searchprocparams"></a> searchprocparams
**Search for stored procedure parameters by name pattern.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| search | Required | String | Parameter name search pattern |
| match | Optional | String | Match method: `contains` (default), `exact`, `startswith`, `endswith` |

# Query & Export
## <a name="runquery"></a> runquery
**Run a SQL query and display the results.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| query | Required | String | SQL query to execute |
| filename | Optional | String | Write results to a CSV file instead of stdout |

## <a name="exportdata"></a> exportdata
**Export query results as INSERT or MERGE SQL statements.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| query | Required | String | SELECT query to export data from |
| scripttype | Required | String | Script type: `insert`, `identityinsert`, or `mergeinto` |
| filename | Optional | String | Output file path (default: stdout) |

## <a name="generatetruncatescript"></a> generatetruncatescript
**Generate a SQL script that truncates and shrinks overgrown transaction log files.**

The script is written to stdout or a file. It is never run for you — review it first.

For each database with a log file larger than the target size, the script issues a `CHECKPOINT` and a `DBCC SHRINKFILE` on the log. Data files are left alone. A database in the `FULL` or `BULK_LOGGED` recovery model only truncates its log on a log backup, so the script puts a `BACKUP LOG` ahead of the shrink: a real one if you supply `--backuppath`, otherwise a commented-out one for you to fill in. System databases, offline databases and read-only databases are skipped.

With `--switchtosimple` the script truncates each log by switching the database to the `SIMPLE` recovery model, shrinking, and switching back, instead of backing the log up. That needs no backup space and is quick, but it **discards the log**: point-in-time recovery is lost until the next full backup, and it breaks log shipping and database mirroring. A database in an availability group is left in `FULL` and gets a log backup instead. `--keepsimple` leaves the databases in `SIMPLE`, which stops the logs growing back.

Azure SQL Database and Managed Instance take their own log backups, so no `BACKUP LOG` is written for them. Azure SQL Database also cannot switch databases with `USE`, so each batch has to be run while connected to its database.
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
| database | Optional | String | Database to generate the script for (default: all user databases on the server) |
| targetsizemb | Optional | Int32 | Size in MB to shrink each log file to (default: 64). Log files at or below this size are skipped. |
| backuppath | Optional | String | Directory on the SQL Server for log backups of databases in the `FULL` or `BULK_LOGGED` recovery model |
| switchtosimple | Optional | Boolean | Truncate by switching to `SIMPLE` recovery, shrinking, and switching back, instead of backing up the log |
| keepsimple | Optional | Boolean | With `switchtosimple`: leave the databases in `SIMPLE` recovery so the logs do not grow back |
| compressbackup | Optional | Boolean | Add `WITH COMPRESSION` to the backup statements |
| drive | Optional | String | Only log files on this drive or under this folder (e.g. `E` or `E:\sql-log`) |
| includesystem | Optional | Boolean | Include `master`, `model`, `msdb` and `tempdb` |
| filename | Optional | String | Output file path (default: stdout) |

# Database Comparison
## <a name="comparedb"></a> comparedb
**Full schema comparison between two databases (tables, views, stored procedures, functions, foreign keys).**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname1 | Optional | String | Name of the first saved connection |
| connectionstring1 | Optional | String | Connection string for the first database |
| connectionname2 | Optional | String | Name of the second saved connection |
| connectionstring2 | Optional | String | Connection string for the second database |

## <a name="comparetables"></a> comparetables
**Compare table and view schemas between two databases.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname1 | Optional | String | Name of the first saved connection |
| connectionstring1 | Optional | String | Connection string for the first database |
| connectionname2 | Optional | String | Name of the second saved connection |
| connectionstring2 | Optional | String | Connection string for the second database |

## <a name="compareprocs"></a> compareprocs
**Compare stored procedure and function definitions between two databases.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname1 | Optional | String | Name of the first saved connection |
| connectionstring1 | Optional | String | Connection string for the first database |
| connectionname2 | Optional | String | Name of the second saved connection |
| connectionstring2 | Optional | String | Connection string for the second database |

# Sessions
## <a name="listsessions"></a> listsessions
**List active database sessions.**
### Arguments
| Argument | Is Optional | Data Type | Description |
| --- | --- | --- | --- |
| connectionname | Optional | String | Name of a saved connection |
| connectionstring | Optional | String | SQL Server connection string |
