// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics;
using System.Linq;
using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Notifications
{
	[TestClass]
	public sealed class MacOSNotificationServiceTests
	{
		private const string Title = "-x \"Title\"";
		private const string Body = "b\"); do shell script \"id\nsecond line";

		[TestMethod]
		public void BuildArgumentsPassesTextAsScriptArguments()
		{
			var arguments = MacOSNotificationService.BuildArguments(Title, Body);

			CollectionAssert.AreEqual(new[] { "--", Title, Body }, arguments.TakeLast(3).ToArray());
			Assert.IsFalse(arguments.Take(arguments.Count - 2).Any(argument => argument.Contains("Title") || argument.Contains("shell script")), "The text is never part of the script.");
		}

		[TestMethod]
		public void OsascriptReceivesTheTextUnchanged()
		{
			if (!System.OperatingSystem.IsMacOS())
				Assert.Inconclusive("osascript is only available on macOS.");

			// The same arguments with the display statement swapped for one that echoes them, so no notification is shown.
			var arguments = MacOSNotificationService.BuildArguments(Title, Body).ToList();
			var display = arguments.FindIndex(argument => argument.StartsWith("display notification", System.StringComparison.Ordinal));
			arguments[display] = "return (item 1 of argv) & \"|\" & (item 2 of argv)";

			var startInfo = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true };
			arguments.ForEach(startInfo.ArgumentList.Add);
			using var process = Process.Start(startInfo)!;
			var output = process.StandardOutput.ReadToEnd();
			var error = process.StandardError.ReadToEnd();
			process.WaitForExit();

			Assert.AreEqual(0, process.ExitCode, error);
			Assert.AreEqual(Title + "|" + Body, output.TrimEnd('\n').Replace("\r", "\n"));
		}
	}
}
