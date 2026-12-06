// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Runtime.InteropServices;

namespace Files.Platform.MacOS.Native
{
	/// <summary>
	/// The DNS Service Discovery (Bonjour) C API from <c>dns_sd.h</c> in libSystem, and <c>poll</c> to wait on its socket.
	/// </summary>
	internal static unsafe partial class MacOSDnsSd
	{
		private const string LibSystem = "/usr/lib/libSystem.B.dylib";

		public const uint FlagsMoreComing = 0x1;
		public const uint FlagsAdd = 0x2;
		public const uint FlagsShareConnection = 0x4000;

		public const short PollIn = 0x1;

		[StructLayout(LayoutKind.Sequential)]
		public struct PollFd
		{
			public int Fd;
			public short Events;
			public short Revents;
		}

		[LibraryImport(LibSystem)]
		public static partial int DNSServiceCreateConnection(out nint sdRef);

		/// <summary>With <see cref="FlagsShareConnection"/>, <paramref name="sdRef"/> holds the shared connection on input.</summary>
		[LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
		public static partial int DNSServiceBrowse(
			ref nint sdRef, uint flags, uint interfaceIndex, string regtype, string? domain,
			delegate* unmanaged<nint, uint, uint, int, byte*, byte*, byte*, nint, void> callBack, nint context);

		[LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
		public static partial int DNSServiceResolve(
			ref nint sdRef, uint flags, uint interfaceIndex, string name, string regtype, string domain,
			delegate* unmanaged<nint, uint, uint, int, byte*, byte*, ushort, ushort, byte*, nint, void> callBack, nint context);

		[LibraryImport(LibSystem)]
		public static partial int DNSServiceRefSockFD(nint sdRef);

		[LibraryImport(LibSystem)]
		public static partial int DNSServiceProcessResult(nint sdRef);

		[LibraryImport(LibSystem)]
		public static partial void DNSServiceRefDeallocate(nint sdRef);

		[LibraryImport(LibSystem, SetLastError = true)]
		public static partial int poll(PollFd* fds, uint nfds, int timeout);

		private const string SystemConfiguration = "/System/Library/Frameworks/SystemConfiguration.framework/SystemConfiguration";
		private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
		private const uint CFStringEncodingUTF8 = 0x08000100;

		[LibraryImport(SystemConfiguration)]
		private static partial nint SCDynamicStoreCopyLocalHostName(nint store);

		[LibraryImport(CoreFoundation)]
		[return: MarshalAs(UnmanagedType.U1)]
		private static partial bool CFStringGetCString(nint theString, byte* buffer, nint bufferSize, uint encoding);

		[LibraryImport(CoreFoundation)]
		private static partial void CFRelease(nint cf);

		/// <summary>
		/// The name this Mac uses on Bonjour (System Settings > General > Sharing > Local hostname, without ".local"),
		/// or null when it cannot be read.
		/// </summary>
		public static string? GetLocalHostName()
		{
			try
			{
				var name = SCDynamicStoreCopyLocalHostName(0);
				if (name == 0)
					return null;

				try
				{
					var buffer = stackalloc byte[256];
					return CFStringGetCString(name, buffer, 256, CFStringEncodingUTF8) ? Marshal.PtrToStringUTF8((nint)buffer) : null;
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
