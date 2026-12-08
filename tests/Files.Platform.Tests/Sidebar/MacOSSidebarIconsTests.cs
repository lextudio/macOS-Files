// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.IO;
using Files.Platform.Abstractions.Appearance;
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

		[TestMethod]
		public void TheActiveWindowUsesTheAccentColourAndAnInactiveOneGrey()
		{
			var accent = new SKColor(0x00, 0x7A, 0xFF);

			Assert.AreEqual(accent, MacOSSidebarIcons.TintFor(windowActive: true, accent));

			var inactive = MacOSSidebarIcons.TintFor(windowActive: false, accent);
			Assert.AreNotEqual(accent, inactive);
			Assert.IsTrue(inactive.Red == inactive.Green && inactive.Green == inactive.Blue, "The inactive colour is a grey.");
			Assert.AreEqual(byte.MaxValue, inactive.Alpha);
		}

		[TestMethod]
		public void RecolorReplacesTheColourAndKeepsTheShape()
		{
			// A black template glyph: opaque on the left half, transparent on the right
			using var template = new SKBitmap(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul);
			template.Erase(SKColors.Transparent);
			using (var canvas = new SKCanvas(template))
			using (var paint = new SKPaint { Color = SKColors.Black })
				canvas.DrawRect(new SKRect(0, 0, 4, 8), paint);
			using var encoded = template.Encode(SKEncodedImageFormat.Png, 100);

			var colour = new SKColor(0x20, 0x90, 0x40);
			using var result = SKBitmap.Decode(MacOSSidebarIcons.Recolor(encoded.ToArray(), colour));

			Assert.AreEqual(8, result.Width);
			Assert.AreEqual(8, result.Height);
			Assert.AreEqual(colour, result.GetPixel(1, 4));
			Assert.AreEqual(0, result.GetPixel(6, 4).Alpha);
		}

		[TestMethod]
		public void RecolorPassesNothingThrough()
			=> Assert.IsNull(MacOSSidebarIcons.Recolor(null, SKColors.Red));

		[TestMethod]
		public void AnInactiveWindowGetsAGreyIcon()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("CoreTypes icons are macOS only.");

			using var bitmap = SKBitmap.Decode(MacOSSidebarIcons.Render(Path.Combine(Home, "Downloads"), 20, windowActive: false));
			Assert.IsNotNull(bitmap);

			var opaque = 0;
			for (var y = 0; y < bitmap.Height; y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					var pixel = bitmap.GetPixel(x, y);
					if (pixel.Alpha < 192)
						continue;

					opaque++;
					Assert.IsTrue(Math.Abs(pixel.Red - pixel.Green) <= 3 && Math.Abs(pixel.Green - pixel.Blue) <= 3, $"{pixel} at {x},{y} is not grey.");
				}
			}

			Assert.IsTrue(opaque > 0, "The glyph has no opaque pixels.");
		}

		[TestMethod]
		[DoNotParallelize]
		public void RenderingTheSameIconAgainReusesTheResult()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("CoreTypes icons are macOS only.");

			var downloads = Path.Combine(Home, "Downloads");
			MacOSSidebarIcons.SetAccent(new AppearanceColor(255, 0, 0));

			Assert.AreSame(MacOSSidebarIcons.Render(downloads, 20, windowActive: false), MacOSSidebarIcons.Render(downloads, 20, windowActive: false));
			Assert.AreNotSame(MacOSSidebarIcons.Render(downloads, 20, windowActive: false), MacOSSidebarIcons.Render(downloads, 20));
		}

		[TestMethod]
		[DoNotParallelize]
		public void ANewAccentColourRedrawsTheIconOfTheActiveWindowOnly()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("CoreTypes icons are macOS only.");

			var downloads = Path.Combine(Home, "Downloads");
			MacOSSidebarIcons.SetAccent(new AppearanceColor(255, 0, 0));
			var red = MacOSSidebarIcons.Render(downloads, 20);
			var grey = MacOSSidebarIcons.Render(downloads, 20, windowActive: false);

			Assert.IsFalse(MacOSSidebarIcons.SetAccent(new AppearanceColor(255, 0, 0)), "The same colour is not a change.");
			Assert.IsTrue(MacOSSidebarIcons.SetAccent(new AppearanceColor(0, 0, 255)));

			var blue = MacOSSidebarIcons.Render(downloads, 20);
			Assert.IsNotNull(blue);
			Assert.AreNotSame(red, blue);
			Assert.AreSame(grey, MacOSSidebarIcons.Render(downloads, 20, windowActive: false));

			using var bitmap = SKBitmap.Decode(blue);
			var opaque = 0;
			for (var y = 0; y < bitmap.Height; y++)
			for (var x = 0; x < bitmap.Width; x++)
			{
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.Alpha < 192)
					continue;

				opaque++;
				Assert.IsTrue(pixel.Blue > 180 && pixel.Red < 40 && pixel.Green < 40, $"{pixel} is not blue");
			}

			Assert.IsTrue(opaque > 0, "The glyph has no opaque pixels.");
		}

		[TestMethod]
		[DoNotParallelize]
		public void NoAccentColourIsDrawnGrey()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("CoreTypes icons are macOS only.");

			// "Multicolour" has no accent colour: the active icon is then the same grey one as the inactive icon
			var downloads = Path.Combine(Home, "Downloads");
			MacOSSidebarIcons.SetAccent(null);

			Assert.AreSame(MacOSSidebarIcons.Render(downloads, 20, windowActive: false), MacOSSidebarIcons.Render(downloads, 20));
		}
	}
}
