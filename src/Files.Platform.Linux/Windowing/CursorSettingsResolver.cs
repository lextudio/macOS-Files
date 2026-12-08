// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Linux.Native;
using System;
using System.Globalization;
using System.Text;

namespace Files.Platform.Linux.Windowing
{
	/// <summary>Bridges session cursor preferences to Xcursor before the Uno host starts.</summary>
	public static class CursorSettingsResolver
	{
		/// <summary>Returns only missing environment values, preferring X resources over read-only GNOME settings.</summary>
		public static (string? Theme, string? Size) Resolve(Func<string, string?> getEnv,
			(string? Theme, string? Size) xResources, Func<string, string?> getGSettings)
		{
			string? theme = null;
			string? size = null;
			if (string.IsNullOrEmpty(getEnv("XCURSOR_THEME")))
				theme = ValidateTheme(string.IsNullOrEmpty(xResources.Theme)
					? ParseGSettingsTheme(getGSettings("cursor-theme")) : xResources.Theme);
			if (string.IsNullOrEmpty(getEnv("XCURSOR_SIZE")))
				size = ValidateSize(string.IsNullOrEmpty(xResources.Size)
					? getGSettings("cursor-size") : xResources.Size);
			return (theme, size);
		}

		public static void ApplyToProcess()
		{
			if (!OperatingSystem.IsLinux())
				return;

			var resources = (Theme: (string?)null, Size: (string?)null);
			if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XCURSOR_THEME")) ||
				string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XCURSOR_SIZE")))
				resources = XCursorNative.ReadResources();

			var (theme, size) = Resolve(Environment.GetEnvironmentVariable, resources, ReadGSettings);
			if (theme is not null)
				XCursorNative.SetEnvironmentIfAbsent("XCURSOR_THEME", theme);
			if (size is not null)
				XCursorNative.SetEnvironmentIfAbsent("XCURSOR_SIZE", size);
		}

		private static string? ValidateTheme(string? theme)
		{
			if (string.IsNullOrWhiteSpace(theme) || theme.Length > 256 || theme is "." or "..")
				return null;
			foreach (var c in theme)
				if (char.IsControl(c) || c is '/' or '\\')
					return null;
			return theme;
		}

		private static string? ValidateSize(string? size)
			=> size is not null && !size.Contains('\0') &&
				int.TryParse(size, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= 1024
				? value.ToString(CultureInfo.InvariantCulture) : null;

		private static string? ParseGSettingsTheme(string? output)
		{
			var text = output?.Trim();
			if (text is null || text.Length < 2 || text.Length > 512 ||
				text[0] is not ('\'' or '"') || text[^1] != text[0])
				return null;

			var result = new StringBuilder();
			for (var i = 1; i < text.Length - 1; i++)
			{
				var c = text[i];
				if (c == '\\')
				{
					if (++i >= text.Length - 1 || text[i] is not ('\\' or '\'' or '"'))
						return null;
					c = text[i];
				}
				else if (c == text[0])
					return null;
				result.Append(c);
			}
			return result.ToString();
		}

		private static string? ReadGSettings(string key)
			=> GSettings.Read("org.gnome.desktop.interface", key);
	}
}
