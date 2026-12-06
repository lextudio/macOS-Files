// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.IO;
using System.Threading.Tasks;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Launching
{
	[TestClass]
	public sealed class MacOSLauncherServiceTests
	{
		[TestMethod]
		public async Task OpenAsyncReportsAnItemThatCannotBeOpened()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("open(1) is only available on macOS.");

			var missing = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.app");

			Assert.IsFalse(await new MacOSLauncherService().OpenAsync([missing]), "open(1) exits non-zero for a missing bundle.");
		}
	}
}
