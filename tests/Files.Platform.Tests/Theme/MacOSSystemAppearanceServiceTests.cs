// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Theme
{
	[TestClass]
	public sealed class MacOSSystemAppearanceServiceTests
	{
		[TestMethod]
		public void TwoReadingsOfTheSameAppearanceAreEqual()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("`defaults` is macOS only.");

			// The service raises Changed when a reading differs from the last one
			Assert.AreEqual(MacOSSystemAppearanceService.Read(), MacOSSystemAppearanceService.Read());
		}
	}
}
