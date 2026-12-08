// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Storage.Archives;
using Files.Core.Storage.Contracts;
using Files.Core.Storage.Enums;
using Files.Platform.Abstractions.Archives;
using Files.Platform.Abstractions.Enumeration;
using Files.Platform.Abstractions.Trash;
using Files.Platform.Abstractions.Watching;
using Files.Platform.Posix.Enumeration;
using Files.Platform.Posix.Mime;
using Files.Platform.Posix.Watching;
using Files.Shared.Helpers;
using Microsoft.Extensions.Logging;
using OwlCore.Storage;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Files.App.ViewModels
{
	/// <summary>
	/// Linux folder listing and change watching on top of <see cref="IFileSystemEnumerator"/> / <see cref="IFolderWatcherFactory"/>,
	/// replacing the FindFirstFileEx / ReadDirectoryChangesW paths of <see cref="ShellViewModel"/>.
	/// </summary>
	public sealed partial class ShellViewModel
	{
		private Files.Platform.Abstractions.Watching.IFolderWatcher? _desktopWatcher;
		public bool IsDesktopWatcherPolling => _desktopWatcher?.IsPolling == true;
		private CancellationTokenSource? _desktopRefreshDebounce;
		private readonly List<Files.Platform.Abstractions.Watching.IFolderWatcher> _desktopRepositoryWatchers = [];
		private Action? _desktopTrashUnsubscribe;
		private CancellationTokenSource? _desktopGitDebounce;
		private readonly FolderChangeBatch _desktopChangeBatch = new();
		private CancellationTokenSource? _desktopChangeCts;
		private int _desktopChangePending;

		// Max per-item changes the incremental display update accepts before falling back to a Reset republish
		private const int MaxIncrementalChanges = 64;

		// Per-item insert notifications stay cheaper than the full republish — a Reset tears down and re-realizes the
		// viewport — but every insert into a large listing moves the list tail and fires a UI event, so a big batch
		// applied per-item on a big listing measured slower than the Reset it replaced; 1024 keeps the flushes of
		// the first 10k items incremental while pushing larger batches to the Reset
		private const int FlushIncrementalMaxChanges = 1024;

		// Same trade-off for filter changes: a keystroke that adds or removes up to this many items is published through
		// per-item notifications, which keep the surviving rows (and their selection and scroll position) alive, and a
		// wider change still falls back to the Reset. Filtered-out items are scattered removals and a cleared filter
		// re-inserts almost the whole listing, so the cap stays where per-item publishing measured no slower than the
		// Reset (filter-10k benchmark); see also FlushIncrementalMaxChanges for the folder-open flushes
		private const int FilterIncrementalMaxChanges = 1024;

		// The listed location as a storable; set for archive folders, which have no WinRT equivalent
		private StorableWithPath? currentStorable;

		/// <summary>
		/// Lists <paramref name="path"/> into <c>filesAndFolders</c>. Returns 3 on success and -1 on failure.
		/// </summary>
		private async Task<int> EnumerateDesktopFolderAsync(string path, CancellationToken cancellationToken, LibraryItem? library)
		{
			if (path.StartsWith(Constants.UserEnvironmentPaths.RecycleBinPath, StringComparison.Ordinal))
				return await EnumerateDesktopTrashAsync(path, cancellationToken);

			currentStorable = null;
			if (FileExtensionHelpers.IsZipPath(path, isArchiveFileName: Ioc.Default.GetRequiredService<IArchiveService>().IsArchiveFileName))
				return await EnumerateDesktopArchiveAsync(path, cancellationToken, library);

			if (!Directory.Exists(path))
			{
				ShowLocationInaccessibleOrMissing(path);
				return -1;
			}

			currentStorageFolder = null;
			HasNoWatcher = false;

			var info = new DirectoryInfo(path);
			var currentFolder = library ?? new ListedItem(null)
			{
				PrimaryItemAttribute = StorageItemTypes.Folder,
				ItemPropertiesInitialized = true,
				ItemNameRaw = string.IsNullOrEmpty(info.Name) ? path : info.Name,
				ItemDateModifiedReal = info.LastWriteTime,
				ItemDateCreatedReal = info.CreationTime,
				ItemType = folderTypeTextLocalized,
				FileImage = null,
				LoadFileIcon = false,
				ItemPath = path,
				FileSize = null,
				FileSizeBytes = 0,
			};

			CurrentFolder = currentFolder;

			// Probe access up front so an unreadable folder shows the standard message
			try
			{
				using var probe = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
				probe.MoveNext();
			}
			catch (UnauthorizedAccessException)
			{
				ShowLocationInaccessibleOrMissing(path);
				return -1;
			}
			catch (IOException)
			{
				ShowLocationUnavailable(LocationUnavailableKind.DriveUnplugged);
				return -1;
			}

			var enumerator = Ioc.Default.GetRequiredService<IFileSystemEnumerator>();
			var iconCache = Ioc.Default.GetRequiredService<IIconCacheService>();
			var folders = Ioc.Default.GetRequiredService<IUserSettingsService>().FoldersSettingsService;
			var includeHidden = folders.ShowHiddenItems || folders.ShowDotFiles;
			var iconSize = GetPreloadIconSize();

			await Task.Run(async () =>
			{
				const int SortChunkSize = 16_384;
				var pending = new List<ListedItem>();
				var listed = new List<ListedItem>();
				var firstFlushDone = false;
				var lastFlush = Stopwatch.StartNew();
				var defaultFileType = Strings.File.GetLocalizedResource();
				var extCache = new Dictionary<string, (string Ext, string ItemType)>(StringComparer.Ordinal);
				var extLookup = extCache.GetAlternateLookup<ReadOnlySpan<char>>();

				var sortOption = folderSettings.DirectorySortOption;
				var sortDirection = folderSettings.DirectorySortDirection;
				var sortAlongside = folderSettings.SortDirectoriesAlongsideFiles;
				var sortFilesFirst = folderSettings.SortFilesFirst;
				// Name sort keys embed the live ShowFileExtensions value and the ambient culture, so a change to
				// either mid-load mixes key shapes across chunks and must fall back to the canonical full sort.
				var sortShowFileExtensions = folders.ShowFileExtensions;
				var sortCulture = CultureInfo.CurrentCulture;
				var chunkTasks = new List<Task<SortingHelper.SortEntry[]>>();
				var chunkedCount = 0;

				// One source of truth for the settings a chunked load relies on, consulted by both the
				// heartbeat republish and the final chunk merge.
				bool SortSettingsUnchanged() =>
					folderSettings.DirectorySortOption == sortOption &&
					folderSettings.DirectorySortDirection == sortDirection &&
					folderSettings.SortDirectoriesAlongsideFiles == sortAlongside &&
					folderSettings.SortFilesFirst == sortFilesFirst &&
					sortShowFileExtensions == folders.ShowFileExtensions &&
					sortCulture.Equals(CultureInfo.CurrentCulture);

				var asyncEnum = enumerator.EnumerateBatchesAsync(
					path,
					new FileSystemEnumerationOptions { IncludeHidden = includeHidden, BatchSize = 512 },
					cancellationToken).GetAsyncEnumerator(cancellationToken);

				try
				{
					if (await asyncEnum.MoveNextAsync())
					{
						while (true)
						{
							var batch = asyncEnum.Current;
							// Overlap reading the next batch from disk with constructing ListedItems for this batch
							var nextBatchTask = asyncEnum.MoveNextAsync();
							var nextCompleted = false;

							try
							{
								for (var i = 0; i < batch.Count; i++)
								{
									if (cancellationToken.IsCancellationRequested)
										break;

									var entry = batch[i];
									if (entry.IsHidden && !includeHidden)
										continue;

									var item = CreateDesktopListedItem(entry, defaultFileType, extLookup);
									listed.Add(item);
									pending.Add(item);
								}

								if (!cancellationToken.IsCancellationRequested)
								{
									if (!firstFlushDone && pending.Count >= 25)
									{
										firstFlushDone = true;
										lastFlush.Restart();
										SortAndMergeIntoListing(pending);
										pending.Clear();

										await ApplyFilesAndFoldersChangesAsync(FlushIncrementalMaxChanges);
									}
									else if (firstFlushDone && lastFlush.ElapsedMilliseconds > 500)
									{
										// Above 10k items, mid-load flushes would append unsorted items and trigger a
										// full UI Reset every 500 ms, tearing down the viewport and stalling enumeration;
										// wait for the canonical final sort unless enumeration is genuinely long (> 5 s).
										if (filesAndFolders.Count + pending.Count <= 10_000 && pending.Count <= FlushIncrementalMaxChanges)
										{
											lastFlush.Restart();
											SortAndMergeIntoListing(pending);
											pending.Clear();

											await ApplyFilesAndFoldersChangesAsync(FlushIncrementalMaxChanges);
										}
										else if (lastFlush.ElapsedMilliseconds > 5000)
										{
											lastFlush.Restart();
											if (chunkedCount > 0 && SortSettingsUnchanged())
											{
												// Republish the sorted chunks plus a freshly sorted tail instead of the raw enumeration
												// order, so a >5 s load still shows an ordered view. Awaiting the chunk sorts idles
												// the enumeration briefly; the final flush replaces this listing wholesale.
												SortingHelper.SortEntry[]? tailChunk = null;
												if (listed.Count > chunkedCount)
													tailChunk = SortingHelper.BuildAndSortChunk(
														listed.GetRange(chunkedCount, listed.Count - chunkedCount),
														chunkedCount, sortOption, sortDirection, sortAlongside, sortFilesFirst);

												var completedChunks = await Task.WhenAll(chunkTasks);
												SortingHelper.SortEntry[][] allChunks = tailChunk is null ? completedChunks : [.. completedChunks, tailChunk];

												filesAndFolders = new ConcurrentCollection<ListedItem>(
													SortingHelper.MergeSortedEntryChunks(allChunks, sortOption, sortDirection, sortAlongside, sortFilesFirst));
											}
											else if (chunkedCount > 0)
												filesAndFolders = new ConcurrentCollection<ListedItem>(listed);
											else
												filesAndFolders.AddRange(pending);
											pending.Clear();

											await ApplyFilesAndFoldersChangesAsync(FlushIncrementalMaxChanges);
										}
									}

									// Sort completed 16k chunks on worker threads while subsequent batches read from disk
									if (firstFlushDone && listed.Count - chunkedCount >= SortChunkSize)
									{
										var start = chunkedCount;
										var count = listed.Count - start;
										chunkedCount = listed.Count;
										var slice = listed.GetRange(start, count);
										chunkTasks.Add(Task.Run(() => SortingHelper.BuildAndSortChunk(
											slice, start, sortOption, sortDirection, sortAlongside, sortFilesFirst), cancellationToken));
										if (filesAndFolders.Count + pending.Count > 10_000)
											pending.Clear();
									}
								}
							}
							finally
							{
								try
								{
									nextCompleted = await nextBatchTask;
								}
								catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
								{
									nextCompleted = false;
								}
							}

							if (cancellationToken.IsCancellationRequested || !nextCompleted)
								break;
						}
					}
				}
				finally
				{
					await asyncEnum.DisposeAsync();
				}

				// A superseded navigation must not publish a partial listing
				if (cancellationToken.IsCancellationRequested)
					return;

				if (chunkTasks.Count > 0 && SortSettingsUnchanged())
				{
					SortingHelper.SortEntry[]? tailChunk = null;
					if (listed.Count > chunkedCount)
					{
						var tailSlice = listed.GetRange(chunkedCount, listed.Count - chunkedCount);
						tailChunk = SortingHelper.BuildAndSortChunk(
							tailSlice, chunkedCount, sortOption, sortDirection, sortAlongside, sortFilesFirst);
					}

					var completedChunks = await Task.WhenAll(chunkTasks);
					SortingHelper.SortEntry[][] allChunks;
					if (tailChunk is not null)
					{
						allChunks = new SortingHelper.SortEntry[completedChunks.Length + 1][];
						Array.Copy(completedChunks, allChunks, completedChunks.Length);
						allChunks[^1] = tailChunk;
					}
					else
					{
						allChunks = completedChunks;
					}

					pending.Clear();
					filesAndFolders = new ConcurrentCollection<ListedItem>(
						SortingHelper.MergeSortedEntryChunks(allChunks, sortOption, sortDirection, sortAlongside, sortFilesFirst));
				}
				else
				{
					if (chunkedCount > 0)
						filesAndFolders = new ConcurrentCollection<ListedItem>(listed);
					else
						filesAndFolders.AddRange(pending);
					pending.Clear();

					await OrderFilesAndFoldersAsync();
				}

				await ApplyFilesAndFoldersChangesAsync();

				// Uno does not raise the container update callbacks that normally trigger this, so the status columns are filled in here
				_ = LoadDesktopRepositoryPropertiesAsync(cancellationToken);

				// desktop.ini based customization has no Linux equivalent; the Windows services are stubs
				_ = dispatcherQueue.EnqueueOrInvokeAsync(CheckForSolutionFile, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);
				desktopIniUpdateTask = dispatcherQueue.EnqueueOrInvokeAsync(() =>
				{
					GetDesktopIniFileData();
					CheckForBackgroundImage();
				}, Microsoft.UI.Dispatching.DispatcherQueuePriority.Low);

				// The listing is out; its icons are filled in afterwards so the first flush no longer waits on them
				await HydrateDesktopIconsAsync(listed, iconCache, iconSize, cancellationToken);
			}, cancellationToken);

			if (cancellationToken.IsCancellationRequested)
				return -1;

			IsLocationUnavailable = false;
			return 3;
		}

		// Sorts only the new batch and merges it into the already-sorted listing, so a flush does not re-sort every
		// item published so far. Both sides use the same comparison and ties keep the published item first, which
		// makes the merged order the stable sort of the whole insertion order — identical to sorting everything at
		// once; the canonical full sort still runs at the final flush. Batches that take the listing past the size
		// where a full re-sort was skipped are appended unsorted instead: sorting a batch that large every flush
		// measured slower than publishing it unsorted (the folder-open 100k cohort).
		private void SortAndMergeIntoListing(List<ListedItem> batch)
		{
			if (filesAndFolders.Count + batch.Count > 10_000)
			{
				filesAndFolders.AddRange(batch);
				return;
			}

			var comparison = SortingHelper.GetSortComparison(folderSettings.DirectorySortOption, folderSettings.DirectorySortDirection,
				folderSettings.SortDirectoriesAlongsideFiles, folderSettings.SortFilesFirst);

			batch.Sort(comparison);

			var sorted = filesAndFolders.ToList();
			var merged = new List<ListedItem>(sorted.Count + batch.Count);
			var i = 0;
			var j = 0;

			while (i < sorted.Count && j < batch.Count)
			{
				if (comparison(sorted[i], batch[j]) > 0)
					merged.Add(batch[j++]);
				else
					merged.Add(sorted[i++]);
			}

			while (i < sorted.Count)
				merged.Add(sorted[i++]);

			while (j < batch.Count)
				merged.Add(batch[j++]);

			filesAndFolders = new ConcurrentCollection<ListedItem>(merged);
		}

		private sealed class IconKeyComparer : IEqualityComparer<(bool IsFolder, string? Extension)>
		{
			public static readonly IconKeyComparer Instance = new();

			public bool Equals((bool IsFolder, string? Extension) x, (bool IsFolder, string? Extension) y)
				=> x.IsFolder == y.IsFolder && string.Equals(x.Extension, y.Extension, StringComparison.OrdinalIgnoreCase);

			public int GetHashCode((bool IsFolder, string? Extension) obj)
				=> HashCode.Combine(obj.IsFolder, obj.Extension is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Extension));
		}

		// Icons are resolved after the listing has been published: items of a folder mostly share a handful of
		// per-extension/theme icons, so each distinct icon is fetched once instead of once per item, a few
		// cold theme lookups run at a time, and the results are painted on the UI thread in batches. A pass
		// that loses the race against a new navigation stops before painting: every step observes the
		// enumeration's token, so a stale folder's items are never written.
		private async Task HydrateDesktopIconsAsync(List<ListedItem> items, IIconCacheService iconCache, uint iconSize, CancellationToken cancellationToken)
		{
			using var trace = Files.Platform.Abstractions.Diagnostics.PerformanceTrace.Begin("icon-hydration");

			try
			{
				// Keep one sample item per (IsFolder, Extension) key with case-insensitive extension matching,
				// avoiding 100k ToLowerInvariant() string allocations and per-key item lists
				var samples = new Dictionary<(bool IsFolder, string? Extension), ListedItem>(IconKeyComparer.Instance);
				foreach (var item in items)
					samples.TryAdd((item.IsFolder, item.FileExtension), item);

				var icons = new ConcurrentDictionary<(bool IsFolder, string? Extension), byte[]?>(IconKeyComparer.Instance);

				// A cold lookup reads and rasterizes the theme entry; a few at a time overlap that cost without flooding the disks
				await Parallel.ForEachAsync(samples,
					new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
					async (entry, _) =>
					{
						var (key, sample) = entry;
						try { icons[key] = await iconCache.GetIconAsync(sample.ItemPath, key.Extension, key.IsFolder, iconSize); }
						catch (Exception ex) { App.Logger.LogWarning(ex, "Could not load icon for {Path}", sample.ItemPath); }
					});

				if (cancellationToken.IsCancellationRequested || isDisposed)
					return;

				// PreloadedIconData has no PropertyChanged notification, so populate it off the UI thread first
				foreach (var item in items)
				{
					if (cancellationToken.IsCancellationRequested || isDisposed)
						return;

					if (icons.TryGetValue((item.IsFolder, item.FileExtension), out var icon))
						item.PreloadedIconData = icon;
				}

				// Decode each distinct icon once on the UI thread instead of awaiting GetIconImageAsync per item,
				// then notify the active layout so only already-realized rows update immediately; unrealized rows
				// pick up their cached image synchronously from IconCacheService when scrolled into view.
				var images = new Dictionary<(bool IsFolder, string? Extension), Microsoft.UI.Xaml.Media.Imaging.BitmapImage>(samples.Count, IconKeyComparer.Instance);
				await dispatcherQueue.EnqueueOrInvokeAsync(async () =>
				{
					foreach (var (key, sample) in samples)
					{
						if (cancellationToken.IsCancellationRequested || isDisposed)
							return;

						var image = await iconCache.GetIconImageAsync(sample.ItemPath, key.Extension, key.IsFolder, iconSize);
						if (image is not null)
							images[key] = image;
					}

					if (images.Count > 0 && !cancellationToken.IsCancellationRequested && !isDisposed)
						DesktopIconsHydrated?.Invoke(this, images);
				});
			}
			catch (OperationCanceledException)
			{
				// A superseded navigation keeps the pass unloaded
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not load the icons of a folder listing");
			}
		}

		/// <summary>
		/// Lists an archive root or a folder inside an archive through <see cref="IStorableResolver"/> (read-only, no watcher).
		/// Returns 5 on success and -1 on failure.
		/// </summary>
		private async Task<int> EnumerateDesktopArchiveAsync(string path, CancellationToken cancellationToken, LibraryItem? library)
		{
			HasNoWatcher = true;

			StorableResult resolved;
			try
			{
				resolved = await Ioc.Default.GetRequiredService<IStorableResolver>().TryGetAsync(path, cancellationToken);
			}
			catch (OperationCanceledException)
			{
				// Not our token: the password prompt was dismissed
				if (!cancellationToken.IsCancellationRequested)
					ShowLocationUnavailable(LocationUnavailableKind.PasswordRequired);
				return -1;
			}

			if (resolved.Item is not ArchiveFolder folder)
			{
				if (resolved.Status is StorableStatus.Error)
					ShowLocationUnavailable(LocationUnavailableKind.DriveUnplugged);
				else
					ShowLocationInaccessibleOrMissing(path);
				return -1;
			}

			currentStorable = StorableWithPath.FromStorable(path, folder);

			var containerPath = FileExtensionHelpers.GetArchiveContainerPath(path, Ioc.Default.GetRequiredService<IArchiveService>().IsArchiveFileName) ?? path;
			var containerModified = File.GetLastWriteTime(containerPath);
			CurrentFolder = library ?? new ListedItem(null)
			{
				PrimaryItemAttribute = StorageItemTypes.Folder,
				ItemPropertiesInitialized = true,
				ItemNameRaw = folder.Name,
				ItemDateModifiedReal = containerModified,
				ItemDateCreatedReal = containerModified,
				ItemType = folderTypeTextLocalized,
				FileImage = null,
				LoadFileIcon = false,
				ItemPath = path,
				FileSize = null,
				FileSizeBytes = 0,
			};

			var iconCache = Ioc.Default.GetRequiredService<IIconCacheService>();
			var iconSize = GetPreloadIconSize();
			var fileTypeText = Strings.File.GetLocalizedResource();

			try
			{
				await Task.Run(async () =>
				{
					var items = new List<ListedItem>();
					await foreach (var child in folder.GetItemsAsync(StorableType.All, cancellationToken))
					{
						var isFolder = child is IFolder;
						var modified = child is ArchiveEntryFile { Entry.Modified: { } entryModified } ? entryModified.ToLocalTime() : containerModified;
						var item = new ListedItem(null)
						{
							PrimaryItemAttribute = isFolder ? StorageItemTypes.Folder : StorageItemTypes.File,
							ItemNameRaw = child.Name,
							ItemDateModifiedReal = modified,
							ItemDateCreatedReal = modified,
							FileImage = null,
							Opacity = 1d,
							LoadFileIcon = false,
							ItemPath = child.Id,
							FileSize = null,
							FileSizeBytes = 0,
							ItemType = folderTypeTextLocalized,
						};

						if (child is ArchiveEntryFile file)
						{
							item.FileExtension = Path.GetExtension(child.Name);
							var localizedType = string.IsNullOrEmpty(item.FileExtension) ? null : FileTypesHelper.GetLocalizedTypeName(item.FileExtension);
							item.ItemType = !string.IsNullOrEmpty(localizedType) ? localizedType
								: string.IsNullOrEmpty(item.FileExtension) ? fileTypeText : item.FileExtension.Trim('.') + " " + fileTypeText;
							item.FileSizeBytes = file.Entry.Size;
							item.FileSize = file.Entry.Size.ToSizeString();
						}

						try { item.PreloadedIconData = await iconCache.GetIconAsync(item.ItemPath, item.FileExtension, isFolder, iconSize); }
						catch (Exception ex) { App.Logger.LogWarning(ex, "Could not load icon for an archive entry"); }

						items.Add(item);
					}

					if (cancellationToken.IsCancellationRequested)
						return;

					filesAndFolders.AddRange(items);
					await OrderFilesAndFoldersAsync();
					await ApplyFilesAndFoldersChangesAsync();
				}, cancellationToken);
			}
			catch (OperationCanceledException)
			{
				if (!cancellationToken.IsCancellationRequested)
					ShowLocationUnavailable(LocationUnavailableKind.PasswordRequired);
				return -1;
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not list an archive");
				ShowLocationUnavailable(LocationUnavailableKind.DriveUnplugged);
				return -1;
			}

			if (cancellationToken.IsCancellationRequested)
				return -1;

			IsLocationUnavailable = false;
			return 5;
		}

		private async Task LoadDesktopRepositoryPropertiesAsync(CancellationToken cancellationToken)
		{
			if (!IsValidGitDirectory || EnabledGitProperties is GitProperties.None)
				return;

			try
			{
				// The first screens only; the rest loads when selected or when the layout reloads its items
				var items = filesAndFolders.OfType<IGitItem>().Take(300).ToList();
				foreach (var gitItem in items)
				{
					cancellationToken.ThrowIfCancellationRequested();
					await LoadGitPropertiesAsync(gitItem);
				}
			}
			catch (OperationCanceledException)
			{
			}
		}

		// Items inside a repository use the Git item type so the status/commit columns can be filled in on demand
		private ListedItem NewDesktopItem() => IsValidGitDirectory ? new GitItem() : new ListedItem(null);

		/// <summary>
		/// Lists the freedesktop.org trash (<c>trash:///</c>) through <see cref="IStorageTrashBinService"/>. Returns 4 on success.
		/// </summary>
		private async Task<int> EnumerateDesktopTrashAsync(string path, CancellationToken cancellationToken)
		{
			currentStorageFolder = null;
			HasNoWatcher = false;

			CurrentFolder = new ListedItem(null)
			{
				PrimaryItemAttribute = StorageItemTypes.Folder,
				ItemPropertiesInitialized = true,
				ItemNameRaw = Strings.RecycleBin.GetLocalizedResource(),
				ItemType = folderTypeTextLocalized,
				FileImage = null,
				LoadFileIcon = false,
				ItemPath = Constants.UserEnvironmentPaths.RecycleBinPath,
				FileSize = null,
				FileSizeBytes = 0,
			};

			var items = await BuildDesktopTrashItemsAsync(cancellationToken);

			if (cancellationToken.IsCancellationRequested)
				return -1;

			filesAndFolders.Clear();
			filesAndFolders.AddRange(items);

			await OrderFilesAndFoldersAsync();
			await ApplyFilesAndFoldersChangesAsync();

			IsLocationUnavailable = false;
			return 4;
		}

		private async Task<List<ListedItem>> BuildDesktopTrashItemsAsync(CancellationToken cancellationToken)
		{
			var trashed = await StorageTrashBinService.GetAllRecycleBinFoldersAsync();
			var iconCache = Ioc.Default.GetRequiredService<IIconCacheService>();
			var iconSize = GetPreloadIconSize();
			var items = new List<ListedItem>(trashed.Count);

			foreach (var entry in trashed)
			{
				if (cancellationToken.IsCancellationRequested)
					break;

				var name = entry.FileName ?? Path.GetFileName(entry.RecyclePath) ?? string.Empty;
				var extension = entry.IsFolder || !name.Contains('.') ? null : Path.GetExtension(name);
				var itemType = entry.IsFolder ? folderTypeTextLocalized : Strings.File.GetLocalizedResource();
				if (extension is not null)
				{
					var localizedType = FileTypesHelper.GetLocalizedTypeName(extension);
					itemType = !string.IsNullOrEmpty(localizedType) ? localizedType : extension.Trim('.') + " " + itemType;
				}

				var item = new RecycleBinItem(null)
				{
					PrimaryItemAttribute = entry.IsFolder ? StorageItemTypes.Folder : StorageItemTypes.File,
					FileExtension = extension,
					ItemNameRaw = name,
					ItemPath = entry.RecyclePath ?? string.Empty,
					ItemOriginalPath = entry.FilePath,
					ItemDateDeletedReal = entry.RecycleDate,
					ItemDateModifiedReal = entry.ModifiedDate,
					ItemDateCreatedReal = entry.CreatedDate,
					ItemType = itemType,
					FileImage = null,
					LoadFileIcon = false,
					Opacity = 1d,
					FileSize = entry.IsFolder ? null : entry.FileSize,
					FileSizeBytes = (long)entry.FileSizeBytes,
				};

				try { item.PreloadedIconData = await iconCache.GetIconAsync(item.ItemPath, item.FileExtension, entry.IsFolder, iconSize); }
				catch (Exception ex) { App.Logger.LogWarning(ex, "Could not load icon for {Path}", item.ItemPath); }

				items.Add(item);
			}

			return items;
		}

		// Diffs the trash against the listed items by trash path and applies only the additions and removals, so the
		// selection and scroll position survive. Falls back to a full apply when grouping or a filter is active.
		private async Task RefreshDesktopTrashIncrementallyAsync()
		{
			if (isDisposed || WorkingDirectory != Constants.UserEnvironmentPaths.RecycleBinPath)
				return;

			var cts = _desktopRefreshDebounce;
			var token = cts?.Token ?? CancellationToken.None;

			var fresh = await BuildDesktopTrashItemsAsync(token);
			if (token.IsCancellationRequested)
				return;

			// Diff, backing state and displayed collection are updated together on the UI thread so a superseded
			// refresh can never leave them out of step.
			await dispatcherQueue.EnqueueOrInvokeAsync(async () =>
			{
				if (token.IsCancellationRequested)
					return;

				var freshPaths = fresh.Select(x => x.ItemPath).ToHashSet(StringComparer.Ordinal);
				var displayed = FilesAndFolders.ToList();
				var currentPaths = displayed.Select(x => x.ItemPath).ToHashSet(StringComparer.Ordinal);

				var removed = displayed.Where(x => !freshPaths.Contains(x.ItemPath)).ToList();
				var added = fresh.Where(x => !currentPaths.Contains(x.ItemPath)).ToList();
				if (removed.Count == 0 && added.Count == 0)
					return;

				foreach (var item in removed)
					filesAndFolders.Remove(item);
				filesAndFolders.AddRange(added);

				if (!string.IsNullOrEmpty(FilesAndFoldersFilter) || folderSettings.DirectoryGroupOption != GroupOption.None)
				{
					await OrderFilesAndFoldersAsync();
					await ApplyFilesAndFoldersChangesAsync();
					return;
				}

				var ordered = SortingHelper.OrderFileList(filesAndFolders.ToList(), folderSettings.DirectorySortOption, folderSettings.DirectorySortDirection,
					folderSettings.SortDirectoriesAlongsideFiles, folderSettings.SortFilesFirst).ToList();
				filesAndFolders = new ConcurrentCollection<ListedItem>(ordered);

				foreach (var item in removed)
					FilesAndFolders.Remove(item);

				// Ascending final positions, so each insert lands after everything that sorts before it
				foreach (var item in added.OrderBy(x => ordered.IndexOf(x)))
					FilesAndFolders.Insert(Math.Clamp(ordered.IndexOf(item), 0, FilesAndFolders.Count), item);

				UpdateEmptyTextType();
				UpdateNetworkAvailabilityInfoBar();
				DirectoryInfoUpdated?.Invoke(this, EventArgs.Empty);
			});
		}

		private async Task RefreshDesktopTrashAfterChangeAsync()
		{
			_desktopRefreshDebounce?.Cancel();
			var cts = _desktopRefreshDebounce = new CancellationTokenSource();

			try
			{
				await Task.Delay(300, cts.Token);
				await RefreshDesktopTrashIncrementallyAsync();
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not refresh the trash listing");
			}
		}

		// Trash changes are pushed by ITrashService.Watcher rather than by a folder watcher on trash:///
		private void WatchForDesktopTrashChanges()
		{
			if (isDisposed)
				return;

			CloseDesktopWatcher();

			try
			{
				var notifier = Ioc.Default.GetRequiredService<ITrashService>().Watcher;
				void OnChanged(object? s, EventArgs e) => _ = RefreshDesktopTrashAfterChangeAsync();

				notifier.ItemAdded += OnChanged;
				notifier.ItemDeleted += OnChanged;
				notifier.ItemChanged += OnChanged;
				notifier.ItemRenamed += OnChanged;
				notifier.RefreshRequested += OnChanged;
				notifier.StartWatcher();

				_desktopTrashUnsubscribe = () =>
				{
					notifier.ItemAdded -= OnChanged;
					notifier.ItemDeleted -= OnChanged;
					notifier.ItemChanged -= OnChanged;
					notifier.ItemRenamed -= OnChanged;
					notifier.RefreshRequested -= OnChanged;
				};
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not watch the trash");
			}
		}

		private ListedItem CreateDesktopListedItem(FileSystemEntryInfo entry)
			=> CreateDesktopListedItem(entry, Strings.File.GetLocalizedResource(), default);

		private ListedItem CreateDesktopListedItem(
			FileSystemEntryInfo entry,
			string defaultFileType,
			Dictionary<string, (string Ext, string ItemType)>.AlternateLookup<ReadOnlySpan<char>> extLookup)
		{
			var opacity = entry.IsHidden ? Constants.UI.DimItemOpacity : 1d;
			var modified = entry.LastWriteTimeUtc.ToLocalTime();
			var createdUtc = entry.CreationTimeUtc == default ? entry.LastWriteTimeUtc : entry.CreationTimeUtc;
			var created = createdUtc == entry.LastWriteTimeUtc ? modified : createdUtc.ToLocalTime();
			var accessed = entry.LastAccessTimeUtc == entry.LastWriteTimeUtc ? modified : entry.LastAccessTimeUtc.ToLocalTime();

			if (entry.IsDirectory)
			{
				var folder = NewDesktopItem();
				folder.PrimaryItemAttribute = StorageItemTypes.Folder;
				folder.ItemNameRaw = entry.Name;
				folder.ItemDateModifiedReal = modified;
				folder.ItemDateCreatedReal = created;
				folder.ItemType = folderTypeTextLocalized;
				folder.FileImage = null;
				folder.IsHiddenItem = entry.IsHidden;
				folder.Opacity = opacity;
				folder.LoadFileIcon = false;
				folder.ItemPath = entry.FullPath;
				folder.FileSize = null;
				folder.FileSizeBytes = 0;
				ApplyDesktopLinkInfo(folder, entry);
				return folder;
			}

			string itemType = defaultFileType;
			string? extension = null;
			if (entry.Name.Contains('.'))
			{
				var extSpan = Path.GetExtension(entry.Name.AsSpan());
				if (extLookup.Dictionary is not null)
				{
					if (!extLookup.TryGetValue(extSpan, out var cached))
					{
						var ext = extSpan.ToString();
						var localizedType = FileTypesHelper.GetLocalizedTypeName(ext);
						var resolvedType = !string.IsNullOrEmpty(localizedType) ? localizedType : ext.Trim('.') + " " + defaultFileType;
						cached = (ext, resolvedType);
						extLookup[extSpan] = cached;
					}

					extension = cached.Ext;
					itemType = cached.ItemType;
				}
				else
				{
					extension = extSpan.ToString();
					var localizedType = FileTypesHelper.GetLocalizedTypeName(extension);
					itemType = !string.IsNullOrEmpty(localizedType) ? localizedType : extension.Trim('.') + " " + defaultFileType;
				}
			}

			var item = NewDesktopItem();
			item.PrimaryItemAttribute = StorageItemTypes.File;
			item.FileExtension = extension;
			item.IsHiddenItem = entry.IsHidden;
			item.Opacity = opacity;
			item.FileImage = null;
			item.LoadFileIcon = false;
			item.ItemNameRaw = entry.Name;
			item.ItemDateModifiedReal = modified;
			item.ItemDateAccessedReal = accessed;
			item.ItemDateCreatedReal = created;
			item.ItemType = itemType;
			item.ItemPath = entry.FullPath;
			item.FileSize = entry.Length.ToSizeString();
			item.FileSizeBytes = entry.Length;
			ApplyDesktopLinkInfo(item, entry);

			// Display only: the name comes from the strictly parsed entry; opening goes through the launcher confirmation
			if (!entry.IsBrokenSymlink && DesktopEntryDisplay.IsDesktopFile(entry.Name) &&
				DesktopEntryDisplay.TryRead(entry.FullPath, CultureInfo.CurrentUICulture) is { } desktop)
			{
				item.DisplayNameOverride = desktop.Name;
				item.ItemType = Strings.Application.GetLocalizedResource();
			}

			return item;
		}

		// Symlinks stay plain files/folders (so sorting and opening behave as for their targets) and carry the raw target
		private static void ApplyLinkInfoCore(ListedItem item, string? linkTarget, bool broken)
		{
			item.SymLinkTarget = linkTarget;
			item.IsBrokenSymLink = broken;
			if (broken)
				item.ItemType = Strings.DesktopBrokenLink.GetLocalizedResource();
		}

		private static void ApplyDesktopLinkInfo(ListedItem item, FileSystemEntryInfo entry)
		{
			if (entry.IsSymlink)
				ApplyLinkInfoCore(item, entry.LinkTarget ?? string.Empty, entry.IsBrokenSymlink);
		}

		private void WatchForDesktopFolderChanges(string path)
		{
			if (isDisposed)
				return;

			CloseDesktopWatcher();

			try
			{
				var folders = Ioc.Default.GetRequiredService<IUserSettingsService>().FoldersSettingsService;
				var watcherInstance = Ioc.Default.GetRequiredService<IFolderWatcherFactory>().Create(path, new FolderWatcherOptions
				{
					Debounce = TimeSpan.FromMilliseconds(50),
					IncludeHidden = folders.ShowHiddenItems || folders.ShowDotFiles,
				});

				var folder = path.Length > 1 ? path.TrimEnd(Path.DirectorySeparatorChar) : path;

				void OnPath(object? s, FolderChangeEventArgs e)
				{
					if (string.Equals(e.FullPath, folder, StringComparison.Ordinal))
						_desktopChangeBatch.RequestFullRefresh();
					else
						_desktopChangeBatch.Add(e.FullPath);

					ScheduleDesktopChanges(folder);
				}

				watcherInstance.Created += OnPath;
				watcherInstance.Deleted += OnPath;
				watcherInstance.Changed += OnPath;
				watcherInstance.Renamed += (_, e) =>
				{
					_desktopChangeBatch.AddRename(e.OldFullPath, e.FullPath);
					ScheduleDesktopChanges(folder);
				};
				watcherInstance.RescanRequired += (_, _) =>
				{
					_desktopChangeBatch.RequestFullRefresh();
					ScheduleDesktopChanges(folder);
				};
				watcherInstance.Start();

				_desktopWatcher = watcherInstance;
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not watch {Path}", path);
			}
		}

		// Used by the trash, whose changes always reload the whole listing
		private async Task RefreshAfterDesktopChangeAsync()
		{
			_desktopRefreshDebounce?.Cancel();
			var cts = _desktopRefreshDebounce = new CancellationTokenSource();

			try
			{
				await Task.Delay(300, cts.Token);
				await dispatcherQueue.EnqueueOrInvokeAsync(() => RefreshItems(null));
			}
			catch (OperationCanceledException)
			{
			}
		}

		// The first event of a burst opens a short window; everything arriving inside it is applied together
		private void ScheduleDesktopChanges(string folder)
		{
			if (Interlocked.Exchange(ref _desktopChangePending, 1) == 1)
				return;

			var cts = new CancellationTokenSource();
			Interlocked.Exchange(ref _desktopChangeCts, cts)?.Cancel();

			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(150, cts.Token);
					Interlocked.Exchange(ref _desktopChangePending, 0);
					await ApplyDesktopChangesAsync(folder, cts.Token);
				}
				catch (OperationCanceledException)
				{
				}
				catch (Exception ex)
				{
					App.Logger.LogWarning(ex, "Could not apply the changes of {Path}", folder);
					await dispatcherQueue.EnqueueOrInvokeAsync(() => RefreshItems(null));
				}
			});
		}

		/// <summary>
		/// Brings <see cref="FilesAndFolders"/> to <paramref name="desired"/> with individual remove and insert notifications when only
		/// a few items differ and the rest keep their order. Returns false when the caller must rebuild the list instead.
		/// Folder-open flushes raise <paramref name="maxChanges"/> so a sorted batch is published through per-item inserts.
		/// </summary>
		private bool TryApplyIncrementalDisplayChanges(List<ListedItem> desired, int maxChanges = MaxIncrementalChanges)
		{
			if (folderSettings.DirectoryGroupOption != GroupOption.None || FilesAndFolders.Count == 0)
				return false;

			if (Math.Abs(desired.Count - FilesAndFolders.Count) > maxChanges)
				return false;

			var current = FilesAndFolders.ToList();
			var currentSet = new HashSet<ListedItem>(current);
			var desiredSet = new HashSet<ListedItem>(desired);
			var removed = current.Where(i => !desiredSet.Contains(i)).ToList();
			var added = desired.Count(i => !currentSet.Contains(i));
			if (removed.Count + added > maxChanges)
				return false;

			// Items present on both sides must already be in the same relative order (no sort change)
			if (!current.Where(desiredSet.Contains).SequenceEqual(desired.Where(currentSet.Contains)))
				return false;

			foreach (var item in removed)
				FilesAndFolders.Remove(item);

			for (var i = 0; i < desired.Count; i++)
			{
				if (!currentSet.Contains(desired[i]))
					FilesAndFolders.Insert(i, desired[i]);
			}

			return true;
		}

		/// <summary>
		/// Applies a burst of watcher events as add, remove, rename and update operations on the existing items. Falls back to a
		/// full reload when events were lost or the burst was too large.
		/// </summary>
		private async Task ApplyDesktopChangesAsync(string folder, CancellationToken cancellationToken)
		{
			var snapshot = _desktopChangeBatch.Drain();
			if (cancellationToken.IsCancellationRequested || isDisposed)
				return;

			if (snapshot.FullRefresh)
			{
				await dispatcherQueue.EnqueueOrInvokeAsync(() => RefreshItems(null));
				return;
			}

			// Only direct children of the folder belong to this listing
			var paths = snapshot.Paths.Where(p => string.Equals(Path.GetDirectoryName(p), folder, StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
			var folders = Ioc.Default.GetRequiredService<IUserSettingsService>().FoldersSettingsService;
			var includeHidden = folders.ShowHiddenItems || folders.ShowDotFiles;

			var entries = new Dictionary<string, FileSystemEntryInfo>(StringComparer.Ordinal);
			foreach (var path in paths)
			{
				if (FileSystemEntryReader.TryRead(path) is { } entry && (includeHidden || !entry.IsHidden))
					entries[path] = entry;
			}

			var items = filesAndFolders.ToList().Where(i => i.ItemPath is not null).GroupBy(i => i.ItemPath!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
			var ops = FolderChangeReconciler.Plan(
				new FolderChangeSnapshot(false, paths, snapshot.Renames.Where(r => paths.Contains(r.Key) && paths.Contains(r.Value)).ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal)),
				items.ContainsKey,
				entries.ContainsKey);

			if (ops.Count == 0)
				return;

			var iconCache = Ioc.Default.GetRequiredService<IIconCacheService>();
			var iconSize = GetPreloadIconSize();
			var added = new List<ListedItem>();
			var removedAny = false;

			try
			{
				await enumFolderSemaphore.WaitAsync(semaphoreCTS.Token);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				foreach (var op in ops)
				{
					if (cancellationToken.IsCancellationRequested)
						return;

					switch (op.Kind)
					{
						case FolderChangeKind.Remove:
							if (items.TryGetValue(op.Path, out var gone) && filesAndFolders.Remove(gone))
								removedAny = true;
							break;

						case FolderChangeKind.Rename:
							var renamed = items[op.Path];
							var target = entries[op.NewPath!];
							if (CanRenameDesktopItemInPlace(renamed, target))
							{
								await dispatcherQueue.EnqueueOrInvokeAsync(() =>
								{
									renamed.ItemPath = target.FullPath;
									renamed.ItemNameRaw = target.Name;
									if (renamed.PrimaryItemAttribute == StorageItemTypes.File)
										renamed.FileExtension = Path.GetExtension(target.Name);
									renamed.IsHiddenItem = target.IsHidden;
								});
							}
							else
							{
								filesAndFolders.Remove(renamed);
								removedAny = true;
								if (await TryCreateDesktopItemAsync(target, iconCache, iconSize) is { } recreated)
									added.Add(recreated);
							}
							break;

						case FolderChangeKind.Update:
							var existing = items[op.Path];
							var fresh = entries[op.Path];
							if (IsSameDesktopItemKind(existing, fresh))
							{
								await dispatcherQueue.EnqueueOrInvokeAsync(() =>
								{
									existing.ItemDateModifiedReal = fresh.LastWriteTimeUtc.ToLocalTime();
									existing.ItemDateAccessedReal = fresh.LastAccessTimeUtc.ToLocalTime();
									if (!fresh.IsDirectory)
									{
										existing.FileSizeBytes = fresh.Length;
										existing.FileSize = fresh.Length.ToSizeString();
									}

									// Watcher-updated dates can change a realized row's relative label while
									// the date-display timer is stopped; the shell page reschedules on this
									DateDisplayItemsUpdated?.Invoke(this, [existing]);
								});

								if (!fresh.IsDirectory)
									_ = LoadThumbnailAsync(existing, addFilesCTS.Token, scheduleTimerRetry: false).ContinueWith(static _ => { }, TaskScheduler.Default);
							}
							else
							{
								filesAndFolders.Remove(existing);
								removedAny = true;
								if (await TryCreateDesktopItemAsync(fresh, iconCache, iconSize) is { } replaced)
									added.Add(replaced);
							}
							break;

						case FolderChangeKind.Add:
							if (await TryCreateDesktopItemAsync(entries[op.Path], iconCache, iconSize) is { } created)
								added.Add(created);
							break;
					}
				}

				if (added.Count > 0)
					filesAndFolders.AddRange(added);
			}
			finally
			{
				enumFolderSemaphore.Release();
			}

			if (added.Count > 0 || removedAny)
			{
				await OrderFilesAndFoldersAsync();
				await ApplyFilesAndFoldersChangesAsync();

				if (added.Count == 1)
					await RequestSelectionAsync(added);
			}
		}

		private async Task<ListedItem?> TryCreateDesktopItemAsync(FileSystemEntryInfo entry, IIconCacheService iconCache, uint iconSize)
		{
			try
			{
				var item = CreateDesktopListedItem(entry);
				try { item.PreloadedIconData = await iconCache.GetIconAsync(item.ItemPath, item.FileExtension, entry.IsDirectory, iconSize); } catch (Exception ex) { App.Logger.LogWarning(ex, "Could not load icon for {Path}", item.ItemPath); }
				return item;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return null;
			}
		}

		// A rename keeps the item (and its position) only when nothing derived from the name changes
		private static bool CanRenameDesktopItemInPlace(ListedItem item, FileSystemEntryInfo target)
			=> IsSameDesktopItemKind(item, target) &&
				string.Equals(Path.GetExtension(item.ItemPath), Path.GetExtension(target.Name), StringComparison.OrdinalIgnoreCase) &&
				item.IsHiddenItem == target.IsHidden;

		private static bool IsSameDesktopItemKind(ListedItem item, FileSystemEntryInfo entry)
			=> item.IsFolder == entry.IsDirectory &&
				item.IsBrokenSymLink == entry.IsBrokenSymlink &&
				item.SymLinkTarget == (entry.IsSymlink ? entry.LinkTarget ?? string.Empty : null) &&
				item.DisplayNameOverride is null;

		// Raises GitDirectoryUpdated when the repository metadata changes (commit, checkout, stage, fetch) so the status columns refresh
		private void WatchForDesktopRepositoryChanges()
		{
			if (isDisposed || string.IsNullOrEmpty(GitDirectory))
				return;

			DisposeDesktopRepositoryWatchers();

			// .git may be a gitfile (linked worktree, submodule); HEAD and the index live in the git dir, refs in the common dir
			if (Files.Platform.Posix.Search.GitDirectoryResolver.Resolve(GitDirectory) is not var (gitDir, commonDir))
				return;

			try
			{
				var factory = Ioc.Default.GetRequiredService<IFolderWatcherFactory>();

				// HEAD/index/packed-refs live directly in the git and common dirs; branch tips and their reflogs are nested in
				// refs/** and logs/**. objects/ is deliberately not watched.
				var targets = new List<(string Path, bool Recursive)>
				{
					(gitDir, false),
					(Path.Combine(gitDir, "logs"), true),
					(commonDir, false),
					(Path.Combine(commonDir, "refs"), true),
					(Path.Combine(commonDir, "logs"), true),
				};

				void OnChanged(string root, FolderChangeEventArgs e)
				{
					// Lock files appear and vanish around every Git write; the final rename is what matters. The objects filter is
					// relative to the watched folder so a repository that lives under a folder named "objects" still works.
					var relative = Path.GetRelativePath(root, e.FullPath).Replace('\\', '/');
					if (e.Name.EndsWith(".lock", StringComparison.Ordinal) || relative.StartsWith("objects/", StringComparison.Ordinal) || relative.Contains("/objects/", StringComparison.Ordinal))
						return;

					ScheduleDesktopGitRefresh();
				}

				foreach (var (path, recursive) in targets.DistinctBy(t => t.Path))
				{
					if (!Directory.Exists(path))
						continue;

					var watcherInstance = factory.Create(path, new FolderWatcherOptions { IncludeSubdirectories = recursive, Debounce = TimeSpan.FromMilliseconds(200) });
					var root = path;
					watcherInstance.Created += (_, e) => OnChanged(root, e);
					watcherInstance.Deleted += (_, e) => OnChanged(root, e);
					watcherInstance.Changed += (_, e) => OnChanged(root, e);
					watcherInstance.Renamed += (_, e) => OnChanged(root, e);
					watcherInstance.Start();
					_desktopRepositoryWatchers.Add(watcherInstance);
				}
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not watch the repository metadata of {Path}", GitDirectory);
			}
		}

		// Several watchers fire for one Git command; coalesce them into one reload
		private void ScheduleDesktopGitRefresh()
		{
			var cts = new CancellationTokenSource();
			Interlocked.Exchange(ref _desktopGitDebounce, cts)?.Cancel();

			_ = Task.Delay(TimeSpan.FromMilliseconds(400), cts.Token).ContinueWith(
				_ => dispatcherQueue.EnqueueOrInvokeAsync(async () =>
				{
					await ReloadDesktopGitPropertiesAsync();
					GitDirectoryUpdated?.Invoke(null, null!);
				}),
				cts.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
		}

		// The Git columns are loaded once per item; after the repository changed they are stale, so reset the flags and reload
		private async Task ReloadDesktopGitPropertiesAsync()
		{
			if (isDisposed || !IsValidGitDirectory)
				return;

			var items = filesAndFolders.OfType<GitItem>().ToList();
			foreach (var item in items)
				item.ResetGitProperties();

			try
			{
				// The first screens reload now; the rest reload when scrolled into view because ItemPropertiesInitialized was reset
				foreach (var item in items.Take(300))
				{
					item.ItemPropertiesInitialized = true;
					await LoadGitPropertiesAsync(item);
				}
			}
			catch (Exception ex) when (ex is not OutOfMemoryException)
			{
				App.Logger.LogWarning(ex, "Could not reload the Git columns of {Path}", GitDirectory);
			}
		}

		private void DisposeDesktopRepositoryWatchers()
		{
			foreach (var w in _desktopRepositoryWatchers)
				w.Dispose();
			_desktopRepositoryWatchers.Clear();
		}

		private void CloseDesktopWatcher()
		{
			DisposeDesktopRepositoryWatchers();
			Interlocked.Exchange(ref _desktopGitDebounce, null)?.Cancel();
			_desktopRefreshDebounce?.Cancel();
			Interlocked.Exchange(ref _desktopChangeCts, null)?.Cancel();
			Interlocked.Exchange(ref _desktopChangePending, 0);
			_desktopChangeBatch.Drain();
			_desktopWatcher?.Dispose();
			_desktopWatcher = null;
			Interlocked.Exchange(ref _desktopTrashUnsubscribe, null)?.Invoke();
		}
	}
}
