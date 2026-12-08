// Copyright (c) Files Community
// Licensed under the MIT License.

// Stand-ins for the sort-relevant members of ListedItem that the linked SortingHelper.cs reads; merges with the
// partial members the FileTags tests stub out for the linked ListedItem.FileTags.cs.

using Windows.Storage;

namespace Files.App.Utils
{
	public partial class ListedItem
	{
		public StorageItemTypes PrimaryItemAttribute { get; set; }
		public bool IsShortcut { get; set; }
		public bool IsArchive { get; set; }
		public string? Name { get; set; }
		public DateTimeOffset ItemDateModifiedReal { get; set; }
		public DateTimeOffset ItemDateCreatedReal { get; set; }
		public long FileSizeBytes { get; set; }
		public string? ItemType { get; set; }
		public string SyncStatusString { get; set; } = string.Empty;
	}

	public sealed class RecycleBinItem : ListedItem
	{
		public string? ItemOriginalPath { get; set; }
		public string? ItemOriginalFolder { get; set; }
		public DateTimeOffset ItemDateDeletedReal { get; set; }
	}
}
