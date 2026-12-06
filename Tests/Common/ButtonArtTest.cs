// @under-test: App.v4/Controls/ButtonArt.cs, App.v4/Controls/ButtonArt.Generated.cs, App.v4/Controls/AxisToButtonUserControl.cs, scripts/art/build_controller_vector, scripts/art/buttons/X360_Buttons.svg
// @area: ui   @layer: unit
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.XInput;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;

namespace x360ce.Tests
{
	/// <summary>
	/// The pictures of the Buttons page are vector art from the owner's X360_Buttons.svg: at rest they have the art's colours
	/// in each theme, and pressed the face turns the theme's green with the letter or symbol dark, the edge and the arrow as
	/// they were. Nothing is a bitmap laid over them.
	/// </summary>
	[TestClass]
	public class ButtonArtTest
	{
		public TestContext TestContext { get; set; }

		/// <summary>The buttons of the page, in the order of the art's cells.</summary>
		static readonly GamepadButtonFlags[] Buttons =
		{
			GamepadButtonFlags.A, GamepadButtonFlags.B, GamepadButtonFlags.X, GamepadButtonFlags.Y,
			GamepadButtonFlags.LeftShoulder, GamepadButtonFlags.RightShoulder, GamepadButtonFlags.Back, GamepadButtonFlags.Start,
			GamepadButtonFlags.LeftThumb, GamepadButtonFlags.RightThumb,
			GamepadButtonFlags.DPadUp, GamepadButtonFlags.DPadDown, GamepadButtonFlags.DPadLeft, GamepadButtonFlags.DPadRight,
		};

		static string ArtFolder
		{
			get { return Path.Combine(Ui.RepoRoot.FullName, "scripts", "art", "buttons"); }
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The generated file records the SHA-256 of the SVG master, and it is the master's own, so it was made from the art as it is")]
		public void The_generated_file_is_current()
		{
			var generated = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Controls", "ButtonArt.Generated.cs"));
			var recorded = Regex.Matches(generated, @"^// (\S+\.svg) sha256 ([0-9a-f]{64})\r?$", RegexOptions.Multiline).Cast<Match>()
				.ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
			var masters = Directory.GetFiles(ArtFolder, "*.svg").Select(Path.GetFileName).ToArray();
			CollectionAssert.AreEquivalent(masters, recorded.Keys.ToArray(), "The generated file does not record every SVG in scripts/art/buttons, and no other.");
			foreach (var name in masters)
				Assert.AreEqual(recorded[name], ControllerArtTest.Sha256(Path.Combine(ArtFolder, name)),
					name + " changed after ButtonArt.Generated.cs was made: run scripts/art/build_controller_vector.");
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The art has a picture for each of the 14 buttons and the arrow: an edge, one face and one letter or symbol each, drawn in that order")]
		public void Every_button_has_its_picture()
		{
			foreach (var button in Buttons)
			{
				var pieces = ButtonArt.GetPieces(button);
				Assert.IsNotNull(pieces, button + " has no picture.");
				var roles = pieces.Select(x => x.Role).ToArray();
				Assert.AreEqual(1, roles.Count(x => x == ButtonArt.PieceRole.Face), button + " has not one face.");
				Assert.AreEqual(1, roles.Count(x => x == ButtonArt.PieceRole.Symbol), button + " has not one letter or symbol.");
				Assert.IsTrue(roles.Count(x => x == ButtonArt.PieceRole.Body) >= 1, button + " has no edge.");
				CollectionAssert.AreEqual(roles.OrderBy(x => (int)x).ToList(), roles.ToList(), button + "'s shapes are not drawn edge, face, symbol.");
				foreach (var piece in pieces)
					Assert.IsTrue(RectangleF.Inflate(new RectangleF(0, 0, ButtonArt.CellSide, ButtonArt.CellSide), 0.1f, 0.1f).Contains(piece.Path.GetBounds()),
						button + " has a shape outside its cell.");
			}
			Assert.AreEqual(1, ButtonArt.GetArrowPieces().Length);
			Assert.AreEqual(ButtonArt.PieceRole.Arrow, ButtonArt.GetArrowPieces()[0].Role);
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The art's only colours that are not grey are the theme's blue, green, yellow and red, so a change to the theme's colours shows here")]
		public void The_art_uses_the_themes_colours()
		{
			var svg = File.ReadAllText(Path.Combine(ArtFolder, "X360_Buttons.svg"));
			var coloured = Regex.Matches(svg, @"fill:#([0-9A-Fa-f]{6})").Cast<Match>()
				.Select(x => ColorTranslator.FromHtml("#" + x.Groups[1].Value))
				.Where(x => Math.Max(x.R, Math.Max(x.G, x.B)) - Math.Min(x.R, Math.Min(x.G, x.B)) >= 24)
				.Select(x => x.ToArgb()).Distinct().OrderBy(x => x).ToArray();
			var theme = new[] { NavImageType.Normal, NavImageType.Active, NavImageType.Over, NavImageType.Record }
				.Select(x => PadControlImager.LightColor(x).ToArgb()).OrderBy(x => x).ToArray();
			CollectionAssert.AreEqual(theme, coloured, "The art's coloured fills are not the theme's four state colours.");
		}

		/// <summary>The colour a shape of a button's picture has, as the owner's art gives it.</summary>
		/// <remarks>
		/// Edge #3C3C3C in the light theme and #7A7A7A in the dark; the face #626262, but #B0B0B0 on the bumpers, Back and Start; the
		/// letters of A, B, X and Y in the theme's green, red, blue and yellow, and every other symbol in the edge's colour; the
		/// arrow #DEDEDE and #454545. Pressed, the face is the theme's green and the letter or symbol is #3C3C3C.
		/// </remarks>
		static Color Expected(GamepadButtonFlags button, ButtonArt.PieceRole role, bool dark, bool on)
		{
			var edge = dark ? Color.FromArgb(0x7A, 0x7A, 0x7A) : Color.FromArgb(0x3C, 0x3C, 0x3C);
			switch (role)
			{
				case ButtonArt.PieceRole.Arrow:
					return dark ? Color.FromArgb(0x45, 0x45, 0x45) : Color.FromArgb(0xDE, 0xDE, 0xDE);
				case ButtonArt.PieceRole.Body:
					return edge;
				case ButtonArt.PieceRole.Face:
					if (on)
						return PadControlImager.LightColor(NavImageType.Active);
					var light = button == GamepadButtonFlags.LeftShoulder || button == GamepadButtonFlags.RightShoulder
						|| button == GamepadButtonFlags.Back || button == GamepadButtonFlags.Start;
					return light ? Color.FromArgb(0xB0, 0xB0, 0xB0) : Color.FromArgb(0x62, 0x62, 0x62);
				default:
					if (on)
						return Color.FromArgb(0x3C, 0x3C, 0x3C);
					switch (button)
					{
						case GamepadButtonFlags.A: return PadControlImager.LightColor(NavImageType.Active);
						case GamepadButtonFlags.B: return PadControlImager.LightColor(NavImageType.Record);
						case GamepadButtonFlags.X: return PadControlImager.LightColor(NavImageType.Normal);
						case GamepadButtonFlags.Y: return PadControlImager.LightColor(NavImageType.Over);
						default: return edge;
					}
			}
		}

		/// <summary>
		/// A point of a shape that no later shape covers and that stands clear of every edge by <paramref name="clear"/>
		/// millimetres, where its colour shows undisturbed.
		/// </summary>
		static PointF Clear(ButtonArt.Piece[] pieces, int index, float clear)
		{
			var piece = pieces[index];
			var later = pieces.Skip(index + 1).ToArray();
			Func<float, float, bool> shows = (x, y) => piece.Path.IsVisible(x, y) && !later.Any(l => l.Path.IsVisible(x, y));
			var b = piece.Path.GetBounds();
			var ring = new[] { -clear, 0f, clear };
			for (var y = b.Top; y <= b.Bottom; y += 1.5f)
				for (var x = b.Left; x <= b.Right; x += 1.5f)
					if (ring.All(dy => ring.All(dx => shows(x + dx, y + dy))))
						return new PointF(x, y);
			Assert.Fail("No clear point on the shape " + index + " (" + piece.Role + ").");
			return PointF.Empty;
		}

		static Bitmap Render(GamepadButtonFlags button, int side, bool dark, bool on, Color page, bool enabled)
		{
			return Render(button, new Size(side, side), dark, on, page, enabled);
		}

		static Bitmap Render(GamepadButtonFlags button, Size size, bool dark, bool on, Color page, bool enabled)
		{
			var bitmap = new Bitmap(size.Width, size.Height);
			using (var g = Graphics.FromImage(bitmap))
			{
				g.Clear(page);
				var box = new RectangleF(0, 0, size.Width, size.Height);
				if (button == GamepadButtonFlags.None)
					ButtonArt.DrawArrow(g, box, dark);
				else
					ButtonArt.Draw(g, box, button, dark, on, page, enabled);
			}
			return bitmap;
		}

		static Color Sample(Bitmap bitmap, PointF cell)
		{
			return Sample(bitmap, bitmap.Size, cell);
		}

		static void AssertColor(Color expected, Color actual, string what)
		{
			Assert.IsTrue(Math.Abs(expected.R - actual.R) <= 3 && Math.Abs(expected.G - actual.G) <= 3 && Math.Abs(expected.B - actual.B) <= 3,
				string.Format("{0}: drawn {1}, not {2}.", what, ColorTranslator.ToHtml(actual), ColorTranslator.ToHtml(expected)));
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("Every shape of every button's picture has the art's colour in the light and the dark theme, at rest and pressed, enabled and greyed out")]
		public void Every_shape_has_its_colour_in_each_theme_and_state()
		{
			Ui.OnUiThread(() =>
			{
				var page = Color.FromArgb(0x20, 0x20, 0x20);
				foreach (var dark in new[] { false, true })
					foreach (var on in new[] { false, true })
						foreach (var enabled in new[] { true, false })
							foreach (var button in Buttons)
								using (var bitmap = Render(button, 192, dark, on, page, enabled))
								{
									var pieces = ButtonArt.GetPieces(button);
									for (var i = 0; i < pieces.Length; i++)
									{
										var expected = Expected(button, pieces[i].Role, dark, on);
										if (!enabled)
											expected = ButtonArt.Faded(expected, page);
										AssertColor(expected, Sample(bitmap, Clear(pieces, i, 9f)),
											string.Format("{0} {1}, {2}, {3}, its {4}", dark ? "Dark" : "Light", on ? "pressed" : "at rest", enabled ? "enabled" : "greyed out", button, pieces[i].Role));
									}
								}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The arrow has the art's grey in each theme")]
		public void The_arrow_has_its_colour_in_each_theme()
		{
			Ui.OnUiThread(() =>
			{
				var pieces = ButtonArt.GetArrowPieces();
				foreach (var dark in new[] { false, true })
					using (var bitmap = Render(GamepadButtonFlags.None, 192, dark, false, Color.Gray, true))
						AssertColor(Expected(GamepadButtonFlags.None, ButtonArt.PieceRole.Arrow, dark, false), Sample(bitmap, Clear(pieces, 0, 9f)),
							(dark ? "Dark" : "Light") + " arrow");
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("memory")]
		[Description("The outlines are built once and shared: a picture drawn again and again takes no new path and no handle")]
		public void Drawing_takes_no_new_path_or_handle()
		{
			Ui.OnUiThread(() =>
			{
				var first = ButtonArt.GetPieces(GamepadButtonFlags.A);
				Assert.AreSame(first[0].Path, ButtonArt.GetPieces(GamepadButtonFlags.A)[0].Path, "The outline is built again for each use.");
				using (var bitmap = new Bitmap(24, 24))
				using (var g = Graphics.FromImage(bitmap))
				{
					Func<int> handles = () => MemoryLeak.Measure(Process.GetCurrentProcess()).GdiHandles;
					Action draw = () =>
					{
						foreach (var button in Buttons)
							ButtonArt.Draw(g, new RectangleF(0, 0, 24, 24), button, false, true, Color.Black, true);
						ButtonArt.DrawArrow(g, new RectangleF(0, 0, 24, 24), true);
					};
					draw();
					var before = handles();
					for (var i = 0; i < 300; i++)
						draw();
					Assert.IsTrue(handles() - before <= 3, "Drawing the pictures 300 times took " + (handles() - before) + " GDI handles.");
				}
			});
		}

		/// <summary>One row of the Buttons page for a button, shown on a themed window, handed to <paramref name="measure"/> with the theme it is in.</summary>
		static void OnRow(GamepadButtonFlags button, Action<AxisToButtonUserControl, string> measure)
		{
			ButtonIconTest.OnEverySurface(new Func<Control>[] { () => new AxisToButtonUserControl { GamepadButton = button } }, (window, when) =>
				measure(ButtonIconTest.All(window).OfType<AxisToButtonUserControl>().Single(), when));
		}

		static State Pressed(GamepadButtonFlags buttons)
		{
			var state = new State();
			state.Gamepad.Buttons = buttons;
			return state;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A row's picture is the art's: at rest its face is grey, pressed it is the theme's green, and when the theme changes it follows, at the screen's scale")]
		public void A_row_shows_its_button_pressed_and_follows_the_theme()
		{
			foreach (var button in new[] { GamepadButtonFlags.A, GamepadButtonFlags.Back, GamepadButtonFlags.LeftThumb, GamepadButtonFlags.DPadLeft })
				OnRow(button, (row, when) =>
				{
					var picture = row.ButtonImagePictureBox;
					var pieces = ButtonArt.GetPieces(button);
					var face = Array.FindIndex(pieces, x => x.Role == ButtonArt.PieceRole.Face);
					// A clear point is about a pixel from every edge, as the picture is small.
					var clear = 1.6f * ButtonArt.CellSide / Math.Min(picture.Width, picture.Height);
					var facePoint = Clear(pieces, face, clear);
					Action<bool, string> look = (on, state) =>
					{
						row.Refresh(Pressed(on ? button : GamepadButtonFlags.None));
						using (var bitmap = PadGeometryTest.Draw(picture))
							AssertColor(Expected(button, ButtonArt.PieceRole.Face, FormsTheme.IsDark, on), Sample(bitmap, picture.Size, facePoint), when + " " + button + " " + state + ", the face");
					};
					look(false, "at rest");
					look(true, "pressed");
					look(false, "released");
				});
		}

		/// <summary>The pixel of a picture drawn in a box where a point of its cell lands.</summary>
		static Color Sample(Bitmap bitmap, Size box, PointF cell)
		{
			var square = ButtonArt.Fit(new RectangleF(0, 0, box.Width, box.Height));
			return bitmap.GetPixel((int)(square.X + cell.X / ButtonArt.CellSide * square.Width), (int)(square.Y + cell.Y / ButtonArt.CellSide * square.Height));
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A state update that changes nothing about the button draws nothing; a press and a release each draw once")]
		public void A_row_is_drawn_only_when_its_button_changes()
		{
			OnRow(GamepadButtonFlags.B, (row, when) =>
			{
				// Counted as the picture is asked to be drawn, which a window shown off every screen is never told to do.
				var paints = 0;
				row.ButtonImagePictureBox.Invalidated += (s, e) => paints++;
				row.Refresh(Pressed(GamepadButtonFlags.None));
				Application.DoEvents();
				var rest = paints;
				for (var i = 0; i < 200; i++)
				{
					row.Refresh(Pressed(GamepadButtonFlags.None));
					row.Refresh(Pressed(GamepadButtonFlags.A));
				}
				Application.DoEvents();
				Assert.AreEqual(rest, paints, when + ": the picture was drawn for updates that did not change it.");
				row.Refresh(Pressed(GamepadButtonFlags.B));
				Application.DoEvents();
				Assert.AreEqual(rest + 1, paints, when + ": a press did not draw the picture once.");
				for (var i = 0; i < 200; i++)
					row.Refresh(Pressed(GamepadButtonFlags.B | GamepadButtonFlags.X));
				Application.DoEvents();
				Assert.AreEqual(rest + 1, paints, when + ": the picture was drawn again while the button stayed pressed.");
				row.Refresh(Pressed(GamepadButtonFlags.None));
				Application.DoEvents();
				Assert.AreEqual(rest + 2, paints, when + ": a release did not draw the picture once.");
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("A row made unavailable draws its picture greyed out, and the arrow beside it as it was, in both themes")]
		public void An_unavailable_row_draws_its_picture_greyed_out()
		{
			OnRow(GamepadButtonFlags.Y, (row, when) =>
			{
				var picture = row.ButtonImagePictureBox;
				var pieces = ButtonArt.GetPieces(GamepadButtonFlags.Y);
				var face = Array.FindIndex(pieces, x => x.Role == ButtonArt.PieceRole.Face);
				var point = Clear(pieces, face, 1.6f * ButtonArt.CellSide / Math.Min(picture.Width, picture.Height));
				var expected = Expected(GamepadButtonFlags.Y, ButtonArt.PieceRole.Face, FormsTheme.IsDark, false);
				row.Enabled = false;
				using (var bitmap = PadGeometryTest.Draw(picture))
					AssertColor(ButtonArt.Faded(expected, picture.BackColor), Sample(bitmap, picture.Size, point), when + " greyed out face");
				row.Enabled = true;
				using (var bitmap = PadGeometryTest.Draw(picture))
					AssertColor(expected, Sample(bitmap, picture.Size, point), when + " face again enabled");
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("When the theme changes, a row open at the time draws the new theme's colours")]
		public void A_row_follows_a_theme_change()
		{
			Ui.OnUiThread(() =>
			{
				try
				{
					FormsTheme.SetTheme(ThemeType.Light);
					using (var row = new AxisToButtonUserControl { GamepadButton = GamepadButtonFlags.LeftThumb })
					using (var form = new Form { ClientSize = new Size(600, 80), StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ShowInTaskbar = false })
					{
						form.Controls.Add(row);
						form.Show();
						var picture = row.ButtonImagePictureBox;
						var pieces = ButtonArt.GetPieces(GamepadButtonFlags.LeftThumb);
						// The dark theme keeps the face and changes the edge and the dot on the face, which is the one to look at.
						var point = Clear(pieces, Array.FindIndex(pieces, x => x.Role == ButtonArt.PieceRole.Symbol), 1.6f * ButtonArt.CellSide / Math.Min(picture.Width, picture.Height));
						using (var bitmap = PadGeometryTest.Draw(picture))
							AssertColor(Expected(GamepadButtonFlags.LeftThumb, ButtonArt.PieceRole.Symbol, false, false), Sample(bitmap, picture.Size, point), "Light theme");
						FormsTheme.SetTheme(ThemeType.Dark);
						Application.DoEvents();
						using (var bitmap = PadGeometryTest.Draw(picture))
							AssertColor(Expected(GamepadButtonFlags.LeftThumb, ButtonArt.PieceRole.Symbol, true, false), Sample(bitmap, picture.Size, point), "Dark theme");
					}
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The letter of A, B, X and Y stands out from the button's face on the page's colour, at a contrast of 1.5 or more, and of 1.2 or more greyed out, in both themes")]
		public void Face_button_letters_stand_out_from_their_colour()
		{
			var faults = new List<string>();
			Ui.OnUiThread(() =>
			{
				foreach (var dark in new[] { false, true })
				{
					var page = dark ? Color.FromArgb(0x1E, 0x1E, 0x1E) : SystemColors.Control;
					foreach (var enabled in new[] { true, false })
						foreach (var button in new[] { GamepadButtonFlags.A, GamepadButtonFlags.B, GamepadButtonFlags.X, GamepadButtonFlags.Y })
							using (var bitmap = Render(button, 192, dark, false, page, enabled))
							{
								var pieces = ButtonArt.GetPieces(button);
								var letter = Sample(bitmap, Clear(pieces, Array.FindIndex(pieces, x => x.Role == ButtonArt.PieceRole.Symbol), 9f));
								var face = Sample(bitmap, Clear(pieces, Array.FindIndex(pieces, x => x.Role == ButtonArt.PieceRole.Face), 9f));
								var contrast = TextColourTest.Contrast(letter, face);
								TestContext.WriteLine(string.Format("{0}, {1}, {2}: letter to colour {3:0.00}", dark ? "dark" : "light", enabled ? "shown" : "greyed out", button, contrast));
								if (contrast < (enabled ? 1.5 : 1.2))
									faults.Add(string.Format("{0}, {1}, {2}: letter to colour {3:0.00}", dark ? "dark" : "light", enabled ? "shown" : "greyed out", button, contrast));
							}
				}
			});
			Assert.AreEqual(0, faults.Count, faults.Count + " letter(s) do not stand out:" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

		/// <summary>The folder a picture of the page is saved in, to be looked at, when the environment names one.</summary>
		static readonly string PictureFolder = Environment.GetEnvironmentVariable("X360CE_TEST_PICTURES");

		/// <summary>How many pixels of a picture are the theme's pressed green.</summary>
		static int GreenPixels(Bitmap bitmap)
		{
			var green = PadControlImager.LightColor(NavImageType.Active);
			var count = 0;
			for (var y = 0; y < bitmap.Height; y++)
				for (var x = 0; x < bitmap.Width; x++)
				{
					var c = bitmap.GetPixel(x, y);
					if (Math.Abs(c.R - green.R) <= 3 && Math.Abs(c.G - green.G) <= 3 && Math.Abs(c.B - green.B) <= 3)
						count++;
				}
			return count;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("On a Controller tab's Buttons page at 100, 125 and 150 %, in both themes, each row's picture is the art drawn at its box's size in the button's state, and a pressed button shows more of the theme's green than it does at rest")]
		public void The_page_shows_pressed_buttons_green_at_every_scale()
		{
			var pressed = GamepadButtonFlags.A | GamepadButtonFlags.Back | GamepadButtonFlags.LeftThumb | GamepadButtonFlags.DPadLeft;
			foreach (var zoom in new[] { 1f, 1.25f, 1.5f })
				ButtonIconTest.OnEverySurface(new Func<Control>[] { () => OptionsLayoutTest.MainWindowAtDefaultSize(new PadControl(MapTo.Controller1), "Controller 1") }, (form, when) =>
				{
					var pad = PadPageShortWindowTest.Descendants(form).OfType<PadControl>().Single();
					pad.PadTabControl.SelectedTab = pad.ButtonsTabPage;
					Application.DoEvents();
					var rows = ButtonIconTest.All(pad.ButtonsTabPage).OfType<AxisToButtonUserControl>().ToList();
					Assert.AreEqual(14, rows.Count);
					var atRest = new Dictionary<GamepadButtonFlags, int>();
					foreach (var set in new[] { GamepadButtonFlags.None, pressed })
					{
						foreach (var row in rows)
							row.Refresh(Pressed(set));
						if (!string.IsNullOrEmpty(PictureFolder))
						{
							Directory.CreateDirectory(PictureFolder);
							using (var bitmap = new Bitmap(form.Width, form.Height))
							{
								form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
								bitmap.Save(Path.Combine(PictureFolder, string.Format("buttons-page-{0}-{1}.png",
									when.Replace(" ", "-").Replace("%", ""), set == GamepadButtonFlags.None ? "rest" : "pressed")), System.Drawing.Imaging.ImageFormat.Png);
							}
						}
						foreach (var row in rows)
						{
							var on = (set & row.GamepadButton) == row.GamepadButton;
							var picture = row.ButtonImagePictureBox;
							var what = string.Format("{0}, {1}, {2} (picture {3})", when, set == GamepadButtonFlags.None ? "at rest" : "some pressed", row.GamepadButton, picture.Size);
							using (var shown = PadGeometryTest.Draw(picture))
							using (var expected = Render(row.GamepadButton, picture.Size, FormsTheme.IsDark, on, picture.BackColor, picture.Enabled))
							{
								for (var y = 0; y < shown.Height; y++)
									for (var x = 0; x < shown.Width; x++)
									{
										var a = shown.GetPixel(x, y);
										var b = expected.GetPixel(x, y);
										Assert.IsTrue(Math.Abs(a.R - b.R) <= 2 && Math.Abs(a.G - b.G) <= 2 && Math.Abs(a.B - b.B) <= 2,
											string.Format("{0}: pixel {1},{2} is {3}, the art's is {4}.", what, x, y, ColorTranslator.ToHtml(a), ColorTranslator.ToHtml(b)));
									}
								var green = GreenPixels(shown);
								if (set == GamepadButtonFlags.None)
									atRest[row.GamepadButton] = green;
								else if (on)
									Assert.IsTrue(green > atRest[row.GamepadButton], what + ": a pressed button shows no more green than at rest (" + green + " pixels).");
								else
									Assert.AreEqual(atRest[row.GamepadButton], green, what + ": a button left alone changed.");
							}
						}
					}
				}, zoom: zoom);
		}

		/// <summary>
		/// The arrow is a flat shape. Drawn anti-aliased, the colour only deepens from the page's to the arrow's across each of
		/// its rows and fades back, with no ring just inside its edge that would read as a border.
		/// </summary>
		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The arrow beside a button is the art's grey with no ring at its edge: across each of its rows the colour only deepens from the page's to the arrow's and fades back, in both themes, at the screen's scale")]
		public void Arrow_has_no_ring_at_its_edge()
		{
			var faults = new List<string>();
			var rows = 0;
			ButtonIconTest.OnEverySurface(new Func<Control>[] { () => new AxisToButtonUserControl { GamepadButton = GamepadButtonFlags.A } }, (window, when) =>
			{
				var row = ButtonIconTest.All(window).OfType<AxisToButtonUserControl>().Single();
				var arrow = row.ArrowPictureBox;
				using (var bitmap = new Bitmap(arrow.Width, arrow.Height))
				{
					arrow.DrawToBitmap(bitmap, new Rectangle(Point.Empty, arrow.Size));
					var page = bitmap.GetPixel(0, 0);
					for (var y = 0; y < bitmap.Height; y++)
					{
						// How far each pixel of the row has gone from the page's grey towards the arrow's.
						var depths = Enumerable.Range(0, bitmap.Width).Select(x => Math.Abs(bitmap.GetPixel(x, y).R - page.R)).ToList();
						var deepest = depths.Max();
						if (deepest == 0)
							continue;
						rows++;
						var first = depths.IndexOf(deepest);
						var last = depths.LastIndexOf(deepest);
						var rises = Enumerable.Range(1, first).All(x => depths[x] >= depths[x - 1]);
						var flat = Enumerable.Range(first, last - first + 1).All(x => depths[x] == deepest);
						var falls = Enumerable.Range(last + 1, depths.Count - last - 1).All(x => depths[x] <= depths[x - 1]);
						if (!rises || !flat || !falls)
							faults.Add(string.Format("{0}: row {1} of the arrow has a ring: {2}", when, y, string.Join(" ", depths)));
					}
				}
			});
			Assert.IsTrue(rows > 0, "No arrow is drawn.");
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

	}
}
