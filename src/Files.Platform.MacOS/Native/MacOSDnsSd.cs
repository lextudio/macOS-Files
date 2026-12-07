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
	}
}
