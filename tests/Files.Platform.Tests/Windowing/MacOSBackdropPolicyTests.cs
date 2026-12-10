// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Data.Enums;
using Files.App.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Windowing
{
	[TestClass]
	public sealed class MacOSBackdropPolicyTests
	{
		[TestMethod]
		[DataRow(BackdropMaterialType.Solid, MacOSBackdropKind.None)]
		[DataRow(BackdropMaterialType.Mica, MacOSBackdropKind.Mica)]
		[DataRow(BackdropMaterialType.MicaAlt, MacOSBackdropKind.MicaAlt)]
		[DataRow(BackdropMaterialType.Acrylic, MacOSBackdropKind.Acrylic)]
		[DataRow(BackdropMaterialType.ThinAcrylic, MacOSBackdropKind.ThinAcrylic)]
		public void EachMaterialHasItsBackdrop(BackdropMaterialType material, MacOSBackdropKind expected)
			=> Assert.AreEqual(expected, MacOSBackdropPolicy.KindFor(material));

		[TestMethod]
		[DataRow(MacOSBackdropKind.None, true)]
		[DataRow(MacOSBackdropKind.Mica, false)]
		[DataRow(MacOSBackdropKind.MicaAlt, false)]
		[DataRow(MacOSBackdropKind.Acrylic, false)]
		[DataRow(MacOSBackdropKind.ThinAcrylic, false)]
		public void OnlyAWindowWithoutABackdropGetsASolidBackground(MacOSBackdropKind kind, bool expected)
			=> Assert.AreEqual(expected, MacOSBackdropPolicy.UsesSolidWindowBackground(kind));

		[TestMethod]
		public void EveryMaterialOfTheSettingIsMapped()
		{
			// A material added later must be given a backdrop on purpose rather than fall through to none
			foreach (var material in Enum.GetValues<BackdropMaterialType>())
			{
				if (material != BackdropMaterialType.Solid)
					Assert.AreNotEqual(MacOSBackdropKind.None, MacOSBackdropPolicy.KindFor(material), material.ToString());
			}
		}

		[TestMethod]
		public void TheBackdropIsSetOnlyWhenSomethingChanged()
		{
			// The first time, whatever the kind
			Assert.IsTrue(MacOSBackdropPolicy.NeedsNewBackdrop(null, MacOSBackdropKind.None, contentViewsRebuilt: false));
			Assert.IsTrue(MacOSBackdropPolicy.NeedsNewBackdrop(null, MacOSBackdropKind.Mica, contentViewsRebuilt: false));

			// Another material
			Assert.IsTrue(MacOSBackdropPolicy.NeedsNewBackdrop(MacOSBackdropKind.Mica, MacOSBackdropKind.Acrylic, contentViewsRebuilt: false));
			Assert.IsTrue(MacOSBackdropPolicy.NeedsNewBackdrop(MacOSBackdropKind.Mica, MacOSBackdropKind.None, contentViewsRebuilt: false));

			// The same material: setting it again would make Uno create another native view
			Assert.IsFalse(MacOSBackdropPolicy.NeedsNewBackdrop(MacOSBackdropKind.Mica, MacOSBackdropKind.Mica, contentViewsRebuilt: false));
			Assert.IsFalse(MacOSBackdropPolicy.NeedsNewBackdrop(MacOSBackdropKind.None, MacOSBackdropKind.None, contentViewsRebuilt: false));

			// The same material after AppKit rebuilt the content views
			Assert.IsTrue(MacOSBackdropPolicy.NeedsNewBackdrop(MacOSBackdropKind.Mica, MacOSBackdropKind.Mica, contentViewsRebuilt: true));
		}

		[TestMethod]
		public void EveryBackdropHasItsNativeMaterial()
		{
			Assert.IsNull(MacOSBackdropPolicy.NativeMaterial(MacOSBackdropKind.None));
			foreach (var kind in Enum.GetValues<MacOSBackdropKind>())
			{
				if (kind != MacOSBackdropKind.None)
					Assert.IsNotNull(MacOSBackdropPolicy.NativeMaterial(kind), kind.ToString());
			}
		}

		[TestMethod]
		public void EveryBackdropLooksDifferent()
		{
			// Uno shows both acrylic materials the same, and both Mica materials nearly opaque
			var mica = MacOSBackdropPolicy.NativeMaterial(MacOSBackdropKind.Mica);
			var acrylic = MacOSBackdropPolicy.NativeMaterial(MacOSBackdropKind.Acrylic);
			var thin = MacOSBackdropPolicy.NativeMaterial(MacOSBackdropKind.ThinAcrylic);
			Assert.AreNotEqual(acrylic, thin);
			Assert.AreNotEqual(mica, acrylic);
			Assert.AreNotEqual(mica, thin);
			var micaAlt = MacOSBackdropPolicy.NativeMaterial(MacOSBackdropKind.MicaAlt);
			Assert.AreNotEqual(mica, micaAlt);
			Assert.AreNotEqual(micaAlt, acrylic);
			Assert.AreNotEqual(micaAlt, thin);
		}

		[TestMethod]
		public void SwitchingBetweenTheAcrylicMaterialsSetsTheBackdropAgain()
			=> Assert.IsTrue(MacOSBackdropPolicy.NeedsNewBackdrop(MacOSBackdropKind.Acrylic, MacOSBackdropKind.ThinAcrylic, contentViewsRebuilt: false));

		[TestMethod]
		[DataRow(MacOSBackdropKind.None, true, false)]
		[DataRow(MacOSBackdropKind.Mica, false, false)]
		[DataRow(MacOSBackdropKind.Mica, true, true)]
		[DataRow(MacOSBackdropKind.MicaAlt, true, true)]
		[DataRow(MacOSBackdropKind.Acrylic, true, true)]
		public void TheBackgroundColourIsANativeTintOnlyAboveABackdrop(MacOSBackdropKind kind, bool hasNativeWindow, bool expected)
			=> Assert.AreEqual(expected, MacOSBackdropPolicy.UsesNativeTint(kind, hasNativeWindow));

		[TestMethod]
		public void TheBackdropViewIsReadyOnceUnoMadeAnotherOne()
		{
			// Nothing yet, and the view of the backdrop that is being replaced, are not the new view
			Assert.IsFalse(MacOSBackdropPolicy.BackdropViewIsReady(previous: 0, current: 0, attempts: 1, maxAttempts: 30));
			Assert.IsFalse(MacOSBackdropPolicy.BackdropViewIsReady(previous: 7, current: 7, attempts: 1, maxAttempts: 30));
			Assert.IsFalse(MacOSBackdropPolicy.BackdropViewIsReady(previous: 7, current: 0, attempts: 1, maxAttempts: 30));

			Assert.IsTrue(MacOSBackdropPolicy.BackdropViewIsReady(previous: 0, current: 7, attempts: 1, maxAttempts: 30));
			Assert.IsTrue(MacOSBackdropPolicy.BackdropViewIsReady(previous: 7, current: 9, attempts: 1, maxAttempts: 30));
		}

		[TestMethod]
		public void TheWaitForTheBackdropViewEnds()
		{
			// Uno may keep the view, or a new one may get the old address: the wait must not go on for ever
			Assert.IsFalse(MacOSBackdropPolicy.BackdropViewIsReady(previous: 7, current: 7, attempts: 29, maxAttempts: 30));
			Assert.IsTrue(MacOSBackdropPolicy.BackdropViewIsReady(previous: 7, current: 7, attempts: 30, maxAttempts: 30));
			Assert.IsTrue(MacOSBackdropPolicy.BackdropViewIsReady(previous: 0, current: 0, attempts: 30, maxAttempts: 30));
		}
	}
}
