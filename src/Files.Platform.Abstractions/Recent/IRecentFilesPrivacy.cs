// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Files.Platform.Abstractions.Recent
{
	/// <summary>
	/// The desktop session's preference on recording recently used files
	/// (GNOME: <c>org.gnome.desktop.privacy remember-recent-files</c>).
	/// </summary>
	public interface IRecentFilesPrivacy
	{
		/// <summary>
		/// Gets whether applications should record and show recently used files.
		/// A missing or unreadable preference records them.
		/// </summary>
		bool ShouldRecordRecentFiles();
	}
}
