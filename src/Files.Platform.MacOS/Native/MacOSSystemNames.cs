// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;

namespace Files.Platform.MacOS.Native
{
	/// <summary>Reads this Mac's names from SystemConfiguration, in process.</summary>
	public static unsafe partial class MacOSSystemNames
	{
		private const string SystemConfiguration = "/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration";
		private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
		private const uint CFStringEncodingUTF8 = 0x08000100;

		// The names are short, but the computer name is free text: leave room for a long one.
		private const int BufferSize = 1024;

		[LibraryImport(SystemConfiguration)]
		private static partial nint SCDynamicStoreCopyComputerName(nint store, uint* nameEncoding);

		[LibraryImport(SystemConfiguration)]
		private static partial nint SCDynamicStoreCopyLocalHostName(nint store);

		[LibraryImport(CoreFoundation)]
		[return: MarshalAs(UnmanagedType.U1)]
		private static partial bool CFStringGetCString(nint theString, byte* buffer, nint bufferSize, uint encoding);

		[LibraryImport(CoreFoundation)]
		private static partial void CFRelease(nint cf);

		/// <summary>
		/// The user-visible computer name (System Settings &gt; General &gt; About &gt; Name, what
		/// <c>scutil --get ComputerName</c> prints), or null when it is not set or cannot be read.
		/// </summary>
		public static string? GetComputerName()
			=> Read(static () => SCDynamicStoreCopyComputerName(0, null));

		/// <summary>
		/// The name this Mac uses on Bonjour (System Settings &gt; General &gt; Sharing &gt; Local hostname, without
		/// ".local"), or null when it is not set or cannot be read.
		/// </summary>
		public static string? GetLocalHostName()
			=> Read(static () => SCDynamicStoreCopyLocalHostName(0));

		// Both functions follow the Copy rule: the returned CFString is ours to release.
		private static string? Read(Func<nint> copyName)
		{
			try
			{
				var name = copyName();
				if (name == 0)
					return null;

				try
				{
					var buffer = stackalloc byte[BufferSize];
					var text = CFStringGetCString(name, buffer, BufferSize, CFStringEncodingUTF8) ? Marshal.PtrToStringUTF8((nint)buffer)?.Trim() : null;
					return string.IsNullOrEmpty(text) ? null : text;
				}
				finally
				{
					CFRelease(name);
				}
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return null;
			}
		}
	}
}
