using System;
using Benday.SqlUtils.Api;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Benday.SqlUtils.UnitTests
{
    [TestClass]
    public class LogShrinkPlannerFixture
    {
        private static DatabaseFileInfo CreateLog(
            decimal size = 198625, string wait = "LOG_BACKUP", string recoveryModel = "FULL")
        {
            return new DatabaseFileInfo
            {
                DatabaseName = "Tfs_WebApps",
                FileName = "Tfs_WebApps_log",
                FileType = "LOG",
                SizeInMegabytes = size,
                RecoveryModel = recoveryModel,
                LogReuseWait = wait,
                State = "ONLINE",
                PhysicalName = @"E:\sql-log\Tfs_WebApps_log.ldf"
            };
        }

        private static LogLayout CreateLayout(decimal lastActiveEnd)
        {
            return new LogLayout
            {
                VirtualLogFileCount = 400,
                ActiveVirtualLogFileCount = 1,
                LastActiveEndInMegabytes = lastActiveEnd
            };
        }

        private static LogShrinkOptions CreateOptions()
        {
            return new LogShrinkOptions { Timestamp = new DateTime(2026, 12, 22, 9, 30, 5) };
        }

        [TestMethod]
        public void FileAtOrUnderTarget_NothingToDo()
        {
            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(size: 1024), CreateLayout(10), CreateOptions());

            Assert.AreEqual(LogShrinkVerdict.NothingToDo, plan.Verdict);
            Assert.IsFalse(plan.CanRun);
            Assert.AreEqual(string.Empty, plan.Problem);
        }

        [TestMethod]
        public void LogInUseAtStartOfFile_ShrinkNow_NoBackupNeededForOnePass()
        {
            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(600), CreateOptions());

            Assert.AreEqual(LogShrinkVerdict.ShrinkNow, plan.Verdict);
            Assert.IsTrue(plan.CanRun);
            Assert.AreEqual(1024m, plan.ShrinkNowWouldReachInMegabytes);
            Assert.AreEqual(1, plan.MaximumPasses);
            CollectionAssert.AreEqual(
                new[] { "CHECKPOINT;", "DBCC SHRINKFILE (N'Tfs_WebApps_log', 1024);" },
                plan.GetPass(1));
        }

        [TestMethod]
        public void LogInUseAtEndOfFile_FullRecovery_NoBackupPath_CannotRun()
        {
            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(198600), CreateOptions());

            Assert.AreEqual(LogShrinkVerdict.MoveActiveLogFirst, plan.Verdict);
            Assert.AreEqual(198600m, plan.ShrinkNowWouldReachInMegabytes);
            Assert.IsFalse(plan.CanRun);
            StringAssert.Contains(plan.Problem, "--backuppath");
            StringAssert.Contains(plan.Problem, "--switchtosimple");
        }

        [TestMethod]
        public void LogInUseAtEndOfFile_BackupPath_BacksUpEachPassToItsOwnFile()
        {
            var options = CreateOptions();
            options.BackupDirectory = @"D:\sql-backup";
            options.CompressBackup = true;

            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(198600), options);

            Assert.IsTrue(plan.CanRun);
            Assert.IsTrue(plan.UsesLogBackup);
            Assert.AreEqual(4, plan.MaximumPasses);
            Assert.IsEmpty(plan.Before);
            Assert.IsEmpty(plan.After);

            CollectionAssert.AreEqual(
                new[]
                {
                    "CHECKPOINT;",
                    @"BACKUP LOG [Tfs_WebApps] TO DISK = N'D:\sql-backup\Tfs_WebApps_log_20261222_093005_1.trn' WITH COMPRESSION;",
                    "DBCC SHRINKFILE (N'Tfs_WebApps_log', 1024);"
                },
                plan.GetPass(1));

            StringAssert.Contains(plan.GetPass(2)[1], "_093005_2.trn");
        }

        [TestMethod]
        public void ShrinkNowWithBackupPath_FirstPassHasNoBackup_LaterPassesDo()
        {
            var options = CreateOptions();
            options.BackupDirectory = @"D:\sql-backup";

            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(600), options);

            Assert.HasCount(2, plan.GetPass(1));
            Assert.HasCount(3, plan.GetPass(2));
        }

        [TestMethod]
        public void SwitchToSimple_SwitchesBeforeAndBackAfter()
        {
            var options = CreateOptions();
            options.SwitchToSimple = true;

            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(198600), options);

            Assert.IsTrue(plan.CanRun);
            Assert.IsTrue(plan.UsesSimpleRecovery);
            CollectionAssert.AreEqual(
                new[] { "ALTER DATABASE [Tfs_WebApps] SET RECOVERY SIMPLE;" }, plan.Before);
            CollectionAssert.AreEqual(
                new[] { "ALTER DATABASE [Tfs_WebApps] SET RECOVERY FULL;" }, plan.After);
            Assert.HasCount(2, plan.GetPass(2));
        }

        [TestMethod]
        public void KeepSimple_DoesNotSwitchBack()
        {
            var options = CreateOptions();
            options.KeepSimple = true;

            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(198600), options);

            Assert.HasCount(1, plan.Before);
            Assert.IsEmpty(plan.After);
        }

        [TestMethod]
        public void SwitchToSimple_AvailabilityGroup_CannotRun()
        {
            var file = CreateLog();
            file.IsInAvailabilityGroup = true;

            var options = CreateOptions();
            options.SwitchToSimple = true;

            var plan = new LogShrinkPlanner().CreatePlan(file, CreateLayout(198600), options);

            Assert.IsFalse(plan.CanRun);
            StringAssert.Contains(plan.Problem, "availability group");
            Assert.IsEmpty(plan.Before);
        }

        [TestMethod]
        public void SimpleRecovery_CheckpointAndShrinkOnly()
        {
            var plan = new LogShrinkPlanner().CreatePlan(
                CreateLog(wait: "NOTHING", recoveryModel: "SIMPLE"), CreateLayout(198600), CreateOptions());

            Assert.IsTrue(plan.CanRun);
            Assert.AreEqual(4, plan.MaximumPasses);
            Assert.HasCount(2, plan.GetPass(3));
        }

        [TestMethod]
        public void OpenTransaction_Blocked()
        {
            var plan = new LogShrinkPlanner().CreatePlan(
                CreateLog(wait: "ACTIVE_TRANSACTION"), CreateLayout(198600), CreateOptions());

            Assert.AreEqual(LogShrinkVerdict.Blocked, plan.Verdict);
            Assert.IsFalse(plan.CanRun);
            StringAssert.Contains(plan.Finding, "DBCC OPENTRAN");
        }

        [TestMethod]
        public void NoLayout_WaitingOnLogBackup_NeedsBackupOrSimple()
        {
            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), null, CreateOptions());

            Assert.AreEqual(LogShrinkVerdict.MoveActiveLogFirst, plan.Verdict);
            Assert.IsNull(plan.ShrinkNowWouldReachInMegabytes);
            Assert.IsFalse(plan.CanRun);
        }

        [TestMethod]
        public void HasReachedTarget_AllowsALittleOver()
        {
            var plan = new LogShrinkPlanner().CreatePlan(CreateLog(), CreateLayout(600), CreateOptions());

            Assert.IsTrue(plan.HasReachedTarget(1100));
            Assert.IsFalse(plan.HasReachedTarget(1200));
        }
    }
}
