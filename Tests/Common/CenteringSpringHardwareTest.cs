// @under-test: Engine/Common/ForceFeedbackState.cs, Engine/Common/SpringCalibration.cs
// @area: devices   @layer: hardware
using JocysCom.ClassLibrary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using x360ce.Engine;
using x360ce.Engine.Data;
using ForceFeedbackState = x360ce.Engine.ForceFeedbackState;

namespace x360ce.Tests
{
	/// <summary>
	/// Runs the centering spring itself on an attached wheel, through the same state the program
	/// uses: the Auto run first, to find the friction, then the spring with the family car's Strength
	/// on top of it and with full Strength, each from a stop. The wheel must come back inside Centre and stay, not swing from one end
	/// to the other. Under a light steady push it must settle
	/// where the push and the spring balance, not pulse between pushed out and pushed back. And
	/// pumped into a swing on purpose, it must come out of it by itself once the pumping stops.
	/// </summary>
	/// <remarks>
	/// The wheel is pushed to its stops, so hands stay off it. Needs the wheel free: the program
	/// must not be running.
	/// </remarks>
	[TestClass]
	public class CenteringSpringHardwareTest
	{
		const int StopZone = SpringCalibration.AxisMax * 15 / 100;
		/// <summary>How long the spring is given to bring the wheel home and hold it: the slowest return Auto accepts, and a second to settle.</summary>
		const int SettleMs = SpringCalibration.ReturnWithinMs + 1000;
		/// <summary>How long the wheel must have stayed near the centre at the end to count as at rest.</summary>
		const int RestMs = 1000;
		/// <summary>How many times the wheel may pass the centre on its way to rest. A swing from end to end passes it every time.</summary>
		const int CrossingsAllowed = 3;
		/// <summary>How much more than the force that just moves the wheel a finger or a small weight pushes with, in percent of the device's force.</summary>
		const int FingerAboveFriction = 10;
		/// <summary>The most a finger pushes with, so it stays under the strengths it is tried against.</summary>
		const int FingerAtMost = 45;
		/// <summary>How long the finger stays on.</summary>
		const int HoldMs = 4000;
		/// <summary>The part of the hold that is judged, after the wheel has had time to find its place.</summary>
		const int JudgedMs = 3000;
		/// <summary>Movement smaller than this between two turns of direction is the encoder, not the wheel.</summary>
		const int Twitch = 60;
		/// <summary>How many times the wheel may turn round under the finger. A pulsing wheel turns round on every pulse.</summary>
		const int ReversalsAllowed = 2;
		/// <summary>The push that pumps the wheel into a swing, always in the direction it is already moving, and for how long.</summary>
		const int PumpPercent = 60;
		const int PumpMs = 2500;
		/// <summary>How far the pumping must have got the wheel for the recovery to mean anything: past the steepest the spring may rise over, where a swing lives. A strong spring lets the pump no further.</summary>
		const int SwingAtLeast = ForceFeedbackState.SpringRamp;

		/// <summary>What the spring runs against: the device as the program sees it, and a push effect of our own.</summary>
		sealed class Bench
		{
			public Joystick Device;
			public UserDevice Ud;
			public PadSetting Ps;
			public Vibration Silence;
			public ForceFeedbackState Ff;
			public Effect Push;
			public EffectParameters PushParameters;
			public ConstantForce PushForce;
			/// <summary>The wheel's friction, which the spring reaches a few degrees from the centre: what Auto found, or nought before it ran.</summary>
			public int Friction;
			/// <summary>Paces the polls once a millisecond, as the engine's device thread does.</summary>
			/// <remarks>Thread.Sleep(1) in a process that never asked for a finer timer waits about 16 ms, and a spring answered that late swings a wheel the program holds still.</remarks>
			public HiResPacer Pacer;
		}

		/// <summary>The Strength the family car, the settings' default, adds on top of the friction.</summary>
		const int CarStrength = 30;

		[TestMethod, TestCategory("devices"), TestCategory("ui-interactive"), TestCategory("requires-wheel")]
		[Description("The Auto run finds the friction, and the spring brings the wheel home from a stop without swinging, with the family car's Strength on top and with full Strength")]
		public void The_spring_brings_the_wheel_home_and_holds_it()
		{
			OnTheWheel(b =>
			{
				Auto(b);
				Settles(b, CarStrength);
				Settles(b, 100);
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("ui-interactive"), TestCategory("requires-wheel")]
		[Description("Under a light steady push the wheel settles where the push and the spring balance, instead of pulsing")]
		public void A_light_push_holds_the_wheel_off_centre_without_pulsing()
		{
			OnTheWheel(b =>
			{
				// A push that just moves the wheel against the friction in its gears, as a finger does.
				var finger = Math.Min(Auto(b) + FingerAboveFriction, FingerAtMost);
				Holds(b, finger, 50);
				Holds(b, finger, 100);
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("ui-interactive"), TestCategory("requires-wheel")]
		[Description("Pumped into a swing, the wheel comes out of it on its own once the pumping stops")]
		public void The_wheel_comes_out_of_a_swing_on_its_own()
		{
			OnTheWheel(b =>
			{
				Auto(b);
				ComesOutOfASwing(b, CarStrength);
				ComesOutOfASwing(b, 50);
				ComesOutOfASwing(b, 100);
			});
		}

		[TestMethod, TestCategory("devices"), TestCategory("ui-interactive"), TestCategory("requires-wheel")]
		[Description("A wheel let go of and held again, as when its row is removed and added again, is driven by the new force state: its spring brings the wheel home and its motor moves it")]
		public void A_wheel_let_go_of_and_held_again_is_driven_by_a_new_state()
		{
			using (var manager = new DirectInput())
			{
				var instance = FindWheel(manager);
				using (var form = new Form())
				using (var device = new Joystick(manager, instance.InstanceGuid))
				using (var wake = new ManualResetEvent(false))
				using (var pacer = new HiResPacer(wake))
				{
					var ud = Wheel(device);
					var ps = new PadSetting { ForceEnable = "1", ForceType = "0", ForceSpringEnable = "1", ForceSpringStrength = "60", WheelRange = CarRange };
					var silence = new Vibration { LeftMotorSpeed = short.MinValue, RightMotorSpeed = short.MinValue };
					var full = new Vibration { LeftMotorSpeed = short.MaxValue, RightMotorSpeed = short.MinValue };
					Hold(device, form);
					// The first state pushes the wheel out with its motor, so the new one has somewhere to bring it home from.
					var first = new ForceFeedbackState();
					first.SetDeviceForces(ud, device, ps, full, true);
					SendRange(first, ud);
					SpringFor(first, device, pacer, 1500);
					// Let go of as the engine lets go of a device its routing drops, and held again as one routed again.
					first.StopDeviceForces();
					device.Unacquire();
					Assert.AreEqual(0, device.CreatedEffects.Count, "Letting go of the wheel left the old state's effects on it.");
					Hold(device, form);
					var second = new ForceFeedbackState();
					try
					{
						second.SetDeviceForces(ud, device, ps, silence, true);
						var home = SpringFor(second, device, pacer, SettleMs);
						Console.WriteLine("New state's spring: from {0} to {1} ({2} degrees of 900 from the centre).", home[0], home[1], Degrees(home[1] - SpringCalibration.Center));
						Assert.IsTrue(Math.Abs(home[0] - SpringCalibration.Center) > StopZone, "The old state's motor did not push the wheel out, so the return proves nothing.");
						Assert.IsTrue(Math.Abs(home[1] - SpringCalibration.Center) <= StopZone, "The new state's spring did not bring the wheel home: it drives nothing.");
						second.SetDeviceForces(ud, device, ps, full, false);
						var pushed = SpringFor(second, device, pacer, 1500);
						Console.WriteLine("New state's motor: from {0} to {1}.", pushed[0], pushed[1]);
						Assert.IsTrue(Math.Abs(pushed[1] - pushed[0]) > StopZone, "The new state's motor did not move the wheel.");
					}
					finally
					{
						second.StopDeviceForces();
						device.Unacquire();
					}
				}
			}
		}

		/// <summary>The attached force feedback wheel, or an inconclusive test when there is none.</summary>
		/// <remarks>A wheel before anything else with force feedback: a rumble pad plugged in beside the wheel answers to the same question, and its motor cannot be pushed to a stop.</remarks>
		static DeviceInstance FindWheel(DirectInput manager)
		{
			var instance = manager.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly)
				.Where(x => x.ForceFeedbackDriverGuid != Guid.Empty)
				.OrderByDescending(x => x.Type == SharpDX.DirectInput.DeviceType.Driving)
				.FirstOrDefault();
			if (instance == null)
				Assert.Inconclusive("No force feedback controller is attached.");
			return instance;
		}

		/// <summary>The family car's wheel range, which the Car list sets and the program sends to the wheel.</summary>
		/// <remarks>Not sent, a G27 keeps whatever range it was left at: narrower, the same axis units are a steeper spring in real degrees, and the wheel swings.</remarks>
		static readonly string CarRange = x360ce.App.Controls.PadControl.RoadCarRange.ToString();

		/// <summary>The device as the program sees it: its objects with the axis index each one moves, its ids, and its HID interface, where the range is sent.</summary>
		static UserDevice Wheel(Joystick device)
		{
			var ud = new UserDevice();
			ud.DeviceObjects = x360ce.App.AppHelper.GetDeviceObjects(device);
			ud.DevVendorId = device.Properties.VendorId;
			ud.DevProductId = device.Properties.ProductId;
			ud.HidDevicePath = device.Properties.InterfacePath;
			return ud;
		}

		/// <summary>Sends the wheel the range its spring counts degrees against, as the device thread does, and gives the wheel time to turn to it.</summary>
		/// <remarks>
		/// The wheel turns the last range it was sent until it is unplugged: 200 degrees from power-up, or from
		/// <see cref="WheelHardwareTest"/>. Left there, the spring is four and a half times steeper than set and the wheel
		/// swings through the centre. Sent alone, without the wheel's own centering, which the device thread switches with it
		/// and would hold the wheel against every push made here.
		/// </remarks>
		static void SendRange(ForceFeedbackState ff, UserDevice ud)
		{
			if (!LogitechWheel.SupportsRange(ud.DevVendorId, ud.DevProductId))
				return;
			Assert.IsTrue(LogitechWheel.SetRange(ud.HidDevicePath, ff.RangeDegrees), "The wheel did not take the range report.");
			Thread.Sleep(500);
		}

		/// <summary>Holds the device as the program does while its spring is on: exclusively, with the device's own centring off, which left on holds the wheel against every push made here.</summary>
		static void Hold(Joystick device, Form form)
		{
			device.SetCooperativeLevel(form.Handle, CooperativeLevel.Background | CooperativeLevel.Exclusive);
			device.Properties.AutoCenter = false;
			device.Acquire();
		}

		/// <summary>Drives a state's spring for a while, as every poll does, and returns where the wheel started and ended.</summary>
		static int[] SpringFor(ForceFeedbackState ff, Joystick device, HiResPacer pacer, int ms)
		{
			var watch = Stopwatch.StartNew();
			var start = Position(device);
			var position = start;
			while (watch.ElapsedMilliseconds < ms)
			{
				position = Position(device);
				ff.UpdateSpring(device, position, null, watch.ElapsedMilliseconds, null, 0);
				pacer.Wait(1);
			}
			return new[] { start, position };
		}

		/// <summary>Pumps the wheel as a child pumps a swing, a push the way it is already going, then lets it be and watches it come to rest.</summary>
		/// <remarks>
		/// A spring alone stores what the pump puts in and gives it back for ever, like a plane in a
		/// spin; the damping is what takes it out. The pump is stronger than any hand, so a wheel that
		/// recovers from this recovers from a knock in a game.
		/// </remarks>
		static void ComesOutOfASwing(Bench b, int strength)
		{
			SetStrength(b, strength);
			Run(b, 1500);
			var watch = Stopwatch.StartNew();
			var last = Position(b.Device);
			var lastAt = 0L;
			var direction = 1;
			var widest = 0;
			b.PushForce.Magnitude = -direction * PumpPercent * 100;
			b.Push.SetParameters(b.PushParameters, EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.Start);
			try
			{
				while (watch.ElapsedMilliseconds < PumpMs)
				{
					var position = Position(b.Device);
					b.Ff.UpdateSpring(b.Device, position, null, watch.ElapsedMilliseconds, null, b.Friction);
					widest = Math.Max(widest, Math.Abs(position - SpringCalibration.Center));
					// The push follows the movement, read over a short stretch so the encoder's jitter does not steer it.
					if (watch.ElapsedMilliseconds - lastAt >= 20)
					{
						var moving = Math.Sign(position - last);
						if (moving != 0 && moving != direction)
						{
							direction = moving;
							b.PushForce.Magnitude = -direction * PumpPercent * 100;
							b.Push.SetParameters(b.PushParameters, EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.NoRestart);
						}
						last = position;
						lastAt = watch.ElapsedMilliseconds;
					}
					b.Pacer.Wait(1);
				}
			}
			finally
			{
				b.Push.Stop();
			}
			var positions = Run(b, SettleMs);
			var crossings = 0;
			for (var i = 1; i < positions.Count; i++)
				if ((positions[i - 1] < SpringCalibration.Center) != (positions[i] < SpringCalibration.Center))
					crossings++;
			var perMs = positions.Count / (double)SettleMs;
			var tail = positions.Skip(positions.Count - (int)(RestMs * perMs)).ToArray();
			var farthest = tail.Max(x => Math.Abs(x - SpringCalibration.Center));
			Console.WriteLine("At {0} %: pumped out to {1} ({2} degrees of 900); let be, crossed the centre {3} time(s), at most {4} from it over the last second ({5} degrees); damper on device {6}.",
				strength, widest, Degrees(widest), crossings, farthest, Degrees(farthest), b.Ff.DamperOnDevice);
			Assert.IsTrue(widest >= SwingAtLeast, string.Format("At {0} % the pump only got the wheel {1} out, so the recovery proves nothing.", strength, widest));
			Assert.IsTrue(crossings <= CrossingsAllowed, string.Format(
				"At {0} % the wheel crossed the centre {1} times in {2} ms after the pumping stopped: it stays in the swing instead of coming out of it.",
				strength, crossings, SettleMs));
			Assert.IsTrue(farthest <= b.Ff.Curve.CentreUnits, string.Format(
				"At {0} % the wheel was still {1} from the centre in the last second, outside Centre ({2}).", strength, farthest, b.Ff.Curve.CentreUnits));
		}

		/// <summary>The Auto run, exactly as the button starts it, with the family car's Strength: the friction it found (<see cref="SpringCalibration.Result"/>), which the bench keeps as the button keeps it with the wheel.</summary>
		static int Auto(Bench b)
		{
			b.Ps.ForceSpringStrength = CarStrength.ToString();
			var run = new SpringCalibration(b.Ps, b.Ud.ForceSpringSpeedOverride);
			var watch = Stopwatch.StartNew();
			while (!run.IsFinished && watch.ElapsedMilliseconds < 60000)
			{
				b.Ff.UpdateSpring(b.Device, Position(b.Device), run, watch.ElapsedMilliseconds, b.Ud.ForceSpringSpeedOverride, b.Friction);
				b.Pacer.Wait(1);
			}
			Assert.AreEqual(SpringCalibration.Phase.Done, run.Step, run.Message);
			Console.WriteLine("Auto found a friction of {0} % (low side turns at {1} %, home at {2} %; high side turns at {3} %, home at {4} %); its check with Strength {5} % on top crossed the centre {6} time(s)",
				run.Result, run.LowTurnsAt, run.LowLevel, run.HighTurnsAt, run.HighLevel, run.Strength, run.Crossings);
			b.Friction = run.Result;
			return run.Result;
		}

		/// <summary>Acquires the attached force feedback wheel the way the program does and runs the check on it.</summary>
		static void OnTheWheel(Action<Bench> check)
		{
			using (var manager = new DirectInput())
			{
				var instance = FindWheel(manager);
				using (var form = new Form())
				using (var device = new Joystick(manager, instance.InstanceGuid))
				using (var wake = new ManualResetEvent(false))
				using (var pacer = new HiResPacer(wake))
				{
					Hold(device, form);
					var ud = Wheel(device);
					int axisMask, actuatorMask, actuatorCount;
					SourceState.GetJoystickAxisMask(ud.DeviceObjects, device, out axisMask, out actuatorMask, out actuatorCount, out _);
					if (actuatorCount == 0)
						Assert.Inconclusive(instance.ProductName + " has no actuator on an axis.");
					var ps = new PadSetting { ForceEnable = "1", ForceType = "0", ForceSpringEnable = "1", ForceSpringStrength = "0", WheelRange = CarRange };
					// No rumble, said the way the program says it.
					var silence = new Vibration { LeftMotorSpeed = short.MinValue, RightMotorSpeed = short.MinValue };
					var ff = new ForceFeedbackState();
					Assert.IsTrue(ff.SetDeviceForces(ud, device, ps, silence, true), "The device offered no actuator.");
					Assert.IsTrue(ff.SpringAxisIndex >= 0, "The spring found no axis to read.");
					SendRange(ff, ud);
					var actuator = ud.DeviceObjects.First(x => x.Flags.HasFlag(DeviceObjectTypeFlags.ForceFeedbackActuator));
					var pushParameters = WheelHardwareTest.PushParameters(actuator.ObjectId);
					var pushForce = new ConstantForce();
					pushParameters.Parameters = pushForce;
					using (var push = new Effect(device, EffectGuid.ConstantForce, pushParameters))
					{
						var bench = new Bench
						{
							Device = device, Ud = ud, Ps = ps, Silence = silence, Ff = ff,
							Push = push, PushParameters = pushParameters, PushForce = pushForce, Pacer = pacer,
						};
						try
						{
							check(bench);
						}
						finally
						{
							push.Stop();
							ff.StopDeviceForces();
							device.Unacquire();
						}
					}
				}
			}
		}

		/// <summary>Puts the wheel at a stop with the spring off, turns the spring on at the strength, and watches it come home.</summary>
		static void Settles(Bench b, int strength)
		{
			SetStrength(b, 0);
			Assert.IsTrue(WheelHardwareTest.Drive(b.Device, b.Push, b.PushParameters, b.PushForce, -35, 6000, x => x <= StopZone),
				"The wheel could not be pushed to its stop for the run at " + strength + " %.");
			WheelHardwareTest.Drive(b.Device, b.Push, b.PushParameters, b.PushForce, 0, 500, x => false);

			SetStrength(b, strength);
			var positions = Run(b, SettleMs);
			var crossings = 0;
			for (var i = 1; i < positions.Count; i++)
				if ((positions[i - 1] < SpringCalibration.Center) != (positions[i] < SpringCalibration.Center))
					crossings++;
			var perMs = positions.Count / (double)SettleMs;
			var tail = positions.Skip(positions.Count - (int)(RestMs * perMs)).ToArray();
			var farthest = tail.Max(x => Math.Abs(x - SpringCalibration.Center));
			var centre = b.Ff.Curve.CentreUnits;
			var arrivedAt = positions.FindIndex(x => Math.Abs(x - SpringCalibration.Center) <= centre);
			Console.WriteLine("At {0} %: home after about {1} ms, crossed the centre {2} time(s), at most {3} from it over the last second ({4} degrees of 900).",
				strength, arrivedAt < 0 ? -1 : (int)(arrivedAt / perMs), crossings, farthest, Degrees(farthest));
			Assert.IsTrue(crossings <= CrossingsAllowed, string.Format(
				"At {0} % the wheel crossed the centre {1} times in {2} ms: it is swinging from one end to the other instead of coming to rest.",
				strength, crossings, SettleMs));
			// A few degrees out the spring reaches the friction in the gears and never pushes less beyond,
			// so it brings the wheel inside Centre; a wheel still outside it is not being held at all.
			Assert.IsTrue(farthest <= centre, string.Format(
				"At {0} % the wheel was still {1} from the centre in the last second, outside Centre ({2}).",
				strength, farthest, centre));
		}

		/// <summary>Lets the spring settle the wheel, then leans on it with a light steady push and watches what it does.</summary>
		static void Holds(Bench b, int finger, int strength)
		{
			SetStrength(b, strength);
			Run(b, 2000);
			// The finger: a small constant force towards the high end, on top of the spring.
			b.PushForce.Magnitude = -finger * 100;
			b.Push.SetParameters(b.PushParameters, EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.Start);
			List<int> positions;
			try
			{
				positions = Run(b, HoldMs);
			}
			finally
			{
				b.Push.Stop();
			}
			var perMs = positions.Count / (double)HoldMs;
			var judged = positions.Skip(positions.Count - (int)(JudgedMs * perMs)).ToList();
			// Turns of direction with real movement between them. A wheel pushed out, pushed back
			// and pushed out again turns round every time; one that has settled does not turn at all.
			var reversals = 0;
			var direction = 0;
			var extreme = judged[0];
			foreach (var x in judged)
			{
				if (direction >= 0 && x >= extreme)
				{
					extreme = x;
					direction = 1;
				}
				else if (direction <= 0 && x <= extreme)
				{
					extreme = x;
					direction = -1;
				}
				else if (Math.Abs(x - extreme) > Twitch)
				{
					reversals++;
					direction = -direction;
					extreme = x;
				}
			}
			var span = judged.Max() - judged.Min();
			var offset = judged.Last() - SpringCalibration.Center;
			Console.WriteLine("At {0} % under a {1} % push: turned round {2} time(s) in the last {3} ms, moved within {4} ({5} degrees of 900), ended {6} from the centre ({7} degrees).",
				strength, finger, reversals, JudgedMs, span, Degrees(span), offset, Degrees(offset));
			Assert.IsTrue(reversals <= ReversalsAllowed, string.Format(
				"At {0} % the wheel turned round {1} times under a steady {2} % push: it is pulsing between pushed out and pushed back instead of settling.",
				strength, reversals, finger));
			Assert.IsTrue(span <= b.Ff.Curve.CentreUnits, string.Format(
				"At {0} % the wheel moved over {1} under a steady {2} % push, more than Centre ({3}).",
				strength, span, finger, b.Ff.Curve.CentreUnits));
		}

		/// <summary>Runs the spring for a while, the way the device thread does, and returns the positions seen.</summary>
		static List<int> Run(Bench b, int ms)
		{
			var positions = new List<int>();
			var watch = Stopwatch.StartNew();
			while (watch.ElapsedMilliseconds < ms)
			{
				var position = Position(b.Device);
				positions.Add(position);
				b.Ff.UpdateSpring(b.Device, position, null, watch.ElapsedMilliseconds, null, b.Friction);
				b.Pacer.Wait(1);
			}
			return positions;
		}

		static void SetStrength(Bench b, int strength)
		{
			b.Ps.ForceSpringStrength = strength.ToString();
			b.Ff.SetDeviceForces(b.Ud, b.Device, b.Ps, b.Silence, false);
			b.Ff.UpdateSpring(b.Device, Position(b.Device), null, 0, null, b.Friction);
		}

		static int Degrees(int axisUnits)
		{
			return (int)Math.Round(Math.Abs(axisUnits) * 900.0 / SpringCalibration.AxisMax);
		}

		static int Position(Joystick device)
		{
			device.Poll();
			return device.GetCurrentState().X;
		}
	}
}
