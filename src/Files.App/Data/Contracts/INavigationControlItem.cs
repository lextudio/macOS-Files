// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Controls;

namespace Files.App.Data.Contracts
{
	public interface INavigationControlItem : IComparable<INavigationControlItem>, INotifyPropertyChanged, ISidebarItemModel, ISidebarItemPresentationModel
	{
#if DESKTOP_MACOS
		// macOS exposes the row's icon pixel size from the "Sidebar icon size" system setting. Every navigation
		// row must report the same size, or the auto-sized icon column shifts its caption by the difference.
		int ISidebarItemPresentationModel.IconSize => MacOSSidebarAppearance.IconPixelSize;
#endif

		public SectionType Section { get; }

		public NavigationControlItemType ItemType { get; }

		public ContextMenuOptions? MenuOptions { get; }
	}

	internal static class NavigationControlItemExtensions
	{
		extension(INavigationControlItem? item)
		{
			public string GetRequiredPath()
			=> item?.Path
				?? throw new InvalidOperationException("The navigation item does not have a path.");
		}
	}

	public enum NavigationControlItemType
	{
		Drive,
		LinuxDistro,
		Location,
		FileTag
	}

	public enum SectionType
	{
		Home,
		Pinned,
		Library,
		Drives,
		CloudDrives,
		Network,
		WSL,
		FileTag
	}

	public sealed class ContextMenuOptions
	{
		public bool IsLibrariesHeader { get; set; }

		public bool IsTagsHeader { get; set; }

		public bool ShowHideSection { get; set; }

		public bool IsLocationItem { get; set; }

		public bool ShowUnpinItem { get; set; }

		public bool ShowProperties { get; set; }

		public bool ShowEmptyRecycleBin { get; set; }

		public bool ShowEjectDevice { get; set; }

		public bool ShowMountDevice { get; set; }

		public bool ShowUnmountDevice { get; set; }

		public bool ShowDisconnectLocation { get; set; }

		public bool ShowShellItems { get; set; }
	}
}
