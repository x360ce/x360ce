// @under-test: App.v4/Common/DInput/XInputReorderRunner.cs, App.v4/Common/DInput/XInputReorderPlan.cs
// @area: devices   @layer: unit
using JocysCom.ClassLibrary.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using static x360ce.Tests.LogFixtures;
using static x360ce.Tests.StandInXInputFixtures;

namespace x360ce.Tests
{
	/// <summary>Auto-Order puts every controller in its own place, whichever of the free places Windows gives a new one.</summary>
	/// <remarks>
	/// Which one that is differs. It is the lowest on the PC this was written on, with both drivers. On one with a real Xbox
	/// One controller switched off, four virtual ones of ViGEmBus were given XInput 2, 3, 4 and 1. An order planned for one of
	/// these puts every controller in a wrong place where the other holds, and XInput shows them all alike. Here the driver,
	/// XInput, the list of devices and the copy that runs as Administrator are stand-ins, so nothing is made or switched on
	/// the machine.
	/// </remarks>
	[TestClass]
	public class XInputReorderRunnerTest
	{
		/// <summary>Which of the free places the stand-in Windows gives a new controller.</summary>
		public enum Gives
		{
			/// <summary>The lowest.</summary>
			Lowest,
			/// <summary>To a virtual one the place after as many as there are virtual ones, when it is free, and otherwise the lowest.</summary>
			AfterTheOthers,
			/// <summary>The highest, which nobody has seen yet.</summary>
			Highest,
		}

		/// <summary>The controllers of the stand-in Windows, each with its XInput place and its line in the list of devices.</summary>
		class Machine
		{
			/// <summary>How long Windows still lists a virtual controller that has gone.</summary>
			const int ListedMs = 150;

			readonly Gives _gives;
			readonly FakePad[] _numbers = new FakePad[16];
			readonly int[] _listedUntil = new int[16];

			/// <summary>What holds each place: a <see cref="FakePad"/>, the name of a real controller, or null.</summary>
			public readonly object[] Places = new object[4];

			/// <summary>The real controllers that are switched on and have no place.</summary>
			public readonly List<string> Placeless = new List<string>();

			public readonly FakeDriver Driver;

			public readonly ElevatedDevicesTest.PretendAdministrator Administrator;

			/// <summary>A place XInput goes on showing as taken after a virtual controller has left it, or -1.</summary>
			public int StaysTaken = -1;

			/// <summary>Whether XInput had been asked since the program let go of it, each time a real controller was switched off.</summary>
			public readonly List<bool> AskedWhenSwitchedOff = new List<bool>();

			public Machine(Gives gives)
			{
				_gives = gives;
				Driver = new FakeDriver { Plugged = pad => { Arrive(pad); pad.Gone = () => Leave(pad); } };
				Administrator = new ElevatedDevicesTest.PretendAdministrator
				{
					Answer = (id, on) =>
					{
						if (on)
							Arrive(id);
						else
						{
							AskedWhenSwitchedOff.Add(SystemXInput._Attempted);
							Leave(id);
						}
						return true;
					},
				};
			}

			public void Arrive(object controller)
			{
				lock (this)
				{
					var pad = controller as FakePad;
					if (pad != null)
						// The number is free again at once, although Windows still lists the last one that had it.
						_numbers[Array.IndexOf(_numbers, null)] = pad;
					var free = Enumerable.Range(0, 4).Where(i => Places[i] == null).ToArray();
					var place = free.Length == 0 ? -1 : _gives == Gives.Highest ? free.Last() : free[0];
					var after = _numbers.Count(x => x != null);
					if (_gives == Gives.AfterTheOthers && pad != null && free.Contains(after))
						place = after;
					if (pad != null)
						pad.Place = place;
					if (place >= 0)
						Places[place] = controller;
					else if (pad == null)
						Placeless.Add((string)controller);
					Show();
				}
			}

			void Leave(object controller)
			{
				lock (this)
				{
					var number = Array.IndexOf(_numbers, controller as FakePad);
					if (controller is FakePad)
					{
						_numbers[number] = null;
						_listedUntil[number] = unchecked(Environment.TickCount + ListedMs);
					}
					var place = Array.IndexOf(Places, controller);
					if (place >= 0)
						Places[place] = controller is FakePad && place == StaysTaken ? "nobody" : null;
					Show();
				}
			}

			/// <summary>Has the stand-in XInput show what there is.</summary>
			void Show()
			{
				for (var i = 0; i < 4; i++)
					Products[i] = Places[i] is FakePad ? DInputHelper.VirtualProduct : (ushort)0x02FF;
				Volatile.Write(ref Taken, Enumerable.Range(0, 4).Where(i => Places[i] != null).Sum(i => 1 << i));
			}

			static string Name(int number)
			{
				return @"USB\VID_045E&PID_028E&IG_00\" + (number + 1).ToString("00");
			}

			/// <summary>The name Windows lists this controller by.</summary>
			public string NameOf(FakePad pad)
			{
				lock (this)
					return Name(Array.IndexOf(_numbers, pad));
			}

			/// <summary>The virtual controllers in the list of devices, also those that have only just gone.</summary>
			public DeviceInfo[] Listed()
			{
				lock (this)
					return Enumerable.Range(0, _numbers.Length)
						.Where(i => _numbers[i] != null || _listedUntil[i] != 0 && unchecked(_listedUntil[i] - Environment.TickCount) > 0)
						.Select(i => new DeviceInfo { DeviceId = Name(i), HardwareIds = Name(i), ParentDeviceId = "not listed" }).ToArray();
			}

			public override string ToString()
			{
				return string.Join(" ", Places.Select(x => x == null ? "-" : x is FakePad ? ((FakePad)x).Number.ToString() : x.ToString()));
			}
		}

		/// <summary>Puts controllers in this order on the stand-in Windows, and looks at what came of it before anything is put back.</summary>
		/// <param name="order">A character for each place: a digit for that tab’s virtual controller, a letter for a real one, and - for a place kept free.</param>
		static void Run(Machine machine, string order, Action<XInputReorderRunner, bool, DInputHelper> look)
		{
			var helper = Global.DHelper;
			var settle = XInputReorderRunner.Settle;
			var makeSwitch = XInputReorderRunner.MakeSwitch;
			var pending = XInputReorderRunner.PendingFile;
			var file = Path.GetTempFileName();
			XInputReorderRunner.Settle = TimeSpan.Zero;
			XInputReorderRunner.MakeSwitch = () => new ElevatedDevices(machine.Administrator.Start);
			XInputReorderRunner.PendingFile = () => file;
			try
			{
				Logged(() => WithStandInXInput(() => VirtualPadFixtures.WithDriver(machine.Driver, () =>
				{
					XInputPlaces.ReadMachine = machine.Listed;
					// The real ones were there first, so each is in the way of a tab.
					foreach (var real in order.Where(char.IsLetter))
						machine.Arrive(real.ToString());
					var plan = XInputReorderPlan.For(order.Select((x, i) => x == '-' ? XInputReorderPlan.Entry.FreePlace(i)
						: char.IsLetter(x) ? new XInputReorderPlan.Entry { HardwareId = x.ToString(), Name = "real " + x, Place = Array.IndexOf(machine.Places, x.ToString()) }
						: new XInputReorderPlan.Entry { HardwareId = "Controller " + x, IsVirtual = true, IsOurs = true, Waiting = true, Driver = machine.Driver, Pad = x - '0' }).ToArray());
					Assert.IsNull(plan.Refusal, order);
					Assert.AreNotEqual(0, plan.Steps.Count, order + ": there is nothing to do, so the test shows nothing.");
					var runner = new XInputReorderRunner();
					Global.DHelper = new DInputHelper();
					try
					{
						var done = runner.Run(plan);
						look(runner, done, Global.DHelper);
					}
					finally
					{
						// Its controllers go with it, while the stand-in XInput is still there to show it.
						Global.DHelper.Dispose();
						Global.DHelper = helper;
					}
				})));
			}
			finally
			{
				XInputReorderRunner.Settle = settle;
				XInputReorderRunner.MakeSwitch = makeSwitch;
				XInputReorderRunner.PendingFile = pending;
				File.Delete(file);
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Auto-Order puts every controller in its own place, whichever of the free places Windows gives a new one, and leaves no temporary one")]
		[DataRow(Gives.Lowest)]
		[DataRow(Gives.AfterTheOthers)]
		[DataRow(Gives.Highest)]
		public void Every_controller_gets_its_own_place(Gives gives)
		{
			var wrong = new List<string>();
			foreach (var order in new[] { "1234", "-2-4", "--3", "123x", "x2y4", "1xyz", "12-4" })
			{
				var machine = new Machine(gives);
				Run(machine, order, (runner, done, helper) =>
				{
					var report = order + " came out as " + machine + Environment.NewLine + runner;
					for (var i = 0; i < 4; i++)
					{
						var wanted = i < order.Length ? order[i] : '-';
						var pad = machine.Places[i] as FakePad;
						if (!char.IsDigit(wanted))
						{
							if (!Equals(machine.Places[i], wanted == '-' ? null : wanted.ToString()))
								wrong.Add(report);
							continue;
						}
						if (pad == null || pad.Number != i + 1)
							wrong.Add(report);
						else if (helper.Pads[i] != pad || helper.XiPlaceForPad[i] != i || helper.OurHardware[i] != machine.NameOf(pad))
							wrong.Add("The program does not know where Controller " + (i + 1) + " is: XInput " + (helper.XiPlaceForPad[i] + 1)
								+ ", " + (helper.OurHardware[i] ?? "no device") + " and not " + machine.NameOf(pad) + ". " + report);
					}
					if (!done)
						wrong.Add("It says it did not succeed: " + report);
					if (machine.Driver.Temporary.Any(x => !x.IsDisposed))
						wrong.Add("A temporary controller is left: " + report);
				});
			}
			Assert.AreEqual(0, wrong.Distinct().Count(), string.Join(Environment.NewLine, wrong.Distinct()));
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("When a controller cannot be made, the real ones are switched on again and find a free place, and nothing Auto-Order made is left")]
		public void Real_controllers_come_back_when_one_cannot_be_made()
		{
			var machine = new Machine(Gives.Lowest);
			var arrive = machine.Driver.Plugged;
			machine.Driver.Plugged = pad =>
			{
				arrive(pad);
				if (pad.Number == 1)
					machine.Driver.Refusal = VirtualError.Other;
			};
			Run(machine, "12xy", (runner, done, helper) =>
			{
				Assert.IsFalse(done, "An order without Controller 2 is called done." + Environment.NewLine + runner);
				StringAssert.Contains(runner.Failure, "Controller 2");
				CollectionAssert.AreEquivalent(new[] { "off x", "off y", "on x", "on y" }, machine.Administrator.Switched, "A real controller was left switched off.");
				CollectionAssert.AreEqual(new string[0], machine.Placeless, "A real controller was switched on while temporary ones held every place: " + machine);
				Assert.IsTrue(machine.Driver.Made.All(x => x.IsDisposed), "A controller made for an order that did not come out is left: " + machine);
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("When the place freed for a real controller stays taken, the controller is switched on only once the temporary ones are gone, so it finds another")]
		public void A_real_controller_finds_another_place_when_its_own_stays_taken()
		{
			var machine = new Machine(Gives.Lowest) { StaysTaken = 0 };
			Run(machine, "x2", (runner, done, helper) =>
			{
				Assert.IsFalse(done, "The order is called done: " + machine + Environment.NewLine + runner);
				StringAssert.Contains(runner.Failure, "XInput 1 is not free");
				CollectionAssert.AreEqual(new[] { "off x", "on x" }, machine.Administrator.Switched, "The real controller was left switched off.");
				CollectionAssert.AreEqual(new string[0], machine.Placeless, "The real controller was switched on while temporary ones held the other places: " + machine);
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("XInput is let go of before a real controller is switched off and not asked until all are, as it would hold them open")]
		public void Xinput_is_not_asked_while_real_controllers_are_switched_off()
		{
			var machine = new Machine(Gives.Lowest);
			Run(machine, "1xy", (runner, done, helper) => Assert.IsTrue(done, runner.ToString()));
			CollectionAssert.AreEqual(new[] { false, false }, machine.AskedWhenSwitchedOff, "XInput was asked while real controllers were being switched off.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A place held by a controller nobody asked about ends the order before any is made, and the real ones are switched on again")]
		public void A_controller_nobody_asked_about_ends_the_order()
		{
			var machine = new Machine(Gives.Lowest);
			machine.Arrive("a stranger");
			Run(machine, "1x", (runner, done, helper) =>
			{
				Assert.IsFalse(done, "The order is called done: " + machine + Environment.NewLine + runner);
				StringAssert.Contains(runner.Failure, "another controller");
				Assert.AreEqual(0, machine.Driver.Made.Count, "A controller was made although one that cannot be moved is in the way.");
				CollectionAssert.AreEqual(new[] { "off x", "on x" }, machine.Administrator.Switched, "The real controller was left switched off.");
			});
		}
	}
}
