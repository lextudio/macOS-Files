// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Minimal binary property list (<c>bplist00</c>) reader/writer for an array of strings, which is how
	/// Finder stores the <c>com.apple.metadata:_kMDItemUserTags</c> attribute.
	/// </summary>
	internal static class BinaryPlist
	{
		private static readonly byte[] Header = "bplist00"u8.ToArray();

		public static byte[] EncodeStrings(IReadOnlyList<string> values)
		{
			var objectCount = values.Count + 1; // array + strings
			var offsetIntSize = 1;
			var objectRefSize = objectCount <= 0xFF ? 1 : objectCount <= 0xFFFF ? 2 : 4;

			using var stream = new MemoryStream();
			stream.Write(Header);

			var offsets = new long[objectCount];

			// Object 0: the array of string object references.
			offsets[0] = stream.Position;
			if (values.Count <= 14)
			{
				stream.WriteByte((byte)(0xA0 | values.Count));
			}
			else
			{
				stream.WriteByte(0xAF);
				WriteIntObject(stream, values.Count);
			}
			for (var i = 0; i < values.Count; i++)
				WriteBigEndian(stream, (ulong)(i + 1), objectRefSize);

			// Objects 1..n: the strings.
			for (var i = 0; i < values.Count; i++)
			{
				offsets[i + 1] = stream.Position;
				WriteStringObject(stream, values[i]);
			}

			var offsetTableOffset = stream.Position;
			var maxOffset = offsetTableOffset;
			offsetIntSize = maxOffset <= 0xFF ? 1 : maxOffset <= 0xFFFF ? 2 : maxOffset <= 0xFFFFFFFF ? 4 : 8;
			foreach (var offset in offsets)
				WriteBigEndian(stream, (ulong)offset, offsetIntSize);

			// 32-byte trailer.
			stream.Write(new byte[6]);
			stream.WriteByte((byte)offsetIntSize);
			stream.WriteByte((byte)objectRefSize);
			WriteBigEndian(stream, (ulong)objectCount, 8);
			WriteBigEndian(stream, 0, 8); // top object
			WriteBigEndian(stream, (ulong)offsetTableOffset, 8);

			return stream.ToArray();
		}

		/// <summary>The most strings <see cref="DecodeStrings"/> returns; larger arrays are rejected.</summary>
		public const int MaxStrings = 256;

		/// <summary>The most characters <see cref="DecodeStrings"/> returns in total; larger values are rejected.</summary>
		public const int MaxTotalChars = 64 * 1024;

		/// <summary>
		/// Decodes a top-level array of strings. The data comes from files the user may not have created,
		/// so every count, offset and length is checked against the buffer and the limits above; anything
		/// malformed or too large yields an empty list.
		/// </summary>
		public static IReadOnlyList<string> DecodeStrings(byte[] data)
		{
			if (data is null || data.Length < Header.Length + 32)
				return [];

			for (var i = 0; i < Header.Length; i++)
				if (data[i] != Header[i])
					return [];

			try
			{
				var trailer = data.Length - 32;
				int offsetIntSize = data[trailer + 6];
				int objectRefSize = data[trailer + 7];
				var numObjects = ReadBigEndian(data, trailer + 8, 8);
				var topObject = ReadBigEndian(data, trailer + 16, 8);
				var offsetTableOffset = ReadBigEndian(data, trailer + 24, 8);

				Require(offsetIntSize is >= 1 and <= 8 && objectRefSize is >= 1 and <= 8);
				Require(offsetTableOffset >= (ulong)Header.Length && offsetTableOffset < (ulong)trailer);
				Require(numObjects >= 1 && numObjects <= ((ulong)trailer - offsetTableOffset) / (ulong)offsetIntSize);
				Require(topObject < numObjects);

				// Every offset points at an object between the header and the offset table.
				int OffsetOf(ulong index)
				{
					Require(index < numObjects);
					var offset = ReadBigEndian(data, (int)offsetTableOffset + (int)index * offsetIntSize, offsetIntSize);
					Require(offset >= (ulong)Header.Length && offset < offsetTableOffset);
					return (int)offset;
				}

				var (marker, count, refPos) = ReadMarker(data, OffsetOf(topObject));
				if ((marker & 0xF0) != 0xA0)
					return [];

				Require(count <= MaxStrings);
				Require((long)count * objectRefSize <= data.Length - refPos);

				var result = new List<string>();
				var remainingChars = MaxTotalChars;
				for (var i = 0; i < count; i++)
				{
					var reference = ReadBigEndian(data, refPos, objectRefSize);
					refPos += objectRefSize;

					var value = ReadString(data, OffsetOf(reference), remainingChars);
					remainingChars -= value.Length;
					result.Add(value);
				}

				return result;
			}
			catch (InvalidDataException)
			{
				return [];
			}
		}

		private static void Require(bool condition)
		{
			if (!condition)
				throw new InvalidDataException();
		}

		private static (int Marker, int Count, int AfterCount) ReadMarker(byte[] data, int offset)
		{
			Require(offset >= 0 && offset < data.Length);
			var marker = data[offset];
			var low = marker & 0x0F;
			if (low != 0x0F)
				return (marker, low, offset + 1);

			// An extended count is an integer object of 1, 2, 4 or 8 bytes.
			var intOffset = offset + 1;
			Require(intOffset < data.Length);
			var intMarker = data[intOffset];
			Require((intMarker & 0xF0) == 0x10 && (intMarker & 0x0F) <= 3);
			var byteCount = 1 << (intMarker & 0x0F);
			Require(byteCount <= data.Length - intOffset - 1);

			var value = ReadBigEndian(data, intOffset + 1, byteCount);
			Require(value <= int.MaxValue);
			return (marker, (int)value, intOffset + 1 + byteCount);
		}

		private static string ReadString(byte[] data, int offset, int remainingChars)
		{
			var (marker, length, after) = ReadMarker(data, offset);
			Require(length <= remainingChars);

			switch (marker & 0xF0)
			{
				case 0x50: // ASCII
					Require(length <= data.Length - after);
					return Encoding.UTF8.GetString(data, after, length);
				case 0x60: // UTF-16BE; length counts code units
					Require(length <= (data.Length - after) / 2);
					return Encoding.BigEndianUnicode.GetString(data, after, length * 2);
				default:
					return string.Empty;
			}
		}

		private static void WriteStringObject(Stream stream, string value)
		{
			if (IsAscii(value))
			{
				WriteLengthMarker(stream, 0x50, value.Length);
				foreach (var c in value)
					stream.WriteByte((byte)c);
			}
			else
			{
				WriteLengthMarker(stream, 0x60, value.Length);
				foreach (var c in value)
				{
					stream.WriteByte((byte)(c >> 8));
					stream.WriteByte((byte)(c & 0xFF));
				}
			}
		}

		private static void WriteLengthMarker(Stream stream, int typeMarker, int length)
		{
			if (length <= 14)
			{
				stream.WriteByte((byte)(typeMarker | length));
			}
			else
			{
				stream.WriteByte((byte)(typeMarker | 0x0F));
				WriteIntObject(stream, length);
			}
		}

		private static void WriteIntObject(Stream stream, int value)
		{
			switch (value)
			{
				case <= 0xFF:
					stream.WriteByte(0x10);
					stream.WriteByte((byte)value);
					break;
				case <= 0xFFFF:
					stream.WriteByte(0x11);
					WriteBigEndian(stream, (ulong)value, 2);
					break;
				default:
					stream.WriteByte(0x12);
					WriteBigEndian(stream, (ulong)value, 4);
					break;
			}
		}

		private static void WriteBigEndian(Stream stream, ulong value, int bytes)
		{
			for (var i = bytes - 1; i >= 0; i--)
				stream.WriteByte((byte)((value >> (8 * i)) & 0xFF));
		}

		private static ulong ReadBigEndian(byte[] data, int offset, int bytes)
		{
			ulong value = 0;
			for (var i = 0; i < bytes; i++)
				value = (value << 8) | data[offset + i];
			return value;
		}

		private static bool IsAscii(string value)
		{
			foreach (var c in value)
				if (c > 0x7F)
					return false;
			return true;
		}
	}
}
