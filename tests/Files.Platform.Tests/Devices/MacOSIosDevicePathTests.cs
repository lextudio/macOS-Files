// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Devices
{
	[TestClass]
	public sealed class MacOSIosDevicePathTests
	{
		[TestMethod]
		public void ADevicePathIsRecognised()
		{
			Assert.IsTrue(MacOSIosDevicePath.Is(MacOSIosDevicePath.For("18087936")));
			Assert.IsTrue(MacOSIosDevicePath.Is(MacOSIosDevicePath.For("iPod touch@00130000")));
		}

		[TestMethod]
		[DataRow(null)]
		[DataRow("")]
		[DataRow("Home")]
		[DataRow("/Volumes/iPad")]
		[DataRow("/Users/me/ios-device:///1")]
		public void OtherPathsAreNot(string? path)
			=> Assert.IsFalse(MacOSIosDevicePath.Is(path));

		[TestMethod]
		public void DifferentDevicesGetDifferentPaths()
			=> Assert.AreNotEqual(MacOSIosDevicePath.For("1"), MacOSIosDevicePath.For("2"));
	}
}
