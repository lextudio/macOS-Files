// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Diagnostics;

namespace Files.App.Helpers
{
	/// <summary>
	/// Opt-in (<c>FILES_TRACE=1</c>) startup milestone log: one stderr line per call with the elapsed
	/// time since the first milestone and, on the first line, the time since process start, so the
	/// benchmark app.log gives an ordered timeline alongside the <c>[files-trace]</c> scopes.
	/// Zero-cost when tracing is off.
	/// </summary>
	internal static class StartupMilestone
	{
		private static readonly Stopwatch Watch = Stopwatch.StartNew();
		private static bool _processStartLogged;

		public static void Log(string name)
		{
			if (!Files.Platform.Abstractions.Diagnostics.PerformanceTrace.Enabled)
				return;

			if (!_processStartLogged)
			{
				_processStartLogged = true;
				double sinceProcessStart;
				try
				{
					sinceProcessStart = (DateTime.UtcNow - Process.GetCurrentProcess().StartTime.ToUniversalTime()).TotalMilliseconds;
				}
				catch
				{
					sinceProcessStart = -1;
				}
				Console.Error.WriteLine(FormattableString.Invariant($"[startup-milestone] t={Watch.Elapsed.TotalMilliseconds:F1}ms since-process-start={sinceProcessStart:F1}ms at={name}"));
				return;
			}

			Console.Error.WriteLine(FormattableString.Invariant($"[startup-milestone] t={Watch.Elapsed.TotalMilliseconds:F1}ms at={name}"));
		}
	}
}
