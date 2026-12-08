// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.IO;
using ByteSize = ByteSizeLib.ByteSize;

namespace Files.App.Extensions
{
	public static class StringExtensions
	{
		private static IFoldersSettingsService FoldersSettingsService { get; } = Ioc.Default.GetRequiredService<IFoldersSettingsService>();

		/// <summary>
		/// Returns true if <paramref name="path"/> starts with the path <paramref name="baseDirPath"/>.
		/// The comparison is case-insensitive, handles / and \ slashes as folder separators and
		/// only matches if the base dir folder name is matched exactly ("c:\foobar\file.txt" is not a sub path of "c:\foo").
		/// </summary>
		public static bool IsSubPathOf(this string path, string baseDirPath)
		{
			string normalizedPath = Path.GetFullPath(path.Replace('/', '\\').WithEnding("\\"));

			string normalizedBaseDirPath = Path.GetFullPath(baseDirPath.Replace('/', '\\').WithEnding("\\"));

			return normalizedPath.StartsWith(normalizedBaseDirPath, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>
		/// Returns <paramref name="str"/> with the minimal concatenation of <paramref name="ending"/> (starting from end) that
		/// results in satisfying .EndsWith(ending).
		/// </summary>
		/// <example>"hel".WithEnding("llo") returns "hello", which is the result of "hel" + "lo".</example>
		public static string WithEnding(this string str, string ending)
		{
			if (str is null)
			{
				return ending;
			}

			string result = str;

			// Right() is 1-indexed, so include these cases
			// * Append no characters
			// * Append up to N characters, where N is ending length
			for (int i = 0; i <= ending.Length; i++)
			{
				string tmp = result + ending.Right(i);
				if (tmp.EndsWith(ending, StringComparison.Ordinal))
				{
					return tmp;
				}
			}

			return result;
		}

		private static readonly Lock resourceLookupLock = new();

		private static readonly ConcurrentDictionary<string, string> cachedResources = new();

		private static readonly (string Key, string ResourceKey)[] abbreviationSpecs =
		[
			(ByteSize.KiloByteSymbol, Strings.KiloByteSymbol),
			(ByteSize.MegaByteSymbol, Strings.MegaByteSymbol),
			(ByteSize.GigaByteSymbol, Strings.GigaByteSymbol),
			(ByteSize.TeraByteSymbol, Strings.TeraByteSymbol),
			(ByteSize.PetaByteSymbol, Strings.PetaByteSymbol),
			(ByteSize.BitSymbol, Strings.ByteSymbol),
			(ByteSize.ByteSymbol, Strings.ByteSymbol)
		];

		private static (string Key, string Localized)[]? localizedAbbreviations;
		private static string? zeroBinarySizeString;
		private static string? zeroDecimalSizeString;

		private static (string Key, string Localized)[] GetLocalizedAbbreviations()
		{
			var cached = Volatile.Read(ref localizedAbbreviations);
			if (cached is not null)
				return cached;

			var built = new (string Key, string Localized)[abbreviationSpecs.Length];
			for (var i = 0; i < abbreviationSpecs.Length; i++)
				built[i] = (abbreviationSpecs[i].Key, abbreviationSpecs[i].ResourceKey.GetLocalizedResource());

			Volatile.Write(ref localizedAbbreviations, built);
			return built;
		}

		public static string ConvertSizeAbbreviation(this string value)
		{
			foreach (var (key, localized) in GetLocalizedAbbreviations())
			{
				if (!string.Equals(key, localized, StringComparison.Ordinal) && value.Contains(key, StringComparison.Ordinal))
					value = value.Replace(key, localized, StringComparison.Ordinal);
			}

			return value;
		}

		public static string ToSizeString(this double size) => size == 0
			? GetZeroSizeString()
			: ByteSize.FromBytes(size).ToSizeString();
		public static string ToSizeString(this long size) => size == 0
			? GetZeroSizeString()
			: ByteSize.FromBytes(size).ToSizeString();
		public static string ToSizeString(this ulong size) => size == 0
			? GetZeroSizeString()
			: ByteSize.FromBytes(size).ToSizeString();
		public static string ToSizeString(this decimal size) => ByteSize.FromBytes((double)size).ToSizeString();
		public static string ToSizeString(this ByteSize size) => FoldersSettingsService.SizeUnitFormat is SizeUnitTypes.BinaryUnits
			? size.ToBinaryString().ConvertSizeAbbreviation()
			: size.ToString().ConvertSizeAbbreviation();

		// One "0 B"-style string per size-unit format, shared by every zero-sized overload. Read and written
		// volatile like localizedAbbreviations so a language switch that nulls them publishes promptly.
		private static string GetZeroSizeString()
		{
			var binary = FoldersSettingsService.SizeUnitFormat is SizeUnitTypes.BinaryUnits;
			var cached = binary ? Volatile.Read(ref zeroBinarySizeString) : Volatile.Read(ref zeroDecimalSizeString);
			if (cached is not null)
				return cached;

			var built = binary
				? ByteSize.FromBytes(0).ToBinaryString().ConvertSizeAbbreviation()
				: ByteSize.FromBytes(0).ToString().ConvertSizeAbbreviation();
			if (binary)
				Volatile.Write(ref zeroBinarySizeString, built);
			else
				Volatile.Write(ref zeroDecimalSizeString, built);
			return built;
		}

		public static string ToLongSizeString(this long size) => ByteSize.FromBytes(size).ToLongSizeString();
		public static string ToLongSizeString(this ulong size) => ByteSize.FromBytes(size).ToLongSizeString();
		public static string ToLongSizeString(this ByteSize size) => $"{size.ToSizeString()} ({size.Bytes:#,##0} {Strings.ItemSizeBytes.GetLocalizedResource()})";

		//public static string GetLocalizedResource(this string s) => s.GetLocalized("Resources");

		public static string GetLocalizedResource(this string resourceKey)
		{
			if (cachedResources.TryGetValue(resourceKey, out var value))
			{
				return value;
			}

			lock (resourceLookupLock)
			{
				if (cachedResources.TryGetValue(resourceKey, out value))
					return value;

				value = ResourceLookup.TryGet(resourceKey);
				return cachedResources[resourceKey] = value ?? string.Empty;
			}
		}

		internal static void ResetLocalizedResources()
		{
			lock (resourceLookupLock)
			{
				ResourceLookup.Reset();
				cachedResources.Clear();
				Volatile.Write(ref localizedAbbreviations, null);
				Volatile.Write(ref zeroBinarySizeString, null);
				Volatile.Write(ref zeroDecimalSizeString, null);
			}
		}
	}
}
