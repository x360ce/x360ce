// @under-test: App.v4/Common/AppHelper.cs
// @area: ui   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using x360ce.App;

namespace x360ce.Tests
{
	/// <summary>
	/// The lights that say what state a controller tab is in, and whether they can be told apart.
	/// </summary>
	/// <remarks>
	/// Colour is the entire message: the light says which of five states a tab is in and nothing else.
	/// The glass ones spent most of their height on a near-black rim and a white highlight, so about a
	/// third of the icon actually showed the colour, and at any distance green and grey were the same
	/// dark smudge - which is exactly the state pair somebody most needs to tell apart, because one
	/// means working and the other means nothing is set up.
	///
	/// So the icons are drawn instead of loaded: they fill the space they are given, the colour is
	/// what they are mostly made of, and adding a state costs a colour rather than a picture file.
	/// </remarks>
	[TestClass]
	public class StatusIconTest
	{
		static readonly string[] All =
		{
			AppHelper.StatusGreen, AppHelper.StatusRed, AppHelper.StatusAmber, AppHelper.StatusOrange,
			AppHelper.StatusBlue, AppHelper.StatusGrey, AppHelper.StatusGreyDark,
		};

		/// <summary>How much of the icon is drawn on at all.</summary>
		static int Covered(Bitmap image)
		{
			var count = 0;
			for (var y = 0; y < image.Height; y++)
				for (var x = 0; x < image.Width; x++)
					if (image.GetPixel(x, y).A > 200)
						count++;
			return count;
		}

		/// <summary>
		/// How the three primaries of light reach somebody with full colour vision, and somebody with no red or no green cones,
		/// as Machado, Oliveira and Fernandes (2009) simulate it at full strength.
		/// </summary>
		static readonly Dictionary<string, double[,]> Visions = new Dictionary<string, double[,]>
		{
			{ "somebody with full colour vision", new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } } },
			{ "somebody with no red cones (protanopia)", new double[,] {
				{ 0.152286, 1.052583, -0.204868 },
				{ 0.114503, 0.786281, 0.099216 },
				{ -0.003882, -0.048116, 1.051998 } } },
			{ "somebody with no green cones (deuteranopia)", new double[,] {
				{ 0.367322, 0.860646, -0.227968 },
				{ 0.280085, 0.672501, 0.047413 },
				{ -0.011820, 0.042940, 0.968881 } } },
		};

		/// <summary>A colour as one of <see cref="Visions"/> sees it, as light: each primary from 0 to 1, in proportion to how much there is.</summary>
		static double[] Seen(Color colour, double[,] vision)
		{
			var light = new[] { Light(colour.R), Light(colour.G), Light(colour.B) };
			var seen = new double[3];
			for (var i = 0; i < 3; i++)
				seen[i] = Math.Max(0, Math.Min(1, vision[i, 0] * light[0] + vision[i, 1] * light[1] + vision[i, 2] * light[2]));
			return seen;
		}

		/// <summary>An sRGB value as the light it stands for, from 0 to 1.</summary>
		static double Light(byte value)
		{
			var v = value / 255.0;
			return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
		}

		/// <summary>How far apart two colours of light look: their distance in CIELAB (CIE 1976), where about 2.3 is just noticeable.</summary>
		static double Apart(double[] a, double[] b)
		{
			var p = Lab(a);
			var q = Lab(b);
			return Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]) + (p[2] - q[2]) * (p[2] - q[2]));
		}

		/// <summary>Light in sRGB's primaries as CIELAB lightness, red to green and yellow to blue, in daylight (D65).</summary>
		static double[] Lab(double[] light)
		{
			var x = LabCurve((0.4124 * light[0] + 0.3576 * light[1] + 0.1805 * light[2]) / 0.95047);
			var y = LabCurve(0.2126 * light[0] + 0.7152 * light[1] + 0.0722 * light[2]);
			var z = LabCurve((0.0193 * light[0] + 0.1192 * light[1] + 0.9505 * light[2]) / 1.08883);
			return new[] { 116 * y - 16, 500 * (x - y), 200 * (y - z) };
		}

		/// <summary>CIELAB's curve: a cube root, and a straight line near black.</summary>
		static double LabCurve(double t)
		{
			return t > 216.0 / 24389 ? Math.Pow(t, 1.0 / 3) : (24389.0 / 27 * t + 16) / 116;
		}

		[TestMethod, TestCategory("ui")]
		[Description("A light is a flat circle fourteen pixels across in the middle of a sixteen pixel icon, with no line round it, its two halves meeting down its middle")]
		public void A_light_is_a_circle_without_a_border()
		{
			foreach (var hex in All)
			{
				Assert.AreEqual(System.Windows.Forms.SystemInformation.SmallIconSize.Width, AppHelper.GetStatusIcon(hex).Width, "A light is not drawn at the screen's icon size.");
				var image = AppHelper.GetStatusIcon(hex, 16);
				Assert.AreEqual(16, image.Width);
				Assert.AreEqual(16, image.Height);
				var wanted = ColorTranslator.FromHtml(hex).ToArgb();
				// A 14 pixel circle covers about 154 pixels, those on its soft edge in part.
				var covered = Covered(image);
				Assert.IsTrue(covered >= 130 && covered <= 160, hex + ": " + covered + " pixels covered, not a 14 pixel circle's.");
				for (var i = 0; i < 16; i++)
					foreach (var outside in new[] { new Point(i, 0), new Point(i, 15), new Point(0, i), new Point(15, i) })
						Assert.AreEqual(0, image.GetPixel(outside.X, outside.Y).A, hex + ": drawn at " + outside + ", outside the circle.");
				foreach (var corner in new[] { new Point(2, 2), new Point(13, 2), new Point(2, 13), new Point(13, 13) })
					Assert.IsTrue(image.GetPixel(corner.X, corner.Y).A < 128, hex + ": " + corner + " is drawn, so the light has corners.");
				// No line round it: just inside the edge is the colour of the middle.
				foreach (var inside in new[] { new Point(2, 8), new Point(13, 8), new Point(8, 2), new Point(8, 13), new Point(8, 8) })
					Assert.AreEqual(wanted, image.GetPixel(inside.X, inside.Y).ToArgb(), hex + ": " + inside + " is not the colour itself.");
			}
			var halves = AppHelper.GetStatusIcon(AppHelper.StatusGreen, AppHelper.StatusBlue, 16);
			Assert.AreEqual(ColorTranslator.FromHtml(AppHelper.StatusGreen).ToArgb(), halves.GetPixel(7, 8).ToArgb(), "The left half.");
			Assert.AreEqual(ColorTranslator.FromHtml(AppHelper.StatusBlue).ToArgb(), halves.GetPixel(8, 8).ToArgb(), "The right half.");
		}

		[TestMethod, TestCategory("ui")]
		[Description("A light is mostly the colour it stands for")]
		public void A_light_is_mostly_the_colour_it_stands_for()
		{
			// Not a rim and a highlight with a little colour between them. The middle of the icon has
			// to be the colour asked for, near enough that somebody would name it correctly.
			foreach (var hex in All)
			{
				var wanted = ColorTranslator.FromHtml(hex);
				var middle = AppHelper.GetStatusIcon(hex, 16).GetPixel(8, 9);
				var apart = Math.Abs(middle.R - wanted.R) + Math.Abs(middle.G - wanted.G) + Math.Abs(middle.B - wanted.B);
				Assert.IsTrue(apart < 60,
					"The middle of the " + hex + " light is " + ColorTranslator.ToHtml(middle) +
					", which is not the colour it is meant to be showing.");
			}
		}

		[TestMethod, TestCategory("ui"), TestCategory("critical")]
		[Description("Working and nothing-set-up do not look alike, even to somebody who cannot tell red from green")]
		public void Working_and_nothing_set_up_do_not_look_alike()
		{
			// The pair that matters most and read the same before: green means the game is receiving
			// what the person presses, grey means nothing is set up at all. About one man in twelve sees
			// red and green closer together than others do, and some cannot tell them apart at all, so the
			// pair is compared as they see it too. To them the green turns a dull yellow while the grey,
			// which has no hue, stays grey.
			var green = AppHelper.GetStatusIcon(AppHelper.StatusGreen).GetPixel(8, 9);
			foreach (var hex in new[] { AppHelper.StatusGrey, AppHelper.StatusGreyDark })
			{
				var grey = AppHelper.GetStatusIcon(hex).GetPixel(8, 9);
				foreach (var vision in Visions)
				{
					// Kept more than 20 apart, nearly ten times the smallest difference anybody notices, so the two are
					// told apart at a glance.
					var apart = Apart(Seen(green, vision.Value), Seen(grey, vision.Value));
					Assert.IsTrue(apart > 20,
						"Working and nothing-set-up (" + hex + ") are only " + apart.ToString("0.0") + " apart as " +
						vision.Key + " sees them, so to that person the two look alike.");
				}
			}
		}

		[TestMethod, TestCategory("ui")]
		[Description("Nothing set up is pale grey in the light theme and dark grey in the dark theme")]
		public void Nothing_set_up_follows_the_theme()
		{
			// Pale grey reads as absence beside light backgrounds and as a lit light beside dark ones.
			Ui.OnUiThread(() =>
			{
				try
				{
					JocysCom.ClassLibrary.Controls.Themes.FormsTheme.SetTheme(JocysCom.ClassLibrary.Controls.Themes.ThemeType.Dark);
					Assert.AreEqual(AppHelper.StatusGreyDark, AppHelper.StatusOff, "The dark theme lights nothing-set-up pale.");
				}
				finally
				{
					JocysCom.ClassLibrary.Controls.Themes.FormsTheme.SetTheme(JocysCom.ClassLibrary.Controls.Themes.ThemeType.Light);
				}
				Assert.AreEqual(AppHelper.StatusGrey, AppHelper.StatusOff, "The light theme lights nothing-set-up dark.");
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("Every state looks different from every other")]
		public void Every_state_looks_different_from_every_other()
		{
			// Five lights, five meanings. Two that look alike leave the person guessing which one they
			// are looking at, which is the position no colour at all would put them in.
			for (var i = 0; i < All.Length; i++)
				for (var j = i + 1; j < All.Length; j++)
				{
					var a = AppHelper.GetStatusIcon(All[i]).GetPixel(8, 9);
					var b = AppHelper.GetStatusIcon(All[j]).GetPixel(8, 9);
					var apart = Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
					Assert.IsTrue(apart > 40,
						All[i] + " and " + All[j] + " differ by only " + apart + " across all three " +
						"channels, which is not enough to tell one from the other.");
				}
		}

		[TestMethod, TestCategory("ui"), TestCategory("critical")]
		[Description("The warnings run from mild to serious, and look it")]
		public void The_warnings_run_from_mild_to_serious()
		{
			// Three warm lights, and which is worse than which has to be visible without reading anything.
			// Amber: something is there and nothing of ours drives it. Orange: it works, but a game reads
			// it as a different player - a thing that can be put right by reordering. Red: nothing reaches
			// the game at all. Less green in each, so it reddens as it worsens.
			var amber = AppHelper.GetStatusIcon(AppHelper.StatusAmber).GetPixel(8, 9);
			var orange = AppHelper.GetStatusIcon(AppHelper.StatusOrange).GetPixel(8, 9);
			var red = AppHelper.GetStatusIcon(AppHelper.StatusRed).GetPixel(8, 9);
			Assert.IsTrue(amber.G > orange.G, "Orange is not redder than amber, so the milder warning " +
				"looks like the worse one.");
			Assert.IsTrue(orange.G > red.G, "Red is not redder than orange, so the worst state does not " +
				"look like the worst state.");
		}

		[TestMethod, TestCategory("ui")]
		[Description("The same light is drawn once and kept")]
		public void The_same_light_is_drawn_once_and_kept()
		{
			// A tab and every row of a list ask for these many times a second. A bitmap made for a
			// single paint is never given back.
			Assert.AreSame(AppHelper.GetStatusIcon(AppHelper.StatusGreen),
				AppHelper.GetStatusIcon(AppHelper.StatusGreen),
				"A new picture is made every time one is asked for.");
		}

		[TestMethod, TestCategory("ui")]
		[Description("A colour can be given with or without its hash")]
		public void A_colour_can_be_given_with_or_without_its_hash()
		{
			var withHash = AppHelper.GetStatusIcon("#5FBF60").GetPixel(8, 9);
			var without = AppHelper.GetStatusIcon("5FBF60").GetPixel(8, 9);
			Assert.AreEqual(withHash, without);
		}

		[TestMethod, TestCategory("ui"), Timeout(120000)]
		[Description("A light on a tab is drawn exactly as the light itself, with no pale edge, at 100 % to 200 % on a dark and a light background")]
		public void A_light_on_a_tab_has_no_pale_edge()
		{
			// The tabs draw their lights from an image list. A list handed a bitmap laid every part-transparent pixel over
			// light grey first, so the dark theme's grey light sat in a pale ring, as though cut out of a light picture.
			//
			// In an application domain of its own, made ready as the program is before its first window: only then are the
			// lists the ones that blend a soft edge, as the program's are. Windows Forms looks up the list functions once, and
			// a copy shared between domains keeps what it found for all of them, so a test that made a window earlier would
			// hand this one the older lists, which do not blend at all. This domain loads a copy of its own.
			var setup = AppDomain.CurrentDomain.SetupInformation;
			var domain = AppDomain.CreateDomain(nameof(A_light_on_a_tab_has_no_pale_edge), null, new AppDomainSetup
			{
				ApplicationBase = setup.ApplicationBase,
				ConfigurationFile = setup.ConfigurationFile,
				LoaderOptimization = LoaderOptimization.SingleDomain,
			});
			string[] faults;
			try
			{
				var lights = (ListLights)domain.CreateInstanceFromAndUnwrap(typeof(ListLights).Assembly.Location, typeof(ListLights).FullName);
				faults = lights.Measure();
			}
			finally
			{
				AppDomain.Unload(domain);
			}
			Assert.AreEqual(0, faults.Length, string.Join(Environment.NewLine, faults));
		}

		/// <summary>Draws each light through an image list and straight onto the same background, and says where the two differ.</summary>
		public sealed class ListLights : MarshalByRefObject
		{
			public string[] Measure()
			{
				string[] faults = null;
				Exception failure = null;
				var ui = new Thread(() =>
				{
					try { faults = Drive(); }
					catch (Exception ex) { failure = ex; }
				});
				ui.SetApartmentState(ApartmentState.STA);
				ui.Start();
				if (!ui.Join(TimeSpan.FromSeconds(60)))
					return new[] { "The lights were not drawn within a minute." };
				return failure != null ? new[] { failure.ToString() } : faults;
			}

			static string[] Drive()
			{
				Application.EnableVisualStyles();
				var faults = new List<string>();
				var pairs = new[]
				{
					new[] { AppHelper.StatusGreyDark, AppHelper.StatusGreyDark },
					new[] { AppHelper.StatusGrey, AppHelper.StatusGrey },
					new[] { AppHelper.StatusGreen, AppHelper.StatusBlue },
				};
				foreach (var back in new[] { Color.FromArgb(0x20, 0x20, 0x20), Color.FromArgb(0xF0, 0xF0, 0xF0) })
					// A small icon's size at 100 %, 125 %, 150 % and 200 %.
					foreach (var size in new[] { 16, 20, 24, 32 })
						foreach (var pair in pairs)
						{
							var name = pair[0] + "|" + pair[1] + " at " + size + " px on " + ColorTranslator.ToHtml(back);
							var light = AppHelper.GetStatusIcon(pair[0], pair[1], size);
							using (var list = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(size, size) })
							{
								AppHelper.AddListImage(list, name, light);
								var drawn = Paint(size, back, g => list.Draw(g, 0, 0, 0));
								var expected = Paint(size, back, g => g.DrawImage(light, 0, 0, size, size));
								// Drawn at all, or there would be nothing to differ.
								var right = ColorTranslator.FromHtml(pair[1]).ToArgb() & 0xFFFFFF;
								if ((drawn.GetPixel(size * 3 / 4, size / 2).ToArgb() & 0xFFFFFF) != right)
									faults.Add(name + ": the list did not draw the light.");
								Point at;
								var apart = MostApart(drawn, expected, out at);
								if (apart > 2)
									faults.Add(name + ": " + ColorTranslator.ToHtml(drawn.GetPixel(at.X, at.Y)) + " at " + at + " where the light drawn " +
										"straight onto the background is " + ColorTranslator.ToHtml(expected.GetPixel(at.X, at.Y)) + ".");
							}
						}
				return faults.ToArray();
			}

			/// <summary>A picture painted in a device context, as a window paints, and copied out whole.</summary>
			static Bitmap Paint(int size, Color back, Action<Graphics> draw)
			{
				using (var context = new BufferedGraphicsContext())
				using (var screen = Graphics.FromHwnd(IntPtr.Zero))
				using (var buffer = context.Allocate(screen, new Rectangle(0, 0, size, size)))
				{
					buffer.Graphics.Clear(back);
					draw(buffer.Graphics);
					var picture = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
					using (var g = Graphics.FromImage(picture))
					{
						var hdc = g.GetHdc();
						buffer.Render(hdc);
						g.ReleaseHdc(hdc);
					}
					return picture;
				}
			}

			/// <summary>The largest difference in any one colour between two pictures, and where it is.</summary>
			static int MostApart(Bitmap a, Bitmap b, out Point at)
			{
				var most = 0;
				at = Point.Empty;
				for (var y = 0; y < a.Height; y++)
					for (var x = 0; x < a.Width; x++)
					{
						var p = a.GetPixel(x, y);
						var q = b.GetPixel(x, y);
						var apart = Math.Max(Math.Abs(p.R - q.R), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B)));
						if (apart > most)
						{
							most = apart;
							at = new Point(x, y);
						}
					}
				return most;
			}
		}

	}
}
