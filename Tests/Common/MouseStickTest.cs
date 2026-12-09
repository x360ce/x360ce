// @under-test: App.v4/Common/DInput/MouseStick.cs, App.v4/Common/DInput/DeviceRouting.cs, App.v4/Common/DInput/DInputHelper.Step3.UpdateXiStates.cs, Engine/Data/PadSetting.cs, Engine/Maps/SettingName.cs, App.v4/Controls/MouseStickUserControl.cs
// @area: mapping   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.DirectInput;
using WinForms = System.Windows.Forms;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.DInput;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// The Mouse page moves a stick by how far a mouse moved, how fast it moves, or where the pointer is, always or while a
	/// button is held. At its defaults it is how a mouse moved a stick before, and saved presets keep their checksums.
	/// </summary>
	[TestClass]
	public class MouseStickTest
	{
		static readonly UserGame Game = new UserGame { FileName = "mouse-stick.exe", FileProductName = "Mouse stick", EnableMask = (int)MapToMask.Controller1 };

		const int Centre = 32768;

		/// <summary>A clock for a processor, in milliseconds.</summary>
		static long Ms(double ms)
		{
			return 1 + (long)(ms * Stopwatch.Frequency / 1000);
		}

		static SourceState Buttons(bool first)
		{
			var state = new SourceState();
			state.Buttons[0] = first;
			return state;
		}

		/// <summary>One pass of a processor on the across axis: the button, then the running total at a time.</summary>
		static int Pass(MouseStick stick, int total, double ms, bool button = false)
		{
			stick.BeginPass(Buttons(button));
			return stick.Value(0, total, 1, Ms(ms));
		}

		[TestMethod, TestCategory("mapping")]
		[Description("A preset whose Mouse page is at its defaults, empty or written out, makes no processor: the engine reads the mouse as before")]
		public void Defaults_make_no_processor()
		{
			Assert.IsNull(MouseStickSettings.From(new PadSetting(), false));
			var written = new PadSetting
			{
				MouseLeftThumbStyle = "0", MouseLeftThumbSensitivityX = "100", MouseLeftThumbSensitivityY = "100", MouseLeftThumbSmoothing = "30",
				MouseLeftThumbReturn = "0", MouseLeftThumbActive = "0", MouseLeftThumbButton = "0",
			};
			Assert.IsNull(MouseStickSettings.From(written, false), "Defaults written out made a processor.");
			var speed = new PadSetting { MouseRightThumbStyle = "1" };
			Assert.IsNull(MouseStickSettings.From(speed, false), "The right stick's setting made one for the left.");
			Assert.AreEqual(MouseStyle.Speed, MouseStickSettings.From(speed, true).Style);
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical")]
		[Description("The Mouse page's settings at their defaults leave a preset's checksum as it was, and are stored empty; any other value changes it")]
		public void Defaults_leave_the_checksum_unchanged()
		{
			var before = new PadSetting { ButtonA = "1", LeftThumbAxisX = "a1", RightThumbAxisY = "a-2", ForceEnable = "1" };
			var checksum = before.CleanAndGetCheckSum();
			var after = new PadSetting { ButtonA = "1", LeftThumbAxisX = "a1", RightThumbAxisY = "a-2", ForceEnable = "1" };
			foreach (var stick in new[] { "Left", "Right" })
			{
				Set(after, "Mouse" + stick + "ThumbStyle", SettingName.DefaultMouseStyle);
				Set(after, "Mouse" + stick + "ThumbSensitivityX", SettingName.DefaultMouseSensitivity);
				Set(after, "Mouse" + stick + "ThumbSensitivityY", SettingName.DefaultMouseSensitivity);
				Set(after, "Mouse" + stick + "ThumbSmoothing", SettingName.DefaultMouseSmoothing);
				Set(after, "Mouse" + stick + "ThumbReturn", SettingName.DefaultMouseReturn);
				Set(after, "Mouse" + stick + "ThumbActive", SettingName.DefaultMouseActive);
				Set(after, "Mouse" + stick + "ThumbButton", SettingName.DefaultMouseButton);
			}
			Assert.AreEqual(checksum, after.CleanAndGetCheckSum(), "Defaults written out changed the checksum.");
			Assert.AreEqual("", after.MouseLeftThumbSmoothing, "A default was not stored empty.");
			Assert.AreEqual("", after.MouseRightThumbSensitivityX, "A default was not stored empty.");
			var changed = new PadSetting { ButtonA = "1", LeftThumbAxisX = "a1", RightThumbAxisY = "a-2", ForceEnable = "1", MouseRightThumbStyle = "1" };
			Assert.AreNotEqual(checksum, changed.CleanAndGetCheckSum(), "A setting the page changed did not change the checksum.");
			var nought = new PadSetting { ButtonA = "1", LeftThumbAxisX = "a1", RightThumbAxisY = "a-2", ForceEnable = "1", MouseLeftThumbSmoothing = "0" };
			Assert.AreNotEqual(checksum, nought.CleanAndGetCheckSum(), "No smoothing, which is not the default, was taken for the default.");
		}

		static void Set(PadSetting ps, string name, string value)
		{
			typeof(PadSetting).GetProperty(name).SetValue(ps, value, null);
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical")]
		[Description("Position at its defaults moves the stick as the engine's own reading of a mouse does, past the ends and back")]
		public void Position_is_the_engines_own_reading()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position });
			var ud = new UserDevice { DiRelativeAxisMask = 0x1 };
			var read = new SourceState();
			var into = new SourceState();
			var totals = new[] { 5000, 5000 + 1024, 5000 + 3000, 5000 + 9000, 5000 + 9000 - 1024, 5000 - 4000, 5000 - 3500 };
			for (var i = 0; i < totals.Length; i++)
			{
				read.Axis[0] = totals[i];
				DInputHelper.ToMouseState(ud, read, into, i);
				var value = Pass(stick, totals[i], i);
				Assert.IsTrue(Math.Abs(value - into.Axis[0]) <= 32, string.Format("At {0} counts the page reads {1}, the engine {2}.", totals[i], value, into.Axis[0]));
			}
		}

		[TestMethod, TestCategory("mapping")]
		[Description("Position with Back to centre returns to the centre when the mouse stops; with sensitivity it reaches the end sooner")]
		public void Position_returns_and_scales()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, ReturnMs = 100, SensitivityX = 200 });
			Pass(stick, 0, 0);
			var moved = Pass(stick, 512, 1);
			Assert.IsTrue(moved > 48000, "512 counts at 200 % is not half the stick: " + moved);
			var later = 0;
			for (var ms = 2; ms <= 800; ms++)
				later = Pass(stick, 512, ms);
			Assert.IsTrue(Math.Abs(later - Centre) < 50, "The stick did not go back to the centre: " + later);
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical")]
		[Description("Speed follows how fast the mouse moves, from reports that arrive in bursts, and returns to the centre when it stops")]
		public void Speed_follows_the_speed_and_returns()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Speed });
			var total = 0;
			var value = 0;
			// 4,000 counts a second, reported 32 counts every 8 ms, read every millisecond.
			for (var ms = 0; ms <= 400; ms++)
			{
				if (ms % 8 == 0)
					total += 32;
				value = Pass(stick, total, ms);
			}
			Assert.IsTrue(value > Centre + 0.85 * 32767, "4,000 counts a second is not nearly the whole stick at 100 %: " + value);
			for (var ms = 401; ms <= 650; ms++)
				value = Pass(stick, total, ms);
			Assert.IsTrue(Math.Abs(value - Centre) < 500, "The stick did not return to the centre when the mouse stopped: " + value);
			// Back the other way, at half the speed: half the stick, the other side.
			for (var ms = 651; ms <= 1100; ms++)
			{
				if (ms % 8 == 0)
					total -= 16;
				value = Pass(stick, total, ms);
			}
			Assert.IsTrue(Math.Abs(value - (Centre - 0.49 * 32767)) < 0.08 * 32767, "Half the speed back is not half the stick back: " + value);
		}

		[TestMethod, TestCategory("mapping")]
		[Description("Screen follows the pointer from the middle of its screen, half the screen's height being the whole stick")]
		public void Screen_follows_the_pointer()
		{
			var read = MouseStick.ReadScreen;
			try
			{
				var point = new ScreenPoint { X = 960 + 270, Y = 540 - 540, CentreX = 960, CentreY = 540, Half = 540 };
				MouseStick.ReadScreen = () => point;
				var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Screen, SmoothingMs = 0 });
				stick.BeginPass(null);
				Assert.IsTrue(Math.Abs(stick.Value(0, 0, 1, Ms(1)) - (Centre + 16384)) < 20, "A quarter screen across is not half the stick.");
				Assert.AreEqual(0, stick.Value(1, 0, 1, Ms(1)), "The top of the screen is not the stick fully up.");
			}
			finally
			{
				MouseStick.ReadScreen = read;
			}
		}

		[TestMethod, TestCategory("mapping")]
		[Description("Screen turned on by a button takes the pointer's place then as its centre, as a stick on a phone starts where the finger lands")]
		public void Screen_held_starts_where_the_pointer_is()
		{
			var read = MouseStick.ReadScreen;
			try
			{
				var point = new ScreenPoint { X = 1500, Y = 300, CentreX = 960, CentreY = 540, Half = 540 };
				MouseStick.ReadScreen = () => point;
				var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Screen, SmoothingMs = 0, Active = MouseActive.HeldCentre, Button = 1 });
				stick.BeginPass(Buttons(true));
				Assert.AreEqual(Centre, stick.Value(0, 0, 1, Ms(1)), "The pointer where the button was pressed is not the centre.");
				point.X = 1500 + 270;
				stick.BeginPass(Buttons(true));
				Assert.IsTrue(Math.Abs(stick.Value(0, 0, 1, Ms(2)) - (Centre + 16384)) < 20, "A quarter screen from where it started is not half the stick.");
				stick.BeginPass(Buttons(false));
				Assert.AreEqual(Centre, stick.Value(0, 0, 1, Ms(3)), "Let go, the stick did not return to the centre.");
			}
			finally
			{
				MouseStick.ReadScreen = read;
			}
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical")]
		[Description("While held, then centre: the mouse moves the stick only while the button is held, from the centre each time, and back to it after")]
		public void Held_then_centre_steers_only_while_held()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.HeldCentre, Button = 1 });
			Pass(stick, 0, 0);
			Assert.AreEqual(Centre, Pass(stick, 1024, 1), "The mouse moved the stick with the button let go.");
			Assert.AreEqual(Centre, Pass(stick, 1024, 2, true), "Pressed, the stick did not start from the centre.");
			Assert.IsTrue(Math.Abs(Pass(stick, 2048, 3, true) - 49151) < 2, "Held, the mouse did not move the stick.");
			Assert.AreEqual(Centre, Pass(stick, 2048, 4), "Let go, the stick did not return to the centre.");
			Assert.AreEqual(Centre, Pass(stick, 2048, 5, true), "Pressed again, the stick did not start from the centre.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("While held, then stay: let go, the stick stays where it was, and carries on from there when held again")]
		public void Held_then_stay_keeps_the_stick()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.HeldStay, Button = 1 });
			Pass(stick, 0, 0, true);
			var held = Pass(stick, 1024, 1, true);
			Assert.AreEqual(held, Pass(stick, 3000, 2), "Let go, the stick moved.");
			Assert.IsTrue(Pass(stick, 3000 + 1024, 3, true) > held, "Held again, it did not carry on from where it stayed.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("The button turns it on and off: one press on, the next off, and off is the centre")]
		public void Toggle_turns_on_and_off()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.Toggle, Button = 1 });
			Pass(stick, 0, 0);
			Assert.AreEqual(Centre, Pass(stick, 1024, 1), "Off before the first press, the mouse moved the stick.");
			Pass(stick, 1024, 2, true);
			Assert.IsTrue(stick.IsActive, "A press did not turn it on.");
			Assert.IsTrue(Pass(stick, 2048, 3) > Centre + 10000, "On after the press, the mouse did not move the stick.");
			Pass(stick, 2048, 4, true);
			Assert.IsFalse(stick.IsActive, "A second press did not turn it off.");
			Assert.AreEqual(Centre, Pass(stick, 3000, 5), "Off, the stick is not at the centre.");
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical")]
		[Description("Wheel, held: the stick stays where the mouse put it, with nothing pulling it to the centre, whatever Back to centre is set to")]
		public void Wheel_held_stays_where_the_mouse_put_it()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Wheel, ReturnMs = 100, Active = MouseActive.HeldCentre, Button = 1 });
			Pass(stick, 0, 0, true);
			var turned = Pass(stick, 1024, 1, true);
			Assert.IsTrue(Math.Abs(turned - 49151) < 2, "Held, the mouse did not turn the wheel: " + turned);
			var later = 0;
			for (var ms = 2; ms <= 800; ms++)
				later = Pass(stick, 1024, ms, true);
			Assert.AreEqual(turned, later, "Held still, the wheel was pulled towards the centre.");
		}

		[TestMethod, TestCategory("mapping"), TestCategory("critical")]
		[Description("Wheel, let go: the stick goes back to the centre over the Back to centre time, not at once, and is held again where it is")]
		public void Wheel_let_go_returns_over_its_time()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Wheel, ReturnMs = 200, Active = MouseActive.HeldCentre, Button = 1 });
			Pass(stick, 0, 0, true);
			var turned = Pass(stick, 2048, 1, true) - Centre;
			var soon = Pass(stick, 2048, 11) - Centre;
			Assert.IsTrue(soon > turned * 0.9 && soon < turned, "10 ms after the wheel was let go it is at " + soon + " of " + turned + ": not on its way back over 200 ms.");
			var atTime = 0;
			for (var ms = 12; ms <= 201; ms++)
				atTime = Pass(stick, 2048, ms) - Centre;
			Assert.IsTrue(Math.Abs(atTime - turned / Math.E) < turned * 0.05, "At the Back to centre time the wheel is at " + atTime + " of " + turned + ", not as far back as a timed return goes.");
			var held = Pass(stick, 2048, 202, true) - Centre;
			Assert.IsTrue(Math.Abs(held - atTime) < turned * 0.02, "Held again on its way back, the wheel was not taken where it was: " + held + ".");
			var end = 0;
			for (var ms = 203; ms <= 4000; ms++)
				end = Pass(stick, 2048, ms);
			Assert.AreEqual(Centre, end, "Let go, the wheel did not reach the centre.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("Wheel with Back to centre at 0: let go, the stick is at the centre at once")]
		public void Wheel_with_no_return_time_centres_at_once()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Wheel, ReturnMs = 0, Active = MouseActive.HeldCentre, Button = 1 });
			Pass(stick, 0, 0, true);
			Assert.IsTrue(Pass(stick, 2048, 1, true) > Centre + 10000, "Held, the mouse did not turn the wheel.");
			Assert.AreEqual(Centre, Pass(stick, 2048, 2), "Let go with no Back to centre time, the wheel did not centre at once.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("A Wheel style saved by this program is read back as Wheel, and an unknown style below it as Wheel; the value is below nought, which an older program reads as Position")]
		public void Wheel_is_read_back_and_falls_back_to_position()
		{
			Assert.AreEqual(MouseStyle.Wheel, MouseStickSettings.From(new PadSetting { MouseLeftThumbStyle = ((int)MouseStyle.Wheel).ToString() }, false).Style);
			Assert.IsTrue((int)MouseStyle.Wheel < (int)MouseStyle.Position,
				"An older program keeps a style between Position and Screen, so a Wheel saved above Screen would be read there as Screen.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("A device counting again from somewhere else, as when it is taken again, moves nothing")]
		public void A_restart_of_the_count_moves_nothing()
		{
			var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, SensitivityX = 200 });
			stick.BeginPass(null);
			stick.Value(0, 100, 1, Ms(0));
			stick.BeginPass(null);
			Assert.AreEqual(Centre, stick.Value(0, 900000, 2, Ms(1)), "A total from a new count was read as a movement.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("The routing makes a processor for each stick its Mouse page sets, and none for a page at its defaults")]
		public void The_routing_makes_one_for_each_stick_set()
		{
			var ud = new UserDevice { InstanceGuid = Guid.NewGuid(), CapType = (int)DeviceType.Mouse, IsOnline = true };
			var plain = new PadSetting { LeftThumbAxisX = "a1", PadSettingChecksum = Guid.NewGuid() };
			Assert.IsNull(Routing(ud, plain).RowMouse[0], "A page at its defaults made a processor.");
			var speed = new PadSetting { LeftThumbAxisX = "a1", MouseRightThumbStyle = "1", PadSettingChecksum = Guid.NewGuid() };
			var sticks = Routing(ud, speed).RowMouse[0];
			Assert.IsNotNull(sticks);
			Assert.IsNull(sticks[0], "The left stick, at its defaults, got a processor.");
			Assert.AreEqual(MouseStyle.Speed, sticks[1].Settings.Style);
		}

		static DeviceRouting Routing(UserDevice ud, PadSetting ps)
		{
			var row = new UserSetting { InstanceGuid = ud.InstanceGuid, FileName = Game.FileName, MapTo = (int)MapTo.Controller1, IsEnabled = true, PadSettingChecksum = ps.PadSettingChecksum };
			return DeviceRouting.Build(Game, new[] { row }, new[] { ps }, new[] { ud });
		}

		[TestMethod, TestCategory("mapping"), TestCategory("engine")]
		[Description("Through the engine: the mouse's X on both sticks, the left at its defaults reading the position as before, the right in Speed")]
		public void The_engine_reads_each_stick_in_its_style()
		{
			var convert = EngineSteps.UpdateXiStates(new DInputHelper());
			var ud = new UserDevice
			{
				InstanceGuid = Guid.NewGuid(), CapType = (int)DeviceType.Mouse, JoState = new JoystickState(),
				SourceState = new SourceState(), SourceStateRead = new SourceState(), OriginSourceStateTime = 7,
			};
			ud.IsOnline = true;
			ud.DiRelativeAxisMask = SourceState.TrustedRelativeMask(ud.CapType, 0x1);
			var ps = new PadSetting { LeftThumbAxisX = "a1", RightThumbAxisX = "a1", MouseRightThumbStyle = "1", PadSettingChecksum = Guid.NewGuid() };
			var routing = Routing(ud, ps);
			var row = routing.Rows[0];
			// The engine's own position reading, a quarter of the way right, which the left stick shows as it is.
			ud.SourceState.Axis[0] = 49152;
			var total = 0;
			var watch = Stopwatch.StartNew();
			// About 4,000 counts a second for 300 ms.
			while (watch.ElapsedMilliseconds < 300)
			{
				total += 20;
				ud.SourceStateRead.Axis[0] = total;
				convert(routing);
				Thread.Sleep(5);
			}
			var moving = row.XiState;
			Assert.IsTrue(moving.LeftThumbX > 12000 && moving.LeftThumbX < 20000, "The left stick, at its defaults, does not read the engine's position: " + moving.LeftThumbX);
			// What the counts came to, whatever the PC's sleeps took: the stick is that share of 4,096 counts a second.
			var expected = Math.Min(1, total / watch.Elapsed.TotalSeconds / MouseStick.SpeedCounts) * 32767;
			Assert.IsTrue(moving.RightThumbX > expected * 0.6 && moving.RightThumbX < expected * 1.4 + 2000,
				string.Format("The right stick in Speed reads {0} for a speed that is {1:0} of the stick.", moving.RightThumbX, expected));
			watch.Restart();
			while (watch.ElapsedMilliseconds < 300)
			{
				convert(routing);
				Thread.Sleep(5);
			}
			Assert.IsTrue(Math.Abs((int)row.XiState.RightThumbX) < 1500, "The right stick did not return when the mouse stopped: " + row.XiState.RightThumbX);
		}

		[TestMethod, TestCategory("mapping"), TestCategory("engine")]
		[Description("Through the engine: a formula on a mouse axis reads what the plain mapping reads, in every style and with the Mouse page at its defaults: =a1 is Axis 1, =a1*2 twice it and =a1*0.5 half it up to the stick's ends, =-a1*2 twice it the other way")]
		public void A_formula_on_a_mouse_axis_reads_what_its_plain_mapping_reads()
		{
			var screen = MouseStick.ReadScreen;
			var faults = new List<string>();
			try
			{
				var pointer = 0;
				MouseStick.ReadScreen = () => new ScreenPoint { X = pointer, Half = 1000 };
				// The page at its defaults, then Position, Speed, Screen and Wheel.
				foreach (var style in new[] { null, "0", "1", "2", "-1" })
					foreach (var formula in new[] { "=a1", "=a1*2", "=a1*0.5", "=-a1*2" })
					{
						var factor = formula == "=a1" ? 1 : formula == "=a1*2" ? 2 : formula == "=a1*0.5" ? 0.5 : -2;
						var convert = EngineSteps.UpdateXiStates(new DInputHelper());
						var ud = new UserDevice
						{
							InstanceGuid = Guid.NewGuid(), CapType = (int)DeviceType.Mouse, JoState = new JoystickState(),
							SourceState = new SourceState(), SourceStateRead = new SourceState(), OriginSourceStateTime = 7,
						};
						ud.IsOnline = true;
						ud.DiRelativeAxisMask = SourceState.TrustedRelativeMask(ud.CapType, 0x1);
						// The plain mapping on the left stick and the formula on the right, each with a processor of its own set alike, fed
						// the same counts at the same moment.
						var ps = new PadSetting { LeftThumbAxisX = "a1", RightThumbAxisX = formula, PadSettingChecksum = Guid.NewGuid() };
						if (style != null)
						{
							ps.MouseLeftThumbStyle = ps.MouseRightThumbStyle = style;
							// Position at its defaults makes no processor; a sensitivity of its own makes one.
							ps.MouseLeftThumbSensitivityX = ps.MouseRightThumbSensitivityX = "150";
						}
						var routing = Routing(ud, ps);
						var row = routing.Rows[0];
						var total = 0;
						pointer = 0;
						for (var pass = 0; pass < 80; pass++)
						{
							// Right for 50 passes, then still.
							if (pass < 50)
							{
								total += 20;
								pointer += 15;
								// The engine's own position of the mouse, which a page at its defaults reads.
								ud.SourceState.Axis[0] = Math.Min(65535, 32768 + 600 * (pass + 1));
							}
							ud.SourceStateRead.Axis[0] = total;
							convert(routing);
							var plain = (int)row.XiState.LeftThumbX;
							var read = (int)row.XiState.RightThumbX;
							var expected = (int)Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(plain * factor)));
							if (Math.Abs(read - expected) > 2 + 2 * Math.Abs(factor))
							{
								faults.Add(string.Format("{0}, {1}, pass {2}: Axis 1 reads {3}, the formula {4}, not {5}.",
									style == null ? "defaults" : "style " + style, formula, pass, plain, read, expected));
								break;
							}
							Thread.Sleep(5);
						}
					}
			}
			finally
			{
				MouseStick.ReadScreen = screen;
			}
			Assert.AreEqual(0, faults.Count, string.Join(Environment.NewLine, faults));
		}

		/// <summary>A mouse as the engine holds it, its controls in <paramref name="moving"/> reporting movement.</summary>
		static UserDevice NewMouse(int moving)
		{
			var ud = new UserDevice
			{
				InstanceGuid = Guid.NewGuid(), CapType = (int)DeviceType.Mouse, JoState = new JoystickState(),
				SourceState = new SourceState(), SourceStateRead = new SourceState(), OriginSourceStateTime = 7,
			};
			ud.IsOnline = true;
			ud.DiRelativeAxisMask = SourceState.TrustedRelativeMask(ud.CapType, moving);
			return ud;
		}

		[TestMethod, TestCategory("mapping"), TestCategory("engine")]
		[Description("Through the engine: on one stick, a moving axis read across and up and down is styled once, by its first reader, and the other reads that value")]
		public void Within_a_stick_the_first_reader_of_a_moving_axis_wins()
		{
			var convert = EngineSteps.UpdateXiStates(new DInputHelper());
			var ud = NewMouse(0x1);
			// Up and down four times as sensitive as across: styled on its own, it would lean further.
			var ps = new PadSetting
			{
				LeftThumbAxisX = "a1", LeftThumbAxisY = "a1", MouseLeftThumbStyle = "1",
				MouseLeftThumbSensitivityX = "50", MouseLeftThumbSensitivityY = "200", PadSettingChecksum = Guid.NewGuid(),
			};
			var routing = Routing(ud, ps);
			var row = routing.Rows[0];
			var total = 0;
			for (var pass = 0; pass < 40; pass++)
			{
				total += 20;
				ud.SourceStateRead.Axis[0] = total;
				convert(routing);
				Thread.Sleep(5);
			}
			var x = Math.Abs((int)row.XiState.LeftThumbX);
			var y = Math.Abs((int)row.XiState.LeftThumbY);
			Assert.IsTrue(x > 3000, "The stick does not lean across: " + x);
			Assert.AreEqual(x, y, 2, "Up and down did not read the value across styled the axis to.");
		}

		[TestMethod, TestCategory("mapping"), TestCategory("engine")]
		[Description("Through the engine: a formula naming two moving axes styles the first, and the second reads the engine's own position; =a1*a1 styles a1 once")]
		public void A_formula_styles_the_first_moving_axis_it_names()
		{
			foreach (var formula in new[] { "=a1+a2", "=a1*a1" })
			{
				var convert = EngineSteps.UpdateXiStates(new DInputHelper());
				var ud = NewMouse(0x3);
				var ps = new PadSetting
				{
					LeftThumbAxisX = "a1", RightThumbAxisX = formula, MouseLeftThumbStyle = "1", MouseRightThumbStyle = "1",
					PadSettingChecksum = Guid.NewGuid(),
				};
				var routing = Routing(ud, ps);
				var row = routing.Rows[0];
				// The second axis in the middle of the engine's own position while its counts run fast: styled, it would lean.
				ud.SourceState.Axis[1] = 32768;
				var total = 0;
				var other = 0;
				for (var pass = 0; pass < 40; pass++)
				{
					total += 20;
					other += 500;
					ud.SourceStateRead.Axis[0] = total;
					ud.SourceStateRead.Axis[1] = other;
					convert(routing);
					var plain = row.XiState.LeftThumbX / 32767.0;
					var expected = (formula == "=a1+a2" ? plain : plain * plain) * 32767;
					Assert.AreEqual(expected, row.XiState.RightThumbX, 6, formula + " at pass " + pass + ", with Axis 1 at " + row.XiState.LeftThumbX + ".");
					Thread.Sleep(5);
				}
			}
		}

		[TestMethod, TestCategory("mapping"), TestCategory("engine")]
		[Description("Through the engine, the setup Help gives for GTA: the mouse's axes on both sticks, the left in Position while button 1 is held, the right in Speed, each stick in its own style")]
		public void The_same_mouse_axes_drive_both_sticks_each_in_its_style()
		{
			var convert = EngineSteps.UpdateXiStates(new DInputHelper());
			var ud = NewMouse(0x3);
			var ps = new PadSetting
			{
				LeftThumbAxisX = "a1", LeftThumbAxisY = "a2", RightThumbAxisX = "a1", RightThumbAxisY = "a2",
				MouseLeftThumbStyle = "0", MouseLeftThumbActive = "1", MouseLeftThumbButton = "1", MouseRightThumbStyle = "1",
				PadSettingChecksum = Guid.NewGuid(),
			};
			var routing = Routing(ud, ps);
			var row = routing.Rows[0];
			var total = 0;
			Action<int, bool, bool> run = (passes, held, moving) =>
			{
				for (var pass = 0; pass < passes; pass++)
				{
					if (moving)
						total += 60;
					ud.SourceState.Buttons[0] = held;
					ud.SourceStateRead.Axis[0] = total;
					convert(routing);
					Thread.Sleep(5);
				}
			};
			// Held and moved right: the left stick steers, and the right turns the camera as the mouse moves.
			run(40, true, true);
			Assert.IsTrue(row.XiState.LeftThumbX > 10000, "Held and moved, the left stick in Position did not steer: " + row.XiState.LeftThumbX);
			Assert.IsTrue(row.XiState.RightThumbX > 10000, "Moving, the right stick in Speed did not turn: " + row.XiState.RightThumbX);
			// Let go and moving on: the left stick is back at the centre, the right still turns.
			run(20, false, true);
			Assert.IsTrue(Math.Abs((int)row.XiState.LeftThumbX) < 1000, "Let go, the left stick did not return: " + row.XiState.LeftThumbX);
			Assert.IsTrue(row.XiState.RightThumbX > 10000, "Moving, the right stick stopped turning: " + row.XiState.RightThumbX);
			// Stopped: the right stick returns too.
			run(40, false, false);
			Assert.IsTrue(Math.Abs((int)row.XiState.RightThumbX) < 1500, "Stopped, the right stick did not return: " + row.XiState.RightThumbX);
		}

		[TestMethod, TestCategory("mapping")]
		[Description("The page's lists load the value a preset stores, and are lists of choices, as the settings manager knows them")]
		public void The_page_lists_load_the_stored_choice()
		{
			Assert.IsTrue(SettingName.IsMouseChoice(SettingName.MouseLeftThumbStyle));
			Assert.IsTrue(SettingName.IsMouseChoice(SettingName.MouseRightThumbActive));
			Assert.IsTrue(SettingName.IsMouseChoice(SettingName.MouseRightThumbButton));
			Assert.IsFalse(SettingName.IsMouseChoice(SettingName.MouseLeftThumbSmoothing));
			Assert.IsFalse(SettingName.IsMouseChoice(SettingName.LeftThumbButton), "A mapping box was taken for a mouse list.");
			using (var page = new MouseStickUserControl())
			{
				SettingsManager.Current.LoadSetting(page.StyleComboBox, SettingName.MouseLeftThumbStyle, "2");
				Assert.AreEqual("2", ((KeyValuePair)page.StyleComboBox.SelectedItem).Value);
				SettingsManager.Current.LoadSetting(page.ButtonComboBox, SettingName.MouseLeftThumbButton, "3");
				StringAssert.StartsWith(page.ButtonComboBox.GetItemText(page.ButtonComboBox.SelectedItem), "Button 3");
				Assert.IsFalse(page.ButtonComboBox.Enabled, "The button is not greyed out while Active is Always.");
				SettingsManager.Current.LoadSetting(page.ActiveComboBox, SettingName.MouseLeftThumbActive, "1");
				Assert.IsTrue(page.ButtonComboBox.Enabled, "The button is greyed out while a button turns the mouse on.");
				// The tuning values are sliders, as on the stick pages: a stored value loads, and one past the end stops there.
				SettingsManager.Current.LoadSetting(page.SensitivityXTrackBar, SettingName.MouseLeftThumbSensitivityX, "150");
				Assert.AreEqual(150, page.SensitivityXTrackBar.Value);
				SettingsManager.Current.LoadSetting(page.ReturnTrackBar, SettingName.MouseLeftThumbReturn, "5000");
				Assert.AreEqual(page.ReturnTrackBar.Maximum, page.ReturnTrackBar.Value, "A time past the slider's end did not stop at the end.");
				// The style loaded above is Screen, which smooths and has no way back to the centre of its own.
				Assert.IsTrue(page.SmoothingTrackBar.Enabled, "Smoothing is greyed out in Screen.");
				Assert.IsFalse(page.ReturnTrackBar.Enabled, "Back to centre is not greyed out in Screen.");
			}
		}

		[TestMethod, TestCategory("mapping")]
		[Description("A stored button is a number for a device's button, K and a virtual-key code for a keyboard key, and anything else is none")]
		public void A_stored_key_is_read_and_a_button_still_is()
		{
			Func<string, string> read = text =>
			{
				int button, key;
				MouseStickSettings.ParseButton(text, out button, out key);
				return button + "/" + key;
			};
			Assert.AreEqual("0/32", read("K32"));
			Assert.AreEqual("0/70", read("K70"));
			Assert.AreEqual("3/0", read("3"));
			Assert.AreEqual("0/0", read("0"));
			Assert.AreEqual("0/0", read("junk"));
			Assert.AreEqual("0/0", read("K"));
			Assert.AreEqual("0/0", read("K0"));
			Assert.AreEqual("0/0", read("K-5"));
			Assert.AreEqual("0/0", read(null));
			Assert.AreEqual("0/254", read("K999"), "A code past the last key did not stop at the end.");
			Assert.AreEqual("K32", MouseStickSettings.KeyText(32));
			var keyed = MouseStickSettings.From(new PadSetting { MouseLeftThumbActive = "1", MouseLeftThumbButton = "K70" }, false);
			Assert.AreEqual(70, keyed.Key);
			Assert.AreEqual(0, keyed.Button);
			var pressed = MouseStickSettings.From(new PadSetting { MouseRightThumbActive = "1", MouseRightThumbButton = "3" }, true);
			Assert.AreEqual(3, pressed.Button);
			Assert.AreEqual(0, pressed.Key);
			Assert.IsNull(MouseStickSettings.From(new PadSetting { MouseLeftThumbButton = "K32" }, false), "A key nothing uses made a processor.");
		}

		[TestMethod, TestCategory("mapping")]
		[Description("A held keyboard key turns the stick on, held or toggled, is read only while a button is wanted, and a device's button does not")]
		public void A_key_turns_the_stick_on_and_off()
		{
			var held = false;
			var reads = 0;
			var asked = 0;
			var was = MouseStick.ReadKey;
			MouseStick.ReadKey = key =>
			{
				reads++;
				asked = key;
				return held;
			};
			try
			{
				var stick = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.HeldCentre, Key = 32 });
				stick.BeginPass(Buttons(false));
				Assert.IsFalse(stick.IsActive, "On with the key up.");
				Assert.AreEqual(32, asked);
				held = true;
				stick.BeginPass(Buttons(false));
				Assert.IsTrue(stick.IsActive, "The key held did not turn it on.");
				held = false;
				stick.BeginPass(Buttons(true));
				Assert.IsFalse(stick.IsActive, "A device's button turned on a stick set to a key.");
				var toggle = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.Toggle, Key = 70 });
				toggle.BeginPass(null);
				held = true;
				toggle.BeginPass(null);
				Assert.IsTrue(toggle.IsActive, "A key press did not turn it on.");
				toggle.BeginPass(null);
				Assert.IsTrue(toggle.IsActive, "Holding the key turned it off again.");
				held = false;
				toggle.BeginPass(null);
				held = true;
				toggle.BeginPass(null);
				Assert.IsFalse(toggle.IsActive, "A second key press did not turn it off.");
				reads = 0;
				var always = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.Always, Key = 32 });
				always.BeginPass(Buttons(false));
				Assert.IsTrue(always.IsActive);
				Assert.AreEqual(0, reads, "A stick that is always on read a key.");
				var button = new MouseStick(new MouseStickSettings { Style = MouseStyle.Position, Active = MouseActive.HeldCentre, Button = 1 });
				button.BeginPass(Buttons(true));
				Assert.IsTrue(button.IsActive, "A device's button no longer turns it on.");
				Assert.AreEqual(0, reads, "A stick set to a button read a key.");
			}
			finally
			{
				MouseStick.ReadKey = was;
			}
		}

		static WinForms.Message Press(IntPtr window, int message, long wParam = 0, long lParam = 0)
		{
			return WinForms.Message.Create(window, message, (IntPtr)wParam, (IntPtr)lParam);
		}

		/// <summary>The colour the theme lights a drop-down list in, or empty: what the list shows.</summary>
		static System.Drawing.Color Lit(WinForms.ComboBox box)
		{
			return (System.Drawing.Color)typeof(JocysCom.ClassLibrary.Controls.Themes.FormsTheme)
				.GetMethod("LitFace", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
				.Invoke(null, new object[] { box });
		}

		[TestMethod, TestCategory("ui")]
		[Description("Record lights the Button list red and chooses the next mouse button or keyboard key in it, keeps one key item, skips a held key's repeats, and a second click or turning the stick always on cancels")]
		public void Record_chooses_a_button_or_a_key_in_the_list()
		{
			using (var form = new WinForms.Form { StartPosition = WinForms.FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), ShowInTaskbar = false })
			using (var stick = new MouseStickUserControl())
			{
				form.Controls.Add(stick);
				form.Show();
				WinForms.Application.DoEvents();
				Assert.IsFalse(stick.RecordButton.Enabled, "Record is enabled while Active is Always.");
				stick.ActiveComboBox.SelectedIndex = 1;
				Assert.IsTrue(stick.RecordButton.Enabled, "Record is greyed out while a button turns the mouse on.");
				var changes = 0;
				stick.SettingsChanged += (s, e) => changes++;
				Assert.IsTrue(Lit(stick.ButtonComboBox).IsEmpty, "The Button list is lit before Record is clicked.");
				stick.RecordButton.PerformClick();
				Assert.IsTrue(stick.IsRecording);
				Assert.AreEqual(PadControlImager.LightColor(NavImageType.Record).ToArgb(), Lit(stick.ButtonComboBox).ToArgb(),
					"The Button list is not lit red while it waits for a press.");
				// A press on the Record button itself is the button's, not a choice.
				var own = Press(stick.RecordButton.Handle, 0x201);
				Assert.IsFalse(stick.Record(ref own));
				Assert.IsTrue(stick.IsRecording);
				// The Enter that pressed Record may still be held: its repeats are not a press.
				var repeat = Press(form.Handle, 0x100, 13, 1L << 30);
				Assert.IsTrue(stick.Record(ref repeat), "A held key's repeat reached the page while recording.");
				Assert.IsTrue(stick.IsRecording, "A held key's repeat was taken as a press.");
				var right = Press(form.Handle, 0x204);
				Assert.IsTrue(stick.Record(ref right), "A mouse button pressed was not taken.");
				Assert.IsFalse(stick.IsRecording);
				Assert.AreEqual(2, stick.ReadSettings().Button);
				Assert.IsTrue(Lit(stick.ButtonComboBox).IsEmpty, "The Button list stays lit once the press is taken.");
				Assert.IsTrue(changes > 0, "Choosing a button raised no change.");
				var other = Press(form.Handle, 0x204);
				Assert.IsFalse(stick.Record(ref other), "A press was taken while not recording.");
				stick.RecordButton.PerformClick();
				var space = Press(form.Handle, 0x100, 32);
				Assert.IsTrue(stick.Record(ref space), "A key pressed was not taken.");
				Assert.AreEqual(7, stick.ButtonComboBox.Items.Count);
				Assert.AreEqual("K32", ((KeyValuePair)stick.ButtonComboBox.SelectedItem).Value);
				Assert.AreEqual("Key Space", stick.ButtonComboBox.GetItemText(stick.ButtonComboBox.SelectedItem));
				Assert.AreEqual(32, stick.ReadSettings().Key);
				Assert.AreEqual(0, stick.ReadSettings().Button);
				stick.RecordButton.PerformClick();
				var f = Press(form.Handle, 0x104, 70);
				Assert.IsTrue(stick.Record(ref f));
				Assert.AreEqual(7, stick.ButtonComboBox.Items.Count, "A second key made a second key item.");
				Assert.AreEqual(70, stick.ReadSettings().Key);
				stick.RecordButton.PerformClick();
				var side = Press(form.Handle, 0x20B, 2 << 16);
				Assert.IsTrue(stick.Record(ref side));
				Assert.AreEqual(5, stick.ReadSettings().Button);
				Assert.AreEqual(0, stick.ReadSettings().Key);
				Assert.AreEqual(7, stick.ButtonComboBox.Items.Count, "The key item went with the button.");
				stick.RecordButton.PerformClick();
				var shift = Press(form.Handle, 0x100, 0x10, 0x2A << 16);
				stick.Record(ref shift);
				Assert.AreEqual(0xA0, stick.ReadSettings().Key, "The left Shift was not told from the right.");
				stick.RecordButton.PerformClick();
				var rightShift = Press(form.Handle, 0x100, 0x10, 0x36 << 16);
				stick.Record(ref rightShift);
				Assert.AreEqual(0xA1, stick.ReadSettings().Key);
				var before = stick.ReadSettings().Key;
				stick.RecordButton.PerformClick();
				stick.RecordButton.PerformClick();
				Assert.IsFalse(stick.IsRecording, "A second click did not cancel.");
				Assert.IsTrue(Lit(stick.ButtonComboBox).IsEmpty, "Cancelling left the Button list lit.");
				Assert.AreEqual(before, stick.ReadSettings().Key, "Cancelling changed the choice.");
				stick.RecordButton.PerformClick();
				stick.ActiveComboBox.SelectedIndex = 0;
				Assert.IsFalse(stick.IsRecording, "Active always did not stop the recording.");
				Assert.IsFalse(stick.RecordButton.Enabled);
				stick.ActiveComboBox.SelectedIndex = 1;
				stick.RecordButton.PerformClick();
				stick.Visible = false;
				Assert.IsFalse(stick.IsRecording, "Hiding the stick did not stop the recording.");
			}
		}

		[TestMethod, TestCategory("ui")]
		[Description("Record shows only the record dot, and a red stop square as wide while it records, each in its middle, on a square button as tall as the Button list, one gap after the list, with its right edge level with the value boxes', in both themes")]
		public void Record_is_a_square_dot_one_gap_after_the_list_and_level_with_the_values()
		{
			var faults = new List<string>();
			ButtonIconTest.OnEverySurface(new Func<WinForms.Control>[] { () => new MouseStickUserControl() }, (form, when) =>
			{
				var stick = (MouseStickUserControl)form.Controls[0];
				// As wide as the Mouse page's designer makes each stick: narrower, the lists' widest items do not fit.
				form.ClientSize = new System.Drawing.Size(JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Pixels(460), form.ClientSize.Height);
				stick.ActiveComboBox.SelectedIndex = 1;
				WinForms.Application.DoEvents();
				var record = stick.RecordButton;
				var list = stick.ButtonComboBox;
				Func<WinForms.Control, System.Drawing.Rectangle> place = c => stick.RectangleToClient(c.Parent.RectangleToScreen(c.Bounds));
				var gap = JocysCom.ClassLibrary.Controls.Themes.FormsTheme.Pixels(JocysCom.ClassLibrary.Controls.Themes.FormsTheme.ItemGap);
				var line = string.Format("{0}: Record {1}, Button list {2}, value box {3}, text '{4}'",
					when, place(record), place(list), place(stick.SensitivityXTextBox), record.Text);
				if (record.Text.Length > 0 || record.Image == null)
					faults.Add(line + ": not the record dot alone.");
				if (record.Width != record.Height || record.Height != list.Height)
					faults.Add(line + ": not square and as tall as the list.");
				if (place(record).Left - place(list).Right != gap)
					faults.Add(line + ": not one gap (" + gap + " px) after the list.");
				if (place(record).Right != place(stick.SensitivityXTextBox).Right)
					faults.Add(line + ": its right edge is not level with the value boxes'.");
				int dotPixels, squarePixels, againPixels;
				var dot = DrawnRed(record, out dotPixels);
				if (dot.IsEmpty)
					faults.Add(line + ": no red dot is drawn.");
				else if (!InMiddle(record, dot))
					faults.Add(string.Format("{0}: the dot is drawn at {1}, not in the middle.", line, dot));
				record.PerformClick();
				var square = DrawnRed(record, out squarePixels);
				// A square fills the corners a dot as wide leaves out: a quarter more red.
				if (!stick.IsRecording)
					faults.Add(line + ": clicking it did not record.");
				else if (square.Width != dot.Width || square.Height != dot.Height || squarePixels < dotPixels * 1.15)
					faults.Add(string.Format("{0}: no red stop square as wide as the dot is drawn while it records, but {1} red pixels round {2}, the dot {3} round {4}.",
						line, squarePixels, square, dotPixels, dot));
				else if (!InMiddle(record, square))
					faults.Add(string.Format("{0}: the stop square is drawn at {1}, not in the middle.", line, square));
				record.PerformClick();
				if (stick.IsRecording || DrawnRed(record, out againPixels) != dot || againPixels != dotPixels)
					faults.Add(line + ": clicking it again did not stop it and show the dot again.");
			});
			Assert.AreEqual(0, faults.Count, string.Join(Environment.NewLine, faults));
		}

		/// <summary>Where a control draws red, as the rectangle round it; empty where it draws none.</summary>
		/// <param name="control">The control.</param>
		/// <param name="count">How many of its pixels are red.</param>
		static System.Drawing.Rectangle DrawnRed(WinForms.Control control, out int count)
		{
			using (var drawn = new System.Drawing.Bitmap(control.Width, control.Height))
			{
				control.DrawToBitmap(drawn, new System.Drawing.Rectangle(System.Drawing.Point.Empty, drawn.Size));
				int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
				count = 0;
				for (var y = 0; y < drawn.Height; y++)
					for (var x = 0; x < drawn.Width; x++)
					{
						var p = drawn.GetPixel(x, y);
						if (p.R > 180 && p.R - p.G > 60 && p.R - p.B > 60)
						{
							count++;
							left = Math.Min(left, x);
							top = Math.Min(top, y);
							right = Math.Max(right, x);
							bottom = Math.Max(bottom, y);
						}
					}
				return right < 0 ? System.Drawing.Rectangle.Empty : System.Drawing.Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
			}
		}

		/// <summary>Whether a rectangle has as many pixels of a control on its left as on its right, and above as below.</summary>
		static bool InMiddle(WinForms.Control control, System.Drawing.Rectangle place)
		{
			return place.Left == control.Width - place.Right && place.Top == control.Height - place.Bottom;
		}

		[TestMethod, TestCategory("ui")]
		[Description("The Button list holds None and the mouse's five buttons; a stored keyboard key, or a stored button past the mouse's, loads into it as its one other item and is read back the same")]
		public void A_stored_key_loads_and_reads_back()
		{
			using (var stick = new MouseStickUserControl())
			{
				var names = new List<string>();
				foreach (var item in stick.ButtonComboBox.Items)
					names.Add(stick.ButtonComboBox.GetItemText(item));
				CollectionAssert.AreEqual(new[] { "None", "Button 1 (mouse left)", "Button 2 (mouse right)", "Button 3 (mouse middle)", "Button 4", "Button 5" },
					names, "The Button list does not hold None and the mouse's five buttons alone.");
				SettingsManager.Current.LoadSetting(stick.ButtonComboBox, SettingName.MouseLeftThumbButton, "12");
				Assert.AreEqual(7, stick.ButtonComboBox.Items.Count);
				Assert.AreEqual("Button 12", stick.ButtonComboBox.GetItemText(stick.ButtonComboBox.SelectedItem));
				Assert.AreEqual(12, stick.ReadSettings().Button, "A stored button past the mouse's was not kept.");
				SettingsManager.Current.LoadSetting(stick.ButtonComboBox, SettingName.MouseLeftThumbButton, "K70");
				Assert.AreEqual(7, stick.ButtonComboBox.Items.Count);
				Assert.AreEqual("K70", ((KeyValuePair)stick.ButtonComboBox.SelectedItem).Value);
				Assert.AreEqual(70, stick.ReadSettings().Key);
				Assert.AreEqual(0, stick.ReadSettings().Button);
				SettingsManager.Current.LoadSetting(stick.ButtonComboBox, SettingName.MouseLeftThumbButton, "3");
				Assert.AreEqual(3, stick.ReadSettings().Button);
				Assert.AreEqual(0, stick.ReadSettings().Key);
				SettingsManager.Current.LoadSetting(stick.ButtonComboBox, SettingName.MouseLeftThumbButton, "K32");
				Assert.AreEqual(7, stick.ButtonComboBox.Items.Count, "A second stored key made a second key item.");
				Assert.AreEqual("K32", ((KeyValuePair)stick.ButtonComboBox.SelectedItem).Value);
				SettingsManager.Current.LoadSetting(stick.ButtonComboBox, SettingName.MouseLeftThumbButton, "0");
				Assert.AreEqual(0, stick.ButtonComboBox.SelectedIndex);
				Assert.AreEqual(0, stick.ReadSettings().Key);
			}
		}
	}
}
