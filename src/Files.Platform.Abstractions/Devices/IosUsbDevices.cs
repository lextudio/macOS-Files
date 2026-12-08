// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Files.Platform.Abstractions.Devices
{
	/// <summary>An iPhone, iPad or iPod touch connected by cable.</summary>
	/// <param name="Id">Identifies the device while it stays connected (its USB location).</param>
	/// <param name="Name">The product name the device reports, such as "iPad".</param>
	/// <param name="IsPhone">Whether the device is phone sized (iPhone, iPod touch) rather than a tablet.</param>
	public sealed record ConnectedIosDevice(string Id, string Name, bool IsPhone);

	/// <summary>Finds the iOS devices in the USB tree that <c>ioreg -p IOUSB -l -w0</c> prints.</summary>
	public static class IosUsbDevices
	{
		private const string NodeMarker = "+-o ";

		/// <summary>Returns the iOS devices in <paramref name="ioregOutput"/>, in the order they are listed.</summary>
		public static IReadOnlyList<ConnectedIosDevice> Parse(string ioregOutput)
		{
			var devices = new List<ConnectedIosDevice>();
			string? node = null;
			string? product = null;
			string? location = null;
			var isIos = false;

			void Flush()
			{
				// Only iOS devices set SupportsIPhoneOS; hubs, disks and other peripherals do not
				if (isIos && !string.IsNullOrEmpty(product))
					devices.Add(new ConnectedIosDevice(location ?? node ?? product, product, IsPhoneName(product)));

				node = product = location = null;
				isIos = false;
			}

			foreach (var line in ioregOutput.Split('\n'))
			{
				var marker = line.IndexOf(NodeMarker, StringComparison.Ordinal);
				if (marker >= 0 && line.AsSpan(0, marker).Trim(" |").IsEmpty)
				{
					// "+-o iPad@00140000  <class IOUSBHostDevice, ...>" starts the next device
					Flush();
					var name = line[(marker + NodeMarker.Length)..];
					var end = name.IndexOf("  <", StringComparison.Ordinal);
					node = (end < 0 ? name : name[..end]).Trim();
					continue;
				}

				if (Property(line, "SupportsIPhoneOS") is { } supported)
					isIos = supported == "Yes";
				else if (Property(line, "USB Product Name") is { } productName)
					product = productName;
				else if (Property(line, "locationID") is { } locationId)
					location = locationId;
			}

			Flush();
			return devices;
		}

		private static bool IsPhoneName(string product)
			=> product.Contains("iPhone", StringComparison.OrdinalIgnoreCase) || product.Contains("iPod", StringComparison.OrdinalIgnoreCase);

		// Returns the value of a `"name" = value` line without the quotes around it, or null for any other line.
		// ioreg does not escape a quote inside a string, so only the outer pair is removed.
		private static string? Property(string line, string name)
		{
			var trimmed = line.AsSpan().TrimStart(" |");
			if (trimmed.Length < name.Length + 2 || trimmed[0] != '"' || !trimmed[1..].StartsWith(name, StringComparison.Ordinal) || trimmed[name.Length + 1] != '"')
				return null;

			var rest = trimmed[(name.Length + 2)..].TrimStart();
			if (!rest.StartsWith("="))
				return null;

			var value = rest[1..].Trim();
			return (value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value).ToString();
		}
	}
}
