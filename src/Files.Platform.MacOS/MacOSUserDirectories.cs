// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.IO;
using Files.Platform.Abstractions;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Resolves the well-known user folders under the home directory.
	/// </summary>
	/// <remarks>
	/// macOS always names these folders in English on disk (Finder only localizes the displayed name),
	/// so they are combined from the home directory instead of <see cref="Environment.SpecialFolder"/>,
	/// which ignores <c>HOME</c> and an explicit home directory for most of them.
	/// </remarks>
	public sealed class MacOSUserDirectories : IUserDirectories
	{
		/// <summary>
		/// Initializes a new instance for the current user.
		/// </summary>
		public MacOSUserDirectories()
			: this(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
		{
		}

		/// <summary>
		/// Initializes a new instance with an explicit home directory.
		/// </summary>
		public MacOSUserDirectories(string home)
		{
			Home = home;
			Desktop = Path.Combine(home, "Desktop");
			Documents = Path.Combine(home, "Documents");
			Downloads = Path.Combine(home, "Downloads");
			Music = Path.Combine(home, "Music");
			Pictures = Path.Combine(home, "Pictures");
			Videos = Path.Combine(home, "Movies");
			Templates = Path.Combine(home, "Templates");
			PublicShare = Path.Combine(home, "Public");
		}

		/// <inheritdoc/>
		public string Home { get; }

		/// <inheritdoc/>
		public string Desktop { get; }

		/// <inheritdoc/>
		public string Documents { get; }

		/// <inheritdoc/>
		public string Downloads { get; }

		/// <inheritdoc/>
		public string Music { get; }

		/// <inheritdoc/>
		public string Pictures { get; }

		/// <inheritdoc/>
		public string Videos { get; }

		/// <inheritdoc/>
		public string Templates { get; }

		/// <inheritdoc/>
		public string PublicShare { get; }
	}
}
