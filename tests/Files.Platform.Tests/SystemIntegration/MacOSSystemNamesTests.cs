// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics;
using Files.Platform.MacOS.Native;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.SystemIntegration
{
	[TestClass]
	public sealed class MacOSSystemNamesTests
	{
		[TestMethod]
		public void ComputerNameAgreesWithScutil()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("SystemConfiguration is only available on macOS.");

			Assert.AreEqual(Scutil("ComputerName"), MacOSSystemNames.GetComputerName());
		}

		[TestMethod]
		public void LocalHostNameAgreesWithScutil()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("SystemConfiguration is only available on macOS.");

			Assert.AreEqual(Scutil("LocalHostName"), MacOSSystemNames.GetLocalHostName());
		}

		// Null when the name is not set (scutil then fails), as the in-process read gives.
		private static string? Scutil(string name)
		{
			var startInfo = new ProcessStartInfo("/usr/sbin/scutil") { RedirectStandardOutput = true, RedirectStandardError = true };
			startInfo.ArgumentList.Add("--get");
			startInfo.ArgumentList.Add(name);
			using var process = Process.Start(startInfo)!;
			var output = process.StandardOutput.ReadToEnd().Trim();
			process.StandardError.ReadToEnd();
			process.WaitForExit();
			return process.ExitCode == 0 && output.Length > 0 ? output : null;
		}
	}
}
