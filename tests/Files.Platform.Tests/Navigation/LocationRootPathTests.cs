// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Linq;
using Files.App.Utils.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Navigation
{
	[TestClass]
	public sealed class LocationRootPathTests
	{
		private const string Root = "/Users/me/Library/Mobile Documents/com~apple~CloudDocs";

		[TestMethod]
		public void TheRootItselfIsASingleItem()
		{
			var parts = LocationRootPath.Split(Root, Root);

			Assert.IsNotNull(parts);
			CollectionAssert.AreEqual(new[] { (Root, Root) }, parts.ToArray());
		}

		[TestMethod]
		public void FoldersBelowTheRootFollowIt()
		{
			var parts = LocationRootPath.Split(Root + "/Work/2026 Reports/", Root);

			Assert.IsNotNull(parts);
			CollectionAssert.AreEqual(
				new[] { (Root, Root), ("Work", Root + "/Work"), ("2026 Reports", Root + "/Work/2026 Reports") },
				parts.ToArray());
		}

		[TestMethod]
		public void APathTypedInAnotherCaseStillMatches()
			=> Assert.AreEqual(2, LocationRootPath.Split(Root.ToLowerInvariant() + "/Work", Root)?.Count);

		[TestMethod]
		[DataRow("/Users/me/Library/Mobile Documents")]
		[DataRow("/Users/me/Library/Mobile Documents/com~apple~CloudDocsOther/Work")]
		[DataRow("/Users/me/Documents")]
		[DataRow("")]
		public void PathsOutsideTheRootAreNotSplit(string path)
			=> Assert.IsNull(LocationRootPath.Split(path, Root));

		[TestMethod]
		public void NothingIsSplitWithoutARoot()
			=> Assert.IsNull(LocationRootPath.Split(Root, ""));
	}
}
