// @under-test: App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.LogFixtures;
using static x360ce.Tests.StandInXInputFixtures;
using static x360ce.Tests.VirtualControllersTest;

namespace x360ce.Tests
{
	/// <summary>What a driver answers when it makes no controller or takes one away: kept for the Issues tab, said in the log once, and tried again at a pace that does no harm.</summary>
	[TestClass]
	public class DriverAnswersTest
	{
		const string Refused = "Access is denied (5)";

		/// <summary>When each tab may next ask for a controller.</summary>
		static int[] NextAttempt(DInputHelper helper)
		{
			return (int[])typeof(DInputHelper).GetField("_NextPlugAttempt", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(helper);
		}

		/// <summary>Has Controller 1 ask for a controller now, as after the wait, until the driver’s answer is taken in.</summary>
		static void Ask(DInputHelper helper, UserGame game, int times = 1)
		{
			for (var i = 0; i < times; i++)
			{
				NextAttempt(helper)[0] = Environment.TickCount;
				helper.UpdateVirtualDevices(game);
				Assert.IsNotNull(helper._plugging[0], "No controller was asked for.");
				PassUntil(helper, game, () => helper._plugging[0] == null, "the driver’s answer");
			}
		}

		/// <summary>Runs the action with Controller 1 wanting a controller of this driver, and returns what the log got.</summary>
		static List<KeyValuePair<string, TraceLevel>> With(FakeDriver driver, Action<DInputHelper, UserGame> action)
		{
			return Logged(() => WithEngine(MapToMask.Controller1, driver, new FakeDriver { Installed = null }, action));
		}

		/// <summary>The lines about controllers that were not made, as the log got them.</summary>
		static string[] Refusals(IEnumerable<KeyValuePair<string, TraceLevel>> log)
		{
			return log.Where(x => x.Key.Contains("made no virtual controller")).Select(x => x.Key).ToArray();
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A driver that goes on refusing is in the log once, with its name and answer, and again only when the answer changes")]
		public void A_refusal_is_said_once_until_the_answer_changes()
		{
			var driver = LowestFree();
			driver.Refusal = VirtualError.Other;
			driver.Answer = Refused;
			var log = With(driver, (helper, game) =>
			{
				Ask(helper, game, 3);
				Assert.AreEqual(VirtualError.Other, helper.VirtualErrors[0]);
				Assert.AreEqual(Refused, helper.DriverAnswers[0], "The answer is not kept for the Issues tab.");
				Assert.AreEqual(3, helper.PlugFailures[0], "A refusal is not counted each time.");
				var wait = unchecked(NextAttempt(helper)[0] - Environment.TickCount);
				Assert.IsTrue(wait > 0 && wait <= DInputHelper.PlugRetryMs, "The driver is asked again after " + wait + " ms.");
				driver.Answer = "Insufficient system resources exist (1450)";
				Ask(helper, game, 2);
			});
			CollectionAssert.AreEqual(new[]
			{
				"Controller 1: " + driver.Name + " made no virtual controller: " + Refused + ".",
				"Controller 1: " + driver.Name + " made no virtual controller: " + driver.Answer + ".",
			}, Refusals(log));
			Assert.IsTrue(log.Where(x => x.Key.Contains("made no virtual controller")).All(x => x.Value == TraceLevel.Warning), "A refusal is not a warning.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The same answer is news again once the driver was changed, or the controllers were let go of")]
		public void The_same_answer_is_news_after_a_fresh_start()
		{
			var driver = LowestFree();
			driver.Refusal = VirtualError.Other;
			driver.Answer = Refused;
			var log = With(driver, (helper, game) =>
			{
				Ask(helper, game, 2);
				// Leaving virtual emulation does this.
				helper.ForgetBusHealth();
				Assert.IsNull(helper.DriverAnswers[0], "An old answer is still held against the driver.");
				Assert.AreEqual(0, helper.PlugFailures[0], "Old failures are still held against the driver.");
				Ask(helper, game, 2);
				// Installing, repairing or removing a driver does this.
				helper.ResumeAfterDeviceRemoval();
				Ask(helper, game, 2);
			});
			Assert.AreEqual(3, Refusals(log).Length, "The log does not have the answer once for each start: " + string.Join(" | ", log.Select(x => x.Key)));
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A plug that fails in this program’s own code is one fault in the log, however often it fails, and counts as the driver not working")]
		public void A_plug_that_throws_is_one_fault()
		{
			var driver = new FakeDriver { Plugged = pad => { throw new InvalidOperationException("A fault of the test."); } };
			var faults = Faults(() => WithEngine(MapToMask.Controller1, driver, new FakeDriver { Installed = null }, (helper, game) =>
			{
				Ask(helper, game, 3);
				Assert.AreEqual(VirtualError.Other, helper.VirtualErrors[0]);
				Assert.AreEqual("A fault of the test.", helper.DriverAnswers[0], "The fault is not kept for the Issues tab.");
				Assert.AreEqual(3, helper.PlugFailures[0]);
			}));
			Assert.AreEqual(1, faults.Count, "The same fault is written each time.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller its driver takes away is said once and made again at once; one that goes again soon is made again only after a wait")]
		public void A_controller_that_goes_is_made_again()
		{
			const string gone = "The device is not connected (1167)";
			var driver = LowestFree();
			var log = With(driver, (helper, game) =>
			{
				Ask(helper, game);
				// The driver was updated, or the PC is about to sleep.
				driver.Own[0].Lose(gone);
				helper.UpdateVirtualDevices(game);
				Assert.IsNull(helper.Pads[0], "The controller that is gone is still fed.");
				Assert.AreEqual(1, helper.FeedDrops[0]);
				Assert.AreEqual(gone, helper.DriverAnswers[0], "Why it went is not kept for the Issues tab.");
				Assert.IsNotNull(helper._plugging[0], "A controller that went once is not made again at once.");
				PassUntil(helper, game, () => helper.Pads[0] != null, "the controller made again");
				Assert.AreSame(driver.Own[1], helper.Pads[0]);
				Assert.AreEqual(0, driver.Own[1].Place, "The controller made again is not in its own place.");
				// Soon after, the new one goes too.
				driver.Own[1].Lose(gone);
				helper.UpdateVirtualDevices(game);
				Assert.AreEqual(2, helper.FeedDrops[0], "Two that go soon after each other are not counted together.");
				Assert.IsNull(helper._plugging[0], "A controller that goes again and again is made again without a pause.");
				Assert.AreEqual(DInputHelper.PlugRetryMs, unchecked(NextAttempt(helper)[0] - helper.LastFeedDropTick[0]), "The pause is not the one after a refusal.");
				Ask(helper, game);
				Assert.AreSame(driver.Own[2], helper.Pads[0], "The controller is not made again after the pause.");
			});
			var lines = log.Where(x => x.Key.Contains("its virtual controller is gone")).ToArray();
			Assert.AreEqual(1, lines.Length, "The log does not say once that the controller went: " + string.Join(" | ", log.Select(x => x.Key)));
			Assert.AreEqual("Controller 1: its virtual controller is gone: " + gone + ".", lines[0].Key);
			Assert.AreEqual(TraceLevel.Info, lines[0].Value, "A driver update is no fault, and the log makes one of it.");
		}
	}
}
