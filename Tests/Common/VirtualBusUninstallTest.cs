// @under-test: App.v4/Common/DInput/VirtualDriverInstaller.cs, App.v4/Controls/OptionsUserControl.cs, App.v4/Program.AdminCommands.cs, App.v4/Resources/ViGEmBus.zip
// @area: devices   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using x360ce.App.DInput;

namespace x360ce.Tests
{
	/// <summary>Removing and repairing the virtual bus driver, whichever of its authors’ packages put it on.</summary>
	/// <remarks>
	/// The authors’ last two packages, 1.21.442 and 1.22.0, hold the same driver, which says 1.21.442 in both. The
	/// program supplied the older one and went by the driver’s version, so over the newer one it ran a setup that
	/// refuses to run. Uninstall and Repair ran nothing else, so neither changed anything.
	///
	/// Removing a driver needs an Administrator and takes it from every program on the computer. So only the look-up is
	/// asked of this computer, and what the buttons do is read from the source.
	/// </remarks>
	[TestClass]
	public class VirtualBusUninstallTest
	{
		static string Source(params string[] path)
		{
			return File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", Path.Combine(path)));
		}

		static string Installer { get { return Source("Common", "DInput", "VirtualDriverInstaller.cs"); } }

		/// <summary>The product codes of the ViGEmBus packages in Windows’ list of installed programs, found by the names their authors gave them.</summary>
		static string[] ListedPackages()
		{
			var names = new[] { "ViGEm Bus Driver", "Nefarius Virtual Gamepad Emulation Bus Driver" };
			var codes = new List<string>();
			foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
				using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
				using (var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
					foreach (var code in list.GetSubKeyNames())
						using (var program = list.OpenSubKey(code))
						{
							// A package is listed under its product code; anything else is listed under a name of its own.
							Guid product;
							if (Guid.TryParse(code, out product) && names.Contains(program.GetValue("DisplayName") as string))
								codes.Add(code);
						}
			return codes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Every ViGEmBus package in this computer’s list of installed programs is found, whatever its version")]
		public void Every_installed_package_is_found()
		{
			var listed = ListedPackages();
			var found = VirtualDriverInstaller.GetViGEmBusProducts();
			Console.WriteLine("Listed by Windows: {0}. Found: {1}.", string.Join(", ", listed), string.Join(", ", found));
			var missed = listed.Where(x => !found.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
			Assert.AreEqual(0, missed.Length, "Installed and not found, so Uninstall would leave it: " + string.Join(", ", missed));
			if (listed.Length == 0)
				Assert.Inconclusive("No ViGEmBus package is installed on this computer.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The setup supplied for Windows 10 and later is the authors’ last one, which installs no updater, and stands where the program starts it from")]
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
		[Description("Repair removes the driver and then installs it, and Install clears a package left behind by a driver that is gone before it starts the setup")]
		public void Repair_and_install_leave_no_package_for_the_setup_to_find()
		{
			var repair = Ui.Between(Installer, "public static bool RepairViGEmBus(", "public static void RepairViGEmBusElevated()");
			Assert.IsFalse(repair.Contains("RunModernSetup("),
				"Repair starts the setup over the installed package. Over an older one it has to be run twice, and over its own it never puts the device back.");
			var removed = repair.IndexOf(" UninstallViGEmBus(");
			Assert.IsTrue(removed >= 0 && removed < repair.IndexOf(" InstallViGEmBus("), "Repair does not remove the driver before it installs it.");
			var install = Ui.Between(Installer, "public static bool InstallViGEmBus(", "// Extract files first.");
			var cleared = install.IndexOf("RemoveViGEmBusPackages()");
			Assert.IsTrue(cleared >= 0 && cleared < install.IndexOf("RunModernSetup()"),
				"Install starts the setup while Windows still lists a package of a driver that is gone, and over that the setup does not put the driver back.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The program closes its own connection to the bus before the driver is removed or repaired, so Windows can remove it without a restart")]
		public void The_connection_to_the_bus_is_closed_first()
		{
			foreach (var entry in new[] { "RepairViGEmBus", "UninstallViGEmBus" })
				StringAssert.Contains(Ui.Between(Installer, entry + "Elevated()", "}"),
					"ChangeViGEmBusElevated(AdminCommand." + entry + ");", entry + "Elevated does not let go of the bus first.");
			var change = Ui.Between(Installer, "static bool ChangeViGEmBusElevated(", "helper.ResumeAfterDeviceRemoval();");
			var released = change.IndexOf("helper.ReleaseForDeviceRemoval(");
			var closed = change.IndexOf("ViGEmClient.DisposeCurrent();");
			Assert.IsTrue(released >= 0 && released < closed,
				"The connection is closed before the input thread has stopped, which would open it again, or is not closed at all.");
			Assert.IsTrue(closed < change.IndexOf("Program.RunElevated(command);"), "The driver is changed while the program still holds the bus open.");
			Assert.IsFalse(Source("Common", "DInput", "DInputHelper.Step5.VirtualDevices.cs").Contains("CheckUnInstallVirtualDriver"),
				"Uninstall connects to the bus to ask whether it is there, and holds it open while it is removed.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("The Uninstall button takes any version, works off the window’s thread, and says when Windows must restart to finish")]
		public void The_button_takes_any_version_and_says_what_was_reached()
		{
			var click = Ui.Between(Source("Controls", "OptionsUserControl.cs"),
				"private void ViGEmBusUninstallButton_Click(", "private void ViGEmBusRefreshButton_Click(");
			Assert.IsFalse(click.Contains("EmbeddedViGEmBusVersion"), "The button refuses every version but the one supplied.");
			StringAssert.Contains(click, "Task.Run(", "The window waits for the removal, and cannot answer when Windows asks it whether its devices may go.");
			StringAssert.Contains(click, "UninstallViGEmBusElevated()");
			StringAssert.Contains(click, "\"OptionsUserControl.ViGEmBusRestartToFinish\"", "A removal Windows finishes at its next restart is reported as one that failed.");
			Assert.IsTrue(click.IndexOf("UninstallViGEmBusElevated()") < click.IndexOf("ChangeCurrentGameEmulationType("),
				"The game is taken off its virtual controllers even when the driver stays.");
		}

		[TestMethod, TestCategory("devices"), TestCategory("critical")]
		[Description("Uninstall and Repair say when Windows must restart to finish, and a program already running as Administrator learns the result too")]
		public void A_needed_restart_reaches_the_program()
		{
			var source = Source("Program.AdminCommands.cs");
			foreach (var command in new[] { "UninstallViGEmBus", "RepairViGEmBus" })
				StringAssert.Contains(Ui.Between(source, "AdminCommand." + command + ".ToString()", "return true;"),
					"(int)AdminResult.RestartNeeded", command + " does not say that Windows must restart.");
			Assert.AreEqual(2, Ui.Count(Ui.Between(source, "public static bool RunElevated(", "static bool ProcessAdminCommands("), "LastAdminResult = "),
				"The result is kept only when an Administrator copy was started, so a program that is one reads an older result.");
		}
	}
}
