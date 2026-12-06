// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using Files.Platform.Abstractions.Tags;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Stores tags in the Finder tag attribute <c>com.apple.metadata:_kMDItemUserTags</c> (a binary
	/// plist array of strings). Finder encodes a coloured tag as <c>"Name\n&lt;color&gt;"</c>; the colour
	/// suffix is hidden on read. On write a tag that is already on the file keeps its colour, and a new
	/// tag named after one of the seven standard colours gets that colour.
	/// </summary>
	public sealed class MacOSFileTagsStore : IFileTagsStore
	{
		/// <summary>The Finder tag attribute name.</summary>
		public const string AttributeName = "com.apple.metadata:_kMDItemUserTags";

		private static readonly Dictionary<string, int> Colors = new(StringComparer.OrdinalIgnoreCase)
		{
			["Red"] = 6,
			["Orange"] = 7,
			["Yellow"] = 5,
			["Green"] = 2,
			["Blue"] = 4,
			["Purple"] = 3,
			["Gray"] = 1,
			["Grey"] = 1,
		};

		/// <inheritdoc/>
		public IReadOnlyList<string> ReadTags(string path)
		{
			if (string.IsNullOrEmpty(path))
				return [];

			var value = MacOSXattr.Get(path, AttributeName);
			if (value is null || value.Length == 0)
				return [];

			return BinaryPlist.DecodeStrings(value)
				.Select(StripColor)
				.Where(static name => name.Length > 0)
				.Distinct(StringComparer.Ordinal)
				.ToArray();
		}

		/// <inheritdoc/>
		public bool WriteTags(string path, IReadOnlyList<string> tags)
		{
			if (string.IsNullOrEmpty(path))
				return false;

			var cleaned = tags
				.Select(static tag => StripColor(tag).Trim())
				.Where(static tag => tag.Length > 0)
				.Distinct(StringComparer.Ordinal)
				.ToArray();

			if (cleaned.Length == 0)
				return MacOSXattr.Remove(path, AttributeName);

			var existing = MacOSXattr.Get(path, AttributeName) is { Length: > 0 } value
				? BinaryPlist.DecodeStrings(value)
				: [];

			return MacOSXattr.Set(path, AttributeName, BinaryPlist.EncodeStrings(ToFinderTags(cleaned, existing)));
		}

		/// <summary>
		/// Builds the Finder values for <paramref name="names"/>: a colour chosen in the app wins, otherwise the
		/// colour suffix of each name found in <paramref name="existing"/> (the raw values currently on the file) is kept.
		/// </summary>
		internal static string[] ToFinderTags(IReadOnlyList<string> names, IReadOnlyList<string> existing)
		{
			var suffixes = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var value in existing)
			{
				var index = value.IndexOf('\n');
				var name = index >= 0 ? value[..index] : value;
				if (name.Length > 0)
					suffixes.TryAdd(name, index >= 0 ? value[index..] : string.Empty);
			}

			return names
				.Select(name => MacOSFinderTags.ChosenColorCode(name) is { } chosen
					? $"{name}\n{chosen}"
					: suffixes.TryGetValue(name, out var suffix) ? name + suffix : ToFinderTag(name))
				.ToArray();
		}

		private static string StripColor(string tag)
		{
			var index = tag.IndexOf('\n');
			return index >= 0 ? tag[..index] : tag;
		}

		// A colour chosen in the app or a standard colour name in any language ("Red", "红色"), else the English names.
		private static string ToFinderTag(string name)
			=> (MacOSFinderTags.ColorCodeForNewTag(name) ?? (Colors.TryGetValue(name, out var code) ? code : null)) is { } color
				? $"{name}\n{color}"
				: name;
	}
}
