// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Files.Platform.Abstractions.Volumes;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Reads Time Machine state through <c>tmutil</c>: which volumes are backup destinations and
	/// whether a backup is running (so the sidebar can show the Time Machine icon and progress).
	/// </summary>
	public static class MacOSTimeMachine
	{
		private static readonly TimeMachineReader reader = new(Run, static () => DateTimeOffset.UtcNow);

		/// <summary>Returns the mount points of the configured Time Machine destinations that are mounted.</summary>
		public static IReadOnlyList<string> GetDestinationMountPoints() => reader.GetDestinationMountPoints();

		/// <summary>Returns the current backup status (running, fraction done and destination).</summary>
		public static TimeMachineStatus GetStatus() => reader.GetStatus();

		/// <summary>Stops the backup that is running (<c>tmutil stopbackup</c>).</summary>
		public static void StopBackup() => reader.StopBackup();

		private static string Run(string verb)
		{
			try
			{
				var startInfo = new ProcessStartInfo("/usr/bin/tmutil")
				{
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					UseShellExecute = false,
				};
				startInfo.ArgumentList.Add(verb);

				using var process = Process.Start(startInfo);
				if (process is null)
					return string.Empty;

				// Drain both pipes concurrently; reading them one after the other can deadlock on a full pipe
				var output = process.StandardOutput.ReadToEndAsync();
				_ = process.StandardError.ReadToEndAsync();

				// A hung tmutil must not block the poll loop
				if (!process.WaitForExit(3000))
				{
					try
					{
						process.Kill(entireProcessTree: true);
					}
					catch (Exception killException) when (killException is InvalidOperationException or NotSupportedException)
					{
					}

					return output.Wait(TimeSpan.FromMilliseconds(500)) ? output.Result : string.Empty;
				}

				return output.GetAwaiter().GetResult();
			}
			catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException)
			{
				return string.Empty;
			}
		}
	}
}
