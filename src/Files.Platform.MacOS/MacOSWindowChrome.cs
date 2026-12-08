// Copyright (c) Files Community
// Licensed under the MIT License.

using System;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// macOS window chrome. Uses AppKit directly (Uno 6.7 does not implement
	/// <c>AppWindowTitleBar.ExtendsContentIntoTitleBar</c> on macOS) to let the Uno content extend under
	/// the native title bar via <c>NSWindowStyleMaskFullSizeContentView</c> +
	/// <c>titlebarAppearsTransparent</c> + hidden title. The standard traffic-light buttons and native
	/// window dragging are preserved, so the tab strip can sit in the title area.
	/// </summary>
	public sealed class MacOSWindowChrome : IDisposable
	{
		private const ulong NSWindowStyleMaskFullScreen = 1UL << 14;
		private const ulong NSWindowStyleMaskFullSizeContentView = 1UL << 15;
		private const long NSWindowTitleHidden = 1;
		private const string NSAppearanceNameAqua = "NSAppearanceNameAqua";
		private const string NSAppearanceNameDarkAqua = "NSAppearanceNameDarkAqua";

		private IntPtr _window;
		private bool _extended;

		private MacOSWindowChrome(IntPtr window)
			=> _window = window;

		public static MacOSWindowChrome? TryCreate()
		{
			if (!MacOSObjC.IsAvailable)
				return null;

			var window = MacOSObjC.GetKeyOrMainWindow();
			return window == IntPtr.Zero ? null : new MacOSWindowChrome(window);
		}

		/// <summary>Gets whether the content is currently extended under the title bar.</summary>
		public bool IsExtended => _extended;

		/// <summary>Extends (or restores) the content under the native title bar.</summary>
		public void ExtendContentIntoTitleBar(bool extend)
		{
			if (_window == IntPtr.Zero || _extended == extend)
				return;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var style = StyleMask((ulong)MacOSObjC.MsgUInt(_window, MacOSObjC.Sel("styleMask")), extend);

				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setStyleMask:"), (IntPtr)style);
				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setTitlebarAppearsTransparent:"), extend ? (IntPtr)1 : IntPtr.Zero);
				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setTitleVisibility:"), extend ? (IntPtr)NSWindowTitleHidden : IntPtr.Zero);
				_extended = extend;
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		/// <summary>Returns <paramref name="style"/> with the full-size content view flag set or cleared, other flags kept.</summary>
		internal static ulong StyleMask(ulong style, bool extend)
			=> extend ? style | NSWindowStyleMaskFullSizeContentView : style & ~NSWindowStyleMaskFullSizeContentView;

		/// <summary>Gets whether the window is in macOS full screen, where AppKit refuses to minimise it.</summary>
		public bool IsFullScreen
			=> _window != IntPtr.Zero && IsFullScreenStyle((ulong)MacOSObjC.MsgUInt(_window, MacOSObjC.Sel("styleMask")));

		internal static bool IsFullScreenStyle(ulong style)
			=> (style & NSWindowStyleMaskFullScreen) != 0;

		/// <summary>
		/// Returns whether a request to close the window minimises it instead, so that the red button or Cmd+W
		/// does not quit the app by accident. A window with no tabs left has nothing to come back to, and a
		/// full screen window cannot be minimised: both close.
		/// </summary>
		public static bool MinimisesOnClose(int openTabs, bool fullScreen)
			=> openTabs > 0 && !fullScreen;

		/// <summary>Forwards the window title to the native window.</summary>
		public void SetTitle(string title)
		{
			if (_window == IntPtr.Zero)
				return;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setTitle:"), MacOSObjC.NSString(title));
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		/// <summary>
		/// Sets the application-wide <c>NSAppearance</c> so the title bar follows the app theme instead of
		/// the system appearance (Uno 6.7 never sets it, see unoplatform/uno#24667).
		/// </summary>
		public void SetAppearance(bool dark)
		{
			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var application = MacOSObjC.Msg(MacOSObjC.Class("NSApplication"), MacOSObjC.Sel("sharedApplication"));
				if (application == IntPtr.Zero)
					return;

				var name = MacOSObjC.NSString(dark ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua);
				var appearance = MacOSObjC.Msg(MacOSObjC.Class("NSAppearance"), MacOSObjC.Sel("appearanceNamed:"), name);
				MacOSObjC.MsgVoid(application, MacOSObjC.Sel("setAppearance:"), appearance);
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		public void Dispose()
			=> _window = IntPtr.Zero;
	}
}
