using System;
using JocysCom.ClassLibrary.Controls;
using SharpDX.XInput;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using x360ce.App.VirtualPads;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.App.DInput
{
	public partial class DInputHelper
	{

		/// <summary>True while the current game uses virtual controllers.</summary>
		internal bool virtualModeActive;

		/// <summary>Each pad's virtual controller, or null while it has none.</summary>
		/// <remarks>
		/// The plug worker writes it here as the last thing it does, once the controller is in its own place. From then on
		/// only the input thread uses it, or the worker that suspended the input thread. Others ask <see cref="IsPluggedIn"/>.
		/// </remarks>
		internal readonly IVirtualPad[] Pads = new IVirtualPad[4];

		/// <summary>Whether a pad has its virtual controller. Any thread may ask.</summary>
		/// <param name="padIndex">The pad, 0 to 3.</param>
		public bool IsPluggedIn(int padIndex)
		{
			var pad = System.Threading.Volatile.Read(ref Pads[padIndex]);
			return pad != null && pad.IsAttached;
		}

		/// <summary>Which driver each pad's controller was last asked of.</summary>
		/// <remarks>Written by the input thread while no plug of that pad is under way, and read by the plug.</remarks>
		readonly VirtualDriverChoice[] _choices = new VirtualDriverChoice[4];

		/// <summary>
		/// Enable or disable virtual controllers depending on game settings.
		/// </summary>
		/// <param name="game"></param>
		internal void UpdateVirtualDevices(UserGame game)
		{

			// Allow if not testing or testing with option enabled.
			var o = SettingsManager.Options;
			var allow = !o.TestEnabled || o.TestSetXInputStates;
			if (!allow)
				return;
			// The master switch comes first: off means no emulated controller whatever the game asks
			// for, so a wheel can be swapped for a real pad without leaving the game.
			var isVirtual = o.XInputEnabled
				&& game != null && (game.EmulationType & (int)EmulationType.Virtual) != 0;
			// If game does not use virtual emulation then...
			if (!isVirtual)
			{
				// Once when leaving virtual mode. This method runs on every update.
				if (virtualModeActive)
				{
					// A plug still under way is left to finish first; a later pass lets go of what it made.
					if (!SettlePlugging())
						return;
					for (uint i = 1; i <= 4; i++)
					{
						DisableFeeding(i);
						// The Test sliders drive a tab without a controller too.
						DropGameForce(i);
					}
					// Nothing is asked of a driver now, so nothing it did before is held against it.
					ForgetBusHealth();
				}
				virtualModeActive = false;
				return;
			}
			virtualModeActive = true;
			for (uint i = 1; i <= 4; i++)
			{
				var own = (int)i - 1;
				var plugging = _plugging[own];
				if (plugging != null)
				{
					// Being plugged in on a worker. Nothing is fed until that has finished.
					if (!plugging.IsCompleted)
						continue;
					_plugging[own] = null;
					var result = PlugOutcome(i, plugging);
					VirtualErrors[own] = result;
					// A plug held back never reached the driver, so it is not counted for or against it.
					if (!_heldBack[own])
						PlugFailures[own] = NextPlugFailures(PlugFailures[own], result);
					if (result != VirtualError.None)
						_NextPlugAttempt[own] = unchecked(Environment.TickCount + PlugRetryMs);
				}
				if (!WantsVirtual(game, i))
				{
					DisableFeeding(i);
					VirtualErrors[own] = VirtualError.None;
					continue;
				}
				// Another driver is to make it now, whatever the last one came to.
				var choice = o.GetVirtualDriver(own);
				if (_choices[own] != choice)
				{
					_choices[own] = choice;
					DisableFeeding(i);
					ForgetBusHealth(own);
				}
				if (Pads[own] != null)
				{
					if (FeedDevice(i))
						continue;
					// It is gone: its driver was updated or removed, or took it away because the PC goes to sleep. The next
					// plug makes it again.
					var now = Environment.TickCount;
					var drops = NextFeedDrops(FeedDrops[own], LastFeedDropTick[own], now);
					if (NoteAnswer(own, Pads[own].Problem, drops == 1))
						JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(string.Format(
							"Controller {0}: its virtual controller is gone: {1}.", i, Pads[own].Problem), System.Diagnostics.TraceLevel.Info);
					// The time before the count, so a reader that reads the count first never pairs a new
					// count with an old time.
					LastFeedDropTick[own] = now;
					FeedDrops[own] = drops;
					// Gone once, it is made again at once. One that goes again and again waits like a refused plug.
					if (drops > 1)
						_NextPlugAttempt[own] = unchecked(now + PlugRetryMs);
					DisableFeeding(i);
				}
				// A refusal is not asked about again for a while. Asking costs a probe of all four
				// places and a read of the device tree, and asked on every pass it held the whole
				// thread to a few passes a second for as long as the places stayed full - and a
				// wheel fed at that rate swings from side to side.
				if (IsWaiting(_NextPlugAttempt[own], Environment.TickCount, PlugRetryMs))
					continue;
				// It has no place until a controller comes or goes.
				if (_heldAtChange[own] == XInputPlaces.Generation)
					continue;
				// Plugging in waits up to five seconds for Windows to give the controller a place
				// and reads the device tree twice: three to four seconds a controller, measured.
				// On this thread that stopped every controller being polled for as long, and a
				// wheel under a spring ran to its stop. The wait is a worker's now; the answer is
				// taken in on a later pass. One at a time: plugging in connects the lower places
				// first, so two at once each undo the other's work and neither arrives.
				if (PlugUnderWay(false))
					continue;
				BeginPlug(i);
			}
		}

		/// <summary>What was last sent to each XInput place, so the same thing is not sent again.</summary>
		/// <remarks>
		/// Sending vibration is a call into the driver, and this runs up to a thousand times a second.
		/// Motors hold whatever they were last told, so repeating it changes nothing and costs everything.
		///
		/// The large motor's byte above the small motor's: -1 while nothing was sent, 0 once stopped, and above 0 while
		/// any force is running.
		/// </remarks>
		internal readonly int[] _lastPassedForce = new int[] { -1, -1, -1, -1 };

		/// <summary>The force each controller's game asked for last, 0 to 255 for each motor, by pad index.</summary>
		/// <remarks>
		/// A game says what it wants when that changes, not on every pass. A device whose force comes from
		/// several tabs is driven by what each asked for last, so one tab speaking does not silence another.
		/// Read and written only on the engine thread, and cleared by <see cref="DropGameForce"/> when a pad's controller is
		/// taken away, on the engine thread or while it is suspended.
		/// </remarks>
		internal readonly byte[] _lastLargeMotor = new byte[4];
		internal readonly byte[] _lastSmallMotor = new byte[4];

		/// <summary>A bit for each pad whose controller was taken away since the last pass, so the devices it drove are told.</summary>
		internal int _forcesDropped;

		/// <summary>The routing the devices were last told their force by. Read and written only on the engine thread.</summary>
		/// <remarks>
		/// A new routing can take a tab from a device's force sources: the tab switched off, or its Force
		/// feedback enabled switch. Nothing that tab's game says reaches the device after that, so the device
		/// is told once, at the force of the tabs it has now, or it would go on playing the tab taken away.
		/// </remarks>
		DeviceRouting _forceRouting;

		/// <summary>Where each pad passes its force this pass, the row whose strengths apply, and the force for each place. Reused, not made each pass.</summary>
		/// <remarks>The places and the rows are worked out by <see cref="ResolvePassPlaces"/>, only when they can have changed.</remarks>
		readonly int[] _passPlaces = new int[4];
		readonly PassThroughSource[] _passSources = new PassThroughSource[4];
		readonly byte[] _passLarge = new byte[4];
		readonly byte[] _passSmall = new byte[4];

		/// <summary>The routing, and the version of the XInput place table, the places each pad passes its force to were worked out from. Read and written only on the engine thread.</summary>
		DeviceRouting _passRouting;
		int _passVersion;

		/// <summary>Works out where each pad passes its force, when the routing or the XInput place table changed since the last time.</summary>
		/// <remarks>
		/// Neither changes on most passes, and then this is two compares. The routing is new when the settings,
		/// the game or the devices listed change, and the table when the places are read again after a device
		/// came or went. A new routing can carry new strengths for a pad already sending, worked out with it,
		/// so the pad is counted as arrived once, the way a new routing already re-merges the force it drives.
		///
		/// A place no pad passes to any more, its row unticked, its Pass through switched off or its controller
		/// gone elsewhere, is sent a stop once, through <see cref="_passRetry"/>. Nothing else would reach it, and
		/// its motors would go on at the last force sent.
		/// </remarks>
		/// <param name="routing">The routing of this pass.</param>
		/// <param name="version">The table's <see cref="XInputPlaces.Version"/>, read before the table.</param>
		/// <param name="places">The table, as <see cref="XInputPlaces.Current"/> holds it.</param>
		/// <returns>A bit for each pad with a place, when the places were worked out again; 0 on a pass where neither changed.</returns>
		public int ResolvePassPlaces(DeviceRouting routing, int version, IReadOnlyDictionary<string, int> places)
		{
			if (routing == _passRouting && version == _passVersion)
				return 0;
			_passRouting = routing;
			_passVersion = version;
			var arrived = 0;
			var passedTo = 0;
			for (var pad = 0; pad < _passPlaces.Length; pad++)
			{
				var place = routing.PassThroughPlace(pad, places, out _passSources[pad]);
				_passPlaces[pad] = place;
				if (place >= 0 && place < 4)
				{
					arrived |= 1 << pad;
					passedTo |= 1 << place;
				}
			}
			for (var place = 0; place < _passLarge.Length; place++)
			{
				if ((passedTo & (1 << place)) != 0)
					continue;
				_passLarge[place] = 0;
				_passSmall[place] = 0;
				if (_lastPassedForce[place] > 0)
					_passRetry |= 1 << place;
				else
					_passRetry &= ~(1 << place);
			}
			return arrived;
		}

		/// <summary>Keeps the newest force each pad's game asked for, in <see cref="_lastLargeMotor"/> and <see cref="_lastSmallMotor"/>.</summary>
		/// <returns>A bit for each pad whose game asked for something since the last pass.</returns>
		internal int TakeForces()
		{
			var arrived = 0;
			for (var pad = 0; pad < Pads.Length; pad++)
			{
				var controller = System.Threading.Volatile.Read(ref Pads[pad]);
				PadForces forces;
				if (controller != null && controller.TakeForces(out forces))
				{
					_lastLargeMotor[pad] = forces.Large;
					_lastSmallMotor[pad] = forces.Small;
					arrived |= 1 << pad;
				}
				// The Test sliders come after the game, so they are felt while a game plays. Taken and cleared in one step,
				// so nothing they write meanwhile is lost.
				if (System.Threading.Volatile.Read(ref _testForces[pad]) < 0)
					continue;
				var test = System.Threading.Interlocked.Exchange(ref _testForces[pad], -1);
				_lastLargeMotor[pad] = (byte)(test >> 8);
				_lastSmallMotor[pad] = (byte)test;
				arrived |= 1 << pad;
			}
			return arrived;
		}

		/// <summary>The force for a device whose force comes from these pads: the strongest of each motor, each pad at what its game asked for last.</summary>
		/// <param name="pads">The pad indexes the force comes from.</param>
		/// <param name="arrived">A bit for each pad with something new this pass.</param>
		/// <param name="lastLarge">The large motor each pad's game asked for last.</param>
		/// <param name="lastSmall">The small motor each pad's game asked for last.</param>
		/// <param name="large">The large motor to play.</param>
		/// <param name="small">The small motor to play.</param>
		/// <returns>True when one of the pads has something new this pass, so the device is told.</returns>
		public static bool MergeForces(int[] pads, int arrived, byte[] lastLarge, byte[] lastSmall, out byte large, out byte small)
		{
			var changed = false;
			large = 0;
			small = 0;
			for (var i = 0; i < pads.Length; i++)
			{
				var pad = pads[i];
				if ((arrived & (1 << pad)) != 0)
					changed = true;
				if (lastLarge[pad] > large)
					large = lastLarge[pad];
				if (lastSmall[pad] > small)
					small = lastSmall[pad];
			}
			return changed;
		}

		/// <summary>The force to pass on to each XInput place: the strongest of each motor over the pads passing to it, each pad at what its game asked for last and at its own strengths.</summary>
		/// <param name="places">The place each pad passes its force to, 0 to 3, or -1 for none; by pad index.</param>
		/// <param name="sources">The row each pad passes its force by, whose strengths apply to it; by pad index.</param>
		/// <param name="arrived">A bit for each pad with something new this pass.</param>
		/// <param name="lastLarge">The large motor each pad's game asked for last.</param>
		/// <param name="lastSmall">The small motor each pad's game asked for last.</param>
		/// <param name="large">The large motor for each place; written for the places returned, and kept for the others.</param>
		/// <param name="small">The small motor for each place; written for the places returned, and kept for the others.</param>
		/// <returns>A bit for each place with something new to send. Two pads passing to one place are one force there.</returns>
		public static int MergePassedForces(int[] places, PassThroughSource[] sources, int arrived, byte[] lastLarge, byte[] lastSmall, byte[] large, byte[] small)
		{
			var changed = 0;
			for (var pad = 0; pad < places.Length; pad++)
				if (places[pad] >= 0 && places[pad] < 4 && (arrived & (1 << pad)) != 0)
					changed |= 1 << places[pad];
			// Nothing new for any place: what was sent last still stands, and the motors are still doing it.
			if (changed == 0)
				return 0;
			// Only the places worked out again: another keeps its force, which may still be waiting to be sent.
			for (var place = 0; place < large.Length; place++)
			{
				if ((changed & (1 << place)) == 0)
					continue;
				large[place] = 0;
				small[place] = 0;
			}
			for (var pad = 0; pad < places.Length; pad++)
			{
				var place = places[pad];
				if (place < 0 || place > 3 || (changed & (1 << place)) == 0)
					continue;
				// The strengths apply here as much as anywhere. Nothing further along applies them: a
				// controller's own motors are driven by the driver, which knows nothing of this program's settings. Worked
				// out with the routing, so applying them reads two numbers, takes no lock and makes nothing.
				var l = PadSetting.ApplyForceScale(lastLarge[pad], sources[pad].LargeScale);
				var s = PadSetting.ApplyForceScale(lastSmall[pad], sources[pad].SmallScale);
				if (l > large[place])
					large[place] = l;
				if (s > small[place])
					small[place] = s;
			}
			return changed;
		}

		/// <summary>Sends the force a game asked for on to a real controller, where that is wanted.</summary>
		/// <remarks>
		/// An emulated controller has no motors. A game rumbling one reaches nothing, and on an Xbox
		/// controller there is no other way in: its DirectInput face declares no force feedback at all,
		/// so the force feedback this program drives itself cannot reach it either.
		///
		/// Tabs passing their force to one place are merged there, the strongest of each motor.
		/// </remarks>
		/// <param name="routing">The routing of this pass.</param>
		/// <param name="arrived">A bit for each pad with something new this pass.</param>
		public void PassForcesThrough(DeviceRouting routing, int arrived)
		{
			// No tab passes its force on, none did when the places were last worked out, and nothing is waiting to
			// be sent: nothing to work out, merge or send. A routing that stops passing is worked out once, so the
			// places it passed to are sent a stop.
			if (!routing.PassesForceThrough && (_passRouting == null || !_passRouting.PassesForceThrough) && _passRetry == 0)
				return;
			// A pad whose place was just worked out again counts as arrived once, so a rebuild that changes its
			// stored strengths is sent at once, whether or not its game asks for anything new.
			arrived |= ResolvePassPlaces(routing, XInputPlaces.Version, XInputPlaces.Current);
			// What XInput was too busy to take last pass is sent again as it was worked out, with nothing worked out again.
			var places = MergePassedForces(_passPlaces, _passSources, arrived, _lastLargeMotor, _lastSmallMotor, _passLarge, _passSmall) | _passRetry;
			_passRetry = 0;
			for (var place = 0; place < 4; place++)
				if ((places & (1 << place)) != 0 && !PassForceTo(place, _passLarge[place], _passSmall[place], TimeSpan.Zero))
					_passRetry |= 1 << place;
		}

		/// <summary>A bit for each place whose force is worked out and not yet sent, so it is sent on the next pass: one XInput was too busy to take on the last pass, or the stop for a place no pad passes to any more. Read and written only on the engine thread, and cleared by <see cref="ResumeAfterDeviceRemoval"/> while it is suspended.</summary>
		int _passRetry;

		/// <summary>Sends one force to one place, and only when it differs from the last one sent.</summary>
		/// <param name="limit">How long to wait for Windows' XInput to be free. The input thread passes zero and never waits.</param>
		/// <returns>False when XInput was not free in time and nothing was sent.</returns>
		internal bool PassForceTo(int place, byte largeMotor, byte smallMotor, TimeSpan limit)
		{
			if (place < 0 || place > 3)
				return true;
			// Motors take the full range, and a byte of it is the top half of each. Multiplying by 257
			// spreads it back so that full means full rather than very nearly half.
			var left = (ushort)(largeMotor * 257);
			var right = (ushort)(smallMotor * 257);
			// Kept as the two bytes, 0 to 65535: never negative, so never the -1 of nothing sent, and above 0 for any force.
			var both = (largeMotor << 8) | smallMotor;
			if (_lastPassedForce[place] == both)
				return true;
			// Recorded only once sent. The input thread sends a refused force again on a later pass.
			if (SystemXInput.SetVibration(place, left, right, limit) == null)
				return false;
			_lastPassedForce[place] = both;
			return true;
		}

		/// <summary>Stops the motors of anything this program was driving through pass-through.</summary>
		/// <remarks>
		/// A controller left buzzing is one the person has to unplug. Nothing else stops it: the force
		/// was sent to the device itself, not to an emulated one that can simply be taken away.
		///
		/// Called by the workers that let go of every controller. Each waits for XInput no longer than it has to answer,
		/// and stops at the first place it could not reach, since the others would wait for the same read.
		/// </remarks>
		public void StopPassedForces()
		{
			var limit = TimeSpan.FromMilliseconds(XiAnswerMs);
			for (var place = 0; place < 4; place++)
				if (_lastPassedForce[place] > 0 && !PassForceTo(place, 0, 0, limit))
					break;
		}

		/// <summary>What the Test sliders asked for since the last pass, the large motor's byte above the small motor's, or -1 for nothing new; by pad index.</summary>
		readonly int[] _testForces = { -1, -1, -1, -1 };

		/// <summary>Drops what a pad's game asked for, once its controller is taken away, so none of it plays on.</summary>
		/// <param name="userIndex">The pad, 1 to 4.</param>
		/// <remarks>
		/// The last force stops counting towards any device's force or any place it is passed on to, and those are told on
		/// the next pass. Every way a controller goes calls this, and so does picking them back up after a Repair, Remove
		/// Leftover Pads or Auto-Order. Runs on the input thread, or while it is suspended. Field writes only: nothing is
		/// made or waited for.
		/// </remarks>
		internal void DropGameForce(uint userIndex)
		{
			System.Threading.Volatile.Write(ref _testForces[userIndex - 1], -1);
			_lastLargeMotor[userIndex - 1] = 0;
			_lastSmallMotor[userIndex - 1] = 0;
			_forcesDropped |= 1 << (int)(userIndex - 1);
		}

		/// <summary>Asks for a force on one pad, as the Test sliders do: it is taken with what the pad's game asks for.</summary>
		public void SetVibration(MapTo userIndex, byte largeMotor, byte smallMotor)
		{
			// Nothing takes it otherwise, and it would play when the next game starts.
			if (virtualModeActive)
				System.Threading.Volatile.Write(ref _testForces[(int)userIndex - 1], (largeMotor << 8) | smallMotor);
		}

		/// <summary>The plug of each controller under way on a worker, or null.</summary>
		internal readonly System.Threading.Tasks.Task<VirtualError>[] _plugging = new System.Threading.Tasks.Task<VirtualError>[4];

		/// <summary>Starts plugging in the controller for one pad on a worker; a later pass takes in the answer.</summary>
		/// <remarks>
		/// A controller put somewhere else last time, or given no place at all, is made again only once a controller has come
		/// or gone, or it would be made and taken away every few seconds for nothing: each time a device change, and the whole
		/// device list read again. The places it was taken away with go to the worker whatever the attempts since came to,
		/// and the worker looks at the places as it does for a taken one, so the input thread never asks XInput.
		/// </remarks>
		public System.Threading.Tasks.Task<VirtualError> BeginPlug(uint userIndex)
		{
			var misplacedWith = _misplacedWith[userIndex - 1];
			// Set by the worker only when it holds the plug back, so a plug that ends any other way, or faults, is counted.
			_heldBack[userIndex - 1] = false;
			var plugging = System.Threading.Tasks.Task.Run(() => EnableFeeding(userIndex, misplacedWith));
			_plugging[userIndex - 1] = plugging;
			return plugging;
		}

		/// <summary>Whether a plug is under way on a worker; with <paramref name="unfinishedOnly"/>, only one that has not finished counts.</summary>
		/// <remarks>Asked on every pass while a controller is wanted and a plug runs, so it reads the reserved array and makes nothing.</remarks>
		bool PlugUnderWay(bool unfinishedOnly)
		{
			for (var i = 0; i < _plugging.Length; i++)
			{
				var plugging = _plugging[i];
				if (plugging != null && (!unfinishedOnly || !plugging.IsCompleted))
					return true;
			}
			return false;
		}

		/// <summary>Takes in every finished plug and forgets it. False, with nothing taken in, while one is still under way.</summary>
		/// <remarks>
		/// The controllers are never let go of while a plug is under way. The plug would win that race: its
		/// controller connects after every other one has been taken away.
		/// </remarks>
		bool SettlePlugging()
		{
			if (PlugUnderWay(true))
				return false;
			for (var i = 0; i < _plugging.Length; i++)
			{
				if (_plugging[i] == null)
					continue;
				PlugOutcome((uint)i + 1, _plugging[i]);
				_plugging[i] = null;
			}
			return true;
		}

		/// <summary>Waits for every plug under way, up to the time given, then takes in what they did.</summary>
		/// <remarks>A plug waits up to five seconds for Windows to give its controller a place.</remarks>
		void WaitForPlugging(TimeSpan timeout)
		{
			var until = DateTime.UtcNow + timeout;
			foreach (var plugging in _plugging)
			{
				if (plugging == null)
					continue;
				var left = until - DateTime.UtcNow;
				((IAsyncResult)plugging).AsyncWaitHandle.WaitOne(left > TimeSpan.Zero ? left : TimeSpan.Zero);
			}
			SettlePlugging();
		}

		/// <summary>What a finished plug came to, with a fault written to the log when it is news.</summary>
		/// <param name="userIndex">The pad, 1 to 4.</param>
		/// <param name="plugging">The finished plug.</param>
		/// <remarks>
		/// Every place a finished plug is let go of reads it through here. A faulted task nobody reads
		/// is raised again by the finalizer as an unobserved exception, and that reached the person as
		/// a crash report about a controller that was simply switched off.
		/// </remarks>
		public VirtualError PlugOutcome(uint userIndex, System.Threading.Tasks.Task<VirtualError> plugging)
		{
			if (!plugging.IsFaulted)
				return plugging.Result;
			var own = (int)userIndex - 1;
			var fault = plugging.Exception.GetBaseException();
			if (NoteAnswer(own, fault.Message, PlugFailures[own] == 0))
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(fault);
			return VirtualError.Other;
		}

		/// <summary>When each controller may next be asked for a place, after a refusal.</summary>
		readonly int[] _NextPlugAttempt = new int[4];
		/// <summary>How long a refused controller waits before asking for a place again.</summary>
		public const int PlugRetryMs = 2000;

		/// <summary>Why each controller could not be made or went away the last time, in the words of Windows, or null.</summary>
		/// <remarks>
		/// Written by the plug worker and by the input thread, never both at once for one controller. Cleared by
		/// <see cref="ForgetBusHealth()"/>. Read without a lock by the Issues tab's
		/// <see cref="Issues.VirtualDriverNotWorkingIssue"/>, which names it.
		/// </remarks>
		public readonly string[] DriverAnswers = new string[4];

		/// <summary>Keeps why a controller could not be made or went away.</summary>
		/// <param name="own">The pad, 0 to 3.</param>
		/// <param name="isFirst">Whether it was fine until now.</param>
		/// <returns>
		/// True when that is news. A driver that goes on refusing does so every few seconds, and a line each time would
		/// bury the log.
		/// </returns>
		bool NoteAnswer(int own, string answer, bool isFirst)
		{
			var isNews = isFirst || DriverAnswers[own] != answer;
			DriverAnswers[own] = answer;
			return isNews;
		}

		/// <summary>Plugs of each controller in a row that failed while its own XInput place was free.</summary>
		/// <remarks>
		/// Written by the input thread when a plug is taken in; see <see cref="NextPlugFailures"/>. Cleared by
		/// <see cref="ForgetBusHealth()"/>. Read without a lock by the Issues tab.
		/// </remarks>
		public readonly int[] PlugFailures = new int[4];

		/// <summary>How many times in a row each controller went away, each within <see cref="FeedDropWindowMs"/> of the one before.</summary>
		/// <remarks>
		/// Written by the input thread after <see cref="LastFeedDropTick"/>, so a reader that reads this first
		/// never pairs a new count with an old time. Cleared by <see cref="ForgetBusHealth()"/>. Read without a lock by
		/// the Issues tab.
		/// </remarks>
		public readonly int[] FeedDrops = new int[4];

		/// <summary><see cref="Environment.TickCount"/> when each controller last went away.</summary>
		/// <remarks>Written by the input thread only, before <see cref="FeedDrops"/>. Read without a lock by the Issues tab, after the count.</remarks>
		public readonly int[] LastFeedDropTick = new int[4];

		/// <summary>How close together a controller must go away to count as one run.</summary>
		/// <remarks>
		/// A worker plugs it in again in up to four seconds, so a driver that keeps dropping it does so about every five.
		/// Thirty seconds holds several of those cycles. A single drop an hour after the last one, which is what a driver
		/// update does, starts a new run of one.
		/// </remarks>
		public const int FeedDropWindowMs = 30000;

		/// <summary>Plugs failed in a row in a free place, after one more plug has finished.</summary>
		/// <remarks>
		/// Only an attempt the driver took part in counts. A refusal (Other, OtherVersion) and a controller the driver
		/// accepted but Windows never built (PlaceNotGiven) are the driver failing. A controller that
		/// arrived, even in the wrong place, is the driver working. A taken place or a missing driver never
		/// got that far, so they leave the count as it was.
		/// </remarks>
		public static int NextPlugFailures(int failures, VirtualError result)
		{
			switch (result)
			{
				case VirtualError.None:
				case VirtualError.PlaceWrong:
					return 0;
				case VirtualError.Other:
				case VirtualError.OtherVersion:
				case VirtualError.PlaceNotGiven:
					return failures + 1;
				default:
					return failures;
			}
		}

		/// <summary>How many times in a row a controller has gone away after one more, given when the last one was.</summary>
		public static int NextFeedDrops(int drops, int lastDropTick, int now)
		{
			return drops > 0 && IsRecent(lastDropTick, now, FeedDropWindowMs) ? drops + 1 : 1;
		}

		/// <summary>Forgets what the drivers did to each controller, so what they do next is judged afresh.</summary>
		/// <remarks>
		/// That includes a controller held back for the places it was put elsewhere with or given none. Every hold the
		/// Issues tab reads then comes from an attempt made since, and Repair, which the Issues tab offers for one Windows
		/// never built, tries it again instead of leaving it held until a controller comes or goes.
		/// </remarks>
		internal void ForgetBusHealth()
		{
			for (var i = 0; i < 4; i++)
				ForgetBusHealth(i);
		}

		/// <summary>The same for one pad, 0 to 3.</summary>
		void ForgetBusHealth(int own)
		{
			DriverAnswers[own] = null;
			PlugFailures[own] = 0;
			FeedDrops[own] = 0;
			_misplacedWith[own] = -1;
			_heldAtChange[own] = -1;
			_NextPlugAttempt[own] = Environment.TickCount;
		}

		/// <summary>Lets go of every controller, so Windows can remove one, switch one off or change a driver.</summary>
		/// <remarks>
		/// Windows takes nothing away while a program has it open: it asks for a restart instead, and finishes building no
		/// new controller before that. This program has every controller open: its own virtual ones, those both XInput
		/// libraries have answered about, and those it reads through DirectInput. A controller that has gone counts as
		/// well for as long as it is open, and its driver with it.
		///
		/// The pass under way finishes first, and so does a plug under way. A plug left running would go on after
		/// everything was let go of: its next look at the places loads XInput again, which opens the controllers being
		/// switched off or removed, and its controller can arrive while the driver is repaired, or while Windows is
		/// meant to be forgetting the places before controllers are put in order.
		///
		/// The XInput library is let go of under <see cref="SharpDX.XInput.Controller.XInputLock"/>, which the display
		/// reader holds while XInput answers. A read that does not come back holds it until it does, so the wait has
		/// a limit. Past it nothing is let go of, the input thread goes on, and the person is told XInput is not
		/// answering.
		///
		/// <see cref="ResumeAfterDeviceRemoval"/> picks all of it up again: the loop opens a device for every controller
		/// that has none, and loads XInput when it is not loaded.
		/// </remarks>
		/// <param name="limit">
		/// How long each thing has to finish. Every wait here has a limit: a program stuck waiting would leave real
		/// controllers switched off with nothing saying why.
		/// </param>
		/// <returns>False when something did not let go in time, so nothing may be removed or switched off.</returns>
		public bool ReleaseForDeviceRemoval(TimeSpan limit)
		{
			Suspended = true;
			// Entered only to know the pass under way has finished, and left at once. The loop asks again inside it and
			// starts nothing more, so nothing needs to be held while the rest is let go of.
			if (!System.Threading.Monitor.TryEnter(PassLock, limit))
			{
				Suspended = false;
				return false;
			}
			System.Threading.Monitor.Exit(PassLock);
			// No new plug starts while the loop is suspended. One still running past the limit is waiting for XInput,
			// since only XInput can keep a plug that long, so the person is told XInput is not answering.
			WaitForPlugging(limit);
			if (PlugUnderWay(true))
			{
				Suspended = false;
				NoteReleaseRefused();
				return false;
			}
			// A controller passed force feedback is buzzing under its own power; taking an emulated one
			// away does not stop it, and nothing else will. Stopped once the pass has finished, so no pass sends it again.
			StopPassedForces();
			// Only a display read can hold the library now, and a healthy one lets go in microseconds.
			if (!EnterXInputLock(TimeSpan.FromMilliseconds(XiAnswerMs)))
			{
				Suspended = false;
				NoteReleaseRefused();
				return false;
			}
			try
			{
				if (SharpDX.XInput.Controller.IsLoaded)
					SharpDX.XInput.Controller.FreeLibrary();
			}
			finally
			{
				ExitXInputLock();
			}
			for (uint i = 1; i <= 4; i++)
				DisableFeeding(i);
			// Nothing of ours holds a place now, so no note of one should outlive this.
			XInputPlaces.Forget();
			XInputPlaces.Invalidate();
			VirtualPad.WaitForClosing(limit);
			if (!System.Threading.Monitor.TryEnter(SettingsManager.UserDevices.SyncRoot, limit))
				return false;
			try
			{
				foreach (var ud in SettingsManager.UserDevices.Items)
				{
					var device = ud.Device;
					if (device == null)
						continue;
					ud.Device = null;
					device.Dispose();
				}
			}
			finally
			{
				System.Threading.Monitor.Exit(SettingsManager.UserDevices.SyncRoot);
			}
			if (!SystemXInput.Release(limit))
			{
				NoteReleaseRefused();
				return false;
			}
			_releaseRefused = false;
			return true;
		}

		/// <summary>What the person is told when the controllers could not be let go of because XInput did not answer.</summary>
		public const string XInputNotAnswering =
			"XInput is not answering, so the controllers could not be let go of. Try again in a moment.";

		/// <summary>Whether the last attempt to let go of the controllers gave up, so the log says so once until one works.</summary>
		bool _releaseRefused;

		/// <summary>Tells the window, and the log once per change, that XInput did not answer in time.</summary>
		/// <remarks>
		/// Said through <see cref="StatesRetrieved"/>, the way a display read that does not answer is said, so it
		/// reaches the window's header from whichever worker asked.
		/// </remarks>
		void NoteReleaseRefused()
		{
			if (!_releaseRefused)
			{
				_releaseRefused = true;
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(XInputNotAnswering,
					System.Diagnostics.TraceLevel.Warning);
			}
			var ev = StatesRetrieved;
			if (ev != null)
				ev(this, new DInputEventArgs(new Exception(XInputNotAnswering)));
		}

		/// <summary>Picks the controllers back up after a removal.</summary>
		public void ResumeAfterDeviceRemoval()
		{
			// The games went with their controllers, as when one is taken away: nothing each asked for counts any more,
			// including a rumble a game or the Test sliders asked for just before they went or while they were away. The
			// first pass then tells every device a game drove, and sends any stop that did not get through, and the next
			// read of the places sends no force that letting go stopped.
			for (uint pad = 1; pad <= 4; pad++)
				DropGameForce(pad);
			_passRetry = 0;
			// A driver just repaired, or controllers just removed, are judged on what happens from now on.
			// Written here while the input thread is still suspended, as the lines above are.
			ForgetBusHealth();
			UpdateDevicesEnabled = true;
			Suspended = false;
		}

		/// <summary>The state each pad's controller was sent last.</summary>
		readonly Gamepad[] oldGamepadStates = new Gamepad[4];

		/// <summary>Whether each pad's controller has the state in <see cref="oldGamepadStates"/>.</summary>
		/// <remarks>
		/// False for a new one, so its first state is always sent: what it holds until then is its driver's affair. False as
		/// well when the thread starts again, because Windows drops what a thread that ended had sent and nobody had taken.
		/// </remarks>
		readonly bool[] _isFed = new bool[4];

		/// <summary>Whether the guide button is held, by pad index. Reserved up front: one flag per pad, not one shared by all four.</summary>
		readonly bool[] IsGuideDown = new bool[4];

		/// <summary>Send the combined state to the virtual controller.</summary>
		/// <returns>False when the controller is gone; the caller lets go of it.</returns>
		public bool FeedDevice(uint i)
		{
			var own = (int)i - 1;
			var pad = Pads[own];
			if (!pad.IsAttached)
				return false;
			var n = CombinedXiStates[own].Gamepad;
			// A state is sent only when there is something new to say, which also keeps the driver from
			// being asked a thousand times a second a controller for nothing.
			if (_isFed[own] && AreSame(ref n, ref oldGamepadStates[own]))
				return true;
			var result = pad.Send(ref n);
			_isFed[own] = result == SendResult.Sent;
			// Not taken yet: the next pass sends the state there is then.
			if (result != SendResult.Sent)
				return result == SendResult.Later;
			// Only the input thread sends states, so the guide button each pad tracks needs no lock.
			var isGuidePressed = (n.Buttons & GamepadButtonFlags.Guide) != 0;
			var pressed = GuideChanged(IsGuideDown, i, isGuidePressed);
			if (pressed.HasValue)
			{
				var keys = GuideKeys(SettingsManager.Options.GuideButtonAction);
				if (keys.Length > 0)
				{
					if (pressed.Value)
						JocysCom.ClassLibrary.Processes.KeyboardHelper.SendDown(keys);
					else
						JocysCom.ClassLibrary.Processes.KeyboardHelper.SendUp(keys);
				}
			}
			// Update old state.
			oldGamepadStates[i - 1] = n;
			return true;
		}

		/// <summary>Whether two states are the same.</summary>
		internal static bool AreSame(ref Gamepad a, ref Gamepad b)
		{
			return a.Buttons == b.Buttons
				&& a.LeftThumbX == b.LeftThumbX
				&& a.LeftThumbY == b.LeftThumbY
				&& a.LeftTrigger == b.LeftTrigger
				&& a.RightThumbX == b.RightThumbX
				&& a.RightThumbY == b.RightThumbY
				&& a.RightTrigger == b.RightTrigger;
		}

		/// <summary>Whether the guide button freshly changed for one pad, updating that pad's held flag to match.</summary>
		/// <param name="isGuideDown">Each pad's held state, by pad index; the pad's own entry is written here.</param>
		/// <param name="userIndex">The pad, 1 to 4.</param>
		/// <param name="isGuidePressed">Whether the guide bit is set in this report.</param>
		/// <returns>True when freshly pressed, false when freshly released, null when the pad's held state did not change.</returns>
		public static bool? GuideChanged(bool[] isGuideDown, uint userIndex, bool isGuidePressed)
		{
			var i = userIndex - 1;
			if (isGuidePressed && !isGuideDown[i])
			{
				isGuideDown[i] = true;
				return true;
			}
			if (!isGuidePressed && isGuideDown[i])
			{
				isGuideDown[i] = false;
				return false;
			}
			return null;
		}

		/// <summary>The keys the guide button presses, read from the option's text once per change of it.</summary>
		/// <remarks>
		/// Asked on every press and release, on the input thread. The same text answers the same array, so a press
		/// makes nothing; a changed text is read once.
		/// </remarks>
		/// <param name="text">The option, such as "{7}{LWin}", or null.</param>
		public static Keys[] GuideKeys(string text)
		{
			if (!ReferenceEquals(text, _guideKeysText))
			{
				_guideKeys = ParseGuideKeys(text);
				_guideKeysText = text;
			}
			return _guideKeys;
		}

		static string _guideKeysText;
		static Keys[] _guideKeys = new Keys[0];

		/// <summary>Reads keys written as numbers or names in braces.</summary>
		static Keys[] ParseGuideKeys(string text)
		{
			var list = new List<Keys>();
			if (string.IsNullOrEmpty(text))
				return list.ToArray();
			var matches = rxKeys.Matches(text);
			foreach (Match m in matches)
			{
				var s = m.Groups["key"].Value;
				byte keyCode;
				// Try parse as byte/number first.
				if (byte.TryParse(s, out keyCode))
				{
					list.Add((Keys)keyCode);
					continue;
				}
				// Try parse as "Keys" enum (ignore case).
				Keys keyValue;
				if (System.Enum.TryParse(s, true, out keyValue))
				{
					list.Add(keyValue);
					continue;
				}
			}
			return list.ToArray();
		}

		private static Regex rxKeys = new Regex("{(?<key>[0-9a-zA-Z]+)}");

		/// <summary>The controller each pad owns, so it can be forgotten by name when the pad goes.</summary>
		internal readonly string[] OurHardware = new string[4];

		/// <summary>Notes which controller was made and where it was put.</summary>
		/// <remarks>
		/// The controller itself, not a number read off the end of a device name. Names carry numbers
		/// that belong to nothing in particular - a USB hub above a real controller ends in one, and the
		/// bus numbers its controllers across every program using it while each program numbers its own
		/// from one. Both were mistaken for ours.
		/// </remarks>
		public void RememberOurPlace(uint userIndex, int place, string hardwareId)
		{
			XiPlaceForPad[userIndex - 1] = place;
			OurHardware[userIndex - 1] = hardwareId;
			XInputPlaces.Remember(hardwareId, place);
			XInputPlaces.Invalidate();
		}

		/// <summary>Checks the place noted for each pad against the controller XInput reports there, and corrects a note found wrong.</summary>
		/// <remarks>
		/// A note can be wrong. With a real Xbox One controller on the machine, Controller 2's note said XInput 2 while XInput
		/// reported the Xbox One there and ours in XInput 1: the picture drew the idle Xbox One, and the tab named the wrong
		/// place. XInput reports a product number for each place, and a place reporting another product than ours holds
		/// another controller.
		///
		/// Asked on each read of the place table, which runs after every plug, with the places that read began with. The
		/// caller asks only while nothing has been noted since then, and this returns at once while a plug is under way, since
		/// that plug's note is not written yet. A note moves only when the place it belongs to can be told; otherwise it goes,
		/// and the place reads as not known. A pad whose controller could not be told from the others when it was made is
		/// matched to its controller here the same way, so the Devices page names its place too. Each change is written to
		/// the log once, as it is made.
		/// </remarks>
		/// <param name="taken">Which places XInput reports a controller in.</param>
		/// <param name="identities">Which controller is in each place.</param>
		/// <param name="ourHardware">The hardware of every controller this program made that is on the machine, as <see cref="XInputPlaces.HardwareOf"/> names it.</param>
		internal void CheckOurPlaces(bool[] taken, PlaceIdentity[] identities, ICollection<string> ourHardware)
		{
			if (PlugUnderWay(true))
				return;
			var onBus = new bool[4];
			var versions = new ushort[4];
			for (var i = 0; i < onBus.Length; i++)
			{
				var pad = System.Threading.Volatile.Read(ref Pads[i]);
				onBus[i] = pad != null && pad.IsAttached;
				versions[i] = pad == null ? (ushort)0 : pad.Version;
			}
			var places = (int[])XiPlaceForPad.Clone();
			var hardware = (string[])OurHardware.Clone();
			CheckPlaces(places, hardware, versions, onBus, taken, identities, ourHardware);
			for (var i = 0; i < places.Length; i++)
			{
				var was = XiPlaceForPad[i];
				if (places[i] == was && hardware[i] == OurHardware[i])
					continue;
				if (places[i] != was)
				{
					var found = was < 0 ? "had no place noted"
						: taken[was] ? string.Format("was noted in XInput {0}, which holds a controller with product number {1:X4}", was + 1, identities[was].Product)
						: string.Format("was noted in XInput {0}, which XInput reports empty", was + 1);
					JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(string.Format("Controller {0}'s virtual controller {1}. {2}",
						i + 1, found, places[i] >= 0 ? string.Format("It is in XInput {0}.", places[i] + 1) : "Where it is is not known."),
						System.Diagnostics.TraceLevel.Warning);
				}
				XiPlaceForPad[i] = places[i];
				OurHardware[i] = hardware[i];
				if (places[i] >= 0)
					XInputPlaces.Remember(hardware[i], places[i]);
				else
					XInputPlaces.Forget(hardware[i]);
			}
		}

		/// <summary>Corrects the noted places of the pads against the controller XInput reports in each place.</summary>
		/// <remarks>
		/// A pad whose controller has a version number of its own is in the place that shows the number.
		///
		/// A note pointing at a place XInput reports empty, or one that shows another controller, is wrong, and goes. Then one
		/// pad on the bus without a place, and one place reporting <see cref="VirtualProduct"/> that no pad is
		/// noted in, are each other, but only while every place reporting our product is ours: a real Xbox 360 Controller, or
		/// a virtual one another program made, reports the same number, and could be the one left over. A place whose
		/// controller XInput did not name keeps its note. Last, one controller of ours no pad is matched to, and one pad on the
		/// bus matched to none, are each other.
		/// </remarks>
		/// <param name="places">The place noted for each pad, -1 for none, corrected where it stands.</param>
		/// <param name="hardware">The controller each pad is matched to, null for none, filled in where it stands.</param>
		/// <param name="versions">The version number XInput shows for each pad's controller, 0 for one it has none for.</param>
		/// <param name="onBus">Whether the bus holds each pad's controller.</param>
		/// <param name="taken">Which places XInput reports a controller in.</param>
		/// <param name="identities">Which controller is in each place.</param>
		/// <param name="ourHardware">The hardware of every controller this program made that is on the machine.</param>
		public static void CheckPlaces(int[] places, string[] hardware, ushort[] versions, bool[] onBus, bool[] taken, PlaceIdentity[] identities, ICollection<string> ourHardware)
		{
			for (var i = 0; i < places.Length; i++)
			{
				var place = versions[i] == 0 ? -1 : Array.FindIndex(identities, x => x.Version == versions[i]);
				if (place >= 0)
					places[i] = place;
				else if (places[i] >= 0 && (!taken[places[i]] || !MayBeOurs(identities[places[i]], versions[i])))
					places[i] = -1;
			}
			var ours = Enumerable.Range(0, places.Length).Where(i => onBus[i]).ToArray();
			var alike = ours.Where(i => versions[i] == 0).ToArray();
			var ourKind = Enumerable.Range(0, taken.Length).Where(p => taken[p] && identities[p].Product == VirtualProduct).ToArray();
			var unplaced = alike.Where(i => places[i] < 0).ToArray();
			var spare = ourKind.Where(p => !places.Contains(p)).ToArray();
			if (unplaced.Length == 1 && spare.Length == 1 && ourKind.Length == alike.Length)
				places[unplaced[0]] = spare[0];
			var unmatched = ourHardware.Where(x => !hardware.Contains(x, StringComparer.OrdinalIgnoreCase)).ToArray();
			var unnamed = ours.Where(i => hardware[i] == null).ToArray();
			if (unmatched.Length == 1 && unnamed.Length == 1)
				hardware[unnamed[0]] = unmatched[0];
		}

		/// <summary>Which places Windows reports a controller in, or null when XInput did not answer in <see cref="XiAnswerMs"/>.</summary>
		/// <remarks>For reads outside any wait of their own: the place table's, and the last look after a wait for a change.</remarks>
		public static bool[] OccupiedPlaces()
		{
			return OccupiedPlaces((PlaceIdentity[])null);
		}

		/// <summary>The same, and fills <paramref name="identities"/> with the controller in each place.</summary>
		public static bool[] OccupiedPlaces(PlaceIdentity[] identities)
		{
			// Not asked while the loop is suspended: controllers are being put in order, the library has been let go of, and a
			// read would load it again and open every controller.
			var helper = Global.DHelper;
			if (helper != null && helper.Suspended)
				return null;
			return OccupiedPlaces(TimeSpan.FromMilliseconds(XiAnswerMs), identities);
		}

		/// <summary>The product number XInput reports for a controller ViGEmBus makes, which is an Xbox 360 Controller.</summary>
		/// <remarks>
		/// A real wired Xbox 360 Controller, and a virtual one another program made, report it too. So a place that reports
		/// another number holds none this program made with ViGEmBus, while one that reports this number may or may not. One
		/// made with x360ce’s own driver is known by its version number.
		/// </remarks>
		public const ushort VirtualProduct = 0x028E;

		/// <summary>Whether the controller in a place may be one this program made, or XInput did not say.</summary>
		/// <param name="version">The version number our controller shows, or 0 for one that only shows <see cref="VirtualProduct"/>.</param>
		internal static bool MayBeOurs(PlaceIdentity identity, ushort version)
		{
			return identity.Product == 0 || (version != 0 ? identity.Version == version : identity.Product == VirtualProduct);
		}

		/// <summary>Which places Windows reports a controller in, or null when XInput did not answer within <paramref name="limit"/>.</summary>
		/// <param name="limit">How long XInput has to answer: what is left of the caller's own wait. Less than zero counts as zero.</param>
		/// <remarks>
		/// Asked through <see cref="SystemXInput.ReadPlaces"/>, so nobody waits past the limit. XInput stops answering while
		/// Windows builds a controller, often for longer than a second, so a worker waiting for one to arrive gives XInput
		/// all the time its wait has left, as a direct call into XInput would take. That it did not answer is written to the
		/// log once, and again only after it has answered. Asked by the plug worker, the reorder runner and the place table's
		/// reads, never by the input thread.
		/// </remarks>
		public static bool[] OccupiedPlaces(TimeSpan limit)
		{
			return OccupiedPlaces(limit, null);
		}

		/// <summary>The same, and fills <paramref name="identities"/> with the controller in each place.</summary>
		public static bool[] OccupiedPlaces(TimeSpan limit, PlaceIdentity[] identities)
		{
			var places = new bool[4];
			if (SystemXInput.ReadPlaces(places, identities, limit > TimeSpan.Zero ? limit : TimeSpan.Zero))
			{
				_placesNotAnswering = false;
				return places;
			}
			if (!_placesNotAnswering)
			{
				_placesNotAnswering = true;
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(PlacesNotAnswering,
					System.Diagnostics.TraceLevel.Warning);
			}
			return null;
		}

		/// <summary>What the log says when XInput does not say which places are taken.</summary>
		public const string PlacesNotAnswering =
			"XInput is not answering, so which places are taken is not known. Controllers are made once it answers.";

		/// <summary>Whether XInput last did not say which places are taken, so the log says so once until it answers.</summary>
		static volatile bool _placesNotAnswering;

		/// <summary>How long a plug waits for XInput: for the places before it asks the bus, and for the new controller's place after.</summary>
		/// <remarks>Five seconds; see <see cref="WaitForPlace"/>. The plug runs on a worker, so the input thread never waits for it.</remarks>
		static readonly TimeSpan PlugWindow = TimeSpan.FromSeconds(5);

		/// <summary>Waits for a place to fill, and says which one did.</summary>
		/// <remarks>
		/// Windows builds the controller after the bus accepts it, so the place does not appear at
		/// once. Two seconds was the longest seen on a machine with a real controller already
		/// holding a place; five is given, and -1 answers a place that never arrives.
		///
		/// Which one filled, rather than whether the wanted one did. Windows does not hand out the
		/// place that was asked for, nor even the lowest free one: measured on a machine with a real
		/// controller in the first place and the second one free, a controller made for the second
		/// was given the third. Asking only whether it went where it was wanted threw away the one
		/// thing nothing else can supply - where it actually went.
		///
		/// Each read is given what is left of the five seconds. XInput stops answering while Windows builds the controller,
		/// and an answer that comes back between two reads is not used: the next read asks XInput again. Reads given a
		/// second each can therefore miss, one after another, a place that has arrived.
		///
		/// Only a place whose controller may be ours counts. XInput can show a real controller late, in the same few seconds,
		/// and that place filling is not where ours went. A controller with a version number of its own is where XInput shows
		/// the number, whatever else arrives or goes meanwhile.
		/// </remarks>
		/// <param name="version">The version number XInput shows for the controller, or 0 when it has none of its own.</param>
		/// <param name="answered">Whether XInput answered any read in the wait, so a place that never came is told from one nobody could see.</param>
		internal static int WaitForPlace(bool[] before, ushort version, out bool answered)
		{
			answered = false;
			var identities = new PlaceIdentity[4];
			var until = DateTime.UtcNow + PlugWindow;
			while (DateTime.UtcNow < until)
			{
				// A read XInput does not answer is waited out like a place not yet given, until the time is up.
				var now = OccupiedPlaces(until - DateTime.UtcNow, identities);
				if (now != null)
				{
					answered = true;
					for (var i = 0; i < 4; i++)
						if (now[i] && (version != 0 ? identities[i].Version == version : !before[i] && MayBeOurs(identities[i], 0)))
							return i;
				}
				System.Threading.Thread.Sleep(50);
			}
			return -1;
		}

		/// <summary>How long Windows is given to empty a place this program's own controller has just left.</summary>
		const int LeavingMs = 500;

		/// <summary>Makes a pad's virtual controller, and keeps it only when it arrives in its own place. Takes seconds, so a worker runs it.</summary>
		/// <param name="misplacedWith">The places taken, one bit each, when this controller was last put somewhere else or given no place, or -1. While they are the same, nothing is made.</param>
		public VirtualError EnableFeeding(uint userIndex, int misplacedWith = -1)
		{
			if (userIndex < 1 || userIndex > 4)
				return VirtualError.Index;
			var own = (int)userIndex - 1;
			var driver = VirtualDrivers.For(_choices[own]);
			if (driver == null)
				return VirtualError.Missing;
			// Read before the places, so a change while they are read is not missed.
			var change = XInputPlaces.Generation;
			// One of this program's own that was let go of a moment ago can still stand in the place.
			VirtualPad.WaitForClosing(PlugWindow);
			// XInput is silent for seconds while Windows builds a controller that has just arrived, so this look is given
			// the plug window, as the wait for the new controller's place is.
			var before = OccupiedPlaces(PlugWindow);
			if (before != null && before[own])
			{
				System.Threading.Thread.Sleep(LeavingMs);
				before = OccupiedPlaces(PlugWindow);
			}
			// Not known while XInput does not answer. Nothing is made, and the next gated attempt asks again. It says nothing
			// about the places, so a hold stays for that attempt.
			if (before == null)
				return VirtualError.NotAnswering;
			// The places as they were before anything was made, which a pad held back waits to see change.
			var mask = PlacesMask(before);
			// Put somewhere else or given no place last time: held back until a controller has come or gone.
			if (misplacedWith >= 0)
			{
				if (mask == misplacedWith)
				{
					// Said as it was when the controller was taken away, and not counted as a plug the driver failed.
					_heldBack[own] = true;
					_heldAtChange[own] = change;
					return _heldAs[own];
				}
				// A controller has come or gone since: the hold is over, and whatever this attempt comes to says why.
				_misplacedWith[own] = -1;
			}
			// Controller N is XInput N and nothing else. Made while its place was taken, it landed in the
			// next tab's place and pushed that one along too, so one real controller in the way broke
			// every tab instead of one. It waits for its own place instead, and asking again is a look at
			// the four places, answered before the device tree is read, not a controller made and taken away.
			if (before[own])
			{
				_heldAtChange[own] = change;
				return VirtualError.PlaceTaken;
			}
			// The places as this plug fills them, so a temporary controller's place is not taken for this one's.
			var placed = (bool[])before.Clone();
			var fillers = new List<IVirtualPad>();
			var fillerPlaces = new List<int>();
			var fillersMade = System.Diagnostics.Stopwatch.StartNew();
			IVirtualPad pad = null;
			try
			{
				VirtualError error;
				// Windows gives a new controller the lowest free place, so with a place below its own free this one would
				// land there. Each such place is held first by a temporary controller, lowest first, and once this one has
				// arrived they go; the places stay as they are. A temporary one put in this one's own place or above it
				// means Windows is not giving out the lowest free place, and this one could not reach its own either.
				while (FirstFreeBelow(placed, own) >= 0)
				{
					var filler = Plug(driver, 0, own, out error);
					if (filler == null)
						return error;
					fillers.Add(filler);
					bool fillerAnswered;
					var filled = WaitForPlace(placed, filler.Version, out fillerAnswered);
					if (filled >= 0)
						fillerPlaces.Add(filled);
					if (filled < 0 || filled >= own)
					{
						var fillerHeldAs = !fillerAnswered ? VirtualError.NotAnswering : filled < 0 ? VirtualError.PlaceNotGiven : VirtualError.PlaceWrong;
						return HoldBack(own, mask, filled, fillerHeldAs);
					}
					placed[filled] = true;
				}
				// Which controllers are there before we ask for one. The one that is there afterwards and
				// was not before is ours, which is the only way of knowing that does not rest on reading a
				// number off a name and hoping it means what it looks like.
				var padsBefore = XInputPlaces.VirtualHardwareNow();
				pad = Plug(driver, (int)userIndex, own, out error);
				if (pad == null)
					return error;
				// Where it went, rather than where it was asked to go. The driver says yes when it accepts a
				// controller, which is not the same as Windows having given it the place we need.
				bool answered;
				var place = WaitForPlace(placed, pad.Version, out answered);
				// Kept only in its own place. Windows cannot be asked for one, and anywhere else it holds
				// another tab's place. The places it saw are kept, so it is not tried again until they change.
				if (place != own)
				{
					// XInput said nothing for the whole wait, so where it went is not known and the driver is not to blame: said as
					// XInput not answering. Held back all the same: made again at once, it would be made and taken away for as
					// long as Windows keeps XInput silent over each new controller. Each held attempt says what this one found.
					var heldAs = !answered ? VirtualError.NotAnswering : place < 0 ? VirtualError.PlaceNotGiven : VirtualError.PlaceWrong;
					return HoldBack(own, mask, place, heldAs);
				}
				// The temporary controllers have done their work, and go before anything slower.
				TakeAwayFillers(userIndex, fillers, fillerPlaces, fillersMade);
				// Written down now, while it is certain. Nothing reports where a controller was put,
				// so the only moment the answer exists is the moment it arrives.
				var appeared = XInputPlaces.VirtualHardwareNow();
				appeared.ExceptWith(padsBefore);
				// Exactly one should have appeared. None means Windows has not finished building it yet, and
				// more than one means somebody else made theirs in the same moment - neither can be claimed.
				RememberOurPlace(userIndex, place, appeared.Count == 1 ? appeared.First() : null);
				_misplacedWith[own] = -1;
				// The input thread's from here on.
				System.Threading.Volatile.Write(ref Pads[own], pad);
				pad = null;
				return VirtualError.None;
			}
			finally
			{
				TakeAwayFillers(userIndex, fillers, fillerPlaces, fillersMade);
				if (pad != null)
					pad.Dispose();
			}
		}

		/// <summary>Asks a driver for a controller, and keeps its answer when it makes none.</summary>
		/// <param name="number">The pad the controller is for, 1 to 4, or 0 for a temporary one.</param>
		/// <param name="own">The pad that is being plugged in, 0 to 3.</param>
		IVirtualPad Plug(IVirtualDriver driver, int number, int own, out VirtualError error)
		{
			string answer;
			var pad = driver.Plug(number, out error, out answer);
			if (pad == null && NoteAnswer(own, answer, PlugFailures[own] == 0))
				JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(string.Format(
					"Controller {0}: {1} made no virtual controller: {2}.", own + 1, driver.Name, answer), System.Diagnostics.TraceLevel.Warning);
			return pad;
		}

		/// <summary>The lowest free place below a pad's own, or -1 when every place below it is taken.</summary>
		/// <remarks>
		/// Windows gives a new controller the lowest free place, so this is where a controller made now lands, and the place
		/// a temporary controller must hold first for the pad's own to arrive in its own place. With none, the pad needs none.
		/// </remarks>
		/// <param name="taken">Which places XInput reports a controller in.</param>
		/// <param name="own">The pad's own place, 0 to 3.</param>
		public static int FirstFreeBelow(bool[] taken, int own)
		{
			for (var place = 0; place < own && place < taken.Length; place++)
				if (!taken[place])
					return place;
			return -1;
		}

		/// <summary>The places below a pad's own that a temporary controller holds while the pad's controller arrives, lowest first.</summary>
		/// <param name="taken">Which places XInput reports a controller in.</param>
		/// <param name="own">The pad's own place, 0 to 3.</param>
		public static int[] PlacesToHold(bool[] taken, int own)
		{
			var held = (bool[])taken.Clone();
			var places = new List<int>();
			for (var place = FirstFreeBelow(held, own); place >= 0; place = FirstFreeBelow(held, own))
			{
				places.Add(place);
				held[place] = true;
			}
			return places.ToArray();
		}

		/// <summary>Holds a pad back until the places change, saying what this plug found.</summary>
		/// <param name="own">The pad, 0 to 3.</param>
		/// <param name="mask">The places taken when the plug began, one bit each.</param>
		/// <param name="place">Where Windows put the controller this plug made last, or -1 for nowhere.</param>
		/// <param name="heldAs">What the plug came to: PlaceWrong, PlaceNotGiven or NotAnswering.</param>
		VirtualError HoldBack(int own, int mask, int place, VirtualError heldAs)
		{
			_misplacedWith[own] = mask;
			MisplacedIn[own] = place;
			_heldAs[own] = heldAs;
			return heldAs;
		}

		/// <summary>Takes away the temporary controllers a plug made, and says once, in the log and a running recording, which places they held and for how long.</summary>
		/// <param name="userIndex">The pad they were made for, 1 to 4.</param>
		/// <param name="fillers">The plug's temporary controllers, emptied here.</param>
		/// <param name="places">Where Windows put each one that was seen, counting from zero; emptied here.</param>
		/// <param name="made">Started as the first was asked for.</param>
		/// <remarks>Runs on the plug worker. A game running meanwhile sees a controller come and go in each of those places.</remarks>
		void TakeAwayFillers(uint userIndex, List<IVirtualPad> fillers, List<int> places, System.Diagnostics.Stopwatch made)
		{
			if (fillers.Count == 0)
				return;
			foreach (var filler in fillers)
				filler.Dispose();
			var text = string.Format("Controller {0}: {1} temporary controller{2} held {3} for {4} ms, for its virtual "
				+ "controller to arrive in XInput {0}, and {5} taken away.", userIndex, fillers.Count, fillers.Count == 1 ? "" : "s",
				places.Count == 0 ? "no place" : "XInput " + string.Join(" and ", places.Select(x => (x + 1).ToString()).ToArray()),
				made.ElapsedMilliseconds, fillers.Count == 1 ? "was" : "were");
			fillers.Clear();
			places.Clear();
			JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteLog(text, System.Diagnostics.TraceLevel.Info);
			var recording = Recording;
			if (recording != null)
				recording.Note(text);
		}

		/// <summary>Plugs this pad's controller in while controllers are put in order, without asking XInput where it went.</summary>
		/// <remarks><see cref="XInputReorderRunner"/> does that, and nothing is kept about it here.</remarks>
		public VirtualError PlugForOrder(uint userIndex)
		{
			if (userIndex < 1 || userIndex > 4)
				return VirtualError.Index;
			var own = (int)userIndex - 1;
			_choices[own] = SettingsManager.Options.GetVirtualDriver(own);
			var driver = VirtualDrivers.For(_choices[own]);
			if (driver == null)
				return VirtualError.Missing;
			VirtualError error;
			Pads[own] = Plug(driver, (int)userIndex, own, out error);
			return error;
		}

		/// <summary>Takes a pad's virtual controller away, if it has one, and everything noted about it.</summary>
		/// <remarks>
		/// Runs on the input thread, or while it is suspended. Waits for nothing: the controller goes a moment later, see
		/// <see cref="VirtualPad.WaitForClosing"/>.
		/// </remarks>
		public void DisableFeeding(uint userIndex)
		{
			var own = userIndex - 1;
			var pad = Pads[own];
			if (pad == null)
				return;
			System.Threading.Volatile.Write(ref Pads[own], null);
			pad.Dispose();
			_isFed[own] = false;
			// The place it held is nobody's now. Left behind, it would go on being counted against
			// this program, and whatever takes the place next would be named as ours.
			XiPlaceForPad[own] = -1;
			// And forget where it was. The note was kept for the life of the program, so a controller taken
			// away went on claiming its place; the next one given that place claimed it as well, and two
			// controllers holding one place is not a thing that can be true. Everything after it followed:
			// the place a real controller held could no longer be worked out, because one more place was
			// spoken for than there were controllers to hold them.
			XInputPlaces.Forget(OurHardware[own]);
			OurHardware[own] = null;
			XInputPlaces.Invalidate();
			// Its game is gone with it.
			DropGameForce(userIndex);
		}

	}
}
