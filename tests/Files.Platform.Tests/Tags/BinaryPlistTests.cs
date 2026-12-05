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

		[TestMethod]
		public void DecodeRejectsAHugeArrayCount()
		{
			// An array claiming int.MaxValue elements, with no room for any reference.
			var data = Build([[0xAF, 0x12, 0x7F, 0xFF, 0xFF, 0xFF]]);

			Assert.AreEqual(0, BinaryPlist.DecodeStrings(data).Count);
		}

		[TestMethod]
		public void DecodeRejectsAnEightByteCountBeyondIntRange()
		{
			var data = Build([[0xAF, 0x13, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00]]);

			Assert.AreEqual(0, BinaryPlist.DecodeStrings(data).Count);
		}

		[TestMethod]
		public void DecodeRejectsMoreThanTheMaximumNumberOfStrings()
		{
			Assert.AreEqual(0, BinaryPlist.DecodeStrings(ArrayOfRefsToOneString(BinaryPlist.MaxStrings + 1, "Red\n6")).Count);
			Assert.AreEqual(BinaryPlist.MaxStrings, BinaryPlist.DecodeStrings(ArrayOfRefsToOneString(BinaryPlist.MaxStrings, "Red\n6")).Count);
		}

		[TestMethod]
		public void DecodeRejectsManyReferencesToOneLargeString()
		{
			// A few kilobytes that would otherwise expand to 200 x 1000 characters.
			var data = ArrayOfRefsToOneString(200, new string('x', 1000));

			Assert.IsTrue(data.Length < 2000);
			Assert.AreEqual(0, BinaryPlist.DecodeStrings(data).Count);
		}

		[TestMethod]
		public void DecodeRejectsAStringLongerThanTheData()
		{
			// A UTF-16 string claiming 0x7FFFFFFF code units.
			var data = Build([[0xA1, 0x01], [0x6F, 0x12, 0x7F, 0xFF, 0xFF, 0xFF, 0x00, 0x41]]);

			Assert.AreEqual(0, BinaryPlist.DecodeStrings(data).Count);
		}

		[TestMethod]
		public void DecodeRejectsAnOffsetOutsideTheObjects()
		{
			var data = BinaryPlist.EncodeStrings(["Red\n6"]);
			var offsetTable = data.Length - 32 - 2; // two 1-byte offsets
			data[offsetTable + 1] = 0xFF;

			Assert.AreEqual(0, BinaryPlist.DecodeStrings(data).Count);
		}

		// Builds a bplist00 with 1-byte offsets and refs whose top object is the first one.
		private static byte[] Build(byte[][] objects)
		{
			var bytes = new List<byte>("bplist00"u8.ToArray());
			var offsets = new List<byte>();
			foreach (var obj in objects)
			{
				offsets.Add((byte)bytes.Count);
				bytes.AddRange(obj);
			}

			var offsetTableOffset = bytes.Count;
			bytes.AddRange(offsets);
			bytes.AddRange(new byte[6]);
			bytes.Add(1); // offset size
			bytes.Add(1); // ref size
			bytes.AddRange(BigEndian((ulong)objects.Length));
			bytes.AddRange(BigEndian(0));
			bytes.AddRange(BigEndian((ulong)offsetTableOffset));
			return bytes.ToArray();
		}

		private static byte[] ArrayOfRefsToOneString(int count, string ascii)
		{
			var array = new List<byte> { 0xAF, 0x11, (byte)(count >> 8), (byte)count };
			array.AddRange(Enumerable.Repeat((byte)1, count));

			var text = new List<byte> { 0x5F, 0x11, (byte)(ascii.Length >> 8), (byte)ascii.Length };
			text.AddRange(ascii.Select(static c => (byte)c));

			// Objects above 255 bytes need 2-byte offsets, so build the trailer by hand.
			var bytes = new List<byte>("bplist00"u8.ToArray());
			var arrayOffset = bytes.Count;
			bytes.AddRange(array);
			var textOffset = bytes.Count;
			bytes.AddRange(text);
			var offsetTableOffset = bytes.Count;
			bytes.AddRange([(byte)(arrayOffset >> 8), (byte)arrayOffset, (byte)(textOffset >> 8), (byte)textOffset]);
			bytes.AddRange(new byte[6]);
			bytes.Add(2);
			bytes.Add(1);
			bytes.AddRange(BigEndian(2));
			bytes.AddRange(BigEndian(0));
			bytes.AddRange(BigEndian((ulong)offsetTableOffset));
			return bytes.ToArray();
		}

		private static byte[] BigEndian(ulong value)
		{
			var bytes = BitConverter.GetBytes(value);
			if (BitConverter.IsLittleEndian)
				Array.Reverse(bytes);
			return bytes;
		}
	}
}
