// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Windowing
{
	[TestClass]
	public sealed class MacOSTitleBarDoubleClickTests
	{
		[TestMethod]
		[DataRow("Maximize", null, TitleBarDoubleClickAction.Zoom)]
		[DataRow("Fill", null, TitleBarDoubleClickAction.Zoom)]
		[DataRow("Minimize", null, TitleBarDoubleClickAction.Minimize)]
		[DataRow("None", null, TitleBarDoubleClickAction.None)]
		[DataRow("Something new", "1", TitleBarDoubleClickAction.Zoom)]
		[DataRow("None", "1", TitleBarDoubleClickAction.None)]
		[DataRow(null, null, TitleBarDoubleClickAction.Zoom)]
		[DataRow("", "0", TitleBarDoubleClickAction.Zoom)]
		[DataRow(null, "1", TitleBarDoubleClickAction.Minimize)]
		public void ParseMapsTheSystemSetting(string? action, string? legacyMinimize, TitleBarDoubleClickAction expected)
			=> Assert.AreEqual(expected, MacOSTitleBarDoubleClick.Parse(action, legacyMinimize));

		[TestMethod]
		public void ReadAgreesWithTheDefaultsCommand()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("The setting only exists on macOS.");

			Assert.AreEqual(
				MacOSTitleBarDoubleClick.Parse(Defaults("AppleActionOnDoubleClick"), Defaults("AppleMiniaturizeOnDoubleClick")),
				MacOSTitleBarDoubleClick.Read());
		}

		// Null when the key is not set (defaults exits with an error).
		private static string? Defaults(string key)
		{
			var startInfo = new ProcessStartInfo("/usr/bin/defaults") { RedirectStandardOutput = true, RedirectStandardError = true };
			startInfo.ArgumentList.Add("read");
			startInfo.ArgumentList.Add("-g");
			startInfo.ArgumentList.Add(key);
			using var process = Process.Start(startInfo)!;
			var output = process.StandardOutput.ReadToEnd().Trim();
			process.StandardError.ReadToEnd();
			process.WaitForExit();
			return process.ExitCode == 0 ? output : null;
		}
	}
}
