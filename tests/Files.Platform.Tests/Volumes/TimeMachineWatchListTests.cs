// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Volumes
{
	[TestClass]
	public sealed class TimeMachineWatchListTests
	{
		[TestMethod]
		public void RegisteredDestinationsAreListed()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			var nas = new object();
			list.Add(backup, "/Volumes/Backup");
			list.Add(nas, "/Volumes/NAS");

			CollectionAssert.AreEqual(new[] { (backup, "/Volumes/Backup"), (nas, "/Volumes/NAS") }, Items(list));
		}

		[TestMethod]
		public void ARemovedDestinationIsDroppedForGood()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			var nas = new object();
			list.Add(backup, "/Volumes/Backup");
			list.Add(nas, "/Volumes/NAS");

			list.Remove([list.Snapshot().Single(entry => entry.MountPoint == "/Volumes/Backup").Id]);

			CollectionAssert.AreEqual(new[] { (nas, "/Volumes/NAS") }, Items(list));
			Assert.IsFalse(list.IsEmpty);
		}

		[TestMethod]
		public void TheListEmptiesWhenEveryDestinationIsRemoved()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			list.Add(backup, "/Volumes/Backup");
			Assert.IsFalse(list.IsEmpty);

			list.Remove(list.Snapshot().Select(entry => entry.Id).ToArray());

			Assert.IsTrue(list.IsEmpty);
			GC.KeepAlive(backup);
		}

		[TestMethod]
		public void RemovingNothingKeepsEverything()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			list.Add(backup, "/Volumes/Backup");

			list.Remove([]);

			CollectionAssert.AreEqual(new[] { (backup, "/Volumes/Backup") }, Items(list));
		}

		[TestMethod]
		public void RegisteringAnItemAgainReplacesItsEntry()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			list.Add(backup, "/Volumes/Old");
			list.Add(backup, "/Volumes/Backup");

			CollectionAssert.AreEqual(new[] { (backup, "/Volumes/Backup") }, Items(list));
		}

		[TestMethod]
		public void AnItemRegisteredAgainAfterTheSnapshotSurvivesTheRemoval()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			list.Add(backup, "/Volumes/Backup");
			var stale = list.Snapshot().Select(entry => entry.Id).ToArray();

			// The volume was mounted again while the old registration was being probed
			list.Add(backup, "/Volumes/Backup");
			list.Remove(stale);

			CollectionAssert.AreEqual(new[] { (backup, "/Volumes/Backup") }, Items(list));
		}

		[TestMethod]
		public void ACollectedItemIsDropped()
		{
			var list = new TimeMachineWatchList<object>();
			AddUnreferenced(list);

			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();

			Assert.AreEqual(0, list.Snapshot().Count);
			Assert.IsTrue(list.IsEmpty);
		}

		private static (object, string)[] Items(TimeMachineWatchList<object> list)
			=> list.Snapshot().Select(entry => (entry.Item, entry.MountPoint)).ToArray();

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void AddUnreferenced(TimeMachineWatchList<object> list)
			=> list.Add(new object(), "/Volumes/Backup");
	}
}
