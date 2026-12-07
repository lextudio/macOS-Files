// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Files.Platform.Tests.Windowing
{
	/// <summary>
	/// A private Xvfb display shared by the X11 integration tests. Acquisition is atomic across processes: a display counts as
	/// ours only once <c>/tmp/.X{n}-lock</c> names our own Xvfb PID, so a losing host never adopts (and later kills) another
	/// host's server, which is what used to make libX11 raise an I/O error that terminated the whole test host. Within one
	/// process the server is reference-counted, so overlapping test classes share one server and only the last release stops it.
	/// </summary>
	internal static partial class XvfbDisplay
	{
		private const int FirstDisplay = 190;
		private const int DisplayCount = 40;

		private static readonly object s_gate = new();

		private static Process? s_xvfb;
		private static string? s_previousDisplay;
		private static int s_refCount;

		/// <summary>The private Xvfb server, or <c>null</c> when Xvfb is unavailable or no display could be claimed.</summary>
		public static Process? Server
		{
			get { lock (s_gate) return s_xvfb; }
		}

		/// <summary>Takes a reference to the shared private Xvfb server, starting it if this is the first reference.</summary>
		public static void Acquire()
		{
			lock (s_gate)
			{
				if (s_refCount++ == 0)
					StartServer();
			}
		}

		/// <summary>Drops a reference; the server stops and the previous DISPLAY is restored when the last one is gone.</summary>
		public static void Release()
		{
			lock (s_gate)
			{
				if (s_refCount == 0 || --s_refCount > 0)
					return;

				StopServer();
			}
		}

		private static void StartServer()
		{
			if (!File.Exists("/usr/bin/Xvfb") && !File.Exists("/usr/local/bin/Xvfb"))
				return;

			// Start away from the lowest number so simultaneous test hosts do not contend on the same displays, then walk the
			// whole range once. Xvfb claims the display lock exclusively (O_EXCL) and reclaims stale locks of dead owners, so
			// a lost race ends with our Xvfb exiting or the lock naming another server; either way we move on to the next
			// number instead of using a foreign display.
			var first = Environment.ProcessId % DisplayCount;
			for (var attempt = 0; attempt < DisplayCount; attempt++)
			{
				var display = FirstDisplay + (first + attempt) % DisplayCount;
				var xvfb = StartXvfb(display);
				if (xvfb is null)
					continue;

				var owned = false;
				try
				{
					for (var i = 0; i < 50 && !OwnsDisplay(xvfb, display); i++)
						Thread.Sleep(100);

					if (!OwnsDisplay(xvfb, display))
						continue;

					owned = true;
					s_xvfb = xvfb;
					s_previousDisplay = Environment.GetEnvironmentVariable("DISPLAY");
					Environment.SetEnvironmentVariable("DISPLAY", $":{display}");
					SetNativeEnv("DISPLAY", $":{display}", 1);
					return;
				}
				finally
				{
					if (!owned)
						TryKill(xvfb);
				}
			}
		}

		private static void StopServer()
		{
			if (s_xvfb is null)
				return;

			Environment.SetEnvironmentVariable("DISPLAY", s_previousDisplay);
			if (s_previousDisplay is null)
				UnsetNativeEnv("DISPLAY");
			else
				SetNativeEnv("DISPLAY", s_previousDisplay, 1);

			TryKill(s_xvfb);
			s_xvfb.Dispose();
			s_xvfb = null;
			s_previousDisplay = null;
		}

		private static Process? StartXvfb(int display)
		{
			var start = new ProcessStartInfo("Xvfb");
			start.ArgumentList.Add($":{display}");
			start.ArgumentList.Add("-nolisten");
			start.ArgumentList.Add("tcp");
			start.ArgumentList.Add("-screen");
			start.ArgumentList.Add("0");
			start.ArgumentList.Add("320x200x24");
			return Process.Start(start);
		}

		private static bool OwnsDisplay(Process xvfb, int display)
			=> !xvfb.HasExited
				&& File.Exists($"/tmp/.X11-unix/X{display}")
				&& LockNamesPid(display, xvfb.Id);

		/// <summary>Reads the PID the X server writes to its display lock (a right-aligned number).</summary>
		private static bool LockNamesPid(int display, long pid)
		{
			try
			{
				var text = File.ReadAllText($"/tmp/.X{display}-lock").Trim();
				var start = 0;
				while (start < text.Length && !char.IsAsciiDigit(text[start]))
					start++;

				return long.TryParse(text.AsSpan(start), out var owner) && owner == pid;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return false;
			}
		}

		private static void TryKill(Process xvfb)
		{
			try
			{
				if (!xvfb.HasExited)
				{
					xvfb.Kill();
					xvfb.WaitForExit(3000);
				}
			}
			catch (InvalidOperationException)
			{
			}
		}

		// Environment.SetEnvironmentVariable does not reach the native environment libX11 reads.
		[System.Runtime.InteropServices.LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf8)]
		private static partial int SetNativeEnv(string name, string value, int overwrite);

		[System.Runtime.InteropServices.LibraryImport("libc", EntryPoint = "unsetenv", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf8)]
		private static partial int UnsetNativeEnv(string name);
	}
}
