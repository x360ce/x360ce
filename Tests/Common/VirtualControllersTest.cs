// @under-test: App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/VirtualPads/VirtualDrivers.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.StandInXInputFixtures;

namespace x360ce.Tests
{
	/// <summary>The engine’s whole step for virtual controllers, pass by pass: it makes each tab’s controller, feeds it and takes it away as the settings say.</summary>
	/// <remarks>Windows’ XInput and both drivers are stand-ins, and every controller made is put in the lowest free place.</remarks>
	[TestClass]
	public class VirtualControllersTest
	{
		/// <summary>An engine, both drivers and a game that uses virtual emulation on the tabs given, with the options as installed. Puts everything back after.</summary>
		internal static void WithEngine(MapToMask tabs, FakeDriver x360ce, FakeDriver viGEmBus, Action<DInputHelper, UserGame> action)
		{
			var o = SettingsManager.Options;
			var testEnabled = o.TestEnabled;
			var xinputEnabled = o.XInputEnabled;
			var choices = Enumerable.Range(0, 4).Select(o.GetVirtualDriver).ToArray();
			o.TestEnabled = false;
			o.XInputEnabled = true;
			o.VirtualDriver1 = o.VirtualDriver2 = o.VirtualDriver3 = o.VirtualDriver4 = VirtualDriverChoice.Automatic;
			try
			{
				var game = new UserGame { FileName = "virtual.exe", EmulationType = (int)EmulationType.Virtual, EnableMask = (int)tabs };
				WithStandInXInput(() => VirtualPadFixtures.WithDrivers(x360ce, viGEmBus, () =>
				{
					var helper = new DInputHelper();
					try
					{
						action(helper, game);
					}
					finally
					{
						helper.Dispose();
					}
				}));
			}
			finally
			{
				o.TestEnabled = testEnabled;
				o.XInputEnabled = xinputEnabled;
				o.VirtualDriver1 = choices[0];
				o.VirtualDriver2 = choices[1];
				o.VirtualDriver3 = choices[2];
				o.VirtualDriver4 = choices[3];
			}
		}

		const MapToMask AllTabs = MapToMask.Controller1 | MapToMask.Controller2 | MapToMask.Controller3 | MapToMask.Controller4;

		static FakeDriver NotInstalled { get { return new FakeDriver { Installed = null }; } }

		/// <summary>Makes passes until this holds.</summary>
		internal static void PassUntil(DInputHelper helper, UserGame game, Func<bool> holds, string what)
		{
			Ui.WaitFor(() =>
			{
				helper.UpdateVirtualDevices(game);
				return holds() ? what : null;
			}, TimeSpan.FromSeconds(20), what);
		}

		/// <summary>Whether each of these tabs, counted from 1, has a controller that was sent a state, and no other tab has one.</summary>
		static bool Fed(DInputHelper helper, params int[] tabs)
		{
			return Enumerable.Range(1, 4).All(tab =>
			{
				var pad = (FakePad)helper.Pads[tab - 1];
				return tabs.Contains(tab) ? pad != null && pad.Sends > 0 : pad == null;
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Each tab’s controller is made by the driver chosen for it, in the tab’s own place, and is sent that tab’s state")]
		public void Each_tab_gets_its_own_controller_from_its_own_driver()
		{
			// Both drivers put a controller in the lowest free place, so each tab finds its own only when the one before it is there.
			var ours = LowestFree();
			var viGEmBus = LowestFree();
			WithEngine(AllTabs, ours, viGEmBus, (helper, game) =>
			{
				SettingsManager.Options.VirtualDriver2 = VirtualDriverChoice.ViGEmBus;
				SettingsManager.Options.VirtualDriver3 = VirtualDriverChoice.X360ce;
				for (var i = 0; i < 4; i++)
					helper.CombinedXiStates[i].Gamepad.LeftThumbX = (short)(1000 * (i + 1));
				PassUntil(helper, game, () => Fed(helper, 1, 2, 3, 4), "a controller for each tab");
				CollectionAssert.AreEqual(new[] { 1, 3, 4 }, ours.Asked, "x360ce’s own driver did not make the controllers of the tabs that leave the choice to the program or name it.");
				CollectionAssert.AreEqual(new[] { 2 }, viGEmBus.Asked, "ViGEmBus did not make the one controller it was chosen for.");
				for (var i = 0; i < 4; i++)
				{
					var pad = (FakePad)helper.Pads[i];
					Assert.AreEqual(i + 1, pad.Number, "Controller " + (i + 1) + " has another tab’s controller.");
					Assert.AreEqual(i, pad.Place, "Controller " + (i + 1) + "’s controller is not in its own place.");
					Assert.AreEqual(1000 * (i + 1), pad.Last.LeftThumbX, "Controller " + (i + 1) + "’s controller was sent another tab’s state.");
				}
			});
			Assert.IsTrue(ours.Made.Concat(viGEmBus.Made).All(x => x.IsDisposed), "A controller is left after the engine ended.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Another driver chosen for a tab takes over at once: the old controller goes, the new driver makes one, and the other tabs keep theirs")]
		public void Another_driver_takes_over_one_tab()
		{
			var ours = LowestFree();
			var viGEmBus = LowestFree();
			WithEngine(MapToMask.Controller1 | MapToMask.Controller2, ours, viGEmBus, (helper, game) =>
			{
				PassUntil(helper, game, () => Fed(helper, 1, 2), "two controllers of x360ce’s own driver");
				SettingsManager.Options.VirtualDriver1 = VirtualDriverChoice.ViGEmBus;
				helper.UpdateVirtualDevices(game);
				Assert.IsTrue(ours.Own[0].IsDisposed, "Controller 1 still has the controller of the driver used before.");
				PassUntil(helper, game, () => Fed(helper, 1, 2), "a controller of ViGEmBus for Controller 1");
				Assert.AreSame(viGEmBus.Own.Single(), helper.Pads[0], "Controller 1’s new controller is not one of ViGEmBus.");
				Assert.AreEqual(0, viGEmBus.Own[0].Place, "Controller 1’s new controller is not in its own place.");
				Assert.AreSame(ours.Own[1], helper.Pads[1], "Controller 2 was given another controller, though nothing was changed for it.");
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A tab switched off loses its own controller and no other, and has one again once it is switched back on")]
		public void A_tab_switched_off_loses_only_its_own_controller()
		{
			var driver = LowestFree();
			WithEngine(MapToMask.Controller1 | MapToMask.Controller2, driver, NotInstalled, (helper, game) =>
			{
				PassUntil(helper, game, () => Fed(helper, 1, 2), "two controllers");
				game.EnableMask = (int)MapToMask.Controller2;
				helper.UpdateVirtualDevices(game);
				Assert.IsTrue(driver.Own[0].IsDisposed, "A tab that is switched off keeps its controller.");
				Assert.AreSame(driver.Own[1], helper.Pads[1], "Switching Controller 1 off took Controller 2’s controller.");
				Assert.IsTrue(driver.Own[1].IsAttached, "Switching Controller 1 off took Controller 2’s controller.");
				game.EnableMask = (int)(MapToMask.Controller1 | MapToMask.Controller2);
				PassUntil(helper, game, () => Fed(helper, 1, 2), "Controller 1’s controller after it was switched back on");
				CollectionAssert.AreEqual(new[] { 1, 2, 1 }, driver.Asked, "More was made than Controller 1’s new controller.");
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The master switch, another kind of emulation and no game at all each take every controller away, and none is made meanwhile")]
		public void Leaving_virtual_emulation_takes_every_controller_away()
		{
			var driver = LowestFree();
			WithEngine(MapToMask.Controller1 | MapToMask.Controller2, driver, NotInstalled, (helper, game) =>
			{
				foreach (var way in new[] { "the master switch", "another kind of emulation", "no game" })
				{
					PassUntil(helper, game, () => Fed(helper, 1, 2), "two controllers before " + way);
					var made = driver.Made.Count;
					SettingsManager.Options.XInputEnabled = way != "the master switch";
					game.EmulationType = (int)(way == "another kind of emulation" ? EmulationType.Library : EmulationType.Virtual);
					for (var pass = 0; pass < 3; pass++)
						helper.UpdateVirtualDevices(way == "no game" ? null : game);
					Assert.IsTrue(driver.Made.All(x => x.IsDisposed) && Fed(helper), "A controller is left after " + way + ".");
					Assert.AreEqual(made, driver.Made.Count, "A controller was made after " + way + ".");
					Assert.IsFalse(helper.virtualModeActive);
					SettingsManager.Options.XInputEnabled = true;
					game.EmulationType = (int)EmulationType.Virtual;
				}
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Leaving virtual emulation while a controller is being made lets that finish, and then takes the controller away")]
		public void A_plug_under_way_finishes_before_its_controller_goes()
		{
			var driver = LowestFree();
			using (var begun = new ManualResetEventSlim())
			using (var go = new ManualResetEventSlim())
			{
				var appear = driver.Plugged;
				driver.Plugged = pad =>
				{
					begun.Set();
					go.Wait(TimeSpan.FromSeconds(20));
					appear(pad);
				};
				WithEngine(MapToMask.Controller1, driver, NotInstalled, (helper, game) =>
				{
					helper.UpdateVirtualDevices(game);
					Assert.IsTrue(begun.Wait(TimeSpan.FromSeconds(20)), "No controller was asked for.");
					helper.UpdateVirtualDevices(null);
					Assert.IsTrue(helper.virtualModeActive, "Virtual emulation was left in the middle of a plug, whose controller would stay.");
					go.Set();
					PassUntil(helper, null, () => !helper.virtualModeActive, "virtual emulation left once the plug had finished");
					Assert.AreEqual(1, driver.Made.Count);
					Assert.IsTrue(driver.Made[0].IsDisposed && helper.Pads[0] == null, "The controller made meanwhile is left.");
				});
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Without a driver a tab says that one is missing, nothing is counted as a driver’s failure, and the controller is made once a driver is there")]
		public void Without_a_driver_nothing_is_held_against_one()
		{
			var driver = LowestFree();
			driver.Installed = null;
			WithEngine(MapToMask.Controller1, driver, NotInstalled, (helper, game) =>
			{
				PassUntil(helper, game, () => helper.VirtualErrors[0] == VirtualError.Missing, "the answer that no driver is installed");
				Assert.AreEqual(0, driver.Asked.Count, "A driver that is not installed was asked for a controller.");
				Assert.AreEqual(0, helper.PlugFailures[0], "A missing driver is counted as one that fails.");
				Assert.IsNull(helper.DriverAnswers[0], "A missing driver is quoted.");
				// Installed while the game runs.
				driver.Installed = driver.SuppliedVersion;
				PassUntil(helper, game, () => Fed(helper, 1), "a controller once the driver was installed");
				Assert.AreEqual(VirtualError.None, helper.VirtualErrors[0], "The tab still says that the driver is missing.");
			});
		}
	}
}
