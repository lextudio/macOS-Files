// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Files.App.Data.Enums;
using Files.App.Helpers;
using Windows.Storage;

namespace Files.App.Utils.Storage
{
	public static class SortingHelper
	{
		public static Func<ListedItem, object?> GetSortFunc(SortOption directorySortOption)
		{
			return directorySortOption switch
			{
				SortOption.Name => item => item.Name,
				SortOption.DateModified => item => item.ItemDateModifiedReal,
				SortOption.DateCreated => item => item.ItemDateCreatedReal,
				SortOption.FileType => item => item.ItemType,
				SortOption.Size => item => item.FileSizeBytes,
				SortOption.SyncStatus => item => item.SyncStatusString,
				SortOption.FileTag => item => item.FileTags?.FirstOrDefault(),
				SortOption.Path => item => item.ItemPath,
				SortOption.OriginalFolder => item => (item as RecycleBinItem)?.ItemOriginalFolder,
				SortOption.DateDeleted => item => (item as RecycleBinItem)?.ItemDateDeletedReal,
				_ => item => item.Name,
			};
		}

		public static IEnumerable<ListedItem> OrderFileList(IList<ListedItem> filesAndFolders, SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst)
		{
			return OrderFileListIterator(filesAndFolders, directorySortOption, directorySortDirection, sortDirectoriesAlongsideFiles, sortFilesFirst);
		}

		/// <summary>
		/// Sorts with typed keys computed once per item (Schwartzian transform) and keeps the order of the previous
		/// OrderBy chain byte for byte, including stability: ties fall through the same comparison stages and finally
		/// to the original index, which reproduces the stable order the lazy OrderBy chain produced.
		/// </summary>
		/// <remarks>
		/// The chain mirrors <see cref="OrderFileList"/>' previous behavior stage by stage: folder/file priority
		/// (always ascending), the FileTag empty-last flag (always ascending), the option key (direction aware), the
		/// natural name tiebreaker (direction aware, skipped for the Name option), then the source index. Culture
		/// sensitive string keys collapse to <see cref="CompareInfo.GetSortKey"/> byte keys, which order exactly like
		/// the collation comparison they replace; the Name option and the name tiebreaker use the memoized natural
		/// comparer below, which is character for character the algorithm of <see cref="NaturalStringComparer"/>.
		/// The sort itself is a bottom-up merge sort over one contiguous entry array: the comparison runs as a plain
		/// call against typed fields (no delegate, no boxed keys, no interface dispatch) and the index field makes the
		/// result identical to the stable OrderBy chain.
		/// </remarks>
		private static IEnumerable<ListedItem> OrderFileListIterator(IList<ListedItem> filesAndFolders, SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst)
		{
			var count = filesAndFolders.Count;
			if (count == 0)
				yield break;

			var descending = directorySortDirection == SortDirection.Descending;
			var usePriority = !sortDirectoriesAlongsideFiles;
			var useEmptyTag = directorySortOption == SortOption.FileTag;
			// Unknown options fell through the legacy chain to the name key with no name tiebreak after it
			var isNameOption = directorySortOption switch
			{
				SortOption.DateModified or SortOption.DateCreated or SortOption.DateDeleted or SortOption.Size
					or SortOption.FileType or SortOption.SyncStatus or SortOption.FileTag or SortOption.Path
					or SortOption.OriginalFolder => false,
				_ => true,
			};

			var natural = new FastNaturalStringComparer();
			var compareInfo = CultureInfo.CurrentCulture.CompareInfo;

			// One entry per item, computed once; the sort only ever touches this array and its merge buffer
			var entries = new SortEntry[count];

			for (var i = 0; i < count; i++)
			{
				var item = filesAndFolders[i];
				var name = item.Name;
				byte[]? sortKey = null;
				var ticks = 0L;
				var longKey = 0L;
				var nullKey = (byte)0;

				switch (directorySortOption)
				{
					case SortOption.Name:
						break;
					case SortOption.DateModified:
						ticks = item.ItemDateModifiedReal.UtcTicks;
						break;
					case SortOption.DateCreated:
						ticks = item.ItemDateCreatedReal.UtcTicks;
						break;
					case SortOption.DateDeleted:
						var deleted = (item as RecycleBinItem)?.ItemDateDeletedReal;
						nullKey = deleted is null ? (byte)1 : (byte)0;
						ticks = deleted?.UtcTicks ?? 0;
						break;
					case SortOption.Size:
						longKey = item.FileSizeBytes;
						break;
					case SortOption.FileType:
						sortKey = GetSortKey(compareInfo, item.ItemType);
						break;
					case SortOption.SyncStatus:
						sortKey = GetSortKey(compareInfo, item.SyncStatusString);
						break;
					case SortOption.FileTag:
						var tag = item.FileTags?.FirstOrDefault();
						sortKey = GetSortKey(compareInfo, tag);
						break;
					case SortOption.Path:
						sortKey = GetSortKey(compareInfo, item.ItemPath);
						break;
					case SortOption.OriginalFolder:
						sortKey = GetSortKey(compareInfo, (item as RecycleBinItem)?.ItemOriginalFolder);
						break;
				}

				entries[i] = new SortEntry(
					item,
					name,
					sortKey,
					ticks,
					longKey,
					name is null ? 0 : FastNaturalStringComparer.GetExtensionPosition(name),
					i,
					usePriority ? ((item.PrimaryItemAttribute == StorageItemTypes.File || item.IsShortcut || item.IsArchive) ^ sortFilesFirst ? (byte)1 : (byte)0) : (byte)0,
					useEmptyTag ? (string.IsNullOrEmpty(item.FileTags?.FirstOrDefault()) ? (byte)1 : (byte)0) : (byte)0,
					nullKey);
			}

			var plan = new SortPlan(natural, directorySortOption, descending, usePriority, useEmptyTag, isNameOption);
			var sorted = plan.MergeSort(entries);

			foreach (var entry in sorted)
				yield return entry.Item;
		}

		/// <summary>
		/// One buffered item of the typed sort: the keys of the previous OrderBy chain, precomputed once.
		/// </summary>
		private readonly struct SortEntry
		{
			public SortEntry(ListedItem item, string? name, byte[]? sortKey, long ticks, long longKey, int nameExtPos, int index,
				byte priority, byte emptyTag, byte nullKey)
			{
				Item = item;
				Name = name;
				SortKey = sortKey;
				Ticks = ticks;
				LongKey = longKey;
				NameExtPos = nameExtPos;
				Index = index;
				Priority = priority;
				EmptyTag = emptyTag;
				NullKey = nullKey;
			}

			public readonly ListedItem Item;
			public readonly string? Name;
			public readonly byte[]? SortKey;
			public readonly long Ticks;
			public readonly long LongKey;
			public readonly int NameExtPos;
			public readonly int Index;
			public readonly byte Priority;
			public readonly byte EmptyTag;
			public readonly byte NullKey;
		}

		/// <summary>
		/// The comparison chain of <see cref="OrderFileList"/> bound to one sort pass, plus its bottom-up merge sort:
		/// the comparison is a plain call against typed entry fields, so a pass pays no delegate, boxing or interface
		/// dispatch per comparison, and the final index stage keeps ties in the source order like the lazy OrderBy
		/// chain did.
		/// </summary>
		private sealed class SortPlan
		{
			private readonly FastNaturalStringComparer _natural;
			private readonly SortOption _option;
			private readonly bool _descending;
			private readonly bool _usePriority;
			private readonly bool _useEmptyTag;
			private readonly bool _isNameOption;

			public SortPlan(FastNaturalStringComparer natural, SortOption option, bool descending, bool usePriority, bool useEmptyTag, bool isNameOption)
			{
				_natural = natural;
				_option = option;
				_descending = descending;
				_usePriority = usePriority;
				_useEmptyTag = useEmptyTag;
				_isNameOption = isNameOption;
			}

			public SortEntry[] MergeSort(SortEntry[] entries)
			{
				var count = entries.Length;
				if (count < 2)
					return entries;

				var buffer = new SortEntry[count];
				var source = entries;
				var target = buffer;

				for (var width = 1; width < count; width *= 2)
				{
					for (var start = 0; start < count; start += width * 2)
					{
						var middle = Math.Min(start + width, count);
						var end = Math.Min(start + width * 2, count);
						var left = start;
						var right = middle;
						var write = start;

						while (left < middle && right < end)
						{
							if (Compare(in source[left], in source[right]) <= 0)
								target[write++] = source[left++];
							else
								target[write++] = source[right++];
						}
						while (left < middle)
							target[write++] = source[left++];
						while (right < end)
							target[write++] = source[right++];
					}

					(source, target) = (target, source);
				}

				// After an even number of passes the sorted array is back in the original one
				return source;
			}

			private int Compare(in SortEntry x, in SortEntry y)
			{
				int result;

				if (_usePriority)
				{
					result = x.Priority.CompareTo(y.Priority);
					if (result != 0)
						return result;
				}

				if (_useEmptyTag)
				{
					result = x.EmptyTag.CompareTo(y.EmptyTag);
					if (result != 0)
						return result;
				}

				switch (_option)
				{
					case SortOption.Name:
					default:
						// Name and unknown options compare the natural name keys
						result = _natural.Compare(x.Name, y.Name, x.NameExtPos, y.NameExtPos);
						break;
					case SortOption.DateModified:
					case SortOption.DateCreated:
						result = x.Ticks.CompareTo(y.Ticks);
						break;
					case SortOption.DateDeleted:
						result = x.NullKey != 0 || y.NullKey != 0
							? x.NullKey == y.NullKey ? 0 : x.NullKey != 0 ? -1 : 1
							: x.Ticks.CompareTo(y.Ticks);
						break;
					case SortOption.Size:
						result = x.LongKey.CompareTo(y.LongKey);
						break;
					case SortOption.FileType:
					case SortOption.SyncStatus:
					case SortOption.FileTag:
					case SortOption.Path:
					case SortOption.OriginalFolder:
						result = CompareSortKeys(x.SortKey, y.SortKey);
						break;
				}

				if (result != 0)
					return _descending ? -result : result;

				if (!_isNameOption)
				{
					// The name tiebreak follows the sort direction, like ThenBy/ThenByDescending in the previous chain
					result = _natural.Compare(x.Name, y.Name, x.NameExtPos, y.NameExtPos);
					if (result != 0)
						return _descending ? -result : result;
				}

				// Ties keep the earlier item: the lazy OrderBy chain was stable
				return x.Index.CompareTo(y.Index);
			}
		}

		private static byte[]? GetSortKey(CompareInfo compareInfo, string? value)
			=> value is null ? null : compareInfo.GetSortKey(value).KeyData;

		/// <summary>
		/// Ascending comparison of collation sort keys with the null-first result <see cref="Comparer{T}.Default"/>
		/// produced for the nullable string keys of the previous chain.
		/// </summary>
		private static int CompareSortKeys(byte[]? x, byte[]? y)
		{
			if (x is null || y is null)
				return x is null && y is null ? 0 : x is null ? -1 : 1;

			return x.AsSpan().SequenceCompareTo(y.AsSpan());
		}

		/// <summary>
		/// A comparison with the same keys, comparers and directions as <see cref="OrderFileList"/> (keep the two in
		/// sync), for incremental sorting: e.g. sorting a fresh batch and merging it into an already-sorted listing. Like
		/// the OrderBy chains of OrderFileList, ties keep the earlier item.
		/// </summary>
		public static Comparison<ListedItem> GetSortComparison(SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst)
		{
			var natural = new FastNaturalStringComparer();
			var compareInfo = CultureInfo.CurrentCulture.CompareInfo;

			// Function to prioritize folders (if sortFilesFirst is false) or files (if sortFilesFirst is true)
			bool PrioritizeFilesOrFolders(ListedItem listedItem)
				=> (listedItem.PrimaryItemAttribute == StorageItemTypes.File || listedItem.IsShortcut || listedItem.IsArchive) ^ sortFilesFirst;

			bool HasEmptyTag(ListedItem listedItem)
				=> string.IsNullOrEmpty(listedItem.FileTags?.FirstOrDefault());

			int CompareKeys(ListedItem x, ListedItem y)
			{
				switch (directorySortOption)
				{
					case SortOption.Name:
						return natural.Compare(x.Name, y.Name);
					case SortOption.DateModified:
						return x.ItemDateModifiedReal.UtcTicks.CompareTo(y.ItemDateModifiedReal.UtcTicks);
					case SortOption.DateCreated:
						return x.ItemDateCreatedReal.UtcTicks.CompareTo(y.ItemDateCreatedReal.UtcTicks);
					case SortOption.DateDeleted:
						return CompareNullableTicks((x as RecycleBinItem)?.ItemDateDeletedReal, (y as RecycleBinItem)?.ItemDateDeletedReal);
					case SortOption.Size:
						return x.FileSizeBytes.CompareTo(y.FileSizeBytes);
					case SortOption.FileType:
						return CompareCultureNullFirst(compareInfo, x.ItemType, y.ItemType);
					case SortOption.SyncStatus:
						return CompareCultureNullFirst(compareInfo, x.SyncStatusString, y.SyncStatusString);
					case SortOption.FileTag:
						return CompareCultureNullFirst(compareInfo, x.FileTags?.FirstOrDefault(), y.FileTags?.FirstOrDefault());
					case SortOption.Path:
						return CompareCultureNullFirst(compareInfo, x.ItemPath, y.ItemPath);
					case SortOption.OriginalFolder:
						return CompareCultureNullFirst(compareInfo, (x as RecycleBinItem)?.ItemOriginalFolder, (y as RecycleBinItem)?.ItemOriginalFolder);
					default:
						return natural.Compare(x.Name, y.Name);
				}
			}

			var descending = directorySortDirection == SortDirection.Descending;
			var isNameOption = directorySortOption == SortOption.Name;

			int Compare(ListedItem x, ListedItem y)
			{
				int result;

				if (!sortDirectoriesAlongsideFiles)
				{
					result = PrioritizeFilesOrFolders(x).CompareTo(PrioritizeFilesOrFolders(y));
					if (result != 0)
						return result;
				}

				if (directorySortOption == SortOption.FileTag)
				{
					result = HasEmptyTag(x).CompareTo(HasEmptyTag(y));
					if (result != 0)
						return result;
				}

				result = CompareKeys(x, y);
				if (result != 0)
					return descending ? -result : result;

				if (!isNameOption)
				{
					// The name tiebreak follows the sort direction, like ThenBy/ThenByDescending in OrderFileList
					result = natural.Compare(x.Name, y.Name);
					if (result != 0)
						return descending ? -result : result;
				}

				return result;
			}

			return Compare;
		}

		/// <summary>
		/// Ascending comparison of nullable ticks with null first, the result <see cref="Comparer{T}.Default"/> produced
		/// for the nullable DateTimeOffset keys (e.g. the DateDeleted key of an item that is not a recycle bin item).
		/// </summary>
		private static int CompareNullableTicks(DateTimeOffset? x, DateTimeOffset? y)
		{
			if (x is null || y is null)
				return x is null && y is null ? 0 : x is null ? -1 : 1;

			return x.Value.UtcTicks.CompareTo(y.Value.UtcTicks);
		}

		/// <summary>
		/// Ascending culture comparison of nullable strings with null first, the result
		/// <see cref="Comparer{T}.Default"/> produced for the string keys of the previous chain, and the same ordering
		/// the collation keys of <see cref="OrderFileList"/> produce.
		/// </summary>
		private static int CompareCultureNullFirst(CompareInfo compareInfo, string? x, string? y)
		{
			if (x is null || y is null)
				return x is null && y is null ? 0 : x is null ? -1 : 1;

			return compareInfo.Compare(x, y, CompareOptions.None);
		}

		/// <summary>
		/// The sort-path natural string comparison: the algorithm of <see cref="NaturalStringComparer"/> (which the Name
		/// option and the name tiebreaker previously went through as boxed keys under <see cref="Comparer{T}.Default"/>),
		/// with two differences that do not change any comparison result: single character culture comparisons are
		/// memoized — under a fixed <see cref="CompareInfo"/> and IgnoreCase the result depends only on the two characters,
		/// while the ICU call is what dominates a sort — and culture comparisons return their sign instead of the raw
		/// weight difference (every consumer only reads the sign). One instance belongs to one sort pass and is used from
		/// one thread at a time, so the culture is captured once per pass.
		/// </summary>
		private sealed class FastNaturalStringComparer
		{
			// Sorts hit the same mismatching character pairs over and over; this bounds the memo in pathological inputs
			private const int MaxCachedCharPairs = 4096;

			private readonly CompareInfo _compareInfo;
			private readonly Dictionary<ulong, int> _charSigns;

			public FastNaturalStringComparer()
			{
				_compareInfo = CultureInfo.CurrentCulture.CompareInfo;
				_charSigns = new Dictionary<ulong, int>(128);
			}

			public int Compare(string? x, string? y)
			{
				if (ReferenceEquals(x, y))
					return 0;
				if (x is null)
					return -1;
				if (y is null)
					return 1;

				return Compare(x, y, GetExtensionPosition(x), GetExtensionPosition(y));
			}

			/// <summary>
			/// Same as <see cref="Compare(string?, string?)"/> with the extension positions the caller already knows
			/// (the buffered sort computed them once per item), so a comparison does not rescan both strings.
			/// </summary>
			public int Compare(string? x, string? y, int xExtPos, int yExtPos)
			{
				if (ReferenceEquals(x, y))
					return 0;
				if (x is null)
					return -1;
				if (y is null)
					return 1;

				var xSpan = x.AsSpan();
				var ySpan = y.AsSpan();

				// If both have extensions, compare the names first, then the extensions
				if (xExtPos >= 0 && yExtPos >= 0)
				{
					int nameCompare = CompareWithoutExtension(xSpan.Slice(0, xExtPos), ySpan.Slice(0, yExtPos));
					if (nameCompare != 0)
						return nameCompare;

					return _compareInfo.Compare(xSpan.Slice(xExtPos), ySpan.Slice(yExtPos), CompareOptions.IgnoreCase);
				}

				return CompareWithoutExtension(xSpan, ySpan);
			}

			// Same as NaturalStringComparer.CompareWithoutExtension, with the per character culture comparison memoized
			private int CompareWithoutExtension(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
			{
				var length = Math.Min(x.Length, y.Length);

				for (var i = 0; i < length; i++)
				{
					while (i < x.Length && i < y.Length && IsIgnorableSeparator(x, i) && IsIgnorableSeparator(y, i))
						i++;

					if (i >= x.Length || i >= y.Length) break;

					if (char.IsDigit(x[i]) && char.IsDigit(y[i]))
					{
						var xOut = GetNumber(x.Slice(i), out var xNumAsSpan);
						var yOut = GetNumber(y.Slice(i), out var yNumAsSpan);

						var compareResult = CompareNumValues(xNumAsSpan, yNumAsSpan);

						if (compareResult != 0) return compareResult;

						i = -1;
						length = Math.Min(xOut.Length, yOut.Length);

						x = xOut;
						y = yOut;
						continue;
					}

					// Identical characters always compare equal, skip the culture comparison
					if (x[i] == y[i])
						continue;

					var charCompareResult = CompareCultureChars(x[i], y[i]);

					if (charCompareResult != 0) return charCompareResult;
				}

				return x.Length.CompareTo(y.Length);
			}

			private int CompareCultureChars(char x, char y)
			{
				if (x == y)
					return 0;

				var key = ((ulong)x << 16) | y;
				if (_charSigns.TryGetValue(key, out var sign))
					return sign;

				sign = Math.Sign(_compareInfo.Compare(x.ToString(), y.ToString(), CompareOptions.IgnoreCase));

				if (_charSigns.Count < MaxCachedCharPairs)
					_charSigns[key] = sign;

				return sign;
			}

			public static int GetExtensionPosition(string text)
			{
				// Find the last period that's not at the beginning
				for (int i = text.Length - 1; i > 0; i--)
				{
					if (text[i] == '.')
						return i;
				}
				return -1;
			}

			private static bool IsIgnorableSeparator(ReadOnlySpan<char> span, int index)
			{
				if (span[index] != '-' && span[index] != '_') return false;

				// Check bounds before accessing span[index + 1] or span[index - 1]
				if (index == 0) return span.Length > 1 && char.IsLetterOrDigit(span[index + 1]);
				if (index == span.Length - 1) return span.Length > 1 && char.IsLetterOrDigit(span[index - 1]);

				return char.IsLetterOrDigit(span[index - 1]) && char.IsLetterOrDigit(span[index + 1]);
			}

			private static ReadOnlySpan<char> GetNumber(ReadOnlySpan<char> span, out ReadOnlySpan<char> number)
			{
				var i = 0;
				while (i < span.Length && char.IsDigit(span[i]))
				{
					i++;
				}

				number = span.Slice(0, i);
				return span.Slice(i);
			}

			private static int CompareNumValues(ReadOnlySpan<char> numValue1, ReadOnlySpan<char> numValue2)
			{
				var num1AsSpan = numValue1.TrimStart('0');
				var num2AsSpan = numValue2.TrimStart('0');

				if (num1AsSpan.Length < num2AsSpan.Length) return -1;

				if (num1AsSpan.Length > num2AsSpan.Length) return 1;

				var compareResult = num1AsSpan.CompareTo(num2AsSpan, StringComparison.Ordinal);

				if (compareResult != 0) return Math.Sign(compareResult);

				if (numValue2.Length == numValue1.Length) return compareResult;

				return numValue2.Length < numValue1.Length ? -1 : 1; // "033" < "33" == true
			}
		}
	}
}
