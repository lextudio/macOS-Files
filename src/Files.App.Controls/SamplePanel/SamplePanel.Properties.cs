// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Uno.UI.Xaml;

namespace Files.App.Controls
{
	public sealed partial class SamplePanel
	{
		[GeneratedDependencyProperty]
		public partial string? Header { get; set; }

		[GeneratedDependencyProperty]
		public partial UIElement? MainContent { get; set; }

		[GeneratedDependencyProperty]
		public partial UIElement? SideContent { get; set; }

		partial void OnSideContentChanged(UIElement? newValue)
		{
			UpdateVisualStates();
		}
	}
}
