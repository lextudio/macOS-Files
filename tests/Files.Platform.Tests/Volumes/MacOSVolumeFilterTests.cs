// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Volumes
{
	[TestClass]
	public sealed class MacOSVolumeFilterTests
	{
		[TestMethod]
		[DataRow("/")]
		[DataRow("/Volumes/USB Stick")]
		[DataRow("/Volumes/Backup")]
		public void ShowsTheBootVolumeAndUserVolumes(string mount)
			=> Assert.IsTrue(MacOSVolumeService.IsUserVisibleMount(mount));

		[TestMethod]
		[DataRow("/dev")]
		[DataRow("/System/Volumes/Data")]
		[DataRow("/System/Volumes/VM")]
		[DataRow("/private/var/vm")]
		[DataRow("/Volumes/.timemachine/1234/2026-12-01-000000.backup")]
		[DataRow("/Volumes/com.apple.TimeMachine.localsnapshots")]
		[DataRow("/Volumes/Backup/Backups.backupdb")]
		[DataRow("/Volumes/.hidden")]
		public void HidesSystemAndInternalMounts(string mount)
			=> Assert.IsFalse(MacOSVolumeService.IsUserVisibleMount(mount));

		[TestMethod]
		public void EjectUnmountsNetworkSharesAndEjectsDisks()
		{
			Assert.AreEqual("unmount", MacOSVolumeService.EjectVerb(System.IO.DriveType.Network), "A share has no disk: diskutil eject fails on it.");
			Assert.AreEqual("eject", MacOSVolumeService.EjectVerb(System.IO.DriveType.Removable));
			Assert.AreEqual("eject", MacOSVolumeService.EjectVerb(System.IO.DriveType.Fixed));
			Assert.AreEqual("eject", MacOSVolumeService.EjectVerb(System.IO.DriveType.Unknown));
		}

		[TestMethod]
		public void EverythingUnderVolumesCanBeEjectedButNotTheBootVolume()
		{
			Assert.IsTrue(MacOSVolumeService.IsEjectableMount("/Volumes/USB Stick"));
			Assert.IsTrue(MacOSVolumeService.IsEjectableMount("/Volumes/Disk Image"));
			Assert.IsFalse(MacOSVolumeService.IsEjectableMount("/"));
		}

		[TestMethod]
		public void VolumeNameIgnoresAMountPathReturnedAsLabel()
		{
			Assert.AreEqual("USB Stick", MacOSVolumeService.VolumeNameFromLabel("USB Stick"));
			Assert.IsNull(MacOSVolumeService.VolumeNameFromLabel("/Volumes/USB Stick"));
			Assert.IsNull(MacOSVolumeService.VolumeNameFromLabel(""));
			Assert.IsNull(MacOSVolumeService.VolumeNameFromLabel(null));
		}
	}
}
