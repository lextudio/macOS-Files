// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Shared.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Navigation
{
	[TestClass]
	public sealed class AppBundleNameTests
	{
		[TestMethod]
		[DataRow("/Applications/Safari.app")]
		[DataRow("/Applications/Safari.app/")]
		[DataRow("Calculator.APP")]
		public void RecognisesApplicationBundles(string path)
			=> Assert.IsTrue(FileExtensionHelpers.IsAppBundleName(path));

		[TestMethod]
		[DataRow(null)]
		[DataRow("")]
		[DataRow(".app")]
		[DataRow("/Applications/.app")]
		[DataRow("/Applications/Safari.app/Contents")]
		[DataRow("/home/me/webapp")]
		[DataRow("/home/me/Notes.application")]
		public void RejectsOtherNames(string? path)
			=> Assert.IsFalse(FileExtensionHelpers.IsAppBundleName(path));
	}
}
