// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Abstractions.Recent;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using System.Collections.Specialized;
using System.IO;
using Windows.Foundation.Metadata;

namespace Files.App.ViewModels.UserControls.Widgets
{
	/// <summary>
	/// Represents view model of <see cref="RecentFilesWidget"/>.
	/// </summary>
	public sealed partial class RecentFilesWidgetViewModel : BaseWidgetViewModel, IWidgetViewModel
	{
		// Fields

		private readonly SemaphoreSlim _refreshRecentFilesSemaphore;
		private CancellationTokenSource _refreshRecentFilesCTS;
		private Task? _inFlightRefresh;

		// Properties

		public ObservableCollection<RecentItem> Items { get; } = [];

		public string WidgetName => nameof(RecentFilesWidget);
		public string AutomationProperties => Strings.RecentFiles.GetLocalizedResource();
		public string WidgetHeader => Strings.RecentFiles.GetLocalizedResource();
		public bool IsWidgetSettingEnabled => UserSettingsService.GeneralSettingsService.ShowRecentFilesWidget;
		public bool ShowMenuFlyout => false;
		public MenuFlyoutItem? MenuFlyoutItem => null;

		private bool _IsEmptyRecentFilesTextVisible;
		public bool IsEmptyRecentFilesTextVisible
		{
			get => _IsEmptyRecentFilesTextVisible;
			set => SetProperty(ref _IsEmptyRecentFilesTextVisible, value);
		}

		private bool _IsRecentFilesDisabledInWindows;
		public bool IsRecentFilesDisabledInWindows
		{
			get => _IsRecentFilesDisabledInWindows;
			set
			{
				if (SetProperty(ref _IsRecentFilesDisabledInWindows, value))
					IsRecentFilesListVisible = !value;
			}
		}

		// The list is hidden while the privacy switch keeps recent files off; the warning InfoBar alone describes that state.
		private bool _IsRecentFilesListVisible = true;
		public bool IsRecentFilesListVisible
		{
			get => _IsRecentFilesListVisible;
			private set => SetProperty(ref _IsRecentFilesListVisible, value);
		}

		// Constructor

		public RecentFilesWidgetViewModel()
		{
			_refreshRecentFilesSemaphore = new SemaphoreSlim(1, 1);
			_refreshRecentFilesCTS = new CancellationTokenSource();

			// recent files could have changed while widget wasn't loaded
			_ = RefreshWidgetAsync();

			WindowsRecentItemsService.RecentFilesChanged += Manager_RecentFilesChanged;

			RemoveRecentItemCommand = new AsyncRelayCommand<RecentItem>(ExecuteRemoveRecentItemCommand);
			ClearAllItemsCommand = new AsyncRelayCommand(ExecuteClearRecentItemsCommand);
			OpenFileLocationCommand = new RelayCommand<RecentItem>(ExecuteOpenFileLocationCommand);
			OpenPropertiesCommand = new RelayCommand<RecentItem>(ExecuteOpenPropertiesCommand);
		}

		// Methods

		public Task RefreshWidgetAsync()
		{
			if (_inFlightRefresh is { IsCompleted: false } existing)
				return existing;

			var task = RefreshWidgetCoreAsync();
			_inFlightRefresh = task;
			return task;
		}

		private async Task RefreshWidgetCoreAsync()
		{
			// Off the UI thread: the session preference is read with a bounded gsettings call (once per process)
			IsRecentFilesDisabledInWindows = !await Task.Run(CheckIsRecentItemsEnabled);

			// While the privacy switch is off, the store is not read into the widget either
			if (IsRecentFilesListVisible)
				await WindowsRecentItemsService.UpdateRecentFilesAsync();
		}


		public override List<ContextMenuFlyoutItemViewModel> GetItemMenuItems(WidgetCardItem item, bool isPinned, bool isFolder = false)
		{
			return new List<ContextMenuFlyoutItemViewModel>()
			{
				new ContextMenuFlyoutItemViewModelBuilder(CommandManager.CopyItemFromHome)
				{
					IsPrimary = true,
					IsVisible = CommandManager.CopyItemFromHome.IsExecutable
				}.Build(),
				new()
				{
					Text = Strings.Properties.GetLocalizedResource(),
					ThemedIconModel = new() { ThemedIconStyle = "App.ThemedIcons.Properties" },
					Command = OpenPropertiesCommand,
					CommandParameter = item,
					IsPrimary = true
				},
				new()
				{
					Text = Strings.OpenWith.GetLocalizedResource(),
					ThemedIconModel = new() { ThemedIconStyle = "App.ThemedIcons.OpenWith" },
					Tag = "OpenWithPlaceholder",
				},
				new()
				{
					Text = Strings.RecentItemRemoveText.GetLocalizedResource(),
					Glyph = "\uE738",
					Command = RemoveRecentItemCommand,
					CommandParameter = item
				},
				new()
				{
					Text = Strings.RecentItemClearAllText.GetLocalizedResource(),
					Glyph = "\uE74D",
					Command = ClearAllItemsCommand
				},
				new()
				{
					Text = Strings.OpenFileLocation.GetLocalizedResource(),
					Glyph = "\uED25",
					Command = OpenFileLocationCommand,
					CommandParameter = item
				},
				new()
				{
					Text = Strings.SendTo.GetLocalizedResource(),
					Tag = "SendToPlaceholder",
					ShowItem = UserSettingsService.GeneralSettingsService.ShowSendToMenu
				},
				new()
				{
					ItemType = ContextMenuFlyoutItemType.Separator,
					Tag = "OverflowSeparator",
				},
				new()
				{
					Text = Strings.Loading.GetLocalizedResource(),
					Glyph = "\xE712",
					Items = [],
					ID = "ItemOverflow",
					Tag = "ItemOverflow",
					IsEnabled = false,
				}
			}.Where(x => x.ShowItem).ToList();
		}

		private async Task UpdateRecentFilesListAsync(NotifyCollectionChangedEventArgs e)
		{
			try
			{
				await _refreshRecentFilesSemaphore.WaitAsync(_refreshRecentFilesCTS.Token);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				// drop other waiting instances
				_refreshRecentFilesCTS.Cancel();
				_refreshRecentFilesCTS = new CancellationTokenSource();

				IsEmptyRecentFilesTextVisible = false;

				// The privacy switch hides the list entirely: no store change may populate it — not even
				// entries other applications wrote to the shared store while it stayed off. The store
				// itself is left untouched; it belongs to other applications too.
				if (RecentFilesListGate.Decide(!IsRecentFilesDisabledInWindows, e.Action) is RecentFilesListAction.ClearAndIgnore)
				{
					Items.Clear();
					return;
				}

				switch (e.Action)
				{
					case NotifyCollectionChangedAction.Add:
						if (e.NewItems is not null)
						{
							var addedItem = e.NewItems.Cast<RecentItem>().Single();
							AddItemToRecentList(addedItem, 0);
						}
						break;

					case NotifyCollectionChangedAction.Move:
						if (e.OldItems is not null)
						{
							var movedItem = e.OldItems.Cast<RecentItem>().Single();
							Items.RemoveAt(e.OldStartingIndex);
							AddItemToRecentList(movedItem, 0);
						}
						break;

					case NotifyCollectionChangedAction.Remove:
						if (e.OldItems is not null)
						{
							var removedItem = e.OldItems.Cast<RecentItem>().Single();
							Items.RemoveAt(e.OldStartingIndex);
						}
						break;

					// case NotifyCollectionChangedAction.Reset:
					default:
						var recentFiles = WindowsRecentItemsService.RecentFiles; // already sorted, add all in order
						if (!recentFiles.SequenceEqual(Items))
						{
							Items.Clear();
							foreach (var item in recentFiles)
							{
								AddItemToRecentList(item);
							}
						}
						break;
				}

				// update chevron if there aren't any items
				if (Items.Count == 0 && !IsRecentFilesDisabledInWindows)
				{
					IsEmptyRecentFilesTextVisible = true;
				}
			}
			catch (Exception ex)
			{
				App.Logger.LogInformation(ex, "Could not populate recent files");
			}
			finally
			{
				_refreshRecentFilesSemaphore.Release();
			}
		}

		private bool AddItemToRecentList(RecentItem? recentItem, int index = -1)
		{
			if (recentItem is null)
				return false;

			if (!Items.Any(x => x.Equals(recentItem)))
			{
				Items.Insert(index < 0 ? Items.Count : Math.Min(index, Items.Count), recentItem);
				_ = recentItem.LoadRecentItemIconAsync()
					.ContinueWith(t => App.Logger.LogWarning(t.Exception, null), TaskContinuationOptions.OnlyOnFaulted);
				return true;
			}
			return false;
		}

		public void NavigateToPath(string path)
		{
			try
			{
				var directoryName = Path.GetDirectoryName(path);

				_ = NavigationHelpers.OpenPath(path, ContentPageContext.ShellPage!, FilesystemItemType.File);
			}
			catch (Exception) { }
		}

		public bool CheckIsRecentItemsEnabled()
		{
			// The GNOME privacy switch (org.gnome.desktop.privacy remember-recent-files) disables the widget;
			// an unreadable or missing preference leaves it enabled.
			return Ioc.Default.GetService<IRecentFilesPrivacy>()?.ShouldRecordRecentFiles() ?? true;
		}

		// Event methods

		private async void Manager_RecentFilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
		{
			await MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(async () =>
			{
				// e.Action can only be Reset right now; naively refresh everything for simplicity
				await UpdateRecentFilesListAsync(e);
			});
		}

		// Command methods

		private async Task ExecuteRemoveRecentItemCommand(RecentItem? item)
		{
			if (item is null)
				return;

			await _refreshRecentFilesSemaphore.WaitAsync();

			try
			{
				await Task.Run(() =>
				{
					return WindowsRecentItemsService.Remove(item);
				});
			}
			finally
			{
				_refreshRecentFilesSemaphore.Release();
			}
		}

		private async Task ExecuteClearRecentItemsCommand()
		{
			await _refreshRecentFilesSemaphore.WaitAsync();

			try
			{
				WindowsRecentItemsService.Clear();
			}
			finally
			{
				_refreshRecentFilesSemaphore.Release();
			}
		}

		private void ExecuteOpenFileLocationCommand(RecentItem? item)
		{
			if (item is null)
				return;
			var itemPathValue = item.Path
				?? throw new InvalidOperationException("The recent item does not have a path.");
			var shellPage = ContentPageContext.ShellPage
				?? throw new InvalidOperationException("The shell page is not available for opening the file location.");

			var itemPath = Directory.GetParent(itemPathValue)?.FullName ?? string.Empty;
			var itemName = Path.GetFileName(itemPathValue);

			shellPage.NavigateWithArguments(
				shellPage.InstanceViewModel.FolderSettings.GetLayoutType(itemPath),
				new NavigationArguments()
				{
					NavPathParam = itemPath,
					SelectItems = new[] { itemName },
					AssociatedTabInstance = shellPage
				});
		}

		private void ExecuteOpenPropertiesCommand(RecentItem? item)
		{
			var flyout = HomePageContext.ItemContextFlyoutMenu;

			if (item is null || flyout is null)
				return;
			var itemPath = item.Path
				?? throw new InvalidOperationException("The recent item does not have a path.");

			async void FlyoutClosed(object? sender, object args)
			{
				flyout.Closed -= FlyoutClosed;

				BaseStorageFile? file = await FilesystemTasks.WrapNullable(() => StorageFileExtensions.DangerousGetFileFromPathAsync(itemPath));
				if (file is null)
				{
					ContentDialog dialog = new()
					{
						Title = Strings.CannotAccessPropertiesTitle.GetLocalizedResource(),
						Content = Strings.CannotAccessPropertiesContent.GetLocalizedResource(),
						PrimaryButtonText = "Ok".GetLocalizedResource()
					};

					if (ApiInformation.IsApiContractPresent("Windows.Foundation.UniversalApiContract", 8))
						dialog.XamlRoot = MainWindow.Instance.Content.XamlRoot;

					await dialog.TryShowAsync();
				}
				else
				{
				}
			}

			flyout.Closed += FlyoutClosed;
		}

		// Disposer

		public void Dispose()
		{
			WindowsRecentItemsService.RecentFilesChanged -= Manager_RecentFilesChanged;

			foreach (var item in Items)
				item.Dispose();
		}
	}
}
