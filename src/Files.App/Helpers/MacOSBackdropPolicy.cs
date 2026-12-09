// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Enums;

namespace Files.App.Helpers
{
	/// <summary>The window backdrops Uno can show natively on macOS.</summary>
	public enum MacOSBackdropKind
	{
		None,
		Mica,
		MicaAlt,
		Acrylic,
	}

	/// <summary>The decisions about the macOS window backdrop that need neither AppKit nor a window.</summary>
	public static class MacOSBackdropPolicy
	{
		/// <summary>Returns the backdrop for a material from the settings. macOS has one acrylic material.</summary>
		public static MacOSBackdropKind KindFor(BackdropMaterialType material) => material switch
		{
			BackdropMaterialType.Mica => MacOSBackdropKind.Mica,
			BackdropMaterialType.MicaAlt => MacOSBackdropKind.MicaAlt,
			BackdropMaterialType.Acrylic or BackdropMaterialType.ThinAcrylic => MacOSBackdropKind.Acrylic,
			_ => MacOSBackdropKind.None,
		};

		/// <summary>
		/// Returns whether the backdrop has to be set again: Uno creates a new native view each time it is set, so
		/// it is set only for another kind, or after AppKit rebuilt the content views it sits in.
		/// </summary>
		public static bool NeedsNewBackdrop(MacOSBackdropKind? current, MacOSBackdropKind wanted, bool contentViewsRebuilt)
			=> contentViewsRebuilt || current != wanted;

		/// <summary>
		/// Returns whether the window gets a solid themed background before it is first shown. It hides the unpainted
		/// window while the app starts, but it would also cover a backdrop, so it is used only without one.
		/// </summary>
		public static bool UsesSolidWindowBackground(MacOSBackdropKind kind)
			=> kind == MacOSBackdropKind.None;

		/// <summary>Returns whether Uno's material is replaced natively: its Mica materials are nearly opaque.</summary>
		public static bool OverridesMaterial(MacOSBackdropKind kind)
			=> kind is MacOSBackdropKind.Mica or MacOSBackdropKind.MicaAlt;

		/// <summary>
		/// Returns whether the theme background colour is drawn as a native tint above the backdrop. Without a
		/// backdrop, or without access to the native window, it stays a XAML brush.
		/// </summary>
		public static bool UsesNativeTint(MacOSBackdropKind kind, bool hasNativeWindow)
			=> kind != MacOSBackdropKind.None && hasNativeWindow;
	}
}
