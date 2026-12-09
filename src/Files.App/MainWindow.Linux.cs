// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.Abstractions;
using Files.Platform.Abstractions.Appearance;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Media;
using Files.Platform.Linux.Windowing;
using Files.Platform.Linux.Elevation;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Uno.UI.NativeElementHosting;

namespace Files.App
{
	public sealed partial class MainWindow
	{
		private X11WindowChrome? _desktopChrome;
		private PropertyChangedEventHandler? _appearanceChanged;
		private EventHandler? _systemAppearanceChanged;
		private bool _chromeEventsAttached;
		private int _dragStart;
		private int _titleHeight;
		private string? _desktopWindowTitle;
#if UNO_WAYLAND
		private bool _waylandWindow;
		// The Wayland host implements caption regions, move and maximize itself (InputNonClientPointerSource, presenter).
		internal bool IsWaylandWindow => _waylandWindow;
#else
		internal bool IsWaylandWindow => false;
#endif
		public bool UseClientSideDecorations => OperatingSystem.IsLinux() &&
			Ioc.Default.GetRequiredService<ILocalSettingsStore>().Get("UseClientSideDecorations", true);
		public bool HasClientSideDecorations => (_desktopChrome?.SupportsClientSideDecorations == true || IsWaylandWindow) && UseClientSideDecorations;
		public bool IsWindowMaximized => _desktopChrome?.IsMaximized ??
			(IsWaylandWindow && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized });
		public event EventHandler? ChromeChanged;

		internal static string FormatRootModeTitle(string title) => title + (RootActionsAvailability.Mode.Indicator switch
		{
			RootModeIndicator.RootMode => Strings.DesktopRootModeSuffix.GetLocalizedResource(),
			RootModeIndicator.RunningAsRoot => Strings.DesktopRunningAsRootSuffix.GetLocalizedResource(),
			_ => string.Empty,
		});

		internal void PrepareDesktopWindow()
		{
			if (!OperatingSystem.IsLinux())
				return;

			InitializeChrome();
		}

		public void InitializeChrome()
		{
			if (!OperatingSystem.IsLinux())
				return;

			var nativeWindow = Uno.UI.Xaml.WindowHelper.GetNativeWindow(this);
			if (_desktopChrome is null && nativeWindow is X11NativeWindow native)
				_desktopChrome = X11WindowChrome.TryCreate((nuint)native.WindowId);
#if UNO_WAYLAND
			// Only the X11 and Wayland hosts are registered, so any other native window is the Wayland surface.
			_waylandWindow = nativeWindow is not null and not X11NativeWindow;
#endif

			if (!HasClientSideDecorations)
				_desktopChrome?.HideRegions();
			if (_desktopWindowTitle is not null)
				_desktopChrome?.SetTitle(_desktopWindowTitle);

			ExtendsContentIntoTitleBar = HasClientSideDecorations;
			if (AppWindow.Presenter is OverlappedPresenter presenter)
				presenter.SetBorderAndTitleBar(!HasClientSideDecorations, !HasClientSideDecorations);

			if (!_chromeEventsAttached)
			{
				_chromeEventsAttached = true;
				AppWindow.Changed += (_, _) =>
				{
					UpdateChromeRegions(_dragStart, _titleHeight);
					ChromeChanged?.Invoke(this, EventArgs.Empty);
				};
				Closed += (_, _) =>
				{
					Ioc.Default.GetRequiredService<IAppearanceSettingsService>().PropertyChanged -= _appearanceChanged;
					Ioc.Default.GetRequiredService<ISystemAppearanceService>().Changed -= _systemAppearanceChanged;
					X11AppearanceSupport.Changed -= _systemAppearanceChanged;
					_desktopChrome?.Dispose(); _desktopChrome = null;
				};

				var appearance = Ioc.Default.GetRequiredService<IAppearanceSettingsService>();
				_appearanceChanged = (_, e) =>
				{
					if (e.PropertyName is nameof(IAppearanceSettingsService.WindowOpacity) or nameof(IAppearanceSettingsService.BackdropMode) or nameof(IAppearanceSettingsService.BackgroundOpacity)
						or nameof(IAppearanceSettingsService.AppThemeMode) or nameof(IAppearanceSettingsService.ColourSource) or nameof(IAppearanceSettingsService.UseAdwaitaTheme)
						or nameof(IAppearanceSettingsService.AppThemeBackgroundColor))
						DispatcherQueue.TryEnqueue(ApplyDesktopWindowOpacity);
				};
				appearance.PropertyChanged += _appearanceChanged;
				_systemAppearanceChanged = (_, _) => DispatcherQueue.TryEnqueue(ApplyDesktopWindowOpacity);
				Ioc.Default.GetRequiredService<ISystemAppearanceService>().Changed += _systemAppearanceChanged;
				X11AppearanceSupport.Changed += _systemAppearanceChanged;
			}
			ApplyDesktopWindowOpacity();
			ChromeChanged?.Invoke(this, EventArgs.Empty);
		}

		private void ApplyDesktopWindowOpacity()
		{
			var appearance = Ioc.Default.GetRequiredService<IAppearanceSettingsService>();
			var highContrast = Ioc.Default.GetRequiredService<ISystemAppearanceService>().Current.HighContrast == true;
			var support = X11AppearanceSupport.Current;
			_desktopChrome?.SetWindowOpacity(!highContrast && support.WindowOpacity == OpacitySupport.Supported ? appearance.WindowOpacity : 1);
			var mode = support.Resolve(appearance.BackdropMode, highContrast);
			var backgroundColor = mode == BackdropMode.Solid
				? ResolveSolidBackgroundColor(appearance, highContrast)
				: Colors.Transparent;
			var brush = new SolidColorBrush(backgroundColor);
			Uno.UI.Xaml.WindowHelper.SetBackground(this, brush);
			if (Content is Microsoft.UI.Xaml.Controls.Control rootControl)
				rootControl.Background = brush;
			_desktopChrome?.SetBlur(mode == BackdropMode.Blur);
		}

		private static Windows.UI.Color ResolveSolidBackgroundColor(IAppearanceSettingsService appearance, bool highContrast)
		{
			if (highContrast)
				return Colors.Black;

			var systemDark = Ioc.Default.GetService<ISystemAppearanceService>()?.Current.IsDark
				?? Files.Platform.Linux.Theme.LinuxColorScheme.IsDark;
			var dark = appearance.AppThemeMode == "Dark" || (appearance.AppThemeMode == "Default" && systemDark);

			var resource = FindThemeResource(Application.Current.Resources, dark ? "Dark" : "Light", "App.Theme.BackgroundBrush");
			if (resource is SolidColorBrush brush && brush.Color.A > 0)
				return brush.Color;
			if (resource is Windows.UI.Color color && color.A > 0)
				return color;

			return dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243);
		}

		private static object? FindThemeResource(ResourceDictionary dictionary, string theme, string key)
		{
			if (dictionary.Keys.Contains(key))
				return dictionary[key];
			if (dictionary.ThemeDictionaries.TryGetValue(theme, out var themed) && themed is ResourceDictionary resources && resources.Keys.Contains(key))
				return resources[key];
			foreach (var merged in dictionary.MergedDictionaries.Reverse())
				if (FindThemeResource(merged, theme, key) is { } value)
					return value;
			return null;
		}

		public void SetClientSideDecorations(bool enabled)
		{
			Ioc.Default.GetRequiredService<ILocalSettingsStore>().Set("UseClientSideDecorations", enabled);
			InitializeChrome();
		}

		public void UpdateWindowTitle(string title)
		{
			// Uno 6.7 can leave the native title unchanged after setting AppWindow.Title.
			_desktopWindowTitle = title;
			_desktopChrome?.SetTitle(title);
		}

		public void ToggleWindowMaximize()
		{
			if (_desktopChrome is not null)
				_desktopChrome.ToggleMaximize();
			else if (IsWaylandWindow && AppWindow.Presenter is OverlappedPresenter presenter)
			{
				if (presenter.State == OverlappedPresenterState.Maximized)
					presenter.Restore();
				else
					presenter.Maximize();
			}
		}

		public void UpdateChromeRegions(int dragStart, int titleHeight)
		{
			_dragStart = dragStart;
			_titleHeight = titleHeight;
			if (IsWaylandWindow && !HasClientSideDecorations)
				InputNonClientPointerSource.GetForWindowId(AppWindow.Id).ClearRegionRects(NonClientRegionKind.Caption);
			if (!HasClientSideDecorations || Content is not FrameworkElement root || root.XamlRoot is null)
				return;

			var scale = root.XamlRoot.RasterizationScale;
			if (IsWaylandWindow)
			{
				// Unhandled presses in the caption start an interactive move; double-click toggles maximize.
				InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Caption,
				[
					new() { X = (int)(dragStart * scale), Width = (int)(Math.Max(0, root.ActualWidth - dragStart - 138) * scale), Height = (int)(titleHeight * scale) },
				]);
				return;
			}
			_desktopChrome?.SetRegions((int)(root.ActualWidth * scale), (int)(root.ActualHeight * scale),
				(int)(dragStart * scale), (int)((root.ActualWidth - dragStart - 138) * scale),
				(int)(titleHeight * scale), Math.Max(1, (int)(5 * scale)));
		}
	}
}
