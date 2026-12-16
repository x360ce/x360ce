using System.Linq;
using System;
using System.Windows.Forms;

namespace x360ce.App
{

	/// <summary>
	/// Some actions require for x360ce.exe to run as Administrator.
	/// In most cases x360ce.exe will run with permissions of normal user.
	/// In order to get around this issue, x360ce.exe will run second copy of itself with 
	/// Administrative permissions.
	/// </summary>
	static partial class Program
	{

		/// <summary>
		/// Returns true if command was executed locally.
		/// </summary>
		/// <summary>Result the elevated copy reports back.</summary>
		/// <remarks>
		/// Windows refuses to remove a device anything still holds open and says so, but the work is
		/// done by a second copy of this program running as Administrator, and what it learned used to
		/// go to a console window that flashes and closes. So the refusal was invisible: the person
		/// pressed a button, nothing happened, and nothing said anything.
		/// </remarks>
		public enum AdminResult
		{
			Done = 0,
			Failed = 1,
			RestartNeeded = 2,
			Unknown = -1,
		}

		/// <summary>What the last elevated command reported.</summary>
		public static AdminResult LastAdminResult = AdminResult.Unknown;

		public static bool RunElevated(AdminCommand command, string param = null)
		{
			// If program is running as Administrator already.
			if (JocysCom.ClassLibrary.Security.PermissionHelper.IsElevated)
			{
				// Run command directly. The quotes below are for the command line, which takes them off again.
				var args = new string[] { param == null ? command.ToString() : command + "=" + param };
				ProcessAdminCommands(true, args);
				LastAdminResult = (AdminResult)Environment.ExitCode;
				return true;
			}
			else
			{
				// Run copy of x360ce as Administrator. It waits, so what Windows said is available.
				var exitCode = JocysCom.ClassLibrary.Windows.UacHelper.RunProcess(
					Application.ExecutablePath,
					param == null ? command.ToString() : string.Format("{0}=\"{1}\"", command, param),
					isElevated: true,
					windowStyle: System.Diagnostics.ProcessWindowStyle.Hidden
				);
				LastAdminResult = System.Enum.IsDefined(typeof(AdminResult), exitCode)
					? (AdminResult)exitCode
					: AdminResult.Unknown;
				return false;
			}
		}

		/// <summary>The driver a command for virtual drivers is about, or null when it is not among the arguments.</summary>
		static VirtualPads.IVirtualDriver DriverOf(System.Configuration.Install.InstallContext ic, AdminCommand command)
		{
			var name = ic.Parameters[command.ToString()];
			return VirtualPads.VirtualDrivers.All.FirstOrDefault(x => x.Name == name);
		}

		static bool ProcessAdminCommands(bool direct, string[] args)
		{
			// Requires System.Configuration.Installl reference.
			var ic = new System.Configuration.Install.InstallContext(null, args);
			// ------------------------------------------------
			// Virtual Drivers
			// ------------------------------------------------
			var driver = DriverOf(ic, AdminCommand.InstallVirtualDriver);
			if (driver != null)
			{
				Environment.ExitCode = (int)(driver.Install() ? AdminResult.Done : AdminResult.Failed);
				return true;
			}
			driver = DriverOf(ic, AdminCommand.UninstallVirtualDriver);
			if (driver != null)
			{
				bool restartNeeded;
				var removed = driver.Uninstall(out restartNeeded);
				Environment.ExitCode = (int)(restartNeeded ? AdminResult.RestartNeeded : removed ? AdminResult.Done : AdminResult.Failed);
				return true;
			}
			driver = DriverOf(ic, AdminCommand.RepairVirtualDriver);
			if (driver != null)
			{
				bool restartNeeded;
				var repaired = DInput.VirtualDriverInstaller.Repair(driver, out restartNeeded);
				Environment.ExitCode = (int)(restartNeeded ? AdminResult.RestartNeeded : repaired ? AdminResult.Done : AdminResult.Failed);
				return true;
			}
			if (ic.Parameters.ContainsKey(AdminCommand.RemoveLeftoverPads.ToString()))
			{
				bool rebootNeeded;
				Exception error;
				var removed = DInput.VirtualDriverInstaller.RemoveLeftoverVirtualPads(out rebootNeeded, out error);
				// Windows reports needing a restart with a failure code even though the device has
				// gone, so the exit code says only whether anything went wrong that was not that.
				Console.WriteLine("Removed {0} leftover virtual pad(s).", removed);
				if (rebootNeeded)
					Console.WriteLine("Restart Windows to finish removing them.");
				if (error != null)
					Console.WriteLine("Last failure: {0}", error.Message);
				// Needing a restart is not a failure and must not be reported as one. It is the ordinary
				// outcome when something else holds the controller open, and Windows' own shell does.
				Environment.ExitCode = rebootNeeded
					? (int)AdminResult.RestartNeeded
					: error == null ? (int)AdminResult.Done : (int)AdminResult.Failed;
				return true;
			}
			if (ic.Parameters.ContainsKey(AdminCommand.UninstallHidGuardian.ToString()))
			{
				DInput.VirtualDriverInstaller.UninstallHidGuardian();
				return true;
			}
			if (ic.Parameters.ContainsKey(AdminCommand.ReserveAiAccessUrl.ToString()))
			{
				int port;
				var valid = int.TryParse(ic.Parameters[AdminCommand.ReserveAiAccessUrl.ToString()], out port) && port >= 1024 && port <= 49151;
				// The security descriptor rather than a group name, because "Everyone" is spelt
				// differently on every localized Windows and the well-known SID is not.
				var netsh = valid ? System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("netsh",
					"http add urlacl url=" + JocysCom.ClassLibrary.Mcp.McpListener.Prefix(AiOptions.AnyAddress, port) + " sddl=D:(A;;GX;;;WD)")
					{ UseShellExecute = false, CreateNoWindow = true }) : null;
				if (netsh != null)
					netsh.WaitForExit();
				Environment.ExitCode = netsh != null && netsh.ExitCode == 0 ? (int)AdminResult.Done : (int)AdminResult.Failed;
				return true;
			}
#if DEBUG
			// Development builds only. The caller verifies the resulting driver state.
			if (ic.Parameters.ContainsKey(AdminCommand.InstallHidGuardian.ToString()))
			{
				DInput.VirtualDriverInstaller.InstallHidGuardian();
				return true;
			}
#endif
			// ------------------------------------------------
			// Putting controllers in a chosen order
			// ------------------------------------------------
			if (ic.Parameters.ContainsKey(AdminCommand.DeviceHelper.ToString()))
			{
				DInput.ElevatedDevices.Serve(ic.Parameters[AdminCommand.DeviceHelper.ToString()]);
				return true;
			}
			return false;
		}

	}
}
