// Copyright (c) Files Community
// Licensed under the MIT License.

#if DESKTOP_MACOS
using Files.Platform.MacOS;
using Microsoft.Extensions.Logging;

namespace Files.App.Services.Settings
{
	/// <summary>
	/// macOS tags, with Finder as the source of truth: the tag list is Finder's favourite tags, and a tag is
	/// identified by its name, as Finder does. Creating, renaming, reordering and deleting tags changes
	/// Finder's favourites; colours come from Finder.
	/// </summary>
	internal sealed class MacOSFileTagsSettingsService : IFileTagsSettingsService
	{
		private const string UidPrefix = "finder:";

		// Finder draws a tag without a colour as a grey outline.
		private const string NoColor = "#8E8E93";

		private readonly object gate = new();
		private List<TagViewModel> tags;

		public event EventHandler? OnSettingImportedEvent;

		public event EventHandler? OnTagsUpdated;

		public MacOSFileTagsSettingsService()
		{
			// Reading the names is a preferences lookup; the colours need Spotlight, so they follow in the background.
			tags = [.. MacOSFinderTags.ReadFavoriteNames().Select(name => new TagViewModel(name, NoColor, UidFor(name)))];
			_ = Task.Run(ReadColorsAsync);
		}

		public IList<TagViewModel> FileTagList
		{
			get
			{
				lock (gate)
					return tags.ToList();
			}
			set => Apply(value, writeFinder: true);
		}

		/// <summary>Returns the uid of the tag named <paramref name="name"/>.</summary>
		internal static string UidFor(string name) => UidPrefix + name;

		public TagViewModel? GetTagById(string uid)
		{
			if (string.IsNullOrEmpty(uid))
				return null;

			lock (gate)
			{
				if (tags.FirstOrDefault(tag => tag.Uid == uid) is { } tag)
					return tag;
			}

			// A tag on a file that is not one of Finder's favourites.
			return uid.StartsWith(UidPrefix, StringComparison.Ordinal) && uid.Length > UidPrefix.Length
				? Unlisted(uid[UidPrefix.Length..])
				: null;
		}

		public IList<TagViewModel>? GetTagsByIds(string[]? uids)
		{
			return uids is null || uids.Length == 0
				? null
				: uids.Select(GetTagById).WhereNotNull().ToList();
		}

		public IEnumerable<TagViewModel> GetTagsByName(string tagName)
		{
			if (string.IsNullOrWhiteSpace(tagName))
				return [];

			lock (gate)
			{
				var listed = tags.Where(tag => tag.Name.Equals(tagName, StringComparison.OrdinalIgnoreCase)).ToList();
				if (listed.Count > 0)
					return listed;
			}

			// Every Finder tag has an identity, listed as a favourite or not.
			return [Unlisted(tagName)];
		}

		public void CreateNewTag(string newTagName, string color)
		{
			MacOSFinderTags.SetChosenColor(newTagName, color);
			var updated = FileTagList.ToList();
			updated.Add(new TagViewModel(newTagName, color, UidFor(newTagName)));
			Apply(updated, writeFinder: true);
		}

		public void EditTag(string uid, string name, string color)
		{
			var updated = FileTagList.ToList();
			var index = updated.FindIndex(tag => tag.Uid == uid);
			if (index == -1)
				return;

			var old = updated[index];
			var newUid = UidFor(name);
			if (!string.Equals(old.Name, name, StringComparison.OrdinalIgnoreCase))
				MacOSFinderTags.ClearChosenColor(old.Name);
			MacOSFinderTags.SetChosenColor(name, color);
			updated[index] = new TagViewModel(name, color, newUid);
			Apply(updated, writeFinder: true);

			// Finder tags are names on the files: rename or recolour the tag on the files the app has seen.
			if (old.Uid != newUid || !string.Equals(old.Color, color, StringComparison.OrdinalIgnoreCase))
				_ = FileTagsHelper.ReplaceTagOnAllFilesAsync(old.Uid, newUid);
		}

		public void DeleteTag(string uid)
		{
			var updated = FileTagList.ToList();
			if (updated.Find(tag => tag.Uid == uid) is not { } removed)
				return;

			updated.Remove(removed);
			MacOSFinderTags.ClearChosenColor(removed.Name);

			Apply(updated, writeFinder: true);
			_ = FileTagsHelper.UntagAllFilesAsync(uid);
		}

		public bool ImportSettings(object import)
		{
			IList<TagViewModel>? imported = import switch
			{
				IList<TagViewModel> list => list,
				string json => JsonSerializer.Deserialize(json, FileTagsSettingsJsonSerializationContext.Default.DictionaryStringIListTagViewModel)
					?.GetValueOrDefault("FileTagList"),
				_ => null,
			};
			if (imported is null)
				return false;

			foreach (var tag in imported)
				MacOSFinderTags.SetChosenColor(tag.Name, tag.Color);

			Apply([.. imported.Select(tag => new TagViewModel(tag.Name, tag.Color, UidFor(tag.Name)))], writeFinder: true);
			OnSettingImportedEvent?.Invoke(this, EventArgs.Empty);
			return true;
		}

		public object ExportSettings()
		{
			var settings = new Dictionary<string, IList<TagViewModel>> { { "FileTagList", FileTagList } };
			return JsonSerializer.Serialize(settings, FileTagsSettingsJsonSerializationContext.Default.DictionaryStringIListTagViewModel);
		}

		private void Apply(IList<TagViewModel> value, bool writeFinder)
		{
			// Names identify tags, so the uid always follows the name; duplicates collapse to the first.
			var normalized = value
				.Where(tag => !string.IsNullOrWhiteSpace(tag.Name))
				.DistinctBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
				.Select(tag => tag.Uid == UidFor(tag.Name) ? tag : new TagViewModel(tag.Name, tag.Color, UidFor(tag.Name)))
				.ToList();

			lock (gate)
				tags = normalized;

			if (writeFinder)
			{
				var names = normalized.Select(tag => tag.Name).ToArray();
				_ = Task.Run(() =>
				{
					if (!MacOSFinderTags.WriteFavoriteNames(names))
						App.Logger.LogWarning("Could not update Finder's favourite tags.");
				});
			}

			OnTagsUpdated?.Invoke(this, EventArgs.Empty);
		}

		private async Task ReadColorsAsync()
		{
			try
			{
				// Loads the standard colour names here rather than on the UI thread when a file's tag is shown.
				_ = MacOSFinderTags.StandardColorCode(string.Empty);

				var names = FileTagList.Select(tag => tag.Name).ToArray();
				var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
				foreach (var name in names)
				{
					if (MacOSFinderTags.ReadColorCode(name) is { } code && MacOSFinderTags.ColorHex(code) is { } hex)
						colors[name] = hex;
				}
				if (colors.Count == 0)
					return;

				// The service can be created before the main window: wait for it rather than drop the colours.
				Microsoft.UI.Dispatching.DispatcherQueue? dispatcher = null;
				for (var attempt = 0; attempt < 120 && (dispatcher = MainWindow.Instance?.DispatcherQueue) is null; attempt++)
					await Task.Delay(500);
				if (dispatcher is null)
					return;

				await dispatcher.EnqueueOrInvokeAsync(() =>
				{
					// A tag changed meanwhile keeps the colour it was given.
					var updated = FileTagList
						.Select(tag => tag.Color == NoColor && colors.TryGetValue(tag.Name, out var hex) ? new TagViewModel(tag.Name, hex, tag.Uid) : tag)
						.ToList();
					Apply(updated, writeFinder: false);
				});
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Could not read Finder tag colours.");
			}
		}

		private static TagViewModel Unlisted(string name)
		{
			var color = MacOSFinderTags.StandardColorCode(name) is { } code ? MacOSFinderTags.ColorHex(code) ?? NoColor : NoColor;
			return new TagViewModel(name, color, UidFor(name));
		}
	}
}
#endif
