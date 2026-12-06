// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using DiskAccessLibrary.FileSystems.Abstractions;
using FileSystemEntry = DiskAccessLibrary.FileSystems.Abstractions.FileSystemEntry;
using Files.Platform.MacOS;
using Files.Platform.MacOS.Network;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SMBLibrary;
using SMBLibrary.Adapters;
using SMBLibrary.Authentication.GSSAPI;
using SMBLibrary.Authentication.NTLM;
using SMBLibrary.Server;

namespace Files.Platform.Tests.Network
{
	/// <summary>
	/// End-to-end SMB tests on macOS against a local SMBLibrary server and a Bonjour record pointing at it.
	/// Opt-in with FILES_SMB_INTEGRATION_TESTS=1: while they run, other Macs on the LAN briefly see a "Files Test" server.
	/// </summary>
	[TestClass]
	public sealed class SmbIntegrationTests
	{
		private const string ShareName = "TestShare";
		private const string User = "tester";
		private const string Password = "files-test";
		private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

		private string root = null!;
		private SMBServer server = null!;
		private int port;

		[TestInitialize]
		public void Initialize()
		{
			if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("FILES_SMB_INTEGRATION_TESTS") != "1")
				Assert.Inconclusive("Set FILES_SMB_INTEGRATION_TESTS=1 on macOS to run the SMB integration tests.");

			root = Path.Combine(Path.GetTempPath(), $"smb-{Guid.NewGuid():N}");
			Directory.CreateDirectory(Path.Combine(root, "share"));
			File.WriteAllText(Path.Combine(root, "share", "readme.txt"), "hello from the test share");

			port = FreePort();
			var shares = new SMBShareCollection { new FileSystemShare(ShareName, new NTFileSystemAdapter(new DirectoryFileSystem(Path.Combine(root, "share")))) };
			var auth = new IndependentNTLMAuthenticationProvider(name => string.Equals(name, User, StringComparison.OrdinalIgnoreCase) ? Password : null);
			server = new SMBServer(shares, new GSSProvider(auth));

			// The public overloads always listen on 445, which a normal user cannot bind on 127.0.0.1; the port overload is internal.
			var start = typeof(SMBServer).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
				.Single(m => m.Name == nameof(SMBServer.Start) && m.GetParameters().Length == 7 && m.GetParameters()[2].ParameterType == typeof(int));
			start.Invoke(server, [IPAddress.Loopback, SMBTransportType.DirectTCPTransport, port, false, true, true, null]);
		}

		[TestCleanup]
		public void Cleanup()
		{
			server?.Stop();
			if (root is not null)
			{
				try { Directory.Delete(root, recursive: true); }
				catch (IOException) { }
			}
		}

		[TestMethod]
		public async Task BrowserFindsResolvesAndForgetsAServer()
		{
			var name = $"Files Test {Guid.NewGuid():N}"[..20];
			var host = $"files-test-{Guid.NewGuid():N}"[..19] + ".local";

			using var browser = new MacOSSmbBrowser();
			Assert.IsTrue(browser.Start());

			using (Register(name, host, port))
			{
				var found = await WaitForAsync(() => browser.Servers.FirstOrDefault(s => s.Name == name));
				Assert.IsNotNull(found, "The advertised server is listed.");
				Assert.AreEqual($"smb://{host}:{port}", found.Url);
			}

			Assert.IsTrue(await WaitForAsync(() => browser.Servers.All(s => s.Name != name)), "The server goes away when it stops advertising.");
		}

		[TestMethod]
		public async Task EjectUnmountsAMountedShare()
		{
			var mountPoint = Directory.CreateDirectory(Path.Combine(root, "mnt")).FullName;
			Assert.AreEqual(0, await RunAsync("/sbin/mount_smbfs", "-N", $"//{User}:{Password}@127.0.0.1:{port}/{ShareName}", mountPoint), "mount_smbfs");
			try
			{
				Assert.AreEqual("hello from the test share", File.ReadAllText(Path.Combine(mountPoint, "readme.txt")));

				var volumes = (Files.Platform.Abstractions.Volumes.IVolumeService)Activator.CreateInstance(typeof(MacOSVolumeService), nonPublic: true)!;
				await volumes.EjectAsync(mountPoint);

				Assert.IsFalse(IsMounted(mountPoint), "Eject unmounts a network share.");
			}
			finally
			{
				if (IsMounted(mountPoint))
					await RunAsync("/sbin/umount", "-f", mountPoint);
			}
		}

		private static IDisposable Register(string name, string host, int port)
		{
			var startInfo = new ProcessStartInfo("/usr/bin/dns-sd") { RedirectStandardOutput = true, UseShellExecute = false };
			foreach (var argument in new[] { "-P", name, "_smb._tcp", "local", port.ToString(System.Globalization.CultureInfo.InvariantCulture), host, "127.0.0.1" })
				startInfo.ArgumentList.Add(argument);
			return new Registration(Process.Start(startInfo)!);
		}

		private sealed class Registration(Process process) : IDisposable
		{
			public void Dispose()
			{
				try { process.Kill(); process.WaitForExit(2000); }
				catch (InvalidOperationException) { }
				process.Dispose();
			}
		}

		private static async Task<T?> WaitForAsync<T>(Func<T?> probe)
		{
			var watch = Stopwatch.StartNew();
			while (watch.Elapsed < Timeout)
			{
				if (probe() is { } value && !(value is bool b && !b))
					return value;
				await Task.Delay(200);
			}

			return probe();
		}

		private static async Task<int> RunAsync(string program, params string[] arguments)
		{
			var startInfo = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardError = true };
			foreach (var argument in arguments)
				startInfo.ArgumentList.Add(argument);
			using var process = Process.Start(startInfo)!;
			await process.WaitForExitAsync();
			return process.ExitCode;
		}

		private static bool IsMounted(string mountPoint)
			=> DriveInfo.GetDrives().Any(drive => string.Equals(drive.Name.TrimEnd('/'), mountPoint.TrimEnd('/'), StringComparison.Ordinal));

		private static int FreePort()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			listener.Stop();
			return port;
		}

		/// <summary>A directory as the file system behind the test share.</summary>
		private sealed class DirectoryFileSystem(string root) : FileSystem
		{
			private string Local(string path) => Path.Combine(root, path.Replace('\\', '/').TrimStart('/'));

			private static FileSystemEntry Entry(string path, FileSystemInfo info)
			{
				var isDirectory = info is DirectoryInfo;
				return new FileSystemEntry(isDirectory && !path.EndsWith('\\') ? path + "\\" : path, info.Name, isDirectory,
					isDirectory ? 0 : (ulong)((FileInfo)info).Length, info.CreationTime, info.LastWriteTime, info.LastAccessTime, false, false, false);
			}

			public override FileSystemEntry GetEntry(string path)
			{
				var local = Local(path);
				if (Directory.Exists(local)) return Entry(path, new DirectoryInfo(local));
				if (File.Exists(local)) return Entry(path, new FileInfo(local));
				throw new FileNotFoundException(path);
			}

			public override FileSystemEntry CreateFile(string path) { File.Create(Local(path)).Dispose(); return GetEntry(path); }

			public override FileSystemEntry CreateDirectory(string path) { Directory.CreateDirectory(Local(path)); return GetEntry(path); }

			public override void Move(string source, string destination)
			{
				if (Directory.Exists(Local(source))) Directory.Move(Local(source), Local(destination));
				else File.Move(Local(source), Local(destination));
			}

			public override void Delete(string path)
			{
				if (Directory.Exists(Local(path))) Directory.Delete(Local(path));
				else File.Delete(Local(path));
			}

			public override List<FileSystemEntry> ListEntriesInDirectory(string path)
			{
				var prefix = path.EndsWith('\\') ? path : path + "\\";
				return new DirectoryInfo(Local(path)).EnumerateFileSystemInfos().Select(info => Entry(prefix + info.Name, info)).ToList();
			}

			public override Stream OpenFile(string path, FileMode mode, FileAccess access, FileShare share, FileOptions options)
				=> new FileStream(Local(path), mode, access, share | FileShare.Delete, 4096, options);

			public override void SetAttributes(string path, bool? isHidden, bool? isReadonly, bool? isArchived) { }

			public override void SetDates(string path, DateTime? creationDT, DateTime? lastWriteDT, DateTime? lastAccessDT) { }

			public override string Name => "TestFS";

			public override long Size => 1L << 30;

			public override long FreeSpace => 1L << 29;

			public override bool SupportsNamedStreams => false;
		}
	}
}
