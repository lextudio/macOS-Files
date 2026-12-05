// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Files.Platform.MacOS;
using Files.Platform.MacOS.Native;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Secrets
{
	[TestClass]
	public sealed class MacOSKeychainSecretStoreTests
	{
		[TestMethod]
		public async Task GetReturnsTheNewSecretWhenTheKeychainRefusesTheUpdate()
		{
			var keychain = new FakeKeychain();
			var store = new MacOSKeychainSecretStore(keychain);
			await store.SaveAsync("ftp://host", "user", "old");

			keychain.RefuseWrites = true;
			await store.SaveAsync("ftp://host", "user", "new");

			Assert.AreEqual("new", await store.GetAsync("ftp://host", "user"));
			Assert.IsFalse(store.IsPersistent);
		}

		[TestMethod]
		public async Task GetReadsTheKeychainWhenNothingIsInMemory()
		{
			var keychain = new FakeKeychain();
			keychain.Items[("ftp://host", "user")] = "persisted";
			var store = new MacOSKeychainSecretStore(keychain);

			Assert.AreEqual("persisted", await store.GetAsync("ftp://host", "user"));
			Assert.IsTrue(store.IsPersistent);
		}

		[TestMethod]
		public async Task ADeleteTheKeychainRefusesDoesNotBringTheSecretBack()
		{
			var keychain = new FakeKeychain();
			var store = new MacOSKeychainSecretStore(keychain);
			await store.SaveAsync("ftp://host", "user", "secret");

			keychain.RefuseDeletes = true;
			Assert.IsFalse(await store.DeleteAsync("ftp://host", "user"));
			Assert.IsNull(await store.GetAsync("ftp://host", "user"));

			// The next Get retries the delete; once it succeeds the item is really gone.
			keychain.RefuseDeletes = false;
			Assert.IsNull(await store.GetAsync("ftp://host", "user"));
			Assert.AreEqual(0, keychain.Items.Count);
		}

		[TestMethod]
		public async Task SaveAfterARefusedDeleteMakesTheSecretVisibleAgain()
		{
			var keychain = new FakeKeychain { RefuseDeletes = true };
			var store = new MacOSKeychainSecretStore(keychain);
			await store.SaveAsync("ftp://host", "user", "first");
			await store.DeleteAsync("ftp://host", "user");

			await store.SaveAsync("ftp://host", "user", "second");

			Assert.AreEqual("second", await store.GetAsync("ftp://host", "user"));
		}

		[TestMethod]
		public async Task DeleteReportsWhetherAnythingWasRemoved()
		{
			var keychain = new FakeKeychain();
			var store = new MacOSKeychainSecretStore(keychain);

			Assert.IsFalse(await store.DeleteAsync("ftp://host", "user"));

			await store.SaveAsync("ftp://host", "user", "secret");
			Assert.IsTrue(await store.DeleteAsync("ftp://host", "user"));
			Assert.IsNull(await store.GetAsync("ftp://host", "user"));
		}

		private sealed class FakeKeychain : MacOSKeychainSecretStore.IKeychain
		{
			public Dictionary<(string, string), string> Items { get; } = [];

			public bool RefuseWrites { get; set; }

			public bool RefuseDeletes { get; set; }

			public bool TrySet(string service, string account, ReadOnlySpan<byte> secret)
			{
				if (RefuseWrites)
					return false;

				Items[(service, account)] = System.Text.Encoding.UTF8.GetString(secret);
				return true;
			}

			public byte[]? TryGet(string service, string account)
				=> Items.TryGetValue((service, account), out var value) ? System.Text.Encoding.UTF8.GetBytes(value) : null;

			public KeychainDeleteResult TryDelete(string service, string account)
			{
				if (RefuseDeletes)
					return KeychainDeleteResult.Failed;

				return Items.Remove((service, account)) ? KeychainDeleteResult.Deleted : KeychainDeleteResult.NotFound;
			}
		}
	}
}
