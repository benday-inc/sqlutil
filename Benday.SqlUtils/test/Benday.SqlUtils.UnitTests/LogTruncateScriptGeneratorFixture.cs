using System;
using System.Collections.Generic;
using System.Data;
using Benday.SqlUtils.Api;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Benday.SqlUtils.UnitTests
{
    [TestClass]
    public class LogTruncateScriptGeneratorFixture
    {
        private static DatabaseFileInfo CreateFile(
            string databaseName, string fileName, string fileType, decimal size,
            string recoveryModel = "SIMPLE", string state = "ONLINE", bool isReadOnly = false)
        {
            return new DatabaseFileInfo
            {
                DatabaseName = databaseName,
                FileName = fileName,
                FileType = fileType,
                SizeInMegabytes = size,
                RecoveryModel = recoveryModel,
                LogReuseWait = "NOTHING",
                State = state,
                IsReadOnly = isReadOnly
            };
        }

        [TestMethod]
        public void SimpleRecovery_ChecksPointsAndShrinksLogFileOnly()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales", "ROWS", 5000),
                CreateFile("Sales", "Sales_log", "LOG", 2048.5m)
            };

            var actual = new LogTruncateScriptGenerator().Generate(files);

            StringAssert.Contains(actual, "USE [Sales];");
            StringAssert.Contains(actual, "CHECKPOINT;");
            StringAssert.Contains(actual, "DBCC SHRINKFILE (N'Sales_log', 64); -- currently 2048.50 MB");
            Assert.DoesNotContain("BACKUP LOG", actual);
            Assert.DoesNotContain("N'Sales',", actual, "Data files should not be shrunk.");
        }

        [TestMethod]
        public void FullRecovery_WithoutBackupDirectory_WritesBackupAsComment()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "FULL")
            };

            var actual = new LogTruncateScriptGenerator().Generate(files);

            StringAssert.Contains(actual,
                "-- BACKUP LOG [Sales] TO DISK = N'<backup directory>Sales_log.trn';");
            StringAssert.Contains(actual, "DBCC SHRINKFILE (N'Sales_log', 64);");
        }

        [TestMethod]
        public void FullRecovery_WithBackupDirectory_WritesBackupStatement()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "FULL")
            };

            var generator = new LogTruncateScriptGenerator { BackupDirectory = @"D:\Backups" };

            var actual = generator.Generate(files);

            StringAssert.Contains(actual,
                @"BACKUP LOG [Sales] TO DISK = N'D:\Backups\Sales_log.trn';");
            Assert.DoesNotContain("-- BACKUP LOG", actual);
            Assert.IsLessThan(
                actual.IndexOf("DBCC SHRINKFILE", StringComparison.Ordinal),
                actual.IndexOf("BACKUP LOG", StringComparison.Ordinal),
                "The log backup has to come before the shrink.");
        }

        [TestMethod]
        public void BackupDirectory_LinuxPath_UsesForwardSlash()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "FULL")
            };

            var generator = new LogTruncateScriptGenerator { BackupDirectory = "/var/opt/mssql/backup" };

            StringAssert.Contains(generator.Generate(files),
                "TO DISK = N'/var/opt/mssql/backup/Sales_log.trn';");
        }

        [TestMethod]
        public void AzureSqlDatabase_NoLogBackupEvenWithBackupDirectory()
        {
            var file = CreateFile("Sales", "log", "LOG", 2048, recoveryModel: "FULL");
            file.EngineEdition = 5;

            var generator = new LogTruncateScriptGenerator { BackupDirectory = @"D:\Backups" };

            var actual = generator.Generate(new List<DatabaseFileInfo> { file });

            Assert.DoesNotContain("BACKUP LOG [", actual);
            StringAssert.Contains(actual, "while connected to this database");
            StringAssert.Contains(actual, "DBCC SHRINKFILE (N'log', 64);");
        }

        [TestMethod]
        public void LogFilesAtOrBelowTargetSizeAreSkipped()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Small", "Small_log", "LOG", 64),
                CreateFile("Big", "Big_log", "LOG", 65)
            };

            var actual = new LogTruncateScriptGenerator().Generate(files);

            Assert.DoesNotContain("Small", actual);
            StringAssert.Contains(actual, "DBCC SHRINKFILE (N'Big_log', 64);");
        }

        [TestMethod]
        public void TargetSizeIsUsed()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048)
            };

            var generator = new LogTruncateScriptGenerator { TargetSizeInMegabytes = 512 };

            StringAssert.Contains(generator.Generate(files), "DBCC SHRINKFILE (N'Sales_log', 512);");
        }

        [TestMethod]
        public void SystemDatabasesAreSkippedUnlessIncluded()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("tempdb", "templog", "LOG", 2048),
                CreateFile("msdb", "MSDBLog", "LOG", 2048)
            };

            Assert.AreEqual(string.Empty, new LogTruncateScriptGenerator().Generate(files));

            var actual = new LogTruncateScriptGenerator { IncludeSystemDatabases = true }.Generate(files);

            StringAssert.Contains(actual, "USE [tempdb];");
            StringAssert.Contains(actual, "USE [msdb];");
        }

        [TestMethod]
        public void OfflineAndReadOnlyDatabasesAreSkippedWithAComment()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Archive", "Archive_log", "LOG", 2048, isReadOnly: true),
                CreateFile("Gone", "Gone_log", "LOG", 2048, state: "OFFLINE")
            };

            var actual = new LogTruncateScriptGenerator().Generate(files);

            StringAssert.Contains(actual, "-- Skipped [Archive]: database is read-only.");
            StringAssert.Contains(actual, "-- Skipped [Gone]: database is OFFLINE.");
            Assert.DoesNotContain("SHRINKFILE", actual);
        }

        [TestMethod]
        public void NamesAreEscaped()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Bob]s 'DB'", "Bob's_log", "LOG", 2048, recoveryModel: "FULL")
            };

            var actual = new LogTruncateScriptGenerator().Generate(files);

            StringAssert.Contains(actual, "USE [Bob]]s 'DB'];");
            StringAssert.Contains(actual, "DBCC SHRINKFILE (N'Bob''s_log', 64);");
            StringAssert.Contains(actual, "N'<backup directory>Bob_s__DB__log.trn'");
        }

        [TestMethod]
        public void DatabaseFileInfo_FromDataTable()
        {
            var table = new DataTable();
            table.Columns.Add(DatabaseFileQueries.ColumnDatabaseName, typeof(string));
            table.Columns.Add(DatabaseFileQueries.ColumnFileName, typeof(string));
            table.Columns.Add(DatabaseFileQueries.ColumnFileType, typeof(string));
            table.Columns.Add(DatabaseFileQueries.ColumnSizeInMegabytes, typeof(decimal));
            table.Columns.Add(DatabaseFileQueries.ColumnRecoveryModel, typeof(string));
            table.Columns.Add(DatabaseFileQueries.ColumnLogReuseWait, typeof(string));
            table.Columns.Add(DatabaseFileQueries.ColumnState, typeof(string));
            table.Columns.Add(DatabaseFileQueries.ColumnIsReadOnly, typeof(int));
            table.Columns.Add(DatabaseFileQueries.ColumnPhysicalName, typeof(string));
            table.Rows.Add("Sales", "Sales_log", "LOG", 12.5m, "FULL", "LOG_BACKUP", "ONLINE", 1, "/data/Sales_log.ldf");
            table.Rows.Add("Sales", "Sales", "ROWS", 100m, "FULL", DBNull.Value, "ONLINE", 0, "/data/Sales.mdf");

            var actual = DatabaseFileInfo.FromDataTable(table);

            Assert.HasCount(2, actual);
            Assert.AreEqual("Sales", actual[0].DatabaseName);
            Assert.AreEqual("Sales_log", actual[0].FileName);
            Assert.IsTrue(actual[0].IsLogFile);
            Assert.AreEqual(12.5m, actual[0].SizeInMegabytes);
            Assert.AreEqual("FULL", actual[0].RecoveryModel);
            Assert.AreEqual("LOG_BACKUP", actual[0].LogReuseWait);
            Assert.IsTrue(actual[0].IsReadOnly);
            Assert.AreEqual("/data/Sales_log.ldf", actual[0].PhysicalName);
            Assert.IsFalse(actual[1].IsLogFile);
            Assert.IsFalse(actual[1].IsReadOnly);
            Assert.AreEqual(string.Empty, actual[1].LogReuseWait);
            Assert.IsEmpty(DatabaseFileInfo.FromDataTable(null));
        }
    }
}
