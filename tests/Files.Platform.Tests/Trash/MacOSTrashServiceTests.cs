// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Files.Platform.Abstractions;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Trash
{
	// Only the read paths are exercised: TrashAsync goes through NSFileManager, which uses the real user trash.
	[TestClass]
	public sealed class MacOSTrashServiceTests
	{
		private string root = null!;
		private string trash = null!;
		private MacOSTrashService service = null!;

		[TestInitialize]
		public void Initialize()
		{
			root = Path.Combine(Path.GetTempPath(), $"mactrash-{Guid.NewGuid():N}");
			trash = Path.Combine(root, "home", ".Trash");
			Directory.CreateDirectory(trash);
			service = new MacOSTrashService(Path.Combine(root, "home"), new TestAppDataPaths(Path.Combine(root, "data")));
		}

		[TestCleanup]
		public void Cleanup()
		{
			try { Directory.Delete(root, recursive: true); }
			catch (IOException) { }
		}

		[TestMethod]
		public async Task ListAsyncDoesNotWalkDirectoriesTrashedByOtherApps()
		{
			var folder = Directory.CreateDirectory(Path.Combine(trash, "Project")).FullName;
			File.WriteAllBytes(Path.Combine(folder, "a.bin"), new byte[1000]);
			File.WriteAllBytes(Path.Combine(trash, "note.txt"), new byte[42]);

			var items = await service.ListAsync();

			var directory = items.Single(item => item.TrashedPath == folder);
			Assert.IsTrue(directory.IsDirectory);
			Assert.AreEqual(0, directory.Size, "A directory is not sized, so a large tree cannot stall the listing.");
			Assert.IsFalse(directory.IsValid, "The original location of an item trashed elsewhere is unknown.");
			Assert.AreEqual(42, items.Single(item => item.OriginalPath == "note.txt").Size);
		}

		[TestMethod]
		public async Task ListAsyncAndHasItemsAsyncIgnoreFinderBookkeepingFiles()
		{
			File.WriteAllText(Path.Combine(trash, ".DS_Store"), string.Empty);
			File.WriteAllText(Path.Combine(trash, ".localized"), string.Empty);

			Assert.AreEqual(0, (await service.ListAsync()).Count);
			Assert.IsFalse(await service.HasItemsAsync());

			File.WriteAllText(Path.Combine(trash, "note.txt"), "x");

			Assert.AreEqual(1, (await service.ListAsync()).Count);
			Assert.IsTrue(await service.HasItemsAsync());
		}

		[TestMethod]
		public async Task ListAsyncSkipsCorruptedIndexLinesAndKeepsTheRest()
		{
			var trashed = Path.Combine(trash, "report.txt");
			File.WriteAllBytes(trashed, new byte[7]);
			static string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
			var deleted = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
			Directory.CreateDirectory(Path.Combine(root, "data"));
			File.WriteAllLines(Path.Combine(root, "data", "trash-index.tsv"),
			[
				"not base64!\tx\t1\t1\t0",
				$"{Encode("/gone")}\t{Encode("/a")}\t{long.MaxValue}\t1\t0",
				$"{Encode(trashed)}\t{Encode("/Users/me/report.txt")}\t{deleted.UtcTicks}\t7\t0",
			]);

			var item = (await service.ListAsync()).Single();

			Assert.AreEqual(trashed, item.TrashedPath);
			Assert.AreEqual("/Users/me/report.txt", item.OriginalPath, "The valid line after the corrupted ones is still read.");
			Assert.AreEqual(deleted, item.DeletionDate);
		}

		[TestMethod]
		public async Task ListAsyncKeepsATrashedBrokenSymlink()
		{
			var trashed = Path.Combine(trash, "dangling");
			File.CreateSymbolicLink(trashed, Path.Combine(root, "missing-target"));
			static string Encode(string value) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
			Directory.CreateDirectory(Path.Combine(root, "data"));
			File.WriteAllLines(Path.Combine(root, "data", "trash-index.tsv"),
				[$"{Encode(trashed)}\t{Encode("/Users/me/dangling")}\t{DateTimeOffset.UtcNow.UtcTicks}\t0\t0"]);

			var item = (await service.ListAsync()).Single(i => i.TrashedPath == trashed);

			Assert.AreEqual("/Users/me/dangling", item.OriginalPath, "A broken link is still an item in the trash.");
		}

		[TestMethod]
		public void IsListingRestrictedIsFalseForAReadableTrash()
		{
			Assert.IsFalse(service.IsListingRestricted());
		}

		private sealed class TestAppDataPaths(string directory) : IAppDataPaths
		{
			public string ConfigDirectory => directory;
			public string DataDirectory => directory;
			public string CacheDirectory => directory;
			public string StateDirectory => directory;
			public string LogDirectory => directory;
			public string TempDirectory => directory;
			public string SettingsDirectory => directory;
			public string UserSettingsFilePath => Path.Combine(directory, "user_settings.json");
			public string FileTagsSettingsFilePath => Path.Combine(directory, "filetags.json");
			public string LocalSettingsFilePath => Path.Combine(directory, "local_settings.json");
			public void EnsureDirectoriesExist() => Directory.CreateDirectory(directory);
		}
	}
}
