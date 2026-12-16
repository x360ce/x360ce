using JocysCom.ClassLibrary.Controls.IssuesControl;
using System;
using System.Collections.Generic;
using System.Threading;
using x360ce.App.DInput;
using x360ce.App.VirtualPads;
using JocysCom.ClassLibrary.Controls.UiTree;

namespace x360ce.App.Issues
{
	/// <summary>
	/// A driver for virtual controllers is installed but does not work. It does not run, a controller keeps
	/// failing to plug in while its XInput place is free, or one that was made keeps going away.
	/// </summary>
	/// <remarks>
	/// Nothing else says so. Device Manager can show the driver as healthy, the driver issue sees it
	/// installed, and the input thread retries quietly every few seconds. The person sees
	/// controllers that no game detects. Removing the driver and putting it back is what clears it,
	/// and the fix here does that.
	///
	/// Judged from what the input thread has recorded, read without a lock, so it never waits for this check.
	/// </remarks>
	public class VirtualDriverNotWorkingIssue : IssueItem
	{
		/// <summary>Plugs in a row that must fail while the place is free before the driver is called broken.</summary>
		/// <remarks>
		/// After a failed plug the next waits <see cref="DInputHelper.PlugRetryMs"/> (two seconds), so
		/// three in a row span at least two retry gaps: four seconds of refusals. They span fifteen
		/// seconds or more when Windows never builds the controller, since each such plug first waits
		/// five seconds for a place. One failure is explained by a moment: the driver dropping controllers
		/// while it is updated, another program plugging one in at the same instant, or Windows slow
		/// to build one. Two can still be that moment straddling a retry. Three cannot. With checks
		/// every five seconds, the issue appears about ten seconds after a refusing driver starts refusing.
		///
		/// For plugs that are tried again. A controller that was never seen, because Windows never built it or XInput did not
		/// answer, is held back until a controller comes or goes, so it is not tried again and is said at once.
		/// </remarks>
		public const int PlugFailuresToReport = 3;

		/// <summary>How many times in one run a controller must go away before the driver is called broken.</summary>
		/// <remarks>
		/// Once is the ordinary case: the driver drops a controller when it is updated, and the next pass plugs it in again.
		/// Each time it is plugged in again, so three in a run, each within <see cref="DInputHelper.FeedDropWindowMs"/> of
		/// the one before, means two fresh controllers went as well.
		/// </remarks>
		public const int FeedDropsToReport = 3;

		public VirtualDriverNotWorkingIssue() : base()
		{
			// Removing and putting back the driver is an Administrator action.
			FixNeedsAdmin = true;
		}

		/// <inheritdoc/>
		public override void SetTexts()
		{
			Name = UiLanguage.T("VirtualDriverNotWorkingIssue.VirtualDriverIsInstalledButNot", "Virtual driver is installed but not working");
			FixName = UiLanguage.T("VirtualDriverNotWorkingIssue.Repair", "Repair");
		}

		/// <summary>What is known about one controller and the driver that makes it, at one moment.</summary>
		public struct PadHealth
		{
			/// <summary>The tab is set to have a virtual controller now.</summary>
			public bool Wanted;
			/// <summary>The driver that makes it, or null when none is installed.</summary>
			public IVirtualDriver Driver;
			/// <summary>That driver runs.</summary>
			public bool IsRunning;
			/// <summary>What the last plug of this controller came to.</summary>
			public VirtualError LastResult;
			/// <summary>Why it could not be made or went away the last time, in the words of Windows, or null.</summary>
			public string LastAnswer;
			/// <summary>Plugs in a row that failed while its own XInput place was free.</summary>
			public int PlugFailures;
			/// <summary>What held it back until a controller comes or goes, or None. Held back, it is not tried again and its count does not grow.</summary>
			public VirtualError HeldAs;
			/// <summary>How many times in a row it went away, each within <see cref="DInputHelper.FeedDropWindowMs"/> of the one before.</summary>
			public int FeedDrops;
			/// <summary><see cref="Environment.TickCount"/> when it last went away.</summary>
			public int LastFeedDropTick;
		}

		/// <summary>The driver of each pad’s controller, as it was after the last change.</summary>
		static readonly IVirtualDriver[] _drivers = new IVirtualDriver[4];

		/// <summary>The count of changes the drivers were last asked after, none yet.</summary>
		static int _driversAskedAt = -1;

		/// <summary>The driver that Repair puts right.</summary>
		IVirtualDriver _faulty;

		public override void CheckTask()
		{
			// Before the input thread starts nothing has been asked of a driver, so there is nothing to judge.
			var form = MainForm.Current;
			if (form != null && !form.AllowDHelperStart
				|| !VirtualDeviceDriverIssue.IsRequired(SettingsManager.UserGames.Items))
			{
				SetSeverity(IssueSeverity.None);
				return;
			}
			var pads = Read();
			string message;
			_faulty = Judge(pads, Environment.TickCount, out message);
			// Moderate, so the checks after this one still run.
			SetSeverity(_faulty == null ? IssueSeverity.None : IssueSeverity.Moderate, 0, message);
		}

		/// <summary>Reads what the input thread has recorded, without a lock, and which driver makes each controller.</summary>
		internal static PadHealth[] Read()
		{
			var pads = new PadHealth[4];
			// Asking reads the list of drivers, so they are asked again only after a change.
			var changes = OnChangeIssue.Changes;
			if (changes != _driversAskedAt)
			{
				for (var i = 0; i < pads.Length; i++)
					_drivers[i] = VirtualDrivers.Installed(SettingsManager.Options.GetVirtualDriver(i));
				_driversAskedAt = changes;
			}
			var helper = Global.DHelper;
			if (helper == null)
				return pads;
			var game = SettingsManager.ActiveGame;
			for (var i = 0; i < pads.Length; i++)
				pads[i] = new PadHealth
				{
					Wanted = DInputHelper.WantsVirtual(game, (uint)(i + 1)),
					Driver = _drivers[i],
					IsRunning = _drivers[i] != null && _drivers[i].IsReady,
					LastResult = helper.VirtualErrors[i],
					LastAnswer = helper.DriverAnswers[i],
					PlugFailures = helper.PlugFailures[i],
					HeldAs = helper.HeldAs(i),
					// The count before its time: the input thread stores the time first, so a new count
					// read here is never paired with an older time. Volatile.Read makes that order formal.
					FeedDrops = Volatile.Read(ref helper.FeedDrops[i]),
					LastFeedDropTick = Volatile.Read(ref helper.LastFeedDropTick[i]),
				};
			return pads;
		}

		/// <summary>The first driver that is installed but not working, and the words that say why.</summary>
		/// <param name="pads">What is known about each controller, the first tab first.</param>
		/// <param name="now"><see cref="Environment.TickCount"/>, read after the rest.</param>
		/// <param name="message">Each reason on its own paragraph, then the way out; null when every driver works.</param>
		/// <returns>Null when every driver works. Another one that does not is said once this one does.</returns>
		public static IVirtualDriver Judge(PadHealth[] pads, int now, out string message)
		{
			message = null;
			IVirtualDriver faulty = null;
			var lines = new List<string>();
			for (var i = 0; i < pads.Length; i++)
			{
				var pad = pads[i];
				// A driver that is not there is the Virtual Device Driver issue, which offers to install it.
				if (!pad.Wanted || pad.Driver == null || faulty != null && faulty != pad.Driver)
					continue;
				var number = i + 1;
				if (!pad.IsRunning)
				{
					// The same for every controller it makes.
					if (faulty == null)
						lines.Add(string.Format(
							UiLanguage.T("VirtualDriverNotWorkingIssue.DriverIsNotRunning", "{0} is installed but not running, so it makes no virtual controllers."), pad.Driver.Name));
					faulty = pad.Driver;
					continue;
				}
				// A pad held back is not tried again while the places stay the same, so its count cannot grow. When the attempt
				// that held it back never saw its controller, it is said at once, in the words of what that attempt found. One
				// Windows put in another place was seen, and the driver works. One tried again is said after enough failures
				// that no passing moment explains.
				if (pad.HeldAs == VirtualError.NotAnswering)
					lines.Add(string.Format(
						UiLanguage.T("VirtualDriverNotWorkingIssue.ControllerXInputDidNotAnswerWhile", "Controller {0}: XInput did not answer while its virtual controller was being made, so it was taken away again. It is tried again when a controller arrives or leaves."), number));
				else if (pad.HeldAs == VirtualError.PlaceNotGiven || pad.PlugFailures >= PlugFailuresToReport)
					lines.Add(pad.HeldAs == VirtualError.PlaceNotGiven || pad.LastResult == VirtualError.PlaceNotGiven
						? pad.PlugFailures <= 1
							? string.Format(
								UiLanguage.T("VirtualDriverNotWorkingIssue.ControllerTheDriverAcceptedItsVirtual", "Controller {0}: the driver accepted its virtual controller, but Windows never finished building it."),
								number)
							: string.Format(
								UiLanguage.T("VirtualDriverNotWorkingIssue.ControllerTheDriverAcceptedItsVirtual2", "Controller {0}: the driver accepted its virtual controller {1} times in a row, but Windows never finished building it."), number, pad.PlugFailures)
						: string.Format(
							UiLanguage.T("VirtualDriverNotWorkingIssue.ControllerTheDriverRefusedToMake", "Controller {0}: the driver refused to make its virtual controller {1} times in a row while XInput {0} was free (driver answer: {2})."),
							number, pad.PlugFailures, pad.LastAnswer));
				if (pad.FeedDrops >= FeedDropsToReport
					&& DInputHelper.IsRecent(pad.LastFeedDropTick, now, DInputHelper.FeedDropWindowMs))
					lines.Add(string.Format(
						UiLanguage.T("VirtualDriverNotWorkingIssue.ControllerTheDriverStoppedTakingIts", "Controller {0}: the driver stopped taking its input {1} times in a row (driver answer: {2}), so its virtual controller had to be made again each time."),
						number, pad.FeedDrops, pad.LastAnswer));
				if (lines.Count > 0)
					faulty = pad.Driver;
			}
			if (faulty == null)
				return null;
			// Says what the button does, not that it will work: on Windows 10 and later the setup of
			// ViGEmBus puts that driver back, and a person can close it.
			lines.Add(UiLanguage.T("VirtualDriverNotWorkingIssue.RepairInstallsAgain", "Repair installs the driver again; if its own setup opens, follow it to the end. If this message comes back afterwards, close and reopen x360ce, then restart Windows if it is still here."));
			message = string.Join(Environment.NewLine + Environment.NewLine, lines.ToArray());
			return faulty;
		}

		public override void FixTask()
		{
			// Runs on the issue panel's worker, never on the interface thread.
			var driver = _faulty;
			if (driver != null)
				VirtualDriverInstaller.ChangeElevated(AdminCommand.RepairVirtualDriver, driver);
		}

	}
}
