// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Files.Platform.Abstractions.Devices;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// The iPhones and iPads connected by cable, which Finder lists in its sidebar. They are not file systems and
	/// cannot be browsed. Devices that only sync over Wi-Fi are not found.
	/// </summary>
	public static class MacOSIosDevices
	{
		// There is no notification without IOKit callbacks, so the USB tree is read again while someone listens
		private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
		private const int ReadTimeoutMilliseconds = 3000;

		private static readonly IosDeviceList list = CreateList();
		private static readonly object gate = new();
		private static EventHandler? changed;
		private static CancellationTokenSource? polling;

		/// <summary>Gets the devices found by the last look at the USB tree; empty until a listener is added.</summary>
		public static IReadOnlyList<ConnectedIosDevice> Devices => list.Devices;

		/// <summary>
		/// Raised on a worker thread when a device was connected or removed. The USB tree is watched only while
		/// this event has a listener.
		/// </summary>
		public static event EventHandler? Changed
		{
			add
			{
				lock (gate)
				{
					changed += value;
					if (polling is not null)
						return;

					polling = new CancellationTokenSource();
					var token = polling.Token;
					_ = Task.Run(() => PollAsync(token), token);
				}
			}
			remove
			{
				lock (gate)
				{
					changed -= value;
					if (changed is not null || polling is null)
						return;

					polling.Cancel();
					polling = null;
				}
			}
		}

		private static IosDeviceList CreateList()
		{
			var created = new IosDeviceList(ReadUsbTree);
			created.Changed += static (_, e) =>
			{
				EventHandler? handlers;
				lock (gate)
					handlers = changed;

				handlers?.Invoke(null, e);
			};

			return created;
		}

		private static async Task PollAsync(CancellationToken token)
		{
			try
			{
				using var timer = new PeriodicTimer(PollInterval);
				do
				{
					list.Refresh();
				}
				while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
			}
			catch (OperationCanceledException)
			{
			}
		}

		// Returns what ioreg printed about the iOS devices in the USB tree, or null when it could not be run or took
		// too long. Only the devices are asked for: the whole tree is some hundred kilobytes on every poll.
		internal static string? ReadUsbTree()
		{
			try
			{
				var startInfo = new ProcessStartInfo("/usr/sbin/ioreg")
				{
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					UseShellExecute = false,
				};
				startInfo.ArgumentList.Add("-p");
				startInfo.ArgumentList.Add("IOUSB");
				startInfo.ArgumentList.Add("-l");
				startInfo.ArgumentList.Add("-w0");
				startInfo.ArgumentList.Add("-r");
				startInfo.ArgumentList.Add("-k");
				startInfo.ArgumentList.Add("SupportsIPhoneOS");

				using var process = Process.Start(startInfo);
				if (process is null)
					return null;

				// Drain both pipes while waiting; reading them one after the other can deadlock on a full pipe
				var output = process.StandardOutput.ReadToEndAsync();
				_ = process.StandardError.ReadToEndAsync().ContinueWith(
					static error => _ = error.Exception, TaskContinuationOptions.OnlyOnFaulted);

				// The pipe can outlive ioreg when something else holds its write end, so the read has a limit too
				if (!process.WaitForExit(ReadTimeoutMilliseconds) || !output.Wait(ReadTimeoutMilliseconds))
				{
					process.Kill(entireProcessTree: true);
					return null;
				}

				return process.ExitCode == 0 ? output.Result : null;
			}
			catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or InvalidOperationException or NotSupportedException or AggregateException)
			{
				return null;
			}
		}
	}
}
