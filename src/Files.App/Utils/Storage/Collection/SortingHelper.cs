// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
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
			return OrderFileListCore(filesAndFolders, directorySortOption, directorySortDirection, sortDirectoriesAlongsideFiles, sortFilesFirst);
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
		/// result identical to the stable OrderBy chain. Returning an array eagerly avoids re-running the sort when
		/// callers probe with Any() before copying.
		/// </remarks>
		private static bool IsNameSortOption(SortOption directorySortOption) => directorySortOption switch
		{
			SortOption.DateModified or SortOption.DateCreated or SortOption.DateDeleted or SortOption.Size
				or SortOption.FileType or SortOption.SyncStatus or SortOption.FileTag or SortOption.Path
				or SortOption.OriginalFolder => false,
			_ => true,
		};

		private static ListedItem[] OrderFileListCore(IList<ListedItem> filesAndFolders, SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst)
		{
			var count = filesAndFolders.Count;
			if (count == 0)
				return Array.Empty<ListedItem>();

			var descending = directorySortDirection == SortDirection.Descending;
			var usePriority = !sortDirectoriesAlongsideFiles;
			var useEmptyTag = directorySortOption == SortOption.FileTag;
			// Unknown options fell through the legacy chain to the name key with no name tiebreak after it
			var isNameOption = IsNameSortOption(directorySortOption);

			var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
			var entries = BuildSortEntries(filesAndFolders, 0, directorySortOption, usePriority, useEmptyTag, sortFilesFirst, compareInfo);

			var sorted = SortPlan.Sort(entries, compareInfo, directorySortOption, descending, usePriority, useEmptyTag, isNameOption);
			var result = new ListedItem[count];
			for (var i = 0; i < count; i++)
				result[i] = sorted[i].Item;
			return result;
		}

		/// <summary>
		/// Builds typed sort entries for one enumeration chunk starting at global index <paramref name="indexOffset"/>
		/// and sorts it on a single thread so it can run alongside ongoing disk enumeration.
		/// </summary>
		internal static SortEntry[] BuildAndSortChunk(
			IList<ListedItem> items,
			int indexOffset,
			SortOption directorySortOption,
			SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles,
			bool sortFilesFirst)
		{
			var count = items.Count;
			if (count == 0)
				return Array.Empty<SortEntry>();

			var descending = directorySortDirection == SortDirection.Descending;
			var usePriority = !sortDirectoriesAlongsideFiles;
			var useEmptyTag = directorySortOption == SortOption.FileTag;
			var isNameOption = IsNameSortOption(directorySortOption);

			var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
			var entries = BuildSortEntries(items, indexOffset, directorySortOption, usePriority, useEmptyTag, sortFilesFirst, compareInfo);
			return SortPlan.SortSingleThreaded(entries, compareInfo, directorySortOption, descending, usePriority, useEmptyTag, isNameOption);
		}

		/// <summary>
		/// Merges pre-sorted <see cref="SortEntry"/> chunks produced by <see cref="BuildAndSortChunk"/> into the
		/// canonical <see cref="OrderFileList"/> result, preserving exact stability across chunk boundaries.
		/// </summary>
		internal static ListedItem[] MergeSortedEntryChunks(
			IReadOnlyList<SortEntry[]> chunks,
			SortOption directorySortOption,
			SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles,
			bool sortFilesFirst)
		{
			var totalCount = 0;
			for (var i = 0; i < chunks.Count; i++)
				totalCount += chunks[i].Length;

			if (totalCount == 0)
				return Array.Empty<ListedItem>();

			var descending = directorySortDirection == SortDirection.Descending;
			var usePriority = !sortDirectoriesAlongsideFiles;
			var useEmptyTag = directorySortOption == SortOption.FileTag;
			var isNameOption = IsNameSortOption(directorySortOption);

			var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
			var sorted = SortPlan.MergePreSortedChunks(chunks, totalCount, compareInfo, directorySortOption, descending, usePriority, useEmptyTag, isNameOption);
			var result = new ListedItem[totalCount];
			for (var i = 0; i < totalCount; i++)
				result[i] = sorted[i].Item;
			return result;
		}

		private static SortEntry[] BuildSortEntries(
			IList<ListedItem> filesAndFolders,
			int indexOffset,
			SortOption directorySortOption,
			bool usePriority,
			bool useEmptyTag,
			bool sortFilesFirst,
			CompareInfo compareInfo)
		{
			var count = filesAndFolders.Count;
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
					indexOffset + i,
					usePriority ? ((item.PrimaryItemAttribute == StorageItemTypes.File || item.IsShortcut || item.IsArchive) ^ sortFilesFirst ? (byte)1 : (byte)0) : (byte)0,
					useEmptyTag ? (string.IsNullOrEmpty(item.FileTags?.FirstOrDefault()) ? (byte)1 : (byte)0) : (byte)0,
					nullKey);
			}

			return entries;
		}

		/// <summary>
		/// One buffered item of the typed sort: the keys of the previous OrderBy chain, precomputed once.
		/// </summary>
		internal readonly struct SortEntry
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
			private const int ParallelSortThreshold = 4096;

			private readonly FastNaturalStringComparer _natural;
			private readonly SortOption _option;
			private readonly bool _descending;
			private readonly bool _usePriority;
			private readonly bool _useEmptyTag;
			private readonly bool _isNameOption;

			private SortPlan(FastNaturalStringComparer natural, SortOption option, bool descending, bool usePriority, bool useEmptyTag, bool isNameOption)
			{
				_natural = natural;
				_option = option;
				_descending = descending;
				_usePriority = usePriority;
				_useEmptyTag = useEmptyTag;
				_isNameOption = isNameOption;
			}

			public static SortEntry[] SortSingleThreaded(SortEntry[] entries, CompareInfo compareInfo, SortOption option, bool descending,
				bool usePriority, bool useEmptyTag, bool isNameOption)
			{
				var count = entries.Length;
				if (count < 2)
					return entries;

				var buffer = new SortEntry[count];
				var plan = new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption);
				return plan.MergeSortRange(entries, buffer, 0, count) ? entries : buffer;
			}

			public static SortEntry[] MergePreSortedChunks(
				IReadOnlyList<SortEntry[]> chunks,
				int totalCount,
				CompareInfo compareInfo,
				SortOption option,
				bool descending,
				bool usePriority,
				bool useEmptyTag,
				bool isNameOption)
			{
				if (chunks.Count == 1)
					return chunks[0];

				var entries = new SortEntry[totalCount];
				var ranges = new (int Start, int End)[chunks.Count];
				var offset = 0;
				for (var i = 0; i < chunks.Count; i++)
				{
					var chunk = chunks[i];
					Array.Copy(chunk, 0, entries, offset, chunk.Length);
					ranges[i] = (offset, offset + chunk.Length);
					offset += chunk.Length;
				}

				var buffer = new SortEntry[totalCount];
				var source = entries;
				var target = buffer;
				var activeCount = ranges.Length;

				while (activeCount > 1)
				{
					var pairCount = activeCount / 2;
					if (pairCount >= 2 && Environment.ProcessorCount > 1)
					{
						Parallel.For(0, pairCount, pair =>
						{
							var left = ranges[pair * 2];
							var right = ranges[pair * 2 + 1];
							var pairPlan = new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption);
							pairPlan.Merge(source, target, left.Start, left.End, right.End);
						});
					}
					else
					{
						var pairPlan = new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption);
						for (var pair = 0; pair < pairCount; pair++)
						{
							var left = ranges[pair * 2];
							var right = ranges[pair * 2 + 1];
							pairPlan.Merge(source, target, left.Start, left.End, right.End);
						}
					}

					if ((activeCount & 1) != 0)
					{
						var tail = ranges[activeCount - 1];
						Array.Copy(source, tail.Start, target, tail.Start, tail.End - tail.Start);
					}

					var nextCount = (activeCount + 1) / 2;
					for (var pair = 0; pair < pairCount; pair++)
						ranges[pair] = (ranges[pair * 2].Start, ranges[pair * 2 + 1].End);
					if ((activeCount & 1) != 0)
						ranges[nextCount - 1] = ranges[activeCount - 1];

					activeCount = nextCount;
					(source, target) = (target, source);
				}

				return source;
			}

			public static SortEntry[] Sort(SortEntry[] entries, CompareInfo compareInfo, SortOption option, bool descending,
				bool usePriority, bool useEmptyTag, bool isNameOption)
			{
				var count = entries.Length;
				if (count < 2)
					return entries;

				var buffer = new SortEntry[count];
				if (count < ParallelSortThreshold || Environment.ProcessorCount <= 1)
				{
					var plan = new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption);
					return plan.MergeSortRange(entries, buffer, 0, count) ? entries : buffer;
				}

				var m2 = count / 2;
				var m1 = m2 / 2;
				var m3 = m2 + (count - m2) / 2;
				int[] starts = [0, m1, m2, m3];
				int[] ends = [m1, m2, m3, count];

				// Each slice sorts with its own FastNaturalStringComparer (whose char-pair memo is not thread-safe)
				Parallel.For(0, 4, slice =>
				{
					var start = starts[slice];
					var end = ends[slice];
					var slicePlan = new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption);
					if (!slicePlan.MergeSortRange(entries, buffer, start, end))
						Array.Copy(buffer, start, entries, start, end - start);
				});

				Parallel.Invoke(
					() => new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption)
						.Merge(entries, buffer, 0, m1, m2),
					() => new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption)
						.Merge(entries, buffer, m2, m3, count));

				var finalPlan = new SortPlan(new FastNaturalStringComparer(compareInfo), option, descending, usePriority, useEmptyTag, isNameOption);
				finalPlan.Merge(buffer, entries, 0, m2, count);
				return entries;
			}

			private bool MergeSortRange(SortEntry[] entries, SortEntry[] buffer, int rangeStart, int rangeEnd)
			{
				var count = rangeEnd - rangeStart;
				if (count < 2)
					return true;

				var source = entries;
				var target = buffer;

				for (var width = 1; width < count; width *= 2)
				{
					for (var start = rangeStart; start < rangeEnd; start += width * 2)
					{
						var middle = Math.Min(start + width, rangeEnd);
						var end = Math.Min(start + width * 2, rangeEnd);
						Merge(source, target, start, middle, end);
					}

					(source, target) = (target, source);
				}

				return ReferenceEquals(source, entries);
			}

			private void Merge(SortEntry[] source, SortEntry[] target, int start, int middle, int end)
			{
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
				: this(CultureInfo.CurrentCulture.CompareInfo)
			{
			}

			public FastNaturalStringComparer(CompareInfo compareInfo)
			{
				_compareInfo = compareInfo;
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
					while (i < x.Length && i < y.Length &&
						(x[i] == '-' || x[i] == '_') && (y[i] == '-' || y[i] == '_') &&
						IsIgnorableSeparator(x, i) && IsIgnorableSeparator(y, i))
						i++;

					if (i >= x.Length || i >= y.Length) break;

					if (((uint)(x[i] - '0') <= 9 || (x[i] > 127 && char.IsDigit(x[i]))) &&
						((uint)(y[i] - '0') <= 9 || (y[i] > 127 && char.IsDigit(y[i]))))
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

					// Same as NaturalStringComparer: some cultures order CJK before Latin, unlike File Explorer
					if (IsCjk(x[i]) != IsCjk(y[i]))
						return IsCjk(x[i]) ? 1 : -1;

					var charCompareResult = CompareCultureChars(x[i], y[i]);

					if (charCompareResult != 0) return charCompareResult;
				}

				return x.Length.CompareTo(y.Length);
			}

			private static bool IsCjk(char c)
				=> c is (>= '\u3040' and <= '\u312F') or (>= '\u3400' and <= '\u9FFF') or (>= '\uAC00' and <= '\uD7A3');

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
