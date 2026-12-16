// @under-test: App.v4/Common/DInput/DInputHelper.Step3.UpdateXiStates.cs, App.v4/Common/DInput/DInputHelper.Step4.CombineXiStates.cs, App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using SharpDX.XInput;
using System;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using x360ce.Engine;
using x360ce.Engine.Data;
using static x360ce.Tests.DeviceRoutingFixtures;

namespace x360ce.Tests
{
	/// <summary>A controller none of whose devices is online gives and shows nothing: no stick, trigger, button or D-Pad.</summary>
	/// <remarks>
	/// A device that was never read has no state to convert, and one that was read and then went offline is not read
	/// again, so either gives its controller a state at rest. A virtual controller made for it is at rest too: what a new
	/// one shows until it is sent its first state is its driver’s affair, and ViGEmBus shows sticks pushed.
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

		/// <summary>An engine whose Controller 1 has this virtual controller, and devices that hold this state.</summary>
		static DInputHelper Feeding(FakePad pad, Gamepad state)
		{
			var helper = new DInputHelper();
			helper.Pads[0] = pad;
			helper.CombinedXiStates[0].Gamepad = state;
			return helper;
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A new virtual controller is sent its first state even when that is at rest, and a state that stays the same only once")]
		public void A_new_virtual_controller_gets_its_first_state_at_rest_too()
		{
			var pad = new FakePad { Number = 1 };
			var helper = Feeding(pad, new Gamepad());
			Assert.IsTrue(helper.FeedDevice(1));
			Assert.AreEqual(1, pad.Sends, "A controller at rest keeps what its driver made it with, and Windows can read that as sticks pushed.");
			AssertAtRest(pad.Last, "A new controller");
			Assert.IsTrue(helper.FeedDevice(1));
			Assert.AreEqual(1, pad.Sends, "A state that stays the same is sent on every pass.");
			helper.CombinedXiStates[0].Gamepad.LeftThumbX = 1000;
			Assert.IsTrue(helper.FeedDevice(1));
			Assert.AreEqual(2, pad.Sends, "A state that changed is not sent.");
			Assert.AreEqual(1000, pad.Last.LeftThumbX);
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("While the driver can’t take a state yet, the next pass sends the state there is then, also when that is the one sent before")]
		public void A_state_the_driver_could_not_take_yet_is_followed_by_the_newest()
		{
			var pad = new FakePad { Number = 1 };
			var helper = Feeding(pad, new Gamepad { LeftThumbX = 1000 });
			Assert.IsTrue(helper.FeedDevice(1));
			// A button pressed and let go of while the driver is busy: the press may still be on its way to Windows, so letting
			// go has to follow it, or the button stays pressed.
			pad.Answer = SendResult.Later;
			helper.CombinedXiStates[0].Gamepad.Buttons = GamepadButtonFlags.A;
			Assert.IsTrue(helper.FeedDevice(1), "A driver that is busy is taken for a controller that is gone.");
			pad.Answer = SendResult.Sent;
			helper.CombinedXiStates[0].Gamepad.Buttons = GamepadButtonFlags.None;
			Assert.IsTrue(helper.FeedDevice(1));
			Assert.AreEqual(3, pad.Sends, "A button let go of while the driver was busy stays pressed.");
			Assert.AreEqual(GamepadButtonFlags.None, pad.Last.Buttons);
			Assert.IsTrue(helper.FeedDevice(1));
			Assert.AreEqual(3, pad.Sends, "A state the driver took is sent again.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller made again is sent the state there is, though it is the one its predecessor was sent last")]
		public void A_controller_made_again_is_sent_the_state_there_is()
		{
			var helper = Feeding(new FakePad { Number = 1 }, new Gamepad { LeftThumbX = 1000 });
			Assert.IsTrue(helper.FeedDevice(1));
			helper.DisableFeeding(1);
			var again = new FakePad { Number = 1 };
			helper.Pads[0] = again;
			Assert.IsTrue(helper.FeedDevice(1));
			Assert.AreEqual(1, again.Sends, "A controller made again stays at rest until something moves.");
			Assert.AreEqual(1000, again.Last.LeftThumbX);
		}
	}
}
