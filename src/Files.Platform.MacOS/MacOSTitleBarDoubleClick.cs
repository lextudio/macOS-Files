// Copyright (c) Files Community
// Licensed under the MIT License.

using System;

namespace Files.Platform.MacOS
{
	/// <summary>What a double-click on a window's title bar does.</summary>
	public enum TitleBarDoubleClickAction
	{
		/// <summary>Zoom the window (the system default).</summary>
		Zoom,

		/// <summary>Minimise the window to the Dock.</summary>
		Minimize,

		/// <summary>Do nothing.</summary>
		None,
	}

	/// <summary>
	/// Reads the user's choice for a double-click on a title bar (System Settings &gt; Desktop &amp; Dock). AppKit
	/// applies it to native title bars only, so content drawn in the title bar has to honour it itself.
	/// </summary>
	public static class MacOSTitleBarDoubleClick
	{
		private const string ActionKey = "AppleActionOnDoubleClick";
		private const string LegacyMinimizeKey = "AppleMiniaturizeOnDoubleClick";

		/// <summary>Reads the current setting; it is cheap enough to read on every double-click, so a change applies at once.</summary>
		public static TitleBarDoubleClickAction Read()
		{
			if (!MacOSObjC.IsAvailable)
				return TitleBarDoubleClickAction.Zoom;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var defaults = MacOSObjC.Msg(MacOSObjC.Class("NSUserDefaults"), MacOSObjC.Sel("standardUserDefaults"));
				if (defaults == IntPtr.Zero)
					return TitleBarDoubleClickAction.Zoom;

				return Parse(ReadString(defaults, ActionKey), ReadString(defaults, LegacyMinimizeKey));
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return TitleBarDoubleClickAction.Zoom;
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		/// <summary>
		/// Maps the <c>AppleActionOnDoubleClick</c> value ("Maximize", "Minimize", "None", and "Fill" on newer
		/// systems) to an action. Older systems only have the boolean <c>AppleMiniaturizeOnDoubleClick</c>, which
		/// counts when the newer key is absent. "Fill" and unknown values zoom.
		/// </summary>
		internal static TitleBarDoubleClickAction Parse(string? action, string? legacyMinimize)
		{
			if (string.IsNullOrEmpty(action))
				return legacyMinimize is "1" or "YES" or "true" ? TitleBarDoubleClickAction.Minimize : TitleBarDoubleClickAction.Zoom;

			if (action.Equals("Minimize", StringComparison.OrdinalIgnoreCase))
				return TitleBarDoubleClickAction.Minimize;

			return action.Equals("None", StringComparison.OrdinalIgnoreCase)
				? TitleBarDoubleClickAction.None
				: TitleBarDoubleClickAction.Zoom;
		}

		// stringForKey: also returns a number (the legacy boolean) as its string form.
		private static string? ReadString(IntPtr defaults, string key)
			=> MacOSObjC.ToManagedString(MacOSObjC.Msg(defaults, MacOSObjC.Sel("stringForKey:"), MacOSObjC.NSString(key)));
	}
}
