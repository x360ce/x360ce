// @under-test: App.v4/VirtualPads/X360cePad.cs
// @area: force-feedback   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Runtime.InteropServices;
using x360ce.App.VirtualPads;
using Vibration = x360ce.App.VirtualPads.X360cePad.Vibration;

namespace x360ce.Tests
{
	/// <summary>What a controller of x360ce’s own driver makes of the vibration a game asks for.</summary>
	/// <remarks>
	/// Windows asks an Xbox One controller for a strength from 0 to 100 and for a time, after which the motors stop by
	/// themselves. x360ce works with 0 to 255 and goes on until it is told otherwise, so it has to end the vibration itself.
	/// </remarks>
	[TestClass]
	public class X360cePadTest
	{
		const byte Right = 1;
		const byte Left = 2;
		const byte Triggers = 4 | 8;

		/// <summary>The time a test starts at, so near the end that Windows’ count of milliseconds wraps on the way.</summary>
		const int Start = int.MaxValue - 100;

		/// <summary>Plays what is asked, or goes on with the last when that is null, and checks what the motors do then.</summary>
		static void Play(X360cePad pad, Vibration? asked, int after, bool isNews, int large, int small, string what)
		{
			PadForces forces;
			Assert.AreEqual(isNews, pad.Play(asked.HasValue, asked.GetValueOrDefault(), unchecked(Start + after), out forces), what);
			Assert.AreEqual(large, forces.Large, what + " Large motor.");
			Assert.AreEqual(small, forces.Small, what + " Small motor.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A strength of 0 to 100 becomes 0 to 255, and the left motor is the large one")]
		public void A_strength_fills_the_whole_range()
		{
			Assert.AreEqual(8, Marshal.SizeOf(typeof(Vibration)), "The driver answers with another number of bytes.");
			using (var pad = new X360cePad())
			{
				foreach (var pair in new[] { new[] { 0, 0 }, new[] { 1, 3 }, new[] { 50, 128 }, new[] { 99, 252 }, new[] { 100, 255 }, new[] { 255, 255 } })
				{
					var strength = (byte)pair[0];
					Play(pad, new Vibration { Motors = Left | Right, Left = strength, Duration = 100 }, 0, true, pair[1], 0, "The left motor at " + strength + ".");
					Play(pad, new Vibration { Motors = Left | Right, Right = strength, Duration = 100 }, 0, true, 0, pair[1], "The right motor at " + strength + ".");
				}
			}
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("The vibration ends by itself after its delay and duration, as often as it is repeated, and that is said once")]
		public void A_vibration_ends_by_itself()
		{
			using (var pad = new X360cePad())
			{
				Play(pad, null, 0, false, 0, 0, "Nothing was asked for yet.");
				// Twice 50 ms and then 250 ms.
				Play(pad, new Vibration { Motors = Left | Right, Left = 100, Right = 100, Delay = 5, Duration = 25, Repeat = 1 }, 0, true, 255, 255, "It starts.");
				Play(pad, null, 599, false, 255, 255, "It stops too early.");
				Play(pad, null, 600, true, 0, 0, "It does not stop, so the motors run on.");
				Play(pad, null, 601, false, 0, 0, "It stops again on every pass.");
				// Asked for again before the end, it goes on from then.
				Play(pad, new Vibration { Motors = Left | Right, Left = 100, Duration = 10 }, 1000, true, 255, 0, "It starts again.");
				Play(pad, new Vibration { Motors = Left | Right, Left = 100, Duration = 10 }, 1090, true, 255, 0, "It is asked for again.");
				Play(pad, null, 1189, false, 255, 0, "It ends at the time of the request before.");
				Play(pad, null, 1190, true, 0, 0, "It does not stop.");
			}
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A request for one motor leaves the other as it is, and one for the motors in the triggers changes neither")]
		public void A_request_changes_only_the_motors_it_names()
		{
			using (var pad = new X360cePad())
			{
				Play(pad, new Vibration { Motors = Left | Right, Left = 100, Right = 100, Duration = 100 }, 0, true, 255, 255, "Both.");
				Play(pad, new Vibration { Motors = Right, Left = 50, Right = 0, Duration = 100 }, 10, true, 255, 0, "The right one alone.");
				Play(pad, new Vibration { Motors = Triggers, LeftTrigger = 100, RightTrigger = 100, Left = 50, Right = 50, Duration = 200 }, 20, false, 255, 0, "The triggers alone.");
				Play(pad, null, 1010, true, 0, 0, "The triggers’ request moved the end.");
			}
		}
	}
}
