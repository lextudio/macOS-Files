// Copyright (c) Files Community
// Licensed under the MIT License.

using System.IO;
using System.Threading.Tasks;
using Files.Platform.Abstractions.Wallpaper;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Wallpaper
{
	// Only the paths that return before touching the desktop are tested: a test must not change the user's wallpaper.
	[TestClass]
	public sealed class MacOSWallpaperServiceTests
	{
		[TestMethod]
		public async Task IsAvailableOnMacOS()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("The Objective-C runtime is only available on macOS.");

			Assert.IsTrue(await new MacOSWallpaperService().IsAvailableAsync());
		}

		[TestMethod]
		public async Task TheLockScreenIsUnavailable()
		{
			var image = Path.GetTempFileName();
			try
			{
				Assert.AreEqual(WallpaperResult.Unavailable, await new MacOSWallpaperService().SetAsync(image, WallpaperTarget.LockScreen));
			}
			finally
			{
				File.Delete(image);
			}
		}

		[TestMethod]
		public async Task AMissingImageFails()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("The Objective-C runtime is only available on macOS.");

			var missing = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".png");
			Assert.AreEqual(WallpaperResult.Failed, await new MacOSWallpaperService().SetAsync(missing, WallpaperTarget.Background));
			Assert.AreEqual(WallpaperResult.Failed, await new MacOSWallpaperService().SetAsync(string.Empty, WallpaperTarget.Background));
		}
	}
}
