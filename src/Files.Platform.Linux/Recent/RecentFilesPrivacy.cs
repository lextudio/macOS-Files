// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Abstractions.Recent;
using System;
using System.Threading;

namespace Files.Platform.Linux.Recent
{
	/// <summary>
	/// The GNOME privacy preference (<c>org.gnome.desktop.privacy remember-recent-files</c>): when it is
	/// false, applications must not record or show recently used files. The value is read once per process,
	/// because the <c>gsettings</c> call costs a process spawn and privacy toggles are rare.
	/// </summary>
	public sealed class GSettingsRecentFilesPrivacy : IRecentFilesPrivacy
	{
		private readonly Lazy<bool> state;

		/// <summary>
		/// Creates the service. <paramref name="readSetting"/> overrides the reader (tests pass a stub);
		/// by default the <c>gsettings</c> command line tool is used.
		/// </summary>
		public GSettingsRecentFilesPrivacy(Func<string, string?>? readSetting = null)
		{
			var read = readSetting ?? (key => GSettings.Read("org.gnome.desktop.privacy", key));
			state = new Lazy<bool>(() => Resolve(read("remember-recent-files")), LazyThreadSafetyMode.ExecutionAndPublication);
		}

		/// <inheritdoc/>
		public bool ShouldRecordRecentFiles() => state.Value;

		/// <summary>
		/// Parses the boolean reply; anything but <c>"false"</c> keeps recent files enabled.
		/// </summary>
		public static bool Resolve(string? value)
			=> !string.Equals(value?.Trim(), "false", StringComparison.OrdinalIgnoreCase);
	}
}
