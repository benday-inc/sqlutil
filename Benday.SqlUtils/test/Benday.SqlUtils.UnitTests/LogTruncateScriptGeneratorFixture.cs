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
        public void SwitchToSimple_SwitchesShrinksAndSwitchesBack()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "FULL")
            };

            var generator = new LogTruncateScriptGenerator { SwitchToSimple = true };

            var actual = generator.Generate(files);

            var toSimple = actual.IndexOf("ALTER DATABASE [Sales] SET RECOVERY SIMPLE;", StringComparison.Ordinal);
            var shrink = actual.IndexOf("DBCC SHRINKFILE (N'Sales_log', 64);", StringComparison.Ordinal);
            var toFull = actual.IndexOf("ALTER DATABASE [Sales] SET RECOVERY FULL;", StringComparison.Ordinal);

            Assert.IsGreaterThanOrEqualTo(0, toSimple);
            Assert.IsGreaterThan(toSimple, shrink);
            Assert.IsGreaterThan(shrink, toFull);
            Assert.DoesNotContain("BACKUP LOG", actual);
            StringAssert.Contains(actual, "-- BACKUP DATABASE [Sales] TO DISK = N'<backup directory>Sales.bak';");
            StringAssert.StartsWith(actual, "-- This script truncates logs by switching databases to the SIMPLE");
        }

        [TestMethod]
        public void SwitchToSimple_KeepSimple_DoesNotSwitchBack()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "BULK_LOGGED")
            };

            var generator = new LogTruncateScriptGenerator { SwitchToSimple = true, KeepSimple = true };

            var actual = generator.Generate(files);

            StringAssert.Contains(actual, "SET RECOVERY SIMPLE;");
            Assert.DoesNotContain("SET RECOVERY BULK_LOGGED", actual);
            StringAssert.Contains(actual, "-- Left in SIMPLE (it was BULK_LOGGED).");
        }

        [TestMethod]
        public void SwitchToSimple_DatabaseInAvailabilityGroup_BacksUpTheLogInstead()
        {
            var file = CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "FULL");
            file.IsInAvailabilityGroup = true;

            var generator = new LogTruncateScriptGenerator { SwitchToSimple = true, BackupDirectory = @"D:\b" };

            var actual = generator.Generate(new List<DatabaseFileInfo> { file });

            Assert.DoesNotContain("SET RECOVERY", actual);
            StringAssert.Contains(actual, "BACKUP LOG [Sales] TO DISK");
            StringAssert.Contains(actual, "In an availability group");
        }

        [TestMethod]
        public void SwitchToSimple_DatabaseAlreadySimple_IsJustShrunk()
        {
            var files = new List<DatabaseFileInfo> { CreateFile("Sales", "Sales_log", "LOG", 2048) };

            var actual = new LogTruncateScriptGenerator { SwitchToSimple = true }.Generate(files);

            Assert.DoesNotContain("ALTER DATABASE", actual);
            StringAssert.Contains(actual, "DBCC SHRINKFILE (N'Sales_log', 64);");
        }

        [TestMethod]
        public void CompressBackup_AddsWithCompression()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateFile("Sales", "Sales_log", "LOG", 2048, recoveryModel: "FULL")
            };

            var generator = new LogTruncateScriptGenerator { BackupDirectory = @"D:\Backups", CompressBackup = true };

            StringAssert.Contains(generator.Generate(files),
                @"BACKUP LOG [Sales] TO DISK = N'D:\Backups\Sales_log.trn' WITH COMPRESSION;");
        }

        [TestMethod]
        public void Drive_OnlyLogFilesOnThatDrive()
        {
            var onE = CreateFile("OnE", "OnE_log", "LOG", 2048);
            onE.PhysicalName = @"E:\sql-log\OnE_log.ldf";
            var onD = CreateFile("OnD", "OnD_log", "LOG", 2048);
            onD.PhysicalName = @"D:\sql-log\OnD_log.ldf";

            var actual = new LogTruncateScriptGenerator { Drive = "E" }.Generate(
                new List<DatabaseFileInfo> { onE, onD });

            StringAssert.Contains(actual, "USE [OnE];");
            Assert.DoesNotContain("OnD", actual);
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
