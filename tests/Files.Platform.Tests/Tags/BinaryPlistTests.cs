// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Tags
{
	[TestClass]
	public sealed class BinaryPlistTests
	{
		[TestMethod]
		public void EncodeStartsWithTheBinaryPlistHeader()
		{
			var data = BinaryPlist.EncodeStrings(["Red\n6"]);

			CollectionAssert.AreEqual("bplist00"u8.ToArray(), data[..8]);
		}

		[TestMethod]
		public void RoundTripsFinderTagValues()
		{
			string[] tags = ["Red\n6", "Work\n0", "Green\n2"];

			CollectionAssert.AreEqual(tags, BinaryPlist.DecodeStrings(BinaryPlist.EncodeStrings(tags)).ToArray());
		}

		[TestMethod]
		public void RoundTripsAnEmptyArray()
		{
			Assert.AreEqual(0, BinaryPlist.DecodeStrings(BinaryPlist.EncodeStrings([])).Count);
		}

		[TestMethod]
		public void RoundTripsMoreThanFourteenValues()
		{
			// Arrays of 15 or more elements use an extended length marker.
			var tags = Enumerable.Range(0, 40).Select(i => $"Tag {i}\n0").ToArray();

			CollectionAssert.AreEqual(tags, BinaryPlist.DecodeStrings(BinaryPlist.EncodeStrings(tags)).ToArray());
		}

		[TestMethod]
		public void RoundTripsNonAsciiNames()
		{
			// Non-ASCII strings are stored as UTF-16 in the format.
			string[] tags = ["日本語\n0", "Café\n4", "😀\n0"];

			CollectionAssert.AreEqual(tags, BinaryPlist.DecodeStrings(BinaryPlist.EncodeStrings(tags)).ToArray());
		}

		[TestMethod]
		public void RoundTripsLongNames()
		{
			// Strings of 15 or more characters use an extended length marker.
			string[] tags = [new string('x', 300) + "\n0"];

			CollectionAssert.AreEqual(tags, BinaryPlist.DecodeStrings(BinaryPlist.EncodeStrings(tags)).ToArray());
		}

		[TestMethod]
		public void DecodeIgnoresInvalidData()
		{
			Assert.AreEqual(0, BinaryPlist.DecodeStrings([]).Count);
			Assert.AreEqual(0, BinaryPlist.DecodeStrings("not a plist at all, but long enough to hold a trailer"u8.ToArray()).Count);

			// A valid header followed by a corrupt trailer must not throw.
			var corrupt = BinaryPlist.EncodeStrings(["Red\n6"]);
			Array.Fill(corrupt, (byte)0xFF, corrupt.Length - 26, 26);
			Assert.AreEqual(0, BinaryPlist.DecodeStrings(corrupt).Count);
		}

		[TestMethod]
		public void DecodeIgnoresTruncatedData()
		{
			var data = BinaryPlist.EncodeStrings(["Red\n6", "Blue\n4"]);

			for (var length = 0; length < data.Length; length++)
				BinaryPlist.DecodeStrings(data[..length]); // must not throw
		}
	}
}
