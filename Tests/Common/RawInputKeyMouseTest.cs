// @under-test: Engine/Input/Processors/RawInputHubKeyMouse.cs, Engine/Input/Processors/RawInputHub.cs, Engine/Input/Devices/RawInputKeyMouse.cs
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// The hub reads each keyboard and mouse from the reports Raw Input delivers: which keys and buttons are down and how far
	/// a mouse moved, and nothing else. The byte-level tests run on made reports and need no keyboard or mouse; the
	/// registration tests register the hub's window and unregister it, and send no input.
	/// </summary>
	[TestClass]
	public class RawInputKeyMouseTest
	{
		const string KeyboardPath = @"\\?\HID#VID_046D&PID_C31C&MI_00#7&1a2b3c4d&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";
		const string SecondKeyboardPath = @"\\?\HID#VID_1532&PID_0227&MI_00#7&aabbccdd&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";
		const string MousePath = @"\\?\HID#VID_046D&PID_C077#7&0f0e0d0c&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}";

		static readonly int HeaderSize = IntPtr.Size == 8 ? 24 : 16;

		/// <summary>A RAWINPUT of a keyboard: the header, then RAWKEYBOARD.</summary>
		internal static byte[] KeyReport(long handle, int makeCode, int flags, int virtualKey)
		{
			var bytes = new byte[HeaderSize + 16];
			BitConverter.GetBytes(1).CopyTo(bytes, 0);
			BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 4);
			if (IntPtr.Size == 8)
				BitConverter.GetBytes(handle).CopyTo(bytes, 8);
			else
				BitConverter.GetBytes((int)handle).CopyTo(bytes, 8);
			BitConverter.GetBytes((ushort)makeCode).CopyTo(bytes, HeaderSize);
			BitConverter.GetBytes((ushort)flags).CopyTo(bytes, HeaderSize + 2);
			BitConverter.GetBytes((ushort)virtualKey).CopyTo(bytes, HeaderSize + 6);
			return bytes;
		}

		/// <summary>A RAWINPUT of a mouse: the header, then RAWMOUSE.</summary>
		internal static byte[] MouseReport(long handle, int flags, int buttonFlags, int buttonData, int x, int y)
		{
			var bytes = new byte[HeaderSize + 24];
			BitConverter.GetBytes(0).CopyTo(bytes, 0);
			BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 4);
			if (IntPtr.Size == 8)
				BitConverter.GetBytes(handle).CopyTo(bytes, 8);
			else
				BitConverter.GetBytes((int)handle).CopyTo(bytes, 8);
			BitConverter.GetBytes((ushort)flags).CopyTo(bytes, HeaderSize);
			BitConverter.GetBytes((ushort)buttonFlags).CopyTo(bytes, HeaderSize + 4);
			BitConverter.GetBytes((short)buttonData).CopyTo(bytes, HeaderSize + 6);
			BitConverter.GetBytes(x).CopyTo(bytes, HeaderSize + 12);
			BitConverter.GetBytes(y).CopyTo(bytes, HeaderSize + 16);
			return bytes;
		}

		static SourceState Copy(RawInputHubKeyMouse entry)
		{
			var state = new SourceState();
			entry.CopyState(state);
			return state;
		}

		static int Slot(int keyCode)
		{
			return RawInputHubKeyMouse.StandardKeySlots[keyCode];
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A key is named by its scan code, with the E0 prefix as the high bit, as DirectInput names it")]
		public void Keys_are_read_by_their_DirectInput_codes()
		{
			var keyboard = new RawInputHubKeyMouse(RawInputKeyMouse.FromPath(KeyboardPath, true, new IntPtr(0x1001)), true);
			var slots = RawInputHubKeyMouse.StandardKeySlots;
			// A: scan code 0x1E.
			Assert.AreEqual(1, keyboard.Read(KeyReport(0x1001, 0x1E, 0, 0x41), slots));
			Assert.IsTrue(keyboard.IsDown(0x1E), "A did not go down.");
			Assert.IsTrue(Copy(keyboard).Buttons[Slot(0x1E)], "A is not shown in its slot.");
			keyboard.Read(KeyReport(0x1001, 0x1E, 1, 0x41), slots);
			Assert.IsFalse(keyboard.IsDown(0x1E), "A did not come up.");
			// Right Ctrl: scan code 0x1D with the E0 prefix is 0x9D.
			keyboard.Read(KeyReport(0x1001, 0x1D, 2, 0xA3), slots);
			Assert.IsTrue(keyboard.IsDown(0x9D), "Right Ctrl did not go down as 0x9D.");
			Assert.IsFalse(keyboard.IsDown(0x1D), "Right Ctrl was taken for Left Ctrl.");
			keyboard.Read(KeyReport(0x1001, 0x1D, 3, 0xA3), slots);
			// Pause is named by its virtual key, whatever its scan code: 0xC5. Num Lock is 0x45.
			keyboard.Read(KeyReport(0x1001, 0x1D, 4, 0x13), slots);
			Assert.IsTrue(keyboard.IsDown(0xC5), "Pause did not go down as 0xC5.");
			keyboard.Read(KeyReport(0x1001, 0x45, 0, 0x90), slots);
			Assert.IsTrue(keyboard.IsDown(0x45), "Num Lock did not go down as 0x45.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("The shifts Windows adds before an extended key, the overrun and a report with no key are no keys")]
		public void Fake_keys_are_not_read()
		{
			var keyboard = new RawInputHubKeyMouse(RawInputKeyMouse.FromPath(KeyboardPath, true, new IntPtr(0x1001)), true);
			var slots = RawInputHubKeyMouse.StandardKeySlots;
			keyboard.Read(KeyReport(0x1001, 0x2A, 2, 0x10), slots);
			keyboard.Read(KeyReport(0x1001, 0x36, 2, 0x10), slots);
			keyboard.Read(KeyReport(0x1001, 0xFF, 0, 0xFF), slots);
			keyboard.Read(KeyReport(0x1001, 0, 0, 0), slots);
			for (var code = 0; code < RawInputHubKeyMouse.KeyCodes; code++)
				Assert.IsFalse(keyboard.IsDown(code), "Key " + code + " is down after reports that are no keys.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A mouse's buttons, wheel and movement are read; a pad that reports where it is moves the mouse by the difference")]
		public void Mouse_reports_are_read()
		{
			var mouse = new RawInputHubKeyMouse(RawInputKeyMouse.FromPath(MousePath, false, new IntPtr(0x2002)), false);
			mouse.Read(MouseReport(0x2002, 0, 0x0001, 0, 5, -3), null);
			var state = Copy(mouse);
			Assert.IsTrue(state.Buttons[0], "The left button did not go down.");
			Assert.AreEqual(5, state.Axis[0], "Across.");
			Assert.AreEqual(-3, state.Axis[1], "Down.");
			mouse.Read(MouseReport(0x2002, 0, 0x0002, 0, 0, 0), null);
			Assert.IsFalse(Copy(mouse).Buttons[0], "The left button did not come up.");
			// Right button, fourth and fifth.
			mouse.Read(MouseReport(0x2002, 0, 0x0004 | 0x0040 | 0x0100, 0, 0, 0), null);
			state = Copy(mouse);
			Assert.IsTrue(state.Buttons[1] && state.Buttons[3] && state.Buttons[4], "Right, fourth and fifth buttons.");
			mouse.Read(MouseReport(0x2002, 0, 0x0400, 120, 0, 0), null);
			Assert.AreEqual(120, Copy(mouse).Axis[2], "The wheel.");
			// Absolute: the first report only says where it is.
			var pad = new RawInputHubKeyMouse(RawInputKeyMouse.FromPath(MousePath, false, new IntPtr(0x2003)), false);
			pad.Read(MouseReport(0x2003, 1, 0, 0, 1000, 1000), null);
			pad.Read(MouseReport(0x2003, 1, 0, 0, 1010, 990), null);
			state = Copy(pad);
			Assert.AreEqual(10, state.Axis[0], "Absolute across.");
			Assert.AreEqual(-10, state.Axis[1], "Absolute down.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The hub's total of every keyboard holds a key while any keyboard does, and input with no device behind it is never read")]
		public void The_total_follows_every_keyboard_and_ignores_input_sent_by_programs()
		{
			var hub = new RawInputHub();
			var first = hub.Add(RawInputKeyMouse.FromPath(KeyboardPath, true, new IntPtr(0x1001)));
			var second = hub.Add(RawInputKeyMouse.FromPath(SecondKeyboardPath, true, new IntPtr(0x1002)));
			var total = hub.KeyMouseDevices[RawInputHub.SystemKeyboardGuid];
			Assert.IsTrue(hub.Contains(RawInputHub.SystemKeyboardGuid) && hub.Contains(RawInputHub.SystemMouseGuid), "The totals answer to DirectInput's Keyboard and Mouse.");
			hub.ReadInput(KeyReport(0x1001, 0x1E, 0, 0x41));
			hub.ReadInput(KeyReport(0x1002, 0x1E, 0, 0x41));
			Assert.IsTrue(Copy(total).Buttons[Slot(0x1E)], "A is down on both keyboards.");
			hub.ReadInput(KeyReport(0x1001, 0x1E, 1, 0x41));
			Assert.IsTrue(Copy(total).Buttons[Slot(0x1E)], "A is still down on the second keyboard.");
			hub.ReadInput(KeyReport(0x1002, 0x1E, 1, 0x41));
			Assert.IsFalse(Copy(total).Buttons[Slot(0x1E)], "A is up on both.");
			// Input a program sends has the handle 0.
			Assert.AreEqual(0, hub.ReadInput(KeyReport(0, 0x30, 0, 0x42)), "Input with no device behind it was read.");
			Assert.IsFalse(Copy(total).Buttons[Slot(0x30)], "Input with no device behind it reached the total.");
			// A key held on a keyboard that is unplugged is let go of.
			hub.ReadInput(KeyReport(0x1001, 0x2C, 0, 0x5A));
			Assert.IsTrue(Copy(total).Buttons[Slot(0x2C)], "Z is down.");
			Assert.IsTrue(hub.RemoveKeyMouse(new IntPtr(0x1001)), "The keyboard was not read.");
			Assert.IsFalse(Copy(total).Buttons[Slot(0x2C)], "A key held on an unplugged keyboard stays down.");
			Assert.IsFalse(hub.KeyMouseDevices.ContainsKey(first.Device.InstanceGuid), "The unplugged keyboard is still listed.");
			Assert.IsTrue(hub.KeyMouseDevices.ContainsKey(second.Device.InstanceGuid), "The other keyboard went with it.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("performance")]
		[Description("The hub reads a report of a key or a mouse in microseconds and makes no garbage, so its thread is idle between reports")]
		public void A_report_costs_the_hub_little_and_allocates_nothing()
		{
			var hub = new RawInputHub();
			hub.Add(RawInputKeyMouse.FromPath(KeyboardPath, true, new IntPtr(0x1001)));
			hub.Add(RawInputKeyMouse.FromPath(MousePath, false, new IntPtr(0x2002)));
			var down = KeyReport(0x1001, 0x1E, 0, 0x41);
			var up = KeyReport(0x1001, 0x1E, 1, 0x41);
			var move = MouseReport(0x2002, 0, 0, 0, 3, -2);
			const int Reports = 300000;
			for (var i = 0; i < 1000; i++)
				{ hub.ReadInput(down); hub.ReadInput(up); hub.ReadInput(move); }
			var watch = Stopwatch.StartNew();
			var bytes = Allocations.FewestBytes(3, () =>
			{
				for (var i = 0; i < Reports; i++)
					{ hub.ReadInput(down); hub.ReadInput(up); hub.ReadInput(move); }
			});
			watch.Stop();
			var microseconds = watch.Elapsed.TotalMilliseconds * 1000.0 / (Reports * 3 * 3);
			Console.WriteLine(string.Format("A report of a key or a mouse: {0:0.000} us each, {1} bytes in {2} reports. {3}, CPU {4} MHz.",
				microseconds, bytes, Reports * 3, MachinePower.PlanName, MachinePower.NominalMHz));
			Assert.AreEqual(0, bytes, "Reading a report makes garbage.");
			Assert.IsTrue(microseconds < 50, "A report took " + microseconds.ToString("0.0") + " us.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Nothing of what is typed is kept but which keys are down: no field holds a list, a queue, a string or a time of a key")]
		public void Only_the_keys_down_are_kept()
		{
			var allowed = new[] { typeof(bool), typeof(bool[]), typeof(int), typeof(long), typeof(SourceState), typeof(TripleBuffer<SourceState>) };
			foreach (var field in typeof(RawInputHubKeyMouse).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
			{
				if (field.Name.IndexOf("BackingField", StringComparison.Ordinal) >= 0 && (field.FieldType == typeof(RawInputKeyMouse) || field.FieldType == typeof(bool) || field.FieldType == typeof(int)))
					continue;
				Assert.IsTrue(allowed.Contains(field.FieldType), "RawInputHubKeyMouse." + field.Name + " is a " + field.FieldType.Name + ": it may keep what is typed.");
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Keyboards and mice are registered to receive input while another program is in front and to report arrivals, and with no flag that takes input from the program it is meant for")]
		public void The_registration_takes_nothing_from_other_programs()
		{
			const uint InputSink = 0x100, DevNotify = 0x2000;
			Assert.AreEqual(InputSink | DevNotify, RawInputHub.KeyMouseFlags, "The flags keyboards and mice are registered with.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("Virtual keyboards and mice of remote sessions, virtual machines and firmware hotkeys are not listed; a PS/2 keyboard and a USB one are")]
		public void Pseudo_devices_are_left_out()
		{
			Assert.IsTrue(RawInputKeyMouse.IsPseudoDevice(@"\\?\ROOT#RDP_KBD#0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}"), "Remote desktop keyboard.");
			Assert.IsTrue(RawInputKeyMouse.IsPseudoDevice(@"\\?\VMBUS#{f912ad6d-2b17-48ea-bd65-f927a61c7684}#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}"), "Hyper-V keyboard.");
			Assert.IsTrue(RawInputKeyMouse.IsPseudoDevice(@"\\?\ACPI#HPQ6001#4&1&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}"), "Platform hotkeys.");
			Assert.IsFalse(RawInputKeyMouse.IsPseudoDevice(@"\\?\ACPI#PNP0303#4&1f&0#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}"), "A PS/2 keyboard.");
			Assert.IsFalse(RawInputKeyMouse.IsPseudoDevice(KeyboardPath), "A USB keyboard.");
			var device = RawInputKeyMouse.FromPath(KeyboardPath, true, new IntPtr(1));
			Assert.AreEqual(0x046D, device.VendorId);
			Assert.AreEqual(0xC31C, device.ProductId);
			Assert.AreNotEqual(RawInputKeyMouse.FromPath(SecondKeyboardPath, true, new IntPtr(2)).InstanceGuid, device.InstanceGuid, "Two keyboards share a row.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("The fourth and fifth buttons of the DirectInput Mouse are what Windows holds, not what DirectInput showed, so a side button DirectInput shows only at its release does not light while it is up")]
		public void Side_buttons_of_the_system_mouse_follow_windows()
		{
			var state = new SourceState();
			state.Buttons[0] = true;
			state.Buttons[3] = true;
			state.Buttons[4] = true;
			DInputHelper.ReadSideButtons(state);
			Assert.IsTrue(state.Buttons[0], "The left button was changed.");
			Assert.IsFalse(state.Buttons[3], "The fourth button shows as held with no button held in Windows.");
			Assert.IsFalse(state.Buttons[4], "The fifth button shows as held with no button held in Windows.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("A side button a driver reports only as a click stays shown for a tenth of a second, a held one follows Windows exactly, and a released one does not linger")]
		public void A_side_button_sent_as_a_click_stays_shown_for_a_moment()
		{
			var pulse = unchecked((short)0x0001);
			var held = unchecked((short)0x8001);
			Assert.IsTrue(DInputHelper.SideButtonHeld(0, pulse, 1000), "A click is not shown.");
			Assert.IsTrue(DInputHelper.SideButtonHeld(0, 0, 1050), "A click is gone before a tenth of a second.");
			Assert.IsFalse(DInputHelper.SideButtonHeld(0, 0, 1000 + DInputHelper.SideButtonPulseMs), "A click is shown beyond a tenth of a second.");
			Assert.IsFalse(DInputHelper.SideButtonHeld(1, 0, 1050), "The fifth button shows the fourth's click.");
			Assert.IsTrue(DInputHelper.SideButtonHeld(1, held, 5000), "A held button is not shown.");
			Assert.IsTrue(DInputHelper.SideButtonHeld(1, unchecked((short)0x8000), 7000), "A button held on is not shown.");
			Assert.IsFalse(DInputHelper.SideButtonHeld(1, 0, 7000 + DInputHelper.SideButtonPulseMs), "A button let go of lingers.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("A keyboard or mouse of its own can never be hidden, whatever its path and class say")]
		public void They_can_never_be_hidden()
		{
			foreach (var type in new[] { SharpDX.DirectInput.DeviceType.Keyboard, SharpDX.DirectInput.DeviceType.Mouse })
			{
				var ud = new UserDevice
				{
					InputSourceType = (int)InputSourceType.RawInput,
					CapType = (int)type,
					HidDeviceId = @"HID\VID_046D&PID_C31C\7&1a2b3c4d&0&0000",
					ConnectionClass = JocysCom.ClassLibrary.Win32.DEVCLASS.USB,
				};
				Assert.IsFalse(ud.AllowHide, type + " can be hidden.");
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Each keyboard and mouse Raw Input knows is listed once, named by its numbers, with the objects of DirectInput's Keyboard or Mouse and none of their hardware opened; one DirectInput lists on its own is not listed twice")]
		public void Each_keyboard_and_mouse_is_listed_once()
		{
			using (var manager = new SharpDX.DirectInput.DirectInput())
			{
				var read = new DInputHelper.DeviceListRead { Devices = new System.Collections.Generic.List<SharpDX.DirectInput.DeviceInstance>() };
				DInputHelper.FindKeyMouseDevices(read, manager, new System.Collections.Generic.Dictionary<string, SharpDX.DirectInput.DeviceInstance>());
				if (read.KeyMouseDevices.Count == 0)
					Assert.Inconclusive("This machine has no keyboard or mouse Raw Input lists.");
				foreach (var listing in read.KeyMouseDevices)
				{
					Assert.IsFalse(RawInputKeyMouse.IsPseudoDevice(listing.Device.InterfacePath), listing.Name + " is a virtual device.");
					StringAssert.StartsWith(listing.Name, listing.Device.IsKeyboard ? "Keyboard " : "Mouse ");
					Assert.IsNotNull(listing.Objects, listing.Name + " has no objects.");
					Assert.IsTrue(listing.Objects.Buttons > 0, listing.Name + " has no buttons.");
					if (!listing.Device.IsKeyboard)
						Assert.IsTrue(listing.Objects.AxisMask != 0 && listing.Objects.RelativeMask != 0, listing.Name + " has no movement axes.");
				}
				Assert.AreEqual(read.KeyMouseDevices.Count, read.KeyMouseDevices.Select(x => x.Device.InstanceGuid).Distinct().Count(), "A keyboard or mouse is listed twice.");
				var twins = read.KeyMouseDevices.ToDictionary(x => x.Device.InterfacePath, x => (SharpDX.DirectInput.DeviceInstance)null, StringComparer.OrdinalIgnoreCase);
				var again = new DInputHelper.DeviceListRead { Devices = new System.Collections.Generic.List<SharpDX.DirectInput.DeviceInstance>() };
				DInputHelper.FindKeyMouseDevices(again, manager, twins);
				Assert.AreEqual(0, again.KeyMouseDevices.Count, "A keyboard or mouse DirectInput lists on its own is listed again.");
			}
		}

		[DllImport("user32.dll", SetLastError = true)]
		static extern uint GetRegisteredRawInputDevices([Out] RegisteredDevice[] devices, ref uint count, uint size);

		[StructLayout(LayoutKind.Sequential)]
		struct RegisteredDevice
		{
			public ushort UsagePage;
			public ushort Usage;
			public uint Flags;
			public IntPtr Target;
		}

		static RegisteredDevice[] Registered()
		{
			uint count = 0;
			var size = (uint)Marshal.SizeOf(typeof(RegisteredDevice));
			GetRegisteredRawInputDevices(null, ref count, size);
			var devices = new RegisteredDevice[count];
			if (count > 0)
				GetRegisteredRawInputDevices(devices, ref count, size);
			return devices.Take((int)count).ToArray();
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The hub registers keyboards and mice only while asked, with input-sink and no flag that takes input, and unregisters them at once; fifty rounds leak no handle")]
		public void Registration_comes_and_goes_with_the_option()
		{
			var hub = new RawInputHub();
			hub.Start();
			try
			{
				Assert.IsFalse(Registered().Any(x => x.UsagePage == 1 && (x.Usage == 6 || x.Usage == 2)), "Keyboards or mice are registered before anything asked.");
				var handles = Process.GetCurrentProcess().HandleCount;
				for (var round = 0; round < 50; round++)
				{
					hub.SetKeyboardMouse(true);
					WaitFor(() => hub.KeyMouseActive, "The hub did not register keyboards and mice.");
					var registered = Registered();
					var keyboard = registered.Single(x => x.UsagePage == 1 && x.Usage == 6);
					var mouse = registered.Single(x => x.UsagePage == 1 && x.Usage == 2);
					Assert.AreEqual(hub.WindowHandle, keyboard.Target, "Keyboards go to the hub's window.");
					Assert.AreEqual(hub.WindowHandle, mouse.Target, "Mice go to the hub's window.");
					// RIDEV_INPUTSINK only: nothing that stops other programs getting the keys, the hotkeys or the mouse.
					Assert.AreEqual(0x100u, keyboard.Flags & ~0x2000u, "Keyboard flags.");
					Assert.AreEqual(0x100u, mouse.Flags & ~0x2000u, "Mouse flags.");
					hub.SetKeyboardMouse(false);
					WaitFor(() => !hub.KeyMouseActive, "The hub did not unregister keyboards and mice.");
					Assert.IsFalse(Registered().Any(x => x.UsagePage == 1 && (x.Usage == 6 || x.Usage == 2)), "Keyboards or mice are still registered.");
				}
				Assert.IsTrue(Process.GetCurrentProcess().HandleCount - handles < 20, "Handles grew from " + handles + " to " + Process.GetCurrentProcess().HandleCount + " over fifty rounds.");
			}
			finally
			{
				hub.Stop();
			}
			Assert.IsFalse(Registered().Any(x => x.UsagePage == 1 && (x.Usage == 6 || x.Usage == 2)), "Stopping the hub left keyboards or mice registered.");
		}

		[TestMethod, TestCategory("devices")]
		[Description("A hub asked for keyboards before it starts registers them when it starts, and not again once stopped")]
		public void A_hub_asked_before_it_starts_registers_at_the_start()
		{
			var hub = new RawInputHub();
			hub.SetKeyboardMouse(true);
			hub.Start();
			try
			{
				WaitFor(() => hub.KeyMouseActive, "The hub did not register keyboards and mice at its start.");
				Assert.IsNull(hub.KeyMouseError);
			}
			finally
			{
				hub.Stop();
			}
			Assert.IsFalse(hub.KeyMouseActive, "Stopped, the hub still holds the registration.");
		}

		static void WaitFor(Func<bool> condition, string failure)
		{
			var clock = Stopwatch.StartNew();
			while (!condition() && clock.ElapsedMilliseconds < 3000)
				Thread.Sleep(5);
			Assert.IsTrue(condition(), failure);
		}
	}
}
