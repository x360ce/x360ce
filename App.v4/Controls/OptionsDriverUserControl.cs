using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.UiTree;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using x360ce.Engine;

namespace x360ce.App.Controls
{
	/// <summary>One driver for virtual controllers: whether it is installed, and the buttons that install, repair and remove it.</summary>
	/// <remarks>
	/// The Virtual Device page has one of these for each driver, side by side in the same words, so a person can choose.
	/// Which driver it is, its title, its note and its link are set in that page’s designer.
	/// </remarks>
	public partial class OptionsDriverUserControl : UserControl
	{
		public OptionsDriverUserControl()
		{
			InitializeComponent();
			if (ControlsHelper.IsDesignMode(this))
				return;
			EventHandler languageChanged = (s, e) => ShowStatus();
			UiLanguage.Changed += languageChanged;
			Disposed += (s, e) => UiLanguage.Changed -= languageChanged;
		}

		/// <summary>Which driver this is: x360ce’s own, or ViGEmBus.</summary>
		[DefaultValue(VirtualDriverChoice.X360ce)]
		public VirtualDriverChoice Choice { get; set; } = VirtualDriverChoice.X360ce;

		/// <summary>The title of the group: who makes the driver, and whether it is the recommended one.</summary>
		/// <remarks>An AI assistant knows the group by it too. Two groups of one name would be read as one.</remarks>
		[DefaultValue("")]
		public string Title
		{
			get { return DriverGroupBox.Text; }
			set { AccessibleName = DriverGroupBox.Text = value; }
		}

		/// <summary>Which controllers the driver makes, and what it needs.</summary>
		[DefaultValue("")]
		public string Note
		{
			get { return DriverNoteLabel.Text; }
			set { DriverNoteLabel.Text = value; }
		}

		/// <summary>The page its latest version can be downloaded from.</summary>
		[DefaultValue("")]
		public string Link
		{
			get { return DriverLinkLabel.Text; }
			set { DriverLinkLabel.Text = value; }
		}

		bool IsX360ce { get { return Choice == VirtualDriverChoice.X360ce; } }

		/// <summary>The driver itself, looked up each time, as tests put others in its place.</summary>
		IVirtualDriver Driver { get { return VirtualDrivers.Named(Choice); } }

		/// <summary>The group of each driver on the page, this one included.</summary>
		List<OptionsDriverUserControl> Groups { get { return Parent.Controls.OfType<OptionsDriverUserControl>().ToList(); } }

		#region Status

		/// <summary>True once the driver has been looked up.</summary>
		bool _isLoaded;

		/// <summary>The version that was installed at the last look, or null.</summary>
		Version _version;

		/// <summary>Whether it was running at the last look.</summary>
		bool _isRunning;

		/// <summary>True while a driver is changed, this one or the one of the other group.</summary>
		bool _isBusy;

		/// <summary>Looks the driver up again and shows what is found.</summary>
		public async void RefreshStatus()
		{
			// The status then says what is being done, and is looked up again once that is over.
			if (_isBusy)
				return;
			ControlsHelper.SetText(DriverTextBox, UiLanguage.T("OptionsUserControl.PleaseWait", "Please wait..."));
			await LookUp();
			ShowStatus();
		}

		/// <summary>Asks for the driver off this thread, as Windows can take a moment to answer.</summary>
		async Task LookUp()
		{
			var driver = Driver;
			var found = await Task.Run(() => Tuple.Create(driver.GetVersion(), driver.IsReady));
			_version = found.Item1;
			_isRunning = found.Item2;
			_isLoaded = true;
		}

		/// <summary>Shows what the last look found, in the language chosen.</summary>
		void ShowStatus()
		{
			if (!_isLoaded || _isBusy)
				return;
			ControlsHelper.SetText(DriverTextBox, StatusText(Driver, _version, _isRunning));
			DriverInstallButton.Text = _version == null
				? UiLanguage.T("OptionsUserControl.Install", "Install")
				: IsOlder
					? UiLanguage.T("OptionsUserControl.Update", "Update")
					: UiLanguage.T("OptionsUserControl.Repair", "Repair");
			// Also for a driver that is there and seems healthy: that is exactly the one that might need putting right.
			DriverInstallButton.Enabled = Driver.CanRun;
			DriverUninstallButton.Enabled = _version != null;
			DriverRefreshButton.Enabled = true;
		}

		/// <summary>Whether the installed version is older than the one that comes with this program.</summary>
		bool IsOlder { get { return _version != null && _version < Driver.SuppliedVersion; } }

		/// <summary>What is there and what this program would put on instead. One on its own cannot be acted on.</summary>
		internal static string StatusText(IVirtualDriver driver, Version version, bool isRunning)
		{
			var supplied = driver.SuppliedVersion;
			if (version == null)
				return driver.CanRun
					? string.Format(UiLanguage.T("OptionsUserControl.DriverNotInstalled", "Not installed. Supplied with this program: {0}."), supplied)
					: UiLanguage.T("OptionsUserControl.DriverCannotRun", "Not installed. This version of Windows cannot run it.");
			if (!isRunning)
				return string.Format(UiLanguage.T("OptionsUserControl.DriverNotRunning", "{0} {1} is installed but not running."), driver.Name, version);
			return string.Format(version > supplied
				? UiLanguage.T("OptionsUserControl.DriverInstalledNewer", "{0} {1}   (supplied with this program: {2}, older - will not be installed over this)")
				: UiLanguage.T("OptionsUserControl.DriverInstalled", "{0} {1}   (supplied with this program: {2})"),
				driver.Name, version, supplied);
		}

		private void DriverRefreshButton_Click(object sender, EventArgs e)
		{
			RefreshStatus();
		}

		private void DriverLinkLabel_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
		{
			ControlsHelper.OpenUrl(Link);
		}

		#endregion

		#region Install, repair and uninstall

		private void DriverInstallButton_Click(object sender, EventArgs e)
		{
			var driver = Driver;
			// There is nothing to gain by going backwards, and other programs may need the newer one.
			if (_version > driver.SuppliedVersion)
			{
				MessageBoxForm.Show(string.Format(UiLanguage.T("OptionsUserControl.NewerDriverNothingChanged",
					"The driver on this computer is version {0}, which is newer than the {1} supplied with "
					+ "this program." + "\r\n\r\n"
					+ "Nothing will be changed. Putting the older one on would take away whatever the newer "
					+ "one fixed, for every program on this computer that uses it, not only this one." + "\r\n\r\n"
					+ "If the driver is faulty, repair it with the program that installed it."),
					_version, driver.SuppliedVersion),
					UiLanguage.T("OptionsUserControl.NewerDriverAlreadyInstalled", "Newer driver already installed"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}
			// Said before anything is touched, and said in full, rather than found out afterwards from a version number.
			if (MessageBoxForm.Show(InstallQuestion(),
				UiLanguage.T("OptionsUserControl.ChangeVirtualControllerDriver", "Change the virtual controller driver"),
				MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
				return;
			// x360ce’s driver is updated in place. An older ViGEmBus is taken away first: the new one would not replace one
			// that came without its setup, and there would be two.
			if (_version == null || IsX360ce && IsOlder)
				Change(AdminCommand.InstallVirtualDriver, UiLanguage.T("OptionsUserControl.InstallingPleaseWait", "Installing. Please Wait..."));
			else
				Change(AdminCommand.RepairVirtualDriver, UiLanguage.T("OptionsUserControl.RepairingPleaseWait", "Repairing. Please Wait..."));
		}

		private void DriverUninstallButton_Click(object sender, EventArgs e)
		{
			if (MessageBoxForm.Show(UninstallQuestion(),
				UiLanguage.T("OptionsUserControl.RemoveVirtualControllerDriver", "Remove the virtual controller driver"),
				MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
				Change(AdminCommand.UninstallVirtualDriver, UiLanguage.T("OptionsUserControl.UninstallingPleaseWait", "Uninstalling. Please Wait..."));
		}

		/// <summary>Which version is there, which one is about to go on, what else that changes, and whether to go on.</summary>
		string InstallQuestion()
		{
			var supplied = Driver.SuppliedVersion;
			var lines = new List<string>
			{
				_version == null
					? string.Format(UiLanguage.T("OptionsUserControl.VersionWillBeInstalled", "Version {0} will be installed."), supplied)
					: IsOlder
						? string.Format(UiLanguage.T("OptionsUserControl.VersionWillBeReplaced", "Version {0} will be replaced with {1}."), _version, supplied)
						: string.Format(UiLanguage.T("OptionsUserControl.VersionWillBeRepaired", "Version {0} is already installed and will be repaired."), _version)
			};
			if (IsX360ce)
				lines.Add(UiLanguage.T("OptionsUserControl.WindowsMayAsk", "If Windows asks whether to install it, choose Install."));
			else
			{
				lines.Add(VirtualDriverInstaller.TakesModernViGEmBus
					? UiLanguage.T("OptionsUserControl.DriverSetupWillOpen", "The setup published by the driver authors will open. Follow it through to the end.")
					: UiLanguage.T("OptionsUserControl.DriverInstalledDirectly", "The driver supplied with this program will be installed directly."));
				lines.Add(UiLanguage.T("OptionsUserControl.DriverIsShared", "This driver is shared. Other programs that use virtual controllers will get this "
					+ "version too."));
				if (!VirtualDriverInstaller.TakesModernViGEmBus)
					lines.Add(UiLanguage.T("OptionsUserControl.NewerDriverNeedsWindows10", "This version of Windows cannot use the newer driver: from version 1.17 it "
						+ "is made for Windows 10 and later only."));
			}
			lines.Add(UiLanguage.T("OptionsUserControl.GoAhead", "Go ahead?"));
			return string.Join("\r\n\r\n", lines);
		}

		/// <summary>Which driver is about to go, and who else loses it.</summary>
		string UninstallQuestion()
		{
			var question = string.Format(UiLanguage.T("OptionsUserControl.RemoveDriverConfirm", "Remove {0} (version {1})?"), Driver.Name, _version);
			return IsX360ce
				? question
				: question + "\r\n\r\n" + UiLanguage.T("OptionsUserControl.OtherApplicationsStop",
					"This driver is shared. Other applications that create virtual controllers, " +
					"for example DS4Windows, stop working until it is installed again.");
		}

		/// <summary>Installs, repairs or removes a driver. Replaced by tests, which must leave the drivers of the PC alone.</summary>
		internal static Func<AdminCommand, IVirtualDriver, bool> ChangeDriver = VirtualDriverInstaller.ChangeElevated;

		/// <summary>Installs, repairs or removes the driver, shows the state reached, and says what could not be done.</summary>
		/// <param name="doing">What the status says meanwhile.</param>
		async void Change(AdminCommand command, string doing)
		{
			var driver = Driver;
			var groups = Groups;
			bool restart;
			// One at a time, as each change lets go of every controller.
			foreach (var group in groups)
			{
				group._isBusy = true;
				group.DriverRefreshButton.Enabled = group.DriverInstallButton.Enabled = group.DriverUninstallButton.Enabled = false;
			}
			ControlsHelper.SetText(DriverTextBox, doing);
			try
			{
				// Off this thread. The Administrator copy removes and adds devices, and Windows asks this window whether each
				// may go; a window waiting here cannot answer, and both wait for ever.
				restart = await Task.Run(() => ChangeDriver(command, driver));
				// The state reached, measured here rather than trusted.
				await Task.WhenAll(groups.Select(x => x.LookUp()));
			}
			finally
			{
				foreach (var group in groups)
				{
					group._isBusy = false;
					group.ShowStatus();
				}
			}
			if (IsDisposed)
				return;
			var isUninstall = command == AdminCommand.UninstallVirtualDriver;
			// Only once no driver is left, so a game stays as it was when Windows refused, and when another driver goes on
			// making its controllers. A game on library emulation needs no driver, and keeps it.
			var game = SettingsManager.CurrentGame;
			if (isUninstall && groups.All(x => x._version == null || x == this && restart)
				&& game?.EmulationType == (int)EmulationType.Virtual)
				game.EmulationType = (int)EmulationType.None;
			var result = ResultText(driver, _version, isUninstall, restart);
			if (result != null)
				MessageBoxForm.Show(result,
					isUninstall
						? UiLanguage.T("OptionsUserControl.UninstallResult", "Uninstall result")
						: UiLanguage.T("OptionsUserControl.InstallResult", "Install result"),
					MessageBoxButtons.OK, restart || isUninstall && _version == null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
		}

		/// <summary>What a change came to, or null for a driver that is now installed, which the status says.</summary>
		/// <param name="version">The version there is afterwards, or null.</param>
		/// <param name="restart">Whether Windows finishes removing the driver at its next restart.</param>
		internal static string ResultText(IVirtualDriver driver, Version version, bool isUninstall, bool restart)
		{
			if (restart)
				return string.Format(UiLanguage.T("OptionsUserControl.RestartToFinishRemoving", "Restart Windows to finish removing {0}."), driver.Name);
			if (version == null)
				return string.Format(isUninstall
					? UiLanguage.T("OptionsUserControl.DriverRemoved", "{0} was removed.")
					: UiLanguage.T("OptionsUserControl.DriverWasNotInstalled", "{0} was not installed."), driver.Name);
			return isUninstall
				? string.Format(UiLanguage.T("OptionsUserControl.DriverStillInstalled", "{0} is still installed (version {1})."), driver.Name, version)
				: null;
		}

		#endregion
	}
}
