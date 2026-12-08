// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Files.Platform.Abstractions.Devices
{
	/// <summary>
	/// The connected iOS devices as of the last look at the USB tree. The reader is passed in so the logic can be
	/// tested without devices.
	/// </summary>
	/// <param name="readUsbTree">Returns the <c>ioreg</c> output, or null when it could not be read.</param>
	public sealed class IosDeviceList(Func<string?> readUsbTree)
	{
		private readonly object gate = new();
		private IReadOnlyList<ConnectedIosDevice> devices = [];

		/// <summary>Raised by <see cref="Refresh"/>, on its thread, when a device was connected or removed.</summary>
		public event EventHandler? Changed;

		/// <summary>Gets the devices found by the last <see cref="Refresh"/>.</summary>
		public IReadOnlyList<ConnectedIosDevice> Devices
		{
			get
			{
				lock (gate)
					return devices;
			}
		}

		/// <summary>Reads the USB tree again and returns whether the devices changed.</summary>
		public bool Refresh()
		{
			// A failed read says nothing about the devices, so the last answer stands
			if (readUsbTree() is not { } tree)
				return false;

			var found = IosUsbDevices.Parse(tree);
			lock (gate)
			{
				if (found.SequenceEqual(devices))
					return false;

				devices = found;
			}

			Changed?.Invoke(this, EventArgs.Empty);
			return true;
		}
	}
}
