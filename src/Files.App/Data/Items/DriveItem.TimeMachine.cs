// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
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

		// Half a turn a second
		private readonly SpinClock backupSpin = new(degreesPerSecond: 180);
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

			// The free space tooltip comes back when the backup ends
			ToolTip = running
				? Strings.TimeMachineBackingUp.GetLocalizedFormatResource(percent.ToString("P0"))
				: ShowDriveDetails ? GetSizeString() : Text;
		}

		private FrameworkElement? CreateBackupDecorator()
		{
			// Time Machine drives only get a button while a backup is running
			if (!IsBackingUp)
				return IsRemovable ? CreateEjectDecorator() : null;

			var rotation = new RotateTransform
			{
				CenterX = BackupIndicatorSize / 2,
				CenterY = BackupIndicatorSize / 2,
				Angle = backupSpin.AngleAt(SpinTime),
			};

			var arrows = CreateIndicatorPath(BackupIndicatorShapes.Arrows(BackupIndicatorSize));
			arrows.RenderTransform = rotation;

			var cross = CreateIndicatorPath(BackupIndicatorShapes.Cross(BackupIndicatorSize));
			cross.Visibility = Visibility.Collapsed;

			var button = new Button
			{
				Style = Application.Current.Resources["SidebarEjectButtonStyle"] as Style,
				Content = new Grid
				{
					Width = BackupIndicatorSize,
					Height = BackupIndicatorSize,
					Children = { arrows, cross },
				},
			};

			// The spinning arrows become an X under the pointer; clicking it stops the backup.
			// They only spin while the button is on screen, so a drive that went away leaves no timer running.
			var loaded = false;
			var hovered = false;
			void Update()
			{
				arrows.Visibility = hovered ? Visibility.Collapsed : Visibility.Visible;
				cross.Visibility = hovered ? Visibility.Visible : Visibility.Collapsed;

				if (loaded && !hovered)
					StartSpinning(rotation);
				else if (ReferenceEquals(backupRotation, rotation))
					StopSpinning();
			}

			button.Loaded += (_, _) => { loaded = true; Update(); };
			button.Unloaded += (_, _) => { loaded = false; hovered = false; Update(); };
			button.PointerEntered += (_, _) => { hovered = true; Update(); };
			button.PointerExited += (_, _) => { hovered = false; Update(); };
			button.PointerCanceled += (_, _) => { hovered = false; Update(); };
			button.PointerCaptureLost += (_, _) => { hovered = false; Update(); };
			button.Click += (_, _) => TimeMachineMonitor.StopBackup();
			ToolTipService.SetToolTip(button, Strings.TimeMachineStopBackup.GetLocalizedResource());

			return button;
		}

		private static TimeSpan SpinTime
			=> TimeSpan.FromMilliseconds(Environment.TickCount64);

		// The decorator is rebuilt whenever the state changes, so the timer follows the newest rotation.
		private void StartSpinning(RotateTransform rotation)
		{
			backupRotation = rotation;
			backupSpin.Start(SpinTime);

			if (backupSpinTimer is null)
			{
				backupSpinTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
				backupSpinTimer.Tick += OnSpinTick;
			}

			backupSpinTimer.Start();
		}

		private void StopSpinning()
		{
			backupSpin.Stop(SpinTime);
			backupSpinTimer?.Stop();
		}

		private void OnSpinTick(object? sender, object e)
		{
			if (backupRotation is not null)
				backupRotation.Angle = backupSpin.AngleAt(SpinTime);
		}

		private static Path CreateIndicatorPath(IReadOnlyList<IReadOnlyList<(double X, double Y)>> shapes)
		{
			var geometry = new PathGeometry();
			foreach (var shape in shapes)
			{
				var figure = new PathFigure { StartPoint = new Point(shape[0].X, shape[0].Y) };
				for (var index = 1; index < shape.Count; index++)
					figure.Segments.Add(new LineSegment { Point = new Point(shape[index].X, shape[index].Y) });

				geometry.Figures.Add(figure);
			}

			return new Path
			{
				Width = BackupIndicatorSize,
				Height = BackupIndicatorSize,
				Stroke = ThemeBrush("ControlStrongStrokeColorDefaultBrush", "TextFillColorPrimaryBrush"),
				StrokeThickness = 1.4,
				StrokeStartLineCap = PenLineCap.Round,
				StrokeEndLineCap = PenLineCap.Round,
				StrokeLineJoin = PenLineJoin.Round,
				Data = geometry,
			};
		}

		private static Brush ThemeBrush(string key, string fallbackKey)
		{
			if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush)
				return brush;

			return Application.Current.Resources.TryGetValue(fallbackKey, out var fallback) && fallback is Brush fallbackBrush
				? fallbackBrush
				: new SolidColorBrush(Microsoft.UI.Colors.Gray);
		}
	}
}
