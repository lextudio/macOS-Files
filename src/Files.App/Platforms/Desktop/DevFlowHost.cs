// Copyright (c) Files Community
// Licensed under the MIT License.

#if FILES_DEVFLOW
using System;
using LeXtudio.DevFlow.Agent.Core;
using LeXtudio.DevFlow.Agent.Uno;
using Microsoft.Maui.DevFlow.Agent.Core;

namespace Files.App
{
	/// <summary>
	/// Starts the in-process DevFlow automation agent (HTTP API on localhost) used to drive and inspect the
	/// macOS build during development. It is compiled into Debug builds only and starts only when
	/// <c>FILES_DEVFLOW_AGENT=1</c> is set, so a published app has no automation port.
	/// </summary>
	internal static class DevFlowHost
	{
		/// <summary>
		/// Files' own agent port. The package default (9223) is shared by every Uno app, so two
		/// agents cannot run side by side; 9345 keeps this app addressable next to them.
		/// </summary>
		public const int DefaultPort = 9345;

		private static UnoAgentService? _agent;

		public static void Start()
		{
			if (Environment.GetEnvironmentVariable("FILES_DEVFLOW_AGENT") != "1")
				return;

			var portValue = Environment.GetEnvironmentVariable("DEVFLOW_AGENT_PORT");
			var port = int.TryParse(portValue, out var parsed) && parsed > 0
				? parsed
				: DevFlowAgentPortResolver.GetPortFromAssemblyMetadata() ?? DefaultPort;

			// Development tooling must never keep the app from starting: a stale agent still holding the
			// port (or any other start failure) is reported and the app carries on without automation.
			// Binding to loopback only is the package's responsibility.
			try
			{
				_agent = new UnoAgentService(new AgentOptions { Port = port });
				_agent.Start();
				Console.Error.WriteLine($"[Files] DevFlow agent listening on http://localhost:{port}");
			}
			catch (Exception ex)
			{
				_agent = null;
				Console.Error.WriteLine($"[Files] DevFlow agent could not start on port {port}: {ex.Message}");
			}
		}
	}
}
#endif
