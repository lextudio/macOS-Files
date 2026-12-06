// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Actions
{
	/// <summary>
	/// Browses a macOS application bundle, which opening would launch instead.
	/// </summary>
	[GeneratedRichCommand]
	internal sealed partial class ShowPackageContentsAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.ShowPackageContents.GetLocalizedResource();

		public string Description
			=> Strings.ShowPackageContentsDescription.GetLocalizedResource();

		public ActionCategory Category
			=> ActionCategory.Open;

		public RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Folder");

		public bool IsExecutable =>
			context.ShellPage is not null &&
			context.PageType is not ContentPageTypes.RecycleBin &&
			context.SelectedItems.Count == 1 &&
			NavigationHelpers.IsMacOSAppBundle(context.SelectedItem);

		public ShowPackageContentsAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();

			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			if (context.ShellPage is not { } shellPage || context.SelectedItem?.ItemPath is not { } path || !IsExecutable)
				return Task.CompletedTask;

			shellPage.NavigateWithArguments(shellPage.InstanceViewModel.FolderSettings.GetLayoutType(path), new NavigationArguments()
			{
				NavPathParam = path,
				AssociatedTabInstance = shellPage,
			});

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.SelectedItems) or nameof(IContentPageContext.PageType) or nameof(IContentPageContext.HasSelection))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}
}
