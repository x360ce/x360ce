// @under-test: App.v4/Controls/PadTabPages/General/PadControlImager.cs, App.v4/Controls/PadTabPages/General/XboxImageUserControl.cs, App.v4/Controls/PadTabPages/General/ControllerArt.cs, App.v4/Controls/PadTabPages/General/InputUserControl.cs, App.v4/Controls/PadControl.cs, App.v4/Common/NavImageType.cs
// @area: pad-images   @layer: unit
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using SharpDX.XInput;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.UiTree;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// A mapping lights its box beside the controller picture and its mark on the picture together, in one colour, by one
	/// rule that does not look at what the box holds: red while it is recorded, yellow while the pointer is on either, green
	/// while the controller is given something for the part, blue for a mark shown because the pointer is on the picture.
	/// </summary>
	[TestClass]
	public class PadLightsTest
	{
		public TestContext TestContext { get; set; }

		static readonly bool[] Both = { false, true };

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Red (recording) outranks yellow (the pointer or a dragged chip is over), yellow outranks green (the part is active) and green outranks blue (the default), in every combination")]
		public void Recording_outranks_the_pointer_and_the_pointer_outranks_movement()
		{
			foreach (var recording in Both)
				foreach (var pointed in Both)
					foreach (var moving in Both)
						foreach (var normal in Both)
						{
							NavImageType? expected = null;
							if (normal)
								expected = NavImageType.Normal;
							if (moving)
								expected = NavImageType.Active;
							if (pointed)
								expected = NavImageType.Over;
							if (recording)
								expected = NavImageType.Record;
							var light = PadControlImager.Light(recording, pointed, moving, normal);
							Assert.AreEqual(expected, light, string.Format("Recording {0}, pointed {1}, moving {2}, normal {3}.", recording, pointed, moving, normal));
						}
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The lights are red #FF6666, yellow #FFCC66, green #33CC66 and blue #6699FF in both themes, each a colour of its own, with black text on each readable")]
		public void Lights_are_alike_in_both_themes()
		{
			var light = new Dictionary<NavImageType, string>
			{
				{ NavImageType.Record, "#FF6666" }, { NavImageType.Over, "#FFCC66" }, { NavImageType.Active, "#33CC66" }, { NavImageType.Normal, "#6699FF" },
			};
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
					{
						FormsTheme.SetTheme(theme);
						var colours = light.Keys.ToDictionary(x => x, PadControlImager.LightColor);
						foreach (var pair in colours)
						{
							var expected = ColorTranslator.FromHtml(light[pair.Key]);
							Assert.AreEqual(expected.ToArgb(), pair.Value.ToArgb(), theme + ": " + pair.Key + " is not " + ColorTranslator.ToHtml(expected) + ".");
							if (pair.Key == NavImageType.Normal)
								continue;
							var contrast = TextColourTest.Contrast(FormsTheme.LightPalette["ForegroundBlack"], pair.Value);
							TestContext.WriteLine("{0} {1}: {2}, black text {3:0.0}:1", theme, pair.Key, ColorTranslator.ToHtml(pair.Value), contrast);
							Assert.IsTrue(contrast >= 4.5, theme + ": the text of a box lit " + pair.Key + " has a contrast of " + contrast.ToString("0.0") + ".");
						}
						Assert.AreEqual(colours.Count, colours.Values.Select(x => x.ToArgb()).Distinct().Count(), theme + ": two states share a colour.");
					}
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The pointer on a mapping box lights the box and its mark on the controller picture yellow, the pointer on the mark lights the mark and its box yellow, and the pointer gone puts both back, in both themes")]
		public void The_pointer_on_a_box_or_its_mark_lights_both()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var a = Box(pad, MapCode.ButtonA);
				var b = Box(pad, MapCode.ButtonB);
				using (var bare = PadGeometryTest.Draw(picture))
				{
					Ui.Hover(a, new Point(a.Width / 2, a.Height / 2));
					AssertLit(where + "The pointer on the A box", pad, picture, MapCode.ButtonA, NavImageType.Over);
					AssertUnlit(where + "The pointer on the A box", pad, picture, bare, MapCode.ButtonB);
					// The pointer is not on the box: Windows tells it so once its messages are read.
					Application.DoEvents();
					AssertUnlit(where + "The pointer gone from the A box", pad, picture, bare, MapCode.ButtonA);
					Ui.Hover(picture, Point.Round(MarkMiddle(picture, MapCode.ButtonA)));
					AssertLit(where + "The pointer on the A mark", pad, picture, MapCode.ButtonA, NavImageType.Over);
					// The marks near the pointer are shown, and their boxes stay as they are.
					Assert.IsTrue(pad._Imager.GetBoxColor(b).IsEmpty, where + "The B box is lit while only its mark is shown.");
					AssertMark(where + "The pointer on the A mark", picture, MapCode.ButtonB, PadControlImager.LightColor(NavImageType.Normal));
					Application.DoEvents();
					AssertUnlit(where + "The pointer gone from the picture", pad, picture, bare, MapCode.ButtonA);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The pointer on a mark of the controller picture is a hand, and the info bar says \"Click to record\" with what the mark's box is for, then \"Click to stop recording\" while it is recorded; off the marks the picture's own help comes back, and the pointer gone puts the info bar back")]
		public void The_pointer_on_a_mark_says_click_to_record()
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new BaseFormWithHeader { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
				using (var pad = new PadControl(MapTo.Controller1) { Dock = DockStyle.Fill })
				{
					form.ClientSize = pad.Size;
					form.Controls.Add(pad);
					pad.BringToFront();
					var picture = (XboxImageUserControl)pad.Controls.Find("XboxImage", true).Single();
					var a = Box(pad, MapCode.ButtonA);
					// Their English, as the program's texts give it them.
					picture.AccessibleName = "Controller picture";
					picture.AccessibleDescription = "Lights up each part of the controller as it is used.";
					a.AccessibleDescription = "Which control on your device works the A button.";
					UiHelp.Attach(form);
					form.Show();
					Application.DoEvents();
					var resting = form.HelpSubjectLabel.Text;

					Ui.Hover(picture, Point.Round(MarkMiddle(picture, MapCode.ButtonA)));
					Assert.AreEqual("Click to record", form.HelpSubjectLabel.Text, "The pointer on the A mark does not say a click records.");
					Assert.AreEqual(a.AccessibleDescription, form.HelpBodyLabel.Text, "The pointer on the A mark does not say what its box is for.");
					Assert.AreEqual(Cursors.Hand, picture.Cursor, "The pointer on the A mark is not a hand.");
					pad._Imager.Recorder.StartRecording(new SettingsMapItem { Code = MapCode.ButtonA, Control = a, MapTo = MapTo.Controller1 });
					try
					{
						pad._Imager.UpdateLights();
						Assert.AreEqual("Click to stop recording", form.HelpSubjectLabel.Text, "The pointer on the A mark while A is recorded does not say a click stops.");
					}
					finally
					{
						pad._Imager.Recorder.Recording = false;
					}
					pad._Imager.UpdateLights();
					Assert.AreEqual("Click to record", form.HelpSubjectLabel.Text, "The recording over, the pointer on the A mark does not say a click records.");

					// The art's top left corner is far from every mark.
					Ui.Hover(picture, new Point(picture.BodyBounds.X + 1, picture.BodyBounds.Y + 1));
					Assert.AreEqual(picture.AccessibleName, form.HelpSubjectLabel.Text, "Off the marks, the info bar does not give the picture's own name back.");
					Assert.AreEqual(picture.AccessibleDescription, form.HelpBodyLabel.Text, "Off the marks, the info bar does not give the picture's own help back.");
					Assert.AreEqual(Cursors.Default, picture.Cursor, "Off the marks, the pointer is still a hand.");

					Ui.Hover(picture, Point.Round(MarkMiddle(picture, MapCode.ButtonA)));
					// The pointer is not on the picture: Windows tells it so once its messages are read.
					Application.DoEvents();
					Assert.AreEqual(resting, form.HelpSubjectLabel.Text, "The pointer gone from the picture, the info bar still speaks of it.");
					Assert.AreEqual(Cursors.Default, picture.Cursor, "The pointer gone from the picture, it is still a hand there.");
				}
			});
		}

		/// <summary>What each part's box can hold, as the text a menu pick or a formula leaves in it: a control, one read inverted or as a half, a formula.</summary>
		static readonly Dictionary<MapCode, string[]> Holdings = new Dictionary<MapCode, string[]>
		{
			{ MapCode.ButtonA, new[] { "Button 1", "IButton 1", "Axis 2", "POV 1 Up", "=b1", "=b1*b2", "=max(b1,b2)", "=a1>0" } },
			{ MapCode.LeftThumbAxisX, new[] { "Axis 1", "IAxis 1", "HAxis 1", "IHAxis 1", "Slider 1", "=a1", "=a1*2", "=-a1" } },
			{ MapCode.LeftTrigger, new[] { "Axis 3", "HAxis 3", "Button 7", "=x3", "=a3*b1" } },
			{ MapCode.DPadUp, new[] { "POV 1 Up", "Button 12", "Axis 2", "=d1", "=b3" } },
		};

		/// <summary>What the controller is given while each part is active: the button pressed, the axis, the trigger or the direction held.</summary>
		static Gamepad ActiveOutput(MapCode code)
		{
			var gp = new Gamepad();
			switch (code)
			{
				case MapCode.ButtonA: gp.Buttons = GamepadButtonFlags.A; break;
				case MapCode.LeftThumbAxisX: gp.LeftThumbX = 20000; break;
				case MapCode.LeftTrigger: gp.LeftTrigger = 200; break;
				case MapCode.DPadUp: gp.Buttons = GamepadButtonFlags.DPadUp; break;
				default: throw new ArgumentException(code.ToString());
			}
			return gp;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A part is lit the same, whatever its box holds - a control, one read inverted or half, a button read from an axis, or a formula: green box, green mark and green name while the controller is given something for it, yellow under the pointer, red while recorded, and as before once it rests, in both themes")]
		public void A_part_lights_the_same_whatever_its_box_holds()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var green = PadControlImager.LightColor(NavImageType.Active);
				foreach (var pair in Holdings)
				{
					var info = pad.imageInfos.First(x => x.Code == pair.Key);
					var box = (ComboBox)info.Control;
					foreach (var holding in pair.Value)
					{
						var when = where + pair.Key + " holding \"" + holding + "\": ";
						if (holding.StartsWith("="))
						{
							box.DropDownStyle = ComboBoxStyle.DropDown;
							box.Text = holding;
						}
						else
						{
							box.DropDownStyle = ComboBoxStyle.DropDownList;
							if (!box.Items.Contains(holding))
								box.Items.Add(holding);
							box.SelectedItem = holding;
						}
						pad._Imager.DrawState(info, new Gamepad());
						pad._Imager.UpdateLights();
						Assert.IsFalse(info.Active, when + "active at rest.");
						Assert.IsTrue(pad._Imager.GetBoxColor(box).IsEmpty, when + "the box is lit at rest.");
						pad._Imager.DrawState(info, ActiveOutput(pair.Key));
						pad._Imager.UpdateLights();
						Assert.IsTrue(info.Active, when + "not active while the controller is given something.");
						Assert.AreEqual(green.ToArgb(), pad._Imager.GetBoxColor(box).ToArgb(), when + "the box is not lit green.");
						AssertBoxFace(when, box, green);
						Assert.AreEqual(AppHelper.VirtualOutputColor.ToArgb(), info.Label.ForeColor.ToArgb(), when + "the name is not lit green.");
						AssertMark(when, picture, ControllerArt.GetNameCode(pair.Key), green);
						pad._Imager.PointedBox = pair.Key;
						pad._Imager.UpdateLights();
						Assert.AreEqual(PadControlImager.LightColor(NavImageType.Over).ToArgb(), pad._Imager.GetBoxColor(box).ToArgb(), when + "the pointer does not outrank the activity.");
						pad._Imager.Recorder.StartRecording(new SettingsMapItem { Code = pair.Key, Control = box, MapTo = MapTo.Controller1 });
						try
						{
							pad._Imager.UpdateLights();
							Assert.AreEqual(PadControlImager.LightColor(NavImageType.Record).ToArgb(), pad._Imager.GetBoxColor(box).ToArgb(), when + "recording does not outrank the pointer.");
						}
						finally
						{
							pad._Imager.Recorder.Recording = false;
							pad._Imager.PointedBox = null;
						}
						pad._Imager.DrawRest(info);
						pad._Imager.UpdateLights();
						Assert.IsTrue(pad._Imager.GetBoxColor(box).IsEmpty, when + "the box stays lit after the part rests.");
						AssertBoxFace(when + "at rest again, ", box, null);
					}
					box.DropDownStyle = ComboBoxStyle.DropDownList;
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A trigger, a stick axis and a stick direction light their box, name and mark green while their value moves and for the hold after, as a source axis's chip does, and not while the value rests in a range: a wobble lights nothing, a held value goes dark when the hold is up, a mark that is not shown shows for as long, a stick pointing the other way lights a direction not at all, and a controller that is gone puts them out at once, in both themes")]
		public void An_axis_part_lights_while_it_moves_not_while_it_rests()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var green = PadControlImager.LightColor(NavImageType.Active);
				using (var bare = PadGeometryTest.Draw(picture))
				{
					foreach (var code in new[] { MapCode.LeftThumbAxisX, MapCode.LeftTrigger, MapCode.LeftThumbRight })
					{
						var when = where + code;
						var info = pad.imageInfos.First(x => x.Code == code);
						var box = (ComboBox)info.Control;
						box.DropDownStyle = ComboBoxStyle.DropDownList;
						var holding = code == MapCode.LeftTrigger ? "Axis 3" : "Axis 1";
						if (!box.Items.Contains(holding))
							box.Items.Add(holding);
						box.SelectedItem = holding;
						var trigger = code == MapCode.LeftTrigger;
						var mark = ControllerArt.GetNameCode(code);
						// What the controller is given: a trigger 0 to 255, a stick axis or its direction -32768 to 32767.
						Func<int, Gamepad> output = amount =>
						{
							var gp = new Gamepad();
							if (trigger)
								gp.LeftTrigger = (byte)amount;
							else
								gp.LeftThumbX = (short)amount;
							return gp;
						};
						var held = trigger ? 200 : 20000;
						var wobble = trigger ? 1 : 300;
						long now = 5000;
						Action<string, bool> check = (what, lit) =>
						{
							pad._Imager.UpdateLights();
							Assert.AreEqual(lit, info.Active, when + ": " + what + (lit ? " is not active." : " is active."));
							if (lit)
							{
								Assert.AreEqual(green.ToArgb(), pad._Imager.GetBoxColor(box).ToArgb(), when + ": the box is not lit green " + what + ".");
								AssertBoxFace(when + " " + what + ", ", box, green);
								AssertMark(when + " " + what, picture, mark, green);
							}
							else
							{
								Assert.IsTrue(pad._Imager.GetBoxColor(box).IsEmpty, when + ": the box is lit " + what + ".");
								AssertBoxFace(when + " " + what + ", ", box, null);
								var pixel = BarePixel(picture, mark);
								using (var drawn = PadGeometryTest.Draw(picture))
									Assert.AreEqual(bare.GetPixel(pixel.X, pixel.Y).ToArgb(), drawn.GetPixel(pixel.X, pixel.Y).ToArgb(), when + ": the mark is drawn " + what + ".");
							}
							Assert.AreEqual((lit ? AppHelper.VirtualOutputColor : SystemColors.ControlText).ToArgb(), info.Label.ForeColor.ToArgb(), when + ": the name is not " + (lit ? "green" : "its own colour") + " " + what + ".");
						};

						pad._Imager.DrawState(info, output(0), now);
						check("the first reading", false);
						pad._Imager.DrawState(info, output(wobble), now += 10);
						check("a wobble", false);
						pad._Imager.DrawState(info, output(held), now += 10);
						check("a move", true);
						var moved = now;
						pad._Imager.DrawState(info, output(held), moved + InputChips.HoldMs - 1);
						check("a value held still within the hold", true);
						pad._Imager.DrawState(info, output(held), moved + InputChips.HoldMs);
						check("a value held still once the hold is up", false);
						pad._Imager.DrawState(info, output(held), moved + 10 * InputChips.HoldMs);
						check("a value held still long after", false);
						pad._Imager.DrawState(info, output(0), now = moved + 11 * InputChips.HoldMs);
						check("a move back to rest", true);
						pad._Imager.DrawRest(info);
						check("a controller that is gone", false);
						// A controller that is back moves from rest.
						pad._Imager.DrawState(info, output(held), now += 10);
						check("a move after it is back", true);
						if (code == MapCode.LeftThumbRight)
						{
							pad._Imager.DrawRest(info);
							pad._Imager.DrawState(info, output(0), now += 10);
							pad._Imager.DrawState(info, output(-held), now += 10);
							check("the stick pointing the other way", false);
						}
						// Two parts of a stick share its mark, so each is put out before the next.
						pad._Imager.DrawRest(info);
						check("a controller that is gone, at last", false);
					}
				}
			});
		}

		/// <summary>Where pictures of the page are written when a person wants to look at them, or null.</summary>
		static readonly string PictureFolder = Environment.GetEnvironmentVariable("X360CE_TEST_PICTURES");

		static void Save(string name, Control control)
		{
			if (string.IsNullOrEmpty(PictureFolder))
				return;
			System.IO.Directory.CreateDirectory(PictureFolder);
			using (var drawn = PadGeometryTest.Draw(control))
				drawn.Save(System.IO.Path.Combine(PictureFolder, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
		}

		/// <summary>Checks a box is drawn with a colour on its face beside the text, or, with null, in none of the lit colours.</summary>
		static void AssertBoxFace(string when, ComboBox box, Color? colour)
		{
			using (var drawn = PadGeometryTest.Draw(box))
			{
				var face = drawn.GetPixel(box.Width - box.Height * 3 / 2, box.Height / 2);
				if (colour.HasValue)
					Assert.AreEqual(colour.Value.ToArgb(), face.ToArgb(), when + "the box is drawn " + ColorTranslator.ToHtml(face) + ", not " + ColorTranslator.ToHtml(colour.Value) + ".");
				else
					foreach (var lit in new[] { NavImageType.Record, NavImageType.Over, NavImageType.Active })
						Assert.AreNotEqual(PadControlImager.LightColor(lit).ToArgb(), face.ToArgb(), when + "the box is still drawn " + lit + ".");
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The pointer on the picture shows all 26 marks in blue at once, the boxes unlit, and the pointer gone hides them again, in both themes")]
		public void The_overlays_show_blue_while_the_pointer_is_on_the_picture()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var blue = PadControlImager.LightColor(NavImageType.Normal);
				using (var bare = PadGeometryTest.Draw(picture))
				{
					Save("general-" + where.TrimEnd(':', ' ') + "-rest", pad);
					Ui.Hover(picture, new Point(picture.BodyBounds.X + 1, picture.BodyBounds.Y + 1));
					Save("general-" + where.TrimEnd(':', ' ') + "-pointer-on-picture", pad);
					foreach (var code in ControllerArt.MarkCodes)
					{
						// A stick's own mark has the stick's axis dot at its middle, which is drawn over it.
						if (code != MapCode.LeftThumbButton && code != MapCode.RightThumbButton)
							AssertMark(where + "The pointer on the picture", picture, code, blue);
						foreach (var info in pad.imageInfos.Where(x => ControllerArt.GetNameCode(x.Code) == code))
							Assert.IsTrue(pad._Imager.GetBoxColor((ComboBox)info.Control).IsEmpty, where + "the " + info.Code + " box is lit by a mark only shown.");
					}
					Ui.Leave(picture);
					foreach (var code in ControllerArt.MarkCodes)
						AssertUnlit(where + "The pointer gone from the picture", pad, picture, bare, code);
				}
			});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The axis dots are drawn in the over colour with no pointer on the picture and while the picture is switched off, where the body is faded, in both themes")]
		public void The_axis_dots_are_always_drawn_in_yellow()
		{
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
					{
						FormsTheme.SetTheme(theme);
						using (var picture = new XboxImageUserControl { Size = PadGeometryTest.PictureSize(2f) })
						using (var body = ControllerArt.RenderBody(FormsTheme.IsDark, picture.BodyBounds.Size))
						{
							picture.InitializeImages(PadGeometryTest.RealMappings(), null, MapTo.Controller1);
							foreach (var code in new[] { MapCode.LeftTrigger, MapCode.RightTrigger, MapCode.LeftThumbButton, MapCode.RightThumbButton })
							{
								PointF rest;
								float radius;
								Assert.IsTrue(ControllerArt.TryGetAxisDot(code, out rest, out radius));
								var at = Point.Truncate(PadGeometryTest.ToPixels(picture.BodyBounds, rest));
								picture.SetEnabled(true);
								using (var drawn = PadGeometryTest.Draw(picture))
									Assert.AreEqual(ControllerArt.AxisColor.ToArgb(), drawn.GetPixel(at.X, at.Y).ToArgb(), theme + ": the " + code + " dot is not drawn yellow.");
								picture.SetEnabled(false);
								using (var drawn = PadGeometryTest.Draw(picture))
								{
									var faded = drawn.GetPixel(at.X, at.Y);
									Assert.AreNotEqual(body.GetPixel(at.X - picture.BodyBounds.X, at.Y - picture.BodyBounds.Y).ToArgb(), faded.ToArgb(), theme + ": the " + code + " dot is not drawn while the picture is switched off.");
									Assert.IsTrue(faded.R > faded.B + 20, theme + ": the " + code + " dot is not yellow while the picture is switched off: " + ColorTranslator.ToHtml(faded) + ".");
								}
							}
						}
					}
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("The D-Pad's box takes a whole POV and nothing else, and every other box anything but a whole POV, as their menus offer; text that maps nothing goes nowhere")]
		public void Only_the_DPad_box_takes_a_whole_POV()
		{
			foreach (var payload in new[] { "Button 6", "Axis 1", "Slider 2", "POV 1 Up" })
			{
				Assert.IsTrue(PadControlImager.Takes(MapCode.ButtonA, payload), "The A box refuses " + payload + ".");
				Assert.IsTrue(PadControlImager.Takes(MapCode.LeftTrigger, payload), "The LeftTrigger box refuses " + payload + ".");
				Assert.IsFalse(PadControlImager.Takes(MapCode.DPad, payload), "The D-Pad box takes " + payload + ".");
			}
			Assert.IsTrue(PadControlImager.Takes(MapCode.DPad, "POV 1"), "The D-Pad box refuses POV 1.");
			Assert.IsFalse(PadControlImager.Takes(MapCode.ButtonA, "POV 1"), "The A box takes a whole POV.");
			foreach (var code in new[] { MapCode.ButtonA, MapCode.DPad })
				foreach (var payload in new[] { null, "", "hello" })
					Assert.IsFalse(PadControlImager.Takes(code, payload), "The " + code + " box takes \"" + payload + "\".");
		}

		/// <summary>Starts or ends a drag of a chip from the Source Input panel, as the panel tells the page: its payload, or null when it lands or is let go.</summary>
		static void Dragging(PadControl pad, string payload)
		{
			typeof(PadControl).GetMethod("InputPanel_DraggingChanged", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(pad, new object[] { pad.InputPanel, new JocysCom.ClassLibrary.EventArgs<string>(payload) });
		}

		/// <summary>Raises a drag event of a control as Windows does, with a chip's payload over a point of the control, and returns the effect the handlers chose.</summary>
		static DragDropEffects Raise(Control control, string method, string payload, Point client)
		{
			var screen = control.PointToScreen(client);
			var e = new DragEventArgs(new DataObject(DataFormats.Text, payload), 0, screen.X, screen.Y, DragDropEffects.Copy, DragDropEffects.None);
			typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, new object[] { e });
			return e.Effect;
		}

		/// <summary>The chip leaves a control.</summary>
		static void RaiseLeave(Control control)
		{
			typeof(Control).GetMethod("OnDragLeave", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, new object[] { EventArgs.Empty });
		}

		static Point Middle(Control control)
		{
			return new Point(control.Width / 2, control.Height / 2);
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("While a chip of the Source Input panel is dragged, every box and every mark that takes it is drawn blue, and a box or a mark that does not take it stays as it was; when it lands or is let go, all are drawn as before, in both themes")]
		public void The_places_a_dragged_chip_may_land_turn_blue()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var places = new[] { MapCode.ButtonA, MapCode.ButtonB, MapCode.LeftShoulder, MapCode.ButtonBack };
				using (var bare = PadGeometryTest.Draw(picture))
				{
					Dragging(pad, "Button 1");
					foreach (var code in places)
						AssertLit(where + "a button is dragged", pad, picture, code, NavImageType.Normal);
					foreach (var code in new[] { MapCode.LeftTrigger, MapCode.LeftThumbAxisX, MapCode.LeftThumbRight })
						Assert.AreEqual(PadControlImager.LightColor(NavImageType.Normal).ToArgb(), pad._Imager.GetBoxColor(Box(pad, code)).ToArgb(), where + "the " + code + " box is not blue while a button is dragged.");
					AssertUnlit(where + "a button is dragged, the D-Pad takes a whole POV only", pad, picture, bare, MapCode.DPad);
					// A whole POV is taken by the D-Pad alone.
					Dragging(pad, "POV 1");
					AssertLit(where + "a POV is dragged", pad, picture, MapCode.DPad, NavImageType.Normal);
					foreach (var code in places)
						AssertUnlit(where + "a POV is dragged", pad, picture, bare, code);
					Dragging(pad, null);
					foreach (var code in places.Concat(new[] { MapCode.DPad }))
						AssertUnlit(where + "the chip landed", pad, picture, bare, code);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A dragged chip over a mapping's box lights the box and its mark yellow together, and over its mark the mark and its box, while every other place it may land stays blue; leaving puts them back to blue, and a mark that does not take the chip shows no drop, in both themes")]
		public void A_dragged_chip_over_a_box_or_its_mark_lights_both_yellow()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				pad.InitPadControl();
				var a = Box(pad, MapCode.ButtonA);
				using (var bare = PadGeometryTest.Draw(picture))
				{
					Dragging(pad, "Button 1");
					Assert.AreEqual(DragDropEffects.Copy, Raise(a, "OnDragEnter", "Button 1", Middle(a)), where + "the A box does not take Button 1.");
					AssertLit(where + "over the A box", pad, picture, MapCode.ButtonA, NavImageType.Over);
					AssertLit(where + "over the A box", pad, picture, MapCode.ButtonB, NavImageType.Normal);
					RaiseLeave(a);
					AssertLit(where + "off the A box", pad, picture, MapCode.ButtonA, NavImageType.Normal);

					Assert.AreEqual(DragDropEffects.Copy, Raise(picture, "OnDragEnter", "Button 1", Point.Round(MarkMiddle(picture, MapCode.ButtonA))), where + "the A mark does not take Button 1.");
					AssertLit(where + "over the A mark", pad, picture, MapCode.ButtonA, NavImageType.Over);
					AssertLit(where + "over the A mark", pad, picture, MapCode.ButtonB, NavImageType.Normal);
					Assert.AreEqual(DragDropEffects.Copy, Raise(picture, "OnDragOver", "Button 1", Point.Round(MarkMiddle(picture, MapCode.ButtonB))), where + "the B mark does not take Button 1.");
					AssertLit(where + "over the B mark", pad, picture, MapCode.ButtonB, NavImageType.Over);
					AssertLit(where + "over the B mark", pad, picture, MapCode.ButtonA, NavImageType.Normal);

					// The D-Pad's mark takes a whole POV only: no drop, and nothing under the hand.
					Assert.AreEqual(DragDropEffects.None, Raise(picture, "OnDragOver", "Button 1", Point.Round(MarkMiddle(picture, MapCode.DPad))), where + "the D-Pad mark takes Button 1.");
					Assert.IsNull(pad._Imager.DropTarget, where + "a mark that refuses the chip is under it.");
					AssertUnlit(where + "over the D-Pad mark", pad, picture, bare, MapCode.DPad);
					AssertLit(where + "over the D-Pad mark", pad, picture, MapCode.ButtonB, NavImageType.Normal);

					Raise(picture, "OnDragOver", "Button 1", Point.Round(MarkMiddle(picture, MapCode.ButtonA)));
					RaiseLeave(picture);
					AssertLit(where + "off the picture", pad, picture, MapCode.ButtonA, NavImageType.Normal);
					Dragging(pad, null);
					AssertUnlit(where + "the chip was let go", pad, picture, bare, MapCode.ButtonA);
					AssertUnlit(where + "the chip was let go", pad, picture, bare, MapCode.ButtonB);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A chip dropped on a mark of the picture is written into the box of the mapping as a chip dropped on the box is, by the same code; an axis dropped on a stick's mark goes to the stick's axis, and a button or a whole POV on a mark that does not take it goes nowhere, in both themes")]
		public void A_chip_dropped_on_a_mark_goes_where_a_chip_dropped_on_its_box_goes()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				pad.InitPadControl();
				var a = Box(pad, MapCode.ButtonA);
				var b = Box(pad, MapCode.ButtonB);
				var axisX = Box(pad, MapCode.LeftThumbAxisX);
				var right = Box(pad, MapCode.LeftThumbRight);
				var dpad = Box(pad, MapCode.DPad);
				Dragging(pad, "Button 5");
				Raise(a, "OnDragEnter", "Button 5", Middle(a));
				Raise(a, "OnDragDrop", "Button 5", Middle(a));
				Assert.AreEqual("Button 5", a.Text, where + "the box does not take what is dropped on it.");
				Assert.IsNull(pad._Imager.DropTarget, where + "the box is still under the chip after the drop.");
				Dragging(pad, "Button 6");
				Raise(picture, "OnDragEnter", "Button 6", Point.Round(MarkMiddle(picture, MapCode.ButtonB)));
				Raise(picture, "OnDragDrop", "Button 6", Point.Round(MarkMiddle(picture, MapCode.ButtonB)));
				Assert.AreEqual("Button 6", b.Text, where + "the mark does not give the box what is dropped on it.");
				Assert.AreEqual("Button 5", a.Text, where + "a drop on the B mark changed the A box.");
				Assert.IsNull(pad._Imager.DropTarget, where + "the mark is still under the chip after the drop.");
				// The stick's right arrow stands for its axis and for its direction: the kind of chip says which.
				Dragging(pad, "Axis 1");
				Raise(picture, "OnDragDrop", "Axis 1", Point.Round(MarkMiddle(picture, MapCode.LeftThumbAxisX)));
				Assert.AreEqual("Axis 1", axisX.Text, where + "an axis dropped on the stick's mark does not go to its axis.");
				Assert.AreNotEqual("Axis 1", right.Text, where + "an axis dropped on the stick's mark went to its direction.");
				Dragging(pad, "Button 7");
				Raise(picture, "OnDragDrop", "Button 7", Point.Round(MarkMiddle(picture, MapCode.LeftThumbAxisX)));
				Assert.AreEqual("Button 7", right.Text, where + "a button dropped on the stick's mark does not go to its direction.");
				Assert.AreEqual("Axis 1", axisX.Text, where + "a button dropped on the stick's mark changed its axis.");
				// A mark that does not take the chip leaves everything as it was.
				Dragging(pad, "Button 8");
				Raise(picture, "OnDragDrop", "Button 8", Point.Round(MarkMiddle(picture, MapCode.DPad)));
				Assert.AreNotEqual("Button 8", dpad.Text, where + "the D-Pad took a button.");
				Dragging(pad, null);
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("While a chip is dragged, red outranks yellow, yellow outranks green and green outranks blue on a box and on its mark: a recorded mapping stays red, the part under the chip is yellow though it is active, an active part elsewhere stays green, and when the drag ends nothing stays painted, in both themes")]
		public void A_dragged_chip_obeys_the_colour_priority()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				pad.InitPadControl();
				var a = Box(pad, MapCode.ButtonA);
				var info = pad.imageInfos.First(x => x.Code == MapCode.ButtonA);
				using (var bare = PadGeometryTest.Draw(picture))
				{
					Dragging(pad, "Button 1");
					info.Active = true;
					pad._Imager.UpdateLights();
					AssertLit(where + "A is active, no chip over it", pad, picture, MapCode.ButtonA, NavImageType.Active);
					Raise(a, "OnDragEnter", "Button 1", Middle(a));
					AssertLit(where + "A is active, the chip is over it", pad, picture, MapCode.ButtonA, NavImageType.Over);
					Raise(picture, "OnDragOver", "Button 1", Point.Round(MarkMiddle(picture, MapCode.ButtonB)));
					AssertLit(where + "A is active, the chip is over B", pad, picture, MapCode.ButtonA, NavImageType.Active);
					AssertLit(where + "A is active, the chip is over B", pad, picture, MapCode.ButtonB, NavImageType.Over);
					pad._Imager.Recorder.StartRecording(new SettingsMapItem { Code = MapCode.ButtonB, Control = Box(pad, MapCode.ButtonB), MapTo = MapTo.Controller1 });
					try
					{
						pad._Imager.UpdateLights();
						Assert.AreEqual(PadControlImager.LightColor(NavImageType.Record).ToArgb(), pad._Imager.GetBoxColor(Box(pad, MapCode.ButtonB)).ToArgb(), where + "the chip over B outranks its recording.");
					}
					finally
					{
						pad._Imager.Recorder.Recording = false;
					}
					info.Active = false;
					Dragging(pad, null);
					Assert.IsNull(pad._Imager.DropTarget, where + "a chip is still over a place after the drag ended.");
					Assert.IsNull(pad._Imager.Dropping, where + "a chip is still dragged after the drag ended.");
					foreach (var code in new[] { MapCode.ButtonA, MapCode.ButtonB, MapCode.LeftShoulder })
						AssertUnlit(where + "the drag ended", pad, picture, bare, code);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A dragged chip shows \"no drop\" only on a box that will not take it: the page answers yes on a box that takes it, no on a box that takes another kind or is off, and nothing off the boxes")]
		public void The_page_tells_the_dragged_chip_which_box_takes_it()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				Func<MapCode, Point> middle = code =>
				{
					var box = Box(pad, code);
					return box.PointToScreen(new Point(box.Width / 2, box.Height / 2));
				};
				var takesAt = pad.InputPanel.TakesAt;
				Assert.IsNotNull(takesAt, where + "the page gives the Source Input panel no answer.");
				Assert.AreEqual(true, takesAt(middle(MapCode.ButtonA), "Button 1"), where + "the A box refuses Button 1.");
				Assert.AreEqual(false, takesAt(middle(MapCode.DPad), "Button 1"), where + "the D-Pad box takes Button 1.");
				Assert.AreEqual(true, takesAt(middle(MapCode.DPad), "POV 1"), where + "the D-Pad box refuses POV 1.");
				Assert.IsNull(takesAt(pad.InputPanel.PointToScreen(new Point(1, 1)), "Button 1"), where + "the Source Input panel answers as a box.");
				// The marks of the picture answer as their boxes do.
				Func<MapCode, Point> onMark = code => picture.PointToScreen(Point.Round(MarkMiddle(picture, code)));
				Assert.AreEqual(true, takesAt(onMark(MapCode.ButtonA), "Button 1"), where + "the A mark refuses Button 1.");
				Assert.AreEqual(false, takesAt(onMark(MapCode.DPad), "Button 1"), where + "the D-Pad mark takes Button 1.");
				Assert.AreEqual(true, takesAt(onMark(MapCode.DPad), "POV 1"), where + "the D-Pad mark refuses POV 1.");
				Assert.IsNull(takesAt(picture.PointToScreen(new Point(picture.BodyBounds.X + 1, picture.BodyBounds.Y + 1)), "Button 1"), where + "the picture answers as a mark off its marks.");
				var a = Box(pad, MapCode.ButtonA);
				a.Enabled = false;
				try
				{
					Assert.AreEqual(false, takesAt(middle(MapCode.ButtonA), "Button 1"), where + "the A box takes Button 1 while it is off.");
					Assert.AreEqual(false, takesAt(onMark(MapCode.ButtonA), "Button 1"), where + "the A mark takes Button 1 while its box is off.");
				}
				finally
				{
					a.Enabled = true;
				}
			});
		}

		/// <summary>Shows a controller page in each theme, off the screens, and hands over the page and its picture.</summary>
		static void OnGeneralPage(Action<PadControl, XboxImageUserControl, string> check)
		{
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
					{
						FormsTheme.SetTheme(theme);
						using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
						using (var pad = new PadControl(MapTo.Controller1) { Dock = DockStyle.Fill })
						{
							form.ClientSize = pad.Size;
							form.Controls.Add(pad);
							FormsTheme.Apply(form);
							form.Show();
							Application.DoEvents();
							var picture = (XboxImageUserControl)pad.Controls.Find("XboxImage", true).Single();
							check(pad, picture, theme + ": ");
						}
					}
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
		}

		static ComboBox Box(PadControl pad, MapCode code)
		{
			return (ComboBox)pad.imageInfos.First(x => x.Code == code).Control;
		}

		/// <summary>Checks a mapping's box and its mark are both lit in a state's colour, as drawn.</summary>
		static void AssertLit(string when, PadControl pad, XboxImageUserControl picture, MapCode code, NavImageType state)
		{
			var colour = PadControlImager.LightColor(state);
			var box = Box(pad, code);
			Assert.AreEqual(colour.ToArgb(), pad._Imager.GetBoxColor(box).ToArgb(), when + ": the " + code + " box is not lit " + state + ".");
			using (var drawn = PadGeometryTest.Draw(box))
			{
				// The face beside the text, which is empty or short, and before the triangle.
				var face = drawn.GetPixel(box.Width - box.Height * 3 / 2, box.Height / 2);
				Assert.AreEqual(colour.ToArgb(), face.ToArgb(), when + ": the " + code + " box is drawn " + ColorTranslator.ToHtml(face)
					+ ", not " + state + " " + ColorTranslator.ToHtml(colour) + ".");
			}
			AssertMark(when, picture, code, colour);
		}

		/// <summary>Checks a mapping's box is drawn as the theme draws it and its mark is not drawn.</summary>
		static void AssertUnlit(string when, PadControl pad, XboxImageUserControl picture, Bitmap bare, MapCode code)
		{
			Assert.IsTrue(pad._Imager.GetBoxColor(Box(pad, code)).IsEmpty, when + ": the " + code + " box is lit.");
			var pixel = BarePixel(picture, code);
			using (var drawn = PadGeometryTest.Draw(picture))
				Assert.AreEqual(bare.GetPixel(pixel.X, pixel.Y).ToArgb(), drawn.GetPixel(pixel.X, pixel.Y).ToArgb(), when + ": the " + code + " mark is drawn.");
		}

		/// <summary>Checks a mark is drawn in a colour: a pixel of it that its letter does not cover shows that colour, as a shown mark is opaque.</summary>
		static void AssertMark(string when, XboxImageUserControl picture, MapCode code, Color colour)
		{
			var pixel = BarePixel(picture, code);
			using (var drawn = PadGeometryTest.Draw(picture))
			{
				var seen = drawn.GetPixel(pixel.X, pixel.Y);
				var off = new[] { seen.R - colour.R, seen.G - colour.G, seen.B - colour.B }.Max(x => Math.Abs(x));
				Assert.IsTrue(off <= 6, when + ": the " + code + " mark is drawn " + ColorTranslator.ToHtml(seen) + ", not " + ColorTranslator.ToHtml(colour) + ".");
			}
		}

		/// <summary>
		/// A pixel wholly on a mapping's mark and clear of its letter or icon, as near the mark's middle as there is one: a
		/// pixel that shows the mark's own colour while it is lit and the picture's while it is not.
		/// </summary>
		static Point BarePixel(XboxImageUserControl picture, MapCode code)
		{
			var key = picture.Size + " " + code;
			Point pixel;
			if (BarePixels.TryGetValue(key, out pixel))
				return pixel;
			var body = picture.BodyBounds;
			// Millimetres of the art to a pixel.
			var mmX = ControllerArt.CanvasWidth / body.Width;
			var mmY = ControllerArt.CanvasHeight / body.Height;
			var mark = ControllerArt.GetMark(code);
			var symbol = ControllerArt.GetSymbol(code);
			var middle = ControllerArt.MarkCentre(code);
			var bounds = ControllerArt.MarkBounds(code);
			var best = double.MaxValue;
			using (var bitmap = new Bitmap(1, 1))
			using (var g = Graphics.FromImage(bitmap))
				for (var y = body.Y + (int)(bounds.Top / mmY); y <= body.Y + (int)(bounds.Bottom / mmY); y++)
					for (var x = body.X + (int)(bounds.Left / mmX); x <= body.X + (int)(bounds.Right / mmX); x++)
					{
						// The pixel, in millimetres, with a quarter of a pixel round it, so no edge drawn smooth reaches into it.
						var square = new RectangleF((x - body.X - 0.25f) * mmX, (y - body.Y - 0.25f) * mmY, 1.5f * mmX, 1.5f * mmY);
						using (var outside = new Region(square))
						using (var covered = new Region(square))
						{
							outside.Exclude(mark);
							if (!outside.IsEmpty(g))
								continue;
							if (symbol != null)
							{
								covered.Intersect(symbol);
								if (!covered.IsEmpty(g))
									continue;
							}
						}
						var dx = (x + 0.5 - body.X) * mmX - middle.X;
						var dy = (y + 0.5 - body.Y) * mmY - middle.Y;
						var distance = dx * dx + dy * dy;
						if (distance >= best)
							continue;
						best = distance;
						pixel = new Point(x, y);
					}
			Assert.IsTrue(best < double.MaxValue, "No pixel of the " + code + " mark is clear of its letter.");
			BarePixels[key] = pixel;
			return pixel;
		}

		/// <summary>Each mark's bare pixel, by the size of the picture and the mapping.</summary>
		static readonly Dictionary<string, Point> BarePixels = new Dictionary<string, Point>();

		/// <summary>The middle of the place on the picture where the pointer is on a mapping's mark.</summary>
		static PointF MarkMiddle(XboxImageUserControl picture, MapCode code)
		{
			var key = picture.Size + " " + code;
			PointF middle;
			if (!Middles.TryGetValue(key, out middle))
				Middles[key] = middle = FindMarkMiddle(picture, code);
			return middle;
		}

		/// <summary>Each mark's middle, by the size of the picture and the mapping: the same picture puts it in the same place.</summary>
		static readonly Dictionary<string, PointF> Middles = new Dictionary<string, PointF>();

		static PointF FindMarkMiddle(XboxImageUserControl picture, MapCode code)
		{
			var points = new List<Point>();
			for (var y = 0; y < picture.Height; y++)
				for (var x = 0; x < picture.Width; x++)
				{
					var info = picture.HitTest(new Point(x, y));
					if (info != null && info.Code == code)
						points.Add(new Point(x, y));
				}
			Assert.IsTrue(points.Count > 0, "No place on the picture is the " + code + " mark.");
			return new PointF((float)points.Average(p => p.X), (float)points.Average(p => p.Y));
		}
	}
}
