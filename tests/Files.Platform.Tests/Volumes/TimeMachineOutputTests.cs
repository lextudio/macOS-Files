// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Abstractions.Volumes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Volumes
{
	[TestClass]
	public sealed class TimeMachineOutputTests
	{
		// Captured from "tmutil status" while a backup to /Volumes/Backup was copying.
		private const string RunningStatus = """
Backup session status:
{
    BackupPhase = Copying;
    ClientID = "com.apple.backupd";
    DateOfStateChange = "2026-11-28 3:30:48\U202fPM +0000";
    DestinationID = "337E28DA-9756-475B-AAFF-14B275DBB5CC";
    DestinationMountPoint = "/Volumes/Backup";
    FractionOfProgressBar = "0.9";
    Progress =     {
        Percent = "0.7134215473666412";
        TimeRemaining = "4622.494686828025";
        "_raw_Percent" = "0.7134215473666412";
        "_raw_totalBytes" = 802748104704;
        bytes = 4775485440;
        files = 13690;
        totalBytes = 802748104704;
        totalFiles = 6376720;
    };
    Running = 1;
    attemptOptions = 1;
}
""";

		// Captured from "tmutil destinationinfo" on a Mac with one local destination.
		private const string DestinationInfo = """
====================================================
Name          : Backup
Kind          : Local
Mount Point   : /Volumes/Backup
ID            : 337E28DA-9756-475B-AAFF-14B275DBB5CC
""";

		[TestMethod]
		public void ParseStatus_ReadsRunningBackup()
		{
			var status = TimeMachineOutput.ParseStatus(RunningStatus);

			Assert.IsTrue(status.Running);
			Assert.AreEqual(0.7134215473666412, status.Percent, 1e-9);
			Assert.AreEqual("/Volumes/Backup", status.MountPoint);
		}

		[TestMethod]
		public void ParseStatus_ReadsIdleSession()
		{
			var status = TimeMachineOutput.ParseStatus("""
Backup session status:
{
    Running = 0;
}
""");

			Assert.IsFalse(status.Running);
			Assert.AreEqual(0d, status.Percent);
			Assert.IsNull(status.MountPoint);
		}

		[TestMethod]
		[DataRow("Running = 11;")]
		[DataRow("Running = 01;")]
		[DataRow("Running = \"yes1\";")]
		[DataRow("Running = ;")]
		public void ParseStatus_OnlyTheValueOneMeansRunning(string line)
			=> Assert.IsFalse(TimeMachineOutput.ParseStatus("{\n    " + line + "\n}").Running);

		[TestMethod]
		public void ParseStatus_TreatsEmptyOutputAsIdle()
		{
			var status = TimeMachineOutput.ParseStatus(string.Empty);

			Assert.AreEqual(TimeMachineStatus.Idle, status);
		}

		[TestMethod]
		public void ParseStatus_IgnoresOtherProgressKeys()
		{
			var status = TimeMachineOutput.ParseStatus("""
{
    FractionOfProgressBar = "0.9";
    Running = 1;
}
""");

			Assert.IsTrue(status.Running);
			Assert.AreEqual(0d, status.Percent, "Only the nested Progress.Percent line counts.");
		}

		[TestMethod]
		public void ParseStatus_ClampsNegativePercent()
		{
			// tmutil reports -1 while it is still working out the estimate
			var status = TimeMachineOutput.ParseStatus("""
{
    Percent = "-1";
    Running = 1;
}
""");

			Assert.AreEqual(0d, status.Percent);
		}

		[TestMethod]
		public void ParseDestinationMountPoints_ReadsEveryDestination()
		{
			var output = DestinationInfo + """

====================================================
Name          : NAS
Kind          : Network
ID            : 0A1B2C3D-0000-0000-0000-000000000000
""";

			var mountPoints = TimeMachineOutput.ParseDestinationMountPoints(output);

			CollectionAssert.AreEqual(new[] { "/Volumes/Backup" }, mountPoints.ToArray());
		}

		[TestMethod]
		public void ParseDestinationMountPoints_ReturnsEmptyWithoutDestinations()
		{
			Assert.AreEqual(0, TimeMachineOutput.ParseDestinationMountPoints("No destinations configured").Count);
		}
	}
}
