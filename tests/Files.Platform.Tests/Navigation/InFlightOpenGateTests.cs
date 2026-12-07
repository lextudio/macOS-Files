// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Threading.Tasks;
using Files.App.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Files.Platform.Tests.Navigation
{
	[TestClass]
	public sealed class InFlightOpenGateTests
	{
		[TestMethod]
		public void SecondOpenOfSameTarget_IsRejectedUntilTheFirstFinishes()
		{
			var gate = new InFlightOpenGate();

			using (var first = gate.TryEnter("tab1:/a.zip"))
			{
				Assert.IsNotNull(first);
				Assert.IsNull(gate.TryEnter("tab1:/a.zip"));
				Assert.IsNotNull(gate.TryEnter("tab2:/a.zip"));
				Assert.IsNotNull(gate.TryEnter("tab1:/b.zip"));
			}

			using var again = gate.TryEnter("tab1:/a.zip");
			Assert.IsNotNull(again);
		}

		[TestMethod]
		public void DisposingALeaseTwice_DoesNotReleaseANewerLease()
		{
			var gate = new InFlightOpenGate();
			var first = gate.TryEnter("k");
			first!.Dispose();
			using var second = gate.TryEnter("k");
			first.Dispose();

			Assert.IsNull(gate.TryEnter("k"));
		}

		[TestMethod]
		public async Task ALeaseIsReleasedWhenTheGuardedWorkFails()
		{
			var gate = new InFlightOpenGate();

			// The eject pattern: hold the lease with using across an awaited operation that throws.
			async Task EjectAsync()
			{
				using var lease = gate.TryEnter("/Volumes/USB");
				Assert.IsNotNull(lease);
				Assert.IsNull(gate.TryEnter("/Volumes/USB"), "A second eject while the first runs is ignored.");
				await Task.Yield();
				throw new InvalidOperationException("eject failed");
			}

			await Assert.ThrowsExactlyAsync<InvalidOperationException>(EjectAsync);
			using var retry = gate.TryEnter("/Volumes/USB");
			Assert.IsNotNull(retry, "The device can be ejected again after a failure.");
		}
	}
}
