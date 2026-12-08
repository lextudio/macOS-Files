// Copyright (c) Files Community
// Licensed under the MIT License.

using System;

namespace Files.App.Utils
{
	/// <summary>
	/// The path of a connected iOS device in the macOS sidebar. The device is not a file system, so this is only
	/// a name for the item and never a location to open.
	/// </summary>
	internal static class MacOSIosDevicePath
	{
		private const string Prefix = "ios-device:///";

		/// <summary>Returns the sidebar path for the device with this id.</summary>
		public static string For(string deviceId)
			=> Prefix + Uri.EscapeDataString(deviceId);

		/// <summary>Returns whether <paramref name="path"/> names a connected iOS device.</summary>
		public static bool Is(string? path)
			=> path is not null && path.StartsWith(Prefix, StringComparison.Ordinal);
	}
}
