// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Globalization;

namespace Files.App.Extensions
{
	/// <summary>
	/// Color parsing and formatting for persisted settings strings.
	/// Replaces the CommunityToolkit helpers, whose 8.x builds are still compiled against the
	/// pre-7.0 Uno assemblies (upstream unoplatform/uno#24297).
	/// </summary>
	public static class ColorExtensions
	{
		/// <summary>
		/// Formats the color as #AARRGGBB.
		/// </summary>
		public static string ToHexString(this Windows.UI.Color color) =>
			string.Create(CultureInfo.InvariantCulture, $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}");

		/// <summary>
		/// Parses #RRGGBB or #AARRGGBB (leading '#' optional). Throws <see cref="FormatException"/> on anything else.
		/// </summary>
		public static Windows.UI.Color ParseColor(this string text)
		{
			ArgumentException.ThrowIfNullOrEmpty(text);

			var digits = text.StartsWith('#') ? text[1..] : text;
			if (digits.Length is not (6 or 8) || !IsHexString(digits))
				throw new FormatException($"'{text}' is not a valid hex color.");

			byte R(int index) => byte.Parse(digits.AsSpan(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

			return digits.Length == 6
				? Windows.UI.Color.FromArgb(255, R(0), R(2), R(4))
				: Windows.UI.Color.FromArgb(R(0), R(2), R(4), R(6));
		}

		private static bool IsHexString(string text)
		{
			foreach (var c in text)
			{
				if (!char.IsAsciiHexDigit(c))
					return false;
			}
			return true;
		}
	}
}
