// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Files.Platform.Abstractions.Notifications;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// <see cref="INotificationService"/> that posts to the Notification Center through <c>osascript</c>.
	/// </summary>
	/// <remarks>
	/// <c>display notification</c> needs no bundle identity or entitlement, unlike <c>UNUserNotificationCenter</c>,
	/// so it works for the plain executable as well as a packaged app.
	/// </remarks>
	public sealed class MacOSNotificationService : INotificationService
	{
		private const string OsascriptPath = "/usr/bin/osascript";

		private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

		/// <inheritdoc/>
		public async Task<bool> NotifyAsync(string title, string body, CancellationToken cancellationToken = default)
		{
			var startInfo = new ProcessStartInfo(OsascriptPath)
			{
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
			};
			foreach (var argument in BuildArguments(title, body))
				startInfo.ArgumentList.Add(argument);

			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeout.CancelAfter(Timeout);

			Process? process;
			try
			{
				process = Process.Start(startInfo);
			}
			catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
			{
				return false;
			}
			if (process is null)
				return false;

			using (process)
			{
				try
				{
					// Drain both pipes so a full buffer cannot stall osascript.
					var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
					var error = process.StandardError.ReadToEndAsync(timeout.Token);
					await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
					await Task.WhenAll(output, error).ConfigureAwait(false);
					return process.ExitCode == 0;
				}
				catch (OperationCanceledException)
				{
					try
					{
						process.Kill();
					}
					catch (InvalidOperationException)
					{
						// It exited meanwhile.
					}

					cancellationToken.ThrowIfCancellationRequested();
					return false;
				}
			}
		}

		/// <summary>
		/// Builds the <c>osascript</c> arguments. The title and body are passed as script arguments rather than
		/// spliced into the script, so no text in them can change what the script does; <c>--</c> keeps a title
		/// that starts with a dash from being read as an option.
		/// </summary>
		internal static IReadOnlyList<string> BuildArguments(string title, string body) =>
		[
			"-e", "on run argv",
			"-e", "display notification (item 2 of argv) with title (item 1 of argv)",
			"-e", "end run",
			"--",
			title ?? string.Empty,
			body ?? string.Empty,
		];
	}
}
