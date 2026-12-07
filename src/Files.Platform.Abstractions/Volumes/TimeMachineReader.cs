// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Files.Platform.Abstractions.Volumes
{
	/// <summary>
	/// Reads Time Machine state through a <c>tmutil</c> runner. The runner is passed in so the logic can be tested
	/// without Time Machine.
	/// </summary>
	/// <param name="runTmutil">Runs <c>tmutil</c> with one verb and returns what it printed, or null when it failed.</param>
	/// <param name="now">The clock the destination cache uses.</param>
	public sealed class TimeMachineReader(Func<string, string?> runTmutil, Func<DateTimeOffset> now)
	{
		/// <summary>
		/// How long the destination list is reused. Every drive asks for it while the drives load, and one answer
		/// serves them all; a destination added in System Settings shows up when the drives are next loaded.
		/// </summary>
		public static readonly TimeSpan DestinationLifetime = TimeSpan.FromSeconds(10);

		private readonly object gate = new();
		private IReadOnlyList<string>? destinations;
		private DateTimeOffset destinationsReadAt;

		/// <summary>Returns the mount points of the configured Time Machine destinations that are mounted.</summary>
		public IReadOnlyList<string> GetDestinationMountPoints()
		{
			lock (gate)
			{
				var time = now();
				if (destinations is null || time < destinationsReadAt || time - destinationsReadAt >= DestinationLifetime)
				{
					destinations = TimeMachineOutput.ParseDestinationMountPoints(runTmutil("destinationinfo") ?? string.Empty);
					destinationsReadAt = time;
				}

				return destinations;
			}
		}

		/// <summary>Returns the current backup status (running, fraction done and destination).</summary>
		public TimeMachineStatus GetStatus()
			=> TimeMachineOutput.ParseStatus(runTmutil("status") ?? string.Empty);

		/// <summary>Asks Time Machine to stop the backup that is running.</summary>
		/// <returns>
		/// False when the request failed and a backup is still running. A failed request with no backup left is not
		/// a failure: the backup ended on its own first.
		/// </returns>
		public bool StopBackup()
			=> runTmutil("stopbackup") is not null || !GetStatus().Running;
	}
}
