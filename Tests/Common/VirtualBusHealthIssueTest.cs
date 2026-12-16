// @under-test: App.v4/Issues/VirtualDriverNotWorkingIssue.cs
// @area: diagnostics   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.Issues;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.VirtualBusHealthFixtures;

namespace x360ce.Tests
{
	/// <summary>A virtual driver that is installed and does not work is named in the Issues tab, with the reason.</summary>
	/// <remarks>
	/// <c>VirtualDriverNotWorkingIssue.Judge</c> turns what the engine recorded into a driver and a message: a driver that
	/// does not run is said once, a controller that fails is named by number and by the driver’s own answer, and a time more
	/// than 24.9 days old, where the tick count’s difference has turned negative, is read as old rather than as current.
	/// </remarks>
	[TestClass]
	public class VirtualBusHealthIssueTest
	{
		static readonly FakeDriver _driver = new FakeDriver();

		/// <summary>Every controller wanted, one running driver for all, and nothing failed.</summary>
		static VirtualDriverNotWorkingIssue.PadHealth[] Healthy()
		{
			return Enumerable.Range(0, 4)
				.Select(x => new VirtualDriverNotWorkingIssue.PadHealth { Wanted = true, Driver = _driver, IsRunning = true })
				.ToArray();
		}

		/// <summary>Whether a driver is called faulty, and the words for it.</summary>
		static bool IsFaulty(VirtualDriverNotWorkingIssue.PadHealth[] pads, out string message, int now = Now)
		{
			return VirtualDriverNotWorkingIssue.Judge(pads, now, out message) != null;
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A driver that works raises nothing")]
		public void A_working_driver_raises_nothing()
		{
			string message;
			Assert.IsFalse(IsFaulty(Healthy(), out message));
			Assert.IsNull(message);
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A driver that is installed but does not run is named once, whatever the number of controllers it makes")]
		public void A_driver_that_does_not_run_is_said_once()
		{
			var pads = Healthy();
			for (var i = 0; i < pads.Length; i++)
				pads[i].IsRunning = false;
			string message;
			Assert.AreSame(_driver, VirtualDriverNotWorkingIssue.Judge(pads, Now, out message), "Repair would put another driver right.");
			Assert.AreEqual(1, Ui.Count(message, _driver.Name + " is installed but not running"), message);
			StringAssert.Contains(message, "Repair installs the driver again");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A driver that is not installed is not this issue")]
		public void A_missing_driver_is_not_reported()
		{
			var pads = Healthy();
			for (var i = 0; i < pads.Length; i++)
				pads[i] = new VirtualDriverNotWorkingIssue.PadHealth { Wanted = true, LastResult = VirtualError.Missing };
			string message;
			Assert.IsFalse(IsFaulty(pads, out message),
				"A driver that is not there is the Virtual Device Driver issue, which offers to install it.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("With two faulty drivers the first one in the order of the tabs is named and repaired, and the other one once that one works")]
		public void Only_the_first_faulty_driver_is_named()
		{
			var other = new FakeDriver { Name = "other driver" };
			var pads = Healthy();
			// Controller 1 works. Controller 2 is the other driver’s, and Controller 3 the first one’s.
			pads[1].Driver = other;
			foreach (var i in new[] { 1, 2 })
			{
				pads[i].LastResult = VirtualError.Other;
				pads[i].LastAnswer = "answer of " + pads[i].Driver.Name;
				pads[i].PlugFailures = VirtualDriverNotWorkingIssue.PlugFailuresToReport;
			}
			string message;
			Assert.AreSame(other, VirtualDriverNotWorkingIssue.Judge(pads, Now, out message), "The driver of the first failing tab is not the one to repair.");
			StringAssert.Contains(message, "Controller 2");
			Assert.IsFalse(message.Contains("Controller 3"), "Repair is said to help a controller of another driver: " + message);
			pads[1] = pads[0];
			Assert.AreSame(_driver, VirtualDriverNotWorkingIssue.Judge(pads, Now, out message));
			StringAssert.Contains(message, "Controller 3");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A controller that keeps failing to plug into a free place is reported by number, with the driver’s answer")]
		public void Repeated_plug_failures_in_a_free_place_are_reported()
		{
			var pads = Healthy();
			pads[1].LastResult = VirtualError.Other;
			pads[1].LastAnswer = "Insufficient system resources (1450)";
			pads[1].PlugFailures = VirtualDriverNotWorkingIssue.PlugFailuresToReport - 1;
			string message;
			Assert.IsFalse(IsFaulty(pads, out message), "Two failures can still be one passing moment straddling a retry.");
			pads[1].PlugFailures = VirtualDriverNotWorkingIssue.PlugFailuresToReport;
			Assert.IsTrue(IsFaulty(pads, out message));
			StringAssert.Contains(message, "Controller 2: the driver refused to make its virtual controller 3 times in a row");
			StringAssert.Contains(message, "Insufficient system resources (1450)");
			pads[1].Wanted = false;
			Assert.IsFalse(IsFaulty(pads, out message), "A tab not set to have a virtual controller is not the driver’s fault.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A controller the driver accepted and Windows never built is said as such")]
		public void A_controller_Windows_never_builds_is_said_as_such()
		{
			var pads = Healthy();
			pads[0].LastResult = VirtualError.PlaceNotGiven;
			pads[0].PlugFailures = VirtualDriverNotWorkingIssue.PlugFailuresToReport;
			string message;
			Assert.IsTrue(IsFaulty(pads, out message));
			StringAssert.Contains(message, "Controller 1");
			StringAssert.Contains(message, "never finished building");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A controller that keeps going away is reported while it keeps doing so, with the driver’s answer")]
		public void Repeated_drops_are_reported_while_they_keep_coming()
		{
			var pads = Healthy();
			pads[3].FeedDrops = VirtualDriverNotWorkingIssue.FeedDropsToReport;
			pads[3].LastFeedDropTick = Now - 1000;
			pads[3].LastAnswer = "The device is not connected (1167)";
			string message;
			Assert.IsTrue(IsFaulty(pads, out message));
			StringAssert.Contains(message, "Controller 4");
			StringAssert.Contains(message, "The device is not connected (1167)");
			pads[3].LastFeedDropTick = Now - DInputHelper.FeedDropWindowMs;
			Assert.IsFalse(IsFaulty(pads, out message), "The drops have stopped; the run is over and so is the fault.");
			pads[3].LastFeedDropTick = Now - 1000;
			pads[3].FeedDrops = VirtualDriverNotWorkingIssue.FeedDropsToReport - 1;
			Assert.IsFalse(IsFaulty(pads, out message), "One drop is a driver update; two can be one update straddling a replug.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A fresh failure stays fresh across the tick count's wrap")]
		public void A_fresh_failure_stays_fresh_across_the_wrap()
		{
			var pads = Healthy();
			pads[0].FeedDrops = VirtualDriverNotWorkingIssue.FeedDropsToReport;
			pads[0].LastFeedDropTick = int.MaxValue - 499;
			string message;
			Assert.IsTrue(IsFaulty(pads, out message, int.MinValue + 500), "A drop a second before the wrap was read as one from 49 days ago.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A drop more than 24.9 days old is old, not just now")]
		public void A_drop_older_than_the_tick_range_reads_as_old()
		{
			// The difference of two tick counts turns negative after 2^31 ms, and a negative age is below
			// every limit, so without a floor a drop from weeks ago read as one from this moment.
			Assert.AreEqual(1, DInputHelper.NextFeedDrops(4, LongAgo, Now),
				"A drop 25 days after the last one continued the old run.");
			var pads = Healthy();
			pads[0].FeedDrops = VirtualDriverNotWorkingIssue.FeedDropsToReport;
			pads[0].LastFeedDropTick = LongAgo;
			string message;
			Assert.IsFalse(IsFaulty(pads, out message), "A run of drops that ended 25 days ago was reported as current.");
		}

		/// <summary>What the Issues tab reads from a helper whose Controller 1 Windows never built, with that many plugs counted.</summary>
		/// <param name="heldBack">Whether the pad is held back until a controller comes or goes.</param>
		static VirtualDriverNotWorkingIssue.PadHealth[] ReadNeverBuilt(int plugFailures, bool heldBack)
		{
			var helper = new DInputHelper();
			helper.VirtualErrors[0] = VirtualError.PlaceNotGiven;
			helper.PlugFailures[0] = plugFailures;
			helper._misplacedWith[0] = heldBack ? 0 : -1;
			helper._heldAs[0] = VirtualError.PlaceNotGiven;
			return ReadPads(helper, _driver);
		}

		/// <summary>What the Issues tab reads while <paramref name="helper"/> is the program’s, with Controller 1 wanted and this driver installed.</summary>
		internal static VirtualDriverNotWorkingIssue.PadHealth[] ReadPads(DInputHelper helper, FakeDriver driver)
		{
			var game = new UserGame
			{
				FileName = "never-built.exe",
				EmulationType = (int)EmulationType.Virtual,
				EnableMask = (int)MapToMask.Controller1,
			};
			var oldHelper = Global.DHelper;
			var oldGame = SettingsManager.CurrentGame;
			var xinputEnabled = SettingsManager.Options.XInputEnabled;
			VirtualDriverNotWorkingIssue.PadHealth[] pads = null;
			try
			{
				Global.DHelper = helper;
				SettingsManager.UpdateCurrentGame(game);
				SettingsManager.Options.XInputEnabled = true;
				VirtualPadFixtures.WithDriver(driver, () =>
				{
					// The drivers are asked for again only after a change.
					OnChangeIssue.Changed();
					pads = VirtualDriverNotWorkingIssue.Read();
				});
			}
			finally
			{
				// The game first: changing it tells the helper in place.
				SettingsManager.UpdateCurrentGame(oldGame);
				Global.DHelper = oldHelper;
				SettingsManager.Options.XInputEnabled = xinputEnabled;
				OnChangeIssue.Changed();
			}
			Assert.AreSame(driver, pads[0].Driver, "The driver that makes Controller 1's controller was not read.");
			Assert.IsFalse(pads.Skip(1).Any(x => x.Wanted), "A controller the game does not use is said to be wanted.");
			return pads;
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A controller Windows never built is reported at once while it is held back, since it is not tried again; one that is tried again is reported after three")]
		public void A_controller_Windows_never_built_is_reported_once_while_held_back()
		{
			string message;
			Assert.IsTrue(IsFaulty(ReadNeverBuilt(1, true), out message, Environment.TickCount),
				"A controller Windows never built is held back and never tried again, and the Issues tab says nothing.");
			StringAssert.Contains(message, "Controller 1: the driver accepted its virtual controller, but Windows never finished building it.");
			Assert.IsFalse(IsFaulty(ReadNeverBuilt(1, false), out message, Environment.TickCount),
				"One failure of a controller that is tried again is reported before it can be a passing moment.");
			Assert.IsTrue(IsFaulty(ReadNeverBuilt(3, true), out message, Environment.TickCount));
			StringAssert.Contains(message, "accepted its virtual controller 3 times in a row");
		}
	}
}
