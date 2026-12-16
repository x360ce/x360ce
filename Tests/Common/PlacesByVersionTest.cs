// @under-test: App.v4/Common/DInput/SystemXInput.cs, App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using x360ce.App.DInput;
using static x360ce.Tests.LogFixtures;
using static x360ce.Tests.StandInXInputFixtures;

namespace x360ce.Tests
{
	/// <summary>A controller of x360ce’s own driver is found in XInput by the version number it shows there, which no other controller has.</summary>
	/// <remarks>
	/// A controller of ViGEmBus looks like any Xbox 360 controller, so which place is ours was worked out from what changed
	/// at the same moment. One with a number of its own needs no such guess.
	/// </remarks>
	[TestClass]
	public class PlacesByVersionTest
	{
		const ushort XboxOne = 0x02FF;
		const ushort First = 0x3601;
		const ushort Second = 0x3602;

		static PlaceIdentity Shows(ushort product, ushort version = 0)
		{
			return new PlaceIdentity { Product = product, Version = version };
		}

		/// <summary>The places <see cref="DInputHelper.CheckPlaces"/> leaves for the notes given, with every pad plugged in.</summary>
		static int[] Checked(int[] noted, ushort[] versions, params PlaceIdentity[] identities)
		{
			var places = (int[])noted.Clone();
			var onBus = Enumerable.Range(0, 4).Select(i => noted[i] != NoPad).ToArray();
			for (var i = 0; i < 4; i++)
				if (!onBus[i])
					places[i] = -1;
			DInputHelper.CheckPlaces(places, new string[4], versions, onBus, identities.Select(x => x.Product != 0).ToArray(), identities, new string[0]);
			return places;
		}

		/// <summary>A pad with no controller plugged in.</summary>
		const int NoPad = -2;

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("XInput’s version number of the controller in each place is read with the places")]
		public void The_version_is_read_with_the_places()
		{
			var identities = new PlaceIdentity[4];
			Logged(() => WithStandInXInput(() =>
			{
				Products[1] = XboxOne;
				Versions[1] = Second;
				// A number for a place that holds nothing is no controller.
				Products[3] = XboxOne;
				Versions[3] = First;
				Volatile.Write(ref Taken, 1 << 1);
				Assert.IsNotNull(DInputHelper.OccupiedPlaces(TimeSpan.FromSeconds(1), identities));
			}));
			Assert.AreEqual(XboxOne, identities[1].Product);
			Assert.AreEqual(Second, identities[1].Version);
			Assert.AreEqual(0, identities[3].Version, "A place that holds nothing shows a controller.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Two controllers arrive in the same moment, each in the other’s place: each plug sees its own")]
		public void Two_that_arrive_together_are_told_apart()
		{
			var found = new int[2];
			Logged(() => WithStandInXInput(() =>
			{
				Products[0] = Products[1] = Products[2] = XboxOne;
				Versions[0] = 0x0301;
				Versions[1] = Second;
				Versions[2] = First;
				Volatile.Write(ref Taken, 7);
				bool answered;
				Task.WaitAll(
					Task.Run(() => found[0] = DInputHelper.WaitForPlace(new bool[4], First, out answered)),
					Task.Run(() => found[1] = DInputHelper.WaitForPlace(new bool[4], Second, out answered)));
			}));
			Assert.AreEqual(2, found[0], "The first controller’s place was not found by its number.");
			Assert.AreEqual(1, found[1], "The second controller’s place was not found by its number.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller is found in a place another one left only now, so it looked taken before the plug")]
		public void A_place_that_was_taken_before_still_counts()
		{
			var place = -2;
			Logged(() => WithStandInXInput(() =>
			{
				Products[0] = XboxOne;
				Versions[0] = First;
				Volatile.Write(ref Taken, 1);
				bool answered;
				place = DInputHelper.WaitForPlace(new[] { true, false, false, false }, First, out answered);
			}));
			Assert.AreEqual(0, place);
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A note moves to the place that shows the controller’s number, however many of the same kind there are")]
		public void A_note_moves_to_the_place_that_shows_the_number()
		{
			var versions = new ushort[] { First, Second, 0, 0 };
			CollectionAssert.AreEqual(new[] { 3, 1, -1, -1 },
				Checked(new[] { 1, -1, NoPad, NoPad }, versions, Shows(XboxOne, 0x0301), Shows(XboxOne, Second), Shows(0), Shows(XboxOne, First)),
				"The notes are not where XInput shows the two numbers.");
			CollectionAssert.AreEqual(new[] { -1, 0, -1, -1 },
				Checked(new[] { 0, 1, NoPad, NoPad }, versions, Shows(XboxOne, Second), Shows(0), Shows(XboxOne, 0x0301), Shows(0)),
				"A controller XInput shows nowhere is noted in a place.");
			// XInput says that a controller is there, but not which one.
			var unsaid = new[] { 0, 1, -1, -1 };
			DInputHelper.CheckPlaces(unsaid, new string[4], versions, new[] { true, true, false, false }, new[] { true, true, false, false },
				new PlaceIdentity[4], new string[0]);
			CollectionAssert.AreEqual(new[] { 0, 1, -1, -1 }, unsaid, "A note went although XInput said nothing against it.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller without a number beside ones with a number is still found as the one place of its kind left over")]
		public void One_without_a_number_keeps_the_old_rule()
		{
			CollectionAssert.AreEqual(new[] { 2, 0, -1, -1 },
				Checked(new[] { -1, -1, NoPad, NoPad }, new ushort[] { First, 0, 0, 0 },
					Shows(DInputHelper.VirtualProduct), Shows(XboxOne, 0x0301), Shows(XboxOne, First), Shows(0)),
				"A ViGEmBus controller beside one of our own driver was not found.");
		}
	}
}
