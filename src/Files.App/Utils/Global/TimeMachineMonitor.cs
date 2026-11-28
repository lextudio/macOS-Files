// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;

namespace Files.App.Utils
{
	/// <summary>
	/// Follows the Time Machine backup state (<c>tmutil status</c>) and pushes it to the Time Machine drives in the sidebar.
	/// </summary>
	internal static class TimeMachineMonitor
	{
		private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
		private static readonly object gate = new();
		private static readonly List<(WeakReference<DriveItem> Item, string MountPoint)> items = [];
		private static bool started;

		public static void Register(DriveItem item, string mountPoint)
		{
			lock (gate)
			{
				items.RemoveAll(e => !e.Item.TryGetTarget(out var target) || ReferenceEquals(target, item));
				items.Add((new WeakReference<DriveItem>(item), mountPoint));

				if (started)
					return;
				started = true;
			}

			_ = Task.Run(RunAsync);
		}

		public static void StopBackup()
		{
			_ = Task.Run(() =>
			{
#if DESKTOP_MACOS
				Files.Platform.MacOS.MacOSTimeMachine.StopBackup();
#endif
				Refresh();
			});
		}

		private static async Task RunAsync()
		{
			using var timer = new PeriodicTimer(PollInterval);
			do
			{
				try { Refresh(); }
				catch (Exception ex) { App.Logger.LogWarning(ex, "Time Machine status could not be read"); }
			}
			while (await timer.WaitForNextTickAsync());
		}

		private static void Refresh()
		{
#if DESKTOP_MACOS
			List<(DriveItem Item, string MountPoint)> targets = [];
			lock (gate)
			{
				items.RemoveAll(e => !e.Item.TryGetTarget(out _));
				foreach (var (reference, mountPoint) in items)
					if (reference.TryGetTarget(out var item))
						targets.Add((item, mountPoint));
			}

			if (targets.Count == 0)
				return;

			var status = Files.Platform.MacOS.MacOSTimeMachine.GetStatus();
			_ = MainWindow.Instance.DispatcherQueue.EnqueueOrInvokeAsync(() =>
			{
				foreach (var (item, mountPoint) in targets)
					item.ApplyBackupStatus(status.Running && status.MountPoint == mountPoint, status.Percent);
			});
#endif
		}
	}
}
