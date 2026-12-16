using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using x360ce.App.VirtualPads;

namespace x360ce.App.DInput
{
	/// <summary>Carries out a plan for putting controllers in a wanted order.</summary>
	/// <remarks>
	/// XInput gives out a place when a device arrives and cannot be asked for a particular one. So the
	/// order is made by controlling arrivals: take away everything holding a place, hold all of them with
	/// temporary controllers, then bring things back one at a time, each as its own place is freed,
	/// leaving Windows time to finish each before the next goes in.
	///
	/// XInput is not asked while real controllers are being switched off, since asking opens every
	/// controller it answers about and Windows cannot cleanly switch off a controller that is open.
	/// It is asked while controllers arrive: measured, a program that asks every second or faster
	/// while they arrive leaves them in the places they were made for, and one that asks once, or
	/// not until they are all there, leaves them in others.
	///
	/// Working out what to do is <see cref="XInputReorderPlan"/>, which touches nothing. This is the
	/// half that touches real hardware, kept apart from it so the plan can be shown to somebody, and
	/// refused, before a controller is switched off rather than after.
	/// </remarks>
	public class XInputReorderRunner
	{
		/// <summary>What happened, in the order it happened, for showing afterwards.</summary>
		public readonly List<string> Log = new List<string>();

		/// <summary>Why it stopped early, or null when every step was carried out.</summary>
		public string Failure;

		/// <summary>Whether anything was touched: set as this program starts letting go of the controllers.</summary>
		/// <remarks>A run refused before it is set changed nothing, so its report says only why.</remarks>
		public bool Started;

		/// <summary>Told what is happening, as each step is reached.</summary>
		/// <remarks>
		/// Each step waits for Windows to build or remove a device, which is seconds rather than an
		/// instant, and there are several. Without this the window sits there saying nothing while
		/// controllers switch off around somebody, which reads as a program that has stopped working.
		/// </remarks>
		public Action<string> Progress;

		void Say(string what)
		{
			Log.Add(what);
			var say = Progress;
			if (say != null)
				say(what);
		}

		static string Show(bool[] places)
		{
			return string.Join(" ", Enumerable.Range(0, 4)
				.Select(i => string.Format("{0}:{1}", i + 1, places[i] ? "taken" : "free")).ToArray());
		}

		#region Devices switched off

		/// <summary>Where the intent to switch a device off is written before the device is touched.</summary>
		/// <remarks>
		/// A controller switched off by a program that then stops running is a controller the person
		/// has to find and switch on again themselves, in a window they never opened, with nothing
		/// anywhere saying who did it. The intent is written down first, so the next run can put it
		/// back even if this one never reaches its own tidying up.
		/// </remarks>
		public static Func<string> PendingFile = () =>
			Path.Combine(Path.GetTempPath(), "x360ce.switched-off.txt");

		public static void RememberSwitchedOff(string deviceId)
		{
			try
			{
				var lines = Pending().ToList();
				if (!lines.Contains(deviceId, StringComparer.OrdinalIgnoreCase))
					lines.Add(deviceId);
				File.WriteAllText(PendingFile(), string.Join(Environment.NewLine, lines.ToArray()));
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}

		public static void ForgetSwitchedOff(string deviceId)
		{
			try
			{
				var lines = Pending()
					.Where(x => !string.Equals(x, deviceId, StringComparison.OrdinalIgnoreCase)).ToArray();
				if (lines.Length == 0)
					File.Delete(PendingFile());
				else
					File.WriteAllText(PendingFile(), string.Join(Environment.NewLine, lines));
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}

		static string[] Pending()
		{
			try
			{
				return File.Exists(PendingFile())
					? File.ReadAllLines(PendingFile()).Where(x => x.Trim().Length > 0).ToArray()
					: new string[0];
			}
			catch (IOException) { return new string[0]; }
			catch (UnauthorizedAccessException) { return new string[0]; }
		}

		/// <summary>The devices this program switched off for an order and that are still off.</summary>
		/// <remarks>Read from the notes and from what each device says now, so one that was switched back on, or unplugged, is not listed.</remarks>
		public static string[] StillSwitchedOff()
		{
			return Pending().Where(x => DeviceSwitch.IsOff(x) == true).ToArray();
		}

		/// <summary>Switches back on anything an earlier run switched off and never restored.</summary>
		/// <param name="stillOff">What is still off afterwards, and so still noted. Switching needs Administrator, so without it the note stays for a start that has it.</param>
		/// <returns>What was put back: read as off, and switched on.</returns>
		/// <remarks>
		/// Each device is asked, rather than taken on the word of the call that switched it. A device that is on already, or no
		/// longer there, has its note forgotten and is not counted as put back; one that would not come back keeps its note.
		/// </remarks>
		public static string[] RestoreAnythingLeftOff(out string[] stillOff)
		{
			var restored = new List<string>();
			var off = new List<string>();
			foreach (var deviceId in Pending())
			{
				try
				{
					if (DeviceSwitch.IsOff(deviceId) == true)
					{
						try
						{
							DeviceSwitch.SetState(deviceId, true);
							restored.Add(deviceId);
						}
						catch (InvalidOperationException ex)
						{
							JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
							off.Add(deviceId);
							continue;
						}
					}
				}
				catch (Exception ex)
				{
					// Whether it is on is not known, so the note stays and the next start tries again.
					JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(ex);
					off.Add(deviceId);
					continue;
				}
				ForgetSwitchedOff(deviceId);
			}
			stillOff = off.ToArray();
			return restored.ToArray();
		}

		#endregion

		/// <summary>Switches real controllers, asking for Administrator at most once in a run.</summary>
		ElevatedDevices _devices;

		/// <summary>Makes what switches real controllers. Replaced by tests, which switch none.</summary>
		internal static Func<ElevatedDevices> MakeSwitch = () => new ElevatedDevices();

		/// <summary>How long everything in this program that holds a controller has to let go of it, and XInput has to say which places are taken outside a wait for a change.</summary>
		static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(10);

		/// <summary>How long Windows is left to finish with a controller that was switched off, or has its place, before the next change is made.</summary>
		/// <remarks>Windows goes on building one after XInput shows it, and clears the place of one that went a moment later. Replaced by tests.</remarks>
		internal static TimeSpan Settle = TimeSpan.FromSeconds(4);

		/// <summary>The time between two questions to XInput while controllers arrive.</summary>
		static readonly TimeSpan WatchPause = TimeSpan.FromMilliseconds(250);

		/// <summary>The hardware each pad's controller was found to be when it arrived, or null when that could not be told; by pad index.</summary>
		readonly string[] _made = new string[4];

		/// <summary>The place the plan expects each pad's controller to take; by pad index.</summary>
		readonly int[] _madeAt = { -1, -1, -1, -1 };

		/// <summary>The temporary controllers, by the place each one holds.</summary>
		readonly IVirtualPad[] _temporary = new IVirtualPad[4];

		/// <summary>Carries the plan out, stopping at the first step that fails.</summary>
		/// <remarks>
		/// Always the same stages, in the order the plan lists them:
		/// 1. This program stops everything that reads controllers, and takes its own away.
		/// 2. The copy running as Administrator switches the real ones off.
		/// 3. Temporary controllers take every place. Then the others arrive one at a time, each as its own place is freed:
		///    this program's own, and the real ones switched back on by the copy, which is told to go at the end.
		/// 4. The places are compared with what the plan expected.
		/// Only then does this program read controllers again. Until they arrive not even the places are read: XInput and
		/// DirectInput hold open every controller they have answered about, and Windows cannot cleanly
		/// switch off a controller that anything holds.
		/// </remarks>
		public bool Run(XInputReorderPlan plan)
		{
			if (plan == null || plan.Refusal != null || plan.Steps.Count == 0)
			{
				Failure = plan == null ? "There was no plan." : plan.Refusal;
				return false;
			}
			var helper = Global.DHelper;
			if (helper == null)
			{
				Failure = "The device loop is not running, so nothing can be made or taken away.";
				return false;
			}
			// Not waited for: the plan is for the controllers and the driver as they were when it was made.
			if (!Monitor.TryEnter(VirtualDriverInstaller.OneChange))
			{
				Failure = "A driver is being changed or controllers are being removed, so nothing was changed. Try again in a moment.";
				return false;
			}
			try
			{
				return RunAlone(helper, plan);
			}
			finally
			{
				Monitor.Exit(VirtualDriverInstaller.OneChange);
			}
		}

		bool RunAlone(DInputHelper helper, XInputReorderPlan plan)
		{
			// Asked before anything is touched. XInput that does not answer now would not answer at the end either, with the
			// order made and nothing to say where it went. Given as long as letting go is, since XInput is silent for seconds
			// while Windows builds a controller that has just arrived.
			var start = DInputHelper.OccupiedPlaces(StopLimit);
			if (start == null)
			{
				Failure = "XInput is not answering, so nothing was changed. Try again in a moment.";
				return false;
			}
			Say(string.Format("Places at the start: {0}", Show(start)));
			try
			{
				Started = true;
				if (!helper.ReleaseForDeviceRemoval(StopLimit))
				{
					Failure = "This program could not let go of the controllers in time, so none was "
						+ "switched off. Try again in a moment.";
					return false;
				}
				_devices = MakeSwitch();
				_devices.Said = Say;
				var number = 0;
				foreach (var step in plan.Steps)
				{
					number++;
					// After a step has failed, only switching real controllers back on is still done. Left
					// off, they would stay off until this program next starts.
					if (Failure != null && step.Kind != XInputReorderPlan.StepKind.EnableReal)
						continue;
					Say(string.Format("Step {0} of {1}: {2}...", number, plan.Steps.Count, step));
					RunStep(helper, plan, step);
					// A real controller switched on while these hold every place would get none.
					if (Failure != null)
						TakeAwayTemporary();
				}
				if (Failure == null)
					Verify(helper, plan);
				return Failure == null;
			}
			finally
			{
				// Temporary controllers never outlast the order, whatever happened to it.
				TakeAwayTemporary();
				// An order that did not come out is not trusted to have put these where they belong: they are taken away, and
				// the next pass makes each one again in its own place, as it does whenever one is missing. Only once the input
				// thread has stopped: until then the controllers are its own.
				if (Failure != null && _devices != null)
				{
					for (uint pad = 1; pad <= 4; pad++)
						helper.DisableFeeding(pad);
					XInputPlaces.Forget();
				}
				// The copy running as Administrator goes first, then this program picks everything up
				// again. Forgotten rather than assumed, so the next pass makes whatever the game asks for
				// now instead of trusting a picture taken before any of this happened.
				if (_devices != null)
					_devices.Dispose();
				_devices = null;
				helper.ResumeAfterDeviceRemoval();
				XInputPlaces.Invalidate();
			}
		}

		/// <summary>Adds why a step failed, keeping why any earlier one did.</summary>
		bool Fail(string why)
		{
			Failure = Failure == null ? why : Failure + Environment.NewLine + why;
			return false;
		}

		bool RunStep(DInputHelper helper, XInputReorderPlan plan, XInputReorderPlan.Step step)
		{
			switch (step.Kind)
			{
				case XInputReorderPlan.StepKind.RemoveVirtual:
					// Taken away already, with everything else this program was holding.
					return Done(step);
				case XInputReorderPlan.StepKind.DisableReal:
					return SwitchRealOff(step);
				case XInputReorderPlan.StepKind.CreateVirtual:
					return MakeVirtual(helper, step);
				case XInputReorderPlan.StepKind.HoldPlaces:
					return HoldPlaces(plan.TemporaryDriver, step);
				case XInputReorderPlan.StepKind.FreePlaces:
					return FreePlaces(step);
				default:
					return SwitchRealOn(step);
			}
		}

		/// <summary>Says the step is done.</summary>
		bool Done(XInputReorderPlan.Step step)
		{
			Say(string.Format("{0} - done", step));
			return true;
		}

		/// <summary>Makes temporary controllers, one at a time, until every place is held.</summary>
		bool HoldPlaces(IVirtualDriver driver, XInputReorderPlan.Step step)
		{
			// Everything the plan knows of has gone, or is about to.
			if (!WaitUntil(x => !x.Contains(true)))
				return Fail(string.Format("{0} failed: XInput still shows another controller.", step));
			var held = new bool[4];
			var given = new List<int>();
			while (held.Contains(false))
			{
				VirtualError error;
				string answer;
				var temporary = driver.Plug(0, out error, out answer);
				if (temporary == null)
					return Fail(string.Format("{0} failed: the {1} would not make one. {2}", step, driver.Name, answer));
				bool answered;
				var place = DInputHelper.WaitForPlace(held, temporary.Version, out answered);
				if (place < 0)
				{
					temporary.Dispose();
					return Fail(string.Format("{0} failed: XInput {1}.", step, answered ? "gave one no place" : "is not answering"));
				}
				_temporary[place] = temporary;
				held[place] = true;
				given.Add(place + 1);
			}
			// In the order they came, so a report tells which of the free places Windows gives a new controller there.
			Say(string.Format("{0} - done, they were given XInput {1}", step, string.Join(", ", given)));
			return true;
		}

		/// <summary>Frees the place a controller is meant for. Every other one is held, so there is no other it can be given.</summary>
		bool MakeRoom(XInputReorderPlan.Step step)
		{
			var place = step.ExpectedPlace;
			if (place < 0)
				return true;
			var temporary = _temporary[place];
			if (temporary != null)
			{
				_temporary[place] = null;
				var listed = XInputPlaces.VirtualHardwareNow().Count;
				temporary.Dispose();
				// Windows lists it for a moment longer. The next controller can be given its name, and would then not be
				// seen to arrive.
				var until = DateTime.UtcNow + ListedLimit;
				while (XInputPlaces.VirtualHardwareNow().Count >= listed && DateTime.UtcNow < until)
					Thread.Sleep(AskPause);
			}
			return WaitUntil(x => !x[place]) || Fail(string.Format("{0} failed: XInput {1} is not free.", step, place + 1));
		}

		/// <summary>Waits until XInput shows a controller in the place freed for this one, and leaves Windows time to finish it, then says the step is done.</summary>
		bool Arrived(XInputReorderPlan.Step step)
		{
			// Once a step has failed, where a real controller lands no longer matters.
			if (Failure == null && step.ExpectedPlace >= 0 && !WaitUntil(x => x[step.ExpectedPlace]))
				return Fail(string.Format("{0} failed: XInput shows no controller there.", step));
			Watch(Settle);
			return Done(step);
		}

		bool MakeVirtual(DInputHelper helper, XInputReorderPlan.Step step)
		{
			// The tab this controller belongs to, which is what carries its mappings. Not the number of the
			// place it is going into: taking that as the tab handed every tab another tab's controller, so
			// the order came out right and every tab pointed at the wrong one.
			var pad = step.Pad;
			if (pad < 1 || pad > 4)
				return Fail(string.Format("{0} failed: it is not a controller this program made.", step));
			if (!MakeRoom(step))
				return false;
			// The controller that appears is the one that was not there before, which is the only way of knowing which it is.
			var before = XInputPlaces.VirtualHardwareNow();
			var error = helper.PlugForOrder((uint)pad);
			if (error != VirtualError.None)
				return Fail(string.Format("{0} failed: {1}", step, Describe(error, pad)));
			if (!Arrived(step))
				return false;
			var appeared = XInputPlaces.VirtualHardwareNow();
			appeared.ExceptWith(before);
			// More than one, or none yet, cannot be claimed: it holds the place all the same.
			_made[pad - 1] = appeared.Count == 1 ? appeared.First() : null;
			_madeAt[pad - 1] = step.ExpectedPlace;
			return true;
		}

		/// <summary>Takes away the temporary controllers that are left, in the places nobody asked for.</summary>
		bool FreePlaces(XInputReorderPlan.Step step)
		{
			var left = Enumerable.Range(0, 4).Where(i => _temporary[i] != null).ToArray();
			TakeAwayTemporary();
			return WaitUntil(x => left.All(i => !x[i])) ? Done(step) : Fail(string.Format("{0} failed: XInput still shows one.", step));
		}

		/// <summary>Takes away every temporary controller there still is.</summary>
		void TakeAwayTemporary()
		{
			for (var i = 0; i < _temporary.Length; i++)
			{
				if (_temporary[i] != null)
					_temporary[i].Dispose();
				_temporary[i] = null;
			}
		}

		bool SwitchRealOff(XInputReorderPlan.Step step)
		{
			// Written down before it is touched, not after. A step that fails half way through leaves a
			// controller switched off, and the note is the only thing that knows to put it back.
			RememberSwitchedOff(step.HardwareId);
			string error;
			if (!_devices.Switch(false, new[] { step.HardwareId }, out error))
			{
				ForgetSwitchedOff(step.HardwareId);
				return Fail(string.Format("{0} failed: {1}", step, error));
			}
			// XInput is not asked meanwhile: it would hold open those that are still on.
			Thread.Sleep(Settle);
			return Done(step);
		}

		bool SwitchRealOn(XInputReorderPlan.Step step)
		{
			// Switched on whatever comes of this, and whatever failed before. A place that stays taken leaves it to any
			// other, so none is held any more.
			if (Failure == null && !MakeRoom(step))
				TakeAwayTemporary();
			string error;
			if (!_devices.Switch(true, new[] { step.HardwareId }, out error))
				return Fail(string.Format("{0} failed: {1} It is still switched off - switch it on in Device "
					+ "Manager, or start this program as Administrator and it will be put back.", step, error));
			ForgetSwitchedOff(step.HardwareId);
			return Arrived(step);
		}

		/// <summary>Compares the places XInput shows, now that no temporary controller is left, with what the plan expected.</summary>
		/// <remarks>
		/// Where each of this program's controllers is, is noted only when they agree. Otherwise they are taken away and made
		/// again by the next pass.
		/// </remarks>
		void Verify(DInputHelper helper, XInputReorderPlan plan)
		{
			var expected = new bool[4];
			foreach (var step in plan.Steps)
				if ((step.Kind == XInputReorderPlan.StepKind.CreateVirtual || step.Kind == XInputReorderPlan.StepKind.EnableReal)
					&& step.ExpectedPlace >= 0)
					expected[step.ExpectedPlace] = true;
			var identities = new PlaceIdentity[4];
			var end = DInputHelper.OccupiedPlaces(StopLimit, identities);
			if (end == null)
			{
				Say("Places at the end   : XInput is not answering, so where the controllers went is not known.");
				return;
			}
			Say(string.Format("Places at the end   : {0}", Show(end)));
			if (!end.SequenceEqual(expected))
			{
				Fail(string.Format("XInput shows {0}, but the order should have given {1}.", Show(end), Show(expected)));
				return;
			}
			// Which controller is where, when the library says: a place made for one of this program's holds that one.
			for (var pad = 1; pad <= 4; pad++)
			{
				var place = _madeAt[pad - 1];
				if (place >= 0 && !DInputHelper.MayBeOurs(identities[place], helper.Pads[pad - 1].Version))
				{
					Fail(string.Format("XInput {0} holds another controller than the one this program made for it, so the order is not the one asked for.", place + 1));
					return;
				}
			}
			for (var pad = 1; pad <= 4; pad++)
				if (_madeAt[pad - 1] >= 0)
					helper.RememberOurPlace((uint)pad, _madeAt[pad - 1], _made[pad - 1]);
		}

		/// <summary>The time between two looks while something is waited for.</summary>
		const int AskPause = 50;

		/// <summary>How long Windows has to stop listing a temporary controller. It can take longer while another program holds it open, and then nothing gets its name.</summary>
		static readonly TimeSpan ListedLimit = TimeSpan.FromSeconds(2);

		/// <summary>Asks XInput which places are taken until it answers what is waited for.</summary>
		/// <returns>False when it did not within <see cref="StopLimit"/>.</returns>
		static bool WaitUntil(Func<bool[], bool> isSo)
		{
			var until = DateTime.UtcNow + StopLimit;
			do
			{
				var places = DInputHelper.OccupiedPlaces(until - DateTime.UtcNow);
				if (places != null && isSo(places))
					return true;
				Thread.Sleep(AskPause);
			}
			while (DateTime.UtcNow < until);
			return false;
		}

		/// <summary>Waits for the time given, asking XInput which places are taken at the start and every <see cref="WatchPause"/>.</summary>
		static void Watch(TimeSpan time)
		{
			var until = DateTime.UtcNow + time;
			do
			{
				DInputHelper.OccupiedPlaces(WatchPause);
				var left = until - DateTime.UtcNow;
				if (left > TimeSpan.Zero)
					Thread.Sleep(left < WatchPause ? left : WatchPause);
			}
			while (DateTime.UtcNow < until);
		}

		/// <summary>What the driver said, in words, about the pad it was asked for.</summary>
		static string Describe(VirtualError error, int pad)
		{
			var text = JocysCom.ClassLibrary.Runtime.Attributes.GetDescription(error);
			try { return string.Format(text, pad, XInputPlaces.HolderWords(null)); }
			catch (FormatException) { return text; }
		}

		/// <summary>What happened, for showing when it is over.</summary>
		public override string ToString()
		{
			var text = new StringBuilder();
			foreach (var line in Log)
				text.AppendLine(line);
			if (Failure != null)
			{
				if (text.Length > 0)
					text.AppendLine();
				text.AppendLine(Failure);
				// Refused before anything was touched, nothing was made again either.
				if (Started)
				{
					text.AppendLine();
					text.AppendLine("This is what happened while the order was being made. Since then each controller "
						+ "has been made again as soon as its own place was free: the list above shows where they are now.");
				}
			}
			return text.ToString();
		}
	}
}
