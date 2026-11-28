// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace Files.App.Data.Items
{
	public sealed partial class DriveItem
	{
		private const double BackupIndicatorSize = 14;

		private bool isTimeMachineDestination;
		public bool IsTimeMachineDestination
		{
			get => isTimeMachineDestination;
			private set
			{
				if (SetProperty(ref isTimeMachineDestination, value))
					OnPropertyChanged(nameof(ItemDecorator));
			}
		}

		private bool isBackingUp;
		public bool IsBackingUp
		{
			get => isBackingUp;
			private set
			{
				if (SetProperty(ref isBackingUp, value))
					OnPropertyChanged(nameof(ItemDecorator));
			}
		}

		private double backupProgress;
		public double BackupProgress
		{
			get => backupProgress;
			private set => SetProperty(ref backupProgress, value);
		}

		private RotateTransform? backupRotation;
		private DispatcherTimer? backupSpinTimer;

		/// <summary>Marks this drive as a Time Machine destination and starts following the backup state.</summary>
		public void AttachTimeMachine(string mountPoint)
		{
			IsTimeMachineDestination = true;
			TimeMachineMonitor.Register(this, mountPoint);
		}

		internal void ApplyBackupStatus(bool running, double percent)
		{
			BackupProgress = percent;
			IsBackingUp = running;

			if (!running)
				StopSpinning();

			ToolTip = running
				? Strings.TimeMachineBackingUp.GetLocalizedFormatResource(percent.ToString("P0"))
				: Strings.TimeMachine.GetLocalizedResource();
		}

		private FrameworkElement? CreateBackupDecorator()
		{
			// Time Machine drives only get a button while a backup is running
			if (!IsBackingUp)
				return IsRemovable ? CreateEjectDecorator() : null;

			var syncIcon = new ThemedIcon()
			{
				Style = Application.Current.Resources["App.ThemedIcons.Actions.Sync"] as Style,
				IconSize = BackupIndicatorSize,
				Width = BackupIndicatorSize,
				Height = BackupIndicatorSize,
			};

			// The glyph sits ~2px right and ~1.8px below its layout box, so shift it back onto the row's
			// icon column and spin about the centre of the drawn circle rather than the layout box.
			backupRotation = new RotateTransform
			{
				CenterX = BackupIndicatorSize / 2,
				CenterY = BackupIndicatorSize / 2,
			};

			var spinner = new Grid
			{
				Width = BackupIndicatorSize,
				Height = BackupIndicatorSize,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center,
				RenderTransform = new TransformGroup
				{
					Children =
					{
						new TranslateTransform { X = -2.0, Y = -1.8 },
						backupRotation,
					},
				},
				Children = { syncIcon },
			};

			// Drawn rather than a text glyph: the cross characters the app uses elsewhere do not render here
			var cross = new Path
			{
				Width = BackupIndicatorSize,
				Height = BackupIndicatorSize,
				Stroke = ThemeBrush("ControlStrongStrokeColorDefaultBrush", "TextFillColorPrimaryBrush"),
				StrokeThickness = 1.4,
				StrokeStartLineCap = PenLineCap.Round,
				StrokeEndLineCap = PenLineCap.Round,
				Data = new PathGeometry
				{
					Figures =
					{
						new PathFigure
						{
							StartPoint = new Point(4, 4),
							Segments = { new LineSegment { Point = new Point(10, 10) } },
						},
						new PathFigure
						{
							StartPoint = new Point(10, 4),
							Segments = { new LineSegment { Point = new Point(4, 10) } },
						},
					},
				},
				Visibility = Visibility.Collapsed,
			};

			var visual = new Grid
			{
				Width = BackupIndicatorSize,
				Height = BackupIndicatorSize,
				Children = { spinner, cross },
			};

			var button = new Button
			{
				Style = Application.Current.Resources["SidebarEjectButtonStyle"] as Style,
				Content = visual,
			};

			// The spinning arrows become an X under the pointer; clicking it stops the backup
			button.PointerEntered += (_, _) =>
			{
				StopSpinning();
				spinner.Visibility = Visibility.Collapsed;
				cross.Visibility = Visibility.Visible;
			};
			button.PointerExited += (_, _) =>
			{
				spinner.Visibility = Visibility.Visible;
				cross.Visibility = Visibility.Collapsed;
				StartSpinning();
			};
			button.Click += (_, _) => TimeMachineMonitor.StopBackup();
			ToolTipService.SetToolTip(button, Strings.TimeMachineStopBackup.GetLocalizedResource());

			StartSpinning();

			return button;
		}

		private void StartSpinning()
		{
			if (backupRotation is null)
				return;

			// A Storyboard animation drops the rotation centre on this backend, so tick the angle instead.
			// The timer is created once per item and only started/stopped, so the handler is never duplicated.
			if (backupSpinTimer is null)
			{
				backupSpinTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
				backupSpinTimer.Tick += OnSpinTick;
			}

			backupSpinTimer.Start();
		}

		private void StopSpinning()
			=> backupSpinTimer?.Stop();

		private static Brush ThemeBrush(string key, string fallbackKey)
		{
			if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush)
				return brush;

			return Application.Current.Resources.TryGetValue(fallbackKey, out var fallback) && fallback is Brush fallbackBrush
				? fallbackBrush
				: new SolidColorBrush(Microsoft.UI.Colors.Gray);
		}

		private void OnSpinTick(object? sender, object e)
		{
			if (backupRotation is not null)
				backupRotation.Angle = (backupRotation.Angle + 6) % 360;
		}
	}
}
