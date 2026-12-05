// Copyright (c) Files Community
// Licensed under the MIT License.

using System.IO;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Tags
{
	[TestClass]
	public sealed class MacOSFileTagsStoreTests
	{
		[TestMethod]
		public void ToFinderTagsKeepsTheColourOfExistingTags()
		{
			// "Work" was coloured red in Finder; "Red" was given a custom colour (blue).
			var result = MacOSFileTagsStore.ToFinderTags(["Work", "Red", "Plain"], ["Work\n6", "Red\n4", "Plain", "Removed\n2"]);

			CollectionAssert.AreEqual(new[] { "Work\n6", "Red\n4", "Plain" }, result);
		}

		[TestMethod]
		public void ToFinderTagsColoursNewStandardColourTags()
		{
			var result = MacOSFileTagsStore.ToFinderTags(["Green", "New"], []);

			CollectionAssert.AreEqual(new[] { "Green\n2", "New" }, result);
		}

		[TestMethod]
		public void WriteTagsKeepsFinderColoursOnARealFile()
		{
			if (!OperatingSystem.IsMacOS())
				Assert.Inconclusive("Finder tag attributes are macOS only.");

			var path = Path.Combine(Path.GetTempPath(), $"tags-{Guid.NewGuid():N}");
			File.WriteAllText(path, string.Empty);
			try
			{
				var store = new MacOSFileTagsStore();
				// Colour "Work" as Finder would, then add a second tag through the store.
				var finderValue = BinaryPlist.EncodeStrings(["Work\n6"]);
				Assert.IsTrue(MacOSXattrTestAccess.Set(path, finderValue));

				Assert.IsTrue(store.WriteTags(path, ["Work", "Home"]));

				CollectionAssert.AreEqual(new[] { "Work", "Home" }, store.ReadTags(path).ToArray());
				CollectionAssert.AreEqual(new[] { "Work\n6", "Home" }, BinaryPlist.DecodeStrings(MacOSXattrTestAccess.Get(path)!).ToArray());

				Assert.IsTrue(store.WriteTags(path, []));
				Assert.AreEqual(0, store.ReadTags(path).Count);
			}
			finally
			{
				File.Delete(path);
			}
		}

		private static class MacOSXattrTestAccess
		{
			public static bool Set(string path, byte[] value) => MacOSXattr.Set(path, MacOSFileTagsStore.AttributeName, value);

			public static byte[]? Get(string path) => MacOSXattr.Get(path, MacOSFileTagsStore.AttributeName);
		}
	}
}
