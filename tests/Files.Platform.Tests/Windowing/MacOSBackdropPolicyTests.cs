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
		[DataRow(BackdropMaterialType.ThinAcrylic, MacOSBackdropKind.Acrylic)]
		public void EachMaterialHasItsBackdrop(BackdropMaterialType material, MacOSBackdropKind expected)
			=> Assert.AreEqual(expected, MacOSBackdropPolicy.KindFor(material));

		[TestMethod]
		[DataRow(MacOSBackdropKind.None, true)]
		[DataRow(MacOSBackdropKind.Mica, false)]
		[DataRow(MacOSBackdropKind.MicaAlt, false)]
		[DataRow(MacOSBackdropKind.Acrylic, false)]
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
		[DataRow(MacOSBackdropKind.None, false)]
		[DataRow(MacOSBackdropKind.Mica, true)]
		[DataRow(MacOSBackdropKind.MicaAlt, true)]
		[DataRow(MacOSBackdropKind.Acrylic, false)]
		public void OnlyTheMicaMaterialsAreReplacedNatively(MacOSBackdropKind kind, bool expected)
			=> Assert.AreEqual(expected, MacOSBackdropPolicy.OverridesMaterial(kind));

		[TestMethod]
		[DataRow(MacOSBackdropKind.None, true, false)]
		[DataRow(MacOSBackdropKind.Mica, false, false)]
		[DataRow(MacOSBackdropKind.Mica, true, true)]
		[DataRow(MacOSBackdropKind.MicaAlt, true, true)]
		[DataRow(MacOSBackdropKind.Acrylic, true, true)]
		public void TheBackgroundColourIsANativeTintOnlyAboveABackdrop(MacOSBackdropKind kind, bool hasNativeWindow, bool expected)
			=> Assert.AreEqual(expected, MacOSBackdropPolicy.UsesNativeTint(kind, hasNativeWindow));
	}
}
