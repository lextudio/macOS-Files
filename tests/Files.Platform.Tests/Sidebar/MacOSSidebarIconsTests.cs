// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.IO;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;

namespace Files.Platform.Tests.Sidebar
{
	[TestClass]
	public sealed class MacOSSidebarIconsTests
	{
		private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

		[TestMethod]
		[DataRow("Desktop", "SidebarDesktopFolder.icns")]
		[DataRow("Downloads", "SidebarDownloadsFolder.icns")]
		[DataRow("Documents", "SidebarDocumentsFolder.icns")]
		[DataRow("Pictures", "SidebarPicturesFolder.icns")]
		[DataRow("Music", "SidebarMusicFolder.icns")]
		[DataRow("Movies", "SidebarMoviesFolder.icns")]
		public void IconFileForMapsWellKnownUserFolders(string folder, string expected)
		{
			Assert.AreEqual(expected, MacOSSidebarIcons.IconFileFor(Path.Combine(Home, folder)));
		}

		[TestMethod]
		public void IconFileForMapsHomeApplicationsAndICloudDrive()
		{
			Assert.AreEqual("SidebarHomeFolder.icns", MacOSSidebarIcons.IconFileFor(Home));
			Assert.AreEqual("SidebarHomeFolder.icns", MacOSSidebarIcons.IconFileFor(Home + "/"));
			Assert.AreEqual("SidebarApplicationsFolder.icns", MacOSSidebarIcons.IconFileFor("/Applications"));
			Assert.AreEqual("SidebariCloud.icns", MacOSSidebarIcons.IconFileFor(Path.Combine(Home, "Library", "Mobile Documents", "com~apple~CloudDocs")));
			Assert.AreEqual("SidebariCloud.icns", MacOSSidebarIcons.IconFileFor(Path.Combine(Home, "Library", "Mobile Documents", "com~apple~CloudDocs") + "/"));
		}

		[TestMethod]
		public void IconFileForReturnsNullForOtherFolders()
		{
			Assert.IsNull(MacOSSidebarIcons.IconFileFor(string.Empty));
			Assert.IsNull(MacOSSidebarIcons.IconFileFor(Path.Combine(Home, "Projects")));
			Assert.IsNull(MacOSSidebarIcons.IconFileFor("trash:///"));
		}

		[TestMethod]
		public void RenderProducesATintedIconOfTheRequestedSize()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("CoreTypes icons are macOS only.");

			var png = MacOSSidebarIcons.Render(Path.Combine(Home, "Downloads"), 20);

			Assert.IsNotNull(png);
			using var bitmap = SKBitmap.Decode(png);
			Assert.IsNotNull(bitmap);
			Assert.IsTrue(bitmap.Width <= 20 && bitmap.Height <= 20, $"{bitmap.Width}x{bitmap.Height}");

			// The glyph is a template image: every clearly visible pixel carries the same (accent) colour,
			// give or take premultiplied-alpha rounding.
			SKColor? colour = null;
			for (var y = 0; y < bitmap.Height; y++)
			for (var x = 0; x < bitmap.Width; x++)
			{
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.Alpha < 192)
					continue;

				colour ??= pixel;
				Assert.IsTrue(
					Math.Abs(pixel.Red - colour.Value.Red) <= 3 && Math.Abs(pixel.Green - colour.Value.Green) <= 3 && Math.Abs(pixel.Blue - colour.Value.Blue) <= 3,
					$"{pixel} differs from {colour}");
			}

			Assert.IsNotNull(colour, "The icon has no opaque pixels.");
			Assert.IsTrue(colour.Value.Red + colour.Value.Green + colour.Value.Blue > 30, $"The template glyph was not tinted: {colour}");
		}
	}
}
