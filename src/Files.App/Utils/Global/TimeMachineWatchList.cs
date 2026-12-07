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
		private readonly List<(long Id, WeakReference<T> Item, string MountPoint)> entries = [];
		private long lastId;

		/// <summary>Whether nothing is followed any more.</summary>
		public bool IsEmpty
			=> entries.Count == 0;

		/// <summary>Follows <paramref name="item"/>, replacing an earlier registration of the same item.</summary>
		public void Add(T item, string mountPoint)
		{
			entries.RemoveAll(e => !e.Item.TryGetTarget(out var target) || ReferenceEquals(target, item));
			entries.Add((++lastId, new WeakReference<T>(item), mountPoint));
		}

		/// <summary>Returns the registrations whose item is still alive, after dropping the collected ones.</summary>
		public IReadOnlyList<(long Id, T Item, string MountPoint)> Snapshot()
		{
			var alive = new List<(long Id, T Item, string MountPoint)>();
			entries.RemoveAll(e =>
			{
				if (!e.Item.TryGetTarget(out var target))
					return true;

				alive.Add((e.Id, target, e.MountPoint));
				return false;
			});

			return alive;
		}

		/// <summary>
		/// Drops the registrations with these ids, for volumes found gone since <see cref="Snapshot"/>. An item
		/// registered again in the meantime has a new id and stays.
		/// </summary>
		public void Remove(IReadOnlyCollection<long> ids)
		{
			if (ids.Count > 0)
				entries.RemoveAll(e => ids.Contains(e.Id));
		}
	}
}
