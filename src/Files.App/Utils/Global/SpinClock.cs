// Copyright (c) Files Community
// Licensed under the MIT License.

using System;

namespace Files.App.Utils
{
	/// <summary>
	/// The angle of a spinning indicator, worked out from elapsed time so the speed does not depend on how often it
	/// is redrawn. Stopping keeps the angle, and starting again continues from it.
	/// </summary>
	internal sealed class SpinClock(double degreesPerSecond)
	{
		private double stoppedAt;
		private TimeSpan? startedAt;

		public bool IsRunning => startedAt is not null;

		public void Start(TimeSpan now)
			=> startedAt ??= now;

		public void Stop(TimeSpan now)
		{
			stoppedAt = AngleAt(now);
			startedAt = null;
		}

		/// <summary>Returns the angle in degrees, from 0 up to but not including 360.</summary>
		public double AngleAt(TimeSpan now)
		{
			var angle = stoppedAt;
			if (startedAt is { } start && now > start)
				angle += (now - start).TotalSeconds * degreesPerSecond;

			angle %= 360;
			return angle < 0 ? angle + 360 : angle;
		}
	}
}
