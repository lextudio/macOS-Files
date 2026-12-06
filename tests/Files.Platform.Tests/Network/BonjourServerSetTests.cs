// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Linq;
using Files.Platform.MacOS.Network;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Network
{
	[TestClass]
	public sealed class BonjourServerSetTests
	{
		[TestMethod]
		public void ListsAServerOnceItIsResolved()
		{
			var set = new BonjourServerSet("MacBook-Pro");

			Assert.IsTrue(set.Add("Office NAS", 4, "local."), "A new service must be resolved.");
			Assert.AreEqual(0, set.Servers.Count, "Not listed before it has a host.");

			Assert.IsTrue(set.Resolve("Office NAS", "local.", "office-nas.local.", 445));
			var server = set.Servers.Single();
			Assert.AreEqual("Office NAS", server.Name);
			Assert.AreEqual("smb://office-nas.local", server.Url, "The trailing dot is dropped and port 445 is implied.");
		}

		[TestMethod]
		public void KeepsANonStandardPortInTheUrl()
			=> Assert.AreEqual("smb://nas.local:4450", new BonjourServer("NAS", "nas.local", 4450).Url);

		[TestMethod]
		public void StaysUntilRemovedFromEveryInterface()
		{
			var set = new BonjourServerSet(null);
			Assert.IsTrue(set.Add("NAS", 4, "local."));
			Assert.IsFalse(set.Add("NAS", 17, "local."), "A second interface does not need another resolve.");
			set.Resolve("NAS", "local.", "nas.local.", 445);

			Assert.IsFalse(set.Remove("NAS", 4, "local."));
			Assert.AreEqual(1, set.Servers.Count);
			Assert.IsTrue(set.Remove("NAS", 17, "local."));
			Assert.AreEqual(0, set.Servers.Count);
			Assert.IsFalse(set.Resolve("NAS", "local.", "nas.local.", 445), "A late answer for a removed service is ignored.");
		}

		[TestMethod]
		public void LeavesOutThisMac()
		{
			var set = new BonjourServerSet("MacBook-Pro-3");
			set.Add("My Mac", 4, "local.");
			set.Resolve("My Mac", "local.", "macbook-pro-3.local.", 445);
			set.Add("Other Mac", 4, "local.");
			set.Resolve("Other Mac", "local.", "Mac-mini.local.", 445);

			CollectionAssert.AreEqual(new[] { "Other Mac" }, set.Servers.Select(server => server.Name).ToArray());
		}

		[TestMethod]
		public void SortsByName()
		{
			var set = new BonjourServerSet(null);
			foreach (var name in new[] { "beta", "Alpha", "gamma" })
			{
				set.Add(name, 1, "local.");
				set.Resolve(name, "local.", name + ".local.", 445);
			}

			CollectionAssert.AreEqual(new[] { "Alpha", "beta", "gamma" }, set.Servers.Select(server => server.Name).ToArray());
		}
	}
}
