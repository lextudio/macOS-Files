// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Files.App.Utils
{
	/// <summary>
	/// The Time Machine destinations whose backup state is being followed. Items are held weakly, and an entry goes
	/// away with its item or its volume, so the list empties once nothing is left to update.
	/// </summary>
	internal sealed class TimeMachineWatchList<T> where T : class
	{
		private readonly List<(WeakReference<T> Item, string MountPoint)> entries = [];

		/// <summary>Follows <paramref name="item"/>, replacing an earlier registration of the same item.</summary>
		public void Add(T item, string mountPoint)
		{
			entries.RemoveAll(e => !e.Item.TryGetTarget(out var target) || ReferenceEquals(target, item));
			entries.Add((new WeakReference<T>(item), mountPoint));
		}

		/// <summary>
		/// Returns the items still to update, after dropping the ones that were collected or whose volume is gone.
		/// </summary>
		public IReadOnlyList<(T Item, string MountPoint)> Prune(Func<string, bool> isMounted)
		{
			var alive = new List<(T Item, string MountPoint)>();
			entries.RemoveAll(e =>
			{
				if (!e.Item.TryGetTarget(out var target) || !isMounted(e.MountPoint))
					return true;

				alive.Add((target, e.MountPoint));
				return false;
			});

			return alive;
		}
	}
}
