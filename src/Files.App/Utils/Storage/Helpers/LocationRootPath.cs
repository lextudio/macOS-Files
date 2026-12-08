// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Files.App.Utils.Storage
{
	/// <summary>
	/// Splits a path inside a location that is shown as a root of its own (iCloud Drive lives deep under
	/// <c>~/Library/Mobile Documents</c>, but Finder shows it as "iCloud Drive", not as that chain of folders).
	/// </summary>
	internal static class LocationRootPath
	{
		/// <summary>
		/// Returns the root followed by each folder below it, with the full path of each, or null when
		/// <paramref name="path"/> is not <paramref name="root"/> or inside it.
		/// </summary>
		public static IReadOnlyList<(string Name, string Path)>? Split(string path, string root)
		{
			if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path))
				return null;

			root = root.TrimEnd('/');
			if (root.Length == 0 || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
				return null;

			// "/a/bc" is not inside "/a/b".
			if (path.Length > root.Length && path[root.Length] != '/')
				return null;

			var parts = new List<(string Name, string Path)> { (root, root) };
			var accumulated = root;
			foreach (var segment in path[root.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries))
			{
				accumulated += "/" + segment;
				parts.Add((segment, accumulated));
			}

			return parts;
		}
	}
}
