// Copyright (c) Files Community
// Licensed under the MIT License.

#if !WINDOWS
using Files.Platform.Abstractions;
using Files.Platform.MacOS;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Files.App
{
	/// <summary>
	/// macOS window chrome. Uno 6.7 does not implement <c>AppWindowTitleBar</c> customization on macOS,
	/// so the content is extended under the native title bar through AppKit (see
	/// <see cref="MacOSWindowChrome"/>); the traffic-light buttons and native window dragging are kept.
	/// </summary>
	public sealed partial class MainWindow
	{
		/// <summary>macOS draws no client-side Wayland decorations.</summary>
		internal bool IsWaylandWindow => false;
		private MacOSWindowChrome? _macChrome;
		private string? _macWindowTitle;
		private bool _macAppearanceHooked;
		private bool _macCloseHooked;

		/// <inheritdoc cref="MainWindow.Linux.cs"/>
		public bool UseClientSideDecorations => OperatingSystem.IsMacOS() &&
			Ioc.Default.GetRequiredService<ILocalSettingsStore>().Get("UseClientSideDecorations", true);

		/// <summary>The traffic-light buttons are native on macOS, so no client-side caption buttons are drawn.</summary>
		public bool HasClientSideDecorations => false;

		public bool IsWindowMaximized => AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

		public event EventHandler? ChromeChanged;

		internal static string FormatRootModeTitle(string title) => title;

		internal void PrepareDesktopWindow()
		{
			if (!OperatingSystem.IsMacOS())
				return;

			var isDark = (Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark;
			var color = isDark
				? Windows.UI.Color.FromArgb(255, 32, 32, 32)
				: Windows.UI.Color.FromArgb(255, 243, 243, 243);
			var brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
			Uno.UI.Xaml.WindowHelper.SetBackground(this, brush);
			if (Content is Microsoft.UI.Xaml.Controls.Control rootControl)
				rootControl.Background = brush;
		}

		public void InitializeChrome()
		{
			if (!OperatingSystem.IsMacOS())
				return;

			_macChrome ??= MacOSWindowChrome.TryCreate();
			_macChrome?.ExtendContentIntoTitleBar(UseClientSideDecorations);
			if (_macWindowTitle is not null)
				_macChrome?.SetTitle(_macWindowTitle);
			ApplyMacOSAppearance();
			if (!_macAppearanceHooked && Content is FrameworkElement root)
			{
				_macAppearanceHooked = true;
				root.ActualThemeChanged += (_, _) => ApplyMacOSAppearance();
			}
			if (!_macCloseHooked)
			{
				_macCloseHooked = true;
				AppWindow.Closing += OnMacAppWindowClosing;
				Closed += (_, _) => AppWindow.Closing -= OnMacAppWindowClosing;
			}
			ChromeChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>
		/// The red button minimises the window instead of closing it, which would quit the app. Cmd+W closes the
		/// selected tab and never reaches this handler. Quitting (Cmd+Q, the Dock or the app menu) ends the
		/// application without asking the window, so it still quits.
		/// </summary>
		private void OnMacAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
		{
			if (AppWindow.Presenter is not OverlappedPresenter presenter ||
				!MacOSWindowChrome.MinimisesOnClose(MainPageViewModel.AppInstances.Count, _macChrome?.IsFullScreen == true))
			{
				return;
			}

			args.Cancel = true;
			presenter.Minimize();
		}

		/// <summary>
		/// Keeps the native <c>NSAppearance</c> in sync with the app theme so the title bar matches the app
		/// rather than the system appearance.
		/// </summary>
		private void ApplyMacOSAppearance()
			=> _macChrome?.SetAppearance((Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark);

		public void SetClientSideDecorations(bool enabled)
		{
			Ioc.Default.GetRequiredService<ILocalSettingsStore>().Set("UseClientSideDecorations", enabled);
			InitializeChrome();
		}

		public void UpdateWindowTitle(string title)
		{
			_macWindowTitle = title;
			Title = title;
			_macChrome?.SetTitle(title);
		}

		public void ToggleWindowMaximize()
		{
			if (AppWindow.Presenter is OverlappedPresenter presenter)
			{
				if (presenter.State == OverlappedPresenterState.Maximized)
					presenter.Restore();
				else
					presenter.Maximize();
			}
		}

		public void UpdateChromeRegions(int dragStart, int titleHeight)
		{
		}
	}
}
#endif
