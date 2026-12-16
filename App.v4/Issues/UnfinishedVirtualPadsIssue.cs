using JocysCom.ClassLibrary.Controls.IssuesControl;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.App.Issues
{
	/// <summary>
	/// Virtual controllers Windows started building and never finished.
	/// </summary>
	/// <remarks>
	/// A working virtual controller is two devices: the one the bus makes, and the part beneath it
	/// that XInput reads. Windows can build the first and never the second. Nothing reports an error
	/// when that happens - the device says it has no problem, the bus says it accepted the controller,
	/// and this program used to show a green light over the top of it. Meanwhile the controller is
	/// missing from Windows' own Game Controllers list and no game can see it.
	///
	/// It has been seen after many controllers were removed in quick succession while something still
	/// held them open, which is what pressing Remove used to do.
	/// </remarks>
	class UnfinishedVirtualPadsIssue : OnChangeIssue
	{
		public UnfinishedVirtualPadsIssue() : base()
		{
			// Removing and putting back the bus is an Administrator action.
			FixNeedsAdmin = true;
		}

		/// <inheritdoc/>
		public override void SetTexts()
		{
			Name = UiLanguage.T("UnfinishedVirtualPadsIssue.VirtualControllerNotFinished", "Virtual Controller Not Finished");
			FixName = UiLanguage.T("UnfinishedVirtualPadsIssue.RepairBus", "Repair Bus");
		}

		public override void CheckTask()
		{
			// Not in the round of checks at start-up: the engine starts while it runs, and a controller it has just made is
			// one Windows is still building. The next round, once the controllers have settled, answers it.
			var form = MainForm.Current;
			if (form != null && form.CheckingAtStartup)
				return;
			var pads = DInput.VirtualDriverInstaller.GetUnfinishedVirtualPads();
			if (pads.Length == 0)
			{
				SetSeverity(IssueSeverity.None);
				return;
			}
			// Said as what the person is seeing, because what they are seeing is a controller that does
			// nothing while everything claims to be working.
			var text = pads.Length == 1
				? UiLanguage.T("UnfinishedVirtualPadsIssue.AVirtualControllerWasCreatedBut", "A virtual controller was created but Windows did not finish building it, so it is missing from Windows Game Controllers and no game can read it. Repairing the virtual bus usually rebuilds it; restart Windows if it does not.")
				: string.Format(
					UiLanguage.T("UnfinishedVirtualPadsIssue.VirtualControllersWereCreatedButWindows", "{0} virtual controllers were created but Windows did not finish building them, so they are missing from Windows Game Controllers and no game can read them. Repairing the virtual bus usually rebuilds them; restart Windows if it does not."),
					pads.Length);
			SetSeverity(IssueSeverity.Critical, 0, text);
		}

		public override void FixTask()
		{
			// x360ce’s own driver takes a controller that Windows did not finish away again, so only ViGEmBus leaves them.
			DInput.VirtualDriverInstaller.ChangeElevated(AdminCommand.RepairVirtualDriver, VirtualPads.VirtualDrivers.ViGEmBus);
		}

	}
}
