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
		ThinAcrylic,
	}

	/// <summary>The decisions about the macOS window backdrop that need neither AppKit nor a window.</summary>
	public static class MacOSBackdropPolicy
	{
		/// <summary>Returns the backdrop for a material from the settings.</summary>
		public static MacOSBackdropKind KindFor(BackdropMaterialType material) => material switch
		{
			BackdropMaterialType.Mica => MacOSBackdropKind.Mica,
			BackdropMaterialType.MicaAlt => MacOSBackdropKind.MicaAlt,
			BackdropMaterialType.Acrylic => MacOSBackdropKind.Acrylic,
			BackdropMaterialType.ThinAcrylic => MacOSBackdropKind.ThinAcrylic,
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

		/// <summary>
		/// Returns whether the native view of a backdrop that was just set can be customised. Uno creates it a
		/// moment after the backdrop is set, and until then the view of the previous backdrop may still be found,
		/// so the caller waits for another view and gives up after <paramref name="maxAttempts"/> tries.
		/// </summary>
		public static bool BackdropViewIsReady(nint previous, nint current, int attempts, int maxAttempts)
			=> attempts >= maxAttempts || (current != 0 && current != previous);

		/// <summary>
		/// Returns the <c>NSVisualEffectMaterial</c> shown for a backdrop, or <see langword="null"/> without one.
		/// Uno's own choice is replaced: its Mica materials are nearly opaque, and it shows both acrylic materials
		/// the same. AppKit's materials are fixed, so these are the nearest to the Windows ones, from the least to
		/// the most see-through: title bar (3) for Mica, menu (5) for Mica Alt, popover (6) for Acrylic and
		/// HUD window (13) for Thin Acrylic.
		/// </summary>
		public static long? NativeMaterial(MacOSBackdropKind kind) => kind switch
		{
			MacOSBackdropKind.Mica => 3,
			MacOSBackdropKind.MicaAlt => 5,
			MacOSBackdropKind.Acrylic => 6,
			MacOSBackdropKind.ThinAcrylic => 13,
			_ => null,
		};

		/// <summary>
		/// Returns whether the theme background colour is drawn as a native tint above the backdrop. Without a
		/// backdrop, or without access to the native window, it stays a XAML brush.
		/// </summary>
		public static bool UsesNativeTint(MacOSBackdropKind kind, bool hasNativeWindow)
			=> kind != MacOSBackdropKind.None && hasNativeWindow;
	}
}
