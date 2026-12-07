// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Abstractions.Clipboard;
using Files.Platform.Linux.Clipboard;
using Files.Platform.Tests.Windowing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Files.Platform.Tests.Clipboard
{
	/// <summary>
	/// Exercises the X11 selection owner against a private Xvfb server: one service owns the clipboard, a second one (a separate X
	/// connection, like another application) reads it.
	/// </summary>
	[TestClass]
	public sealed partial class X11ClipboardIntegrationTests
	{
		[ClassInitialize]
		public static void StartXvfb(TestContext _) => XvfbDisplay.Acquire();

		[ClassCleanup]
		public static void StopXvfb() => XvfbDisplay.Release();

		private static string Diagnose(LinuxClipboardService service)
			=> $"clipboard set failed (DISPLAY={Environment.GetEnvironmentVariable("DISPLAY")}, available={service.IsAvailable}, xvfbExited={XvfbDisplay.Server?.HasExited})";

		private static void RequireXvfb()
		{
			if (XvfbDisplay.Server is null)
				Assert.Inconclusive("Xvfb is not installed");
		}

		[TestMethod]
		public async Task CopyFromOneClient_IsReadByAnother()
		{
			RequireXvfb();
			using var owner = new LinuxClipboardService();
			using var reader = new LinuxClipboardService();

			Assert.IsTrue(await owner.SetFilesAsync(["/tmp/a b.txt", "/home/u/árvíz#1"], ClipboardOperation.Copy), Diagnose(owner));
			var read = await reader.GetFilesAsync();

			Assert.IsNotNull(read);
			Assert.AreEqual(ClipboardOperation.Copy, read.Operation);
			CollectionAssert.AreEqual(new[] { "/tmp/a b.txt", "/home/u/árvíz#1" }, read.Paths.ToArray());
		}

		[TestMethod]
		public async Task Cut_IsReadAsCut()
		{
			RequireXvfb();
			using var owner = new LinuxClipboardService();
			using var reader = new LinuxClipboardService();

			Assert.IsTrue(await owner.SetFilesAsync(["/tmp/x"], ClipboardOperation.Cut), Diagnose(owner));
			var read = await reader.GetFilesAsync();

			Assert.AreEqual(ClipboardOperation.Cut, read!.Operation);
		}

		[TestMethod]
		public async Task LargeLists_UseIncrTransfers()
		{
			RequireXvfb();
			using var owner = new LinuxClipboardService(incrThreshold: 2048);
			using var reader = new LinuxClipboardService();

			var paths = Enumerable.Range(0, 3000).Select(i => $"/data/folder {i}/file-{i}.bin").ToArray();
			Assert.IsTrue(await owner.SetFilesAsync(paths, ClipboardOperation.Copy), Diagnose(owner));
			var read = await reader.GetFilesAsync();

			Assert.IsNotNull(read);
			CollectionAssert.AreEqual(paths, read.Paths.ToArray());
		}

		[TestMethod]
		public async Task NewOwner_ReplacesContentAndNotifiesPreviousOwner()
		{
			RequireXvfb();
			using var first = new LinuxClipboardService();
			using var second = new LinuxClipboardService();
			var notified = new TaskCompletionSource();
			await first.SetFilesAsync(["/one"], ClipboardOperation.Copy);
			first.ContentChanged += (_, _) => notified.TrySetResult();

			Assert.IsTrue(await second.SetFilesAsync(["/two"], ClipboardOperation.Cut), Diagnose(second));

			await notified.Task.WaitAsync(TimeSpan.FromSeconds(5));
			var read = await first.GetFilesAsync();
			CollectionAssert.AreEqual(new[] { "/two" }, read!.Paths.ToArray());
			Assert.AreEqual(ClipboardOperation.Cut, read.Operation);
		}

		[TestMethod]
		public async Task Clear_ReleasesTheClipboard()
		{
			RequireXvfb();
			using var owner = new LinuxClipboardService();
			using var reader = new LinuxClipboardService();
			await owner.SetFilesAsync(["/tmp/x"], ClipboardOperation.Copy);

			await owner.ClearAsync();

			Assert.IsNull(await reader.GetFilesAsync());
		}

		[TestMethod]
		public async Task RelativeAndEmptyPaths_AreRejected()
		{
			RequireXvfb();
			using var owner = new LinuxClipboardService();

			Assert.IsFalse(await owner.SetFilesAsync(["relative/path", ""], ClipboardOperation.Copy));
		}

		[TestMethod]
		public async Task DragWithoutPressedButton_EndsWithoutOutcome()
		{
			RequireXvfb();
			using var source = new LinuxClipboardService();

			var outcome = await source.DragFilesAsync(["/tmp/x"]).WaitAsync(TimeSpan.FromSeconds(10));

			Assert.AreEqual(FileDragOutcome.None, outcome);
		}
	}
}
