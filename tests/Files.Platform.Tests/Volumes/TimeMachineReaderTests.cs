// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Files.Platform.Abstractions.Volumes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Volumes
{
	[TestClass]
	public sealed class TimeMachineReaderTests
	{
		private const string Destination = "Name          : Backup\nMount Point   : /Volumes/Backup\n";

		private readonly List<string> verbs = [];
		private DateTimeOffset now = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);
		private string destinationInfo = Destination;
		private string? stopResult = string.Empty;
		private string? statusResult = "{\n    DestinationMountPoint = \"/Volumes/Backup\";\n    Percent = \"0.5\";\n    Running = 1;\n}";

		private TimeMachineReader CreateReader()
			=> new(verb =>
			{
				verbs.Add(verb);
				return verb switch
				{
					"destinationinfo" => destinationInfo,
					"status" => statusResult,
					"stopbackup" => stopResult,
					_ => string.Empty,
				};
			}, () => now);

		[TestMethod]
		public void DestinationsAreReadOnceForAllTheDrivesThatLoadTogether()
		{
			var reader = CreateReader();

			for (var drive = 0; drive < 5; drive++)
				CollectionAssert.AreEqual(new[] { "/Volumes/Backup" }, reader.GetDestinationMountPoints().ToArray());

			Assert.AreEqual(1, verbs.Count(verb => verb == "destinationinfo"));
		}

		[TestMethod]
		public void DestinationsAreReadAgainAfterTheLifetime()
		{
			var reader = CreateReader();
			_ = reader.GetDestinationMountPoints();

			destinationInfo = string.Empty;
			now += TimeMachineReader.DestinationLifetime - TimeSpan.FromMilliseconds(1);
			Assert.AreEqual(1, reader.GetDestinationMountPoints().Count, "Still inside the lifetime.");

			now += TimeSpan.FromMilliseconds(1);
			Assert.AreEqual(0, reader.GetDestinationMountPoints().Count);
			Assert.AreEqual(2, verbs.Count(verb => verb == "destinationinfo"));
		}

		[TestMethod]
		public void DestinationsAreReadAgainWhenTheClockWentBack()
		{
			var reader = CreateReader();
			_ = reader.GetDestinationMountPoints();

			now -= TimeSpan.FromHours(1);
			_ = reader.GetDestinationMountPoints();

			Assert.AreEqual(2, verbs.Count(verb => verb == "destinationinfo"));
		}

		[TestMethod]
		public void StatusIsNeverCached()
		{
			var reader = CreateReader();

			var first = reader.GetStatus();
			_ = reader.GetStatus();

			Assert.IsTrue(first.Running);
			Assert.AreEqual(0.5, first.Percent);
			Assert.AreEqual("/Volumes/Backup", first.MountPoint);
			Assert.AreEqual(2, verbs.Count(verb => verb == "status"));
		}

		[TestMethod]
		public void StopBackupRunsTheStopVerb()
		{
			Assert.IsTrue(CreateReader().StopBackup());

			CollectionAssert.AreEqual(new[] { "stopbackup" }, verbs);
		}

		[TestMethod]
		public void AFailedStopIsReportedWhileTheBackupStillRuns()
		{
			stopResult = null;

			Assert.IsFalse(CreateReader().StopBackup());
		}

		[TestMethod]
		public void AFailedStopIsNotReportedWhenTheBackupIsAlreadyOver()
		{
			stopResult = null;
			statusResult = "{\n    Running = 0;\n}";

			Assert.IsTrue(CreateReader().StopBackup());
		}

		[TestMethod]
		public void AFailedStopIsNotReportedWhenTheStatusCannotBeRead()
		{
			stopResult = null;
			statusResult = null;

			Assert.IsTrue(CreateReader().StopBackup());
		}

		[TestMethod]
		public void FailedReadsGiveNoDestinationsAndAnIdleStatus()
		{
			destinationInfo = null!;
			statusResult = null;
			var reader = CreateReader();

			Assert.AreEqual(0, reader.GetDestinationMountPoints().Count);
			Assert.IsFalse(reader.GetStatus().Running);
		}
	}
}
