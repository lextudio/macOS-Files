// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.IO;
using Files.Platform.Abstractions.Appearance;
using SkiaSharp;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Finder's sidebar icons from CoreTypes (the small glyphs Finder shows in its sidebar), keyed by
	/// the well-known folder a path points to.
	/// </summary>
	/// <remarks>
	/// These glyphs are monochrome template images: rasterized as-is they come out black. Finder and
	/// System Settings draw them tinted, so they are recoloured here: with the system accent colour in the
	/// active window and with grey in an inactive one, as Finder does.
	/// </remarks>
	public static class MacOSSidebarIcons
	{
		private const string Resources = "/System/Library/CoreServices/CoreTypes.bundle/Contents/Resources/";

		// The label colour macOS falls back to when the accent colour is "Multicolour" or unreadable.
		private static readonly SKColor FallbackTint = new(0x80, 0x80, 0x80);

		private static readonly (string Folder, string Icon)[] ByName =
		[
			("Desktop", "SidebarDesktopFolder.icns"),
			("Downloads", "SidebarDownloadsFolder.icns"),
			("Documents", "SidebarDocumentsFolder.icns"),
			("Pictures", "SidebarPicturesFolder.icns"),
			("Music", "SidebarMusicFolder.icns"),
			("Movies", "SidebarMoviesFolder.icns"),
			("Applications", "SidebarApplicationsFolder.icns"),
			("Public", "SidebarGenericFolder.icns"),
		];

		// The colour of the glyphs in a window that is not the active one.
		private static readonly SKColor InactiveTint = new(0x80, 0x80, 0x80);

		// Reading the accent colour spawns `defaults`, so it is read once rather than per icon; SetAccent replaces it
		// when the user picks another one.
		private static readonly object accentGate = new();
		private static SKColor? accent;

		// The window changes between active and inactive often, and each change redraws every icon.
		private static readonly ConcurrentDictionary<(string Icon, int PixelSize, SKColor Tint), byte[]> Rendered = new();

		/// <summary>
		/// Sets the accent colour the icons of the active window are drawn with; <see langword="null"/> is the grey
		/// macOS uses for "Multicolour".
		/// </summary>
		/// <returns>Whether icons drawn before now have the wrong colour.</returns>
		public static bool SetAccent(AppearanceColor? value)
		{
			var color = ToTint(value);
			lock (accentGate)
			{
				var changed = accent is { } previous && previous != color;
				accent = color;
				return changed;
			}
		}

		/// <summary>Returns Finder's sidebar icon (as PNG) for a well-known path, or <see langword="null"/>.</summary>
		/// <param name="path">The folder the icon is for.</param>
		/// <param name="pixelSize">The icon's width and height.</param>
		/// <param name="windowActive">Whether the icon is drawn in the active window.</param>
		public static byte[]? Render(string path, int pixelSize, bool windowActive = true)
		{
			var icon = IconFileFor(path);
			if (icon is null)
				return null;

			SKColor tint;
			lock (accentGate)
				tint = TintFor(windowActive, accent ??= ToTint(MacOSSystemAppearanceService.ReadAccent()));

			var key = (icon, pixelSize, tint);
			if (Rendered.TryGetValue(key, out var rendered))
				return rendered;

			// A failed read is not kept, so the next request tries again
			rendered = Recolor(MacOSFileIcon.ExtractImageFile(Resources + icon, pixelSize), tint);
			return rendered is null ? null : Rendered.GetOrAdd(key, rendered);
		}

		/// <summary>Returns the glyph colour: the accent colour in the active window, grey in an inactive one.</summary>
		internal static SKColor TintFor(bool windowActive, SKColor accent)
			=> windowActive ? accent : InactiveTint;

		/// <summary>Recolours a monochrome template icon, keeping its shape (the alpha channel).</summary>
		internal static byte[]? Recolor(byte[]? png, SKColor color)
		{
			if (png is null)
				return png;

			using var source = SKBitmap.Decode(png);
			if (source is null)
				return png;

			using var tinted = new SKBitmap(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
			using (var canvas = new SKCanvas(tinted))
			{
				canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));

				// SrcIn keeps the glyph's alpha and replaces its colour.
				using var paint = new SKPaint { Color = color, BlendMode = SKBlendMode.SrcIn };
				canvas.DrawRect(new SKRect(0, 0, source.Width, source.Height), paint);
			}

			using var image = SKImage.FromBitmap(tinted);
			using var data = image?.Encode(SKEncodedImageFormat.Png, 100);
			return data?.ToArray() ?? png;
		}

		private static SKColor ToTint(AppearanceColor? accent)
			=> accent is { } a ? new SKColor(a.R, a.G, a.B, a.A) : FallbackTint;

		/// <summary>Returns the CoreTypes icon file name Finder uses for a well-known path, or <see langword="null"/>.</summary>
		public static string? IconFileFor(string path)
		{
			if (string.IsNullOrEmpty(path))
				return null;

			var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			var trimmed = path.TrimEnd('/');
			if (string.Equals(trimmed, home, StringComparison.Ordinal))
				return "SidebarHomeFolder.icns";

			var iCloud = Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs");
			if (string.Equals(trimmed, iCloud, StringComparison.Ordinal))
				return "SidebariCloud.icns";

			var name = Path.GetFileName(trimmed);
			foreach (var (folder, file) in ByName)
			{
				if (string.Equals(name, folder, StringComparison.OrdinalIgnoreCase))
					return file;
			}

			return null;
		}
	}
}
