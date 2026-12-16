using JocysCom.ClassLibrary.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Linq;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;

namespace x360ce.Tests
{
	/// <summary>A virtual controller with no driver behind it.</summary>
	internal class FakePad : IVirtualPad
	{
		/// <summary>The controller tab it was plugged in for, 1 to 4, or 0 for a temporary one.</summary>
		public int Number;

		/// <summary>The place the stand-in XInput shows it in, 0 to 3, where a test says so.</summary>
		public int Place = -1;

		public ushort Version { get; set; }
		public bool IsAttached { get; set; } = true;
		public string Problem { get; set; }

		/// <summary>What becomes of each state while the controller is there.</summary>
		public SendResult Answer = SendResult.Sent;

		/// <summary>How many states it was handed, and the last one.</summary>
		public int Sends;
		public Gamepad Last;

		/// <summary>Whether x360ce took it away.</summary>
		public bool IsDisposed;

		/// <summary>Called once when it goes, whichever way.</summary>
		public Action Gone;

		PadForces _forces;
		bool _hasForces;

		/// <summary>A game asks for this force.</summary>
		public void Rumble(byte large, byte small)
		{
			_forces = new PadForces { Large = large, Small = small };
			_hasForces = true;
		}

		/// <summary>The driver takes the controller away.</summary>
		public void Lose(string problem)
		{
			Problem = problem;
			Leave();
		}

		public SendResult Send(ref Gamepad state)
		{
			if (!IsAttached)
				return SendResult.Gone;
			Sends++;
			Last = state;
			return Answer;
		}

		public bool TakeForces(out PadForces forces)
		{
			forces = _forces;
			var isNew = _hasForces;
			_hasForces = false;
			return isNew;
		}

		public void Dispose()
		{
			IsDisposed = true;
			Leave();
		}

		void Leave()
		{
			if (!IsAttached)
				return;
			IsAttached = false;
			if (Gone != null)
				Gone();
		}
	}

	/// <summary>A driver that makes <see cref="FakePad"/>s. Installed and running unless a test says otherwise.</summary>
	internal class FakeDriver : IVirtualDriver
	{
		public string Name { get; set; } = "stand-in driver";
		public string ControllerName { get; set; } = "Stand-in Controller";
		public bool CanRun { get; set; } = true;
		public bool IsReady { get { return Installed != null && IsRunning; } }
		public Version SuppliedVersion { get; set; } = new Version(1, 0, 0, 0);
		public bool ArrivesWithHint { get; set; }

		/// <summary>The version that is installed, or null for none, and whether it runs.</summary>
		public Version Installed = new Version(1, 0, 0, 0);
		public bool IsRunning = true;

		/// <summary>Why it makes no controller, or None while it does, and the same in the words of Windows.</summary>
		public VirtualError Refusal;
		public string Answer;

		/// <summary>The numbers it was asked for, the controllers it made, and what happens as each is plugged in.</summary>
		public readonly List<int> Asked = new List<int>();
		public readonly List<FakePad> Made = new List<FakePad>();
		public Action<FakePad> Plugged;

		/// <summary>The names of the calls to <see cref="Install"/> and <see cref="Uninstall"/>, in order.</summary>
		public readonly List<string> Changes = new List<string>();

		/// <summary>Whether Windows needs a restart to finish removing it.</summary>
		public bool RestartNeeded;

		/// <summary>Whether it stays as it is, whatever is asked: a setup that was closed, or files that could not be written.</summary>
		public bool ChangeFails;

		/// <summary>The tabs’ own controllers it made, without the temporary ones.</summary>
		public FakePad[] Own { get { return Made.Where(x => x.Number != 0).ToArray(); } }

		/// <summary>The temporary controllers it made.</summary>
		public FakePad[] Temporary { get { return Made.Where(x => x.Number == 0).ToArray(); } }

		public Version GetVersion()
		{
			return Installed;
		}

		public IVirtualPad Plug(int number, out VirtualError error, out string answer)
		{
			Asked.Add(number);
			error = Refusal;
			answer = Answer;
			if (Refusal != VirtualError.None)
				return null;
			var pad = new FakePad { Number = number };
			Made.Add(pad);
			if (Plugged != null)
				Plugged(pad);
			return pad;
		}

		public bool IsBus(DeviceInfo device)
		{
			return false;
		}

		public bool IsOurs(string deviceId)
		{
			return false;
		}

		public bool Install()
		{
			Changes.Add(nameof(Install));
			if (ChangeFails)
				return false;
			Installed = SuppliedVersion;
			IsRunning = true;
			return true;
		}

		public bool Uninstall(out bool restartNeeded)
		{
			Changes.Add(nameof(Uninstall));
			restartNeeded = RestartNeeded;
			if (RestartNeeded || ChangeFails)
				return false;
			Installed = null;
			return true;
		}
	}

	/// <summary>The drivers for virtual controllers a test runs with: stand-ins, or a real one of this PC.</summary>
	internal static class VirtualPadFixtures
	{
		/// <summary>Runs the action with this as the only driver installed, or with none, and puts the real ones back after.</summary>
		public static void WithDriver(FakeDriver driver, Action action)
		{
			WithDrivers(driver ?? new FakeDriver { Installed = null }, new FakeDriver { Name = "ViGEmBus", Installed = null }, action);
		}

		/// <summary>Runs the action with these drivers, and puts the real ones back after. No device of this PC is seen meanwhile.</summary>
		public static void WithDrivers(IVirtualDriver x360ce, IVirtualDriver viGEmBus, Action action)
		{
			var drivers = VirtualDrivers.All.ToArray();
			var machine = XInputPlaces.ReadMachine;
			VirtualDrivers.X360ce = x360ce;
			VirtualDrivers.ViGEmBus = viGEmBus;
			XInputPlaces.ReadMachine = () => new DeviceInfo[0];
			try
			{
				action();
			}
			finally
			{
				VirtualDrivers.X360ce = drivers[0];
				VirtualDrivers.ViGEmBus = drivers[1];
				XInputPlaces.ReadMachine = machine;
			}
		}

		/// <summary>A real driver of this PC. Without it the test can’t say anything.</summary>
		public static IVirtualDriver RealDriver(VirtualDriverChoice choice = VirtualDriverChoice.Automatic)
		{
			var driver = VirtualDrivers.For(choice);
			if (driver == null)
				Assert.Inconclusive("No driver for virtual controllers is installed on this PC (" + choice + ").");
			return driver;
		}

		/// <summary>A controller of a real driver. The test takes it away with <see cref="TakeAway"/>.</summary>
		public static IVirtualPad Plug(IVirtualDriver driver, int number)
		{
			VirtualError error;
			string answer;
			var pad = driver.Plug(number, out error, out answer);
			Assert.IsNotNull(pad, driver.Name + " made no controller: " + error + ", " + answer);
			return pad;
		}

		/// <summary>Takes controllers of a real driver away, and waits until it has let go of them.</summary>
		public static void TakeAway(params IVirtualPad[] pads)
		{
			foreach (var pad in pads)
				if (pad != null)
					pad.Dispose();
			Assert.IsTrue(VirtualPad.WaitForClosing(TimeSpan.FromSeconds(15)), "The driver did not let go of a controller.");
		}
	}
}
