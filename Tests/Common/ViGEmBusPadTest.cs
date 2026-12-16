// @under-test: App.v4/VirtualPads/ViGEmBusPad.cs, Engine/SharpDX.XInput/GamepadButtonFlags.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.XInput;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using x360ce.App.VirtualPads;

namespace x360ce.Tests
{
	/// <summary>What ViGEmBus is sent, which is the same for every version of it: its commands refuse a question of any other size.</summary>
	/// <remarks>What the driver makes of it needs the driver, and is in <see cref="RealVirtualPadTest"/>.</remarks>
	[TestClass]
	public class ViGEmBusPadTest
	{
		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Every question to the driver has the size it has in the source of the driver")]
		[DataRow("Question", 8)]
		[DataRow("Target", 16)]
		[DataRow("Report", 20)]
		[DataRow("Notification", 12)]
		public void A_question_has_the_size_the_driver_expects(string name, int size)
		{
			var question = typeof(ViGEmBusPad).GetNestedType(name, BindingFlags.NonPublic);
			Assert.IsNotNull(question, name + " was not found.");
			Assert.AreEqual(size, Marshal.SizeOf(question));
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A state is sent to both drivers as it is in memory, so its parts and the button bits are those of Windows’ XInput")]
		public void A_state_is_laid_out_as_in_xinput()
		{
			Assert.AreEqual(12, Marshal.SizeOf(typeof(Gamepad)));
			CollectionAssert.AreEqual(new[] { 0, 2, 3, 4, 6, 8, 10 }, new[]
			{
				nameof(Gamepad.Buttons), nameof(Gamepad.LeftTrigger), nameof(Gamepad.RightTrigger),
				nameof(Gamepad.LeftThumbX), nameof(Gamepad.LeftThumbY), nameof(Gamepad.RightThumbX), nameof(Gamepad.RightThumbY),
			}.Select(x => (int)Marshal.OffsetOf(typeof(Gamepad), x)).ToArray(), "A trigger or stick is sent as another one.");
			CollectionAssert.AreEqual(new[] { 0x0001, 0x0002, 0x0004, 0x0008, 0x0010, 0x0020, 0x0040, 0x0080, 0x0100, 0x0200, 0x0400, 0x1000, 0x2000, 0x4000, 0x8000 }, new[]
			{
				GamepadButtonFlags.DPadUp, GamepadButtonFlags.DPadDown, GamepadButtonFlags.DPadLeft, GamepadButtonFlags.DPadRight,
				GamepadButtonFlags.Start, GamepadButtonFlags.Back, GamepadButtonFlags.LeftThumb, GamepadButtonFlags.RightThumb,
				GamepadButtonFlags.LeftShoulder, GamepadButtonFlags.RightShoulder, GamepadButtonFlags.Guide,
				GamepadButtonFlags.A, GamepadButtonFlags.B, GamepadButtonFlags.X, GamepadButtonFlags.Y,
			}.Select(x => (int)(ushort)x).ToArray(), "A button is sent as another one.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A controller is only taken for gone when the driver says so, not while Windows asks for no state or the PC goes to sleep")]
		[DataRow(0, SendResult.Sent)]
		[DataRow(997, SendResult.Later, DisplayName = "On its way")]
		[DataRow(259, SendResult.Later, DisplayName = "Windows was not waiting for a state")]
		[DataRow(317, SendResult.Later, DisplayName = "The controller has no power")]
		[DataRow(55, SendResult.Gone, DisplayName = "The driver has no such controller")]
		[DataRow(5, SendResult.Gone, DisplayName = "It belongs to another program")]
		public void A_controller_is_kept_until_the_driver_says_it_is_gone(int error, SendResult expected)
		{
			Assert.AreEqual(expected, ViGEmBusPad.ResultOf(error));
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The first state of a controller goes out after one that is off rest, as the driver takes a first state only then")]
		public void The_first_state_follows_one_that_is_off_rest()
		{
			// Read from the source, as only the driver can show it: a controller at rest would keep the state the driver makes it
			// with, whose sticks are off centre, until something moved.
			var source = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "VirtualPads", "ViGEmBusPad.cs"));
			var send = Ui.Between(source, "public override SendResult Send(", "SendResult SendOnce(");
			var steps = new[] { "if (!_isFed)", "new Gamepad { LeftThumbX = 1 }", "SendOnce(ref first)", "_isFed = true;", "return SendOnce(ref state);" }
				.Select(x => send.IndexOf(x, StringComparison.Ordinal)).ToArray();
			Assert.IsTrue(steps[0] >= 0 && steps.SequenceEqual(steps.OrderBy(x => x)), "The first state is not sent after one that is off rest.");
		}
	}
}
