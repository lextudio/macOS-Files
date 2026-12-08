// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Abstractions.Devices;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Devices
{
	[TestClass]
	public sealed class IosDeviceListTests
	{
		private const string NoDevices = "+-o Root  <class IORegistryEntry, id 0x1, retain 3>\n";

		private string? tree = NoDevices;
		private int changes;

		private IosDeviceList CreateList()
		{
			var list = new IosDeviceList(() => tree);
			list.Changed += (_, _) => changes++;
			return list;
		}

		[TestMethod]
		public void TheListIsEmptyBeforeTheFirstRefresh()
			=> Assert.AreEqual(0, CreateList().Devices.Count);

		[TestMethod]
		public void AConnectedDeviceIsReportedOnce()
		{
			var list = CreateList();
			tree = IosUsbDevicesTests.Tree;

			Assert.IsTrue(list.Refresh());
			Assert.IsFalse(list.Refresh());

			Assert.AreEqual(2, list.Devices.Count);
			Assert.AreEqual(1, changes);
		}

		[TestMethod]
		public void ARemovedDeviceIsReported()
		{
			var list = CreateList();
			tree = IosUsbDevicesTests.Tree;
			list.Refresh();

			tree = NoDevices;

			Assert.IsTrue(list.Refresh());
			Assert.AreEqual(0, list.Devices.Count);
			Assert.AreEqual(2, changes);
		}

		[TestMethod]
		public void NothingIsReportedWhileNothingChanges()
		{
			var list = CreateList();

			Assert.IsFalse(list.Refresh());
			Assert.AreEqual(0, changes);
		}

		[TestMethod]
		public void AFailedReadKeepsTheLastDevices()
		{
			var list = CreateList();
			tree = IosUsbDevicesTests.Tree;
			list.Refresh();

			tree = null;

			Assert.IsFalse(list.Refresh());
			Assert.AreEqual(2, list.Devices.Count);
			Assert.AreEqual(1, changes);
		}
	}
}
