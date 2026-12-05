// @under-test: App.v4/Common/DInput/DInputHelper.Step3.UpdateXiStates.cs, App.v4/Common/DInput/DInputHelper.Step4.CombineXiStates.cs, App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/ViGEm/Client/Targets/Xbox360Controller.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using SharpDX.XInput;
using System;
using System.IO;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.DeviceRoutingFixtures;

namespace x360ce.Tests
{
	/// <summary>A controller none of whose devices is online gives and shows nothing: no stick, trigger, button or D-Pad.</summary>
	/// <remarks>
	/// A device that was never read has no state to convert, and one that was read and then went offline is not read
	/// again, so either gives its controller a state at rest. A virtual controller made for it is at rest too: Windows
	/// reads a state of the driver's own from a new one until the bus takes a report that differs from rest.
	/// </remarks>
	[TestClass]
	public class ControllerAtRestTest
	{
		/// <summary>Stored settings that map the left stick, the right stick and the left trigger to axes of the device.</summary>
		static PadSetting Mapped()
		{
			return new PadSetting
			{
				LeftThumbAxisX = "a1",
				LeftThumbAxisY = "a2",
				RightThumbAxisX = "a3",
				RightThumbAxisY = "a4",
				LeftTrigger = "a5",
				ButtonA = "b1",
				PadSettingChecksum = Guid.NewGuid(),
			};
		}

		/// <summary>What controller one holds after one pass over <paramref name="device"/>, mapped to it.</summary>
		static Gamepad Pass(DInputHelper helper, UserDevice device, UserSetting row, PadSetting ps)
		{
			var routing = DeviceRouting.Build(Game, new[] { row }, new[] { ps }, new[] { device });
			EngineSteps.UpdateXiStates(helper)(routing);
			helper.CombineXiStates(routing);
			Assert.IsTrue(helper.CombinedXiConencted[0], "The controller a row is mapped to reads as not connected.");
			return helper.CombinedXiStates[0].Gamepad;
		}

		static void AssertAtRest(Gamepad gamepad, string what)
		{
			Assert.AreEqual(GamepadButtonFlags.None, gamepad.Buttons, what + ": a button is pressed.");
			Assert.AreEqual(0, gamepad.LeftTrigger, what + ": the left trigger is pressed.");
			Assert.AreEqual(0, gamepad.RightTrigger, what + ": the right trigger is pressed.");
			Assert.AreEqual(0, gamepad.LeftThumbX, what + ": the left stick is pushed sideways.");
			Assert.AreEqual(0, gamepad.LeftThumbY, what + ": the left stick is pushed up or down.");
			Assert.AreEqual(0, gamepad.RightThumbX, what + ": the right stick is pushed sideways.");
			Assert.AreEqual(0, gamepad.RightThumbY, what + ": the right stick is pushed up or down.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller whose only device was never read, a wheel never connected, is at rest")]
		public void A_device_never_read_leaves_its_controller_at_rest()
		{
			var wheel = new UserDevice { InstanceGuid = Guid.NewGuid(), IsOnline = false };
			Assert.IsNull(wheel.SourceState, "A device never read holds a state.");
			var ps = Mapped();
			var row = Row(wheel.InstanceGuid, MapTo.Controller1, ps);
			// What a row held before its device went missing is not what its controller gets.
			row.XiState = new Gamepad { LeftThumbX = -3356, LeftThumbY = -1869, RightThumbX = -3255, RightThumbY = -848 };
			AssertAtRest(Pass(new DInputHelper(), wheel, row, ps), "A device never read");
			Assert.IsNull(wheel.SourceState, "The pass gave a device it never read a state.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller whose device was read and then went offline is at rest, and the device keeps the reading it showed last")]
		public void A_device_read_and_then_offline_leaves_its_controller_at_rest()
		{
			var wheel = new UserDevice { InstanceGuid = Guid.NewGuid(), JoState = new JoystickState(), SourceState = new SourceState(), IsOnline = true };
			for (var i = 0; i < 5; i++)
				wheel.SourceState.Axis[i] = ushort.MaxValue;
			wheel.SourceState.Buttons[0] = true;
			var ps = Mapped();
			var row = Row(wheel.InstanceGuid, MapTo.Controller1, ps);
			var helper = new DInputHelper();
			var online = Pass(helper, wheel, row, ps);
			Assert.AreEqual(short.MaxValue, online.LeftThumbX, "The device read does not drive its controller, so the test shows nothing.");
			Assert.AreEqual(GamepadButtonFlags.A, online.Buttons & GamepadButtonFlags.A, "The device's pressed button does not reach its controller.");
			wheel.IsOnline = false;
			AssertAtRest(Pass(helper, wheel, row, ps), "A device gone offline");
			Assert.AreEqual(ushort.MaxValue, wheel.SourceState.Axis[0], "The device lost the reading it showed last.");
		}

		/// <summary>A source file of the program, as text.</summary>
		static string Source(params string[] path)
		{
			var parts = new string[path.Length + 1];
			parts[0] = Ui.RepoRoot.FullName;
			Array.Copy(path, 0, parts, 1, path.Length);
			return File.ReadAllText(Path.Combine(parts));
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A virtual controller is put at rest once Windows has started it in its own place, and not when it landed somewhere else")]
		public void A_new_virtual_controller_is_put_at_rest_once_it_has_its_place()
		{
			var rested = new System.Collections.Generic.Dictionary<int, int>();
			foreach (var given in new[] { 0, StandInXInputFixtures.GivenPlace })
			{
				var pad = RefusedRemovalTest.FakePad.Make(Nefarius.ViGEm.Client.VIGEM_ERROR.VIGEM_ERROR_NONE);
				var result = VirtualError.Other;
				RefusedRemovalTest.Faults(() => StandInXInputFixtures.WithStandInXInput(() =>
				{
					System.Threading.Volatile.Write(ref StandInXInputFixtures.GivenTo, given);
					MisplacedPlugTest.OnStandInBus(RefusedRemovalTest.Client(), pad, () => result = new DInputHelper().EnableFeeding(1));
				}));
				rested[given] = pad.RestsAsked;
				Assert.AreEqual(given == 0 ? VirtualError.None : VirtualError.PlaceWrong, result, "The stand-in controller was not put where the test says.");
			}
			Assert.AreEqual(1, rested[0], "A controller in its own place is left with the driver's own state, which Windows reads as sticks pushed.");
			Assert.AreEqual(0, rested[StandInXInputFixtures.GivenPlace], "A controller in the wrong place is put at rest, which is taken away again.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A rest report alone is taken for no news, so a report off rest goes first and the rest after it")]
		public void Rest_is_a_report_off_rest_and_then_the_rest()
		{
			var text = Source("App.v4", "ViGEm", "Client", "Targets", "Xbox360Controller.cs");
			var method = text.IndexOf("public virtual void SetToRest()", StringComparison.Ordinal);
			Assert.IsTrue(method >= 0, "SetToRest is gone.");
			var off = text.IndexOf("SendReport(new XUSB_REPORT { sThumbLX = 1 });", method, StringComparison.Ordinal);
			var rest = text.IndexOf("SendReport(new XUSB_REPORT());", method, StringComparison.Ordinal);
			Assert.IsTrue(off > method && rest > off,
				"A rest report alone is taken for no news and changes nothing: a report off rest has to come first.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller made again is fed from rest: what was last sent to the one before is forgotten when it is plugged in")]
		public void A_controller_made_again_forgets_what_the_last_one_was_sent()
		{
			var text = Source("App.v4", "Common", "DInput", "DInputHelper.Step5.VirtualDevices.cs");
			var plugged = text.IndexOf("PlugFailures[i - 1] = NextPlugFailures(", StringComparison.Ordinal);
			Assert.IsTrue(plugged >= 0, "The plug's outcome is no longer where this test looks for it.");
			var forgotten = text.IndexOf("oldGamepadStates[i - 1] = default(Gamepad);", plugged, StringComparison.Ordinal);
			var feeding = text.IndexOf("FeedingState[i - 1] = true;", plugged, StringComparison.Ordinal);
			Assert.IsTrue(forgotten > plugged && forgotten < feeding,
				"A controller plugged in again is fed only what differs from what the last one was sent, so a state it never got stays unsent.");
		}
	}
}
