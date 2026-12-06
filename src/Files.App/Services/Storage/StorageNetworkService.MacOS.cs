// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Files.Platform.MacOS.Network;
using Microsoft.Extensions.Logging;

namespace Files.App.Services
{
	/// <summary>
	/// macOS network locations: SMB servers on the local network found with Bonjour, like Finder's Network.
	/// Opening one hands its <c>smb://</c> URL to the system, which asks for credentials and mounts the share
	/// under <c>/Volumes</c>, where it appears with the other volumes.
	/// </summary>
	public sealed partial class NetworkService
	{
		// macOS mounts network shares under /Volumes.
		private static string NetworkRootPath => "/Volumes";

		private MacOSSmbBrowser? smbBrowser;

		private void StartPlatformWatching()
		{
			var browser = new MacOSSmbBrowser();
			browser.Changed += async (_, _) =>
			{
				try
				{
					if (MainWindow.Instance?.DispatcherQueue is not { } dispatcher)
						return;

					await dispatcher.EnqueueOrInvokeAsync(async () =>
					{
						await UpdateComputersAsync();
						await UpdateShortcutsAsync();
					});
				}
				catch (Exception ex)
				{
					App.Logger.LogWarning(ex, "Updating the network servers failed");
				}
			};

			// Assigned first: the initial servers can be reported before Start returns.
			smbBrowser = browser;
			if (!browser.Start())
			{
				smbBrowser = null;
				App.Logger.LogWarning("Bonjour browsing for SMB servers could not start");
			}
		}

		private IEnumerable<IFolder> GetPlatformNetworkItems()
			=> (smbBrowser?.Servers ?? []).Select(server => (IFolder)new DriveItem
			{
				Text = server.Name,
				Path = server.Url,
				DeviceID = server.Url,
				Type = DriveType.Network,
				ItemType = NavigationControlItemType.Drive,
				MenuOptions = new ContextMenuOptions
				{
					IsLocationItem = true,
					ShowProperties = false,
				},
			});

		/// <inheritdoc/>
		public Task<NetworkAvailability?> GetNetworkAvailabilityAsync()
			=> Task.FromResult<NetworkAvailability?>(null);

		/// <inheritdoc/>
		public Task OpenNetworkSharingSettingsAsync()
			=> Task.CompletedTask;

		/// <inheritdoc/>
		public bool DisconnectNetworkDrive(IFolder drive) => false;

		/// <inheritdoc/>
		public Task OpenMapNetworkDriveDialogAsync() => Task.CompletedTask;

		/// <inheritdoc/>
		public Task<bool> AuthenticateNetworkShare(string path, CancellationToken cancellationToken)
			=> Task.FromResult(true);
	}
}
