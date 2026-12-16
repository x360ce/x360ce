// @under-test: App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/Common/DInput/DInputHelper.cs
// @area: force-feedback   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using static x360ce.Tests.SharedForceTest;

namespace x360ce.Tests
{
	/// <summary>What a game asked for goes when its virtual controller goes, by every way one goes, and stays while it stays.</summary>
	/// <remarks>
	/// A game says what it wants when that changes. Once its controller is gone, its last force and a rumble not yet taken
	/// would go on driving the device and any place the force is passed on to: a motor left running, worse than a rumble
	/// left off.
	/// </remarks>
	[TestClass]
	public class GameForceDropTest
	{
		/// <summary>A helper in virtual emulation with a controller for each pad, whose games’ last force was 200 and 100.</summary>
		static DInputHelper Playing(out FakePad[] pads)
		{
			var helper = new DInputHelper { virtualModeActive = true };
			pads = new FakePad[4];
			for (var i = 0; i < pads.Length; i++)
			{
				helper.Pads[i] = pads[i] = new FakePad { Number = i + 1 };
				pads[i].Rumble(200, 100);
			}
			Assert.AreEqual(0xF, helper.TakeForces(), "The games’ forces were not taken, so the test shows nothing.");
			return helper;
		}

		static string Step5()
		{
			return File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Common", "DInput", "DInputHelper.Step5.VirtualDevices.cs"));
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A force asked for just before Repair, a removal or a reorder lets go of the controllers is not taken once they are picked back up; one asked for after is")]
		public void A_rumble_from_before_letting_go_is_not_taken_after()
		{
			FakePad[] pads;
			var helper = Playing(out pads);
			// Controllers 1 and 2's games rumble after the last pass took what they asked for, and then the controllers are
			// let go of. The Test sliders ask for a force on Controllers 3 and 4 while they are away.
			pads[0].Rumble(220, 110);
			pads[1].Rumble(220, 110);
			Assert.IsTrue(helper.ReleaseForDeviceRemoval(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)), "The controllers were not let go of.");
			Assert.IsTrue(pads.All(x => x.IsDisposed) && helper.Pads.All(x => x == null), "A controller is left after all were let go of.");
			helper.SetVibration(MapTo.Controller3, 200, 100);
			helper.SetVibration(MapTo.Controller4, 200, 100);
			helper.ResumeAfterDeviceRemoval();
			Assert.AreEqual(0, helper.TakeForces(), "A force asked for before the controllers were picked back up comes back after.");
			CollectionAssert.AreEqual(new byte[4], helper._lastLargeMotor, "A game’s force goes on after its controller was let go of.");
			CollectionAssert.AreEqual(new byte[4], helper._lastSmallMotor, "A game’s force goes on after its controller was let go of.");
			Assert.AreEqual(0xF, helper._forcesDropped, "The devices and places the games drove are not told that their controllers went.");
			// Asked for once they are back: taken, and taken once.
			var back = new FakePad { Number = 2 };
			helper.Pads[1] = back;
			back.Rumble(90, 30);
			Assert.AreEqual(1 << 1, helper.TakeForces(), "A rumble asked for after the controllers were picked back up is lost.");
			Assert.AreEqual(90, helper._lastLargeMotor[1]);
			Assert.AreEqual(0, helper.TakeForces(), "A rumble asked for after the controllers were picked back up is taken twice.");
			// Dropped with the rest of what each game asked for, before the input thread goes on.
			var resume = Body(Step5(), "public void ResumeAfterDeviceRemoval()");
			var cleared = resume.IndexOf("DropGameForce(pad);");
			Assert.IsTrue(cleared > 0 && cleared < resume.IndexOf("Suspended = false;"),
				"A force asked for before the controllers were let go of is taken by the first pass after they are picked back up.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A virtual controller goes in one way only, which drops what its game asked for: the rumble not yet taken and its last force")]
		public void A_controller_that_goes_drops_its_games_force()
		{
			FakePad[] pads;
			var helper = Playing(out pads);
			// Controllers 1 and 3's games each have a rumble not yet taken, and the Test sliders one for Controller 3.
			pads[0].Rumble(90, 30);
			pads[2].Rumble(90, 30);
			helper.SetVibration(MapTo.Controller3, 60, 60);
			helper.DisableFeeding(3);
			Assert.IsTrue(pads[2].IsDisposed, "Controller 3's controller was not taken away.");
			Assert.IsNull(helper.Pads[2], "Controller 3 still has the controller taken away.");
			Assert.AreEqual(0, helper._lastLargeMotor[2], "Controller 3's game goes on driving the force after its controller went.");
			Assert.AreEqual(0, helper._lastSmallMotor[2], "Controller 3's game goes on driving the force after its controller went.");
			Assert.AreEqual(1 << 2, helper._forcesDropped, "The devices and places Controller 3's game drove are not told.");
			Assert.AreEqual(1 << 0, helper.TakeForces(), "A force for Controller 3 is taken after its controller went, or another pad’s was dropped.");
			Assert.AreEqual(90, helper._lastLargeMotor[0], "Another pad’s rumble was dropped.");
			Assert.AreEqual(200, helper._lastLargeMotor[1], "Another pad’s force was dropped.");
			// Asked again with no controller there: nothing is told twice.
			helper._forcesDropped = 0;
			helper.DisableFeeding(3);
			Assert.AreEqual(0, helper._forcesDropped, "A pad without a controller tells its devices on every pass that one went.");
			// One way, and one step in it.
			var step5 = Step5();
			Assert.AreEqual(1, Ui.Count(step5, "Volatile.Write(ref Pads[own], null)"), "A controller goes in more than one way.");
			Assert.IsFalse(step5.Contains("Pads[own] = null"), "A controller goes in more than one way.");
			StringAssert.Contains(Body(step5, "public void DisableFeeding(uint userIndex)"), "DropGameForce(userIndex);",
				"A controller that is taken away leaves its game’s force.");
			Assert.AreEqual(1, Ui.Count(step5, "_lastLargeMotor[userIndex - 1] = 0;"), "A game's force is dropped in more than one place.");
			Assert.AreEqual(1, Ui.Count(step5, "_forcesDropped |="), "A pad is counted as taken away in more than one place.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("Leaving virtual emulation takes every controller away and drops every force, one the Test sliders asked of a tab without a controller too")]
		public void Leaving_virtual_emulation_drops_every_games_force()
		{
			FakePad[] pads;
			var helper = Playing(out pads);
			// Controller 4 has no controller of its own: its place is taken, or no driver is installed.
			helper.Pads[3] = null;
			var o = SettingsManager.Options;
			var testEnabled = o.TestEnabled;
			o.TestEnabled = false;
			try
			{
				// No game any more, so nothing uses virtual emulation.
				helper.UpdateVirtualDevices(null);
			}
			finally
			{
				o.TestEnabled = testEnabled;
			}
			Assert.IsFalse(helper.virtualModeActive, "Virtual emulation was not left, so the test shows nothing.");
			Assert.IsTrue(pads.Take(3).All(x => x.IsDisposed), "A controller is left after leaving virtual emulation.");
			CollectionAssert.AreEqual(new byte[4], helper._lastLargeMotor, "A force goes on after leaving virtual emulation.");
			CollectionAssert.AreEqual(new byte[4], helper._lastSmallMotor, "A force goes on after leaving virtual emulation.");
			Assert.AreEqual(0xF, helper._forcesDropped, "The devices and places the games drove are not told.");
		}
	}
}
