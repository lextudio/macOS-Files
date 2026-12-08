// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Files.Platform.Linux.Mime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;

// Test-local Ioc shim so the linked Files.App helper resolves services: the app build binds
// Ioc through its global usings, the test project does not (see the tag database tests for the same approach).
namespace Files.App.Utils.Storage
{
	internal sealed class Ioc
	{
		public static Ioc Default { get; } = new();

		public IServiceProvider? Services { get; set; }

		public T? GetService<T>() where T : class => Services?.GetService(typeof(T)) as T;
	}
}

namespace Files.Platform.Tests.Mime
{
	/// <summary>
	/// <see cref="Files.App.Utils.Storage.FileTypesHelper"/> against a shared-mime-info fixture.
	/// </summary>
	[TestClass]
	public sealed class FileTypesHelperTests
	{
		private const string Globs2 =
			"50:text/plain:*.txt\n" +
			"50:image/png:*.png\n" +
			"50:application/x-bare:*.bare\n" +
			"50:application/x-fancy:*.fancy\n";

		private const string PlainXml =
			"<mime-type xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\" type=\"text/plain\"><comment>plain text document</comment></mime-type>";
		private const string PngXml =
			"<mime-type xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\" type=\"image/png\"><comment>PNG image</comment></mime-type>";
		private const string FancyXml =
			"<mime-type xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\" type=\"application/x-fancy\">" +
			"<comment xml:lang=\"de\">Fancy-Datei</comment><comment>Fancy file</comment></mime-type>";

		// Real desktops describe the generic binary type ("unknown"); unknown extensions must still fall back
		private const string OctetStreamXml =
			"<mime-type xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\" type=\"application/octet-stream\"><comment>unknown</comment></mime-type>";

		private static FileTypesHelperProbe? active;

		private sealed class FileTypesHelperProbe : IDisposable
		{
			public XdgFixture Fixture { get; } = new();
			public IServiceProvider Services { get; }

			public FileTypesHelperProbe(string culture = "en-US")
			{
				Fixture.Write("usr-share/mime/globs2", Globs2);
				Fixture.Write("usr-share/mime/text/plain.xml", PlainXml);
				Fixture.Write("usr-share/mime/image/png.xml", PngXml);
				Fixture.Write("usr-share/mime/application/x-fancy.xml", FancyXml);
				Fixture.Write("usr-share/mime/application/octet-stream.xml", OctetStreamXml);
				Services = new ServiceCollection()
					.AddSingleton<Files.Platform.Abstractions.Mime.IMimeTypeService>(
						new LinuxMimeTypeService(Fixture.Directories, CultureInfo.GetCultureInfo(culture)))
					.BuildServiceProvider();
				Files.App.Utils.Storage.Ioc.Default.Services = Services;
			}

			public void Dispose()
			{
				if (ReferenceEquals(Files.App.Utils.Storage.Ioc.Default.Services, Services))
					Files.App.Utils.Storage.Ioc.Default.Services = null;
				Fixture.Dispose();
			}
		}

		[TestInitialize]
		public void Setup()
		{
			active = new FileTypesHelperProbe();
		}

		[TestCleanup]
		public void Cleanup()
		{
			active?.Dispose();
			active = null;
		}

		[TestMethod]
		public void KnownExtension_ReturnsDatabaseDescription()
		{
			Assert.AreEqual("plain text document", Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".txt"));
			Assert.AreEqual("PNG image", Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".png"));
		}

		[TestMethod]
		public void ExtensionWithoutDot_IsStillResolved()
		{
			Assert.AreEqual("plain text document", Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName("txt"));
		}

		[TestMethod]
		public void CaseInsensitiveExtension_SharesTheResolution()
		{
			Assert.AreEqual("plain text document", Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".TXT"));
		}

		[TestMethod]
		public void DatabaseLanguage_IsHonoured()
		{
			active?.Dispose();
			active = new FileTypesHelperProbe("de-DE");

			Assert.AreEqual("Fancy-Datei", Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".fancy"));
		}

		[TestMethod]
		public void UnknownExtension_WithoutDescription_ReturnsEmpty()
		{
			// .zzz matches no glob: the service reports application/octet-stream, whose "unknown" description is
			// not used, so the callers keep their "ext File" fallback.
			Assert.AreEqual(string.Empty, Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".zzz"));
		}

		[TestMethod]
		public void KnownType_WithoutDescriptionXml_ReturnsEmpty()
		{
			Assert.AreEqual(string.Empty, Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".bare"));
		}

		[TestMethod]
		public void EmptyExtension_ReturnsEmpty()
		{
			Assert.AreEqual(string.Empty, Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(null));
			Assert.AreEqual(string.Empty, Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(string.Empty));
		}

		[TestMethod]
		public void UnregisteredService_ReturnsEmpty()
		{
			Files.App.Utils.Storage.Ioc.Default.Services = null;

			Assert.AreEqual(string.Empty, Files.App.Utils.Storage.FileTypesHelper.GetLocalizedTypeName(".unknown"));
		}
	}
}
