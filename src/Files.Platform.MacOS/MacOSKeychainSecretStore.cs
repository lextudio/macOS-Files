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
	/// The keychain may deny or prompt for access when the process is not a signed, trusted app, and
	/// Security.framework may be missing; secrets then fall back to an in-memory map for the lifetime of the
	/// process and <see cref="IsPersistent"/> stays <see langword="false"/>. As in <c>SecretServiceStore</c>,
	/// the in-memory value always wins over the keychain copy, and a delete the keychain refused is
	/// remembered so the old copy is not read back.
	/// </remarks>
	public sealed class MacOSKeychainSecretStore : ISecretStore
	{
		private readonly IKeychain _keychain;
		private readonly ConcurrentDictionary<(string Resource, string Account), string> _memory = new();
		private readonly ConcurrentDictionary<(string Resource, string Account), byte> _tombstones = new();
		private readonly ConcurrentDictionary<(string Resource, string Account), object> _locks = new();

		/// <summary>Creates a store on the default (login) keychain.</summary>
		public MacOSKeychainSecretStore()
			: this(new NativeKeychain(0))
		{
		}

		/// <summary>Creates a store on a specific <c>SecKeychainRef</c>; used to test without touching the login keychain.</summary>
		internal MacOSKeychainSecretStore(nint keychain)
			: this(new NativeKeychain(keychain))
		{
		}

		internal MacOSKeychainSecretStore(IKeychain keychain) => _keychain = keychain;

		/// <inheritdoc/>
		public bool IsPersistent { get; private set; }

		/// <inheritdoc/>
		public Task SaveAsync(string resource, string account, string secret)
			=> Task.Run(() => Save(resource, account, secret));

		/// <inheritdoc/>
		public Task<string?> GetAsync(string resource, string account)
			=> Task.Run(() => Get(resource, account));

		/// <inheritdoc/>
		/// <returns><see langword="false"/> when nothing was deleted or when the keychain copy could not be removed (it is then hidden for this process).</returns>
		public Task<bool> DeleteAsync(string resource, string account)
			=> Task.Run(() => Delete(resource, account));

		private void Save(string resource, string account, string secret)
		{
			var key = (resource, account);
			lock (LockFor(key))
			{
				// Get prefers the in-memory value, so a failed update never lets the stale keychain secret win in this process.
				_memory[key] = secret;
				_tombstones.TryRemove(key, out _);

				var bytes = Encoding.UTF8.GetBytes(secret);
				try
				{
					IsPersistent = _keychain.TrySet(resource, account, bytes);
				}
				finally
				{
					Array.Clear(bytes);
				}
			}
		}

		private string? Get(string resource, string account)
		{
			var key = (resource, account);
			lock (LockFor(key))
			{
				if (_memory.TryGetValue(key, out var value))
					return value;

				if (_tombstones.ContainsKey(key))
				{
					// Retry the refused delete; until it succeeds the keychain copy stays hidden.
					if (_keychain.TryDelete(resource, account) is not KeychainDeleteResult.Failed)
						_tombstones.TryRemove(key, out _);
					return null;
				}

				var bytes = _keychain.TryGet(resource, account);
				if (bytes is null)
					return null;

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
		}

		private bool Delete(string resource, string account)
		{
			var key = (resource, account);
			lock (LockFor(key))
			{
				var removedMemory = _memory.TryRemove(key, out _);
				var result = _keychain.TryDelete(resource, account);
				if (result is KeychainDeleteResult.Failed)
				{
					_tombstones[key] = 0;
					return false;
				}

				_tombstones.TryRemove(key, out _);
				return removedMemory || result is KeychainDeleteResult.Deleted;
			}
		}

		private object LockFor((string, string) key) => _locks.GetOrAdd(key, static _ => new object());

		/// <summary>The keychain operations the store needs; replaced in tests.</summary>
		internal interface IKeychain
		{
			bool TrySet(string service, string account, ReadOnlySpan<byte> secret);

			byte[]? TryGet(string service, string account);

			KeychainDeleteResult TryDelete(string service, string account);
		}

		/// <summary>
		/// Security.framework, treated as an empty keychain that refuses writes when the framework or one of
		/// its symbols cannot be loaded.
		/// </summary>
		private sealed class NativeKeychain(nint keychain) : IKeychain
		{
			private volatile bool _unavailable;

			public bool TrySet(string service, string account, ReadOnlySpan<byte> secret)
			{
				if (_unavailable)
					return false;

				try
				{
					return MacOSKeychain.TrySet(service, account, secret, keychain);
				}
				catch (Exception ex) when (IsMissingFramework(ex))
				{
					_unavailable = true;
					return false;
				}
			}

			public byte[]? TryGet(string service, string account)
			{
				if (_unavailable)
					return null;

				try
				{
					return MacOSKeychain.TryGet(service, account, keychain);
				}
				catch (Exception ex) when (IsMissingFramework(ex))
				{
					_unavailable = true;
					return null;
				}
			}

			public KeychainDeleteResult TryDelete(string service, string account)
			{
				// Without the framework nothing can have been persisted, so there is nothing to hide.
				if (_unavailable)
					return KeychainDeleteResult.NotFound;

				try
				{
					return MacOSKeychain.TryDelete(service, account, keychain);
				}
				catch (Exception ex) when (IsMissingFramework(ex))
				{
					_unavailable = true;
					return KeychainDeleteResult.NotFound;
				}
			}

			private static bool IsMissingFramework(Exception ex)
				=> ex is TypeInitializationException or DllNotFoundException or EntryPointNotFoundException;
		}
	}
}
