// @under-test: App.v4/VirtualPads/VirtualPad.cs, App.v4/VirtualPads/X360cePad.cs, App.v4/VirtualPads/X360ceDriver.cs, App.v4/VirtualPads/ViGEmBusPad.cs, App.v4/VirtualPads/ViGEmBusDriver.cs, App.v4/Common/DInput/VirtualDriverInstaller.cs, App.v4/Common/DInput/XInputReorderRunner.cs
// @area: devices   @layer: integration-db
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32.SafeHandles;
using SharpDX.XInput;
using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;

namespace x360ce.Tests
{
	/// <summary>A controller of each driver, made by the driver itself and looked at through Windows.</summary>
	/// <remarks>
	/// This plugs real controllers in, so each test needs its driver and says nothing without it. Whoever uses the PC
	/// meanwhile gets them too, so nothing is pressed and a stick only moves by a hair.
	/// </remarks>
	[TestClass]
	public class RealVirtualPadTest
	{
		/// <summary>Plugs in a controller, waits until XInput shows it, runs the action with its place, and takes it away whatever happened.</summary>
		static void WithController(IVirtualDriver driver, Action<IVirtualPad, int> action)
		{
			var before = DInputHelper.OccupiedPlaces();
			Assert.IsNotNull(before, "XInput does not answer before the test.");
			if (before.All(x => x))
				Assert.Inconclusive("All four XInput places are taken, so XInput can show no other controller.");
			var pad = VirtualPadFixtures.Plug(driver, 0);
			try
			{
				bool answered;
				var place = DInputHelper.WaitForPlace(before, pad.Version, out answered);
				Assert.IsTrue(place >= 0, "XInput does not show the controller of " + driver.Name + ".");
				action(pad, place);
			}
			finally
			{
				VirtualPadFixtures.TakeAway(pad);
			}
		}

		/// <summary>The sticks and buttons XInput reports in a place.</summary>
		static string Shown(int place)
		{
			SystemXInput.RawState state;
			return SystemXInput._GetState(place, out state) == 0
				? string.Join(" ", state.Buttons, state.LeftTrigger, state.RightTrigger, state.ThumbLX, state.ThumbLY, state.ThumbRX, state.ThumbRY)
				: "nothing";
		}

		/// <summary>Whether the program would offer to remove one of these devices as left behind.</summary>
		/// <remarks>Asked about a test's own controller only: Windows keeps a record of every one ViGEmBus ever made, and gives it to the next one with that number.</remarks>
		static bool IsLeftover(string[] ids)
		{
			return VirtualDriverInstaller.GetLeftoverVirtualPads().Any(x => ids.Contains(x.DeviceId, StringComparer.OrdinalIgnoreCase));
		}

		[TestMethod, TestCategory("devices")]
		[DataRow(VirtualDriverChoice.X360ce)]
		[DataRow(VirtualDriverChoice.ViGEmBus)]
		[Description("Windows shows a controller with the state it was sent, at rest from the start, and no more once it is taken away; the program always knows it for its own")]
		public void Windows_shows_a_controller_until_it_is_taken_away(VirtualDriverChoice choice)
		{
			var driver = VirtualPadFixtures.RealDriver(choice);
			var hardware = XInputPlaces.VirtualHardwareNow();
			string[] ids = null;
			var place = -1;
			WithController(driver, (pad, given) =>
			{
				place = given;
				Assert.IsTrue(pad.IsAttached);
				foreach (short x in new[] { 0, 300, 0 })
				{
					var state = new Gamepad { LeftThumbX = x };
					// A driver may take a state only once Windows asks for one, as the engine allows for.
					Ui.WaitFor(() => pad.Send(ref state) == SendResult.Sent && Shown(place) == "0 0 0 " + x + " 0 0 0" ? "shown" : null,
						TimeSpan.FromSeconds(10), "XInput to show the left stick at " + x + " and everything else at rest; it shows " + Shown(place));
				}
				var all = VirtualDriverInstaller.ReadControllerTree();
				var byId = VirtualDriverInstaller.IndexById(all);
				var made = all.Where(x => VirtualDriverInstaller.DriverOf(x, byId) == driver && VirtualDriverInstaller.IsOneOfOurs(x, byId)).ToArray();
				Assert.IsTrue(made.Length > 0, "The program does not know the controller for its own.");
				Assert.AreEqual(1, made.Select(x => XInputPlaces.HardwareOf(x, byId)).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
					"One controller is taken for several: " + string.Join(", ", made.Select(x => x.DeviceId)));
				ids = made.Select(x => x.DeviceId).ToArray();
				Assert.IsFalse(IsLeftover(ids), "The program offers to remove the controller it has just made.");
			});
			// Windows takes a moment to remove it, and it is no leftover in that moment either.
			Assert.IsFalse(IsLeftover(ids), "The program offers to remove the controller it has just taken away.");
			Ui.WaitFor(() => Shown(place) == "nothing" && XInputPlaces.VirtualHardwareNow().IsSubsetOf(hardware) ? "gone" : null,
				TimeSpan.FromSeconds(15), "Windows to remove the controller that was taken away");
			Assert.IsFalse(IsLeftover(ids), "The controller that was taken away is left behind.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[DataRow(VirtualDriverChoice.X360ce)]
		[DataRow(VirtualDriverChoice.ViGEmBus)]
		[Description("Nothing of a controller is left in Windows once the program has let go of it, so Windows removes its driver without a restart")]
		public void Nothing_is_left_of_a_controller_the_program_lets_go_of(VirtualDriverChoice choice)
		{
			var driver = VirtualPadFixtures.RealDriver(choice);
			WithController(driver, (pad, place) =>
			{
				Assert.AreNotEqual("nothing", Shown(place), "XInput was not asked about the controller, so it does not have it open.");
				var all = VirtualDriverInstaller.ReadControllerTree();
				var byId = VirtualDriverInstaller.IndexById(all);
				var names = all.Where(x => VirtualDriverInstaller.DriverOf(x, byId) == driver && VirtualDriverInstaller.IsOneOfOurs(x, byId))
					.Select(x => KernelName(x.DeviceId)).ToArray();
				Assert.IsTrue(names.Length > 0 && names.All(IsKept), "Windows does not show the controller under its own names: " + string.Join(", ", names));
				var helper = new DInputHelper();
				helper.Pads[0] = pad;
				Assert.IsTrue(helper.ReleaseForDeviceRemoval(TimeSpan.FromSeconds(10)), "The controller was not let go of.");
				// The desktop of Windows opens every controller as well, and notices about a second late that one has gone.
				Ui.WaitFor(() => names.Any(IsKept) ? null : "gone", TimeSpan.FromSeconds(10),
					"Windows to drop the controller. Something still has it open, and Windows would ask for a restart to remove its driver");
			});
		}

		/// <summary>The name Windows itself uses for a device, such as \Device\000007df.</summary>
		static string KernelName(string deviceId)
		{
			uint device;
			uint type;
			var name = new char[200];
			var size = name.Length * sizeof(char);
			Assert.AreEqual(0, CM_Locate_DevNode(out device, deviceId, 0), "Windows does not list " + deviceId + ".");
			Assert.AreEqual(0, CM_Get_DevNode_Registry_Property(device, PhysicalDeviceObjectName, out type, name, ref size, 0), deviceId + " has no name.");
			return new string(name, 0, Array.IndexOf(name, '\0'));
		}

		/// <summary>Whether Windows still has the device: one that was taken away stays until the last program has closed it.</summary>
		static bool IsKept(string kernelName)
		{
			using (var file = CreateFile(@"\\?\GLOBALROOT" + kernelName, 0, 7, IntPtr.Zero, 3, 0, IntPtr.Zero))
				return !file.IsInvalid || Marshal.GetLastWin32Error() != ErrorFileNotFound;
		}

		const int ErrorFileNotFound = 2;
		const uint PhysicalDeviceObjectName = 15;

		[DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
		static extern int CM_Locate_DevNode(out uint device, string deviceId, uint flags);

		[DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_Registry_PropertyW", CharSet = CharSet.Unicode)]
		static extern int CM_Get_DevNode_Registry_Property(uint device, uint property, out uint type, [Out] char[] value, ref int size, uint flags);

		[DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

		[TestMethod, TestCategory("devices"), TestCategory("force-feedback")]
		[DataRow(VirtualDriverChoice.X360ce)]
		[DataRow(VirtualDriverChoice.ViGEmBus)]
		[Description("The force a game asks for through XInput reaches the controller, for the right motor and in strength, and ends when the game ends it")]
		public void A_games_force_reaches_the_controller(VirtualDriverChoice choice)
		{
			WithController(VirtualPadFixtures.RealDriver(choice), (pad, place) =>
			{
				// Windows itself stops the motors of a new controller, which counts as a game asking for nothing.
				foreach (var asked in new[] { new[] { 200, 50 }, new[] { 0, 0 } })
				{
					var sent = SystemXInput.SetVibration(place, (ushort)(asked[0] * 257), (ushort)(asked[1] * 257), TimeSpan.FromSeconds(5));
					Assert.IsTrue(sent == true, "XInput did not take the force.");
					var last = "nothing";
					Ui.WaitFor(() =>
					{
						PadForces forces;
						if (!pad.TakeForces(out forces))
							return null;
						last = forces.Large + " and " + forces.Small;
						// Windows passes our driver’s controllers a strength in hundredths.
						return Math.Abs(forces.Large - asked[0]) <= 3 && Math.Abs(forces.Small - asked[1]) <= 3 ? last : null;
					}, TimeSpan.FromSeconds(10), "the force " + asked[0] + " and " + asked[1] + " to arrive; the last was " + last);
				}
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("performance")]
		[DataRow(VirtualDriverChoice.X360ce)]
		[DataRow(VirtualDriverChoice.ViGEmBus)]
		[Description("Sending states and asking for forces makes nothing for the collector, however busy the driver is")]
		public void Feeding_a_controller_makes_nothing_for_the_collector(VirtualDriverChoice choice)
		{
			WithController(VirtualPadFixtures.RealDriver(choice), (pad, place) =>
			{
				var state = new Gamepad();
				var turn = 0;
				var sent = 0;
				Action passes = () =>
				{
					for (var i = 0; i < 2000; i++)
					{
						PadForces forces;
						state.LeftThumbX = (short)(++turn % 300);
						if (pad.Send(ref state) == SendResult.Sent)
							sent++;
						pad.TakeForces(out forces);
					}
				};
				// Once for what is only made the first time.
				passes();
				sent = 0;
				Assert.AreEqual(0L, Allocations.FewestBytes(5, passes), "Feeding a controller makes work for the collector on every pass.");
				Assert.IsTrue(sent > 0 && pad.IsAttached, "The driver took no state, so the test shows nothing.");
			});
		}

		[TestMethod, TestCategory("devices")]
		[Description("A tab’s number that is still in use is waited for, as after Windows was slow to remove the last one, and another is taken when nobody lets go of it")]
		public void A_number_in_use_is_waited_for_and_then_replaced()
		{
			var driver = VirtualPadFixtures.RealDriver(VirtualDriverChoice.X360ce);
			IVirtualPad first = null;
			IVirtualPad second = null;
			IVirtualPad third = null;
			try
			{
				// 0 gives the highest free number, which no tab of an x360ce that runs meanwhile uses.
				first = VirtualPadFixtures.Plug(driver, 0);
				var number = ((X360cePad)first).Number;
				var waiting = Task.Run(() => VirtualPadFixtures.Plug(driver, number));
				Assert.IsFalse(waiting.Wait(500), "A controller was made while its number was in use.");
				first.Dispose();
				second = waiting.Result;
				Assert.AreEqual(number, ((X360cePad)second).Number, "The tab’s controller came back as another one, which a game does not know.");
				Assert.AreEqual(0x3600 + number, second.Version, "XInput can’t tell the controller from others by its version number.");
				// Nobody lets go of it now, as when another program has it.
				var watch = Stopwatch.StartNew();
				third = VirtualPadFixtures.Plug(driver, number);
				Assert.AreNotEqual(number, ((X360cePad)third).Number, "Two controllers have one number.");
				Assert.IsTrue(watch.ElapsedMilliseconds >= 4900, "Another number was taken after only " + watch.ElapsedMilliseconds + " ms.");
			}
			finally
			{
				VirtualPadFixtures.TakeAway(first, second, third);
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[DataRow(VirtualDriverChoice.X360ce)]
		[DataRow(VirtualDriverChoice.ViGEmBus)]
		[Description("Auto-Order puts each tab’s controller in the tab’s own place, as the stick of each shows, and leaves the places between them free")]
		public void Auto_Order_puts_each_controller_in_its_own_place(VirtualDriverChoice choice)
		{
			var driver = VirtualPadFixtures.RealDriver(choice);
			var start = DInputHelper.OccupiedPlaces();
			if (start == null || start.Any(x => x))
				Assert.Inconclusive("Only with all four XInput places empty is it known what they should hold at the end.");
			var tabs = new[] { 2, 4 };
			var plan = XInputReorderPlan.For(XInputReorderPlan.ByController(tabs.Select(tab =>
				new XInputReorderPlan.Entry { HardwareId = "Controller " + tab, IsVirtual = true, IsOurs = true, Waiting = true, Driver = driver, Pad = tab }).ToArray()));
			Assert.IsTrue(plan.TemporaryDriver == driver && !plan.NeedsElevation, "The plan is another one:" + Environment.NewLine + plan);
			var options = SettingsManager.Options;
			var second = options.VirtualDriver2;
			var fourth = options.VirtualDriver4;
			options.VirtualDriver2 = options.VirtualDriver4 = choice;
			var helper = Global.DHelper;
			Global.DHelper = new DInputHelper();
			try
			{
				var runner = new XInputReorderRunner();
				Assert.IsTrue(runner.Run(plan), runner.ToString());
				foreach (var tab in tabs)
				{
					Assert.AreEqual(tab - 1, Global.DHelper.XiPlaceForPad[tab - 1], "The program does not know where Controller " + tab + " is." + Environment.NewLine + runner);
					Assert.IsNotNull(Global.DHelper.OurHardware[tab - 1], "The program does not know which controller is that of Controller " + tab + "." + Environment.NewLine + runner);
				}
				// XInput shows all controllers of ViGEmBus alike, so only what each one sends tells them apart.
				Ui.WaitFor(() =>
				{
					foreach (var tab in tabs)
					{
						var state = new Gamepad { LeftThumbX = (short)(tab * 100) };
						Global.DHelper.Pads[tab - 1].Send(ref state);
					}
					return Shown(0) == "nothing" && Shown(1) == "0 0 0 200 0 0 0" && Shown(2) == "nothing" && Shown(3) == "0 0 0 400 0 0 0" ? "shown" : null;
				}, TimeSpan.FromSeconds(10), "XInput 2 to show Controller 2, XInput 4 to show Controller 4, and the others nothing");
			}
			finally
			{
				Global.DHelper.Dispose();
				Global.DHelper = helper;
				options.VirtualDriver2 = second;
				options.VirtualDriver4 = fourth;
				VirtualPadFixtures.TakeAway();
			}
		}
	}
}
