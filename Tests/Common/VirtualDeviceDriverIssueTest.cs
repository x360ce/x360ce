// @under-test: App.v4/Issues/VirtualDeviceDriverIssue.cs
// @area: diagnostics   @layer: unit
using JocysCom.ClassLibrary.Controls.IssuesControl;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using x360ce.App;
using x360ce.App.Issues;
using x360ce.App.VirtualPads;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>When the Issues tab asks for a driver for virtual controllers, and which one it installs.</summary>
	[TestClass]
	public class VirtualDeviceDriverIssueTest
	{
		static FakeDriver Driver(string name, string installed, bool canRun = true)
		{
			return new FakeDriver
			{
				Name = name,
				SuppliedVersion = new Version(2, 0, 0, 0),
				Installed = installed == null ? null : new Version(installed),
				CanRun = canRun,
			};
		}

		/// <summary>What the issue says for these choices with these versions installed: its severity, the driver to install or update, and the text.</summary>
		static string Said(string ours, string viGEmBus, bool canRunOurs, params VirtualDriverChoice[] choices)
		{
			string said = null;
			VirtualPadFixtures.WithDrivers(Driver("x360ce driver", ours, canRunOurs), Driver("ViGEmBus", viGEmBus), () =>
			{
				IssueSeverity severity;
				IVirtualDriver toInstall;
				var text = VirtualDeviceDriverIssue.Explain(choices, out severity, out toInstall);
				said = severity + ", " + (toInstall == null ? "nothing to install" : toInstall.Name) + ": " + text;
			});
			return said;
		}

		const VirtualDriverChoice Automatic = VirtualDriverChoice.Automatic;
		const VirtualDriverChoice X360ce = VirtualDriverChoice.X360ce;
		const VirtualDriverChoice ViGEmBus = VirtualDriverChoice.ViGEmBus;
		const string Nothing = "None, nothing to install: ";

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("Without the driver a controller needs the issue asks for it: x360ce’s own for Automatic, or ViGEmBus where Windows cannot run ours, and the one chosen otherwise")]
		public void A_missing_driver_is_asked_for()
		{
			Assert.AreEqual("Moderate, x360ce driver: You need to install Virtual Driver for emulation to work.", Said(null, null, true, Automatic));
			Assert.AreEqual("Moderate, ViGEmBus: You need to install Virtual Driver for emulation to work.", Said(null, null, false, Automatic));
			Assert.AreEqual("Moderate, ViGEmBus: ViGEmBus is chosen for a controller on the Options tab, but it is not installed.", Said("2.0.0.0", null, true, Automatic, ViGEmBus));
			Assert.AreEqual("Moderate, x360ce driver: x360ce driver is chosen for a controller on the Options tab, but it is not installed.", Said(null, "2.0.0.0", true, X360ce));
			// No install helps here, so none is offered.
			Assert.AreEqual("Moderate, nothing to install: x360ce driver is chosen for a controller on the Options tab, but this version of Windows cannot run it. Choose another driver there.",
				Said(null, "2.0.0.0", false, X360ce));
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("With ViGEmBus alone x360ce’s own driver is recommended, unless ViGEmBus was chosen or Windows cannot run ours; an older own driver is updated; the rest is no issue")]
		public void A_driver_that_works_is_only_bettered()
		{
			StringAssert.StartsWith(Said(null, "2.0.0.0", true, Automatic), "Low, x360ce driver: This program now comes with its own driver for virtual controllers, which is recommended.");
			Assert.AreEqual(Nothing, Said(null, "2.0.0.0", true, ViGEmBus), "Whoever chose ViGEmBus is asked again and again to install the other driver.");
			Assert.AreEqual(Nothing, Said(null, "2.0.0.0", false, Automatic), "A driver this Windows cannot run is recommended.");
			Assert.AreEqual("Low, x360ce driver: x360ce driver 1.0.0.0 is installed, and version 2.0.0.0 comes with this program.", Said("1.0.0.0", null, true, Automatic));
			Assert.AreEqual(Nothing, Said("2.0.0.0", null, true, Automatic));
			Assert.AreEqual(Nothing, Said("3.0.0.0", null, true, Automatic));
			// An older ViGEmBus does its work, and changing it changes it for other programs too.
			Assert.AreEqual(Nothing, Said("2.0.0.0", "1.0.0.0", true, Automatic, ViGEmBus));
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("Only the drivers of controllers that a game on virtual emulation switches on count, or of all four while none is switched on")]
		public void Only_the_drivers_a_game_needs_count()
		{
			var options = new Options { VirtualDriver1 = X360ce, VirtualDriver2 = ViGEmBus };
			Func<EmulationType, MapToMask, UserGame> game = (type, mask) => new UserGame { EmulationType = (int)type, EnableMask = (int)mask };
			Func<UserGame[], string> choices = games => string.Join(", ", VirtualDeviceDriverIssue.ChoicesOf(games, options).OrderBy(x => x));
			Assert.AreEqual("ViGEmBus", choices(new[] { game(EmulationType.Virtual, MapToMask.Controller2) }));
			Assert.AreEqual("Automatic, ViGEmBus", choices(new[] { game(EmulationType.Virtual, MapToMask.Controller2), game(EmulationType.Virtual, MapToMask.Controller3) }));
			Assert.AreEqual("ViGEmBus", choices(new[] { game(EmulationType.Virtual, MapToMask.Controller2), game(EmulationType.Library, MapToMask.Controller1) }),
				"A game on library emulation needs no driver.");
			Assert.AreEqual("Automatic, X360ce, ViGEmBus", choices(new[] { game(EmulationType.Virtual, 0) }));
		}

		[TestMethod, TestCategory("diagnostics"), TestCategory("critical")]
		[Description("The button says whether it installs or updates, and is gone with its Administrator shield when nothing can be installed")]
		public void The_button_says_what_it_does()
		{
			var game = new UserGame { FileName = "needs-driver.exe", FileProductName = "Needs driver", EmulationType = (int)EmulationType.Virtual, EnableMask = (int)MapToMask.Controller1 };
			var choice = SettingsManager.Options.VirtualDriver1;
			SettingsManager.UserGames.Items.Add(game);
			try
			{
				SettingsManager.Options.VirtualDriver1 = X360ce;
				var issue = new VirtualDeviceDriverIssue();
				issue.SetTexts();
				Action<string, bool, string, bool> check = (installed, canRun, fixName, needsAdmin) =>
					VirtualPadFixtures.WithDrivers(Driver("x360ce driver", installed, canRun), Driver("ViGEmBus", null), () =>
					{
						issue.CheckTask();
						Assert.AreEqual(fixName, issue.FixName, (installed ?? "not installed") + ", can run: " + canRun);
						Assert.AreEqual(needsAdmin, issue.FixNeedsAdmin);
					});
				check(null, true, "Install", true);
				check("1.0.0.0", true, "Update", true);
				check(null, false, null, false);
				check("2.0.0.0", true, null, false);
			}
			finally
			{
				SettingsManager.UserGames.Items.Remove(game);
				SettingsManager.Options.VirtualDriver1 = choice;
			}
		}
	}
}
