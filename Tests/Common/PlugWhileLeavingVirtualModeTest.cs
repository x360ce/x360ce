// @under-test: App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/Common/DInput/DInputHelper.cs, App.v4/VirtualPads/VirtualPad.cs
// @area: devices   @layer: integration-db
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using x360ce.App;
using x360ce.App.DInput;

namespace x360ce.Tests
{
	/// <summary>The program closing while a controller is being plugged in on a worker.</summary>
	/// <remarks>
	/// Plugging in takes seconds: it waits for Windows to give the controller a place and reads the device tree twice.
	///
	/// This plugs real controllers in, so it needs a driver for them.
	/// </remarks>
	[TestClass]
	public class PlugWhileLeavingVirtualModeTest
	{
		/// <summary>Fails when controllers that were not there before are still there, once Windows has had a moment to take them away.</summary>
		static void AssertNoNewControllers(HashSet<string> before, string when)
		{
			var deadline = DateTime.UtcNow.AddSeconds(15);
			var left = XInputPlaces.VirtualHardwareNow();
			left.ExceptWith(before);
			while (left.Count > 0 && DateTime.UtcNow < deadline)
			{
				Thread.Sleep(250);
				left = XInputPlaces.VirtualHardwareNow();
				left.ExceptWith(before);
			}
			Assert.AreEqual(0, left.Count, when + ", " + string.Join(", ", left) + " stayed.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("A controller being plugged in as the program closes is taken away with the rest")]
		public void A_plug_in_flight_when_the_program_closes_leaves_no_controller_behind()
		{
			// The program closed a moment after it began plugging a controller in. The plug connected
			// it after the others had been taken away, and it held a place from then on. Controllers
			// that were there before the test are not its business, so only new ones are counted.
			VirtualPadFixtures.RealDriver();
			var before = XInputPlaces.VirtualHardwareNow();
			// A controller is kept only in its own place, so the pad tried is one whose place is free.
			var free = Enumerable.Range(0, 4).FirstOrDefault(i => !SystemXInput.IsConnected(i));
			if (SystemXInput.IsConnected(free))
				Assert.Inconclusive("All four XInput places are taken, so no controller can be made.");
			var pad = (uint)free + 1;
			var made = 0;
			for (var closeAfterMs = 0; closeAfterMs <= 120; closeAfterMs += 20)
			{
				var helper = new DInputHelper();
				var plugging = helper.BeginPlug(pad);
				Thread.Sleep(closeAfterMs);
				helper.Dispose();
				Assert.IsTrue(plugging.IsCompleted, "Closing did not wait for the plug.");
				Assert.IsTrue(helper.Pads.All(x => x == null), "Closing did not let go of the controllers.");
				if (!plugging.IsFaulted && plugging.Result == VirtualError.None)
					made++;
				AssertNoNewControllers(before, "Closed " + closeAfterMs + " ms into a plug");
			}
			// Nothing was tested if no controller was ever made. One put anywhere but in its own place is
			// taken away again, which says something about the machine and nothing about closing.
			Console.WriteLine("Controllers made and taken away: " + made + " of 7, for pad " + pad + ".");
			if (made == 0)
				Assert.Inconclusive("Windows put every controller for pad " + pad + " in another place, so none was kept to leave behind.");
		}
	}
}
