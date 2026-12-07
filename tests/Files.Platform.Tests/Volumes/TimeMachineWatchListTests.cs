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
		public void MountedDestinationsAreKept()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			var nas = new object();
			list.Add(backup, "/Volumes/Backup");
			list.Add(nas, "/Volumes/NAS");

			var alive = list.Prune(_ => true);

			CollectionAssert.AreEqual(new[] { (backup, "/Volumes/Backup"), (nas, "/Volumes/NAS") }, alive.ToArray());
		}

		[TestMethod]
		public void AnEjectedDestinationIsDroppedForGood()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			var nas = new object();
			list.Add(backup, "/Volumes/Backup");
			list.Add(nas, "/Volumes/NAS");

			Assert.AreEqual(1, list.Prune(mountPoint => mountPoint != "/Volumes/Backup").Count);

			// Mounted again later, it only comes back through a new registration
			var alive = list.Prune(_ => true);
			CollectionAssert.AreEqual(new[] { (nas, "/Volumes/NAS") }, alive.ToArray());
		}

		[TestMethod]
		public void TheListEmptiesWhenEveryDestinationIsGone()
		{
			var list = new TimeMachineWatchList<object>();
			list.Add(new object(), "/Volumes/Backup");

			Assert.AreEqual(0, list.Prune(_ => false).Count);
			Assert.AreEqual(0, list.Prune(_ => true).Count);
		}

		[TestMethod]
		public void RegisteringAnItemAgainReplacesItsEntry()
		{
			var list = new TimeMachineWatchList<object>();
			var backup = new object();
			list.Add(backup, "/Volumes/Old");
			list.Add(backup, "/Volumes/Backup");

			CollectionAssert.AreEqual(new[] { (backup, "/Volumes/Backup") }, list.Prune(_ => true).ToArray());
		}

		[TestMethod]
		public void ACollectedItemIsDropped()
		{
			var list = new TimeMachineWatchList<object>();
			AddUnreferenced(list);

			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();

			Assert.AreEqual(0, list.Prune(_ => true).Count);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void AddUnreferenced(TimeMachineWatchList<object> list)
			=> list.Add(new object(), "/Volumes/Backup");
	}
}
