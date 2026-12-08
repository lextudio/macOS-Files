// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.UI.Xaml.Media.Imaging;
using System.Diagnostics.CodeAnalysis;

namespace Files.App.Data.Contracts
{
	internal interface IIconCacheService
	{
		Task<byte[]?> GetIconAsync(string? itemPath, string? extension, bool isFolder, uint size);

		Task<BitmapImage?> GetIconImageAsync(string? itemPath, string? extension, bool isFolder, uint size);

		bool TryGetCachedIconImage(string? extension, bool isFolder, uint size, [NotNullWhen(true)] out BitmapImage? image);

		void Clear();
	}
}
