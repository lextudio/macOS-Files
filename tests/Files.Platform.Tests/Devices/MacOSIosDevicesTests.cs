// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using Files.Platform.Abstractions.Devices;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Devices
{
	[TestClass]
	public sealed class MacOSIosDevicesTests
	{
		[TestMethod]
		public void TheRealUsbTreeCanBeReadAndParsed()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("ioreg is macOS only.");

			var tree = MacOSIosDevices.ReadUsbTree();
			Assert.IsNotNull(tree, "ioreg could not be run.");

			// Whatever is plugged in, a device that is found has a name and an id
			foreach (var device in IosUsbDevices.Parse(tree))
			{
				Assert.IsFalse(string.IsNullOrEmpty(device.Id));
				Assert.IsFalse(string.IsNullOrEmpty(device.Name));
			}
		}
	}
}
