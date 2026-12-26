using JocysCom.ClassLibrary.IO;
using SharpDX;
using SharpDX.DirectInput;
using SharpDX.XInput;
using System;
using System.Linq;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.App.DInput
{
	public partial class DInputHelper
	{

		/// <summary>Device results which mean a state change rather than a fault.</summary>
		/// <remarks>
		/// Raw HRESULTs, because SharpDX does not name the Win32 device errors. Measured from
		/// support reports: these five accounted for most of the mail sent by this handler.
		/// </remarks>
		static readonly int[] BenignDeviceResults = new int[]
		{
			unchecked((int)0x800700AA), // DIERR_ACQUIRED, device already acquired
			unchecked((int)0x8007048F), // ERROR_DEVICE_NOT_CONNECTED
			unchecked((int)0x80070016), // ERROR_BAD_UNIT, device does not recognise the command
			unchecked((int)0x80040203), // DIERR_NOTDOWNLOADED, effect not on the device
			unchecked((int)0x80070005), // E_ACCESSDENIED, another application holds the device
			unchecked((int)0x80004001), // E_NOTIMPL, the device does not implement the effect it was asked for
			unchecked((int)0x80070057), // E_INVALIDARG, the device refuses the effect's settings; ForceFeedbackState does not ask again
			unchecked((int)0x80004005), // E_FAIL, the driver's answer while a device is going away or resetting; a read that gets it acquires the device again on the next poll
			unchecked((int)0x800703E3), // ERROR_OPERATION_ABORTED, Windows cancelled the device's I/O as it went away or reset
		};

		/// <summary>Whether a device call's failure is a device condition, handled by the next poll, rather than a fault to report.</summary>
		public static bool IsBenignDeviceResult(SharpDX.Result result)
		{
			return IsDeviceHoldLost(result) || BenignDeviceResults.Contains(result.Code);
		}

		/// <summary>Whether a device call failed because the device is no longer held, so it has to be held again.</summary>
		/// <remarks>
		/// DIERR_NOTEXCLUSIVEACQUIRED (0x80040205) is the exclusive hold lost to another program; it is taken again on the
		/// next poll. Each is a device condition as well (<see cref="IsBenignDeviceResult"/>). A force failure with any
		/// other error leaves the hold as it is; a failed read lets go of it whatever the error.
		/// </remarks>
		public static bool IsDeviceHoldLost(SharpDX.Result result)
		{
			return result == SharpDX.DirectInput.ResultCode.InputLost
				|| result == SharpDX.DirectInput.ResultCode.NotAcquired
				|| result == SharpDX.DirectInput.ResultCode.Unplugged
				|| result == SharpDX.DirectInput.ResultCode.NotExclusiveAcquired;
		}

		/// <summary>Why the engine let go of a device it held, as a recording says it.</summary>
		public enum LetGoReason
		{
			/// <summary>No reason noted.</summary>
			None = 0,
			/// <summary>Its own centering is to change, which DirectInput takes only while the device is let go of.</summary>
			Centering = 1,
			/// <summary>Force feedback and the centering spring were switched off, so a wheel takes its own centering back.</summary>
			ForceOff = 2,
			/// <summary>A force call found the device no longer held.</summary>
			ForceHoldLost = 3,
			/// <summary>A read of the device failed.</summary>
			ReadFailed = 4,
		}

		/// <summary>Notes why the engine lets go of a device, and the error that made it, for a recording to say. Two field writes.</summary>
		static void NoteLetGo(UserDevice ud, LetGoReason reason, int error)
		{
			ud.LetGoReason = (int)reason;
			ud.LetGoError = error;
		}

		/// <summary>Takes and gives up the hold on devices, off the engine thread. Replaced by a new one when a driver stops answering.</summary>
		internal HoldWorker Hold = new HoldWorker();

		/// <summary>Whether a device is with the hold worker, and so is not asked anything this pass. Names a driver that stops answering, and lets the others go on.</summary>
		/// <remarks>One field read for a device that is not out.</remarks>
		bool IsWithHoldWorker(UserDevice ud)
		{
			bool stuck;
			var isOut = HoldWorker.IsOut(ud, Environment.TickCount, out stuck);
			if (stuck)
				Hold = Hold.Replace();
			return isOut;
		}

		/// <summary>How long a device that failed to read twice in a row rests before it is tried again, in milliseconds.</summary>
		/// <remarks>
		/// A device mid-reset is back on the next poll, so one failure is tried again at once. One that keeps
		/// failing (held by another program, or a driver that answers E_FAIL to every acquire) would otherwise
		/// be asked on every poll, up to a thousand times a second, each time through an exception and three
		/// native calls. Resting it keeps that to twice a second.
		/// </remarks>
		public const int DeviceReadRetryMs = 500;

		/// <summary>Whether a device is resting at <paramref name="now"/> after failing to read twice in a row.</summary>
		/// <param name="ud">The device.</param>
		/// <param name="now">The <see cref="Environment.TickCount"/> of this poll.</param>
		public static bool IsDeviceReadResting(UserDevice ud, int now)
		{
			return ud.DiReadFailures > 1 && IsWaiting(ud.DiReadRetryAt, now, DeviceReadRetryMs);
		}

		/// <summary>Counts a failed read of a device and sets when it may be tried again.</summary>
		/// <param name="ud">The device.</param>
		/// <param name="now">The <see cref="Environment.TickCount"/> of this poll.</param>
		/// <param name="benign">Whether the failure is a device condition rather than a fault (<see cref="IsBenignDeviceResult"/>).</param>
		/// <returns>True for the first fault of a run that is not a device condition, the one worth reporting.</returns>
		public static bool CountDeviceReadFailure(UserDevice ud, int now, bool benign)
		{
			ud.DiReadRetryAt = unchecked(now + DeviceReadRetryMs);
			ud.DiReadFailures++;
			if (benign || ud.DiReadFaultReported)
				return false;
			ud.DiReadFaultReported = true;
			return true;
		}

		/// <summary>How long a device's force feedback that failed twice in a row rests before it is sent again, in milliseconds.</summary>
		/// <remarks>
		/// A device that lost its hold for a moment is held again on the next poll and takes its force there, so one
		/// failure is sent again at once. A force that keeps failing with anything but a refusal, such as a device with
		/// no room for another effect, would otherwise be sent again on every poll, up to a thousand times a second, each
		/// time through an exception. Resting the force alone keeps that to twice a second, and the device is still read
		/// on every poll.
		/// </remarks>
		public const int ForceRetryMs = 500;

		/// <summary>Whether a device's force feedback is resting at <paramref name="now"/> after failing twice in a row.</summary>
		/// <param name="ud">The device.</param>
		/// <param name="now">The <see cref="Environment.TickCount"/> of this poll.</param>
		public static bool IsForceResting(UserDevice ud, int now)
		{
			return ud.ForceFailures > 1 && IsWaiting(ud.ForceRetryAt, now, ForceRetryMs);
		}

		/// <summary>Counts a failure of a device's force feedback and sets when it may be sent again.</summary>
		/// <remarks>Counted apart from the device's reads, which a force failure never rests.</remarks>
		/// <param name="ud">The device.</param>
		/// <param name="now">The <see cref="Environment.TickCount"/> of this poll.</param>
		/// <param name="error">The failure's error code, which the Issues tab names.</param>
		/// <param name="benign">Whether the failure is a device condition rather than a fault (<see cref="IsBenignDeviceResult"/>).</param>
		/// <returns>True for the first fault of a run that is not a device condition, the one worth reporting.</returns>
		public static bool CountForceFailure(UserDevice ud, int now, int error, bool benign)
		{
			ud.ForceRetryAt = unchecked(now + ForceRetryMs);
			ud.ForceFailures++;
			if (benign || ud.ForceFault != 0)
				return false;
			ud.ForceFault = error;
			return true;
		}


		/// <param name="routing">Which rows each controller reads and where each device's force comes from, for this pass.</param>
		internal void UpdateDiStates(DirectInput manager, UserGame game, IntPtr window, DeviceRouting routing)
		{
			// The devices on the game's ticked rows, found when the routing was built. Found here, the settings and
			// devices lists would be copied on every pass, under the lock the interface holds while it draws a change.
			var userDevices = routing.MappedDevices;
			var standsIn = routing.MappedStandsIn;
			// A recording that runs times each device call below, by the name its error reports give it.
			var recording = Recording;
			// Acquire copy of feedbacks for processing.
			var feedbacks = CopyAndClearFeedbacks();
			// Kept per pad, so a device whose force comes from several tabs is driven by what each asked for last.
			var arrived = KeepForces(feedbacks, _lastLargeMotor, _lastSmallMotor) | _forcesDropped;
			_forcesDropped = 0;
			// A new routing can take a tab from a device's force sources, and nothing that tab's game says
			// reaches the device after that. So every pad counts as new once, and every device is told.
			// A device it no longer reads at all is let go of, once, as it is taken in.
			if (TakeRouting(routing))
				arrived |= 0xF;
			// On to a real controller as well, where a tab asks for it. An Xbox controller offers its motors
			// through XInput and nowhere else, so the force feedback driven below cannot reach one.
			PassForcesThrough(routing, arrived);

			// Allow if not testing or testing with option enabled. Read once for the pass.
			var o = SettingsManager.Options;
			var allow = !o.TestEnabled || o.TestGetDInputStates;
			// The conversion that follows uses these, from this one read.
			_wheelSoftLock = o.WheelSoftLockEnabled;
			_wheelLeadMs = o.WheelSteeringLeadMs;
			var anyWheelSpringActive = false;
			var anyTelemetryConsumerActive = false;
			var telemetryPolled = false;
			var passTelemetry = WheelTelemetrySample.Inactive;
			var passRawTelemetry = x360ce.Plugins.WheelTelemetry.Neutral;
			// While the hub reads keyboards and mice, DirectInput's Keyboard and Mouse are the hub's totals and are not held.
			var hubKeyMouse = UpdateKeyMouse(routing, o, window);
			for (int i = 0; i < userDevices.Length; i++)
			{
				// Update direct input form and return actions (pressed Buttons/DPads, turned Axis/Sliders).
				var ud = userDevices[i];
				// Only connected devices are read; one that is not keeps what it showed last.
				// Note: manager.IsDeviceAttached() use a lot of CPU resources.
				if (!ud.IsOnline)
					continue;
				// A Raw Input device's DirectInput twin is read only while it stands in for that device, which Raw Input
				// cannot see (DeviceRouting.RowStandIns). The Raw Input device comes first in the list, so the pass that
				// finds it missing reads its twin too.
				var raw = standsIn[i];
				if (raw != null && raw.IsOnline && !raw.RawInputMissing)
					continue;
				if (hubKeyMouse && IsSystemKeyMouse(ud))
				{
					ReadSystemKeyMouseState(ud, o.ReadEveryChange);
					continue;
				}
				// A Raw Input device is copied from the hub, which has its newest state ready. It has no DirectInput device
				// to hold or poll, so none of what follows applies to it, and the test option that stops DirectInput reads
				// does not stop it. Raw Input sends nothing back: its force goes to its DirectInput twin, which the routing
				// adds to the devices read here (DeviceRouting.MappedDevices).
				if (ud.InputSourceType == (int)InputSourceType.RawInput)
				{
					ReadRawInputState(ud, o.ReadEveryChange);
					continue;
				}
				// A plugin device is asked for its state by its plugin, given its force and/or telemetry when it takes them,
				// and has nothing else to hold or poll.
				if (ud.InputSourceType == (int)InputSourceType.Plugin)
				{
					ReadPluginState(ud, routing, o, ref telemetryPolled, ref passTelemetry, ref passRawTelemetry, ref anyTelemetryConsumerActive);
					continue;
				}
				JoystickState state = null;
				DirectInputChanges kept = null;
				if (allow)
				{
					var directInput = ud.Device;
					var device = directInput == null ? null : directInput.Joystick;
					// A device resting after failing twice in a row is not asked this poll. It reads as a
					// failed read does: no state.
					if (device != null && !IsWithHoldWorker(ud) && !IsDeviceReadResting(ud, Environment.TickCount))
					{
						// The call being made when a device call fails, sent with the report. Set from
						// literals, so a poll that fails nothing builds no text for a report it never sends.
						var step = "";
						try
						{
							// Flags are tested by bit rather than with HasFlag, which boxes both values on every call.
							var isVirtual = (game.EmulationType & (int)EmulationType.Virtual) != 0;
							// Read when the device was opened. Asking the device again is a native call that
							// builds a new answer on every poll.
							var hasForceFeedback = (ud.CapFlags & (int)DeviceFlags.ForceFeedback) != 0;
							// A pad this program rumbles by reports on its HID interface: a DragonRise gamepad's
							// driver declares no force feedback, so no effect built on the device can reach its
							// motors, and the reports of its own protocol can. Two identifier compares and a
							// path check.
							var vendorRumble = !hasForceFeedback && DragonRiseRumble.Supports(ud);
							// Where this device's force comes from, in the current game. Looked up only for a
							// device that can produce force at all, in the routing handed to this pass: a
							// dictionary read that takes no lock and copies nothing.
							DeviceForce route = null;
							PadSetting ps = null;
							var mapped = false;
							// Force feedback this program drives itself. Windows will not let an effect
							// be built or driven on a device that is not held exclusively, and says so by
							// throwing, so a device being forced from here has to be held that way.
							// Forces already running are stopped before the hold is given up, which is
							// why a device that still has force state keeps it. A pad rumbled by its own
							// reports is none of this: its reports go through the interface DirectInput
							// does not hold, so it is left non-exclusive for other programs to read.
							var forcingFromHere = false;
							// Held again this poll. A device let go of, after a failed read, a rest or being opened
							// again, has missed whatever it was told meanwhile, a new routing among it, so it is told
							// its force once more.
							var held = false;
							if (hasForceFeedback || vendorRumble)
							{
								mapped = routing.TryGetForce(ud.InstanceGuid, out route);
								ps = mapped ? route.PadSetting : null;
								// Forced when a tab's Force feedback enabled switch is on, or the centering spring is ticked, as the
								// routing was built.
								forcingFromHere = mapped && route.Drives;
							}
							// Exclusive mode required only if force feedback is available and device is virtual there are no info about effects.
							// Virtual emulation holds only a device on a switched-on tab: one whose tabs are all switched
							// off is read for its tabs' own pages, and left for other programs to use.
							var exclusiveRequired = hasForceFeedback
								&& ((isVirtual && mapped) || forcingFromHere || ud.FFState != null || ud.DeviceEffects == null);
							// Holding a wheel this way turns its own centering off. It is kept on unless this program's spring
							// holds the centre, so the wheel's own centering, or the wheel maker's software, stays in charge
							// whenever ours is off. A device held with the other setting is asked to change it while it stays held, and
							// held again only when its driver refuses a change that turns it off.
							var autoCenter = AutoCenterFor(ud.CapType, ud.DiActuatorCount, mapped && route.Spring);
							// A hold change the worker finished is taken in here, on this thread: its failure is thrown again for the catch below, as the
							// call's own would have been, and a result for a device opened again since is dropped. A device is read the pass its hold ends.
							if (ud.HoldState == HoldWorker.Done)
							{
								var holdKind = ud.HoldKind;
								var holdOn = ReferenceEquals(ud.HoldDevice, directInput);
								step = ud.HoldStep;
								HoldWorker.Take(ud);
								if (holdOn && holdKind == HoldWorker.LiveAutoCenter)
								{
									// The device stays held. A driver that refused a change that turns the centring off is asked no more: the device is held again.
									if (TakeLiveAutoCenter(ud, ud.HoldAutoCenter.Value))
									{
										NoteLetGo(ud, LetGoReason.Centering, 0);
										ud.IsExclusiveMode = null;
									}
								}
								else if (holdOn && holdKind == HoldWorker.Exclusive)
								{
									ud.IsExclusiveMode = true;
									// Acquired: the running totals of axes that report movement may start anywhere.
									ud.DiRelativeRestart = true;
									held = true;
									// The device forgot what was playing; its effects start again on the next force update.
									ud.ForceResumeDue = true;
								}
								else if (holdOn)
								{
									ud.IsExclusiveMode = false;
									ud.DiRelativeRestart = true;
								}
							}
							// Its own centering is to change on a device that is held: asked of the driver on the worker, with the device still held.
							// One the driver refused is not asked again until the device is let go of.
							if (exclusiveRequired && ud.IsExclusiveMode == true && autoCenter.HasValue && ud.AutoCenter != autoCenter.Value && ud.AutoCenterPending != autoCenter)
							{
								Hold.Post(ud, HoldWorker.LiveAutoCenter, autoCenter, window, recording);
								goto handedToWorker;
							}
							// Exclusive mode required and the mode unknown or not exclusive: the hold is queued, and the device is read from the pass its hold ends.
							if (exclusiveRequired && (!ud.IsExclusiveMode.HasValue || !ud.IsExclusiveMode.Value))
							{
								Hold.Post(ud, HoldWorker.Exclusive, autoCenter, window, recording);
								goto handedToWorker;
							}
							// Must be non exclusive and the mode unknown or exclusive: held again so that xinput.dll can control force feedback.
							if (!exclusiveRequired && (!ud.IsExclusiveMode.HasValue || ud.IsExclusiveMode.Value))
							{
								Hold.Post(ud, HoldWorker.NonExclusive, null, window, recording);
								goto handedToWorker;
							}
							step = Calling(recording, ud, "device.GetCurrentState()");
							// Polling - Retrieves data from polled objects on a DirectInput device.
							// Some devices require pooling (For example original "Xbox Controller S" with XBCD drivers).
							// If the device does not require polling, calling this method has no effect.
							// If a device that requires polling is not polled periodically, no new data is received from the device.
							// Calling this method causes DirectInput to update the device state, generate input
							// events (if buffered data is enabled), and set notification events (if notification is enabled).
							device.Poll();
							// Get device state.
							// Into the device's reserved state, so a poll makes no new one. Named the poll's state only
							// once read, so a read that fails leaves no state, and one from two polls ago is not shown as new.
							var reading = NextJoState(ud);
							device.GetCurrentState(ref reading);
							state = reading;
							step = Calling(recording, ud, "GetDeviceData");
							if (o.ReadEveryChange && directInput.ReadChanges())
								kept = directInput.Changes;
							// Fill device objects.
							if (ud.DeviceObjects == null)
							{
								step = Calling(recording, ud, "AppHelper.GetDeviceObjects(device)");
								FillDeviceObjects(ud, device);
							}
							// Reading the effects lets go of the XInput library for a moment, which happens only while no
							// display read holds it. Otherwise they are read on a later poll.
							if (ud.DeviceEffects == null && TryEnterXInputLockWhenFree())
							{
								try
								{
									step = Calling(recording, ud, "AppHelper.GetDeviceEffects(device)");
									ud.DeviceEffects = AppHelper.GetDeviceEffects(device);
									// The Direct Input tab draws the objects and effects once, when told the device
									// changed. Told nothing, it kept what it drew before they were read: a device
									// list read on a worker finishes after the tab has first drawn, so the lists
									// stayed empty.
									ud.DeviceChanged = true;
								}
								finally
								{
									ExitXInputLock();
								}
							}
							// Read, and its objects and effects listed when due, so a run of failures is over. A device
							// whose objects or effects cannot be listed fails as a read does, and rests.
							ud.DiReadFailures = 0;
							// If device support force feedback, or this program rumbles it by its own reports, then...
							// Not while its force rests after failing twice in a
							// row: two field reads and a compare, and nothing asked of the device.
							if ((hasForceFeedback || vendorRumble) && !IsForceResting(ud, Environment.TickCount))
							{
								// A try of its own, after the read: a failure here costs the device neither this poll's
								// state nor, unless the hold was lost, its hold, and is sent again when due rather than
								// on every poll.
								try
								{
									// If device is mapped to controller then...
									if (mapped)
									{
										// If force is enabled, on one tab or several, or the centering spring is ticked then...
										// The settings are then stored, so ps is set.
										if (route.Drives)
										{
											// The force of every tab the device's force comes from: the strongest of each
											// motor, a tab whose game said nothing new this pass counting with what it asked
											// for last. No tab for a spring alone, so its motors are at nought. The effects
											// are always made with the same settings, ps. A force that failed is sent again
											// once it is due, as to a device held again.
											byte large, small;
											var forceArrived = MergeForces(route.ForcePads, arrived, _lastLargeMotor, _lastSmallMotor, out large, out small);
											// A pad rumbled by its own reports takes the force straight: no effects are made
											// on it and nothing is asked of its driver, so it is not held exclusively
											// either. The strengths and the swap the settings ask are applied here and the
											// force handed to the worker as one number, so the pass makes nothing and
											// waits for nothing, and the worker sends no report more often than the pad
											// takes one.
											if (vendorRumble)
											{
												var rumble = ud.RumbleState;
												if (rumble == null)
													ud.RumbleState = rumble = new DragonRiseRumble(ud);
												byte strong, weak;
												DragonRiseRumble.Shape(large, small, route.LargeScale, route.SmallScale, route.SwapMotors, out strong, out weak);
												if (rumble.Drive(strong, weak) && recording != null)
													recording.Force(ud, large, small);
											}
											else
											{
												if (ud.FFState == null)
													ud.FFState = new Engine.ForceFeedbackState();
												// While live telemetry drives the centering spring, the game's rumble can be quieter
												// for a moment while the gear changes, or left out for the telemetry's own feel.
												var rumbleTelemetry = WheelTelemetrySample.Inactive;
												var rumbleNowMs = 0L;
												var ignoreGame = false;
												var gearChangePercent = 100;
												if (o.WheelTelemetryEnabled && ps.ForceSpringEnable == "1")
												{
													if (!telemetryPolled)
													{
														telemetryPolled = true;
														passTelemetry = ReadWheelTelemetry(o, out passRawTelemetry);
													}
													var source = o.WheelRumbleSource;
													rumbleTelemetry = passTelemetry;
													rumbleNowMs = WheelTelemetryMath.MonotonicNowMs();
													ignoreGame = source == x360ce.Plugins.WheelRumbleSource.Telemetry;
													gearChangePercent = source == x360ce.Plugins.WheelRumbleSource.Game ? 100 : o.WheelGearChangeRumble;
												}
												// A force that changed, by its share or its wait, is new, though the game sent nothing new.
												if (ud.FFState.ShapeGameRumble(rumbleTelemetry, rumbleNowMs, ignoreGame, gearChangePercent, ref large, ref small))
													forceArrived = true;
												if (forceArrived || held || ud.ForceFailures > 0 || ud.FFState.Changed(ps))
												{
													var v = new Vibration();
													v.LeftMotorSpeed = (short)ConvertHelper.ConvertRange(byte.MinValue, byte.MaxValue, short.MinValue, short.MaxValue, large);
													v.RightMotorSpeed = (short)ConvertHelper.ConvertRange(byte.MinValue, byte.MaxValue, short.MinValue, short.MaxValue, small);
													// For the future: Investigate device states if force feedback is not working.
													// var st = ud.Device.GetForceFeedbackState();
													//st == SharpDX.DirectInput.ForceFeedbackState
													// ud.Device.SendForceFeedbackCommand(ForceFeedbackCommand.SetActuatorsOn);
													step = Calling(recording, ud, "ud.FFState.SetDeviceForces(device)");
													ud.FFState.SetDeviceForces(ud, device, ps, v, ud.ForceResumeDue);
													ud.ForceResumeDue = false;
													if (recording != null)
														recording.Force(ud, large, small);
												}
											}
										}
										// Force feedback and the spring off on every switched-on tab, or no stored settings for
										// any of them. If force state was created then...
										else if (ud.FFState != null)
										{
											// Stop device forces.
											step = Calling(recording, ud, "ud.FFState.StopDeviceForces()");
											ud.FFState.StopDeviceForces();
											ud.FFState = null;
											EndSpringRun(ud, SpringStopSpringOff);
											// Still held, and a wheel keeps its own centering off after an effect until it is held
											// again, so it is held again and centres itself.
											NoteLetGo(ud, LetGoReason.ForceOff, 0);
											ud.IsExclusiveMode = null;
										}
										// A pad rumbled by its own reports: its worker says the stop and ends,
										// and the pad is not held for its rumble, so the hold is left as it is.
										else if (ud.RumbleState != null)
										{
											ud.RumbleState.Stop();
											ud.RumbleState = null;
										}
									}
									// Every tab it is on switched off: what was playing is stopped, or the effect, which
									// never ends by itself, goes on at its last strength. A device on no ticked row of
									// this game is not read at all, and ReleaseDroppedDevices stopped it.
									else if (ud.FFState != null)
									{
										step = Calling(recording, ud, "ud.FFState.StopDeviceForces()");
										ud.FFState.StopDeviceForces();
										ud.FFState = null;
										EndSpringRun(ud, SpringStopTabOff);
									}
									// The same for a pad rumbled by its own reports.
									else if (ud.RumbleState != null)
									{
										ud.RumbleState.Stop();
										ud.RumbleState = null;
									}
									// The wheel's own centering, switched once it is due after effects were made.
									if (ud.FFState != null)
										ud.FFState.UpdateCentering(Environment.TickCount);
									// The centering spring follows the wheel every poll, and the Auto button's run
									// drives the wheel through the same effect. A device with no force state, or
									// no actuator on an axis, pays nothing here. The clock is read only while a run is
									// under way, and the run is read once, so one started between two reads is never
									// handed time 0. A live speed, when something sets one, replaces the stored one.
									if (ud.FFState != null && ud.SourceState != null && ud.FFState.SpringAxisIndex >= 0)
									{
										var run = ud.SpringCalibration;
										var springActive = ps != null && ps.ForceSpringEnable == "1";
										if (springActive)
											anyWheelSpringActive = true;
										var needClock = run != null || (springActive && (o.WheelTelemetryEnabled || o.WheelRumbleUndersteer > 0));
										var nowMs = needClock ? WheelTelemetryMath.MonotonicNowMs() : 0;
										var telemetry = WheelTelemetrySample.Inactive;
										if (springActive && o.WheelTelemetryEnabled)
										{
											if (!telemetryPolled)
											{
												telemetryPolled = true;
												passTelemetry = ReadWheelTelemetry(o, out passRawTelemetry);
											}
											telemetry = passTelemetry;
											if (telemetry.Active && WheelTelemetryMath.Freshness(telemetry.TimestampMs, nowMs) > 0.0)
											{
												ud.WheelTelemetrySource = telemetry.Source;
												if (!float.IsNaN(telemetry.SpeedKmh) && telemetry.SpeedKmh >= 0f)
													ud.ForceSpringSpeedOverride = (int)Math.Round(telemetry.SpeedKmh);
											}
											else if (ud.WheelTelemetrySource != null)
											{
												ud.WheelTelemetrySource = null;
												ud.ForceSpringSpeedOverride = null;
											}
										}
										else if (ud.WheelTelemetrySource != null)
										{
											ud.WheelTelemetrySource = null;
											ud.ForceSpringSpeedOverride = null;
										}
										var softLockRange = (springActive && o.WheelSoftLockEnabled && ps != null
											&& !LogitechWheel.SupportsRange(ud.DevVendorId, ud.DevProductId))
											? ps.GetWheelRange()
											: 0;
										var tuning = new WheelTelemetryTuning
										{
											AlignStrengthPercent = o.WheelTelemetryAlignStrength,
											UndersteerStrengthPercent = o.WheelTelemetryUndersteerStrength,
											CurbStrengthPercent = o.WheelTelemetryCurbStrength,
											DampingStrengthPercent = o.WheelTelemetryDampingStrength,
											JoltEnabled = o.WheelRumbleSource == x360ce.Plugins.WheelRumbleSource.Telemetry
												|| o.WheelRumbleSource == x360ce.Plugins.WheelRumbleSource.Both,
										};
										step = Calling(recording, ud, "ud.FFState.UpdateSpring(device)");
										ud.FFState.UpdateSpring(device, ud.SourceState.Axis[ud.FFState.SpringAxisIndex], run, nowMs,
											ud.ForceSpringSpeedOverride, ud.GetForceSpringFriction(),
											telemetry, o.WheelRumbleUndersteer, softLockRange, tuning);

										// Drive wheel RGB/RPM shift LED strip (Logitech G27/G29/G923) off the 1000 Hz thread only on mask change.
										var testMask = ud.WheelLedTestMask;
										byte ledMask = 0;
										if (testMask >= 0)
											ledMask = (byte)(testMask & 0x1F);
										else if (o.WheelRgbStripEnabled && telemetry.Active && !float.IsNaN(telemetry.RpmFraction)
											&& WheelTelemetryMath.Freshness(telemetry.TimestampMs, nowMs) > 0.0)
											ledMask = LogitechWheel.RpmToLedMask(telemetry.RpmFraction, nowMs);
										ud.WheelLedMask = ledMask;
										if (ledMask != ud.LastSentWheelLedMask && LogitechWheel.SupportsLeds(ud.DevVendorId, ud.DevProductId))
										{
											var hidPath = ud.HidDevicePath;
											if (!string.IsNullOrEmpty(hidPath))
											{
												ud.LastSentWheelLedMask = ledMask;
												var sendMask = ledMask;
												var ledDevice = ud;
												System.Threading.ThreadPool.QueueUserWorkItem(_ =>
												{
													var taken = LogitechWheel.SetLeds(hidPath, sendMask);
													if (!taken)
													{
														ledDevice.WheelLedLastError = LogitechWheel.LastError;
														System.Threading.Interlocked.Increment(ref ledDevice.WheelLedRefused);
													}
													System.Threading.Interlocked.Increment(ref ledDevice.WheelLedSends);
												});
											}
										}
									}
									// Nothing failed, so a run of failures is over and the next fault is news.
									ud.ForceFailures = 0;
									ud.ForceFault = 0;
								}
								catch (Exception ex)
								{
									var fault = ex as SharpDXException;
									// Reported once a run, as a failed read is; a device condition is not reported.
									if (CountForceFailure(ud, Environment.TickCount, ex.HResult, fault != null && IsBenignDeviceResult(fault.ResultCode)))
									{
										var cx = new DInputException("UpdateDiStates Exception", ex);
										cx.Data.Add("FFInfo", step + " // ud.IsExclusiveMode = " + ud.IsExclusiveMode);
										JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(cx);
									}
									// Held again only when the hold was lost. Any other failure leaves the device held, and read.
									if (fault != null && IsDeviceHoldLost(fault.ResultCode))
									{
										NoteLetGo(ud, LetGoReason.ForceHoldLost, ex.HResult);
										ud.IsExclusiveMode = null;
									}
								}
							}
							// A poll that failed nothing ends the run's report, so the next fault is reported.
							ud.DiReadFaultReported = false;
						}
						catch (Exception ex)
						{
							var dex = ex as SharpDXException;
							// Device conditions which are not defects: the device was unplugged, is already
							// acquired, refuses the command, or has no force feedback effect downloaded. These
							// occur routinely while switching cooperative level, and every one that is treated
							// as a fault is emailed to support, so the noise buries real reports.
							var benign = dex != null && IsBenignDeviceResult(dex.ResultCode);
							// Every failure counts towards resting the device. A fault is reported once a run,
							// not once a poll.
							if (CountDeviceReadFailure(ud, Environment.TickCount, benign))
							{
								var cx = new DInputException("UpdateDiStates Exception", ex);
								cx.Data.Add("FFInfo", step + " // ud.IsExclusiveMode = " + ud.IsExclusiveMode);
								JocysCom.ClassLibrary.Runtime.LogHelper.Current.WriteException(cx);
							}
							ud.DiReadError = ex.HResult;
							NoteLetGo(ud, LetGoReason.ReadFailed, ex.HResult);
							ud.IsExclusiveMode = null;
						}
						handedToWorker:
						// The last call ends here, so the recording has its time.
						if (recording != null)
							recording.Calling(ud, null);
					}
				}
				ud.JoState = state;
				if (state != null)
				{
					// Filled into the state shown before the current one, rather than a new one each poll. A state is not
					// written until one whole poll after it stops being shown.
					var newState = ud.OldSourceState ?? new SourceState();
					// Axes and sliders that report movement are worked out from where they were first read. Known since the
					// device's objects were read, so this is two field reads.
					var moving = ud.Device != null && (ud.DiRelativeAxisMask | ud.DiRelativeSliderMask) != 0;
					// Such a device is read into its own reserved state, and the one shown is worked out from it below.
					var read = moving ? ud.SourceStateRead ?? (ud.SourceStateRead = new SourceState()) : newState;
					read.Load(ud.JoState);
					if (ud.IsDirectInput && ud.InstanceGuid == RawInputHub.SystemMouseGuid)
						ReadSideButtons(read);
					var newTime = watch.ElapsedTicks;
					if (moving)
						ToMouseState(ud, read, newState, newTime);
					// A press or release that came and went between two passes is shown for this one, so the game has a chance to see it.
					if (kept != null && ud.SourceState != null)
						CountShown(InputSourceType.DirectInput, kept.ShowIn(ud.SourceState, newState, !moving));
					LogChanges(ud, ud.SourceState, newState, newTime);
					// Remember old state.
					ud.OldSourceState = ud.SourceState;
					ud.OldSourceStateTime = ud.SourceStateTime;
					// Update state.
					ud.SourceState = newState;
					ud.SourceStateTime = newTime;
				}

			}
			var telemetryMonitored = IsWheelTelemetryMonitored();
			if (o.WheelTelemetryEnabled && telemetryMonitored && !telemetryPolled)
				ReadWheelTelemetry(o, out passRawTelemetry);
			// What the game sent, as the wheels' springs took it this pass.
			if (recording != null && telemetryPolled)
				recording.Telemetry(passTelemetry, _wheelTelemetryPacketRateHz, System.Diagnostics.Stopwatch.GetTimestamp());
			// Release telemetry listeners immediately when telemetry is off or no wheel spring, ticked consumer device or telemetry UI needs them.
			if (((!anyWheelSpringActive && !anyTelemetryConsumerActive && !telemetryMonitored) || !o.WheelTelemetryEnabled) && HasActiveWheelTelemetry)
				ReleaseWheelTelemetry();
		}

		/// <summary>Reads a DirectInput device's objects and the masks of its axes and sliders into its row. Asks the device about its objects only, so it need not be held.</summary>
		/// <param name="ud">The device.</param>
		/// <param name="device">Its DirectInput device.</param>
		void FillDeviceObjects(UserDevice ud, Joystick device)
		{
			var dos = AppHelper.GetDeviceObjects(device);
			ud.DeviceObjects = dos;
			// Update masks.
			int axisMask = 0;
			int actuatorMask = 0;
			int actuatorCount = 0;
			int relativeMask = 0;
			if (ud.CapType == (int)SharpDX.DirectInput.DeviceType.Mouse)
			{
				SourceState.GetMouseAxisMask(dos, device, out axisMask, out relativeMask);
			}
			else
			{
				SourceState.GetJoystickAxisMask(dos, device, out axisMask, out actuatorMask, out actuatorCount, out relativeMask);
			}
			ud.DiAxeMask = axisMask;
			// Axes that report how far they moved rather than where they are. The state shown works them out below.
			// A gamepad's sticks are read as they report, whatever its objects declare.
			ud.DiRelativeAxisMask = SourceState.TrustedRelativeMask(ud.CapType, relativeMask);
			// Contains information about which axis have force feedback actuator attached.
			ud.DiActuatorMask = actuatorMask;
			ud.DiActuatorCount = actuatorCount;
			// Which of the eight slider slots the device answers to. The mapping list and
			// the input panel offer a slider only when its bit is set here.
			int relativeSliderMask;
			ud.DiSliderMask = SourceState.GetJoystickSlidersMask(dos, device, out relativeSliderMask);
			ud.DiRelativeSliderMask = SourceState.TrustedRelativeMask(ud.CapType, relativeSliderMask);
		}

		#region Keyboards and mice

		[System.Runtime.InteropServices.DllImport("user32.dll")]
		internal static extern short GetAsyncKeyState(int virtualKey);

		const int VkXButton1 = 0x05;
		const int VkXButton2 = 0x06;

		/// <summary>Puts the mouse's two side buttons, its fourth and fifth, as Windows holds them into a state DirectInput filled.</summary>
		/// <remarks>
		/// DirectInput's Mouse shows a side button only once it is let go, where the first three show at once, so the
		/// two are read from Windows' own state of the buttons, which is right as long as the button is held.
		/// </remarks>
		internal static void ReadSideButtons(SourceState state)
		{
			var now = SideClock.ElapsedMilliseconds;
			state.Buttons[3] = SideButtonHeld(0, GetAsyncKeyState(VkXButton1), now);
			state.Buttons[4] = SideButtonHeld(1, GetAsyncKeyState(VkXButton2), now);
		}

		/// <summary>How long a side button that Windows reports only as a click, never as held, stays shown as pressed, in milliseconds.</summary>
		internal const long SideButtonPulseMs = 100;

		static readonly System.Diagnostics.Stopwatch SideClock = System.Diagnostics.Stopwatch.StartNew();
		static readonly long[] SidePulseUntil = new long[2];

		/// <summary>
		/// Whether a side button is pressed: held while Windows says so, and also for <see cref="SideButtonPulseMs"/> after a press
		/// Windows reports only as having happened since the last look, which is all a mouse driver that sends the button as a
		/// click on release leaves. Such a press lasts less than a reading, so it was shown for one frame, or missed.
		/// </summary>
		/// <param name="index">0 for the fourth button, 1 for the fifth.</param>
		/// <param name="keyState">What <c>GetAsyncKeyState</c> returned: the high bit while held, the low bit for a press since its last call.</param>
		/// <param name="now">The time, in milliseconds.</param>
		internal static bool SideButtonHeld(int index, short keyState, long now)
		{
			if ((keyState & 0x0001) != 0)
				SidePulseUntil[index] = now + SideButtonPulseMs;
			return (keyState & 0x8000) != 0 || now < SidePulseUntil[index];
		}

		/// <summary>Whether the engine has asked the hub to read keyboards and mice. Engine thread only.</summary>
		bool _keyMouseAsked;

		/// <summary>Whether a row is the Keyboard or the Mouse DirectInput offers, which stand for every keyboard and every mouse together.</summary>
		internal static bool IsSystemKeyMouse(UserDevice ud)
		{
			return ud.IsDirectInput && (ud.InstanceGuid == RawInputHub.SystemKeyboardGuid || ud.InstanceGuid == RawInputHub.SystemMouseGuid);
		}

		/// <summary>Asks the hub to read keyboards and mice while a keyboard or mouse is mapped and the option is on, and to stop when neither holds. Once a pass.</summary>
		/// <remarks>
		/// Windows gives a program one registration for keyboards and one for mice, and DirectInput takes it when it holds its
		/// Keyboard or Mouse, so the program never holds them while the hub reads keyboards and mice: they are let go of
		/// before the hub registers, and held again only after it has unregistered. The hub's total of every keyboard and every
		/// mouse takes their place meanwhile (<see cref="RawInputHub.SystemKeyboardGuid"/>). The engine never waits for the
		/// hub or the hold worker: a row not ready yet reads at rest.
		/// </remarks>
		/// <returns>True while DirectInput's Keyboard and Mouse are read from the hub.</returns>
		bool UpdateKeyMouse(DeviceRouting routing, Options o, IntPtr window)
		{
			var hub = RawInput;
			// The device list shows each keyboard and mouse only while the option is on.
			if (o.RawInputKeyboardMouse != _keyMouseListed)
				UpdateDevicesEnabled = true;
			var wanted = o.RawInputKeyboardMouse && routing.ReadsKeyboardOrMouse && hub.KeyMouseError == null;
			if (wanted)
			{
				if (!_keyMouseAsked && ReleaseSystemKeyMouse(routing, window))
				{
					hub.SetKeyboardMouse(true);
					_keyMouseAsked = true;
				}
			}
			else if (_keyMouseAsked)
			{
				hub.SetKeyboardMouse(false);
				_keyMouseAsked = false;
			}
			return wanted || _keyMouseAsked || hub.KeyMouseActive;
		}

		/// <summary>Asks the hub to stop reading keyboards and mice, when it was asked to read them.</summary>
		void StopKeyMouse()
		{
			if (!_keyMouseAsked)
				return;
			RawInput.SetKeyboardMouse(false);
			_keyMouseAsked = false;
		}

		/// <summary>Lets go of the Keyboard and the Mouse DirectInput offers, which the routing reads, on the hold worker.</summary>
		/// <returns>True when none of them is held or with the worker.</returns>
		bool ReleaseSystemKeyMouse(DeviceRouting routing, IntPtr window)
		{
			var ready = true;
			var devices = routing.MappedDevices;
			for (var i = 0; i < devices.Length; i++)
			{
				var ud = devices[i];
				if (ud.Device == null || !IsSystemKeyMouse(ud))
					continue;
				if (ud.HoldState == HoldWorker.Done)
				{
					try
					{
						HoldWorker.Take(ud);
					}
					catch (SharpDXException)
					{
						// The device is let go of, or gone, either way.
					}
				}
				if (IsWithHoldWorker(ud))
				{
					ready = false;
				}
				else if (ud.IsExclusiveMode != null)
				{
					Hold.RequestRelease(ud, window, Recording);
					ud.IsExclusiveMode = null;
					ready = false;
				}
			}
			return ready;
		}

		/// <summary>Reads the Keyboard or the Mouse DirectInput offers from the hub, which has the total of every keyboard or every mouse.</summary>
		/// <remarks>The device is asked about its objects, once, and never held. The keyboard's tell the hub where each key goes (<see cref="RawInputHub.SetKeySlots"/>).</remarks>
		void ReadSystemKeyMouseState(UserDevice ud, bool readEveryChange)
		{
			if (ud.DeviceObjects == null && ud.Device != null && ud.Device.Joystick != null)
			{
				FillDeviceObjects(ud, ud.Device.Joystick);
				ud.DeviceChanged = true;
				if (ud.IsKeyboard)
					RawInput.SetKeySlots(RawInputHubKeyMouse.SlotsOfObjects(ud.DeviceObjects));
			}
			ReadRawInputState(ud, readEveryChange);
		}

		#endregion

		/// <summary>Raw Input devices read since the last engine log sample. Input thread only.</summary>
		int _rawInputReads;

		/// <summary>Of <see cref="_rawInputReads"/>, the reads that found a state the hub had published since the read before.</summary>
		int _rawInputFresh;

		/// <summary>Of <see cref="_rawInputReads"/>, the reads that found the device missing from the hub.</summary>
		int _rawInputMissing;

		/// <summary>Copies a Raw Input device's newest state from the hub into the device's own states, as a DirectInput poll fills them, so the steps after this one see it as they see a DirectInput device.</summary>
		/// <remarks>
		/// <para>
		/// The state is copied into the one shown before the current one, and the two change places: the two are made on
		/// the device's first two reads and kept, so a read makes nothing, and a state is not written until one whole pass
		/// after it stops being shown. The hub reads every report, and a button that changed and changed back since the
		/// last pass is shown changed for this one (<see cref="SourceState.ShowChangesSince"/>).
		/// The copy takes no lock and never waits for the hub thread (<see cref="Engine.RawInputHub.TryCopyState"/>).
		/// </para>
		/// <para>
		/// A device the hub does not have, unplugged a moment before the device list marks it offline or with the hub
		/// stopped, is noted once in <see cref="UserDevice.RawInputMissing"/>: its state is put at rest and shown, once,
		/// and it reaches its controller as nothing until the hub has it again, as a DirectInput device whose read failed
		/// does. Nothing is written to the error log, as nothing is for an unplugged DirectInput device; the engine log
		/// counts it.
		/// </para>
		/// </remarks>
		/// <param name="readEveryChange">Whether a change that came and went since the last pass is shown (<see cref="Options.ReadEveryChange"/>).</param>
		void ReadRawInputState(UserDevice ud, bool readEveryChange)
		{
			_rawInputReads++;
			// Found missing before, and at rest since: nothing is made or changed until the hub has the device again.
			if (ud.RawInputMissing && !RawInput.Contains(ud.InstanceGuid))
			{
				_rawInputMissing++;
				return;
			}
			var newState = ud.OldSourceState ?? new SourceState();
			// A mouse reports how far it moved: the totals are read apart, and the state shown works the movement out from them.
			var moving = (ud.DiRelativeAxisMask | ud.DiRelativeSliderMask) != 0;
			var read = moving ? ud.SourceStateRead ?? (ud.SourceStateRead = new SourceState()) : newState;
			bool fresh;
			if (RawInput.TryCopyState(ud.InstanceGuid, read, out fresh))
			{
				if (fresh)
					_rawInputFresh++;
				if (ud.RawInputMissing)
					ud.RawInputMissing = false;
				if (moving)
					ToMouseState(ud, read, newState, watch.ElapsedTicks);
				// Only a state the hub published since the last pass can hold a change that came and went: an older one
				// is the state shown last pass, counts and all.
				var previous = ud.SourceState;
				if (readEveryChange && fresh && previous != null)
					CountShown(InputSourceType.RawInput, newState.ShowChangesSince(previous));
			}
			else
			{
				_rawInputMissing++;
				ud.RawInputMissing = true;
				RawInputReader.Reset(newState);
			}
			LogChanges(ud, ud.SourceState, newState, watch.ElapsedTicks);
			ud.OldSourceState = ud.SourceState;
			ud.OldSourceStateTime = ud.SourceStateTime;
			ud.SourceState = newState;
			ud.SourceStateTime = watch.ElapsedTicks;
		}

		#region Input log

		/// <summary>One change the engine read from a device in a pass.</summary>
		public struct InputChange
		{
			/// <summary>When the pass read it, in the engine's <see cref="System.Diagnostics.Stopwatch"/> ticks.</summary>
			public long Ticks;
			public UserDevice Device;
			/// <summary><see cref="MapType.Button"/>, <see cref="MapType.POV"/>, <see cref="MapType.Axis"/> or <see cref="MapType.Slider"/>.</summary>
			public MapType Type;
			/// <summary>The control's place in its array of <see cref="SourceState"/>, from 0.</summary>
			public int Index;
			/// <summary>1 pressed or 0 let go; a hat's hundredths of a degree or -1 centred; an axis's or slider's 0 to 65535.</summary>
			public int Value;
		}

		/// <summary>The changes of a log that runs, made before it starts, so the engine writes into it and makes nothing.</summary>
		public sealed class InputLog
		{
			public InputLog(int capacity)
			{
				Changes = new InputChange[capacity];
			}

			public readonly InputChange[] Changes;

			/// <summary>The changes written. Read with <see cref="System.Threading.Volatile"/> from another thread.</summary>
			public int Count;

			/// <summary>The changes that did not fit.</summary>
			public int Dropped;

			/// <summary>The engine's tick when the log started.</summary>
			public long StartTicks;

			/// <summary>Changes the engine showed that came and went between two passes, which the state read at each pass alone missed, by source.</summary>
			public int ShownDirectInput;
			public int ShownRawInput;

			internal void Add(long ticks, UserDevice device, MapType type, int index, int value)
			{
				var n = Count;
				if (n >= Changes.Length)
				{
					Dropped++;
					return;
				}
				Changes[n] = new InputChange { Ticks = ticks, Device = device, Type = type, Index = index, Value = value };
				System.Threading.Volatile.Write(ref Count, n + 1);
			}
		}

		InputLog _inputLog;

		/// <summary>Starts logging every change the engine reads from a device, up to <paramref name="capacity"/> changes. Any thread.</summary>
		/// <remarks>Logged where each pass sets a device's state, so a change shown for a single pass is in it, as the controller got it.</remarks>
		public InputLog StartInputLog(int capacity)
		{
			var log = new InputLog(capacity) { StartTicks = watch.ElapsedTicks };
			System.Threading.Volatile.Write(ref _inputLog, log);
			return log;
		}

		/// <summary>Stops the log. A pass under way may still finish writing into it, so its changes are read after <see cref="InputLog.Count"/>.</summary>
		public void StopInputLog()
		{
			System.Threading.Volatile.Write(ref _inputLog, null);
		}

		/// <summary>Adds to the running log, if any, the changes a pass showed that came and went between two passes. Input thread only.</summary>
		void CountShown(InputSourceType source, int shown)
		{
			if (shown == 0)
				return;
			var log = System.Threading.Volatile.Read(ref _inputLog);
			if (log == null)
				return;
			if (source == InputSourceType.RawInput)
				log.ShownRawInput += shown;
			else
				log.ShownDirectInput += shown;
		}

		/// <summary>The width of the steps an axis or slider is logged in: an eighth of its range, so a stick resting at the centre or an end logs nothing.</summary>
		const int LogAxisStep = 8192;

		/// <summary>Counts each button pressed between a device's state of the pass before and this pass's in <see cref="UserDevice.ButtonPresses"/>, and writes what changed into the log, when one runs. Input thread only.</summary>
		/// <remarks>
		/// Every button and hat change is written. An axis or slider is written when the nearest eighth of its range
		/// changes, so a moving stick writes a handful of lines on its way and none at rest. Makes nothing.
		/// </remarks>
		void LogChanges(UserDevice ud, SourceState previous, SourceState state, long ticks)
		{
			if (previous == null)
				return;
			var was = previous.Buttons;
			var now = state.Buttons;
			var presses = ud.ButtonPresses;
			for (var i = 0; i < now.Length; i++)
				if (now[i] && !was[i])
					presses[i]++;
			var log = System.Threading.Volatile.Read(ref _inputLog);
			if (log == null)
				return;
			for (var i = 0; i < state.Buttons.Length; i++)
				if (state.Buttons[i] != previous.Buttons[i])
					log.Add(ticks, ud, MapType.Button, i, state.Buttons[i] ? 1 : 0);
			for (var i = 0; i < state.Povs.Length; i++)
				if (state.Povs[i] != previous.Povs[i])
					log.Add(ticks, ud, MapType.POV, i, state.Povs[i]);
			for (var i = 0; i < state.Axis.Length; i++)
				if (Step(state.Axis[i]) != Step(previous.Axis[i]))
					log.Add(ticks, ud, MapType.Axis, i, state.Axis[i]);
			for (var i = 0; i < state.Sliders.Length; i++)
				if (Step(state.Sliders[i]) != Step(previous.Sliders[i]))
					log.Add(ticks, ud, MapType.Slider, i, state.Sliders[i]);
		}

		/// <summary>The nearest eighth of the range a value is at: 0 at 0, 4 at the centre, 8 at 65535.</summary>
		static int Step(int value)
		{
			return (value + LogAxisStep / 2) / LogAxisStep;
		}

		#endregion

		/// <summary>Takes in the routing a pass reads: when it is new, lets go of each device it no longer reads.</summary>
		/// <remarks>
		/// Called on every pass, with a game or without one. A pass with no game reads no device, so the devices the
		/// last game read are let go of on the first pass without it. The routing is taken before anything is let go
		/// of, so a release that fails is not tried again on the next pass. On a pass whose routing is the same, this
		/// is one compare.
		/// </remarks>
		/// <param name="routing">The routing of this pass.</param>
		/// <returns>True when the routing is new.</returns>
		bool TakeRouting(DeviceRouting routing)
		{
			if (routing == _forceRouting)
				return false;
			var was = _forceRouting;
			_forceRouting = routing;
			ReleaseDroppedDevices(was, routing);
			return true;
		}

		/// <summary>Lets go of every device the previous routing read and this one does not: unticked in a tab's list or on the Devices page, taken off its tabs, or of another game.</summary>
		/// <remarks>
		/// No pass visits such a device again, so nothing else would stop what it was playing or give up the
		/// exclusive hold that keeps every other program from it. Its effects come off first and its hold is given
		/// up after, the order a pass keeps for a device that stops being a force source, and it is left as no
		/// program holds it: not acquired, with no effect of ours on it, no force state or force failure, and its
		/// mode unknown, so a later routing that reads it again takes it from the start. An Auto run under way on
		/// it ends.
		///
		/// Taking the effects off asks the device nothing (<see cref="Engine.ForceFeedbackState.StopDeviceForces"/>),
		/// so only giving up the hold can fail. The hold worker gives it up, and reports a fault that is not a device condition. Called once a routing change, on the engine thread that owns the devices. Nothing on a pass.
		/// </remarks>
		/// <param name="was">The routing the previous pass read, or null before the first pass.</param>
		/// <param name="routing">The routing of this pass.</param>
		void ReleaseDroppedDevices(DeviceRouting was, DeviceRouting routing)
		{
			if (was == null)
				return;
			var before = was.MappedDevices;
			var now = routing.MappedDevices;
			for (var i = 0; i < before.Length; i++)
			{
				var ud = before[i];
				var kept = false;
				for (var n = 0; n < now.Length && !kept; n++)
					kept = ReferenceEquals(now[n], ud);
				if (kept)
					continue;
				var device = ud.Device == null ? null : ud.Device.Joystick;
				// A device that is not connected plays nothing and nothing holds it; only what is noted about it goes.
				if (device != null && ud.IsOnline)
				{
					if (ud.FFState != null)
						ud.FFState.StopDeviceForces();
					// Given up on the hold worker, which a driver that does not answer cannot hold up the engine through.
					Hold.RequestRelease(ud, IntPtr.Zero, Recording);
				}
				// A pad rumbled by its own reports is stopped whether it is still connected: its worker
				// says the stop when it can and ends by itself once it has.
				if (ud.RumbleState != null)
				{
					ud.RumbleState.Stop();
					ud.RumbleState = null;
				}
				ud.FFState = null;
				ud.IsExclusiveMode = null;
				ud.ForceFailures = 0;
				ud.ForceFault = 0;
				EndSpringRun(ud, SpringStopReleased);
				ReleasePluginReader(ud);
			}
		}

		/// <summary>Why a centering spring Auto run stopped: the wheel was unplugged.</summary>
		public const string SpringStopUnplugged = "Stopped: the wheel was unplugged.";

		/// <summary>Why a centering spring Auto run stopped: the spring, and force feedback, were switched off on the tabs the wheel is on.</summary>
		public const string SpringStopSpringOff = "Stopped: the centering spring was switched off on this controller tab.";

		/// <summary>Why a centering spring Auto run stopped: every controller tab the wheel is on was switched off for the current game.</summary>
		public const string SpringStopTabOff = "Stopped: this controller tab was switched off for the current game.";

		/// <summary>Why a centering spring Auto run stopped: no ticked row of the current game uses the wheel any more.</summary>
		public const string SpringStopReleased = "Stopped: the wheel was unticked, or the current game changed.";

		/// <summary>Ends a centering spring Auto run under way on a device the engine stops driving: unticked, its tab or force feedback switched off, or gone.</summary>
		/// <remarks>
		/// A run moves on only when the engine polls it while it drives the wheel's spring, so with nothing driving it
		/// the page would wait on it for ever, its button showing Wait. The engine thread is the one that polls a run,
		/// so it ends the run here the way the run's own <see cref="SpringCalibration.Cancel"/> ends it on the next
		/// poll: no force, no strength, and the run's own word for a stop. Nothing is made.
		/// </remarks>
		/// <param name="ud">The device.</param>
		/// <param name="reason">What stopped the run, shown on the page in place of the run's result.</param>
		static void EndSpringRun(UserDevice ud, string reason)
		{
			var run = ud.SpringCalibration;
			if (run == null || run.IsFinished)
				return;
			run.Cancel(reason);
			run.Update(SpringCalibration.Center, 0);
		}

		/// <summary>The own centering the engine sets on a device it holds: off while this program's spring holds the centre,
		/// on for a device that centres itself with a motor (a wheel, a flight stick, anything with one force motor), and null
		/// for a pad, whose motors only rumble, so it is left as its driver has it.</summary>
		public static bool? AutoCenterFor(int capType, int actuatorCount, bool springHolds)
		{
			if (springHolds)
				return false;
			if (capType == (int)SharpDX.DirectInput.DeviceType.Driving || capType == (int)SharpDX.DirectInput.DeviceType.Flight
				|| actuatorCount == 1)
				return true;
			return null;
		}

		/// <summary>Sets DirectInput's autocenter. A device with no centre of its own is left as it is.</summary>
		/// <remarks>The driver's own setting is read before the first change, so <see cref="RestoreAutoCenter"/> can give it back.</remarks>
		/// <returns>True when the driver took the setting. False when it refused, as a driver does while the device is held, or has no centre to switch.</returns>
		internal static bool SetAutoCenter(UserDevice ud, Joystick device, bool on)
		{
			try
			{
				if (!ud.AutoCenterBefore.HasValue)
					ud.AutoCenterBefore = device.Properties.AutoCenter;
				device.Properties.AutoCenter = on;
				return true;
			}
			catch (SharpDXException)
			{
				// Not every device has a centre of its own to switch.
				return false;
			}
		}

		/// <summary>Takes in the driver's answer to a change of the device's own centering made while the device stayed held.</summary>
		/// <remarks>
		/// A refused change that turns it on (the spring was unticked) waits: <see cref="UserDevice.AutoCenterPending"/> keeps it from
		/// being asked again, and <see cref="RestoreAutoCenter"/> gives the driver's own centering back the next time the device is
		/// let go of. A refused change that turns it off has to be made, or the wheel's own centering fights the spring, so the
		/// device is held again.
		/// </remarks>
		/// <param name="ud">The device, whose <see cref="UserDevice.HoldTaken"/> holds the answer.</param>
		/// <param name="wanted">The own centering that was asked for.</param>
		/// <returns>True when the device has to be let go of and held again to take the change.</returns>
		internal static bool TakeLiveAutoCenter(UserDevice ud, bool wanted)
		{
			if (ud.HoldTaken)
			{
				ud.AutoCenter = wanted;
				ud.AutoCenterPending = null;
				return false;
			}
			if (wanted)
			{
				ud.AutoCenterPending = true;
				return false;
			}
			return true;
		}

		/// <summary>Gives the device's own centering back as its driver had it, once the device is let go of.</summary>
		/// <remarks>
		/// The engine turns it off while its own spring holds the centre, and DirectInput keeps a setting after the program lets go,
		/// so a wheel let go of, or left when the program closes, would keep no centering of its own. Called after Unacquire: the
		/// setting can only be changed while the device is not held.
		/// </remarks>
		internal static void RestoreAutoCenter(UserDevice ud, Joystick device)
		{
			ud.AutoCenterPending = null;
			if (!ud.AutoCenterSet || !ud.AutoCenterBefore.HasValue)
				return;
			if (ud.AutoCenter != ud.AutoCenterBefore.Value)
			{
				try
				{
					device.Properties.AutoCenter = ud.AutoCenterBefore.Value;
				}
				catch (SharpDXException)
				{
					// Not every device has a centre of its own to switch.
				}
			}
			ud.AutoCenter = ud.AutoCenterBefore.Value;
			ud.AutoCenterSet = false;
		}

		/// <summary>The device's reserved state the next poll reads into: its two, in turn, so a state is not written until one whole poll after it stops being shown.</summary>
		internal static JoystickState NextJoState(UserDevice ud)
		{
			var states = ud.JoStates;
			if (states == null)
				ud.JoStates = states = new JoystickState[2];
			var turn = ud.JoStateTurn;
			ud.JoStateTurn = turn ^ 1;
			return states[turn] ?? (states[turn] = new JoystickState());
		}

		/// <summary>How far one count of movement moves an axis shown: 2,048 counts from the middle reach the end.</summary>
		const int MovementScale = 16;

		/// <summary>How far back from its first reading a moving control starts, in counts: half a travel, so it shows the middle.</summary>
		const int HalfTravel = (ushort.MaxValue + 1) / 2 / MovementScale;

		/// <summary>Works out the state shown for a device whose axes or sliders report movement: each such control shows how far it has moved from where it was first read, starting in the middle, as a wheel's axis would. Every other control is shown as read.</summary>
		/// <param name="ud">The device. <see cref="UserDevice.DiRelativeAxisMask"/> and <see cref="UserDevice.DiRelativeSliderMask"/> say which controls move. Its first reading, and its first after each acquire (<see cref="UserDevice.DiRelativeRestart"/>), is kept half a travel back as <see cref="UserDevice.OriginSourceState"/>.</param>
		/// <param name="read">This poll's reading.</param>
		/// <param name="into">The state to show, filled here.</param>
		/// <param name="time">When the reading was taken, in the engine's ticks.</param>
		public static void ToMouseState(UserDevice ud, SourceState read, SourceState into, long time)
		{
			var axes = ud.DiRelativeAxisMask;
			var sliders = ud.DiRelativeSliderMask;
			// The first reading, or the first since the device was acquired again, when the running totals may start anywhere.
			if (ud.OriginSourceState == null || ud.DiRelativeRestart)
			{
				// Made once and filled in place after that. Each control starts half a travel back, so one that has not
				// moved shows the middle, as a stick at rest does. Only the moving ones are read back.
				var origin = ud.OriginSourceState ?? (ud.OriginSourceState = new SourceState());
				for (int a = 0; a < origin.Axis.Length; a++)
					origin.Axis[a] = unchecked(read.Axis[a] - HalfTravel);
				for (int s = 0; s < origin.Sliders.Length; s++)
					origin.Sliders[s] = unchecked(read.Sliders[s] - HalfTravel);
				ud.OriginSourceStateTime = time;
				ud.DiRelativeRestart = false;
			}
			// The state shown is reused, so everything in it is set again on every poll.
			Array.Copy(read.Buttons, into.Buttons, into.Buttons.Length);
			Array.Copy(read.Povs, into.Povs, into.Povs.Length);

			//	//--------------------------------------------------------
			//	// Map mouse acceleration to axis position. Good for FPS control.
			//	//--------------------------------------------------------

			//	// This parts needs to be worked on.
			//	//var ticks = (int)(newTime - ud.SourceStateTime);
			//	// Update axis with delta.
			//	//for (int a = 0; a < newState.Axis.Length; a++)
			//	//	mouseState.Axis[a] = ticks * (newState.Axis[a] - ud.OldSourceState.Axis[a]) - short.MinValue;
			//	// Update sliders with delta.
			//	//for (int s = 0; s < newState.Sliders.Length; s++)
			//	//	mouseState.Sliders[s] = ticks * (newState.Sliders[s] - ud.OldSourceState.Sliders[s]) - short.MinValue;

			//--------------------------------------------------------
			// Map mouse position to axis position. Good for car wheel controls.
			//--------------------------------------------------------
			var origins = ud.OriginSourceState;
			for (int a = 0; a < into.Axis.Length; a++)
				into.Axis[a] = (axes & (1 << a)) != 0 ? Travel(origins.Axis, read.Axis, a) : read.Axis[a];
			for (int s = 0; s < into.Sliders.Length; s++)
				into.Sliders[s] = (sliders & (1 << s)) != 0 ? Travel(origins.Sliders, read.Sliders, s) : read.Sliders[s];
		}

		/// <summary>How far a moving axis or slider has gone from its origin, 0 to 65535. Past either end the origin moves with it, so turning back answers at once.</summary>
		static int Travel(int[] origins, int[] reading, int a)
		{
			// Get delta from original state.
			var value = (reading[a] - origins[a]) * MovementScale;
			if (value < ushort.MinValue)
			{
				origins[a] = reading[a];
				return ushort.MinValue;
			}
			if (value > ushort.MaxValue)
			{
				origins[a] = reading[a] - (ushort.MaxValue / MovementScale);
				return ushort.MaxValue;
			}
			return value;
		}


	}

}

