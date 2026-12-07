// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;

namespace Files.App.Utils
{
	/// <summary>
	/// Follows the Time Machine backup state (<c>tmutil status</c>) and pushes it to the Time Machine drives in the
	/// sidebar. It polls only while such a drive is mounted.
	/// </summary>
	internal static class TimeMachineMonitor
	{
		private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
		private static readonly object gate = new();
		private static readonly TimeMachineWatchList<DriveItem> watched = new();
		private static bool polling;

		public static void Register(DriveItem item, string mountPoint)
		{
			lock (gate)
			{
				watched.Add(item, mountPoint);

				if (polling)
					return;
				polling = true;
			}

			_ = Task.Run(PollAsync);
		}

		public static void StopBackup()
		{
			_ = Task.Run(() =>
			{
#if DESKTOP_MACOS
				Files.Platform.MacOS.MacOSTimeMachine.StopBackup();
#endif
				// The button keeps spinning until tmutil reports the backup stopped
				TryRefresh();
			});
		}

		private static async Task PollAsync()
		{
			using var timer = new PeriodicTimer(PollInterval);
			while (TryRefresh() && await timer.WaitForNextTickAsync())
			{
			}
		}

		// Returns false once no destination is left, which ends the poll loop.
		private static bool TryRefresh()
		{
			IReadOnlyList<(DriveItem Item, string MountPoint)> targets;
			lock (gate)
			{
				targets = watched.Prune(SystemIO.Directory.Exists);
				if (targets.Count == 0)
				{
					polling = false;
					return false;
				}
			}

#if DESKTOP_MACOS
			try
			{
				var status = Files.Platform.MacOS.MacOSTimeMachine.GetStatus();
				_ = MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(() =>
				{
					foreach (var (item, mountPoint) in targets)
						item.ApplyBackupStatus(status.Running && status.MountPoint == mountPoint, status.Percent);
				});
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning(ex, "Time Machine status could not be read");
			}
#endif

			return true;
		}
	}
}
