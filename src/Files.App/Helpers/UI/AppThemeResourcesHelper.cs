// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	public static class AppThemeResourcesHelper
	{
		/// <summary>
		/// Loads the resource styles from settings
		/// </summary>
		public static void LoadAppResources(this IResourcesService service, IAppearanceSettingsService appearance, bool applyThemeToggle = true)
		{
			var appThemeBackgroundColor = appearance.AppThemeBackgroundColor;
			var appThemeAddressBarBackgroundColor = appearance.AppThemeAddressBarBackgroundColor;
			var appThemeToolbarBackgroundColor = appearance.AppThemeToolbarBackgroundColor;
			var appThemeSidebarBackgroundColor = appearance.AppThemeSidebarBackgroundColor;
			var appThemeFileAreaBackgroundColor = appearance.AppThemeFileAreaBackgroundColor;
			var appThemeFileAreaSecondaryBackgroundColor = appearance.AppThemeFileAreaSecondaryBackgroundColor;
			var appThemeInfoPaneBackgroundColor = appearance.AppThemeInfoPaneBackgroundColor;
			var appThemeFontFamily = appearance.AppThemeFontFamily;

			try
			{
				// The default (transparent) lets the Windows Mica backdrop show through; on Linux keep the solid theme fill
				var backgroundColor = appThemeBackgroundColor.ParseColor();
				if (!OperatingSystem.IsLinux() || backgroundColor.A != 0)
					service.SetAppThemeBackgroundColor(backgroundColor);
			}
			catch
			{
				appearance.AppThemeBackgroundColor = "#00000000"; // reset to default
				service.SetAppThemeBackgroundColor("#00000000".ParseColor());
			}

			if (!string.IsNullOrWhiteSpace(appThemeAddressBarBackgroundColor))
			{
				try
				{
					service.SetAppThemeAddressBarBackgroundColor(appThemeAddressBarBackgroundColor.ParseColor());
				}
				catch
				{
					appearance.AppThemeAddressBarBackgroundColor = ""; // reset to default
				}
			}

			if (!string.IsNullOrWhiteSpace(appThemeToolbarBackgroundColor))
			{
				try
				{
					service.SetAppThemeToolbarBackgroundColor(appThemeToolbarBackgroundColor.ParseColor());
				}
				catch
				{
					appearance.AppThemeAddressBarBackgroundColor = ""; //reset to default
				}
			}

			if (!string.IsNullOrWhiteSpace(appThemeSidebarBackgroundColor))
			{
				try
				{
					service.SetAppThemeSidebarBackgroundColor(appThemeSidebarBackgroundColor.ParseColor());
				}
				catch
				{
					appearance.AppThemeSidebarBackgroundColor = ""; //reset to default
				}
			}

			if (!string.IsNullOrWhiteSpace(appThemeFileAreaBackgroundColor))
			{
				try
				{
					service.SetAppThemeFileAreaBackgroundColor(appThemeFileAreaBackgroundColor.ParseColor());
				}
				catch
				{
					appearance.AppThemeFileAreaBackgroundColor = ""; //reset to default
				}
			}

			if (!string.IsNullOrWhiteSpace(appThemeFileAreaSecondaryBackgroundColor))
			{
				try
				{
					service.SetAppThemeFileAreaSecondaryBackgroundColor(appThemeFileAreaSecondaryBackgroundColor.ParseColor());
				}
				catch
				{
					appearance.AppThemeFileAreaSecondaryBackgroundColor = ""; //reset to default
				}
			}

			if (!string.IsNullOrWhiteSpace(appThemeInfoPaneBackgroundColor))
			{
				try
				{
					service.SetAppThemeInfoPaneBackgroundColor(appThemeInfoPaneBackgroundColor.ParseColor());
				}
				catch
				{
					appearance.AppThemeInfoPaneBackgroundColor = ""; //reset to default
				}
			}

			if (appThemeFontFamily != Constants.Appearance.StandardFont)
				service.SetAppThemeFontFamily(appThemeFontFamily);

			if (applyThemeToggle)
				service.ApplyResources();
			else
				service.PrepareResources();
		}
	}
}
