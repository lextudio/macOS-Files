// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Linq;
using Files.App.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Volumes
{
	[TestClass]
	public sealed class BackupIndicatorTests
	{
		private const double Size = 14;
		private const double Centre = Size / 2;
		private const double Tolerance = 1e-9;

		// Half the 1.4 stroke the sidebar draws the shapes with.
		private const double HalfStroke = 0.7;

		private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

		[TestMethod]
		public void TheArrowsAreTwoArcsEachWithAHead()
		{
			var shapes = BackupIndicatorShapes.Arrows(Size);

			Assert.AreEqual(4, shapes.Count);
			foreach (var arc in new[] { shapes[0], shapes[2] })
			{
				var radii = arc.Select(point => Math.Sqrt(Math.Pow(point.X - Centre, 2) + Math.Pow(point.Y - Centre, 2))).ToArray();
				Assert.IsTrue(arc.Count >= 10, "Enough points to read as a curve.");
				Assert.IsTrue(radii.All(radius => Math.Abs(radius - radii[0]) < Tolerance), "Every arc point is on one circle about the centre.");
			}

			foreach (var (arc, head) in new[] { (shapes[0], shapes[1]), (shapes[2], shapes[3]) })
			{
				Assert.AreEqual(3, head.Count);
				Assert.AreEqual(arc[^1], head[1], "The head's tip is the end of its arc.");
			}
		}

		[TestMethod]
		public void TheArrowsLookTheSameAfterHalfATurn()
		{
			// This is what keeps the indicator from wobbling while it spins about the centre of its box.
			var points = BackupIndicatorShapes.Arrows(Size).SelectMany(shape => shape).ToArray();

			foreach (var (x, y) in points)
				Assert.IsTrue(points.Any(other => Math.Abs(other.X - (Size - x)) < Tolerance && Math.Abs(other.Y - (Size - y)) < Tolerance));

			Assert.AreEqual(Centre, points.Average(point => point.X), Tolerance);
			Assert.AreEqual(Centre, points.Average(point => point.Y), Tolerance);
		}

		[TestMethod]
		public void TheArrowsStayInsideTheBoxAtEveryAngle()
		{
			// Nothing may be further from the centre than the box edge, stroke included, or a turn would clip it.
			var furthest = BackupIndicatorShapes.Arrows(Size).SelectMany(shape => shape)
				.Max(point => Math.Sqrt(Math.Pow(point.X - Centre, 2) + Math.Pow(point.Y - Centre, 2)));

			Assert.IsTrue(furthest + HalfStroke <= Centre, $"Furthest point is {furthest} from the centre.");
		}

		[TestMethod]
		public void TheCrossIsCentredInsideTheBox()
		{
			var points = BackupIndicatorShapes.Cross(Size).SelectMany(shape => shape).ToArray();

			Assert.AreEqual(4, points.Length);
			Assert.AreEqual(Centre, points.Average(point => point.X), Tolerance);
			Assert.AreEqual(Centre, points.Average(point => point.Y), Tolerance);
			Assert.IsTrue(points.All(point => point.X >= HalfStroke && point.X <= Size - HalfStroke && point.Y >= HalfStroke && point.Y <= Size - HalfStroke));
		}

		[TestMethod]
		public void AStoppedClockStaysAtZero()
		{
			var clock = new SpinClock(degreesPerSecond: 180);

			Assert.IsFalse(clock.IsRunning);
			Assert.AreEqual(0, clock.AngleAt(Seconds(100)));
		}

		[TestMethod]
		public void TheAngleFollowsElapsedTimeAndWraps()
		{
			var clock = new SpinClock(degreesPerSecond: 180);
			clock.Start(Seconds(10));

			Assert.IsTrue(clock.IsRunning);
			Assert.AreEqual(0, clock.AngleAt(Seconds(10)), Tolerance);
			Assert.AreEqual(90, clock.AngleAt(Seconds(10.5)), Tolerance);
			Assert.AreEqual(270, clock.AngleAt(Seconds(11.5)), Tolerance);
			Assert.AreEqual(0, clock.AngleAt(Seconds(12)), Tolerance);
			Assert.AreEqual(90, clock.AngleAt(Seconds(12.5)), Tolerance);
		}

		[TestMethod]
		public void StoppingKeepsTheAngleAndStartingContinuesFromIt()
		{
			var clock = new SpinClock(degreesPerSecond: 180);
			clock.Start(Seconds(0));
			clock.Stop(Seconds(0.5));

			// Hovering the button for a minute does not move the arrows
			Assert.AreEqual(90, clock.AngleAt(Seconds(60)), Tolerance);

			clock.Start(Seconds(60));
			Assert.AreEqual(180, clock.AngleAt(Seconds(60.5)), Tolerance);
		}

		[TestMethod]
		public void StartingTwiceDoesNotRestartTheTurn()
		{
			var clock = new SpinClock(degreesPerSecond: 180);
			clock.Start(Seconds(0));
			clock.Start(Seconds(0.5));

			Assert.AreEqual(180, clock.AngleAt(Seconds(1)), Tolerance);
		}

		[TestMethod]
		public void AClockThatWentBackDoesNotTurnTheArrowsBackwards()
		{
			var clock = new SpinClock(degreesPerSecond: 180);
			clock.Start(Seconds(10));

			Assert.AreEqual(0, clock.AngleAt(Seconds(5)), Tolerance);
		}
	}
}
