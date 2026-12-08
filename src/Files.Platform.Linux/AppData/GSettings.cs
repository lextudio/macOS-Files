// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Files.Platform.Linux
{
	/// <summary>
	/// Reads a GNOME setting through the <c>gsettings</c> command line tool. The call is bounded in
	/// time and output size, so a wedged session can never stall the caller.
	/// </summary>
	public static class GSettings
	{
		/// <summary>
		/// Gets the value of a key as the raw <c>gsettings get</c> output, or null when the tool is
		/// missing, times out or fails.
		/// </summary>
		public static string? Read(string schema, string key, TimeSpan? timeout = null)
		{
			try
			{
				var info = new ProcessStartInfo("gsettings")
				{
					UseShellExecute = false,
					RedirectStandardOutput = true,
					RedirectStandardError = true,
				};
				info.ArgumentList.Add("get");
				info.ArgumentList.Add(schema);
				info.ArgumentList.Add(key);
				using var process = Files.Platform.Posix.Launching.TracedProcess.Start(info);
				if (process is null)
					return null;

				using var cancellation = new CancellationTokenSource(timeout ?? TimeSpan.FromMilliseconds(250));
				var output = ReadBoundedAsync(process.StandardOutput, cancellation.Token);
				var error = ReadBoundedAsync(process.StandardError, cancellation.Token);
				try
				{
					Task.WhenAll(process.WaitForExitAsync(cancellation.Token), output, error).GetAwaiter().GetResult();
					return process.ExitCode == 0 ? output.Result : null;
				}
				finally
				{
					if (!process.HasExited)
					{
						process.Kill(entireProcessTree: true);
						process.WaitForExit();
					}
				}
			}
			catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or NotSupportedException or OperationCanceledException)
			{
				return null;
			}
		}

		private static async Task<string?> ReadBoundedAsync(StreamReader reader, CancellationToken cancellationToken)
		{
			var buffer = new char[512];
			var result = new StringBuilder();
			var overflow = false;
			int count;
			while ((count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
			{
				if (result.Length + count > 512)
					overflow = true;
				if (!overflow)
					result.Append(buffer, 0, count);
			}
			return overflow ? null : result.ToString();
		}
	}
}
