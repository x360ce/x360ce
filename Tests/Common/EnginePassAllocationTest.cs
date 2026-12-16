// @under-test: App.v4/Common/DInput/DInputHelper.cs, App.v4/Common/DInput/DInputHelper.Step1.UpdateDevices.cs, App.v4/Common/DInput/DInputHelper.Step2.UpdateDiStates.cs, App.v4/Common/DInput/DInputHelper.Step3.UpdateXiStates.cs, App.v4/Common/DInput/DInputHelper.Step4.CombineXiStates.cs, App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/Common/DInput/DInputHelper.Step6.RetrieveXiStates.cs, App.v4/Common/DInput/DInputHelper.XInputLibrarry.cs, App.v4/Common/DInput/DeviceRouting.cs, App.v4/Common/DInput/XInputPlaces.cs, Engine/JocysCom/Common/HiResTimer.cs, Engine/Input/Processors/RawInputHub.cs
// @area: engine   @layer: unit
using JocysCom.ClassLibrary;
using JocysCom.ClassLibrary.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>A whole turn of the engine's loop, the pass and the wait after it, hands the collector nothing.</summary>
	/// <remarks>
	/// At a thousand passes a second, a pass that makes a kilobyte hands the collector a megabyte a second, and every
	/// collection stops the engine with every other managed thread. Everything a pass uses is reserved up front: the
	/// routing carries the rows, their devices, mappings and D-Pads, and each device reads into its own states. The
	/// wait is the loop's own pacer, with its wake handle set, so it goes through the same wait call and returns at once.
	///
	/// The games here use no emulation, so the pass never reaches a driver, apart from one in virtual mode: there one
	/// stand-in controller is fed and rumbles while another is plugged in, which stops the rest at Step 5's plug gate.
	/// What the real controllers cost is measured by RealVirtualPadTest, and the guide button by GuideButtonTest.
	/// </remarks>
	[TestClass]
	public class EnginePassAllocationTest
	{
		/// <summary>Turns in each measured window. The smallest of <see cref="Windows"/> windows is the turn's own count.</summary>
		const int Passes = 20000;
		const int Windows = 5;

		/// <summary>Stands in for the window's handlers, so an event raised on a pass makes its arguments here as it does in the program.</summary>
		static readonly EventHandler<DInputEventArgs> Nothing = (sender, e) => { };

		UserGame _oldGame;
		Func<DeviceInfo[]> _oldReadMachine;
		bool _oldGetXInputStates;
		bool _oldXInputEnabled;
		readonly List<UserSetting> _rows = new List<UserSetting>();
		readonly List<PadSetting> _settings = new List<PadSetting>();
		readonly List<UserDevice> _devices = new List<UserDevice>();
		DInputHelper _helper;
		EngineSteps.Pass _pass;
		ManualResetEvent _wake;
		HiResPacer _pacer;

		/// <summary>Run before each turn, as another thread works beside the engine, or null.</summary>
		Action _beside;

		internal static readonly UserGame Game = new UserGame
		{
			FileName = "pass-allocation.exe",
			FileProductName = "Pass allocation",
			EmulationType = (int)EmulationType.None,
			EnableMask = (int)(MapToMask.Controller1 | MapToMask.Controller2 | MapToMask.Controller3 | MapToMask.Controller4),
		};

		/// <summary>Settings a person would have: buttons, sticks, triggers and a D-Pad.</summary>
		internal static PadSetting Typical()
		{
			return new PadSetting
			{
				ButtonA = "b1", ButtonB = "b2", ButtonX = "b3", ButtonY = "b4",
				LeftShoulder = "b5", RightShoulder = "b6", ButtonBack = "b7", ButtonStart = "b8",
				LeftThumbAxisX = "a1", LeftThumbAxisY = "a-2", RightThumbAxisX = "a3", RightThumbAxisY = "a-4",
				LeftTrigger = "x5", RightTrigger = "x-5", DPad = "p1",
				PadSettingChecksum = Guid.NewGuid(),
			};
		}

		[TestInitialize]
		public void Setup()
		{
			if (Global.DHelper == null)
				Global.InitDHelperHelper();
			_oldGame = SettingsManager.CurrentGame;
			_oldReadMachine = XInputPlaces.ReadMachine;
			_oldGetXInputStates = SettingsManager.Options.GetXInputStates;
			_oldXInputEnabled = SettingsManager.Options.XInputEnabled;
			XInputPlaces.ReadMachine = () => new DeviceInfo[0];
			// The window is not there to say whether it shows the XInput states, so the pass is told it does not.
			SettingsManager.Options.GetXInputStates = false;
			XInputPlaces.Invalidate();
			XInputPlaces.ReadIfStale();
			DeviceRouting.Watch();
			_helper = new DInputHelper { UpdateDevicesEnabled = false };
			// The window's subscriptions.
			_helper.DevicesUpdated += Nothing;
			_helper.StatesRetrieved += Nothing;
			_helper.XInputReloaded += Nothing;
			_pass = EngineSteps.RefreshAll(_helper);
			// Set, so every wait ends at once, as a wait does when the loop is asked to stop.
			_wake = new ManualResetEvent(true);
			_pacer = new HiResPacer(_wake);
		}

		[TestCleanup]
		public void Restore()
		{
			SettingsManager.UpdateCurrentGame(_oldGame);
			foreach (var row in _rows)
				SettingsManager.UserSettings.Items.Remove(row);
			foreach (var ps in _settings)
				SettingsManager.PadSettings.Items.Remove(ps);
			foreach (var device in _devices)
				SettingsManager.UserDevices.Items.Remove(device);
			SettingsManager.Options.GetXInputStates = _oldGetXInputStates;
			SettingsManager.Options.XInputEnabled = _oldXInputEnabled;
			XInputPlaces.ReadMachine = _oldReadMachine;
			// No hub thread runs, so this lets go of the devices a test gave the hub.
			_helper.RawInput.Stop();
			_pacer.Dispose();
			_wake.Dispose();
		}

		/// <summary>The test controller, listed.</summary>
		UserDevice Device()
		{
			var ud = TestControllerDevice.NewUserDevice();
			ud.IsOnline = true;
			ud.HidDeviceId = "HID\\VID_045E&PID_028E&IG_00\\pass-allocation";
			_devices.Add(ud);
			SettingsManager.UserDevices.Items.Add(ud);
			return ud;
		}

		PadSetting Stored(PadSetting ps)
		{
			_settings.Add(ps);
			SettingsManager.PadSettings.Items.Add(ps);
			return ps;
		}

		void Map(UserDevice ud, MapTo controller, PadSetting ps)
		{
			var row = new UserSetting { InstanceGuid = ud.InstanceGuid, FileName = Game.FileName, MapTo = (int)controller, IsEnabled = true, PadSettingChecksum = ps.PadSettingChecksum };
			_rows.Add(row);
			SettingsManager.UserSettings.Items.Add(row);
		}

		/// <summary>One turn of the engine's loop: the pass, then the wait until the next one is due.</summary>
		void Turn()
		{
			if (_beside != null)
				_beside();
			_pass(null, IntPtr.Zero);
			_pacer.WaitMicroseconds((int)_helper.Frequency);
		}

		/// <param name="before">What the scenario measured when the pass made objects, or null when it was not measured.</param>
		void AssertNothingPerPass(string scenario, string before)
		{
			for (var i = 0; i < 100; i++)
				Turn();
			var allocated = Allocations.FewestBytes(Windows, () =>
			{
				for (var i = 0; i < Passes; i++)
					Turn();
			});
			Console.WriteLine(scenario + ": " + allocated / (double)Passes + " bytes a pass.");
			Assert.IsTrue(allocated < Passes, scenario + ": " + Passes + " passes handed the collector " + allocated
				+ " bytes, " + allocated / (double)Passes + " a pass"
				+ (before == null ? "." : "; this scenario measured " + before + " when the pass made objects."));
		}

		/// <summary>The rows were routed and the controller read, so the passes measured did that work.</summary>
		static void AssertMeasured(UserDevice ud, int rows)
		{
			Assert.AreEqual(rows, DeviceRouting.Current.Rows.Length, "The rows were not routed, so converting them was not measured.");
			Assert.IsNotNull(ud.SourceState, "The test controller was not read, so reading it was not measured.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass with no game hands the collector nothing")]
		public void No_game()
		{
			SettingsManager.UpdateCurrentGame(null);
			AssertNothingPerPass("No game", "40 bytes with the window subscribed");
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass for a game with nothing mapped hands the collector nothing")]
		public void A_game_with_nothing_mapped()
		{
			SettingsManager.UpdateCurrentGame(Game);
			AssertNothingPerPass("A game with nothing mapped", "979 bytes");
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass with one controller on one tab hands the collector nothing")]
		public void One_controller_on_one_tab()
		{
			var ud = Device();
			Map(ud, MapTo.Controller1, Stored(Typical()));
			SettingsManager.UpdateCurrentGame(Game);
			AssertNothingPerPass("One controller on one tab", "6,130 bytes with the test controller");
			AssertMeasured(ud, 1);
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass with one controller on two tabs hands the collector nothing")]
		public void One_controller_on_two_tabs()
		{
			var ud = Device();
			var ps = Stored(Typical());
			Map(ud, MapTo.Controller1, ps);
			Map(ud, MapTo.Controller2, ps);
			SettingsManager.UpdateCurrentGame(Game);
			AssertNothingPerPass("One controller on two tabs", "7,197 bytes with the test controller");
			AssertMeasured(ud, 2);
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass that passes force on to the place a controller holds hands the collector nothing")]
		public void Pass_through_on()
		{
			var ud = Device();
			var ps = Typical();
			ps.ForcePassThrough = "1";
			ps.ForcePassThroughIndex = "0";
			Map(ud, MapTo.Controller1, Stored(ps));
			SettingsManager.UpdateCurrentGame(Game);
			Assert.IsTrue(DeviceRouting.Current.PassesForceThrough, "Pass-through is not routed, so it would not be measured.");
			AssertNothingPerPass("Pass-through on", "6,130 bytes with the test controller");
			AssertMeasured(ud, 1);
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass in an install with a thousand stored settings hands the collector nothing")]
		public void A_used_install()
		{
			for (var i = 0; i < 1000; i++)
				Stored(new PadSetting { PadSettingChecksum = Guid.NewGuid() });
			for (var i = 0; i < 300; i++)
			{
				var other = new UserSetting { InstanceGuid = Guid.NewGuid(), FileName = "other" + (i % 30) + ".exe", MapTo = 1 + i % 4, IsEnabled = true };
				_rows.Add(other);
				SettingsManager.UserSettings.Items.Add(other);
			}
			for (var i = 0; i < 30; i++)
			{
				var listed = new UserDevice { InstanceGuid = Guid.NewGuid() };
				_devices.Add(listed);
				SettingsManager.UserDevices.Items.Add(listed);
			}
			var ud = Device();
			Map(ud, MapTo.Controller1, Stored(Typical()));
			SettingsManager.UpdateCurrentGame(Game);
			AssertNothingPerPass("A used install", "17,043 bytes with the test controller");
			AssertMeasured(ud, 1);
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass with a row driven by a formula hands the collector nothing")]
		public void A_formula_row()
		{
			var ud = Device();
			var ps = Typical();
			ps.RightTrigger = "=a5*2";
			Map(ud, MapTo.Controller1, Stored(ps));
			SettingsManager.UpdateCurrentGame(Game);
			Assert.IsTrue(DeviceRouting.Current.RowMaps[0].Exists(x => x.Expression != null),
				"The formula did not compile, so working it out would not be measured.");
			AssertNothingPerPass("A formula row", null);
			AssertMeasured(ud, 1);
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass while the device list is being read hands the collector nothing")]
		public void While_the_device_list_is_read()
		{
			var ud = Device();
			Map(ud, MapTo.Controller1, Stored(Typical()));
			SettingsManager.UpdateCurrentGame(Game);
			// A list is wanted and a worker is reading it: the state of every pass until the read comes back.
			EngineSteps.DeviceListReadUnderWay(_helper);
			AssertNothingPerPass("While the device list is read", "32 bytes");
			AssertMeasured(ud, 1);
		}

		/// <summary>A Raw Input controller, listed as the device list lists one.</summary>
		UserDevice RawInputRow(Guid instanceGuid)
		{
			var ud = new UserDevice { InstanceGuid = instanceGuid, InputSourceType = (int)InputSourceType.RawInput, IsOnline = true };
			_devices.Add(ud);
			SettingsManager.UserDevices.Items.Add(ud);
			return ud;
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass with two Raw Input controllers, one the hub reads as its reports arrive and one it does not have, hands the collector nothing")]
		public void Raw_Input_controllers()
		{
			var fixture = RawInputFixtures.G27;
			var wheel = fixture.Device(0, @"\\?\HID#VID_046D&PID_C29B#pass-allocation#{4d1e55b2-f16f-11cf-88cb-001111000030}", null, 0x04);
			// No hub thread runs: the test stands in for it, beside the passes.
			var entry = _helper.RawInput.Add(wheel);
			_helper.RawInput.SetLayout(wheel.InstanceGuid, RawInputLayout.FromTwin(wheel.Controls, fixture.Objects));
			entry.ApplyLayout();
			var read = RawInputRow(wheel.InstanceGuid);
			var missing = RawInputRow(Guid.NewGuid());
			Map(read, MapTo.Controller1, Stored(Typical()));
			Map(missing, MapTo.Controller2, Stored(Typical()));
			SettingsManager.UpdateCurrentGame(Game);
			// A report before every other pass, so passes find a new state and the same one in turn.
			var left = RawInputTest.RawInput(fixture.Samples.Single(x => x.Shows == "Wheel axis 1:30 = 0").Bytes());
			var pressed = RawInputTest.RawInput(fixture.Samples.Single(x => x.Shows == "Button 6 9:07 pressed").Bytes());
			var turn = 0;
			_beside = () =>
			{
				if ((turn & 1) == 0)
					_helper.RawInput.ReadInput((turn & 2) == 0 ? left : pressed);
				turn++;
			};
			AssertNothingPerPass("Raw Input controllers", null);
			AssertMeasured(read, 2);
			Assert.IsTrue(entry.ReportCount > Passes, "The hub's reports did not arrive beside the passes, so reading new states was not measured.");
			Assert.IsFalse(read.RawInputMissing, "The wheel the hub reads is taken for missing.");
			Assert.IsTrue(missing.RawInputMissing, "The controller the hub does not have was read, so passing over it was not measured.");
			Assert.IsNotNull(missing.SourceState, "The controller the hub does not have was not put at rest.");
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("A pass with a mapped Raw Input keyboard and mouse the hub reads as their reports arrive, with the option on, hands the collector nothing")]
		public void Raw_Input_keyboard_and_mouse()
		{
			var keyboardDevice = RawInputKeyMouse.FromPath(@"\\?\HID#VID_046D&PID_C31C&MI_00#pass-allocation#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}", true, new IntPtr(0x1001));
			var mouseDevice = RawInputKeyMouse.FromPath(@"\\?\HID#VID_046D&PID_C077#pass-allocation#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", false, new IntPtr(0x2002));
			// No hub thread runs: the test stands in for it, beside the passes.
			var keyboardEntry = _helper.RawInput.Add(keyboardDevice);
			var mouseEntry = _helper.RawInput.Add(mouseDevice);
			var keyboard = RawInputRow(keyboardDevice.InstanceGuid);
			keyboard.CapType = (int)SharpDX.DirectInput.DeviceType.Keyboard;
			var mouse = RawInputRow(mouseDevice.InstanceGuid);
			mouse.CapType = (int)SharpDX.DirectInput.DeviceType.Mouse;
			mouse.DiRelativeAxisMask = 7;
			Map(keyboard, MapTo.Controller1, Stored(Typical()));
			Map(mouse, MapTo.Controller2, Stored(Typical()));
			SettingsManager.UpdateCurrentGame(Game);
			var options = SettingsManager.Options;
			var wasOn = options.RawInputKeyboardMouse;
			options.RawInputKeyboardMouse = true;
			// The device list is not read here: the option is taken as the last read took it.
			typeof(DInputHelper).GetField("_keyMouseListed", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_helper, true);
			var reports = new[]
			{
				RawInputKeyMouseTest.KeyReport(0x1001, 0x1E, 0, 0x41),
				RawInputKeyMouseTest.KeyReport(0x1001, 0x1E, 1, 0x41),
				RawInputKeyMouseTest.MouseReport(0x2002, 0, 0x0001, 0, 3, -2),
				RawInputKeyMouseTest.MouseReport(0x2002, 0, 0x0002, 0, -3, 2),
			};
			var turn = 0;
			_beside = () => _helper.RawInput.ReadInput(reports[turn++ & 3]);
			try
			{
				AssertNothingPerPass("Raw Input keyboard and mouse", null);
				AssertMeasured(keyboard, 2);
			}
			finally
			{
				options.RawInputKeyboardMouse = wasOn;
			}
			Assert.IsTrue(keyboardEntry.ReportCount > Passes && mouseEntry.ReportCount > Passes, "The hub's reports did not arrive beside the passes.");
			Assert.IsFalse(keyboard.RawInputMissing || mouse.RawInputMissing, "A keyboard or mouse the hub reads is taken for missing.");
		}

		static T HelperField<T>(DInputHelper helper, string name)
		{
			return (T)typeof(DInputHelper).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(helper);
		}

		[TestMethod, TestCategory("engine"), TestCategory("performance")]
		[Description("While one controller is plugged in, a pass that feeds another and takes its force, with a third left in the wrong place, hands the collector nothing and asks XInput nothing")]
		public void While_a_controller_is_plugged_in()
		{
			var ud = Device();
			var ps = Stored(Typical());
			Map(ud, MapTo.Controller1, ps);
			Map(ud, MapTo.Controller4, ps);
			var game = new UserGame
			{
				FileName = Game.FileName,
				FileProductName = Game.FileProductName,
				EmulationType = (int)EmulationType.Virtual,
				EnableMask = Game.EnableMask,
			};
			SettingsManager.Options.XInputEnabled = true;
			// Controller 1 is being plugged in on a worker that has not finished. Controller 2 wants one too, and
			// Controller 3 was put in the wrong place last time, with other places taken than now. Controller 4 has its own,
			// whose stick moves and whose game asks for another force before every pass.
			var pad = new FakePad { Number = 4 };
			_helper.Pads[3] = pad;
			var plugging = HelperField<Task<VirtualError>[]>(_helper, nameof(DInputHelper._plugging));
			var underWay = new TaskCompletionSource<VirtualError>().Task;
			plugging[0] = underWay;
			_helper.VirtualErrors[2] = VirtualError.PlaceWrong;
			HelperField<int[]>(_helper, nameof(DInputHelper._misplacedWith))[2] = 0xF;
			SettingsManager.UpdateCurrentGame(game);
			// The first pass reads the device, and so makes the plugin’s side of it.
			_pass(null, IntPtr.Zero);
			var plugin = _helper.GetPluginDevice(ud.InstanceGuid);
			var steer = (Action<int, int>)Delegate.CreateDelegate(typeof(Action<int, int>), plugin, "Steer");
			var turn = 0;
			_beside = () =>
			{
				turn++;
				steer((turn & 1) * 20000, 30000);
				pad.Rumble((byte)turn, 50);
			};
			// XInput answers no controller without a library, so a pass that looks at the places costs what it makes and
			// never reaches the system's XInput.
			var attempted = typeof(SystemXInput).GetField(nameof(SystemXInput._Attempted), BindingFlags.NonPublic | BindingFlags.Static);
			var getState = typeof(SystemXInput).GetField(nameof(SystemXInput._GetState), BindingFlags.NonPublic | BindingFlags.Static);
			var oldAttempted = attempted.GetValue(null);
			var oldGetState = getState.GetValue(null);
			attempted.SetValue(null, true);
			getState.SetValue(null, null);
			try
			{
				AssertNothingPerPass("While a controller is plugged in", null);
			}
			finally
			{
				attempted.SetValue(null, oldAttempted);
				getState.SetValue(null, oldGetState);
			}
			Assert.AreSame(underWay, plugging[0], "The plug under way was taken in, so the passes were not measured while it ran.");
			Assert.IsNull(plugging[1], "A second plug began while the first was under way.");
			Assert.IsTrue(pad.Sends > Passes, "Controller 4 was sent " + pad.Sends + " states, so feeding it was not measured.");
			Assert.AreEqual((byte)turn, _helper._lastLargeMotor[3], "Controller 4's force was not taken, so taking it was not measured.");
			AssertMeasured(ud, 2);
		}
	}
}
