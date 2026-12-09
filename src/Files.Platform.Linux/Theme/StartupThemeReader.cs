// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Posix.Previews;
using System;
using System.IO;
using System.Text.Json;

namespace Files.Platform.Linux.Theme
{
	/// <summary>
	/// Reads the saved <c>AppThemeMode</c> preference before DI and settings services are constructed.
	/// </summary>
	public static class StartupThemeReader
	{
		public const string SettingName = "AppThemeMode";
		private const int MaxSettingsLength = 1024 * 1024;

		/// <summary>
		/// Returns <c>"Dark"</c>, <c>"Light"</c>, or <c>"Default"</c> from <paramref name="settingsPath"/>.
		/// </summary>
		public static string ReadAppThemeMode(string settingsPath)
		{
			try
			{
				using var stream = PreviewFile.OpenRead(settingsPath);
				var fileLength = stream.Length;
				if (fileLength > MaxSettingsLength)
					return "Default";

				var buffer = new byte[(int)fileLength + 1];
				var length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
				if (length == buffer.Length)
					return "Default";

				var offset = length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF ? 3 : 0;
				using var document = JsonDocument.Parse(buffer.AsMemory(offset, length - offset));
				if (document.RootElement.ValueKind == JsonValueKind.Object &&
					document.RootElement.TryGetProperty(SettingName, out var value) &&
					value.ValueKind == JsonValueKind.String)
				{
					return value.GetString() switch
					{
						"Dark" => "Dark",
						"Light" => "Light",
						_ => "Default",
					};
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
			{
			}

			return "Default";
		}
	}
}
