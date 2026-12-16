// @under-test: App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/Common/DInput/VirtualError.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using x360ce.App;
using x360ce.App.DInput;
using static x360ce.Tests.LogFixtures;
using static x360ce.Tests.StandInXInputFixtures;

namespace x360ce.Tests
{
	/// <summary>A controller tab reaches its own place while the places below it are free: each is held by a temporary controller while its controller arrives.</summary>
	/// <remarks>
	/// Windows gives a new controller the lowest free place, so with Controller 1 unused, Controller 2's controller landed in
	/// XInput 1, was taken away again and waited for good. Here Windows' XInput is the stand-in one, and every controller made
	/// is put in the lowest free place, as measured on Windows 11 with both drivers, unless a test puts a temporary one
	/// elsewhere.
	/// </remarks>
	[TestClass]
	public class PlacesBelowHeldTest
	{
		static bool[] Places(params int[] taken)
		{
			var places = new bool[4];
			foreach (var place in taken)
				places[place] = true;
			return places;
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Controller 2 with XInput 1 free needs XInput 1 held; with a real controller in XInput 1 it needs nothing held")]
		public void Pad_2_needs_place_1_held_only_while_it_is_free()
		{
			CollectionAssert.AreEqual(new[] { 0 }, DInputHelper.PlacesToHold(Places(), 1), "XInput 1 free is not held for Controller 2.");
			CollectionAssert.AreEqual(new int[0], DInputHelper.PlacesToHold(Places(0), 1), "XInput 1 held by a real controller is held again.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Only the free places below a tab's own are held, lowest first, and Controller 1 needs none")]
		public void Only_free_places_below_are_held_lowest_first()
		{
			CollectionAssert.AreEqual(new[] { 0, 1 }, DInputHelper.PlacesToHold(Places(), 2), "Controller 3 alone.");
			CollectionAssert.AreEqual(new[] { 0, 2 }, DInputHelper.PlacesToHold(Places(1), 3), "Controller 4 with Controller 2 in its place.");
			CollectionAssert.AreEqual(new int[0], DInputHelper.PlacesToHold(Places(0, 1, 2), 3), "Controller 4 with every place below taken.");
			CollectionAssert.AreEqual(new int[0], DInputHelper.PlacesToHold(Places(), 0), "Controller 1 has no place below it.");
			CollectionAssert.AreEqual(new int[0], DInputHelper.PlacesToHold(Places(1, 2, 3), 0), "Controller 1 with every other place taken.");
		}

		/// <summary>Plugs in this pad’s controller once, on the stand-in XInput.</summary>
		/// <param name="taken">The places taken before, one bit each.</param>
		/// <param name="takenAfter">The places taken after, one bit each.</param>
		static VirtualError Plug(DInputHelper helper, uint pad, FakeDriver driver, int taken, out int takenAfter, out List<KeyValuePair<string, TraceLevel>> log)
		{
			var result = VirtualError.Other;
			var after = -1;
			log = Logged(() => WithStandInXInput(() => VirtualPadFixtures.WithDriver(driver, () =>
			{
				Volatile.Write(ref Taken, taken);
				result = helper.EnableFeeding(pad);
				after = Volatile.Read(ref Taken);
			})));
			takenAfter = after;
			return result;
		}

		static void AssertAllTakenAway(FakeDriver driver, string what)
		{
			foreach (var filler in driver.Temporary)
				Assert.IsTrue(filler.IsDisposed, what + ": a temporary controller is left, in XInput " + (filler.Place + 1) + ".");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Controller 2 alone is made in XInput 2 while a temporary controller holds XInput 1, which is then taken away and named in the log")]
		public void Pad_2_alone_is_made_in_its_own_place()
		{
			var helper = new DInputHelper();
			var driver = LowestFree();
			int takenAfter;
			List<KeyValuePair<string, TraceLevel>> log;
			Assert.AreEqual(VirtualError.None, Plug(helper, 2, driver, 0, out takenAfter, out log), "Controller 2 was not made in its own place.");
			Assert.AreEqual(1, driver.Own.Length, "Controller 2's controller was not made once.");
			Assert.AreEqual(1, driver.Own[0].Place, "Controller 2's controller is not in XInput 2.");
			Assert.AreSame(driver.Own[0], helper.Pads[1], "Controller 2's controller is not the one that is fed.");
			Assert.AreEqual(1, helper.XiPlaceForPad[1], "Controller 2's place is not noted as XInput 2.");
			CollectionAssert.AreEqual(new[] { 0, 2 }, driver.Asked, "The driver was not asked for a temporary controller, and then for Controller 2's.");
			CollectionAssert.AreEqual(new[] { 0 }, driver.Temporary.Select(x => x.Place).ToArray(), "XInput 1 was not held by one temporary controller.");
			AssertAllTakenAway(driver, "Controller 2");
			Assert.AreEqual(1 << 1, takenAfter, "The places are not Controller 2's own alone: the temporary controller's is still taken.");
			Assert.AreEqual(-1, helper._misplacedWith[1], "Controller 2 is held back.");
			Assert.IsTrue(log.Any(x => x.Key.Contains("Controller 2") && x.Key.Contains("temporary controller")),
				"The log does not name the temporary controller: " + string.Join(" | ", log.Select(x => x.Key)));
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Controller 2 with a real controller in XInput 1 is made with no temporary controller")]
		public void Pad_2_after_a_real_controller_needs_no_temporary_controller()
		{
			var driver = LowestFree();
			int takenAfter;
			List<KeyValuePair<string, TraceLevel>> log;
			Assert.AreEqual(VirtualError.None, Plug(new DInputHelper(), 2, driver, 1 << 0, out takenAfter, out log));
			Assert.AreEqual(0, driver.Temporary.Length, "A temporary controller was made though XInput 1 was taken.");
			Assert.IsFalse(log.Any(x => x.Key.Contains("temporary controller")), "A temporary controller is named in the log though none was made.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Controller 4 with only XInput 2 taken holds XInput 1 and then XInput 3, and is made in XInput 4")]
		public void Pad_4_holds_each_free_place_below_lowest_first()
		{
			var driver = LowestFree();
			int takenAfter;
			List<KeyValuePair<string, TraceLevel>> log;
			Assert.AreEqual(VirtualError.None, Plug(new DInputHelper(), 4, driver, 1 << 1, out takenAfter, out log), "Controller 4 was not made in its own place.");
			Assert.AreEqual(3, driver.Own[0].Place, "Controller 4's controller is not in XInput 4.");
			CollectionAssert.AreEqual(new[] { 0, 2 }, driver.Temporary.Select(x => x.Place).ToArray(), "The free places were not held lowest first.");
			AssertAllTakenAway(driver, "Controller 4");
			Assert.AreEqual((1 << 1) | (1 << 3), takenAfter, "The places are not as they were, with Controller 4's own added.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A temporary controller Windows puts in the tab's own place holds the tab back, and its controller is not made")]
		public void A_temporary_controller_in_the_own_place_holds_the_pad_back()
		{
			var helper = new DInputHelper();
			var driver = LowestFree(1);
			int takenAfter;
			List<KeyValuePair<string, TraceLevel>> log;
			Assert.AreEqual(VirtualError.PlaceWrong, Plug(helper, 2, driver, 0, out takenAfter, out log),
				"A temporary controller in Controller 2's place was not said as its place not given.");
			Assert.AreEqual(0, driver.Own.Length, "Controller 2's controller was made though it could not reach its place.");
			AssertAllTakenAway(driver, "Controller 2");
			Assert.AreEqual(0, takenAfter, "The places are not as they were.");
			Assert.AreEqual(VirtualError.PlaceWrong, helper.HeldAs(1), "Controller 2 is not held back until the places change.");
			Assert.AreEqual(0, helper._misplacedWith[1], "Controller 2 waits for other places than the ones it found.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A temporary controller the driver refuses ends the plug as a refusal, with nothing made and the driver’s answer kept")]
		public void A_refused_temporary_controller_makes_nothing()
		{
			var helper = new DInputHelper();
			var driver = LowestFree();
			driver.Refusal = VirtualError.Other;
			driver.Answer = "Insufficient system resources (1450)";
			int takenAfter;
			List<KeyValuePair<string, TraceLevel>> log;
			Assert.AreEqual(VirtualError.Other, Plug(helper, 3, driver, 0, out takenAfter, out log));
			Assert.AreEqual(driver.Answer, helper.DriverAnswers[2], "The driver’s answer is not kept for the Issues tab.");
			CollectionAssert.AreEqual(new[] { 0 }, driver.Asked, "Controller 3's controller was asked for with the places below it free.");
			Assert.AreEqual(1, log.Count(x => x.Key.Contains(driver.Answer) && x.Value == TraceLevel.Warning), "The refusal is not in the log once.");
			Assert.AreEqual(-1, helper._misplacedWith[2], "A refusal holds the pad back, so it is not tried again after the plug wait.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller with a version number of its own is found where XInput shows the number, though another controller arrives lower in the same moment")]
		public void A_controller_with_its_own_number_is_found_by_it()
		{
			var helper = new DInputHelper();
			const ushort own = 0x3602;
			// XInput 1 is taken. Controller 2's controller arrives in XInput 2, and one of another program in XInput 3 and 4.
			var driver = new FakeDriver
			{
				Plugged = pad =>
				{
					pad.Version = own;
					for (var place = 1; place < 4; place++)
						Products[place] = DInputHelper.VirtualProduct;
					Versions[1] = own;
					Versions[2] = Versions[3] = 0x0110;
					Volatile.Write(ref Taken, 0xF);
				}
			};
			int takenAfter;
			List<KeyValuePair<string, TraceLevel>> log;
			Assert.AreEqual(VirtualError.None, Plug(helper, 2, driver, 1 << 0, out takenAfter, out log), "The controller was not found by its number.");
			Assert.AreEqual(1, helper.XiPlaceForPad[1]);
			// The other way round: its number shows in XInput 3, and the controller of another program fills XInput 2.
			var elsewhere = new DInputHelper();
			driver.Plugged = pad =>
			{
				pad.Version = own;
				for (var place = 1; place < 3; place++)
					Products[place] = DInputHelper.VirtualProduct;
				Versions[1] = 0x0110;
				Versions[2] = own;
				Volatile.Write(ref Taken, 0x7);
			};
			Assert.AreEqual(VirtualError.PlaceWrong, Plug(elsewhere, 2, driver, 1 << 0, out takenAfter, out log),
				"Another program’s controller in XInput 2 was taken for Controller 2’s own.");
			Assert.AreEqual(2, elsewhere.MisplacedIn[1], "Where Windows put the controller is not noted.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A tab held back because Windows did not give it its own place is told so, with no claim that it would push another controller out")]
		public void A_held_tab_is_told_its_own_place_was_not_given()
		{
			var text = string.Format(JocysCom.ClassLibrary.Runtime.Attributes.GetDescription(VirtualError.PlaceWrong), 2, "a real controller");
			StringAssert.Contains(text, "XInput 2");
			Assert.IsFalse(text.Contains("push"), "The reason claims a push-out: " + text);
		}
	}
}
