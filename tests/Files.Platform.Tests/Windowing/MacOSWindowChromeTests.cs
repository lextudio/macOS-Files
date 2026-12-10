// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Windowing
{
	[TestClass]
	public sealed class MacOSWindowChromeTests
	{
		// NSWindowStyleMaskTitled | Closable | Miniaturizable | Resizable, and FullSizeContentView.
		private const ulong Standard = 0b1111;
		private const ulong FullSizeContentView = 1UL << 15;

		[TestMethod]
		public void StyleMaskTogglesOnlyTheFullSizeContentView()
		{
			Assert.AreEqual(Standard | FullSizeContentView, MacOSWindowChrome.StyleMask(Standard, extend: true));
			Assert.AreEqual(Standard, MacOSWindowChrome.StyleMask(Standard | FullSizeContentView, extend: false));
			Assert.AreEqual(Standard | FullSizeContentView, MacOSWindowChrome.StyleMask(Standard | FullSizeContentView, extend: true), "Extending twice is a no-op.");
			Assert.AreEqual(Standard, MacOSWindowChrome.StyleMask(Standard, extend: false));
		}

		[TestMethod]
		public void TheBackdropIsShownWhileTheAppIsActive()
		{
			// NSVisualEffectStateActive, and NSVisualEffectStateFollowsWindowActiveState for a background app
			Assert.AreEqual(1L, MacOSWindowChrome.BackdropStateFor(appIsActive: true));
			Assert.AreEqual(0L, MacOSWindowChrome.BackdropStateFor(appIsActive: false));
		}

		[TestMethod]
		public void AWindowWithTabsIsMinimisedInsteadOfClosed()
		{
			Assert.IsTrue(MacOSWindowChrome.MinimisesOnClose(openTabs: 1, fullScreen: false));
			Assert.IsTrue(MacOSWindowChrome.MinimisesOnClose(openTabs: 5, fullScreen: false));
		}

		[TestMethod]
		public void AWindowWithoutTabsCloses()
			=> Assert.IsFalse(MacOSWindowChrome.MinimisesOnClose(openTabs: 0, fullScreen: false), "Closing the last tab closes the window.");

		[TestMethod]
		public void AFullScreenWindowCloses()
			=> Assert.IsFalse(MacOSWindowChrome.MinimisesOnClose(openTabs: 3, fullScreen: true), "AppKit does not minimise a full screen window.");

		[TestMethod]
		public void FullScreenIsReadFromTheStyleMask()
		{
			const ulong FullScreen = 1UL << 14;

			Assert.IsFalse(MacOSWindowChrome.IsFullScreenStyle(Standard));
			Assert.IsFalse(MacOSWindowChrome.IsFullScreenStyle(Standard | FullSizeContentView));
			Assert.IsTrue(MacOSWindowChrome.IsFullScreenStyle(Standard | FullSizeContentView | FullScreen));
		}

		[TestMethod]
		public void TryCreateWithoutAWindowReturnsNull()
		{
			// The test host has no NSApplication window, so there is nothing to extend.
			Assert.IsNull(MacOSWindowChrome.TryCreate());
		}
	}
}
