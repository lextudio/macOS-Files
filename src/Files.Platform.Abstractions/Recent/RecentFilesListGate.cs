// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Specialized;

namespace Files.Platform.Abstractions.Recent
{
	/// <summary>
	/// What a recent files widget should do with a change from the recent files store.
	/// </summary>
	public enum RecentFilesListAction
	{
		/// <summary>Apply the change to the visible list.</summary>
		Apply,

		/// <summary>Empty the visible list and ignore the change (the privacy switch is off).</summary>
		ClearAndIgnore,
	}

	/// <summary>
	/// The gating decision for showing recently used files, extracted from the recent files widget
	/// view model so it can be unit tested without a UI framework. While the session privacy switch
	/// (<see cref="IRecentFilesPrivacy"/>, GNOME: <c>org.gnome.desktop.privacy remember-recent-files</c>)
	/// forbids recording, the widget must not display entries — including ones other applications
	/// wrote to the shared store while the switch stayed off.
	/// </summary>
	public static class RecentFilesListGate
	{
		/// <summary>
		/// Decides what to do with a store change: when recording is forbidden, every change
		/// (Reset, Add, Move, Remove) empties the visible list instead of being applied.
		/// </summary>
		/// <param name="shouldRecordRecentFiles">The session preference (<see cref="IRecentFilesPrivacy.ShouldRecordRecentFiles"/>).</param>
		/// <param name="change">The store change the widget received; every action gates alike.</param>
		public static RecentFilesListAction Decide(bool shouldRecordRecentFiles, NotifyCollectionChangedAction change)
		{
			_ = change;
			return shouldRecordRecentFiles ? RecentFilesListAction.Apply : RecentFilesListAction.ClearAndIgnore;
		}
	}
}
