// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Collections.Generic;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Tags
{
	[TestClass]
	public sealed class MacOSFinderTagsTests
	{
		[TestMethod]
		public void ColorCodeForReadsTheColourOfTheNamedTag()
		{
			string[] tags = ["Work\n6", "红色\n6", "Plain", "Projects\n4", "Odd\n9"];

			Assert.AreEqual(6, MacOSFinderTags.ColorCodeFor("红色", tags));
			Assert.AreEqual(4, MacOSFinderTags.ColorCodeFor("projects", tags), "Finder tag names are case-insensitive.");
			Assert.IsNull(MacOSFinderTags.ColorCodeFor("Plain", tags), "A tag without a colour suffix has no code.");
			Assert.IsNull(MacOSFinderTags.ColorCodeFor("Odd", tags), "Codes outside 1-7 are ignored.");
			Assert.IsNull(MacOSFinderTags.ColorCodeFor("Missing", tags));
		}

		[TestMethod]
		public void ColorHexMapsFinderColourCodes()
		{
			Assert.IsNull(MacOSFinderTags.ColorHex(0));
			Assert.AreEqual("#8E8E93", MacOSFinderTags.ColorHex(1));
			Assert.AreEqual("#FF5257", MacOSFinderTags.ColorHex(6));
			Assert.AreEqual("#FF9F0A", MacOSFinderTags.ColorHex(7));
			Assert.IsNull(MacOSFinderTags.ColorHex(8));
		}

		[TestMethod]
		public void NearestColorCodeRoundTripsFinderColoursAndMapsOthers()
		{
			for (var code = 1; code <= 7; code++)
				Assert.AreEqual(code, MacOSFinderTags.NearestColorCode(MacOSFinderTags.ColorHex(code)!));

			Assert.AreEqual(4, MacOSFinderTags.NearestColorCode("#0072BD"), "The app's default blue is closest to Finder blue.");
			Assert.AreEqual(6, MacOSFinderTags.NearestColorCode("#FFFF0000"), "#AARRGGBB is accepted.");
			Assert.IsNull(MacOSFinderTags.NearestColorCode("not a colour"));
		}

		[TestMethod]
		public void BuildStandardColorCodesMapsEveryLanguage()
		{
			var codes = MacOSFinderTags.BuildStandardColorCodes(
			[
				new Dictionary<string, string> { ["TG_COLOR_0"] = "No Color", ["TG_COLOR_6"] = "Red", ["TG_COLOR_7"] = "Orange" },
				new Dictionary<string, string> { ["TG_COLOR_6"] = "红色", ["TG_COLOR_1"] = "灰色" },
			]);

			Assert.AreEqual(6, codes["red"]);
			Assert.AreEqual(6, codes["红色"]);
			Assert.AreEqual(1, codes["灰色"]);
			Assert.IsFalse(codes.ContainsKey("No Color"), "Code 0 is not a colour.");
		}

		[TestMethod]
		public void StandardColorCodeReadsFinderKitWhenPresent()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("FinderKit is only available on macOS.");

			Assert.AreEqual(6, MacOSFinderTags.StandardColorCode("Red"));
			Assert.AreEqual(7, MacOSFinderTags.StandardColorCode("橙色"));
			Assert.IsNull(MacOSFinderTags.StandardColorCode("Projects"));
		}

		[TestMethod]
		public void MergeFavoritesKeepsFinderBlankEntryAndDeduplicates()
		{
			string[] current = ["", "红色", "橙色"];

			CollectionAssert.AreEqual(new[] { "", "Work", "红色" }, MacOSFinderTags.MergeFavorites(current, ["Work", "红色", "work", " "]));
			CollectionAssert.AreEqual(new[] { "Work" }, MacOSFinderTags.MergeFavorites(["Old"], ["Work"]));
		}

		[TestMethod]
		public void ChosenColourReplacesTheColourAFileCarries()
		{
			MacOSFinderTags.SetChosenColor("ChosenColourTest", "#0A84FF");
			try
			{
				CollectionAssert.AreEqual(
					new[] { "ChosenColourTest\n4", "Kept\n2" },
					MacOSFileTagsStore.ToFinderTags(["ChosenColourTest", "Kept"], ["ChosenColourTest\n6", "Kept\n2"]));
			}
			finally
			{
				MacOSFinderTags.SetChosenColor("ChosenColourTest", "invalid");
			}
		}

		[TestMethod]
		public void EscapeQueryValueEscapesQuotesAndWildcards()
		{
			Assert.AreEqual("a\\\"b\\*c\\?d\\\\e", MacOSFinderTags.EscapeQueryValue("a\"b*c?d\\e"));
			Assert.AreEqual("红色", MacOSFinderTags.EscapeQueryValue("红色"));
		}
	}
}
