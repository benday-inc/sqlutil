using System.Collections.Generic;
using Benday.SqlUtils.Api;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Benday.SqlUtils.UnitTests
{
    [TestClass]
    public class LogCleanupAdvisorFixture
    {
        private static DatabaseFileInfo CreateLog(
            string databaseName, decimal size, string wait = "LOG_BACKUP",
            string recoveryModel = "FULL", string path = @"E:\sql-log\x.ldf")
        {
            return new DatabaseFileInfo
            {
                DatabaseName = databaseName,
                FileName = databaseName + "_log",
                FileType = "LOG",
                SizeInMegabytes = size,
                RecoveryModel = recoveryModel,
                LogReuseWait = wait,
                State = "ONLINE",
                PhysicalName = path
            };
        }

        [TestMethod]
        public void Suggestions_LargestFirst_DataFilesLeftOut()
        {
            var files = new List<DatabaseFileInfo>
            {
                CreateLog("Small", 500),
                CreateLog("Huge", 198625),
                new DatabaseFileInfo { DatabaseName = "Huge", FileType = "ROWS", SizeInMegabytes = 999999 },
                CreateLog("Big", 22916.63m)
            };

            var actual = new LogCleanupAdvisor().GetSuggestions(files);

            Assert.HasCount(3, actual);
            Assert.AreEqual("Huge", actual[0].File.DatabaseName);
            Assert.AreEqual("Big", actual[1].File.DatabaseName);
            Assert.AreEqual("Small", actual[2].File.DatabaseName);
        }

        [TestMethod]
        public void LogWaitingOnLogBackup_SuggestsBackupOrSimple()
        {
            var actual = new LogCleanupAdvisor().GetSuggestions(
                new List<DatabaseFileInfo> { CreateLog("Huge", 198625) })[0];

            Assert.AreEqual(LogCleanupAction.BackupLogOrSwitchToSimple, actual.Action);
            Assert.AreEqual(197601m, actual.CanFreeInMegabytes);
            StringAssert.Contains(actual.Suggestion, "switch to SIMPLE");
        }

        [TestMethod]
        public void LogWaitingOnLogBackupButMostlyEmpty_PointsAtCleanupLog()
        {
            var file = CreateLog("Huge", 198625);
            file.LogUsedPercent = 2.2m;

            var actual = new LogCleanupAdvisor().GetSuggestions(new List<DatabaseFileInfo> { file })[0];

            Assert.AreEqual(LogCleanupAction.BackupLogOrSwitchToSimple, actual.Action);
            Assert.DoesNotContain("No log backups", actual.Suggestion);
            StringAssert.Contains(actual.Suggestion, "cleanuplog --whatif");
        }

        [TestMethod]
        public void LogInAvailabilityGroup_DoesNotSuggestSimple()
        {
            var file = CreateLog("Huge", 5000);
            file.IsInAvailabilityGroup = true;

            var actual = new LogCleanupAdvisor().GetSuggestions(new List<DatabaseFileInfo> { file })[0];

            Assert.AreEqual(LogCleanupAction.BackupLogOrSwitchToSimple, actual.Action);
            Assert.DoesNotContain("switch to SIMPLE", actual.Suggestion);
        }

        [TestMethod]
        public void LogUnderMinimumSize_NoSuggestion()
        {
            var actual = new LogCleanupAdvisor().GetSuggestions(
                new List<DatabaseFileInfo> { CreateLog("Small", 1024) })[0];

            Assert.AreEqual(LogCleanupAction.None, actual.Action);
            Assert.AreEqual(string.Empty, actual.Suggestion);
            Assert.AreEqual(0m, actual.CanFreeInMegabytes);
        }

        [TestMethod]
        public void LogWithNothingHoldingIt_SuggestsShrink()
        {
            var actual = new LogCleanupAdvisor().GetSuggestions(
                new List<DatabaseFileInfo> { CreateLog("Idle", 5000, wait: "NOTHING", recoveryModel: "SIMPLE") })[0];

            Assert.AreEqual(LogCleanupAction.Shrink, actual.Action);
            Assert.AreEqual(3976m, actual.CanFreeInMegabytes);
        }

        [TestMethod]
        public void LogHeldByOpenTransaction_IsBlockedAndFreesNothing()
        {
            var actual = new LogCleanupAdvisor().GetSuggestions(
                new List<DatabaseFileInfo> { CreateLog("Busy", 5000, wait: "ACTIVE_TRANSACTION") })[0];

            Assert.AreEqual(LogCleanupAction.Blocked, actual.Action);
            Assert.AreEqual(0m, actual.CanFreeInMegabytes);
            StringAssert.Contains(actual.Suggestion, "DBCC OPENTRAN");
        }

        [TestMethod]
        public void MinimumSizeIsUsed()
        {
            var advisor = new LogCleanupAdvisor { MinimumSizeInMegabytes = 100 };

            var actual = advisor.GetSuggestions(new List<DatabaseFileInfo> { CreateLog("Db", 500) })[0];

            Assert.AreEqual(400m, actual.CanFreeInMegabytes);
        }

        [TestMethod]
        public void FilesAreAddedUpOnTheVolumeWithTheLongestMatchingMountPoint()
        {
            var volumes = new List<VolumeUsage>
            {
                new VolumeUsage { MountPoint = @"E:\", TotalInMegabytes = 1000, FreeInMegabytes = 50 },
                new VolumeUsage { MountPoint = @"E:\mount\", TotalInMegabytes = 1000, FreeInMegabytes = 900 },
                new VolumeUsage { MountPoint = @"D:\", TotalInMegabytes = 1000, FreeInMegabytes = 500 }
            };

            var files = new List<DatabaseFileInfo>
            {
                CreateLog("A", 300, path: @"E:\sql-log\a.ldf"),
                CreateLog("B", 40, path: @"e:\mount\b.ldf"),
                new DatabaseFileInfo { FileType = "ROWS", SizeInMegabytes = 200, PhysicalName = @"D:\sql-data\a.mdf" }
            };

            LogCleanupAdvisor.AssignFilesToVolumes(volumes, files);

            Assert.AreEqual(300m, volumes[0].LogInMegabytes);
            Assert.AreEqual(40m, volumes[1].LogInMegabytes);
            Assert.AreEqual(200m, volumes[2].DataInMegabytes);
            Assert.AreEqual(5.0m, volumes[0].FreePercent);
        }

        [TestMethod]
        public void IsOnDrive_AcceptsALetterADriveOrAFolder()
        {
            var file = CreateLog("A", 1, path: @"E:\sql-log\a.ldf");

            Assert.IsTrue(file.IsOnDrive("E"));
            Assert.IsTrue(file.IsOnDrive("e:"));
            Assert.IsTrue(file.IsOnDrive(@"E:\sql-log"));
            Assert.IsTrue(file.IsOnDrive(""));
            Assert.IsFalse(file.IsOnDrive("D"));
            Assert.IsFalse(file.IsOnDrive(@"E:\other"));
        }
    }
}
