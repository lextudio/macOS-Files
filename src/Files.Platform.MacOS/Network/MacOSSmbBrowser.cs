// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Files.Platform.MacOS.Native;
using static Files.Platform.MacOS.Native.MacOSDnsSd;

namespace Files.Platform.MacOS.Network
{
	/// <summary>
	/// Watches the local network for SMB servers with Bonjour (<c>_smb._tcp</c>), the servers Finder lists under
	/// Network, and resolves each to a host. One shared DNS-SD connection is served by a background thread.
	/// </summary>
	public sealed unsafe class MacOSSmbBrowser : IDisposable
	{
		private const string ServiceType = "_smb._tcp";
		private const int PollTimeoutMs = 500;

		private readonly object gate = new();
		// This Mac advertises itself when file sharing is on; Finder does not list it, so neither do we.
		private readonly BonjourServerSet servers = new(MacOSSystemNames.GetLocalHostName() ?? Environment.MachineName);

		// Only touched on the browser thread (inside DNSServiceProcessResult callbacks).
		private readonly Dictionary<(string Name, string Domain), (nint Ref, GCHandle Handle)> resolves = [];

		private nint connection;
		private GCHandle self;
		private Thread? thread;
		private volatile bool stopping;
		private bool changed;

		/// <summary>Raised on a background thread when <see cref="Servers"/> changes.</summary>
		public event EventHandler? Changed;

		/// <summary>The resolved servers, other than this machine.</summary>
		public IReadOnlyList<BonjourServer> Servers
		{
			get
			{
				lock (gate)
					return servers.Servers;
			}
		}

		/// <summary>Starts browsing. Returns false when Bonjour is not available.</summary>
		public bool Start()
		{
			if (!OperatingSystem.IsMacOS() || thread is not null)
				return false;

			if (DNSServiceCreateConnection(out connection) != 0)
				return false;

			self = GCHandle.Alloc(this);
			var browse = connection;
			if (DNSServiceBrowse(ref browse, FlagsShareConnection, 0, ServiceType, null, &OnBrowse, GCHandle.ToIntPtr(self)) != 0)
			{
				DNSServiceRefDeallocate(connection);
				self.Free();
				return false;
			}

			thread = new Thread(Run) { IsBackground = true, Name = "Bonjour SMB browser" };
			thread.Start();
			return true;
		}

		/// <summary>Stops browsing; the thread releases the connection within <see cref="PollTimeoutMs"/>.</summary>
		public void Dispose() => stopping = true;

		private void Run()
		{
			try
			{
				var pollFd = new PollFd { Fd = DNSServiceRefSockFD(connection), Events = PollIn };
				while (!stopping)
				{
					var ready = poll(&pollFd, 1, PollTimeoutMs);
					if (ready > 0)
					{
						if (DNSServiceProcessResult(connection) != 0)
							break;
					}
					else if (ready < 0 && Marshal.GetLastPInvokeError() != 4 /* EINTR */)
					{
						break;
					}
				}
			}
			finally
			{
				// Deallocating the shared connection also ends the browse and every pending resolve.
				DNSServiceRefDeallocate(connection);
				foreach (var (_, handle) in resolves.Values)
					handle.Free();
				resolves.Clear();
				self.Free();
			}
		}

		[UnmanagedCallersOnly]
		private static void OnBrowse(nint sdRef, uint flags, uint interfaceIndex, int errorCode, byte* serviceName, byte* regtype, byte* replyDomain, nint context)
		{
			try
			{
				if (errorCode != 0 || GCHandle.FromIntPtr(context).Target is not MacOSSmbBrowser browser)
					return;

				var name = Marshal.PtrToStringUTF8((nint)serviceName) ?? string.Empty;
				var type = Marshal.PtrToStringUTF8((nint)regtype) ?? ServiceType;
				var domain = Marshal.PtrToStringUTF8((nint)replyDomain) ?? "local.";
				browser.OnBrowseReply((flags & FlagsAdd) != 0, name, type, domain, interfaceIndex, (flags & FlagsMoreComing) != 0);
			}
			catch (Exception)
			{
				// An exception must not cross back into native code.
			}
		}

		private void OnBrowseReply(bool added, string name, string type, string domain, uint interfaceIndex, bool moreComing)
		{
			var key = (name, domain);
			if (added)
			{
				bool isNew;
				lock (gate)
					isNew = servers.Add(name, interfaceIndex, domain);

				if (isNew)
					StartResolve(key, type, interfaceIndex);
			}
			else
			{
				bool gone;
				lock (gate)
					gone = servers.Remove(name, interfaceIndex, domain);

				if (gone)
				{
					CancelResolve(key);
					changed = true;
				}
			}

			if (!moreComing)
				RaiseChanged();
		}

		private void StartResolve((string Name, string Domain) key, string type, uint interfaceIndex)
		{
			var handle = GCHandle.Alloc(new ResolveRequest(this, key));
			var resolve = connection;
			if (DNSServiceResolve(ref resolve, FlagsShareConnection, interfaceIndex, key.Name, type, key.Domain, &OnResolve, GCHandle.ToIntPtr(handle)) != 0)
			{
				handle.Free();
				return;
			}

			resolves[key] = (resolve, handle);
		}

		private void CancelResolve((string Name, string Domain) key)
		{
			if (!resolves.Remove(key, out var pending))
				return;

			DNSServiceRefDeallocate(pending.Ref);
			pending.Handle.Free();
		}

		private sealed record ResolveRequest(MacOSSmbBrowser Browser, (string Name, string Domain) Key);

		[UnmanagedCallersOnly]
		private static void OnResolve(nint sdRef, uint flags, uint interfaceIndex, int errorCode, byte* fullName, byte* hostTarget, ushort port, ushort txtLength, byte* txtRecord, nint context)
		{
			try
			{
				if (GCHandle.FromIntPtr(context).Target is not ResolveRequest request)
					return;

				var host = errorCode == 0 ? Marshal.PtrToStringUTF8((nint)hostTarget) : null;

				// The port arrives in network byte order.
				var hostPort = (ushort)((port >> 8) | (port << 8));
				request.Browser.OnResolveReply(request.Key, host, hostPort);
			}
			catch (Exception)
			{
				// An exception must not cross back into native code.
			}
		}

		private void OnResolveReply((string Name, string Domain) key, string? host, int port)
		{
			// One answer is enough: stop resolving (allowed from inside the callback).
			CancelResolve(key);

			if (string.IsNullOrEmpty(host))
				return;

			lock (gate)
				changed |= servers.Resolve(key.Name, key.Domain, host, port);

			RaiseChanged();
		}

		private void RaiseChanged()
		{
			if (!changed)
				return;

			changed = false;
			Changed?.Invoke(this, EventArgs.Empty);
		}
	}
}
