// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.Platform.Linux.Recent;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace Files.Platform.Tests.Recent
{
	/// <summary>
	/// The GNOME privacy switch that gates recording and showing recently used files.
	/// </summary>
	[TestClass]
	public sealed class RecentFilesPrivacyTests
	{
		[TestMethod]
		public void False_Reply_DisablesRecording()
		{
			Assert.IsFalse(GSettingsRecentFilesPrivacy.Resolve("false"));
			Assert.IsFalse(GSettingsRecentFilesPrivacy.Resolve("  false  "));
		}

		[TestMethod]
		public void Other_Replies_EnableRecording()
		{
			Assert.IsTrue(GSettingsRecentFilesPrivacy.Resolve("true"));
			Assert.IsTrue(GSettingsRecentFilesPrivacy.Resolve(null));
			Assert.IsTrue(GSettingsRecentFilesPrivacy.Resolve(string.Empty));
			Assert.IsTrue(GSettingsRecentFilesPrivacy.Resolve("garbage"));
		}

		[TestMethod]
		public void Service_HonoursTheReader()
		{
			Assert.IsFalse(new GSettingsRecentFilesPrivacy(_ => "false").ShouldRecordRecentFiles());
			Assert.IsTrue(new GSettingsRecentFilesPrivacy(_ => "true").ShouldRecordRecentFiles());

			// A missing or unreadable preference records recent files
			Assert.IsTrue(new GSettingsRecentFilesPrivacy(_ => null).ShouldRecordRecentFiles());
		}

		[TestMethod]
		public void Service_ReadsOncePerProcess()
		{
			var reads = 0;
			var privacy = new GSettingsRecentFilesPrivacy(_ => { reads++; return "true"; });

			Assert.IsTrue(privacy.ShouldRecordRecentFiles());
			Assert.IsTrue(privacy.ShouldRecordRecentFiles());
			Assert.AreEqual(1, reads);
		}
	}
}
