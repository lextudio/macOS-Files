// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Text;
using System.Threading.Tasks;
using Files.Platform.Abstractions.Secrets;
using Files.Platform.MacOS.Native;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// <see cref="ISecretStore"/> on the macOS login Keychain through Security.framework.
	/// </summary>
	/// <remarks>
	/// The keychain may deny or prompt for access when the process is not a signed, trusted app; in that
	/// case secrets fall back to an in-memory map for the lifetime of the process and
	/// <see cref="IsPersistent"/> stays <see langword="false"/>.
	/// </remarks>
	public sealed class MacOSKeychainSecretStore : ISecretStore
	{
		private readonly ConcurrentDictionary<(string Resource, string Account), string> _memory = new();
		private readonly nint _keychain;

		/// <summary>Creates a store on the default (login) keychain.</summary>
		public MacOSKeychainSecretStore()
		{
		}

		/// <summary>Creates a store on a specific <c>SecKeychainRef</c>; used to test without touching the login keychain.</summary>
		internal MacOSKeychainSecretStore(nint keychain) => _keychain = keychain;

		/// <inheritdoc/>
		public bool IsPersistent { get; private set; }

		/// <inheritdoc/>
		public Task SaveAsync(string resource, string account, string secret)
			=> Task.Run(() => Save(resource, account, secret));

		/// <inheritdoc/>
		public Task<string?> GetAsync(string resource, string account)
			=> Task.Run(() => Get(resource, account));

		/// <inheritdoc/>
		public Task<bool> DeleteAsync(string resource, string account)
			=> Task.Run(() => Delete(resource, account));

		private void Save(string resource, string account, string secret)
		{
			_memory[(resource, account)] = secret;

			var bytes = Encoding.UTF8.GetBytes(secret);
			try
			{
				if (MacOSKeychain.TrySet(resource, account, bytes, _keychain))
					IsPersistent = true;
			}
			finally
			{
				Array.Clear(bytes);
			}
		}

		private string? Get(string resource, string account)
		{
			var bytes = MacOSKeychain.TryGet(resource, account, _keychain);
			if (bytes is not null)
			{
				try
				{
					IsPersistent = true;
					return Encoding.UTF8.GetString(bytes);
				}
				finally
				{
					Array.Clear(bytes);
				}
			}

			return _memory.TryGetValue((resource, account), out var value) ? value : null;
		}

		private bool Delete(string resource, string account)
		{
			var existedInMemory = _memory.TryRemove((resource, account), out _);
			var deletedFromKeychain = MacOSKeychain.TryDelete(resource, account, _keychain);
			return deletedFromKeychain || existedInMemory;
		}
	}
}
