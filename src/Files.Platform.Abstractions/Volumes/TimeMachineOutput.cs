// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Files.Platform.Abstractions.Volumes
{
	/// <summary>
	/// A snapshot of <c>tmutil status</c>.
	/// </summary>
	/// <param name="Running">A backup session is running.</param>
	/// <param name="Percent">Fraction of the current backup that is done (0 when the output has none).</param>
	/// <param name="MountPoint">The backup destination's mount point, if the output names one.</param>
	public sealed record TimeMachineStatus(bool Running, double Percent, string? MountPoint)
	{
		/// <summary>A status that means no backup is running.</summary>
		public static TimeMachineStatus Idle { get; } = new(false, 0, null);
	}

	/// <summary>
	/// Parses the text <c>tmutil</c> prints. Kept free of process launching so it can be tested anywhere.
	/// </summary>
	public static class TimeMachineOutput
	{
		/// <summary>Reads the <c>Mount Point :</c> lines of <c>tmutil destinationinfo</c>.</summary>
		public static IReadOnlyList<string> ParseDestinationMountPoints(string output)
		{
			var result = new List<string>();
			foreach (var line in Split(output))
			{
				var trimmed = line.TrimStart();
				if (!trimmed.StartsWith("Mount Point", StringComparison.Ordinal))
					continue;

				var separator = line.IndexOf(':');
				if (separator < 0)
					continue;

				var mountPoint = line[(separator + 1)..].Trim();
				if (mountPoint.Length > 0 && !result.Contains(mountPoint))
					result.Add(mountPoint);
			}

			return result;
		}

		/// <summary>Reads <c>Running</c>, <c>Percent</c> and <c>DestinationMountPoint</c> from <c>tmutil status</c>.</summary>
		public static TimeMachineStatus ParseStatus(string output)
		{
			var running = false;
			var percent = 0d;
			string? mountPoint = null;

			foreach (var line in Split(output))
			{
				var trimmed = line.Trim();
				if (trimmed.StartsWith("Running =", StringComparison.Ordinal))
					running = trimmed.TrimEnd(';').Trim().EndsWith('1');
				else if (trimmed.StartsWith("Percent =", StringComparison.Ordinal))
					percent = Math.Max(0d, ParseValue(trimmed));
				else if (trimmed.StartsWith("DestinationMountPoint =", StringComparison.Ordinal))
					mountPoint = Value(trimmed);
			}

			return new TimeMachineStatus(running, percent, mountPoint);
		}

		private static IEnumerable<string> Split(string output)
			=> output.Split('\n');

		private static double ParseValue(string line)
			=> double.TryParse(Value(line), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0d;

		private static string? Value(string line)
		{
			var separator = line.IndexOf('=');
			return separator < 0 ? null : line[(separator + 1)..].Trim().Trim('"', ';').Trim();
		}
	}
}
