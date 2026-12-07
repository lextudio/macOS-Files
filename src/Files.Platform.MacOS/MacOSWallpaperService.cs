// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Files.Platform.Abstractions.Wallpaper;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// <see cref="IWallpaperService"/> through <c>-[NSWorkspace setDesktopImageURL:forScreen:options:error:]</c>, applied
	/// to every screen as Finder's "Set Desktop Picture" does.
	/// </summary>
	/// <remarks>
	/// macOS gives applications no way to set the lock screen picture, so that target is unavailable.
	/// </remarks>
	public sealed class MacOSWallpaperService : IWallpaperService
	{
		/// <inheritdoc/>
		public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
			=> Task.FromResult(MacOSObjC.IsAvailable);

		/// <inheritdoc/>
		public Task<WallpaperResult> SetAsync(string imagePath, WallpaperTarget target, CancellationToken cancellationToken = default)
		{
			if (target != WallpaperTarget.Background || !MacOSObjC.IsAvailable)
				return Task.FromResult(WallpaperResult.Unavailable);

			if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath))
				return Task.FromResult(WallpaperResult.Failed);

			return Task.FromResult(SetOnEveryScreen(Path.GetFullPath(imagePath)) ? WallpaperResult.Applied : WallpaperResult.Failed);
		}

		private static bool SetOnEveryScreen(string imagePath)
		{
			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var workspace = MacOSObjC.Msg(MacOSObjC.Class("NSWorkspace"), MacOSObjC.Sel("sharedWorkspace"));
				var url = MacOSObjC.Msg(MacOSObjC.Class("NSURL"), MacOSObjC.Sel("fileURLWithPath:"), MacOSObjC.NSString(imagePath));
				var options = MacOSObjC.Msg(MacOSObjC.Class("NSDictionary"), MacOSObjC.Sel("dictionary"));
				var screens = MacOSObjC.Msg(MacOSObjC.Class("NSScreen"), MacOSObjC.Sel("screens"));
				if (workspace == IntPtr.Zero || url == IntPtr.Zero || screens == IntPtr.Zero)
					return false;

				// The method needs a screen: nil is not "every screen".
				var count = (long)MacOSObjC.MsgUInt(screens, MacOSObjC.Sel("count"));
				var applied = count > 0;
				for (var index = 0L; index < count; index++)
				{
					var screen = MacOSObjC.Msg(screens, MacOSObjC.Sel("objectAtIndex:"), (IntPtr)index);
					applied &= MacOSObjC.MsgBool(workspace, MacOSObjC.Sel("setDesktopImageURL:forScreen:options:error:"), url, screen, options, IntPtr.Zero);
				}

				return applied;
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return false;
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}
	}
}
