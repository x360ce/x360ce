using JocysCom.ClassLibrary.Controls.IssuesControl;
using JocysCom.ClassLibrary.Controls.UiTree;
using System.Collections.Generic;
using System.Linq;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.App.Issues
{
	/// <summary>A game uses virtual emulation, and the driver chosen for its controllers is not on this computer, or this program comes with a better one.</summary>
	/// <remarks>
	/// Asked of Windows, on the worker that runs the checks. An installed driver that does not work is a different fault
	/// with a different fix, and <see cref="VirtualDriverNotWorkingIssue"/> reports it.
	/// </remarks>
	public class VirtualDeviceDriverIssue : OnChangeIssue
	{
		/// <inheritdoc/>
		public override void SetTexts()
		{
			Name = UiLanguage.T("VirtualDeviceDriverIssue.VirtualDeviceDriver", "Virtual Device Driver");
			FixName = UiLanguage.T("VirtualDeviceDriverIssue.Install", "Install");
		}

		/// <summary>The driver that the fix installs or updates, or null when there is nothing to fix.</summary>
		IVirtualDriver _toInstall;

		public override void CheckTask()
		{
			var games = SettingsManager.UserGames.ItemsToArraySynchronized();
			var severity = IssueSeverity.None;
			string text = null;
			_toInstall = null;
			if (IsRequired(games))
				text = Explain(ChoicesOf(games, SettingsManager.Options), out severity, out _toInstall);
			// No button, and no Administrator shield on it, where there is nothing to install.
			FixNeedsAdmin = _toInstall != null;
			var fixName = _toInstall == null
				? null
				: _toInstall.GetVersion() == null
					? UiLanguage.T("VirtualDeviceDriverIssue.Install", "Install")
					: UiLanguage.T("VirtualDeviceDriverIssue.Update", "Update");
			if (FixName != fixName)
				FixName = fixName;
			SetSeverity(severity, 0, text);
		}

		/// <summary>Whether any game uses virtual emulation, tested by bit as the engine tests it.</summary>
		/// <remarks>Uses the same Virtual test as the engine's <see cref="DInputHelper.WantsVirtual"/>, so the two never disagree.</remarks>
		public static bool IsRequired(IEnumerable<UserGame> games)
		{
			return games.Any(IsVirtual);
		}

		static bool IsVirtual(UserGame game)
		{
			return (game.EmulationType & (int)EmulationType.Virtual) != 0;
		}

		/// <summary>Which driver is chosen for each controller that these games switch on, or for all four while they switch on none.</summary>
		internal static VirtualDriverChoice[] ChoicesOf(IEnumerable<UserGame> games, Options options)
		{
			var mask = games.Where(IsVirtual).Aggregate(0, (bits, x) => bits | x.EnableMask);
			return Enumerable.Range(0, 4)
				.Where(x => mask == 0 || (mask & (int)AppHelper.GetMapFlag((MapTo)(x + 1))) != 0)
				.Select(options.GetVirtualDriver)
				.Distinct()
				.ToArray();
		}

		/// <summary>What to tell the person about the drivers for these choices, the worst first; null when nothing.</summary>
		/// <param name="toInstall">The driver to install or update, or null when this version of Windows can’t run the one chosen.</param>
		internal static string Explain(VirtualDriverChoice[] choices, out IssueSeverity severity, out IVirtualDriver toInstall)
		{
			// No controller can be made without its driver.
			severity = IssueSeverity.Moderate;
			foreach (var choice in choices)
			{
				if (VirtualDrivers.Installed(choice) != null)
					continue;
				toInstall = VirtualDrivers.ToInstall(choice);
				if (choice == VirtualDriverChoice.Automatic)
					return UiLanguage.T("VirtualDeviceDriverIssue.YouNeedToInstallVirtualDriver", "You need to install Virtual Driver for emulation to work.");
				return string.Format(toInstall == null
					? UiLanguage.T("VirtualDeviceDriverIssue.ChosenDriverCannotRun", "{0} is chosen for a controller on the Options tab, but this version of Windows cannot run it. Choose another driver there.")
					: UiLanguage.T("VirtualDeviceDriverIssue.ChosenDriverIsMissing", "{0} is chosen for a controller on the Options tab, but it is not installed."),
					VirtualDrivers.Named(choice).Name);
			}
			// From here on everything works, and could be better.
			severity = IssueSeverity.Low;
			toInstall = VirtualDrivers.X360ce;
			var version = toInstall.GetVersion();
			if (version != null && version < toInstall.SuppliedVersion)
				return string.Format(
					UiLanguage.T("VirtualDeviceDriverIssue.NewerDriverIsSupplied", "{0} {1} is installed, and version {2} comes with this program."),
					toInstall.Name, version, toInstall.SuppliedVersion);
			if (version == null && toInstall.CanRun && choices.Contains(VirtualDriverChoice.Automatic))
				return UiLanguage.T("VirtualDeviceDriverIssue.OwnDriverIsRecommended",
					"This program now comes with its own driver for virtual controllers, which is recommended. " +
					"ViGEmBus, which it uses now, is no longer updated by its author. " +
					"To keep using ViGEmBus, choose it for your controllers on the Options tab.");
			severity = IssueSeverity.None;
			toInstall = null;
			return null;
		}

		public override void FixTask()
		{
			// On the Issues tab's worker. An install also updates an older driver of x360ce, the only one updated here.
			if (_toInstall != null)
				VirtualDriverInstaller.ChangeElevated(AdminCommand.InstallVirtualDriver, _toInstall);
		}

	}
}
