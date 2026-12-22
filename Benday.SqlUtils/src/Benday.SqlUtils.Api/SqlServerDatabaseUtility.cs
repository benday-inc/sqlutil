using System;
using System.Collections.Generic;
using System.Data;
using Microsoft.Data.SqlClient;
using System.Linq;

namespace Benday.SqlUtils.Api
{
    public class SqlServerDatabaseUtility : IDatabaseUtility
    {
        private string _ConnectionString = null;
        private bool _IsInitialized = false;

        private const string _DescribeTableQuery = @"select 
TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, CONVERT(bit, CASE IS_NULLABLE WHEN 'NO' THEN 0 WHEN 'YES' THEN 1 END) as IsNullable, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH,	ORDINAL_POSITION, COLUMN_DEFAULT,
COLUMNPROPERTY(object_id(QUOTENAME(TABLE_SCHEMA) + '.' + QUOTENAME(TABLE_NAME)), COLUMN_NAME, 'IsIdentity') as IsIdentity, 
IDENT_SEED(QUOTENAME(TABLE_SCHEMA) + '.' + QUOTENAME(TABLE_NAME)) as IdentitySeed, 
IDENT_INCR(QUOTENAME(TABLE_SCHEMA) + '.' + QUOTENAME(TABLE_NAME)) as IdentityIncrement 
from INFORMATION_SCHEMA.COLUMNS where table_name = @TABLE_NAME";

        private const string _SchemaFilter = " and TABLE_SCHEMA = @TABLE_SCHEMA";

        private const string _PrimaryKeyQuery = @"select kcu.TABLE_SCHEMA, kcu.CONSTRAINT_NAME, kcu.TABLE_NAME, kcu.COLUMN_NAME, kcu.ORDINAL_POSITION
from INFORMATION_SCHEMA.key_column_usage kcu 
join
INFORMATION_SCHEMA.table_constraints tc 
on 
tc.constraint_name=kcu.constraint_name
and tc.constraint_schema=kcu.constraint_schema
where 
kcu.table_name=@TABLE_NAME
and tc.constraint_type='primary key'";

        private const string _PrimaryKeySchemaFilter = " and kcu.TABLE_SCHEMA = @TABLE_SCHEMA";

        /// <summary>
        /// Describe the columns of a table.
        /// </summary>
        /// <param name="tableName">Table name</param>
        /// <param name="schemaName">Schema the table is in, or null/empty for any schema.</param>
        public TableDescription DescribeTable(string tableName, string schemaName = null)
        {
            AssertIsInitialized();

            if (string.IsNullOrEmpty(tableName))
            {
                throw new ArgumentException($"{nameof(tableName)} is null or empty.", nameof(tableName));
            }

            var args = new Dictionary<string, string>();

            args.Add("TABLE_NAME", tableName);

            var describeQuery = _DescribeTableQuery;
            var primaryKeyQuery = _PrimaryKeyQuery;

            if (string.IsNullOrWhiteSpace(schemaName) == false)
            {
                args.Add("TABLE_SCHEMA", schemaName.Trim());

                describeQuery += _SchemaFilter;
                primaryKeyQuery += _PrimaryKeySchemaFilter;
            }

            describeQuery += " order by TABLE_SCHEMA, ORDINAL_POSITION";

            var descResult = RunQuery(describeQuery, args);

            string primaryKeyColumn = GetPrimaryKeyValue(
                RunQuery(primaryKeyQuery, args));

            var returnValue = new TableDescription(descResult);

            returnValue.PrimaryKeyColumnName = primaryKeyColumn;

            return returnValue;
        }

        private string GetPrimaryKeyValue(DataTable table)
        {
            if (table == null || table.Rows.Count == 0 ||
                table.Columns.Contains("COLUMN_NAME") == false)
            {
                return null;
            }
            else
            {
                var value = table.Rows[0]["COLUMN_NAME"].ToString();

                return value;
            }
        }

        private void AssertIsInitialized()
        {
            if (_IsInitialized == false)
            {
                throw new InvalidOperationException("Initialize() was not called.");
            }
        }

        public void Initialize(string connectionString)
        {
            if (string.IsNullOrEmpty(connectionString))
            {
                throw new ArgumentException($"{nameof(connectionString)} is null or empty.", nameof(connectionString));
            }

            _ConnectionString = connectionString;

            _IsInitialized = true;
        }

        /// <summary>
        /// List data and log files with their sizes.
        /// </summary>
        /// <param name="databaseName">Database to list files for, or null/empty for every
        /// database on the instance.</param>
        /// <param name="unreachableDatabases">Receives the names of databases whose files
        /// could not be read. Only Azure SQL Database, where each database has to be
        /// connected to separately, can produce any.</param>
        public DataTable GetDatabaseFiles(
            string databaseName = null, ICollection<string> unreachableDatabases = null)
        {
            AssertIsInitialized();

            var hasDatabaseName = string.IsNullOrWhiteSpace(databaseName) == false;

            try
            {
                if (hasDatabaseName == false)
                {
                    return RunQuery(DatabaseFileQueries.AllDatabases);
                }

                var args = new Dictionary<string, string>();

                args.Add(DatabaseFileQueries.ParameterDatabaseName, databaseName.Trim());

                return RunQuery(DatabaseFileQueries.SingleDatabase, args);
            }
            catch (SqlException ex) when (ex.Number == DatabaseFileQueries.InvalidObjectNameErrorNumber)
            {
                return GetDatabaseFilesOneDatabaseAtATime(
                    hasDatabaseName ? databaseName.Trim() : null, unreachableDatabases);
            }
        }

        /// <summary>
        /// How full each database's log is, 0 to 100, by database name. Empty when the
        /// server will not say.
        /// </summary>
        public Dictionary<string, decimal> GetLogUsedPercentByDatabase()
        {
            AssertIsInitialized();

            var returnValue = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            DataTable result;

            try
            {
                result = RunQuery(DatabaseFileQueries.LogSpace);
            }
            catch (SqlException)
            {
                return returnValue;
            }

            if (result == null || result.Columns.Count < 3)
            {
                return returnValue;
            }

            foreach (DataRow row in result.Rows)
            {
                if (row.IsNull(0) || row.IsNull(2))
                {
                    continue;
                }

                returnValue[row[0].ToString()] = Convert.ToDecimal(
                    row[2], System.Globalization.CultureInfo.InvariantCulture);
            }

            return returnValue;
        }

        /// <summary>
        /// The same server and credentials, connected to another database.
        /// </summary>
        public SqlServerDatabaseUtility ForDatabase(string databaseName)
        {
            AssertIsInitialized();

            var builder = new SqlConnectionStringBuilder(_ConnectionString);

            builder.InitialCatalog = databaseName;

            var returnValue = new SqlServerDatabaseUtility();

            returnValue.Initialize(builder.ConnectionString);

            return returnValue;
        }

        /// <summary>
        /// Where the log in use sits in one log file of the database this utility is
        /// connected to, or null where the server will not say (before SQL Server 2016 SP2,
        /// or without VIEW DATABASE STATE).
        /// </summary>
        public LogLayout GetLogLayout(string logicalFileName)
        {
            AssertIsInitialized();

            try
            {
                var fileIds = RunQuery(DatabaseFileQueries.FileId,
                    new Dictionary<string, string> { { "FILE_NAME", logicalFileName } });

                if (fileIds == null || fileIds.Rows.Count == 0)
                {
                    return null;
                }

                var result = RunQuery(DatabaseFileQueries.LogLayout,
                    new Dictionary<string, string> { { "FILE_ID", fileIds.Rows[0][0].ToString() } });

                if (result == null || result.Rows.Count == 0)
                {
                    return null;
                }

                var row = result.Rows[0];
                var culture = System.Globalization.CultureInfo.InvariantCulture;

                var returnValue = new LogLayout
                {
                    VirtualLogFileCount = Convert.ToInt32(row[0], culture),
                    ActiveVirtualLogFileCount = row.IsNull(1) ? 0 : Convert.ToInt32(row[1], culture),
                    LastActiveEndInMegabytes = Convert.ToDecimal(row[2], culture)
                };

                return returnValue.VirtualLogFileCount == 0 ? null : returnValue;
            }
            catch (SqlException)
            {
                return null;
            }
        }

        /// <summary>
        /// Runs statements one at a time on one connection, with no time limit, since a
        /// log backup or a shrink can take a long while. Messages the server prints go
        /// to <paramref name="onMessage"/>.
        /// </summary>
        public void ExecuteStatements(
            IEnumerable<string> statements, Action<string> onStatement = null, Action<string> onMessage = null)
        {
            AssertIsInitialized();

            using (var connection = new SqlConnection(_ConnectionString))
            {
                if (onMessage != null)
                {
                    connection.InfoMessage += (sender, e) => onMessage(e.Message);
                }

                connection.Open();

                foreach (var statement in statements)
                {
                    onStatement?.Invoke(statement);

                    using (var command = new SqlCommand(statement, connection))
                    {
                        command.CommandTimeout = 0;

                        // DBCC SHRINKFILE returns a result set, which is read and dropped
                        using (var reader = command.ExecuteReader())
                        {
                            do
                            {
                                while (reader.Read()) { }
                            }
                            while (reader.NextResult());
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Size and free space of every volume that holds a database file, or null where
        /// the server does not expose it (Azure SQL Database).
        /// </summary>
        public DataTable GetVolumes()
        {
            AssertIsInitialized();

            try
            {
                return RunQuery(DatabaseFileQueries.Volumes);
            }
            catch (SqlException)
            {
                return null;
            }
        }

        /// <summary>
        /// Azure SQL Database has no sys.master_files, and a connection only sees the
        /// files of the database it is connected to. So connect to each one in turn.
        /// </summary>
        private DataTable GetDatabaseFilesOneDatabaseAtATime(
            string databaseName, ICollection<string> unreachableDatabases)
        {
            var names = RunQuery(DatabaseFileQueries.OnlineDatabaseNames).Rows
                .Cast<DataRow>()
                .Select(x => x[0].ToString())
                .Where(x => databaseName == null ||
                    string.Equals(x, databaseName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            DataTable returnValue = null;

            foreach (var name in names)
            {
                var builder = new SqlConnectionStringBuilder(_ConnectionString);

                builder.InitialCatalog = name;

                var utility = new SqlServerDatabaseUtility();

                utility.Initialize(builder.ConnectionString);

                DataTable files;

                try
                {
                    files = utility.RunQuery(DatabaseFileQueries.CurrentDatabase);
                }
                catch (SqlException)
                {
                    unreachableDatabases?.Add(name);
                    continue;
                }

                if (returnValue == null)
                {
                    returnValue = files;
                }
                else
                {
                    returnValue.Merge(files);
                }
            }

            return returnValue;
        }

        public DataTable RunQuery(string query, Dictionary<string, string> args = null)
        {
            DataSet results = new DataSet();

            using (SqlConnection connection = new SqlConnection(_ConnectionString))
            {
                using (var command = GetSqlCommand(query, args))
                {
                    command.Connection = connection;

                    using (var adapter = new SqlDataAdapter(command))
                    {
                        adapter.Fill(results);
                    }
                }
            }

            if (results.Tables.Count == 0)
            {
                return null;
            }
            else
            {
                return results.Tables[0];
            }            
        }

        protected SqlCommand GetSqlCommand(string query, 
            Dictionary<string, string> args)
        {
            var command = new SqlCommand(query);

            if (args != null)
            {
                foreach (var key in args.Keys)
                {
                    var parameter = new SqlParameter();

                    parameter.ParameterName = String.Format("@{0}", key);
                    parameter.SqlDbType = SqlDbType.NVarChar;
                    parameter.Value = args[key];

                    command.Parameters.Add(parameter);
                }
            }

            return command;
        }
    }
}