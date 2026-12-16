// @under-test: App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/Common/DInput/DInputHelper.Step6.RetrieveXiStates.cs, App.v4/Issues/VirtualDriverNotWorkingIssue.cs, App.v4/Issues/VirtualDeviceDriverIssue.cs, App.v4/Issues/UnfinishedVirtualPadsIssue.cs, App.v4/Common/DInput/VirtualDriverInstaller.cs, App.v4/Controls/OptionsDriverUserControl.cs
// @area: diagnostics   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.Issues;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.VirtualBusHealthFixtures;

namespace x360ce.Tests
{
	/// <summary>What the engine records of a driver’s own answers: plug and feed-drop counts, recency windows, and the plug gate.</summary>
	/// <remarks>
	/// A driver that is installed but refuses its work leaves pads that games never detect. The engine
	/// records what it refuses: plugs, and controllers that go away. These tests judge the counting and
	/// timing rules on their own, without a driver, so every branch can be driven, and that a driver is
	/// changed from one shared place and never asked for a controller by an issue check.
	/// </remarks>
	[TestClass]
	public class VirtualBusHealthTest
	{
		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("Only plugs the driver took part in count, and one that arrives anywhere clears the count")]
		public void Plug_failures_count_only_what_the_driver_did()
		{
			Assert.AreEqual(1, DInputHelper.NextPlugFailures(0, VirtualError.Other));
			Assert.AreEqual(1, DInputHelper.NextPlugFailures(0, VirtualError.OtherVersion));
			Assert.AreEqual(3, DInputHelper.NextPlugFailures(2, VirtualError.PlaceNotGiven),
				"A controller the driver accepted and Windows never built is the driver failing.");
			Assert.AreEqual(2, DInputHelper.NextPlugFailures(2, VirtualError.PlaceTaken),
				"A taken place never reached the driver, so it says nothing about it.");
			Assert.AreEqual(2, DInputHelper.NextPlugFailures(2, VirtualError.Missing),
				"No driver is the Virtual Device Driver issue, which offers to install one.");
			Assert.AreEqual(0, DInputHelper.NextPlugFailures(2, VirtualError.None));
			Assert.AreEqual(0, DInputHelper.NextPlugFailures(2, VirtualError.PlaceWrong),
				"A controller that arrived, even in the wrong place, shows the driver works.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("Drops close together make one run; one long after starts a new run")]
		public void Feed_drops_close_together_make_one_run()
		{
			Assert.AreEqual(1, DInputHelper.NextFeedDrops(0, 0, Now));
			Assert.AreEqual(2, DInputHelper.NextFeedDrops(1, Now - 5000, Now));
			Assert.AreEqual(1, DInputHelper.NextFeedDrops(4, Now - DInputHelper.FeedDropWindowMs, Now),
				"A drop long after the last - a driver update an hour later - is not the same fault.");
			Assert.AreEqual(3, DInputHelper.NextFeedDrops(2, int.MaxValue - 499, int.MinValue + 500),
				"The tick count wraps after 49 days; a drop just before the wrap is still recent.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A moment is recent for its window and no longer, across the tick counter wrapping round")]
		public void A_moment_is_recent_for_its_window_only()
		{
			const int window = 5000;
			Assert.IsTrue(DInputHelper.IsRecent(Now, Now, window), "A moment is recent as it happens.");
			Assert.IsTrue(DInputHelper.IsRecent(Now - window + 1, Now, window));
			Assert.IsFalse(DInputHelper.IsRecent(Now - window, Now, window), "The window ends once its length has passed.");
			Assert.IsFalse(DInputHelper.IsRecent(Now + 1, Now, window), "A moment still to come is not recent.");
			// Recorded just before the counter turns negative at 24.9 days, and read just after.
			Assert.IsTrue(DInputHelper.IsRecent(int.MaxValue - 499, int.MinValue + 500, window));
			// Recorded just before the counter comes round to 0 at 49.7 days, and read just after.
			Assert.IsTrue(DInputHelper.IsRecent(-500, 500, window));
			// Recorded 25 days ago, when the difference of the two counts has turned negative.
			Assert.IsFalse(DInputHelper.IsRecent(LongAgo, Now, window), "A moment from 25 days ago is recent.");
			Assert.IsFalse(DInputHelper.IsRecent(0, int.MinValue + Now, window), "A moment never recorded is recent 25 days after Windows started.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("Every window after a recorded moment is judged by IsRecent, not written out again")]
		public void Every_window_is_judged_by_IsRecent()
		{
			var app = Path.Combine(Ui.RepoRoot.FullName, "App.v4");
			var uses = new[]
			{
				new[] { Path.Combine("Common", "DInput", "DInputHelper.Step5.VirtualDevices.cs"), "IsRecent(lastDropTick, now, FeedDropWindowMs)" },
				new[] { Path.Combine("Issues", "VirtualDriverNotWorkingIssue.cs"), "DInputHelper.IsRecent(pad.LastFeedDropTick, now, DInputHelper.FeedDropWindowMs)" },
			};
			foreach (var use in uses)
			{
				var source = File.ReadAllText(Path.Combine(app, use[0]));
				StringAssert.Contains(source, use[1], use[0] + " judges its window some other way.");
				Assert.IsFalse(source.Contains("elapsed >= 0"), use[0] + " writes the window rule out again.");
			}
		}

		/// <summary>Whether a controller waits before asking for a place, asked the way the engine's plug gate asks it.</summary>
		static bool Waiting(int until, int now)
		{
			return DInputHelper.IsWaiting(until, now, DInputHelper.PlugRetryMs);
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A controller is plugged in at any uptime, and a refused one waits its time and no longer")]
		public void A_plug_is_tried_at_any_uptime()
		{
			// Each controller's next attempt starts at 0. Environment.TickCount is negative from 24.9 to
			// 49.7 days after Windows starts, and compared by sign alone a 0 lies ahead of it for all that
			// time, so no controller is plugged in.
			Assert.IsFalse(Waiting(0, Now), "A fresh start, 1000 seconds after Windows started.");
			Assert.IsFalse(Waiting(0, int.MinValue + Now), "A fresh start 25 days after Windows started.");
			Assert.IsFalse(Waiting(0, -1000000000), "A fresh start 37 days after Windows started.");
			// A refused controller waits its time, then asks again.
			var until = Now + DInputHelper.PlugRetryMs;
			Assert.IsTrue(Waiting(until, Now));
			Assert.IsTrue(Waiting(until, until - 1));
			Assert.IsFalse(Waiting(until, until));
			Assert.IsFalse(Waiting(until, until + 60000));
			// Set just before the counter turns negative at 24.9 days, and read just after.
			until = unchecked(int.MaxValue - 500 + DInputHelper.PlugRetryMs);
			Assert.IsTrue(Waiting(until, int.MinValue + 500), "A wait set half a second before the wrap ended at once.");
			Assert.IsFalse(Waiting(until, unchecked(until + 1)));
			// Set just before the counter comes round to 0 at 49.7 days, and read just after.
			Assert.IsTrue(Waiting(-500 + DInputHelper.PlugRetryMs, 500));
			Assert.IsFalse(Waiting(-500 + DInputHelper.PlugRetryMs, DInputHelper.PlugRetryMs));
			// A retry time left from a refusal 25 days ago, the last time the game used virtual controllers.
			Assert.IsFalse(Waiting(LongAgo, Now), "A retry time from 25 days ago still held the controller back.");
			// The gate is inside the engine step, so its source is read instead.
			var step5 = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName,
				"App.v4", "Common", "DInput", "DInputHelper.Step5.VirtualDevices.cs"));
			StringAssert.Contains(step5, "IsWaiting(_NextPlugAttempt[own], Environment.TickCount, PlugRetryMs)",
				"The plug gate compares its retry time some other way.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("A driver is installed, repaired and removed from one place, so every issue and page that offers it lets go first")]
		public void A_driver_is_changed_from_one_place()
		{
			// Changing a driver while this program still holds its controllers open leaves Windows needing a
			// restart. The flow that lets go first lives once; an issue or a page that ran the change
			// itself would skip it.
			var app = Path.Combine(Ui.RepoRoot.FullName, "App.v4");
			var direct = new[] { "Issues", "Controls" }
				.SelectMany(x => Directory.GetFiles(Path.Combine(app, x), "*.cs", SearchOption.AllDirectories))
				.Where(x => Regex.IsMatch(File.ReadAllText(x), @"RunElevated\([^)]*VirtualDriver|[dD]river\.(Install|Uninstall)\("))
				.Select(Path.GetFileName)
				.ToArray();
			Assert.AreEqual(0, direct.Length,
				"These change a driver themselves instead of through VirtualDriverInstaller.ChangeElevated: "
				+ string.Join(", ", direct));
			var installer = File.ReadAllText(Path.Combine(app, "Common", "DInput", "VirtualDriverInstaller.cs"));
			var change = Ui.Between(installer, "static bool ChangeAlone(", "\n\t\t}");
			var letGo = change.IndexOf("helper.ReleaseForDeviceRemoval(");
			var run = change.IndexOf("Program.RunElevated(command, driver.Name)");
			Assert.IsTrue(letGo > 0 && run > letGo && change.IndexOf("helper.ResumeAfterDeviceRemoval()") > run,
				"The shared flow no longer lets go of the controllers before a driver is changed, and picks them up after.");
			var wait = change.IndexOf("Thread.Sleep(");
			Assert.IsTrue(wait > letGo && wait < run,
				"A driver is changed while the desktop of Windows still has the controllers open that were just taken away.");
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("Only a game set to virtual emulation needs the virtual driver")]
		public void Only_virtual_emulation_requires_the_driver()
		{
			// Asked the way the engine asks it (DInputHelper.WantsVirtual), so the two never disagree.
			Assert.IsTrue(VirtualDeviceDriverIssue.IsRequired(new[]
				{ new UserGame { EmulationType = (int)EmulationType.Virtual } }));
			Assert.IsFalse(VirtualDeviceDriverIssue.IsRequired(new[]
				{ new UserGame { EmulationType = (int)EmulationType.Library } }));
			Assert.IsFalse(VirtualDeviceDriverIssue.IsRequired(new[]
				{ new UserGame { EmulationType = (int)EmulationType.None } }));
			Assert.IsFalse(VirtualDeviceDriverIssue.IsRequired(new UserGame[0]));
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("No issue check asks a driver for a controller")]
		public void Issue_checks_never_plug_a_controller_in()
		{
			// Whether a driver is there and runs is a question for Windows; whether it makes controllers is a
			// question for what the input thread recorded. A controller an issue check made would take a place
			// from a tab, and a game would see it come and go.
			var issues = Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Issues");
			foreach (var file in Directory.GetFiles(issues, "*.cs"))
				Assert.IsFalse(File.ReadAllText(file).Contains(".Plug("), Path.GetFileName(file) + " plugs a controller in to check the driver.");
		}
	}
}
