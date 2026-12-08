// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using System.Collections.Specialized;
using System.IO;

namespace Files.App.Data.Models
{
	public sealed class PinnedFoldersManager
	{
		private IUserSettingsService userSettingsService { get; } = Ioc.Default.GetRequiredService<IUserSettingsService>();
		private IQuickAccessService QuickAccessService { get; } = Ioc.Default.GetRequiredService<IQuickAccessService>();

		public EventHandler<NotifyCollectionChangedEventArgs>? DataChanged;

		private readonly SemaphoreSlim addSyncSemaphore = new(1, 1);

		public List<string> PinnedFolders { get; set; } = [];

		public readonly List<INavigationControlItem> _PinnedFolderItems = [];

		[JsonIgnore]
		public IReadOnlyList<INavigationControlItem> PinnedFolderItems
		{
			get
			{
				lock (_PinnedFolderItems)
					return _PinnedFolderItems.ToList().AsReadOnly();
			}
		}

		/// <summary>
		/// Updates items with the pinned items from the explorer sidebar
		/// </summary>
		public async Task UpdateItemsWithExplorerAsync()
		{
			await addSyncSemaphore.WaitAsync();

			try
			{
				var formerPinnedFolders = PinnedFolders.ToList();

				PinnedFolders = (await QuickAccessService.GetPinnedFoldersAsync())
					.Where(link => (bool?)link.Properties["System.Home.IsPinned"] ?? false)
					.Select(link => link.FilePath!).ToList();

				if (formerPinnedFolders.SequenceEqual(PinnedFolders))
					return;

				RemoveStaleSidebarItems();
				await AddAllItemsToSidebarAsync();
			}
			finally
			{
				addSyncSemaphore.Release();
			}
		}

		/// <summary>
		/// Returns the index of the location item in the navigation sidebar
		/// </summary>
		/// <param name="locationItem">The location item</param>
		/// <returns>Index of the item</returns>
		public int IndexOfItem(INavigationControlItem locationItem)
		{
			lock (_PinnedFolderItems)
			{
				return _PinnedFolderItems.FindIndex(x => x.Path == locationItem.Path);
			}
		}

		public async Task<LocationItem> CreateLocationItemFromPathAsync(string path)
		{
			var isLibrary = LibraryManager.IsLibraryPath(path);
			var libraryDisplayName = isLibrary ? GetLibraryDisplayName(path) : null;

			var item = await FilesystemTasks.WrapNullable(() => DriveHelpers.GetRootFromPathAsync(path));
			var res = await FilesystemTasks.WrapNullable(() => StorageFileExtensions.DangerousGetFolderFromPathAsync(path, item));
			LocationItem locationItem;

			if (string.Equals(path, Constants.UserEnvironmentPaths.RecycleBinPath, StringComparison.OrdinalIgnoreCase))
				locationItem = LocationItem.Create<RecycleBinLocationItem>();
			else
			{
				locationItem = LocationItem.Create<LocationItem>();

				if (path.Equals(Constants.UserEnvironmentPaths.MyComputerPath, StringComparison.OrdinalIgnoreCase))
					locationItem.Text = Strings.ThisPC.GetLocalizedResource();
				else if (path.Equals(Constants.UserEnvironmentPaths.NetworkFolderPath, StringComparison.OrdinalIgnoreCase))
					locationItem.Text = Strings.Network.GetLocalizedResource();
			}

			locationItem.Path = path;
			locationItem.Section = SectionType.Pinned;
			locationItem.MenuOptions = new ContextMenuOptions
			{
				IsLocationItem = true,
				ShowProperties = true,
				ShowUnpinItem = true,
				ShowShellItems = true,
				ShowEmptyRecycleBin = string.Equals(path, Constants.UserEnvironmentPaths.RecycleBinPath, StringComparison.OrdinalIgnoreCase)
			};
			locationItem.IsDefaultLocation = false;
			locationItem.Text = libraryDisplayName ?? Constants.UserEnvironmentPaths.GetSpecialDisplayName(path) ?? res?.Result?.DisplayName ?? Path.GetFileName(path.TrimEnd('\\'));

			if (locationItem is RecycleBinLocationItem)
			{
				locationItem.Text = Strings.RecycleBin.GetLocalizedResource();
				locationItem.IsInvalid = false;
				_ = LoadRecycleBinIconAsync(locationItem);
				return locationItem;
			}

			// Load icons fire-and-forget so the section renders immediately; Icon is observable and swaps in when ready.
			if (isLibrary)
			{
				// Load from the .library-ms directly (isFolder: false) since the path was resolved to a destination folder.
				locationItem.IsInvalid = false;
				_ = LoadIconForLocationItemAsync(locationItem, path, isFolder: false);
			}
			else if (res)
			{
				locationItem.IsInvalid = false;
				if (res!.Result is { } folder)
					_ = LoadIconForLocationItemAsync(locationItem, folder.Path);
			}
			else
			{
				locationItem.IsInvalid = true;
				Debug.WriteLine($"Pinned item was invalid {res?.ErrorCode}, item: {path}");
				_ = LoadDefaultIconForLocationItemAsync(locationItem);
			}

			return locationItem;
		}

		private static string? GetLibraryDisplayName(string libraryPath)
		{
			// Windows libraries (.library-ms) don't exist on Linux
			return null;
		}

#if DESKTOP_MACOS
		private volatile bool isWindowActive = true;

		public PinnedFoldersManager()
		{
			// Changed is also raised for a switch between light and dark, so SetAccent says whether the colour is new
			var appearance = Ioc.Default.GetRequiredService<Files.Platform.Abstractions.Appearance.ISystemAppearanceService>();
			appearance.Changed += (_, _) =>
			{
				if (Files.Platform.MacOS.MacOSSidebarIcons.SetAccent(appearance.Current.Accent))
					_ = RedrawForNewAccentAsync();
			};
		}

		// Only the icons of the active window carry the accent colour. An inactive window gets the new colour
		// when it becomes active, because that redraws its icons anyway.
		private async Task RedrawForNewAccentAsync()
		{
			foreach (var item in PinnedFolderItems)
			{
				if (!isWindowActive)
					return;

				if (item is LocationItem { Path: { Length: > 0 } path, IconRenderedForActiveWindow: not null } locationItem)
					await RedrawItemIconAsync(locationItem, path, active: true);
			}
		}

		/// <summary>
		/// Redraws Finder's sidebar icons of the pinned folders for an active or an inactive window: accent
		/// coloured in the active one, grey otherwise. Other icons are left alone.
		/// </summary>
		public async Task SetWindowActiveAsync(bool active)
		{
			if (isWindowActive == active)
				return;
			isWindowActive = active;

			try
			{
				foreach (var item in PinnedFolderItems)
				{
					if (item is not LocationItem { Path: { Length: > 0 } path } locationItem)
						continue;

					// The window changed again while this pass ran: the newer pass draws the icons
					if (isWindowActive != active)
						return;

					await RedrawItemIconAsync(locationItem, path, active);
				}
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Error redrawing the pinned folder icons");
			}
		}

		/// <summary>
		/// Renders the Finder sidebar icon of one pinned folder for the given window state and assigns it when
		/// the window is still in that state and no newer load or redraw superseded this one. When the window
		/// changed while the bitmap decoded, schedules another redraw in the tint that is current now, so an
		/// item that is not in PinnedFolderItems yet is not left in the other state's tint. Does nothing when
		/// the path has no Finder sidebar icon.
		/// </summary>
		private async Task RedrawItemIconAsync(LocationItem locationItem, string path, bool active)
		{
			try
			{
				var data = await Task.Run(() => Files.Platform.MacOS.MacOSSidebarIcons.Render(path, Files.Platform.MacOS.MacOSSidebarAppearance.IconPixelSize, active));
				if (data is null)
					return;

				await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(async () =>
				{
					// Claim the next generation, then decode: whatever assigns an icon to this item on the UI
					// thread while the decode awaits bumps the generation too, so the stale assignment is dropped.
					int generation = ++locationItem.FinderIconGeneration;
					var bitmapImage = await data.ToBitmapAsync();

					if (generation != locationItem.FinderIconGeneration)
						return;

					if (isWindowActive != active)
					{
						// The window changed while this bitmap decoded: the item may not be in PinnedFolderItems
						// yet for SetWindowActiveAsync to redraw it, so redraw it here in the current tint.
						await RedrawItemIconAsync(locationItem, path, isWindowActive);
						return;
					}

					locationItem.IconData = data;
					locationItem.Icon = bitmapImage;
					locationItem.IconRenderedForActiveWindow = active;
				});
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, $"Error redrawing the icon for {path}");
			}
		}
#endif

		private async Task LoadIconForLocationItemAsync(LocationItem locationItem, string path, bool isFolder = true)
		{
			try
			{
				byte[]? result = null;
#if DESKTOP_MACOS
				// Use Finder's sidebar icons for the well-known folders (Desktop, Downloads, Applications, ...).
				// Off the caller's thread: the first call spawns `defaults` and every call tints with Skia.
				// The tint the icon is rendered for is checked again when it is assigned: the item is not in
				// PinnedFolderItems yet for SetWindowActiveAsync to redraw it when the window changes meanwhile.
				bool isFinderIcon = false;
				bool windowActive = isWindowActive;
				result = await Task.Run(() => Files.Platform.MacOS.MacOSSidebarIcons.Render(path, Files.Platform.MacOS.MacOSSidebarAppearance.IconPixelSize, windowActive));
				isFinderIcon = result is not null;
#endif
				result ??= await FileThumbnailHelper.GetIconAsync(
					path,
					Constants.ShellIconSizes.Small,
					isFolder,
					IconOptions.ReturnIconOnly | IconOptions.SkipSizeSnapping);

				// Assign Icon on the UI thread: it raises PropertyChanged, which builds a XAML IconElement in a realized SidebarItem.
				// IconData is assigned here too, together with Icon: this load runs concurrently with the
				// SetWindowActiveAsync redraws, which store the other tint's bytes in IconData, so decoding the
				// field here could decode those bytes instead of the ones this load rendered.
				await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(async () =>
				{
#if DESKTOP_MACOS
					if (isFinderIcon)
					{
						// Claim the next generation, then decode the bytes this load rendered: whatever assigns
						// an icon to this item on the UI thread while the decode awaits bumps the generation too,
						// so a redraw that landed in the meantime is not overwritten here.
						int generation = ++locationItem.FinderIconGeneration;
						var bitmapImage = await result.ToBitmapAsync();

						if (generation != locationItem.FinderIconGeneration)
							return;

						if (windowActive != isWindowActive)
						{
							// The window changed while this icon loaded, before the item was added to the sidebar
							// for SetWindowActiveAsync to redraw it: draw the icon in the tint that is current now.
							await RedrawItemIconAsync(locationItem, path, isWindowActive);
							return;
						}

						locationItem.IconData = result;
						if (bitmapImage is not null)
							locationItem.Icon = bitmapImage;
						locationItem.IconRenderedForActiveWindow = windowActive;
						return;
					}
#endif
					var thumbnailImage = await result.ToBitmapAsync();
					locationItem.IconData = result;
					if (thumbnailImage is not null)
						locationItem.Icon = thumbnailImage;
				});
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, $"Error loading icon for {path}");
			}
		}

		private async Task LoadRecycleBinIconAsync(LocationItem locationItem)
		{
			try
			{
				var icon = await DriveHelpers.GetDriveIconAsync(null, Constants.ShellIconSizes.Small);
				icon ??= UIHelpers.GetSidebarIconResourceInfo(Constants.ImageRes.RecycleBin)?.IconData;

				await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(async () =>
				{
					var bitmapImage = await icon.ToBitmapAsync();
					if (bitmapImage is not null)
						locationItem.Icon = bitmapImage;
				});
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Error loading the recycle bin icon");
			}
		}

		private async Task LoadDefaultIconForLocationItemAsync(LocationItem locationItem)
		{
			try
			{
				await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(async () =>
				{
					var defaultIcon = await UIHelpers.GetSidebarIconResource(Constants.ImageRes.Folder);
					locationItem.Icon = defaultIcon;
				});
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Error loading default icon: {ex.Message}");
			}
		}

		/// <summary>
		/// Adds the item (from a path) to the navigation sidebar
		/// </summary>
		/// <param name="path">The path which to save</param>
		/// <returns>Task</returns>
		public async Task AddItemToSidebarAsync(string path)
		{
			var locationItem = await CreateLocationItemFromPathAsync(path);

			AddLocationItemToSidebar(locationItem);
		}

		/// <summary>
		/// Adds the location item to the navigation sidebar
		/// </summary>
		/// <param name="locationItem">The location item which to save</param>
		private void AddLocationItemToSidebar(LocationItem locationItem)
		{
			int insertIndex = -1;
			lock (_PinnedFolderItems)
			{
				if (_PinnedFolderItems.Any(x => x.Path == locationItem.Path))
					return;

				var lastItem = _PinnedFolderItems.LastOrDefault(x => x.ItemType is NavigationControlItemType.Location);
				insertIndex = lastItem is not null ? _PinnedFolderItems.IndexOf(lastItem) + 1 : 0;
				_PinnedFolderItems.Insert(insertIndex, locationItem);
			}

			DataChanged?.Invoke(SectionType.Pinned, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, locationItem, insertIndex));

#if DESKTOP_MACOS
			// Same check as in AddAllItemsToSidebarAsync: the icon of the just added item may have loaded in
			// the other state's tint while the item was not in PinnedFolderItems yet.
			_ = MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(() =>
			{
				if (locationItem.IconRenderedForActiveWindow is { } renderedActive && renderedActive != isWindowActive
					&& locationItem.Path is { Length: > 0 } path)
					_ = RedrawItemIconAsync(locationItem, path, isWindowActive);
			});
#endif
		}

		/// <summary>
		/// Adds all items to the navigation sidebar
		/// </summary>
		public async Task AddAllItemsToSidebarAsync()
		{
			if (!userSettingsService.GeneralSettingsService.ShowPinnedSection)
				return;

			// Build items concurrently to avoid serializing N shell round-trips on the startup path.
			var locationItems = await Task.WhenAll(PinnedFolders.Select(p => CreateLocationItemFromPathAsync(p)));

			lock (_PinnedFolderItems)
			{
				foreach (var locationItem in locationItems)
				{
					if (_PinnedFolderItems.Any(x => x.Path == locationItem.Path))
						continue;

					var lastItem = _PinnedFolderItems.LastOrDefault(x => x.ItemType is NavigationControlItemType.Location);
					var insertIndex = lastItem is not null ? _PinnedFolderItems.IndexOf(lastItem) + 1 : 0;
					_PinnedFolderItems.Insert(insertIndex, locationItem);
				}
			}

			// One ordered Reset instead of per-item Add events, which can interleave on the dispatcher and land out of order.
			DataChanged?.Invoke(SectionType.Pinned, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));

#if DESKTOP_MACOS
			// An item whose icon loaded while the window focus changed can still show the other state's tint:
			// it was not in PinnedFolderItems for SetWindowActiveAsync to redraw it in time. The tint the icon
			// was rendered for is recorded on the item, so redraw the items whose tint is not the one that is
			// current now. Runs on the UI thread like the icon assignments.
			await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(() =>
			{
				foreach (var locationItem in locationItems)
				{
					if (locationItem.IconRenderedForActiveWindow is { } renderedActive && renderedActive != isWindowActive
						&& locationItem.Path is { Length: > 0 } path)
						_ = RedrawItemIconAsync(locationItem, path, isWindowActive);
				}
			});
#endif
		}

		/// <summary>
		/// Removes stale items in the navigation sidebar
		/// </summary>
		public void RemoveStaleSidebarItems()
		{
			// Remove unpinned items from PinnedFolderItems
			foreach (var childItem in PinnedFolderItems)
			{
				if (childItem is LocationItem item && !item.IsDefaultLocation && !Enumerable.Contains<string?>(PinnedFolders, item.Path))
				{
					lock (_PinnedFolderItems)
					{
						_PinnedFolderItems.Remove(item);
					}
					DataChanged?.Invoke(SectionType.Pinned, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, item));
				}
			}

			// Remove unpinned items from sidebar
			DataChanged?.Invoke(SectionType.Pinned, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
		}

		public async void LoadAsync(object? sender, FileSystemEventArgs e)
		{
			await LoadAsync();
			App.QuickAccessManager.UpdateQuickAccessWidget?.Invoke(null, new ModifyQuickAccessEventArgs((await QuickAccessService.GetPinnedFoldersAsync()).ToArray(), true)
			{
				Reset = true
			});
		}

		public async Task LoadAsync()
		{
			await UpdateItemsWithExplorerAsync();
		}
	}
}
