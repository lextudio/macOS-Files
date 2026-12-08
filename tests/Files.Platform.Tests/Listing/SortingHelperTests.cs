// Copyright (c) Files Community
// Licensed under the MIT License.

// Differential tests for SortingHelper: the legacy boxed-key OrderBy chain (kept below as the oracle) must order
// every generated listing exactly like the typed, precomputed-key implementation now in SortingHelper.cs, for every
// SortOption x direction x folder placement, and GetSortComparison must agree with OrderFileList pairwise and under
// the batch sort-and-merge that ShellViewModel performs while a folder loads.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Files.App.Data.Enums;
using Files.App.Helpers;
using Files.App.Utils;
using Files.App.Utils.FileTags;
using Files.App.Utils.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Files.Platform.Tests.Listing
{
	[TestClass]
	[DoNotParallelize]
	public sealed class SortingHelperTests
	{
		private string _tagsDirectory = null!;

		[TestInitialize]
		public void Setup()
		{
			// SetLoadedFileTags consults the tag database before applying a snapshot; an empty per-test database keeps
			// the generated tags as written
			_tagsDirectory = Path.Combine(Path.GetTempPath(), "files-sorting-tests-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(_tagsDirectory);
			FileTagsHelper.Database = new FileTagsDatabase(Path.Combine(_tagsDirectory, "tags.db"));
		}

		[TestCleanup]
		public void Cleanup()
		{
			try { Directory.Delete(_tagsDirectory, recursive: true); } catch (IOException) { }
		}

		[TestMethod]
		public void Order_MatchesLegacyChain_ForNameAcrossPlacementsDirectionsAndSeeds()
			=> AssertNewOrderMatchesLegacy(SortOption.Name);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForNameUnderCultureThatOrdersCjkBeforeLatin()
		{
			// zh-CN collation puts CJK before or among Latin letters; both comparers must force CJK after Latin the same way
			var previous = CultureInfo.CurrentCulture;
			try
			{
				CultureInfo.CurrentCulture = new CultureInfo("zh-CN");
				AssertNewOrderMatchesLegacy(SortOption.Name);
			}
			finally
			{
				CultureInfo.CurrentCulture = previous;
			}
		}

		[TestMethod]
		public void Order_MatchesLegacyChain_ForDateModified()
			=> AssertNewOrderMatchesLegacy(SortOption.DateModified);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForDateCreated()
			=> AssertNewOrderMatchesLegacy(SortOption.DateCreated);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForSize()
			=> AssertNewOrderMatchesLegacy(SortOption.Size);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForFileType()
			=> AssertNewOrderMatchesLegacy(SortOption.FileType);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForSyncStatus()
			=> AssertNewOrderMatchesLegacy(SortOption.SyncStatus);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForFileTag()
			=> AssertNewOrderMatchesLegacy(SortOption.FileTag);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForPath()
			=> AssertNewOrderMatchesLegacy(SortOption.Path);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForOriginalFolder()
			=> AssertNewOrderMatchesLegacy(SortOption.OriginalFolder);

		[TestMethod]
		public void Order_MatchesLegacyChain_ForDateDeleted()
			=> AssertNewOrderMatchesLegacy(SortOption.DateDeleted);

		[TestMethod]
		public void Order_MatchesLegacyChain_LargeParallelListing()
		{
			var items = GenerateItems(seed: 7, count: 10_000);

			foreach (var option in new[] { SortOption.Name, SortOption.DateModified, SortOption.Size, SortOption.FileType })
			{
				foreach (var direction in new[] { SortDirection.Ascending, SortDirection.Descending })
				{
					var expected = LegacyOrderFileList(items, option, direction, sortDirectoriesAlongsideFiles: false, sortFilesFirst: false).ToList();
					var actual = SortingHelper.OrderFileList(items, option, direction, sortDirectoriesAlongsideFiles: false, sortFilesFirst: false).ToList();
					CollectionAssert.AreEqual(expected, actual, $"Parallel order mismatch for {option} {direction}");
				}
			}
		}

		[TestMethod]
		public void ChunkSortAndMerge_MatchesLegacyChain_AcrossAllCombinations()
		{
			var items = GenerateItems(seed: 19, count: 5_000);
			int[] chunkSizes = [25, 487, 1600, 1600, 900, 388];

			foreach (var (option, direction, alongside, filesFirst) in AllCombinations())
			{
				var expected = LegacyOrderFileList(items, option, direction, alongside, filesFirst).ToList();
				var chunks = new List<SortingHelper.SortEntry[]>(chunkSizes.Length);
				var offset = 0;
				foreach (var size in chunkSizes)
				{
					var slice = items.GetRange(offset, size);
					chunks.Add(SortingHelper.BuildAndSortChunk(slice, offset, option, direction, alongside, filesFirst));
					offset += size;
				}

				var actual = SortingHelper.MergeSortedEntryChunks(chunks, option, direction, alongside, filesFirst);
				CollectionAssert.AreEqual(expected, actual, $"Chunk merge mismatch for {Describe(option, direction, alongside, filesFirst)}");
			}
		}

		[TestMethod]
		public void ChunkSortAndMerge_HeartbeatRepublish_CompletedChunksPlusSortedTail_MatchesFullOrder()
		{
			// The >5 s heartbeat of a chunked load merges the sorted chunks completed so far with a
			// synchronously sorted tail of the rest; at an exact chunk boundary a chunk can be the
			// whole listing and there is no tail. Every shape must equal the canonical full sort of
			// exactly the items it covers.
			var items = GenerateItems(seed: 31, count: 4_097);
			var tailStart = 4_096;

			foreach (var (option, direction, alongside, filesFirst) in AllCombinations())
			{
				// Exact chunk boundary: the completed chunk covers every item, no tail exists
				var chunkItems = items.GetRange(0, tailStart);
				var boundaryExpected = LegacyOrderFileList(chunkItems, option, direction, alongside, filesFirst).ToList();
				var boundaryChunks = new List<SortingHelper.SortEntry[]>
				{
					SortingHelper.BuildAndSortChunk(chunkItems, 0, option, direction, alongside, filesFirst)
				};
				var boundary = SortingHelper.MergeSortedEntryChunks(boundaryChunks, option, direction, alongside, filesFirst);
				CollectionAssert.AreEqual(boundaryExpected, boundary, $"Boundary merge mismatch for {Describe(option, direction, alongside, filesFirst)}");

				// Heartbeat with a tail: the same completed chunk plus a freshly sorted one-item tail
				// must equal the canonical full sort of all items
				var expected = LegacyOrderFileList(items, option, direction, alongside, filesFirst).ToList();
				boundaryChunks.Add(SortingHelper.BuildAndSortChunk(items.GetRange(tailStart, items.Count - tailStart), tailStart, option, direction, alongside, filesFirst));
				var actual = SortingHelper.MergeSortedEntryChunks(boundaryChunks, option, direction, alongside, filesFirst);
				CollectionAssert.AreEqual(expected, actual, $"Heartbeat merge mismatch for {Describe(option, direction, alongside, filesFirst)}");
			}
		}

		[TestMethod]
		public void Order_IsStable_ForTiedKeys()
		{
			// Items that tie on every key of a chain must come out in the input order, like the lazy OrderBy chain
			var items = new List<ListedItem>();
			for (var i = 0; i < 50; i++)
			{
				items.Add(MakeItem(name: "same.txt", size: 10, modified: BaseTime, tags: new[] { "a" }));
				items.Add(MakeItem(name: "same.txt", size: 10, modified: BaseTime, tags: new[] { "a" }));
			}

			foreach (var (option, direction, alongside, filesFirst) in AllCombinations())
			{
				var ordered = SortingHelper.OrderFileList(items, option, direction, alongside, filesFirst).ToList();
				CollectionAssert.AreEqual(items, ordered, $"Stability broken for {Describe(option, direction, alongside, filesFirst)}");
			}
		}

		[TestMethod]
		public void GetSortComparison_AgreesWithFullOrder_Pairwise()
		{
			foreach (var seed in new[] { 1, 42, 2024 })
			{
				var items = GenerateItems(seed, 300);

				foreach (var (option, direction, alongside, filesFirst) in AllCombinations())
				{
					var compare = SortingHelper.GetSortComparison(option, direction, alongside, filesFirst);
					var order = SortingHelper.OrderFileList(items, option, direction, alongside, filesFirst).ToList();
					var position = new Dictionary<ListedItem, int>();
					for (var i = 0; i < order.Count; i++)
						position[order[i]] = i;

					// When the comparison decides, the full order must agree; a zero only means the source order broke the tie
					for (var i = 0; i < items.Count; i++)
					{
						for (var j = i + 1; j < items.Count; j++)
						{
							var sign = Math.Sign(compare(items[i], items[j]));
							var actualSign = Math.Sign(position[items[i]] - position[items[j]]);
							if (sign != 0 && sign != actualSign)
								Assert.Fail($"GetSortComparison({items[i].Name}, {items[j].Name}) = {sign} but the full order says {actualSign} for {Describe(option, direction, alongside, filesFirst)} (seed {seed})");
						}
					}
				}
			}
		}

		[TestMethod]
		public void GetSortComparison_SortAndMerge_MatchesFullOrder()
		{
			// The ShellViewModel folder-open flush sorts the incoming batch and merges it into the published listing;
			// the merged result must equal the canonical full sort. The batch is sorted stably by wrapping the
			// comparison with the batch index, since the production List.Sort is unstable and the final flush of the
			// same flow re-sorts canonically anyway.
			foreach (var seed in new[] { 7, 99 })
			{
				var items = GenerateItems(seed, 400);

				foreach (var (option, direction, alongside, filesFirst) in AllCombinations())
				{
					var compare = SortingHelper.GetSortComparison(option, direction, alongside, filesFirst);

					var published = OrderStably(items.Take(200).ToList(), compare);
					var batch = OrderStably(items.Skip(200).ToList(), compare);

					var merged = new List<ListedItem>(published.Count + batch.Count);
					var i = 0;
					var j = 0;
					while (i < published.Count && j < batch.Count)
					{
						if (compare(published[i], batch[j]) > 0)
							merged.Add(batch[j++]);
						else
							merged.Add(published[i++]);
					}
					while (i < published.Count) merged.Add(published[i++]);
					while (j < batch.Count) merged.Add(batch[j++]);

					var expected = SortingHelper.OrderFileList(items, option, direction, alongside, filesFirst).ToList();
					CollectionAssert.AreEqual(expected, merged, $"Sort-and-merge drifted from the full order for {Describe(option, direction, alongside, filesFirst)} (seed {seed})");
				}
			}
		}

		private static List<ListedItem> OrderStably(List<ListedItem> items, Comparison<ListedItem> compare)
		{
			var keyed = items.Select((item, index) => (item, index)).ToList();
			keyed.Sort((a, b) =>
			{
				var result = compare(a.item, b.item);
				return result != 0 ? result : a.index - b.index;
			});
			return keyed.Select(k => k.item).ToList();
		}

		private static IEnumerable<(SortOption option, SortDirection direction, bool alongside, bool filesFirst)> AllCombinations()
		{
			var options = new[]
			{
				SortOption.Name, SortOption.DateModified, SortOption.DateCreated, SortOption.Size, SortOption.FileType,
				SortOption.SyncStatus, SortOption.FileTag, SortOption.Path, SortOption.OriginalFolder, SortOption.DateDeleted,
			};

			foreach (var option in options)
				foreach (var direction in new[] { SortDirection.Ascending, SortDirection.Descending })
					foreach (var (alongside, filesFirst) in new[] { (true, false), (false, false), (false, true) })
						yield return (option, direction, alongside, filesFirst);
		}

		private void AssertNewOrderMatchesLegacy(SortOption option)
		{
			foreach (var seed in new[] { 1, 42, 2024, 65537 })
			{
				var items = GenerateItems(seed, 400);

				foreach (var direction in new[] { SortDirection.Ascending, SortDirection.Descending })
				{
					foreach (var (alongside, filesFirst) in new[] { (true, false), (false, false), (false, true) })
					{
						var legacy = LegacyOrderFileList(items, option, direction, alongside, filesFirst).ToList();
						var current = SortingHelper.OrderFileList(items, option, direction, alongside, filesFirst).ToList();

						CollectionAssert.AreEqual(legacy, current,
							$"Typed sort drifted from the legacy chain for {Describe(option, direction, alongside, filesFirst)} (seed {seed})");
					}
				}
			}
		}

		private static string Describe(SortOption option, SortDirection direction, bool alongside, bool filesFirst)
			=> $"{option} x {direction}, alongside={alongside}, filesFirst={filesFirst}";

		// --------------------------------------------------------------------------------------------
		// Oracle: the legacy OrderFileList as it shipped through the OrderBy chain with boxed object keys
		// (Comparer<object>.Default and NaturalStringComparer), copied verbatim from SortingHelper.cs as
		// of main before the typed rewrite. Only the key selector lives in a private twin below.
		// --------------------------------------------------------------------------------------------

		private static Func<ListedItem, object?> LegacyGetSortFunc(SortOption directorySortOption)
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

		private static IEnumerable<ListedItem> LegacyOrderFileList(IList<ListedItem> filesAndFolders, SortOption directorySortOption, SortDirection directorySortDirection,
			bool sortDirectoriesAlongsideFiles, bool sortFilesFirst)
		{
			var orderFunc = LegacyGetSortFunc(directorySortOption);
			var naturalStringComparer = NaturalStringComparer.GetForProcessor();

			// Function to prioritize folders (if sortFilesFirst is false) or files (if sortFilesFirst is true)
			bool PrioritizeFilesOrFolders(ListedItem listedItem)
				=> (listedItem.PrimaryItemAttribute == StorageItemTypes.File || listedItem.IsShortcut || listedItem.IsArchive) ^ sortFilesFirst;

			IOrderedEnumerable<ListedItem> ordered;

			if (directorySortDirection == SortDirection.Ascending)
			{
				ordered = directorySortOption switch
				{
					SortOption.Name => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(orderFunc, naturalStringComparer)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenBy(orderFunc, naturalStringComparer),

					SortOption.FileTag => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(x => string.IsNullOrEmpty(orderFunc(x) as string)).ThenBy(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders)
							.ThenBy(x => string.IsNullOrEmpty(orderFunc(x) as string))
							.ThenBy(orderFunc),

					_ => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenBy(orderFunc)
				};
			}
			else
			{
				ordered = directorySortOption switch
				{
					SortOption.Name => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderByDescending(orderFunc, naturalStringComparer)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders)
							.ThenByDescending(orderFunc, naturalStringComparer),

					SortOption.FileTag => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderBy(x => string.IsNullOrEmpty(orderFunc(x) as string))
							.ThenByDescending(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders)
							.ThenBy(x => string.IsNullOrEmpty(orderFunc(x) as string))
							.ThenByDescending(orderFunc),

					_ => sortDirectoriesAlongsideFiles
						? filesAndFolders.OrderByDescending(orderFunc)
						: filesAndFolders.OrderBy(PrioritizeFilesOrFolders).ThenByDescending(orderFunc)
				};
			}

			// Further order by name if applicable
			if (directorySortOption != SortOption.Name)
			{
				ordered = directorySortDirection == SortDirection.Ascending
					? ordered.ThenBy(x => x.Name, naturalStringComparer)
					: ordered.ThenByDescending(x => x.Name, naturalStringComparer);
			}

			return ordered;
		}

		private static readonly DateTimeOffset BaseTime = new(2024, 5, 1, 12, 0, 0, TimeSpan.Zero);

		private static ListedItem MakeItem(
			string? name,
			long size = 0,
			DateTimeOffset? modified = null,
			DateTimeOffset? created = null,
			string? itemType = "Text file",
			string? syncStatus = "Synced",
			string[]? tags = null,
			bool isFolder = false,
			bool isShortcut = false,
			bool isArchive = false,
			string? path = null,
			string? originalFolder = null,
			DateTimeOffset? dateDeleted = null)
		{
			ListedItem item = originalFolder is not null || dateDeleted is not null ? new RecycleBinItem() : new ListedItem();
			item.Name = name;
			item.PrimaryItemAttribute = isFolder ? StorageItemTypes.Folder : StorageItemTypes.File;
			item.IsShortcut = isShortcut;
			item.IsArchive = isArchive;
			item.ItemPath = path ?? "/items/" + (name ?? Guid.NewGuid().ToString("N"));
			item.FileSizeBytes = size;
			item.ItemDateModifiedReal = modified ?? BaseTime;
			item.ItemDateCreatedReal = created ?? BaseTime;
			item.ItemType = itemType;
			item.SyncStatusString = syncStatus ?? string.Empty;
			if (originalFolder is not null || dateDeleted is not null)
			{
				var recycleItem = (RecycleBinItem)item;
				recycleItem.ItemOriginalFolder = originalFolder;
				recycleItem.ItemDateDeletedReal = dateDeleted ?? BaseTime;
			}
			item.SetLoadedFileTags(tags ?? [], item.FileTagsRevision);
			return item;
		}

		/// <summary>
		/// A deterministic listing with the adversarial shapes of real folders: duplicate names and keys (ties),
		/// mixed case, digit runs with leading zeros, ignorable separators, extension dot stacks, empty and null keys,
		/// unicode words, and mixed folder/file/shortcut/archive and recycle bin items.
		/// </summary>
		private static List<ListedItem> GenerateItems(int seed, int count)
		{
			var rng = new Random(seed);
			string[] stems =
			{
				"file", "File", "FILE", "doc", "Doc", "a", "A", "b", "B", "ab", "a-b", "a_b", "test", "test-1", "test_1",
				"é", "É", "naïve", "NAÏVE", "straße", "STRASSE", "文件", "安", "ファイル", "파일", "z文", "файл", "🙂", "2", "10", "010", "0010", "x",
				"-", "_", "a--b", "x-", "-x", "2024-01-02", "v1.2", "v1.10", "note (1)", "note (10)",
			};
			string[] extensions = { ".txt", ".TXT", ".csv", ".md", ".gz", ".tar.gz", "", ".bin", ".pdf", ".a.b.c", "." };
			string?[] itemTypes = { "Text file", "text file", "IMAGE", null, "Archive", "", "CSV file", "файл" };
			string[] syncStatuses = { "Synced", "synced", "SYNCED", "Offline", "" };
			string[] tagValues = { "a", "A", "b", "zzz", "", "文档" };
			string?[] originalFolders = { "/trash/a", "/trash/b", "/trash/A", "/trash/2024", null };
			var items = new List<ListedItem>(count);
			var previousNames = new List<string>();

			for (var i = 0; i < count; i++)
			{
				var name = PickName(rng, stems, extensions, previousNames);
				var size = rng.Next(8) switch
				{
					0 => 0,
					1 => 0, // many equal sizes force the name tiebreaker
					2 => rng.Next(1024),
					3 => long.MaxValue,
					4 => -rng.Next(1024),
					_ => rng.Next(1_000_000),
				};
				// Clustered timestamps leave long runs of equal keys for every date option
				var modified = BaseTime.AddSeconds(rng.Next(4) == 0 ? rng.Next(-100_000, 100_000) : 0);
				var created = BaseTime.AddSeconds(rng.Next(4) == 0 ? rng.Next(-100_000, 100_000) : 0);
				var dateDeleted = (DateTimeOffset?)BaseTime.AddSeconds(rng.Next(3) == 0 ? rng.Next(-50_000, 50_000) : 0);
				var isFolder = rng.Next(4) == 0;
				var isShortcut = !isFolder && rng.Next(10) == 0;
				var isArchive = !isFolder && !isShortcut && rng.Next(10) == 0;
				var recycle = rng.Next(3) == 0;
				var tags = rng.Next(5) switch
				{
					0 => null,
					1 => Array.Empty<string>(),
					2 => new[] { tagValues[rng.Next(tagValues.Length)] },
					_ => new[] { tagValues[rng.Next(tagValues.Length)], tagValues[rng.Next(tagValues.Length)] },
				};
				// Paths stay generated and unique; null string keys are exercised through tags, item types and original folders
				var path = "/items/" + i + "/" + name;

				var originalFolder = recycle ? originalFolders[rng.Next(originalFolders.Length)] ?? "/trash/fallback" : null;

				items.Add(MakeItem(
					name,
					size,
					modified,
					created,
					itemTypes[rng.Next(itemTypes.Length)],
					syncStatuses[rng.Next(syncStatuses.Length)],
					tags,
					isFolder,
					isShortcut,
					isArchive,
					path,
					originalFolder,
					recycle ? dateDeleted : null));
			}

			return items;
		}

		private static string PickName(Random rng, string[] stems, string[] extensions, List<string> previousNames)
		{
			// Every ninth name repeats an earlier one to force tie resolution through the source order
			if (previousNames.Count > 0 && previousNames.Count % 9 == 0)
				return previousNames[rng.Next(previousNames.Count)];

			var name = stems[rng.Next(stems.Length)] + extensions[rng.Next(extensions.Length)];
			previousNames.Add(name);
			return name;
		}
	}
}
