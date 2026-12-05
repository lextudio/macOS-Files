// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Files.Platform.MacOS.Native
{
	/// <summary>The outcome of deleting a keychain item.</summary>
	internal enum KeychainDeleteResult
	{
		/// <summary>The item was removed.</summary>
		Deleted,

		/// <summary>There was no such item.</summary>
		NotFound,

		/// <summary>The item could not be removed, for example because access was denied.</summary>
		Failed,
	}

	/// <summary>
	/// Generic-password items in a keychain through Security.framework (<c>SecItem*</c>). Secrets stay in
	/// memory buffers and are never passed on a command line.
	/// </summary>
	/// <remarks>
	/// The static initializer loads the frameworks and their exported constants, so the first call throws
	/// <see cref="TypeInitializationException"/> when they are missing.
	/// </remarks>
	internal static unsafe partial class MacOSKeychain
	{
		private const string SecurityPath = "/System/Library/Frameworks/Security.framework/Security";
		private const string CoreFoundationPath = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
		private const uint Utf8Encoding = 0x08000100; // kCFStringEncodingUTF8

		private const int ErrSecSuccess = 0;
		private const int ErrSecDuplicateItem = -25299;
		private const int ErrSecItemNotFound = -25300;

		private static readonly nint Security = NativeLibrary.Load(SecurityPath);
		private static readonly nint CoreFoundation = NativeLibrary.Load(CoreFoundationPath);

		// Constants exported by the frameworks (each is a pointer-sized variable holding a CFTypeRef).
		private static readonly nint KClass = Constant(Security, "kSecClass");
		private static readonly nint KClassGenericPassword = Constant(Security, "kSecClassGenericPassword");
		private static readonly nint KService = Constant(Security, "kSecAttrService");
		private static readonly nint KAccount = Constant(Security, "kSecAttrAccount");
		private static readonly nint KValueData = Constant(Security, "kSecValueData");
		private static readonly nint KReturnData = Constant(Security, "kSecReturnData");
		private static readonly nint KMatchLimit = Constant(Security, "kSecMatchLimit");
		private static readonly nint KMatchLimitOne = Constant(Security, "kSecMatchLimitOne");
		private static readonly nint KMatchSearchList = Constant(Security, "kSecMatchSearchList");
		private static readonly nint KUseKeychain = Constant(Security, "kSecUseKeychain");
		private static readonly nint KTrue = Constant(CoreFoundation, "kCFBooleanTrue");

		// The callback tables are structs: the exported symbol address itself is what CoreFoundation expects.
		private static readonly nint KeyCallBacks = NativeLibrary.GetExport(CoreFoundation, "kCFTypeDictionaryKeyCallBacks");
		private static readonly nint ValueCallBacks = NativeLibrary.GetExport(CoreFoundation, "kCFTypeDictionaryValueCallBacks");
		private static readonly nint ArrayCallBacks = NativeLibrary.GetExport(CoreFoundation, "kCFTypeArrayCallBacks");

		/// <summary>Adds the item, or replaces its secret when it already exists.</summary>
		/// <param name="keychain">A <c>SecKeychainRef</c> to use instead of the default keychain, or 0.</param>
		public static bool TrySet(string service, string account, ReadOnlySpan<byte> secret, nint keychain = 0)
		{
			var data = CreateData(secret);
			if (data == 0)
				return false;

			var scope = new Scope();
			try
			{
				var add = Dictionary(scope, (KClass, KClassGenericPassword), (KService, scope.String(service)), (KAccount, scope.String(account)), (KValueData, data),
					keychain != 0 ? (KUseKeychain, keychain) : default);
				var status = SecItemAdd(add, 0);
				if (status == ErrSecDuplicateItem)
				{
					var update = Dictionary(scope, (KValueData, data));
					status = SecItemUpdate(Query(scope, service, account, keychain), update);
				}

				return status == ErrSecSuccess;
			}
			finally
			{
				CFRelease(data);
				scope.Dispose();
			}
		}

		/// <summary>Reads the secret, or null when there is none or it cannot be read.</summary>
		public static byte[]? TryGet(string service, string account, nint keychain = 0)
		{
			var scope = new Scope();
			try
			{
				var query = Dictionary(scope, (KClass, KClassGenericPassword), (KService, scope.String(service)), (KAccount, scope.String(account)),
					(KReturnData, KTrue), (KMatchLimit, KMatchLimitOne), keychain != 0 ? (KMatchSearchList, scope.Array(keychain)) : default);
				if (SecItemCopyMatching(query, out var result) != ErrSecSuccess || result == 0)
					return null;

				try
				{
					var length = (int)CFDataGetLength(result);
					return new ReadOnlySpan<byte>(CFDataGetBytePtr(result), length).ToArray();
				}
				finally
				{
					CFRelease(result);
				}
			}
			finally
			{
				scope.Dispose();
			}
		}

		/// <summary>Deletes the item.</summary>
		public static KeychainDeleteResult TryDelete(string service, string account, nint keychain = 0)
		{
			var scope = new Scope();
			try
			{
				return SecItemDelete(Query(scope, service, account, keychain)) switch
				{
					ErrSecSuccess => KeychainDeleteResult.Deleted,
					ErrSecItemNotFound => KeychainDeleteResult.NotFound,
					_ => KeychainDeleteResult.Failed,
				};
			}
			finally
			{
				scope.Dispose();
			}
		}

		private static nint Query(Scope scope, string service, string account, nint keychain)
			=> Dictionary(scope, (KClass, KClassGenericPassword), (KService, scope.String(service)), (KAccount, scope.String(account)),
				keychain != 0 ? (KMatchSearchList, scope.Array(keychain)) : default);

		private static nint Constant(nint library, string name) => *(nint*)NativeLibrary.GetExport(library, name);

		private static nint CreateData(ReadOnlySpan<byte> bytes)
		{
			fixed (byte* p = bytes)
				return CFDataCreate(0, p, bytes.Length);
		}

		/// <summary>Builds a CFDictionary from key/value pairs; an all-zero pair is skipped.</summary>
		private static nint Dictionary(Scope scope, params (nint Key, nint Value)[] pairs)
		{
			Span<nint> keys = stackalloc nint[pairs.Length];
			Span<nint> values = stackalloc nint[pairs.Length];
			var count = 0;
			foreach (var (key, value) in pairs)
			{
				if (key == 0)
					continue;

				keys[count] = key;
				values[count] = value;
				count++;
			}

			fixed (nint* k = keys)
			fixed (nint* v = values)
				return scope.Track(CFDictionaryCreate(0, k, v, count, KeyCallBacks, ValueCallBacks));
		}

		/// <summary>Releases the CoreFoundation objects created for one call.</summary>
		private sealed class Scope : IDisposable
		{
			private readonly System.Collections.Generic.List<nint> _objects = [];

			public nint Track(nint obj)
			{
				if (obj != 0)
					_objects.Add(obj);
				return obj;
			}

			public nint String(string value)
			{
				var bytes = Encoding.UTF8.GetBytes(value);
				fixed (byte* p = bytes)
					return Track(CFStringCreateWithBytes(0, p, bytes.Length, Utf8Encoding, 0));
			}

			public nint Array(nint item)
			{
				var items = stackalloc nint[1] { item };
				return Track(CFArrayCreate(0, items, 1, ArrayCallBacks));
			}

			public void Dispose()
			{
				foreach (var obj in _objects)
					CFRelease(obj);
				_objects.Clear();
			}
		}

		[LibraryImport(SecurityPath)]
		private static partial int SecItemAdd(nint attributes, nint result);

		[LibraryImport(SecurityPath)]
		private static partial int SecItemUpdate(nint query, nint attributesToUpdate);

		[LibraryImport(SecurityPath)]
		private static partial int SecItemCopyMatching(nint query, out nint result);

		[LibraryImport(SecurityPath)]
		private static partial int SecItemDelete(nint query);

		[LibraryImport(CoreFoundationPath)]
		private static partial void CFRelease(nint obj);

		[LibraryImport(CoreFoundationPath)]
		private static partial nint CFDataCreate(nint allocator, byte* bytes, nint length);

		[LibraryImport(CoreFoundationPath)]
		private static partial nint CFDataGetLength(nint data);

		[LibraryImport(CoreFoundationPath)]
		private static partial byte* CFDataGetBytePtr(nint data);

		[LibraryImport(CoreFoundationPath)]
		private static partial nint CFStringCreateWithBytes(nint allocator, byte* bytes, nint length, uint encoding, byte isExternalRepresentation);

		[LibraryImport(CoreFoundationPath)]
		private static partial nint CFArrayCreate(nint allocator, nint* values, nint count, nint callbacks);

		[LibraryImport(CoreFoundationPath)]
		private static partial nint CFDictionaryCreate(nint allocator, nint* keys, nint* values, nint count, nint keyCallbacks, nint valueCallbacks);
	}
}
