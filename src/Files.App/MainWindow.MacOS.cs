// Copyright (c) Files Community
// Licensed under the MIT License.

#if !WINDOWS
using Files.Platform.Abstractions;
using Files.Platform.MacOS;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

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
		private Windows.UI.Color _macBackgroundTint;
		private DispatcherQueueTimer? _macBackdropTimer;
		private MacOSBackdropKind? _macBackdropKind;
		private IUserSettingsService? _macBackdropSettings;

		/// <summary>The NSVisualEffectView material used for Mica: the translucent title-bar material (Uno's default is near-opaque).</summary>
		private const long MacMicaMaterial = 3;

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

			var material = Ioc.Default.GetRequiredService<IUserSettingsService>().AppearanceSettingsService.AppThemeBackdropMaterial;
			if (!MacOSBackdropPolicy.UsesSolidWindowBackground(MacOSBackdropPolicy.KindFor(material)))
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

			var hadChrome = _macChrome is not null;
			_macChrome ??= MacOSWindowChrome.TryCreate();

			// Changing NSWindow.styleMask can rebuild its content hierarchy, so the backdrop is set again after it
			// to keep the NSVisualEffectView behind the newly extended content view.
			var styleChanged = _macChrome?.ExtendContentIntoTitleBar(UseClientSideDecorations) == true;
			ApplyMacOSBackdrop(contentViewsRebuilt: styleChanged || hadChrome != (_macChrome is not null));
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
		/// Sets the window backdrop for the material chosen in the settings. This runs from
		/// <see cref="InitializeChrome"/>, which is first called once the window is shown: Uno 7.2 sets the window's
		/// style again when it shows the window, which would undo an extension made before. Uno creates a native
		/// <c>NSVisualEffectView</c> only for its built-in <c>MicaBackdrop</c> and <c>DesktopAcrylicBackdrop</c>, and
		/// creates a new one each time the backdrop is set, so it is set only when something changed.
		/// </summary>
		private void ApplyMacOSBackdrop(bool contentViewsRebuilt)
		{
			if (_macBackdropSettings is null)
			{
				_macBackdropSettings = Ioc.Default.GetRequiredService<IUserSettingsService>();
				_macBackdropSettings.OnSettingChangedEvent += OnMacBackdropSettingChanged;
				Closed += OnMacBackdropWindowClosed;
			}

			var kind = MacOSBackdropPolicy.KindFor(_macBackdropSettings.AppearanceSettingsService.AppThemeBackdropMaterial);
			if (!MacOSBackdropPolicy.NeedsNewBackdrop(_macBackdropKind, kind, contentViewsRebuilt))
				return;

			_macBackdropKind = kind;
			if (!MacOSBackdropPolicy.UsesSolidWindowBackground(kind))
				ClearSolidWindowBackground();

			SystemBackdrop = kind switch
			{
				MacOSBackdropKind.Mica => new MicaBackdrop { Kind = MicaKind.Base },
				MacOSBackdropKind.MicaAlt => new MicaBackdrop { Kind = MicaKind.BaseAlt },
				MacOSBackdropKind.Acrylic => new DesktopAcrylicBackdrop(),
				_ => null,
			};
			ApplyMacBackdropNative(kind);
		}

		/// <summary>
		/// Removes the solid background <see cref="PrepareDesktopWindow"/> set when the app started without a
		/// backdrop, so that a backdrop chosen later in the settings is not covered by it.
		/// </summary>
		private void ClearSolidWindowBackground()
		{
			var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
			Uno.UI.Xaml.WindowHelper.SetBackground(this, transparent);
			if (Content is Microsoft.UI.Xaml.Controls.Control rootControl)
				rootControl.Background = transparent;
		}

		private void OnMacBackdropSettingChanged(object? sender, SettingChangedEventArgs e)
		{
			if (e.SettingName == nameof(IAppearanceSettingsService.AppThemeBackdropMaterial))
				DispatcherQueue.TryEnqueue(() => ApplyMacOSBackdrop(contentViewsRebuilt: false));
		}

		private void OnMacBackdropWindowClosed(object sender, WindowEventArgs e)
		{
			Closed -= OnMacBackdropWindowClosed;
			_macBackdropTimer?.Stop();
			_macBackdropTimer = null;
			if (_macBackdropSettings is not null)
			{
				_macBackdropSettings.OnSettingChangedEvent -= OnMacBackdropSettingChanged;
				_macBackdropSettings = null;
			}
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
		/// Sets the theme background colour. With a backdrop it is drawn natively between the backdrop and the
		/// content (see <see cref="MacOSWindowChrome.SetBackdropTint"/>); without one it stays a XAML brush.
		/// </summary>
		internal void SetMacBackgroundTint(Windows.UI.Color color)
		{
			_macBackgroundTint = color;
			ApplyMacBackgroundTint();
		}

		private void ApplyMacBackgroundTint()
		{
			const string key = "App.Theme.BackgroundBrush";
			var resources = Application.Current.Resources;
			var native = MacOSBackdropPolicy.UsesNativeTint(_macBackdropKind ?? MacOSBackdropKind.None, _macChrome is not null);
			if (native || _macBackgroundTint.A == 0)
				resources.Remove(key);
			else
				resources[key] = new Microsoft.UI.Xaml.Media.SolidColorBrush(_macBackgroundTint);

			var tint = native ? _macBackgroundTint : default;
			_macChrome?.SetBackdropTint(tint.A, tint.R, tint.G, tint.B);
		}

		/// <summary>
		/// Applies the native backdrop customisations once Uno has created its effect view, which happens
		/// asynchronously after <see cref="Window.SystemBackdrop"/> is set.
		/// </summary>
		private void ApplyMacBackdropNative(MacOSBackdropKind kind)
		{
			ApplyMacBackgroundTint();
			_macBackdropTimer?.Stop();
			_macBackdropTimer = null;
			if (_macChrome is null || !MacOSBackdropPolicy.OverridesMaterial(kind))
				return;

			_macBackdropTimer = DispatcherQueue.CreateTimer();
			_macBackdropTimer.Interval = TimeSpan.FromMilliseconds(100);
			var attempts = 0;
			_macBackdropTimer.Tick += (timer, _) =>
			{
				if (_macChrome?.SetBackdropMaterial(MacMicaMaterial) != false || ++attempts >= 30)
				{
					timer.Stop();
					// The tint has to sit above the effect view, which may not have existed on the first pass.
					ApplyMacBackgroundTint();
				}
			};
			_macBackdropTimer.Start();
		}

		/// <summary>
		/// Keeps the native <c>NSAppearance</c> in sync with the app theme so the title bar and the
		/// backdrop material match the app rather than the system appearance.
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
