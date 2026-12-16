// @under-test: App.v4/Common/DInput/VirtualDriverInstaller.cs, App.v4/Common/DInput/DInputHelper.Step5.VirtualDevices.cs, App.v4/Program.AdminCommands.cs, App.v4/Resources/ViGEmBus.zip
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using x360ce.App;
using x360ce.App.DInput;

namespace x360ce.Tests
{
	/// <summary>Removing and repairing a driver for virtual controllers, and for ViGEmBus whichever of its authors’ packages put it on.</summary>
	/// <remarks>
	/// The authors’ last two packages of ViGEmBus, 1.21.442 and 1.22.0, hold the same driver, which says 1.21.442 in both. The
	/// program supplied the older one and went by the driver’s version, so over the newer one it ran a setup that
	/// refuses to run. Uninstall and Repair ran nothing else, so neither changed anything.
	///
	/// Removing a driver needs an Administrator and takes it from every program on the computer. So only the look-up is
	/// asked of this computer. The commands are given a stand-in driver, and what ViGEmBus does is read from the source.
	/// </remarks>
	[TestClass]
	public class VirtualBusUninstallTest
	{
		static string Source(params string[] path)
		{
			return File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", Path.Combine(path)));
		}

		static string Installer { get { return Source("Common", "DInput", "VirtualDriverInstaller.cs"); } }

		/// <summary>The names the authors of ViGEmBus gave its packages.</summary>
		static readonly string[] ViGEmBusNames = { "ViGEm Bus Driver", "Nefarius Virtual Gamepad Emulation Bus Driver" };

		/// <summary>The packages in Windows’ list of installed programs: their product codes, each with the version listed.</summary>
		/// <param name="names">Only those with one of these names; every package when none is given.</param>
		static Dictionary<string, Version> ListedPackages(params string[] names)
		{
			var packages = new Dictionary<string, Version>(StringComparer.OrdinalIgnoreCase);
			foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
				using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
				using (var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
					foreach (var code in list.GetSubKeyNames())
						using (var program = list.OpenSubKey(code))
						{
							// A package is listed under its product code; anything else is listed under a name of its own.
							Guid product;
							Version version;
							if (Guid.TryParse(code, out product) && Equals(program.GetValue("WindowsInstaller"), 1)
								&& (names.Length == 0 || names.Contains(program.GetValue("DisplayName") as string)))
								packages[code] = Version.TryParse(program.GetValue("DisplayVersion") as string, out version) ? version : null;
						}
			return packages;
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Every ViGEmBus package in this computer’s list of installed programs is found, whatever its version, and the version the program names is the one listed")]
		public void Every_installed_package_is_found()
		{
			var listed = ListedPackages(ViGEmBusNames);
			var found = VirtualDriverInstaller.GetViGEmBusProducts();
			var version = VirtualDriverInstaller.GetInstalledViGEmBusVersion();
			Console.WriteLine("Listed by Windows: {0}. Found: {1}. Named: {2}.", string.Join(", ", listed), string.Join(", ", found), version);
			var missed = listed.Keys.Where(x => !found.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
			Assert.AreEqual(0, missed.Length, "Installed and not found, so Uninstall would leave it: " + string.Join(", ", missed));
			if (listed.Count == 0)
				Assert.Inconclusive("No ViGEmBus package is installed on this computer.");
			// A package can still be listed when its driver has gone.
			if (version != null)
				Assert.AreEqual(listed.Values.Max(), version, "The program names another version than Windows lists, such as the driver’s own.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("A package answers with the version in Windows’ list of installed programs, asked of every package on this computer")]
		public void A_package_answers_with_the_version_listed()
		{
			var listed = ListedPackages();
			if (listed.Count == 0)
				Assert.Inconclusive("Windows Installer has put no package on this computer.");
			var others = listed.Where(x => !Equals(VirtualDriverInstaller.GetPackageVersion(x.Key), x.Value))
				.Select(x => x.Key + ": " + VirtualDriverInstaller.GetPackageVersion(x.Key) + ", listed as " + x.Value).ToArray();
			Console.WriteLine("{0} packages, {1} of them with another version. {2}", listed.Count, others.Length, string.Join("; ", others));
			// A setup can write a version of its own making into the list afterwards.
			Assert.IsTrue(others.Length < listed.Count / 2.0, "Most packages answer with another version than Windows lists, or with none.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The setup supplied for Windows 10 and later is the authors’ last one, which installs no updater, stands where the program starts it from, and is the version the program names")]
		public void The_supplied_setup_is_the_one_without_an_updater()
		{
			var folder = Path.Combine(Path.GetTempPath(), "x360ce-driver-" + Guid.NewGuid().ToString("N"));
			try
			{
				using (var package = File.OpenRead(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Resources", "ViGEmBus.zip")))
					VirtualDriverInstaller.ExtractZip(package, folder);
				var setup = VirtualDriverInstaller.GetModernSetupPath().Replace(VirtualDriverInstaller.GetViGEmBusPath(), folder);
				Assert.IsTrue(File.Exists(setup), "The package does not hold the setup the program starts: " + setup);
				Assert.AreEqual("1.22.0", FileVersionInfo.GetVersionInfo(setup).ProductVersion,
					"The setup before 1.22.0 installs an updater, which asks a domain the authors have given up.");
				Assert.AreEqual("1.22.0", VirtualDriverInstaller.ModernViGEmBusVersion.ToString(),
					"The program names another version than that of the setup it starts, such as the driver’s own, 1.21.442.");
				Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(setup)).Length, "The package carries a setup the program never starts.");
			}
			finally
			{
				if (Directory.Exists(folder))
					Directory.Delete(folder, true);
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Uninstall has Windows remove whichever package is installed, and never starts the driver’s setup, which removes no package but its own")]
		public void Uninstall_has_windows_remove_the_package()
		{
			var uninstall = Ui.Between(Installer, "public static bool UninstallViGEmBus(", "#endregion");
			StringAssert.Contains(uninstall, "RemoveViGEmBusPackages()", "Uninstall leaves the installed package where it is.");
			Assert.IsFalse(uninstall.Contains("RunModernSetup("),
				"Uninstall starts the supplied setup, which removes no package but its own.");
			Assert.IsFalse(uninstall.Contains("EmbeddedViGEmBusVersion"), "Uninstall refuses every version but the one supplied.");
			var packages = Ui.Between(Installer, "static bool RemoveViGEmBusPackages()", "return GetViGEmBusProducts()");
			StringAssert.Contains(packages, "\"msiexec.exe\"");
			StringAssert.Contains(packages, "\"/x \" + product + \" /passive /norestart\"",
				"The package is not removed by its product code, or Windows may restart without asking.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Install clears a package left behind by a driver that is gone before it starts the setup")]
		public void Install_leaves_no_package_for_the_setup_to_find()
		{
			var install = Ui.Between(Installer, "public static bool InstallViGEmBus(", "// Extract files first.");
			var cleared = install.IndexOf("RemoveViGEmBusPackages()");
			Assert.IsTrue(cleared >= 0 && cleared < install.IndexOf("RunModernSetup()"),
				"Install starts the setup while Windows still lists a package of a driver that is gone, and over that the setup does not put the driver back.");
		}

		/// <summary>What the copy that runs as Administrator answers when it is given this command for the driver.</summary>
		/// <remarks>Called as that copy is, with the command line it gets. The answer is the exit code, which is put back after.</remarks>
		static Program.AdminResult Answer(AdminCommand command, FakeDriver driver)
		{
			var process = typeof(Program).GetMethod("ProcessAdminCommands", BindingFlags.NonPublic | BindingFlags.Static);
			Assert.IsNotNull(process, "Program.ProcessAdminCommands was not found.");
			var exitCode = Environment.ExitCode;
			try
			{
				var isKnown = false;
				VirtualPadFixtures.WithDriver(driver, () =>
					isKnown = (bool)process.Invoke(null, new object[] { true, new[] { command + "=" + driver.Name } }));
				Assert.IsTrue(isKnown, command + " is not known, so the copy would start as the program does.");
				return (Program.AdminResult)Environment.ExitCode;
			}
			finally
			{
				Environment.ExitCode = exitCode;
			}
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Installing, removing and repairing a driver answer whether it worked, and when Windows must restart to finish")]
		public void The_elevated_copy_answers_what_it_reached()
		{
			Assert.AreEqual(Program.AdminResult.Done, Answer(AdminCommand.InstallVirtualDriver, new FakeDriver { Installed = null }));
			Assert.AreEqual(Program.AdminResult.Done, Answer(AdminCommand.UninstallVirtualDriver, new FakeDriver()));
			Assert.AreEqual(Program.AdminResult.Done, Answer(AdminCommand.RepairVirtualDriver, new FakeDriver()));
			foreach (var command in new[] { AdminCommand.InstallVirtualDriver, AdminCommand.UninstallVirtualDriver, AdminCommand.RepairVirtualDriver })
				Assert.AreEqual(Program.AdminResult.Failed, Answer(command, new FakeDriver { ChangeFails = true }),
					command + " says it worked whatever happened.");
			foreach (var command in new[] { AdminCommand.UninstallVirtualDriver, AdminCommand.RepairVirtualDriver })
				Assert.AreEqual(Program.AdminResult.RestartNeeded, Answer(command, new FakeDriver { RestartNeeded = true }),
					command + " does not say that Windows must restart.");
			Assert.AreEqual(2, Ui.Count(Ui.Between(Source("Program.AdminCommands.cs"), "public static bool RunElevated(", "static bool ProcessAdminCommands("), "LastAdminResult = "),
				"The result is kept only when an Administrator copy was started, so a program that is one reads an older result.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Repair removes the driver and then installs it, and installs nothing while the old one is still there")]
		public void Repair_removes_the_driver_before_it_installs_it()
		{
			var driver = new FakeDriver();
			Answer(AdminCommand.RepairVirtualDriver, driver);
			CollectionAssert.AreEqual(new[] { "Uninstall", "Install" }, driver.Changes,
				"Installed over the old one, the setup of ViGEmBus only puts its files back, and a driver that stopped working stays so.");
			// Windows keeps the old one until it restarts, and a second one beside it would be one too many.
			driver = new FakeDriver { RestartNeeded = true };
			Answer(AdminCommand.RepairVirtualDriver, driver);
			CollectionAssert.AreEqual(new[] { "Uninstall" }, driver.Changes, "A driver is installed beside the one Windows has not removed yet.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Letting go of the controllers waits until each is closed, so Windows can remove their driver without a restart")]
		public void Every_controller_is_closed_before_its_driver_is_changed()
		{
			var release = Ui.Between(Source("Common", "DInput", "DInputHelper.Step5.VirtualDevices.cs"),
				"public bool ReleaseForDeviceRemoval(", "public const string XInputNotAnswering");
			var gone = release.IndexOf("DisableFeeding(i);");
			Assert.IsTrue(gone > 0 && gone < release.IndexOf("VirtualPad.WaitForClosing(limit);"),
				"A controller is closed on another thread, and Windows is asked to remove its driver while it is still open.");
		}
	}
}
