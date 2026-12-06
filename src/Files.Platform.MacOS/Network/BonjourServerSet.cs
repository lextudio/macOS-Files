// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Files.Platform.MacOS.Network
{
	/// <summary>An SMB server found with Bonjour: its advertised name and the URL to connect to it.</summary>
	public sealed record BonjourServer(string Name, string Host, int Port)
	{
		/// <summary>The <c>smb://</c> URL of the server, with the port only when it is not the standard one.</summary>
		public string Url => Port is 445 or 0 ? $"smb://{Host}" : $"smb://{Host}:{Port}";
	}

	/// <summary>
	/// The servers a Bonjour browse has reported. A service can be reported on several interfaces; it stays until it
	/// has been removed from all of them, and is listed once it has been resolved to a host. This machine is left out.
	/// </summary>
	internal sealed class BonjourServerSet(string? localHostName)
	{
		private sealed class Entry
		{
			public HashSet<uint> Interfaces { get; } = [];

			public string? Host { get; set; }

			public int Port { get; set; }
		}

		private readonly Dictionary<(string Name, string Domain), Entry> entries = [];

		/// <summary>Records a service on an interface. Returns true when the service is new and must be resolved.</summary>
		public bool Add(string name, uint interfaceIndex, string domain)
		{
			var key = (name, domain);
			var isNew = !entries.TryGetValue(key, out var entry);
			if (isNew)
				entries[key] = entry = new Entry();

			entry!.Interfaces.Add(interfaceIndex);
			return isNew;
		}

		/// <summary>Forgets a service on an interface. Returns true when the service is gone from every interface.</summary>
		public bool Remove(string name, uint interfaceIndex, string domain)
		{
			var key = (name, domain);
			if (!entries.TryGetValue(key, out var entry))
				return false;

			entry.Interfaces.Remove(interfaceIndex);
			if (entry.Interfaces.Count > 0)
				return false;

			entries.Remove(key);
			return true;
		}

		/// <summary>Records where a service runs. Returns false when the service is no longer known.</summary>
		public bool Resolve(string name, string domain, string host, int port)
		{
			if (!entries.TryGetValue((name, domain), out var entry))
				return false;

			entry.Host = host.TrimEnd('.');
			entry.Port = port;
			return true;
		}

		/// <summary>The resolved servers other than this machine, by name.</summary>
		public IReadOnlyList<BonjourServer> Servers
			=> entries
				.Where(pair => pair.Value.Host is { Length: > 0 } host && !IsLocalHost(host))
				.Select(pair => new BonjourServer(pair.Key.Name, pair.Value.Host!, pair.Value.Port))
				.DistinctBy(server => server.Name, StringComparer.OrdinalIgnoreCase)
				.OrderBy(server => server.Name, StringComparer.CurrentCultureIgnoreCase)
				.ToList();

		private bool IsLocalHost(string host)
		{
			if (string.IsNullOrEmpty(localHostName))
				return false;

			static string FirstLabel(string value) => value.Split('.', 2)[0];
			return string.Equals(FirstLabel(host), FirstLabel(localHostName), StringComparison.OrdinalIgnoreCase);
		}
	}
}
