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
		public void TryCreateWithoutAWindowReturnsNull()
		{
			// The test host has no NSApplication window, so there is nothing to extend.
			Assert.IsNull(MacOSWindowChrome.TryCreate());
		}
	}
}
