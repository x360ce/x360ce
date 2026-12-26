// @under-test: Engine/Common/DragonRiseRumble.cs, App.v4/Common/DInput/DInputHelper.Step2.UpdateDiStates.cs, App.v4/Common/DInput/DInputHelper.cs
// @area: force-feedback   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>The rumble of a DragonRise gamepad: the reports of its protocol, and the worker that sends them.</summary>
	/// <remarks>
	/// A DragonRise gamepad's driver declares no force feedback, so its motors are reached only by the
	/// vendor-specific reports of its own protocol, the ones the Linux kernel's hid-dr driver sends.
	/// They are sent from a worker of the engine's own making, because one report takes the pad about
	/// thirteen milliseconds and the engine's pass cannot. What the worker does is decided here: what
	/// it says and when, and that it ends once the stop it is asked for is said, so no pad is left
	/// buzzing behind the tabs that stopped sending, a device unticked or the program closed.
	/// </remarks>
	[TestClass]
	public class DragonRiseRumbleTest
	{
		/// <summary>A DragonRise gamepad as a device row, with the interface its reports go through.</summary>
		static UserDevice Pad()
		{
			return new UserDevice
			{
				InstanceGuid = Guid.NewGuid(),
				DevVendorId = DragonRiseRumble.VendorId,
				DevProductId = DragonRiseRumble.ProductId,
				HidDevicePath = @"\\?\hid#vid_0079&pid_0006#6&test&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}",
			};
		}

		/// <summary>The reports the pad was sent, in the order a stand-in took them, and of them those it took.</summary>
		/// <remarks>Every attempt is kept, the refusals among them, so a test can ask for the force past them.</remarks>
		class Said
		{
			public readonly List<byte[]> Reports = new List<byte[]>();
			public readonly List<byte[]> Taken = new List<byte[]>();
			public int Refusals;

			public bool Send(string path, byte[] report)
			{
				lock (Reports)
				{
					Reports.Add((byte[])report.Clone());
					if (Refusals > 0)
					{
						Refusals--;
						return false;
					}
					Taken.Add((byte[])report.Clone());
					return true;
				}
			}

			public int Count { get { lock (Reports) return Taken.Count; } }

			public byte[] this[int index] { get { lock (Reports) return Taken[index]; } }
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("The reports the pad takes: the protocol's bytes, and the weak drive the Linux driver replaces")]
		public void The_pad_takes_the_reports_of_its_protocol()
		{
			CollectionAssert.AreEqual(new byte[] { 0x00, 0x51, 0x00, 0x10, 0x00, 0x20, 0x00, 0x00 }, DragonRiseRumble.StartCommand(0x20, 0x10),
				"The start report does not name the two motors where the pad reads them.");
			// The Linux driver's finding: a weak drive of 0x0A sends the strong motor near its top speed.
			CollectionAssert.AreEqual(new byte[] { 0x00, 0x51, 0x00, 0x0B, 0x00, 0x20, 0x00, 0x00 }, DragonRiseRumble.StartCommand(0x20, 0x0A),
				"The drive one step above 0x0A is not sent in its place.");
			CollectionAssert.AreEqual(new byte[] { 0x00, 0xFA, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x00 }, DragonRiseRumble.CommitCommand,
				"The commit report does not play what the start report named.");
			CollectionAssert.AreEqual(new byte[] { 0x00, 0xF3, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, DragonRiseRumble.StopCommand,
				"The stop report does not stop both motors.");
			Assert.AreEqual(8, DragonRiseRumble.StartCommand(0xFF, 0xFF).Length, "The pad does not take eight bytes.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("Only a DragonRise pad with an interface to send to is rumbled by reports")]
		public void Only_a_DragonRise_pad_with_an_interface_is_rumbled_by_reports()
		{
			Assert.IsTrue(DragonRiseRumble.Supports(Pad()), "A DragonRise gamepad is not one of the pads rumbled by reports.");
			Assert.IsFalse(DragonRiseRumble.Supports(null), "No device is one of the pads rumbled by reports.");
			Assert.IsFalse(DragonRiseRumble.Supports(new UserDevice()), "A device with no identifiers is one of the pads rumbled by reports.");
			var otherPad = Pad();
			otherPad.DevProductId = 0x0011;
			Assert.IsFalse(DragonRiseRumble.Supports(otherPad), "Another product is one of the pads rumbled by reports.");
			var noInterface = Pad();
			noInterface.HidDevicePath = "";
			Assert.IsFalse(DragonRiseRumble.Supports(noInterface), "A pad with no interface to send to is one of the pads rumbled by reports.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("The strengths and the swap the settings ask are applied to what the pad is sent")]
		public void The_strengths_and_the_swap_shape_what_the_pad_is_sent()
		{
			byte strong, weak;
			DragonRiseRumble.Shape(200, 100, 10000, 10000, false, out strong, out weak);
			Assert.AreEqual(200, strong, "A force at full strength was changed.");
			Assert.AreEqual(100, weak, "A force at full strength was changed.");
			DragonRiseRumble.Shape(200, 100, 5000, 10000, false, out strong, out weak);
			Assert.AreEqual(100, strong, "Half the large motor's strength did not halve its force.");
			Assert.AreEqual(100, weak, "The small motor's strength was applied to the large one.");
			DragonRiseRumble.Shape(200, 100, 10000, 0, false, out strong, out weak);
			Assert.AreEqual(0, weak, "A strength of nothing still plays the small motor.");
			DragonRiseRumble.Shape(200, 100, 10000, 10000, true, out strong, out weak);
			Assert.AreEqual(100, strong, "The motors were not swapped.");
			Assert.AreEqual(200, weak, "The motors were not swapped.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A stop is never held back for the interval, and neither is anything the clock turning over would delay")]
		public void A_stop_is_never_held_back()
		{
			Assert.IsTrue(DragonRiseRumble.Due(1000, 995, 0), "A stop waits for the interval between reports.");
			Assert.IsFalse(DragonRiseRumble.Due(1000, 995, 0x0100), "An update is sent sooner than the pad takes one.");
			Assert.IsTrue(DragonRiseRumble.Due(1000, 980, 0x0100), "An update is held back past the interval.");
			Assert.IsTrue(DragonRiseRumble.Due(100, -10, 0x0100), "The clock turning over delays a report.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("The worker says a stop first, then the force the game asked for, once, and takes only what changes")]
		public void The_worker_says_a_stop_first_and_takes_only_what_changes()
		{
			var said = new Said();
			var rumble = new DragonRiseRumble(Pad(), said.Send);
			try
			{
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 1, 5000), "The worker did not say its first stop.");
				CollectionAssert.AreEqual(DragonRiseRumble.StopCommand, said[0], "The worker's first word is not the stop that silences a pad a run before it left buzzing.");
				Assert.IsTrue(rumble.Drive(0x20, 0x10), "A new force was not taken.");
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 3, 5000), "The worker did not say the force the game asked for.");
				CollectionAssert.AreEqual(DragonRiseRumble.StartCommand(0x20, 0x10), said[1], "The force was not named to the pad.");
				CollectionAssert.AreEqual(DragonRiseRumble.CommitCommand, said[2], "The force was not played.");
				Assert.IsFalse(rumble.Drive(0x20, 0x10), "A force the worker already has was taken again.");
				Assert.IsTrue(rumble.Drive(0x20, 0x20), "A changed force was not taken.");
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 5, 5000), "The worker did not say the changed force.");
				CollectionAssert.AreEqual(DragonRiseRumble.StartCommand(0x20, 0x20), said[3], "The changed force was not named to the pad.");
				CollectionAssert.AreEqual(DragonRiseRumble.CommitCommand, said[4], "The changed force was not played.");
				Assert.AreEqual(5, said.Count, "The worker said something the game did not ask for.");
			}
			finally
			{
				Assert.IsTrue(rumble.Stop(5000), "The worker did not end once nothing more was wanted of it.");
			}
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("The stop the tabs' switching off asks for is said, and it ends the worker")]
		public void The_stop_ends_the_worker()
		{
			var said = new Said();
			var rumble = new DragonRiseRumble(Pad(), said.Send);
			Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 1, 5000), "The worker did not say its first stop.");
			Assert.IsTrue(rumble.Drive(0x20, 0x10), "A new force was not taken.");
			Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 3, 5000), "The worker did not say the force the game asked for.");
			rumble.Stop();
			Assert.IsTrue(rumble.Stop(5000), "The worker did not end once the stop was asked for.");
			Assert.AreEqual(4, said.Count, "The worker said something besides the stop.");
			CollectionAssert.AreEqual(DragonRiseRumble.StopCommand, said[3], "The stop the tabs' switching off asked for was not said.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A report the pad would not take is tried again, and the force reaches it once it is")]
		public void A_report_the_pad_refuses_is_tried_again()
		{
			var said = new Said();
			said.Refusals = 2;
			var rumble = new DragonRiseRumble(Pad(), said.Send);
			try
			{
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 1, 10000), "The worker did not say its first stop past the pad's refusals.");
				Assert.IsTrue(rumble.Drive(0x20, 0x10), "A new force was not taken.");
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 3, 5000), "The force did not reach the pad.");
				CollectionAssert.AreEqual(DragonRiseRumble.CommitCommand, said[2], "What reached the pad is not the force the game asked for.");
			}
			finally
			{
				Assert.IsTrue(rumble.Stop(10000), "The worker did not end once nothing more was wanted of it.");
			}
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A stop a pad that is gone will not take does not keep the worker: it ends after a few tries")]
		public void A_stop_the_pad_will_not_take_does_not_keep_the_worker()
		{
			var said = new Said();
			said.Refusals = int.MaxValue;
			var rumble = new DragonRiseRumble(Pad(), said.Send);
			rumble.Drive(0x20, 0x10);
			Assert.IsTrue(rumble.Stop(10000), "The worker went on trying to say the stop to a pad that is gone.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("performance")]
		[Description("Handing the worker a force it already has hands the collector nothing")]
		public void Handing_over_an_unchanged_force_hands_nothing_to_the_collector()
		{
			var said = new Said();
			var rumble = new DragonRiseRumble(Pad(), said.Send);
			try
			{
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 1, 5000), "The worker did not say its first stop.");
				rumble.Drive(0x20, 0x10);
				Assert.IsTrue(SpinWait.SpinUntil(() => said.Count >= 3, 5000), "The worker did not say the force the game asked for.");
				const int calls = 20000;
				var allocated = Allocations.FewestBytes(5, () =>
				{
					for (var i = 0; i < calls; i++)
						rumble.Drive(0x20, 0x10);
				});
				Assert.IsTrue(allocated < calls,
					"Handing over " + calls + " unchanged forces handed the collector " + allocated + " bytes; the engine hands one over on every pass.");
			}
			finally
			{
				Assert.IsTrue(rumble.Stop(5000), "The worker did not end once nothing more was wanted of it.");
			}
		}

		/// <summary>The Force Feedback page does not tell the owner of a DragonRise pad that nothing reaches it, nor does an Auto Preset leave its rumble off.</summary>
		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("A DragonRise pad is told force reaches it, and its Auto Preset switches force feedback on, though its driver declares none")]
		public void A_DragonRise_pad_gets_force_and_a_preset_that_switches_it_on()
		{
			var pad = Pad();
			pad.InputSourceType = (int)InputSourceType.DirectInput;
			pad.CapFlags = (int)DeviceFlags.Attached;
			Assert.IsNull(PadControl.NoForceNote(pad, new[] { pad }),
				"The Force Feedback page tells the owner of a DragonRise pad that no vibration reaches it.");
			// Another DirectInput pad whose driver declares no force feedback still gets the note.
			var other = Pad();
			other.DevProductId = 0x0011;
			other.InputSourceType = (int)InputSourceType.DirectInput;
			other.CapFlags = (int)DeviceFlags.Attached;
			Assert.IsNotNull(PadControl.NoForceNote(other, new[] { other }),
				"No note for a DirectInput pad whose driver takes no force feedback and has no reports of its own.");
			// A preset filled from the databases, or guessed, switches the pad's force feedback on.
			var objects = TestControllerDevice.GetDeviceObjects();
			pad.DeviceObjects = objects;
			var none = SdlDatabase.Merge();
			string note;
			var preset = AutoMapHelper.GetAutoPreset(pad, out note, none, none);
			Assert.AreEqual("1", preset.ForceEnable,
				"The DragonRise pad's Auto Preset leaves force feedback off, so its motors are never driven.");
		}

		[TestMethod, TestCategory("force-feedback"), TestCategory("critical")]
		[Description("The engine rumbles a pad by reports without holding it exclusively, stops the rumble every way its tabs stop sending, and waits for the stop when it closes")]
		public void The_engine_rumbles_through_the_rule()
		{
			var step2 = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Common", "DInput", "DInputHelper.Step2.UpdateDiStates.cs"));
			StringAssert.Contains(step2, "var vendorRumble = !hasForceFeedback && DragonRiseRumble.Supports(ud);",
				"A pad rumbled by reports is not told apart from a device whose driver takes effects.");
			// The exclusive hold is for effects, which a pad rumbled by reports has none of, so the
			// flag carrying it stays gated by the driver's own force feedback.
			var exclusive = step2.Substring(step2.IndexOf("var exclusiveRequired"), 60);
			Assert.IsTrue(exclusive.StartsWith("var exclusiveRequired = hasForceFeedback"),
				"The exclusive hold is not gated by the driver's force feedback, so a pad rumbled by reports is held exclusively.");
			StringAssert.Contains(step2, "if (hasForceFeedback || vendorRumble)",
				"A pad rumbled by reports is not told where its force comes from.");
			StringAssert.Contains(step2, "ud.RumbleState = rumble = new DragonRiseRumble(ud);",
				"The pad's worker is not made where the force arrives.");
			StringAssert.Contains(step2, "DragonRiseRumble.Shape(large, small, route.LargeScale, route.SmallScale, route.SwapMotors, out strong, out weak);",
				"The strengths and the swap the settings ask are not applied to the pad's force.");
			// Twice in the poll - the tabs' Force feedback enabled switches off, every tab switched
			// off - and once in the release of a device the routing dropped.
			Assert.AreEqual(3, Ui.Count(step2, "ud.RumbleState.Stop();"),
				"The pad's rumble is not stopped every way its tabs stop sending.");
			var release = Ui.Between(step2, "void ReleaseDroppedDevices(", "\n\t\t}");
			StringAssert.Contains(release, "ud.RumbleState.Stop();",
				"A device the routing dropped goes on buzzing.");
			Assert.IsTrue(release.IndexOf("ud.RumbleState.Stop();") > release.IndexOf("Hold.RequestRelease(ud,"),
				"The release stops the pad's rumble before its hold is given up.");
			var helper = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Common", "DInput", "DInputHelper.cs"));
			StringAssert.Contains(helper, "rumble.Stop(x360ce.Engine.DragonRiseRumble.StopWaitMs);",
				"The program's close does not wait for the pads' workers to say their stops.");
			var source = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "Engine", "Common", "DragonRiseRumble.cs"));
			var drive = Ui.Between(source, "public bool Drive(", "\n\t\t}");
			Assert.IsFalse(drive.Contains("lock (") || drive.Contains("WaitOne"),
				"The engine takes a lock, or waits, to hand a force over.");
		}
	}
}
