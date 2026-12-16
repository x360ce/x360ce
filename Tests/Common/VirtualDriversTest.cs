// @under-test: App.v4/VirtualPads/VirtualDrivers.cs, App.v4/VirtualPads/IVirtualDriver.cs, App.v4/VirtualPads/X360ceDriver.cs, App.v4/Common/Options.cs, App.v4/Common/DInput/VirtualDriverInstaller.cs, App.v4/Common/DInput/XInputReorderRunner.cs, App.v4/Resources/VirtualPad
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Text;
using System.Text.RegularExpressions;
using x360ce.App;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;

namespace x360ce.Tests
{
	/// <summary>Which driver makes a virtual controller, which one is offered, and the files x360ce’s own one is installed from.</summary>
	[TestClass]
	public class VirtualDriversTest
	{
		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The choices name the drivers in their order, x360ce’s own one is the first, and every tab leaves the choice to the program until somebody makes it")]
		public void The_choices_name_the_drivers_in_their_order()
		{
			// A choice is stored by its name or number, so neither may come to mean another driver.
			Assert.AreEqual(0, (int)VirtualDriverChoice.Automatic);
			Assert.AreEqual(1, (int)VirtualDriverChoice.X360ce);
			Assert.AreEqual(2, (int)VirtualDriverChoice.ViGEmBus);
			Assert.AreEqual(Enum.GetValues(typeof(VirtualDriverChoice)).Length - 1, VirtualDrivers.All.Length, "A driver has no choice, or a choice no driver.");
			Assert.IsInstanceOfType(VirtualDrivers.All[0], typeof(X360ceDriver), "x360ce’s own driver is not the preferred one.");
			Assert.AreSame(VirtualDrivers.All[0], VirtualDrivers.X360ce);
			Assert.AreSame(VirtualDrivers.X360ce, VirtualDrivers.Named(VirtualDriverChoice.X360ce));
			Assert.IsInstanceOfType(VirtualDrivers.ViGEmBus, typeof(ViGEmBusDriver));
			Assert.AreSame(VirtualDrivers.ViGEmBus, VirtualDrivers.Named(VirtualDriverChoice.ViGEmBus));
			Assert.IsNull(VirtualDrivers.Named(VirtualDriverChoice.Automatic), "Automatic names a driver.");
			var options = new Options();
			for (var i = 0; i < 4; i++)
				Assert.AreEqual(VirtualDriverChoice.Automatic, options.GetVirtualDriver(i), "Controller " + (i + 1) + " starts with a driver chosen.");
			options.VirtualDriver3 = VirtualDriverChoice.ViGEmBus;
			CollectionAssert.AreEqual(new[] { VirtualDriverChoice.Automatic, VirtualDriverChoice.Automatic, VirtualDriverChoice.ViGEmBus, VirtualDriverChoice.Automatic },
				Enumerable.Range(0, 4).Select(options.GetVirtualDriver).ToArray(), "The choice for one tab is another’s.");
		}

		/// <summary>A driver that is running, stopped (installed, but not running), missing, or unable to run on this version of Windows.</summary>
		static FakeDriver Driver(string state)
		{
			return new FakeDriver
			{
				Name = state,
				Installed = state == "running" || state == "stopped" ? new Version(1, 0, 0, 0) : null,
				IsRunning = state == "running",
				CanRun = state != "unable",
			};
		}

		/// <summary>What <see cref="VirtualDrivers"/> answers for a choice, with the two drivers in these states: 1 for x360ce’s own, 2 for ViGEmBus, 0 for none.</summary>
		static string Answers(string ours, string viGEmBus, VirtualDriverChoice choice)
		{
			var drivers = new[] { Driver(ours), Driver(viGEmBus) };
			var answers = "";
			VirtualPadFixtures.WithDrivers(drivers[0], drivers[1], () =>
				answers = string.Join(" ", new[] { VirtualDrivers.For(choice), VirtualDrivers.Installed(choice), VirtualDrivers.ToInstall(choice) }
					.Select(x => Array.IndexOf(drivers, x) + 1)));
			return answers;
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		// Left to the program: x360ce’s own driver when it runs, otherwise ViGEmBus.
		[DataRow("running", "running", VirtualDriverChoice.Automatic, "1 1 1")]
		[DataRow("running", "missing", VirtualDriverChoice.Automatic, "1 1 1")]
		[DataRow("missing", "running", VirtualDriverChoice.Automatic, "2 2 1")]
		// One that runs comes before one that is only installed.
		[DataRow("stopped", "running", VirtualDriverChoice.Automatic, "2 2 1")]
		[DataRow("stopped", "stopped", VirtualDriverChoice.Automatic, "0 1 1")]
		[DataRow("missing", "stopped", VirtualDriverChoice.Automatic, "0 2 1")]
		[DataRow("missing", "missing", VirtualDriverChoice.Automatic, "0 0 1")]
		// Windows before version 2004 can only run ViGEmBus.
		[DataRow("unable", "missing", VirtualDriverChoice.Automatic, "0 0 2")]
		[DataRow("unable", "running", VirtualDriverChoice.Automatic, "2 2 2")]
		// One that somebody named is the only one, also while it is missing.
		[DataRow("missing", "running", VirtualDriverChoice.X360ce, "0 0 1")]
		[DataRow("stopped", "running", VirtualDriverChoice.X360ce, "0 1 1")]
		[DataRow("unable", "running", VirtualDriverChoice.X360ce, "0 0 0")]
		[DataRow("running", "missing", VirtualDriverChoice.ViGEmBus, "0 0 2")]
		[DataRow("running", "running", VirtualDriverChoice.ViGEmBus, "2 2 2")]
		[Description("The driver that makes a controller now, the one that is installed, and the one to install, for each choice")]
		public void The_choice_decides_which_driver_is_used_and_offered(string ours, string viGEmBus, VirtualDriverChoice choice, string answers)
		{
			Assert.AreEqual(answers, Answers(ours, viGEmBus, choice), "x360ce’s own driver is " + ours + ", ViGEmBus is " + viGEmBus + " and the choice is " + choice + ".");
		}

		static byte[] DriverFile(string extension)
		{
			using (var file = X360ceDriver.OpenFile(extension))
			using (var copy = new MemoryStream())
			{
				Assert.IsNotNull(file, "The program does not carry the driver’s " + extension + " file.");
				file.CopyTo(copy);
				return copy.ToArray();
			}
		}

		/// <summary>The hash Windows signs a 64-bit program file by: of all of it except its checksum and its own signature, which stands at the end.</summary>
		static byte[] SignedHash(byte[] file)
		{
			var header = BitConverter.ToInt32(file, 0x3C) + 24;
			Assert.AreEqual(0x20B, BitConverter.ToUInt16(file, header), "The driver is no 64-bit program file.");
			var checksum = header + 64;
			// Where the file’s own signature begins and how long it is, both 0 without one.
			var signature = header + 144;
			var end = BitConverter.ToInt32(file, signature + 4) == 0 ? file.Length : BitConverter.ToInt32(file, signature);
			using (var sha = SHA256.Create())
				return sha.ComputeHash(file.Take(checksum).Concat(file.Skip(checksum + 4).Take(signature - checksum - 4)).Concat(file.Take(end).Skip(signature + 8)).ToArray());
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The three files of x360ce’s own driver are the ones that were signed together, and their version is the one the program says it supplies")]
		public void The_driver_files_are_the_ones_that_were_signed()
		{
			var inf = DriverFile(".inf");
			var catalog = new SignedCms();
			catalog.Decode(DriverFile(".cat"));
			// A build that was not signed makes a catalog with the right hashes too, and Windows refuses to install it.
			Assert.AreEqual(1, catalog.SignerInfos.Count, "The catalog is not signed.");
			catalog.CheckSignature(true);
			var signed = BitConverter.ToString(catalog.ContentInfo.Content);
			using (var sha = SHA256.Create())
				StringAssert.Contains(signed, BitConverter.ToString(sha.ComputeHash(inf)), "The .inf file is not the one that was signed.");
			StringAssert.Contains(signed, BitConverter.ToString(SignedHash(DriverFile(".dll"))), "The .dll file is not the one that was signed.");
			var version = Regex.Match(Encoding.UTF8.GetString(inf), @"^DriverVer\s*=\s*[\d/]+,([\d.]+)", RegexOptions.Multiline);
			Assert.IsTrue(version.Success, "The .inf file says no version.");
			Assert.AreEqual(VirtualDrivers.X360ce.SuppliedVersion, Version.Parse(version.Groups[1].Value),
				"The Options page compares with another version than the one it installs, and would offer an update for ever or never.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Only one thing at a time lets go of the controllers: a driver change, Remove Leftover Pads or Auto-Order, which does not wait for the others")]
		public void Two_changes_never_overlap()
		{
			var installer = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Common", "DInput", "VirtualDriverInstaller.cs"));
			foreach (var change in new[] { "ChangeAlone(", "RemoveLeftoverPadsAlone(" })
			{
				// Called once, under the lock, and written once.
				Assert.AreEqual(2, Ui.Count(installer, change), change + " is called from more than one place.");
				StringAssert.Matches(installer, new Regex(@"lock \(OneChange\)\s*return " + Regex.Escape(change)), change + " is called without the lock.");
			}
			var plan = XInputReorderPlan.For(new[]
			{
				new XInputReorderPlan.Entry { HardwareId = "c1", Name = "c1", IsVirtual = true, IsOurs = true, Driver = VirtualDrivers.X360ce, Pad = 1, Place = -1 },
				new XInputReorderPlan.Entry { HardwareId = "xbox", Name = "xbox", Place = 0 },
			});
			Assert.IsTrue(plan.Steps.Count > 0, "The plan has nothing to do, so the test shows nothing.");
			var helper = Global.DHelper;
			Global.DHelper = new DInputHelper();
			try
			{
				var runner = new XInputReorderRunner();
				var result = true;
				// XInput says nothing meanwhile, so an order that does not stop at the lock still moves no controller of this PC.
				StandInXInputFixtures.WithStandInXInput(() =>
				{
					StandInXInputFixtures.SilentUntil = unchecked(Environment.TickCount + 15000);
					Assert.IsTrue(HeldLock.Finishes(() => result = runner.Run(plan), 5000, VirtualDriverInstaller.OneChange), "Auto-Order waits for a driver change, and then moves controllers by a plan that is out of date.");
				});
				Assert.IsFalse(result || runner.Started, "Controllers are put in order in the middle of a driver change.");
				StringAssert.Contains(runner.Failure, "A driver is being changed");
			}
			finally
			{
				Global.DHelper.Dispose();
				Global.DHelper = helper;
			}
		}
	}
}
