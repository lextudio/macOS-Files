// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Input;
#if DESKTOP_MACOS
using Files.Platform.MacOS;
#endif

namespace Files.App.UserControls.TabBar
{
	public sealed partial class TabBar
	{
		private void InitializeCaptionButtons()
		{
			// Linux draws its own caption buttons; macOS keeps the native traffic lights but still
			// needs the chrome initialized (content extended under the title bar).
			if (OperatingSystem.IsWindows())
				return;

			MainWindow.Instance.InitializeChrome();
			MainWindow.Instance.ChromeChanged -= OnChromeChanged;
			MainWindow.Instance.ChromeChanged += OnChromeChanged;
			Unloaded -= CaptionButtons_Unloaded;
			Unloaded += CaptionButtons_Unloaded;
			UpdateCaptionButtons();
			_ = NavigationHelpers.UpdateInstancePropertiesAsync(Items.ElementAtOrDefault(App.AppModel.TabStripSelectedIndex)?.NavigationParameter?.NavigationParameter);
		}

		private void CaptionButtons_Unloaded(object sender, RoutedEventArgs e)
			=> MainWindow.Instance.ChromeChanged -= OnChromeChanged;

		private void OnChromeChanged(object? sender, EventArgs e) => UpdateCaptionButtons();

		private void UpdateCaptionButtons()
		{
			var window = MainWindow.Instance;
			CaptionButtons.Visibility = window.HasClientSideDecorations ? Visibility.Visible : Visibility.Collapsed;
			ClientSideDecorationsMenuItem.Visibility = Visibility.Visible;
			ClientSideDecorationsMenuItem.IsChecked = window.UseClientSideDecorations;
			var maximizeLabel = (window.IsWindowMaximized ? "DesktopRestoreWindow" : "DesktopMaximizeWindow").GetLocalizedResource();
			AutomationProperties.SetName(MaximizeButton, maximizeLabel);
			ToolTipService.SetToolTip(MaximizeButton, maximizeLabel);
			MaximizeIcon.Glyph = window.IsWindowMaximized ? "\uE923" : "\uE922";
			UpdateTitleBarInsets();
		}

		private void ClientSideDecorationsMenuItem_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.Instance.SetClientSideDecorations(ClientSideDecorationsMenuItem.IsChecked);
		}

		private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => MinimizeWindow();

		private static void MinimizeWindow()
		{
			if (MainWindow.Instance.AppWindow.Presenter is OverlappedPresenter presenter)
				presenter.Minimize();
		}

		private void MaximizeWindow_Click(object sender, RoutedEventArgs e)
		{
			MainWindow.Instance.ToggleWindowMaximize();
		}

		/// <summary>
		/// macOS extends the content under the title bar, so AppKit never sees a double-click on the empty
		/// strip to the right of the tabs; do what the user chose for a title bar in System Settings.
		/// </summary>
		private void DragAreaRectangle_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
#if DESKTOP_MACOS
			switch (MacOSTitleBarDoubleClick.Read())
			{
				case TitleBarDoubleClickAction.Zoom:
					MainWindow.Instance.ToggleWindowMaximize();
					break;
				case TitleBarDoubleClickAction.Minimize:
					MinimizeWindow();
					break;
			}

			e.Handled = true;
#endif
		}

		private void CloseWindow_Click(object sender, RoutedEventArgs e) => MainWindow.Instance.Close();
	}
}
