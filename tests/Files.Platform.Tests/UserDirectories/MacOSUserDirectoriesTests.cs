// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.Platform.MacOS;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.UserDirectories
{
	[TestClass]
	public sealed class MacOSUserDirectoriesTests
	{
		[TestMethod]
		public void EveryFolderIsUnderTheGivenHome()
		{
			var directories = new MacOSUserDirectories("/tmp/files-home");

			Assert.AreEqual("/tmp/files-home", directories.Home);
			Assert.AreEqual("/tmp/files-home/Desktop", directories.Desktop);
			Assert.AreEqual("/tmp/files-home/Documents", directories.Documents);
			Assert.AreEqual("/tmp/files-home/Downloads", directories.Downloads);
			Assert.AreEqual("/tmp/files-home/Music", directories.Music);
			Assert.AreEqual("/tmp/files-home/Pictures", directories.Pictures);
			Assert.AreEqual("/tmp/files-home/Movies", directories.Videos);
			Assert.AreEqual("/tmp/files-home/Templates", directories.Templates);
			Assert.AreEqual("/tmp/files-home/Public", directories.PublicShare);
		}
	}
}
