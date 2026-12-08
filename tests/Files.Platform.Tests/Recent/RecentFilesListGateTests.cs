// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.Platform.Abstractions.Recent;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Specialized;

namespace Files.Platform.Tests.Recent
{
	/// <summary>
	/// "Disabled ⇒ the recent files list stays empty": while the GNOME privacy switch forbids
	/// recording, no store change may populate the widget — not even a Changed/Reset from an
	/// external write to the shared <c>recently-used.xbel</c>. The Files.App view model cannot be
	/// unit tested here (WinUI), so it delegates this decision to <see cref="RecentFilesListGate"/>.
	/// </summary>
	[TestClass]
	public sealed class RecentFilesListGateTests
	{
		[TestMethod]
		public void Disabled_EveryStoreChange_ClearsAndIgnores()
		{
			foreach (var change in Enum.GetValues<NotifyCollectionChangedAction>())
			{
				Assert.AreEqual(
					RecentFilesListAction.ClearAndIgnore,
					RecentFilesListGate.Decide(shouldRecordRecentFiles: false, change),
					$"{change} must not populate the list while the privacy switch is off.");
			}
		}

		[TestMethod]
		public void Enabled_StoreChanges_AreApplied()
		{
			Assert.AreEqual(
				RecentFilesListAction.Apply,
				RecentFilesListGate.Decide(shouldRecordRecentFiles: true, NotifyCollectionChangedAction.Reset));

			Assert.AreEqual(
				RecentFilesListAction.Apply,
				RecentFilesListGate.Decide(shouldRecordRecentFiles: true, NotifyCollectionChangedAction.Add));
		}
	}
}
