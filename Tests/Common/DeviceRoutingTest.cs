// @under-test: App.v4/Common/DInput/DeviceRouting.cs, App.v4/Common/DInput/DInputHelper.cs
// @area: engine   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.DeviceRoutingFixtures;

namespace x360ce.Tests
{
	/// <summary>Which tabs each device reaches in the current game, and where its force feedback comes from.</summary>
	/// <remarks>
	/// The engine reads this once a pass and builds none of it: the interface works it out when a mapping,
	/// the settings a mapping points at, or the game changes. Only the current game's rows that are on a
	/// tab and switched on count, so another game's settings never drive a device, and a device on two
	/// tabs is routed to both.
	/// </remarks>
	[TestClass]
	public class DeviceRoutingTest
	{
		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("Only the current game's rows that are on a tab and switched on are routed")]
		public void Only_the_current_games_switched_on_rows_are_routed()
		{
			var device = Guid.NewGuid();
			var live = Row(device, MapTo.Controller1);
			var off = Row(device, MapTo.Controller2);
			off.IsEnabled = false;
			var otherGame = Row(device, MapTo.Controller3);
			otherGame.FileName = "other.exe";
			var unmapped = Row(device, MapTo.None);
			var removed = Row(device, MapTo.Disabled);
			var otherCase = Row(Guid.NewGuid(), MapTo.Controller4);
			otherCase.FileName = "ROUTED.EXE";

			var routing = DeviceRouting.Build(Game, new[] { live, off, otherGame, unmapped, removed, otherCase }, new PadSetting[0]);

			CollectionAssert.AreEqual(new[] { live, otherCase }, routing.Rows);
			CollectionAssert.AreEqual(new[] { live }, routing.PadRows[0]);
			Assert.AreEqual(0, routing.PadRows[1].Length, "A row switched off in its tab's list reaches its controller.");
			Assert.AreEqual(0, routing.PadRows[2].Length, "Another game's row reaches the current game's controller.");
			CollectionAssert.AreEqual(new[] { otherCase }, routing.PadRows[3],
				"The game's file name is not compared ignoring case, as the settings list compares it.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("Each controller numbers its devices by the game's rows in the settings list, ticked or not, as scripts name them")]
		public void Each_controller_numbers_its_devices_as_scripts_name_them()
		{
			var wheel = Row(Guid.NewGuid(), MapTo.Controller1);
			var unticked = Row(Guid.NewGuid(), MapTo.Controller1);
			unticked.IsEnabled = false;
			var otherGame = Row(Guid.NewGuid(), MapTo.Controller1);
			otherGame.FileName = "other.exe";
			var pedals = Row(Guid.NewGuid(), MapTo.Controller1);
			var pad = Row(Guid.NewGuid(), MapTo.Controller2);
			var settings = new[] { wheel, unticked, otherGame, pedals, pad };

			var numbers = DeviceRouting.GetDeviceNumbers(Game, settings);
			Assert.AreEqual(1, numbers[wheel]);
			Assert.AreEqual(2, numbers[unticked], "An unticked row did not keep its number, so unticking it would rename the devices after it.");
			Assert.AreEqual(3, numbers[pedals], "Another game's row was counted.");
			Assert.AreEqual(1, numbers[pad], "Controller 2 does not count its devices from 1.");
			Assert.IsFalse(numbers.ContainsKey(otherGame));

			var routing = DeviceRouting.Build(Game, settings, new PadSetting[0]);
			CollectionAssert.AreEqual(new[] { wheel, pedals, pad }, routing.Rows);
			CollectionAssert.AreEqual(new[] { 1, 3, 1 }, routing.RowNumbers, "The engine numbers the devices other than the controller tab does.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A device on two tabs is routed to both, and its force comes from each tab whose switch is on")]
		public void A_device_on_two_tabs_routes_to_both()
		{
			var device = Guid.NewGuid();
			var first = Force(true);
			var third = Force(true);

			var routing = DeviceRouting.Build(Game,
				new[] { Row(device, MapTo.Controller3, third), Row(device, MapTo.Controller1, first) },
				new[] { first, third });

			Assert.AreEqual(1, routing.PadRows[0].Length, "The device does not reach Controller 1.");
			Assert.AreEqual(1, routing.PadRows[2].Length, "The device does not reach Controller 3.");
			DeviceForce force;
			Assert.IsTrue(routing.TryGetForce(device, out force), "A mapped device has no force source.");
			CollectionAssert.AreEqual(new[] { 0, 2 }, force.ForcePads, "Both switches are on, so both tabs' force reaches the device.");
			Assert.AreSame(first, force.PadSetting, "The effects are not made with the lowest switched-on tab's settings.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A Raw Input row's force goes to its DirectInput twin, which the engine then reads and holds, since Raw Input sends nothing back")]
		public void A_raw_input_rows_force_goes_to_its_DirectInput_twin()
		{
			var path = @"\\?\HID#VID_046D&PID_C219#7&2c4ab5e4&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
			var raw = new UserDevice { InstanceGuid = Guid.NewGuid(), InputSourceType = (int)InputSourceType.RawInput, HidDevicePath = path, IsEnabled = true, IsOnline = true };
			// DirectInput reports the same path in lower case. Unticked on the Devices page, as a person does who reads the
			// controller through Raw Input only: it is still the way to that controller's motors.
			var twin = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDevicePath = path.ToLowerInvariant(), IsEnabled = false, IsOnline = true, CapFlags = (int)DeviceFlags.ForceFeedback };
			var other = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDevicePath = @"\\?\hid#vid_045e&pid_02ff", IsEnabled = true, IsOnline = true };
			var on = Force(true);
			var routing = DeviceRouting.Build(Game, new[] { Row(raw.InstanceGuid, MapTo.Controller2, on) }, new[] { on }, new[] { raw, twin, other });

			DeviceForce force;
			Assert.IsTrue(routing.TryGetForce(twin.InstanceGuid, out force), "The twin is given no force, so the motors are never driven.");
			CollectionAssert.AreEqual(new[] { 1 }, force.ForcePads, "The twin's force does not come from the Raw Input row's tab.");
			Assert.AreSame(on, force.PadSetting, "The twin's effects are not made with the Raw Input row's settings.");
			CollectionAssert.Contains(routing.MappedDevices, twin, "The twin is not read, so the engine never holds it or sends its force.");
			CollectionAssert.DoesNotContain(routing.MappedDevices, other, "A device that is not the twin is read.");
			Assert.AreSame(twin, routing.ForceDevice(raw), "The Raw Input row's force is not said to go through its twin.");
			Assert.AreSame(other, routing.ForceDevice(other), "A device that drives its own force is said to go through another.");
			Assert.AreEqual(0, routing.PadRows.Sum(x => x.Count(r => r.InstanceGuid == twin.InstanceGuid)), "The twin's input reaches a controller.");

			Assert.IsNull(routing.MappedStandsIn[Array.IndexOf(routing.MappedDevices, twin)],
				"The twin that takes the force is read only while Raw Input cannot see the controller, so its motors stop.");

			// With the tab's force off, nothing reaches the motors, so the twin is only a stand-in, read while Raw Input cannot see it.
			var off = Force(false);
			var quiet = DeviceRouting.Build(Game, new[] { Row(raw.InstanceGuid, MapTo.Controller2, off) }, new[] { off }, new[] { raw, twin });
			Assert.AreSame(raw, quiet.MappedStandsIn[Array.IndexOf(quiet.MappedDevices, twin)], "The twin is read and held with no force to send.");
			Assert.AreSame(raw, quiet.ForceDevice(raw));

			// The twin on a tab of its own: both tabs' force reaches the motors, and the twin is read once.
			twin.IsEnabled = true;
			var own = Force(true);
			var both = DeviceRouting.Build(Game, new[] { Row(twin.InstanceGuid, MapTo.Controller1, own), Row(raw.InstanceGuid, MapTo.Controller2, on) },
				new[] { own, on }, new[] { raw, twin });
			Assert.IsTrue(both.TryGetForce(twin.InstanceGuid, out force));
			CollectionAssert.AreEqual(new[] { 0, 1 }, force.ForcePads, "Force from the twin's own tab and the Raw Input row's tab is not merged.");
			Assert.AreSame(own, force.PadSetting, "The effects are not made with the lowest tab's settings.");
			Assert.AreEqual(1, both.MappedDevices.Count(x => x == twin), "The twin is read twice in a pass.");

			// The twin's own tab, lower, with its force off: its settings still shape the Raw Input row's force.
			var ownOff = Force(false);
			var lowerOff = DeviceRouting.Build(Game, new[] { Row(twin.InstanceGuid, MapTo.Controller1, ownOff), Row(raw.InstanceGuid, MapTo.Controller2, on) },
				new[] { ownOff, on }, new[] { raw, twin });
			Assert.IsTrue(lowerOff.TryGetForce(twin.InstanceGuid, out force));
			CollectionAssert.AreEqual(new[] { 1 }, force.ForcePads, "Force comes from a tab whose force feedback is off.");
			Assert.AreSame(ownOff, force.PadSetting, "The twin's lower tab does not shape the force, because its force feedback is off.");

			// A twin whose driver takes no force feedback, as an Xbox controller's DirectInput side: nothing would reach the
			// motors through it, so it is only a stand-in.
			twin.IsEnabled = false;
			twin.CapFlags = 0;
			var xbox = DeviceRouting.Build(Game, new[] { Row(raw.InstanceGuid, MapTo.Controller2, on) }, new[] { on }, new[] { raw, twin });
			Assert.AreSame(raw, xbox.MappedStandsIn[Array.IndexOf(xbox.MappedDevices, twin)], "A twin that takes no force feedback is held for it.");
			Assert.AreSame(raw, xbox.ForceDevice(raw));
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A Raw Input row reads its DirectInput twin in its place while Raw Input cannot see the controller, as HID Hide makes it")]
		public void A_raw_input_row_reads_its_DirectInput_twin_while_Raw_Input_cannot_see_it()
		{
			var path = @"\\?\HID#VID_045E&PID_02FF&IG_00#8&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
			var raw = new UserDevice { InstanceGuid = Guid.NewGuid(), InputSourceType = (int)InputSourceType.RawInput, HidDevicePath = path, IsEnabled = true, IsOnline = true };
			// The twin listed before HID Hide restarted the controller, offline, and the one listed after it.
			var gone = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDevicePath = path, IsEnabled = true, IsOnline = false };
			var twin = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDevicePath = path.ToLowerInvariant(), IsEnabled = true, IsOnline = true };
			var settings = Force(false);
			var routing = DeviceRouting.Build(Game, new[] { Row(raw.InstanceGuid, MapTo.Controller1, settings) }, new[] { settings }, new[] { raw, gone, twin });

			Assert.AreSame(twin, routing.RowStandIns[0], "The row has nothing to read once Raw Input loses the controller.");
			var at = Array.IndexOf(routing.MappedDevices, twin);
			Assert.IsTrue(at > Array.IndexOf(routing.MappedDevices, raw), "The twin is read before the pass finds the Raw Input device missing.");
			Assert.AreSame(raw, routing.MappedStandsIn[at], "The twin is read on its own account, so it is polled while Raw Input reads the controller.");
			CollectionAssert.DoesNotContain(routing.MappedDevices, gone, "An offline twin is read in place of the online one.");
			Assert.AreEqual(0, routing.PadRows.Sum(x => x.Count(r => r.InstanceGuid == twin.InstanceGuid)), "The twin's input reaches a controller of its own.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("Force comes from the tab whose switch is on, and from none when every switch is off; the settings stay with the lowest tab")]
		public void Force_comes_from_the_tab_whose_switch_is_on()
		{
			var device = Guid.NewGuid();
			var first = Force(false);
			var second = Force(true);
			DeviceForce force;
			DeviceRouting.Build(Game, new[] { Row(device, MapTo.Controller1, first), Row(device, MapTo.Controller2, second) }, new[] { first, second })
				.TryGetForce(device, out force);
			CollectionAssert.AreEqual(new[] { 1 }, force.ForcePads);
			Assert.AreSame(first, force.PadSetting, "Switching off the lowest tab's force feedback moved the device's settings to another tab.");
			Assert.AreEqual(0, force.SettingsPad, "The settings are said to come from another tab than the lowest.");

			var alsoOff = Force(false);
			DeviceRouting.Build(Game, new[] { Row(device, MapTo.Controller2, alsoOff), Row(device, MapTo.Controller1, first) }, new[] { first, alsoOff })
				.TryGetForce(device, out force);
			Assert.AreEqual(0, force.ForcePads.Length, "Force is taken from a tab whose switch is off.");
			Assert.AreSame(first, force.PadSetting, "With every switch off, the lowest tab's settings no longer decide the wheel's own centering.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A device mapped with force feedback in another game takes nothing from it in this one")]
		public void Another_games_row_gives_no_force()
		{
			var device = Guid.NewGuid();
			var ps = Force(true);
			var elsewhere = Row(device, MapTo.Controller1, ps);
			elsewhere.FileName = "other.exe";
			DeviceForce force;
			Assert.IsFalse(DeviceRouting.Build(Game, new[] { elsewhere }, new[] { ps }).TryGetForce(device, out force),
				"The device takes its force from a game that is not the current one.");
			Assert.IsFalse(DeviceRouting.Build(null, new[] { Row(device, MapTo.Controller1, ps) }, new[] { ps }).TryGetForce(device, out force),
				"With no game, a device is routed somewhere.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A tab switched off gives no force while a switched-on tab of the device has force feedback on")]
		public void A_tab_switched_off_is_not_a_force_source()
		{
			var device = Guid.NewGuid();
			var first = Force(true);
			var second = Force(true);
			var game = new UserGame { FileName = Game.FileName, FileProductName = Game.FileProductName, EnableMask = (int)MapToMask.Controller2 };

			var routing = DeviceRouting.Build(game,
				new[] { Row(device, MapTo.Controller1, first), Row(device, MapTo.Controller2, second) },
				new[] { first, second });

			DeviceForce force;
			Assert.IsTrue(routing.TryGetForce(device, out force), "A mapped device has no force source.");
			CollectionAssert.AreEqual(new[] { 1 }, force.ForcePads,
				"A tab switched off has no virtual controller for a game to speak through, and is still a force source.");
			Assert.AreSame(second, force.PadSetting, "The effects are made with the settings of a tab that is switched off.");
			Assert.AreEqual(1, routing.PadRows[0].Length, "A tab switched off no longer shows its device on its own page.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A switched-on tab with force feedback off is not overruled by a switched-off tab with it on")]
		public void A_switched_on_tab_with_force_off_is_not_overruled()
		{
			var device = Guid.NewGuid();
			var off = Force(false);
			var on = Force(true);
			var game = new UserGame { FileName = Game.FileName, FileProductName = Game.FileProductName, EnableMask = (int)MapToMask.Controller1 };

			var routing = DeviceRouting.Build(game,
				new[] { Row(device, MapTo.Controller1, off), Row(device, MapTo.Controller2, on) },
				new[] { off, on });

			DeviceForce force;
			Assert.IsTrue(routing.TryGetForce(device, out force), "A device on a switched-on tab has no settings to decide its own centering.");
			Assert.AreEqual(0, force.ForcePads.Length, "A tab switched off drives force the switched-on tab has turned off.");
			Assert.AreSame(off, force.PadSetting, "The effects are made with the settings of a tab that is switched off.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A device whose every tab with force feedback on is switched off has no force source")]
		public void Tabs_switched_off_give_no_force()
		{
			var device = Guid.NewGuid();
			var first = Force(true);
			var second = Force(true);
			var game = new UserGame { FileName = Game.FileName, FileProductName = Game.FileProductName, EnableMask = (int)MapToMask.Controller3 };

			var routing = DeviceRouting.Build(game,
				new[] { Row(device, MapTo.Controller1, first), Row(device, MapTo.Controller2, second) },
				new[] { first, second });

			DeviceForce force;
			Assert.IsFalse(routing.TryGetForce(device, out force),
				"A device on tabs that are all switched off still has a force source, so what it last played goes on.");
			Assert.AreEqual(1, routing.PadRows[0].Length, "A tab switched off no longer shows its device on its own page.");
			Assert.AreEqual(1, routing.PadRows[1].Length, "A tab switched off no longer shows its device on its own page.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("The engine's lookup hands nothing to the collector")]
		public void The_lookup_hands_nothing_to_the_collector()
		{
			var device = Guid.NewGuid();
			var missing = Guid.NewGuid();
			var ps = Force(true);
			var routing = DeviceRouting.Build(Game, new[] { Row(device, MapTo.Controller1, ps) }, new[] { ps });
			const int calls = 20000;
			DeviceForce force;
			var allocated = Allocations.FewestBytes(5, () =>
			{
				for (var i = 0; i < calls; i++)
				{
					routing.TryGetForce(device, out force);
					routing.TryGetForce(missing, out force);
				}
			});
			Assert.IsTrue(allocated < calls,
				"Looking up " + calls + " devices handed the collector " + allocated + " bytes; it runs for every device that can vibrate on every pass.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("The routing carries each routed row's device, settings, mappings and D-Pad, and every device the game's ticked rows map")]
		public void The_routing_carries_what_the_engine_looks_up()
		{
			var first = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var unticked = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var otherGame = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var ps = new PadSetting { DPad = "p2", ButtonA = "b1", PadSettingChecksum = Guid.NewGuid() };
			var buttonDPad = new PadSetting { DPad = "b3", PadSettingChecksum = Guid.NewGuid() };
			var live = Row(first.InstanceGuid, MapTo.Controller1, ps);
			var switchedOff = Row(unticked.InstanceGuid, MapTo.Controller2, ps);
			switchedOff.IsEnabled = false;
			var elsewhere = Row(otherGame.InstanceGuid, MapTo.Controller1, ps);
			elsewhere.FileName = "other.exe";
			var noDevice = Row(Guid.NewGuid(), MapTo.Controller3, buttonDPad);
			var noSettings = Row(first.InstanceGuid, MapTo.Controller4);

			var routing = DeviceRouting.Build(Game, new[] { live, switchedOff, elsewhere, noDevice, noSettings },
				new[] { ps, buttonDPad }, new[] { otherGame, unticked, first });

			CollectionAssert.AreEqual(new[] { first }, routing.MappedDevices,
				"The engine reads other devices than the game's ticked rows map, or not in the order of the devices list.");
			CollectionAssert.AreEqual(new[] { live, noDevice, noSettings }, routing.Rows);
			CollectionAssert.AreEqual(new[] { first, null, first }, routing.RowDevices, "A row reads another device than its own.");
			Assert.AreSame(ps.Maps, routing.RowMaps[0], "A row converts with other mappings than its settings hold.");
			Assert.AreSame(buttonDPad.Maps, routing.RowMaps[1], "A row converts with other mappings than the settings it points at.");
			Assert.IsNull(routing.RowMaps[2], "A row whose settings are not stored has mappings.");
			CollectionAssert.AreEqual(new[] { 2, 0, 0 }, routing.RowDPads,
				"The D-Pad is read from another POV than the settings name, or a button is read as a POV.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A device whose rows of the game are all unticked is not read, not forced and passed no force, beside a ticked device on the same tab")]
		public void An_unticked_device_takes_part_in_nothing()
		{
			var unticked = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDeviceId = "HID\\VID_045E&PID_028E&IG_00\\1" };
			var ticked = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDeviceId = "HID\\VID_045E&PID_028E&IG_00\\2" };
			// Both pass the tab's force on to the place their own device holds, and the unticked row comes first.
			var own = PassThrough(0);
			own.ForceEnable = "1";
			var off = Row(unticked.InstanceGuid, MapTo.Controller1, own);
			off.IsEnabled = false;
			var on = Row(ticked.InstanceGuid, MapTo.Controller1, own);

			var routing = DeviceRouting.Build(Game, new[] { off, on }, new[] { own }, new[] { unticked, ticked });

			CollectionAssert.AreEqual(new[] { ticked }, routing.MappedDevices, "An unticked device is read, and held, on every pass.");
			Assert.AreEqual(1, routing.PadPassThrough[0].Length, "An unticked row is asked where the tab's force is passed on to.");
			Assert.AreSame(ticked, routing.PadPassThrough[0][0].Device, "The tab's force is passed on to an unticked device.");
			var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { unticked.HidDeviceId, 1 }, { ticked.HidDeviceId, 3 } };
			PadSetting answered;
			Assert.AreEqual(3, routing.PassThroughPlace(0, places, out answered), "The game's rumble is passed on to the unticked device's place.");
			DeviceForce force;
			Assert.IsFalse(routing.TryGetForce(unticked.InstanceGuid, out force), "An unticked device is sent force feedback.");
			Assert.IsTrue(routing.TryGetForce(ticked.InstanceGuid, out force), "The ticked device beside it is sent no force feedback.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("critical")]
		[Description("A device unticked on the Devices page takes part in nothing, as an unticked row does, beside a ticked device on the same tab")]
		public void A_device_unticked_on_the_Devices_page_takes_part_in_nothing()
		{
			var disabled = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDeviceId = "HID\\VID_045E&PID_028E&IG_00\\1", IsEnabled = false };
			var enabled = new UserDevice { InstanceGuid = Guid.NewGuid(), HidDeviceId = "HID\\VID_045E&PID_028E&IG_00\\2" };
			var own = PassThrough(0);
			own.ForceEnable = "1";
			// Both rows are ticked; the first device is switched off on the Devices page.
			var off = Row(disabled.InstanceGuid, MapTo.Controller1, own);
			var on = Row(enabled.InstanceGuid, MapTo.Controller1, own);

			var routing = DeviceRouting.Build(Game, new[] { off, on }, new[] { own }, new[] { disabled, enabled });

			CollectionAssert.AreEqual(new[] { enabled }, routing.MappedDevices, "A device switched off on the Devices page is read, and held, on every pass.");
			CollectionAssert.AreEqual(new[] { on }, routing.Rows, "A device switched off on the Devices page reaches its controller.");
			Assert.AreEqual(1, routing.PadPassThrough[0].Length, "A device switched off on the Devices page is asked where the tab's force is passed on to.");
			Assert.AreSame(enabled, routing.PadPassThrough[0][0].Device, "The tab's force is passed on to a device switched off on the Devices page.");
			DeviceForce force;
			Assert.IsFalse(routing.TryGetForce(disabled.InstanceGuid, out force), "A device switched off on the Devices page is sent force feedback.");
			Assert.IsTrue(routing.TryGetForce(enabled.InstanceGuid, out force), "The device beside it is sent no force feedback.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("Converting a row, and passing over a mapped device that is not connected, hand nothing to the collector")]
		public void The_lookups_hand_nothing_to_the_collector()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid(), JoState = new JoystickState(), SourceState = new SourceState(new JoystickState()) };
			ud.IsOnline = true;
			var offline = new UserDevice { InstanceGuid = Guid.NewGuid() };
			var ps = new PadSetting { ButtonA = "b1", LeftThumbAxisX = "a1", LeftTrigger = "x5", DPad = "p1", PadSettingChecksum = Guid.NewGuid() };
			var converting = DeviceRouting.Build(Game, new[] { Row(ud.InstanceGuid, MapTo.Controller1, ps) }, new[] { ps }, new[] { ud });
			var passingOver = DeviceRouting.Build(Game, new[] { Row(offline.InstanceGuid, MapTo.Controller2, ps) }, new[] { ps }, new[] { offline });
			var helper = new DInputHelper();
			var xi = EngineSteps.UpdateXiStates(helper);
			var di = EngineSteps.UpdateDiStates(helper);
			xi(converting);
			di(null, Game, IntPtr.Zero, passingOver);
			const int passes = 20000;
			var converted = Allocations.FewestBytes(5, () =>
			{
				for (var i = 0; i < passes; i++)
					xi(converting);
			});
			var passedOver = Allocations.FewestBytes(5, () =>
			{
				for (var i = 0; i < passes; i++)
					di(null, Game, IntPtr.Zero, passingOver);
			});
			Console.WriteLine("Bytes per pass: converting a row " + converted / (double)passes + ", passing over a device " + passedOver / (double)passes);
			Assert.IsTrue(converted < passes,
				passes + " conversions of one row handed the collector " + converted + " bytes; a row's device, mappings and D-Pad come from the routing, so converting it makes nothing.");
			Assert.IsTrue(passedOver < passes,
				passes + " passes over a mapped device handed the collector " + passedOver + " bytes; the devices a pass reads come from the routing, so passing over them copies nothing.");
		}
	}
}
