// @under-test: App.v4/Controls/PadTabPages/General/PadControlImager.cs, App.v4/Controls/PadTabPages/General/XboxImageUserControl.cs, App.v4/Controls/PadTabPages/General/ControllerArt.cs, App.v4/Controls/PadTabPages/General/InputUserControl.cs, App.v4/Controls/PadControl.cs, App.v4/Common/NavImageType.cs
// @area: pad-images   @layer: unit
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.App.UiTree;
using x360ce.Engine;
using x360ce.Engine.Data;

namespace x360ce.Tests
{
	/// <summary>
	/// A mapping lights its box beside the controller picture and its mark on the picture together, in one colour, by one
	/// rule: red while it is recorded, yellow while the pointer is on either, green while the control its box names moves.
	/// </summary>
	[TestClass]
	public class PadLightsTest
	{
		public TestContext TestContext { get; set; }

		static readonly bool[] Both = { false, true };

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Recording outranks the pointer, the pointer outranks movement and movement outranks a mark only shown, in every combination; a box takes its state's colour, and none for a mark only shown")]
		public void Recording_outranks_the_pointer_and_the_pointer_outranks_movement()
		{
			foreach (var recording in Both)
				foreach (var pointed in Both)
					foreach (var moving in Both)
						foreach (var shown in Both)
						{
							NavImageType? expected = null;
							if (shown)
								expected = NavImageType.Normal;
							if (moving)
								expected = NavImageType.Active;
							if (pointed)
								expected = NavImageType.Over;
							if (recording)
								expected = NavImageType.Record;
							var light = PadControlImager.Light(recording, pointed, moving, shown);
							Assert.AreEqual(expected, light, string.Format("Recording {0}, pointed {1}, moving {2}, shown {3}.", recording, pointed, moving, shown));
							var box = PadControlImager.BoxColor(light);
							if (light == null || light == NavImageType.Normal)
								Assert.IsTrue(box.IsEmpty, "A box is lit for " + (light == null ? "nothing" : "a mark only shown") + ".");
							else
								Assert.AreEqual(PadControlImager.LightColor(light.Value).ToArgb(), box.ToArgb(), "A box is lit in another colour than its mark, " + light + ".");
						}
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The lights are red #FF6B66, yellow #FFCC66 and green #42C765 in both themes, a mark only shown the theme's blue, each a colour of its own, with black text on each readable")]
		public void Lights_are_alike_in_both_themes()
		{
			var light = new Dictionary<NavImageType, string>
			{
				{ NavImageType.Record, "#FF6B66" }, { NavImageType.Over, "#FFCC66" }, { NavImageType.Active, "#42C765" }, { NavImageType.Normal, "#6699FF" },
			};
			var keys = new Dictionary<NavImageType, string>
			{
				{ NavImageType.Record, "ColorRecord" }, { NavImageType.Over, "ColorOver" }, { NavImageType.Active, "ColorActive" }, { NavImageType.Normal, "ColorNormal" },
			};
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
					{
						FormsTheme.SetTheme(theme);
						var colours = keys.Keys.ToDictionary(x => x, PadControlImager.LightColor);
						foreach (var pair in colours)
						{
							// Recording, the pointer and movement are the light theme's colours in both themes; the rest the theme's.
							var expected = theme == ThemeType.Light || pair.Key != NavImageType.Normal ? ColorTranslator.FromHtml(light[pair.Key]) : FormsTheme.Palette[keys[pair.Key]];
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

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A mapping box and its mark on the controller picture light in one state: green while the control the box names is lit in the Source Input panel, yellow when the pointer is on it too, red when it is recorded too, in both themes")]
		public void A_box_and_its_mark_light_in_the_same_state()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var a = Box(pad, MapCode.ButtonA);
				a.Items.Add("Button 1");
				a.SelectedIndex = 0;
				var state = new SourceState();
				var device = new UserDevice { InstanceGuid = Guid.NewGuid(), CapButtonCount = 2, SourceState = state };
				using (var bare = PadGeometryTest.Draw(picture))
				{
					pad.InputPanel.UpdateFrom(device);
					pad._Imager.UpdateLights();
					AssertUnlit(where + "Button 1 at rest", pad, picture, bare, MapCode.ButtonA);
					state.Buttons[0] = true;
					pad.InputPanel.UpdateFrom(device);
					pad._Imager.UpdateLights();
					AssertLit(where + "Button 1 pressed", pad, picture, MapCode.ButtonA, NavImageType.Active);
					Ui.Hover(a, new Point(a.Width / 2, a.Height / 2));
					AssertLit(where + "Button 1 pressed, the pointer on the A box", pad, picture, MapCode.ButtonA, NavImageType.Over);
					pad._Imager.Recorder.StartRecording(new SettingsMapItem { Code = MapCode.ButtonA, Control = a, MapTo = MapTo.Controller1 });
					try
					{
						pad._Imager.UpdateLights();
						AssertLit(where + "Button 1 pressed, the pointer on the A box, A recorded", pad, picture, MapCode.ButtonA, NavImageType.Record);
					}
					finally
					{
						pad._Imager.Recorder.Recording = false;
					}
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

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("While a chip of the Source Input panel is dragged, the mapping boxes that take it are drawn yellow and their marks stay off, and a box that does not take it stays as it was; when it lands they are drawn as before, in both themes")]
		public void The_boxes_a_dragged_chip_may_land_in_turn_yellow()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var yellow = PadControlImager.LightColor(NavImageType.Over);
				using (var bare = PadGeometryTest.Draw(picture))
				{
					pad._Imager.Dropping = "Button 1";
					pad._Imager.UpdateLights();
					Assert.IsTrue(pad._Imager.GetBoxColor(Box(pad, MapCode.DPad)).IsEmpty, where + "the D-Pad box is lit for a button it does not take.");
					foreach (var code in new[] { MapCode.ButtonA, MapCode.LeftTrigger })
					{
						var box = Box(pad, code);
						Assert.AreEqual(yellow.ToArgb(), pad._Imager.GetBoxColor(box).ToArgb(), where + "the " + code + " box is not lit while a chip is dragged.");
						using (var drawn = PadGeometryTest.Draw(box))
						{
							var face = drawn.GetPixel(box.Width - box.Height * 3 / 2, box.Height / 2);
							Assert.AreEqual(yellow.ToArgb(), face.ToArgb(), where + "the " + code + " box is drawn " + ColorTranslator.ToHtml(face) + " while a chip is dragged.");
						}
						var pixel = BarePixel(picture, code);
						using (var drawn = PadGeometryTest.Draw(picture))
							Assert.AreEqual(bare.GetPixel(pixel.X, pixel.Y).ToArgb(), drawn.GetPixel(pixel.X, pixel.Y).ToArgb(), where + "the " + code + " mark is drawn while a chip is dragged.");
					}
					// A whole POV lights the D-Pad's box alone.
					pad._Imager.Dropping = "POV 1";
					pad._Imager.UpdateLights();
					Assert.AreEqual(yellow.ToArgb(), pad._Imager.GetBoxColor(Box(pad, MapCode.DPad)).ToArgb(), where + "the D-Pad box is not lit for POV 1.");
					Assert.IsTrue(pad._Imager.GetBoxColor(Box(pad, MapCode.ButtonA)).IsEmpty, where + "the A box is lit for a whole POV it does not take.");
					pad._Imager.Dropping = null;
					pad._Imager.UpdateLights();
					AssertUnlit(where + "the chip landed", pad, picture, bare, MapCode.ButtonA);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("While a dragged chip is over a mapping box, only that box is lit yellow; when it leaves the box, every box it may land in is lit again, in both themes")]
		public void Only_the_box_a_dragged_chip_is_over_stays_yellow()
		{
			OnGeneralPage((pad, picture, where) =>
			{
				var yellow = PadControlImager.LightColor(NavImageType.Over).ToArgb();
				var a = Box(pad, MapCode.ButtonA);
				var trigger = Box(pad, MapCode.LeftTrigger);
				try
				{
					pad._Imager.Dropping = "Button 1";
					pad._Imager.DropTarget = MapCode.ButtonA;
					pad._Imager.UpdateLights();
					Assert.AreEqual(yellow, pad._Imager.GetBoxColor(a).ToArgb(), where + "the A box the chip is over is not lit.");
					Assert.IsTrue(pad._Imager.GetBoxColor(trigger).IsEmpty, where + "the LeftTrigger box is lit while the chip is over the A box.");
					pad._Imager.DropTarget = null;
					pad._Imager.UpdateLights();
					Assert.AreEqual(yellow, pad._Imager.GetBoxColor(a).ToArgb(), where + "the A box is not lit after the chip left it.");
					Assert.AreEqual(yellow, pad._Imager.GetBoxColor(trigger).ToArgb(), where + "the LeftTrigger box is not lit after the chip left the A box.");
				}
				finally
				{
					pad._Imager.Dropping = null;
					pad._Imager.DropTarget = null;
					pad._Imager.UpdateLights();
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
				var a = Box(pad, MapCode.ButtonA);
				a.Enabled = false;
				try
				{
					Assert.AreEqual(false, takesAt(middle(MapCode.ButtonA), "Button 1"), where + "the A box takes Button 1 while it is off.");
				}
				finally
				{
					a.Enabled = true;
				}
			});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The hand a dragged chip is carried in is drawn at the size asked, white outlined in black, holding its middle, with nothing in its corners")]
		public void The_grabbing_hand_is_drawn_round_its_middle()
		{
			foreach (var size in new[] { 32, 48, 64 })
				using (var hand = InputChipGroup.DrawGrabbing(size))
				{
					Assert.AreEqual(new Size(size, size), hand.Size, size + " px: the hand is drawn at another size.");
					foreach (var corner in new[] { new Point(0, 0), new Point(size - 1, 0), new Point(0, size - 1), new Point(size - 1, size - 1) })
						Assert.AreEqual(0, hand.GetPixel(corner.X, corner.Y).A, size + " px: the hand reaches the corner " + corner + ".");
					var colours = new System.Collections.Generic.HashSet<int>();
					for (var y = 0; y < size; y++)
						for (var x = 0; x < size; x++)
						{
							var c = hand.GetPixel(x, y);
							if (c.A == 255)
								colours.Add(c.ToArgb());
						}
					Assert.IsTrue(colours.Contains(Color.White.ToArgb()) && colours.Contains(Color.Black.ToArgb()), size + " px: the hand is not white outlined in black.");
					// The cursor's point is its middle, where the hand holds the chip.
					Assert.AreEqual(255, hand.GetPixel(size / 2, size / 2).A, size + " px: the middle of the picture is not on the hand.");
				}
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
