// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Generic;

namespace Files.App.Utils
{
	/// <summary>
	/// The line shapes of the sidebar's backup indicator, as polylines in a square box. They are worked out rather
	/// than taken from an icon glyph so that the two arrows sit exactly around the centre of the box: an indicator
	/// that spins about that centre then does not wobble.
	/// </summary>
	internal static class BackupIndicatorShapes
	{
		private const double ArcStartDegrees = 200;
		private const double ArcEndDegrees = 340;
		private const double ArcStepDegrees = 10;
		private const double HeadSpreadDegrees = 35;

		/// <summary>
		/// Two arcs that chase each other clockwise, each ending in an arrow head. The second arrow is the first one
		/// turned half way round the centre.
		/// </summary>
		public static IReadOnlyList<IReadOnlyList<(double X, double Y)>> Arrows(double size)
		{
			var centre = size / 2;
			var radius = size * 0.3;
			var headLength = size * 0.17;

			var arc = new List<(double X, double Y)>();
			for (var degrees = ArcStartDegrees; degrees <= ArcEndDegrees; degrees += ArcStepDegrees)
				arc.Add(OnCircle(centre, radius, degrees));

			// The head opens backwards from the tip, either side of the direction the arc is travelling in
			var tip = arc[^1];
			var travel = ArcEndDegrees + 90;
			var head = new List<(double X, double Y)>
			{
				Offset(tip, headLength, travel + 180 - HeadSpreadDegrees),
				tip,
				Offset(tip, headLength, travel + 180 + HeadSpreadDegrees),
			};

			return [arc, head, HalfTurn(arc, centre), HalfTurn(head, centre)];
		}

		/// <summary>The two strokes of an X.</summary>
		public static IReadOnlyList<IReadOnlyList<(double X, double Y)>> Cross(double size)
		{
			var near = size * 0.29;
			var far = size - near;
			return
			[
				[(near, near), (far, far)],
				[(far, near), (near, far)],
			];
		}

		private static (double X, double Y) OnCircle(double centre, double radius, double degrees)
			=> Offset((centre, centre), radius, degrees);

		// Screen coordinates: y grows downwards, so growing angles turn clockwise.
		private static (double X, double Y) Offset((double X, double Y) from, double distance, double degrees)
		{
			var radians = degrees * Math.PI / 180;
			return (from.X + distance * Math.Cos(radians), from.Y + distance * Math.Sin(radians));
		}

		private static List<(double X, double Y)> HalfTurn(List<(double X, double Y)> points, double centre)
			=> points.ConvertAll(point => (2 * centre - point.X, 2 * centre - point.Y));
	}
}
