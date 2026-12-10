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

		private const ulong NSViewWidthSizable = 1 << 1;
		private const ulong NSViewHeightSizable = 1 << 4;
		private static readonly IntPtr NSWindowAbove = 1;
		private static readonly IntPtr NSWindowBelow = -1;

		private IntPtr _window;
		private IntPtr _tintView;
		private bool _extended;

		private MacOSWindowChrome(IntPtr window)
			=> _window = window;

		public static MacOSWindowChrome? TryCreate()
		{
			if (!MacOSObjC.IsAvailable)
				return null;

			var window = MacOSObjC.GetKeyOrMainWindow();
			if (window == IntPtr.Zero)
				return null;

			var chrome = new MacOSWindowChrome(window);
			MacOSAppActivation.Watch(chrome);
			return chrome;
		}

		/// <summary>Gets whether the content is currently extended under the title bar.</summary>
		public bool IsExtended => _extended;

		/// <summary>Extends (or restores) the content under the native title bar.</summary>
		/// <returns>Whether the window's style changed, which can make AppKit rebuild its content views.</returns>
		public bool ExtendContentIntoTitleBar(bool extend)
		{
			if (_window == IntPtr.Zero)
				return false;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				// The window is asked rather than a flag kept here: Uno sets the style mask again at times
				var current = (ulong)MacOSObjC.MsgUInt(_window, MacOSObjC.Sel("styleMask"));
				var style = StyleMask(current, extend);
				if (style == current && _extended == extend)
					return false;

				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setStyleMask:"), (IntPtr)style);
				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setTitlebarAppearsTransparent:"), extend ? (IntPtr)1 : IntPtr.Zero);
				MacOSObjC.MsgVoid(_window, MacOSObjC.Sel("setTitleVisibility:"), extend ? (IntPtr)NSWindowTitleHidden : IntPtr.Zero);
				_extended = extend;
				return true;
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
		/// Sets the application-wide <c>NSAppearance</c> so the title bar and the native backdrop
		/// follow the app theme instead of the system appearance (Uno 6.7 never sets it, see
		/// unoplatform/uno#24667).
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

		/// <summary>
		/// The <c>NSVisualEffectView</c> state for the backdrop: always active (1) while the app is active, and
		/// following the window (0) otherwise, which shows the backdrop of a background app opaque as usual.
		/// </summary>
		public static long BackdropStateFor(bool appIsActive) => appIsActive ? 1 : 0;

		/// <summary>
		/// Sets the state of the backdrop view from whether the app is active. By default the view follows the
		/// window, and shows the backdrop only while the window is key. A click that brings the app back does
		/// not always make Uno's window key again, which left the backdrop opaque in the frontmost app. Called
		/// when the app is activated or deactivated (see <see cref="MacOSAppActivation"/>) and after Uno
		/// creates another backdrop view.
		/// </summary>
		public void SyncBackdropStateWithApp()
		{
			if (_window == IntPtr.Zero)
				return;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var effectView = FindContentSubview("NSVisualEffectView");
				var application = MacOSObjC.Msg(MacOSObjC.Class("NSApplication"), MacOSObjC.Sel("sharedApplication"));
				if (effectView == IntPtr.Zero || application == IntPtr.Zero)
					return;

				// An objc BOOL is returned in the low byte
				var active = (MacOSObjC.MsgUInt(application, MacOSObjC.Sel("isActive")) & 0xff) != 0;
				MacOSObjC.MsgVoid(effectView, MacOSObjC.Sel("setState:"), (IntPtr)BackdropStateFor(active));
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		/// <summary>
		/// The <c>NSVisualEffectView</c> Uno places behind its content for a <c>SystemBackdrop</c>, or zero while
		/// there is none. Uno creates another one each time the backdrop is set, so the value tells them apart;
		/// it is not retained and must not be used as an object.
		/// </summary>
		public IntPtr BackdropView
		{
			get
			{
				var pool = MacOSObjC.AutoreleasePoolPush();
				try
				{
					return FindContentSubview("NSVisualEffectView");
				}
				finally
				{
					MacOSObjC.AutoreleasePoolPop(pool);
				}
			}
		}

		/// <summary>
		/// Overrides the material of the <c>NSVisualEffectView</c> Uno places behind its content for a
		/// <c>SystemBackdrop</c>. Uno maps Mica to the near-opaque window-background materials, which show no
		/// translucency under the extended title bar. Returns <see langword="false"/> while Uno has not
		/// created the effect view yet.
		/// </summary>
		public bool SetBackdropMaterial(long material)
		{
			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var effectView = FindContentSubview("NSVisualEffectView");
				if (effectView == IntPtr.Zero)
					return false;

				MacOSObjC.MsgVoid(effectView, MacOSObjC.Sel("setMaterial:"), (IntPtr)material);
				return true;
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		/// <summary>
		/// Draws the theme background colour as a native layer between the backdrop and the Uno content.
		/// Uno renders translucent fills over the backdrop almost opaque and does not repaint the title bar
		/// area when the fill is cleared, so the tint is composited by Core Animation instead.
		/// </summary>
		public void SetBackdropTint(byte a, byte r, byte g, byte b)
		{
			if (_window == IntPtr.Zero)
				return;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var content = MacOSObjC.Msg(_window, MacOSObjC.Sel("contentView"));
				if (content == IntPtr.Zero)
					return;

				if (_tintView == IntPtr.Zero)
				{
					_tintView = MacOSObjC.MsgRect(MacOSObjC.Msg(MacOSObjC.Class("NSView"), MacOSObjC.Sel("alloc")), MacOSObjC.Sel("initWithFrame:"), default);
					MacOSObjC.MsgVoid(_tintView, MacOSObjC.Sel("setWantsLayer:"), (IntPtr)1);
					MacOSObjC.MsgVoid(_tintView, MacOSObjC.Sel("setAutoresizingMask:"), (IntPtr)(NSViewWidthSizable | NSViewHeightSizable));
				}

				// Keep the tint directly above the backdrop (or at the bottom when there is none); Uno recreates
				// the effect view when the backdrop changes.
				var effectView = FindContentSubview("NSVisualEffectView");
				MacOSObjC.MsgVoid(content, MacOSObjC.Sel("addSubview:positioned:relativeTo:"), _tintView,
					effectView == IntPtr.Zero ? NSWindowBelow : NSWindowAbove, effectView);
				MacOSObjC.MsgRect(_tintView, MacOSObjC.Sel("setFrame:"), MacOSObjC.GetBounds(content));

				var layer = MacOSObjC.Msg(_tintView, MacOSObjC.Sel("layer"));
				var color = MacOSObjC.CreateCGColor(a, r, g, b);
				MacOSObjC.MsgVoid(layer, MacOSObjC.Sel("setBackgroundColor:"), color);
				MacOSObjC.ReleaseCGColor(color);
				MacOSObjC.MsgVoid(_tintView, MacOSObjC.Sel("setHidden:"), a == 0 ? (IntPtr)1 : IntPtr.Zero);
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		private IntPtr FindContentSubview(string className)
		{
			if (_window == IntPtr.Zero)
				return IntPtr.Zero;

			var content = MacOSObjC.Msg(_window, MacOSObjC.Sel("contentView"));
			if (content == IntPtr.Zero)
				return IntPtr.Zero;

			var subviews = MacOSObjC.Msg(content, MacOSObjC.Sel("subviews"));
			var count = (long)MacOSObjC.MsgUInt(subviews, MacOSObjC.Sel("count"));
			for (var i = 0; i < count; i++)
			{
				var view = MacOSObjC.Msg(subviews, MacOSObjC.Sel("objectAtIndex:"), (IntPtr)i);
				if (MacOSObjC.GetClassName(view) == className)
					return view;
			}

			return IntPtr.Zero;
		}

		public void Dispose()
		{
			MacOSAppActivation.Unwatch(this);
			if (_tintView != IntPtr.Zero)
			{
				MacOSObjC.MsgVoid(_tintView, MacOSObjC.Sel("removeFromSuperview"));
				MacOSObjC.MsgVoid(_tintView, MacOSObjC.Sel("release"));
				_tintView = IntPtr.Zero;
			}

			_window = IntPtr.Zero;
		}
	}
}
