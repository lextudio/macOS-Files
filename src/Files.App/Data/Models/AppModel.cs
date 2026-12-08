// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using WinRT;

namespace Files.App.Data.Models
{
	public sealed partial class AppModel : ObservableObject
	{
		public AppModel()
		{
			Clipboard.ContentChanged += Clipboard_ContentChanged;
			FileClipboard.Changed += (s, e) => Clipboard_ContentChanged(s, e);
		}

		// TODO: Refactor this method
		public void Clipboard_ContentChanged(object? sender, object e)
		{
			if (OperatingSystem.IsLinux() && FileClipboard.HasItems)
			{
				IsPasteEnabled = true;
				return;
			}

			try
			{
				DataPackageView packageView = Clipboard.GetContent();
				IsPasteEnabled = packageView.Contains(StandardDataFormats.StorageItems) || packageView.Contains(StandardDataFormats.Bitmap);
			}
			catch
			{
				IsPasteEnabled = false;
			}
		}

		private int _TabStripSelectedIndex = 0;
		public int TabStripSelectedIndex
		{
			get => _TabStripSelectedIndex;
			[DynamicWindowsRuntimeCast(typeof(Frame))]
			set
			{
				try
				{
					SetProperty(ref _TabStripSelectedIndex, value);

					if (value >= 0 && value < MainPageViewModel.AppInstances.Count)
					{
						if (MainWindow.Instance.Content is Frame rootFrame && rootFrame.Content is MainPage mainView)
							mainView.ViewModel.SelectedTabItem = MainPageViewModel.AppInstances[value];
					}
				}
				catch (COMException)
				{

				}
			}
		}

		private bool _IsAppElevated = false;
		public bool IsAppElevated
		{
			get => _IsAppElevated;
			set => SetProperty(ref _IsAppElevated, value);
		}

		private bool _IsPasteEnabled = false;
		public bool IsPasteEnabled
		{
			get => _IsPasteEnabled;
			set => SetProperty(ref _IsPasteEnabled, value);
		}

		private volatile int _IsMainWindowClosed = 0;
		public bool IsMainWindowClosed
		{
			get => _IsMainWindowClosed == 1;
			set
			{
				int orig = Interlocked.Exchange(ref _IsMainWindowClosed, value ? 1 : 0);
				if (_IsMainWindowClosed != orig)
					OnPropertyChanged();
			}
		}

		private bool _isMainWindowHidden;
		/// <summary>
		/// Set when the main window is minimized or hidden, so idle work that only matters while the
		/// window is visible (such as relative date label refreshes) can pause.
		/// </summary>
		public bool IsMainWindowHidden
		{
			get => _isMainWindowHidden;
			set => SetProperty(ref _isMainWindowHidden, value);
		}

		private int _PropertiesWindowCount = 0;
		public int PropertiesWindowCount
		{
			get => _PropertiesWindowCount;
		}

		public int IncrementPropertiesWindowCount()
		{
			var result = Interlocked.Increment(ref _PropertiesWindowCount);
			OnPropertyChanged(nameof(PropertiesWindowCount));
			return result;
		}

		public int DecrementPropertiesWindowCount()
		{
			var result = Interlocked.Decrement(ref _PropertiesWindowCount);
			OnPropertyChanged(nameof(PropertiesWindowCount));
			return result;
		}

		private bool _ForceProcessTermination = false;
		public bool ForceProcessTermination
		{
			get => _ForceProcessTermination;
			set => SetProperty(ref _ForceProcessTermination, value);
		}

		private string _GoogleDrivePath = string.Empty;
		/// <summary>
		/// Gets or sets a value indicating the path for Google Drive.
		/// </summary>
		public string GoogleDrivePath
		{
			get => _GoogleDrivePath;
			set => SetProperty(ref _GoogleDrivePath, value);
		}

		private string _PCloudDrivePath = string.Empty;
		/// <summary>
		/// Gets or sets a value indicating the path for pCloud Drive.
		/// </summary>
		public string PCloudDrivePath
		{
			get => _PCloudDrivePath;
			set => SetProperty(ref _PCloudDrivePath, value);
		}

		/// <summary>
		/// Gets or sets a value indicating the AppWindow DPI.
		/// </summary>
		private float? _AppWindowDPI = null;
		public float AppWindowDPI
		{
			get
			{
				if (_AppWindowDPI is null || _AppWindowDPI == 0f)
				{
					// Not cached until the window content exists, so early callers do not pin 1.0
					var scale = (float?)MainWindow.Instance?.Content?.XamlRoot?.RasterizationScale;
					if (scale is null or <= 0f)
						return 1.0f;
					_AppWindowDPI = scale;
				}
				return _AppWindowDPI.Value;
			}
			set => SetProperty(ref _AppWindowDPI, value);
		}
	}
}
