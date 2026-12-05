// @under-test: App.v4/Controls/PadTabPages/General/XboxImageUserControl.cs, App.v4/Controls/PadTabPages/General/ControllerArt.cs, App.v4/Controls/PadTabPages/General/ControllerArt.Generated.cs, App.v4/Controls/PadControl.cs
// @area: pad-images   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;

namespace x360ce.Tests
{
	/// <summary>
	/// Where the marks stand on the controller picture, and how the axis dots move.
	/// </summary>
	/// <remarks>
	/// The marks are vector art, which the converter names by where each one sits. These tests hold what the naming and
	/// the drawing must keep: no two marks overlap, each direction lies on its side of its centre, the dots travel as far as
	/// the art allows, and each mark is drawn on the middle of its button at every scale.
	/// </remarks>
	[TestClass]
	public class PadGeometryTest
	{

		public TestContext TestContext { get; set; }

		/// <summary>The table a controller page draws its marks from, copied without its controls.</summary>
		internal static ImageInfos RealMappings()
		{
			if (_RealMappings == null)
				Ui.OnUiThread(() =>
				{
					var infos = new ImageInfos();
					using (var pad = new PadControl(MapTo.Controller1))
						foreach (var info in pad.imageInfos)
							infos.Add(info.Code, null, null, info.Button);
					_RealMappings = infos;
				});
			return _RealMappings;
		}

		static ImageInfos _RealMappings;

		/// <summary>Codes that share a mark with a direction, so they never draw separately.</summary>
		internal static bool DrawsItsOwnMark(MapCode code)
		{
			return ControllerArt.GetNameCode(code) == code;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("No two marks the picture draws overlap")]
		public void Marks_never_overlap_each_other()
		{
			var codes = RealMappings().Select(x => x.Code).Where(DrawsItsOwnMark).ToArray();
			Assert.AreEqual(26, codes.Length, "Expected a mark for each of the 26 parts, got " + codes.Length + ".");
			var overlaps = new List<string>();
			using (var bitmap = new Bitmap(1, 1))
			using (var g = Graphics.FromImage(bitmap))
				for (var i = 0; i < codes.Length; i++)
					for (var j = i + 1; j < codes.Length; j++)
						using (var region = new Region(ControllerArt.GetMark(codes[i])))
						{
							region.Intersect(ControllerArt.GetMark(codes[j]));
							if (!region.IsEmpty(g))
								overlaps.Add(codes[i] + " and " + codes[j]);
						}
			Assert.AreEqual(0, overlaps.Count, "These marks overlap: " + string.Join(", ", overlaps) + ".");
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Each direction of the D-pad and of both sticks lies on its side of its centre, and straight up stays straight up")]
		public void Directions_lie_on_their_side()
		{
			foreach (var group in new[]
			{
				new[] { MapCode.DPad, MapCode.DPadUp, MapCode.DPadDown, MapCode.DPadLeft, MapCode.DPadRight },
				new[] { MapCode.LeftThumbButton, MapCode.LeftThumbUp, MapCode.LeftThumbDown, MapCode.LeftThumbLeft, MapCode.LeftThumbRight },
				new[] { MapCode.RightThumbButton, MapCode.RightThumbUp, MapCode.RightThumbDown, MapCode.RightThumbLeft, MapCode.RightThumbRight },
			})
			{
				var centre = ControllerArt.MarkCentre(group[0]);
				var up = ControllerArt.MarkCentre(group[1]);
				var down = ControllerArt.MarkCentre(group[2]);
				var left = ControllerArt.MarkCentre(group[3]);
				var right = ControllerArt.MarkCentre(group[4]);
				Assert.IsTrue(up.Y < centre.Y, group[1] + " is not above " + group[0] + ".");
				Assert.IsTrue(down.Y > centre.Y, group[2] + " is not below " + group[0] + ".");
				Assert.IsTrue(left.X < centre.X, group[3] + " is not left of " + group[0] + ".");
				Assert.IsTrue(right.X > centre.X, group[4] + " is not right of " + group[0] + ".");
				// Straight up must stay straight up rather than drifting sideways: within a millimetre, an eighth of a pixel at 100 %.
				Assert.AreEqual(centre.X, up.X, 1f, group[1] + " drifted off the vertical.");
				Assert.AreEqual(centre.X, down.X, 1f, group[2] + " drifted off the vertical.");
				Assert.AreEqual(centre.Y, left.Y, 1f, group[3] + " drifted off the horizontal.");
				Assert.AreEqual(centre.Y, right.Y, 1f, group[4] + " drifted off the horizontal.");
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("An axis and its direction share one mark rather than stacking")]
		public void Axis_codes_share_a_glyph_with_their_direction()
		{
			Assert.AreEqual(MapCode.LeftThumbRight, ControllerArt.GetNameCode(MapCode.LeftThumbAxisX));
			Assert.AreEqual(MapCode.LeftThumbUp, ControllerArt.GetNameCode(MapCode.LeftThumbAxisY));
			Assert.AreEqual(MapCode.RightThumbRight, ControllerArt.GetNameCode(MapCode.RightThumbAxisX));
			Assert.AreEqual(MapCode.RightThumbUp, ControllerArt.GetNameCode(MapCode.RightThumbAxisY));
			// Everything else is drawn for itself.
			Assert.AreEqual(MapCode.DPadUp, ControllerArt.GetNameCode(MapCode.DPadUp));
			Assert.AreEqual(MapCode.ButtonA, ControllerArt.GetNameCode(MapCode.ButtonA));
		}

		/// <summary>Where the art rests an axis dot, in millimetres.</summary>
		static PointF Rest(MapCode code)
		{
			PointF rest;
			float radius;
			Assert.IsTrue(ControllerArt.TryGetAxisDot(code, out rest, out radius), "The art has no axis dot for " + code + ".");
			return rest;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("A trigger's dot travels up its slot as the trigger is pressed, by the whole trigger travel, and stops there")]
		public void Trigger_dot_travels_as_the_trigger_is_pressed()
		{
			var rest = Rest(MapCode.LeftTrigger);
			var released = XboxImageUserControl.TriggerDotPoint(rest, 0f);
			var pressed = XboxImageUserControl.TriggerDotPoint(rest, 1f);

			// Pressing lifts the dot up the slot, so the coordinate falls.
			Assert.IsTrue(pressed.Y < released.Y,
				"The dot moved from " + released.Y + " to " + pressed.Y + ", which is not upwards.");
			Assert.AreEqual(XboxImageUserControl.TriggerTravel, released.Y - pressed.Y, 0.001f,
				"Full travel should move the dot by the whole trigger range.");
			Assert.AreEqual(released.X, pressed.X, "The dot drifted sideways.");

			// Every step in between must move it, or it reads as a blink rather than travel.
			var previous = released.Y;
			foreach (var level in new[] { 0.25f, 0.5f, 0.75f, 1f })
			{
				var y = XboxImageUserControl.TriggerDotPoint(rest, level).Y;
				Assert.IsTrue(y < previous,
					"The dot stopped moving at " + level + ": still at " + y + ".");
				previous = y;
			}
			Assert.AreEqual(pressed, XboxImageUserControl.TriggerDotPoint(rest, 9f),
				"An out of range value moved the dot past the top of its slot.");
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("A released trigger still shows its dot, where the art rests it")]
		public void Released_trigger_still_shows_its_dot()
		{
			foreach (var code in new[] { MapCode.LeftTrigger, MapCode.RightTrigger })
			{
				var rest = Rest(code);
				// Resting where the art puts it is what makes the dot readable as a level rather than a light.
				Assert.AreEqual(rest, XboxImageUserControl.TriggerDotPoint(rest, 0f), code + ": a released trigger's dot is not at its rest.");
				Assert.AreEqual(rest, XboxImageUserControl.TriggerDotPoint(rest, -1f), code + ": an out of range value moved the dot below its rest.");
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("A thumbstick's dot follows the stick in both axes, by the whole thumb travel, and stops there")]
		public void Thumb_dot_follows_the_stick()
		{
			var centre = Rest(MapCode.LeftThumbButton);
			Assert.AreEqual(centre, XboxImageUserControl.ThumbDotPoint(centre, new PointF(0f, 0f)),
				"A centred stick should leave the dot at its rest.");

			var right = XboxImageUserControl.ThumbDotPoint(centre, new PointF(1f, 0f));
			var left = XboxImageUserControl.ThumbDotPoint(centre, new PointF(-1f, 0f));
			var up = XboxImageUserControl.ThumbDotPoint(centre, new PointF(0f, 1f));
			var down = XboxImageUserControl.ThumbDotPoint(centre, new PointF(0f, -1f));

			Assert.IsTrue(right.X > centre.X && left.X < centre.X, "Left and right are swapped.");
			// Up on the stick must raise the dot, which lowers the coordinate.
			Assert.IsTrue(up.Y < centre.Y && down.Y > centre.Y, "Up and down are swapped.");
			Assert.AreEqual(XboxImageUserControl.ThumbTravel, right.X - centre.X, 0.001f, "Sideways travel is wrong.");
			Assert.AreEqual(XboxImageUserControl.ThumbTravel, centre.Y - up.Y, 0.001f, "Vertical travel is wrong.");

			// Beyond the ends of the stick the dot must stop rather than run off the picture.
			Assert.AreEqual(right, XboxImageUserControl.ThumbDotPoint(centre, new PointF(9f, 0f)),
				"An out of range value moved the dot past the edge of its travel.");
		}

		#region Marks centred on their buttons

		/// <summary>The buttons whose marks were seen off their middles: Back, Guide, Start and the four face buttons.</summary>
		internal static readonly MapCode[] CentredButtons =
		{
			MapCode.ButtonBack, MapCode.ButtonGuide, MapCode.ButtonStart,
			MapCode.ButtonA, MapCode.ButtonB, MapCode.ButtonX, MapCode.ButtonY,
		};

		/// <summary>The screen scales the picture is checked at: 100 % and 150 %.</summary>
		internal static readonly float[] CheckedScales = { 1f, 1.5f };

		[TestMethod, TestCategory("pad-images")]
		[Description("The mark of Back, Guide, Start, A, B, X and Y is drawn within a pixel of its button's middle, across and down, at 100 % and 150 %, each measured on the picture as drawn")]
		public void Marks_are_centred_on_their_buttons()
		{
			var infos = RealMappings();
			var faults = new List<string>();
			Ui.OnUiThread(() =>
			{
				foreach (var scale in CheckedScales)
					foreach (var pair in MeasureMarks(infos, scale))
					{
						var button = pair.Value[0];
						var mark = pair.Value[1];
						var line = string.Format("{0:P0} {1}: button ({2:0.00}, {3:0.00}), mark ({4:0.00}, {5:0.00}), mark off by ({6:+0.00;-0.00;0.00}, {7:+0.00;-0.00;0.00}) px",
							scale, pair.Key, button.X, button.Y, mark.X, mark.Y, mark.X - button.X, mark.Y - button.Y);
						TestContext.WriteLine(line);
						if (Math.Abs(mark.X - button.X) > 1 || Math.Abs(mark.Y - button.Y) > 1)
							faults.Add(line);
					}
			});
			Assert.AreEqual(0, faults.Count, faults.Count + " mark(s) more than a pixel off their buttons:" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

		/// <summary>
		/// Draws the controller picture at a screen scale and measures, for each of <see cref="CentredButtons"/>, the middle of
		/// the button and the middle of its mark, in the picture's pixels. Runs on the interface thread.
		/// </summary>
		/// <returns>For each button: the button's middle, then its mark's.</returns>
		internal static Dictionary<MapCode, PointF[]> MeasureMarks(ImageInfos infos, float scale)
		{
			var result = new Dictionary<MapCode, PointF[]>();
			using (var picture = new XboxImageUserControl { Size = PictureSize(scale) })
			{
				picture.InitializeImages(infos, null, MapTo.Controller1);
				var body = picture.BodyBounds;
				var pixelsPerMm = body.Width / ControllerArt.CanvasWidth;
				// The buttons are measured on the body alone: the letters and icons drawn over them are not of one colour with the caps.
				using (var bare = BareBody(picture))
					foreach (var code in CentredButtons)
					{
						var guess = ToPixels(body, ControllerArt.MarkCentre(code));
						var button = ButtonMiddle(bare, guess, pixelsPerMm, code);
						picture.SetImage(code, NavImageType.Normal, true);
						using (var blue = Draw(picture))
						{
							picture.SetImage(code, NavImageType.Record, true);
							using (var red = Draw(picture))
								result[code] = new[] { button, MarkMiddle(blue, red) };
						}
						picture.SetImage(code, NavImageType.Normal, false);
					}
			}
			return result;
		}

		/// <summary>The picture's body alone, without the letters and icons over its buttons, placed and drawn pixel for pixel as the picture draws it.</summary>
		static Bitmap BareBody(XboxImageUserControl picture)
		{
			var bounds = picture.BodyBounds;
			var bitmap = new Bitmap(picture.Width, picture.Height);
			using (var g = Graphics.FromImage(bitmap))
			using (var body = ControllerArt.RenderBody(JocysCom.ClassLibrary.Controls.Themes.FormsTheme.IsDark, bounds.Size))
			{
				g.Clear(picture.BackColor);
				g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
				g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
				g.DrawImage(body, bounds);
			}
			return bitmap;
		}

		/// <summary>The size of the picture at a screen scale, which its body fills: <see cref="XboxImageUserControl.DisplayWidth"/> wide, in the art's proportions.</summary>
		internal static Size PictureSize(float scale)
		{
			var width = (int)Math.Round(XboxImageUserControl.DisplayWidth * scale);
			return new Size(width, (int)Math.Round(width * ControllerArt.CanvasHeight / ControllerArt.CanvasWidth));
		}

		/// <summary>A point of the art, in millimetres, on the picture, in its pixels: as the body it is drawn on is placed.</summary>
		internal static PointF ToPixels(Rectangle body, PointF millimetres)
		{
			return new PointF(body.X + millimetres.X * body.Width / ControllerArt.CanvasWidth,
				body.Y + millimetres.Y * body.Height / ControllerArt.CanvasHeight);
		}

		internal static Bitmap Draw(Control control)
		{
			var bitmap = new Bitmap(control.Width, control.Height);
			control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, control.Size));
			return bitmap;
		}

		/// <summary>
		/// The middle of a mark: halfway between the edges of the pixels that change when the same mark is drawn in two
		/// colours, across and down. The picture under the mark is the same in both and drops out, and so does the letter or
		/// icon drawn over it, which would pull a centre of those pixels towards the mark's emptier side; the edges are the
		/// mark's own, or for the Guide the round inner edge of its logo, about the same middle.
		/// </summary>
		static PointF MarkMiddle(Bitmap one, Bitmap other)
		{
			var a = Pixels(one);
			var b = Pixels(other);
			// The most each column and each row changes, a pixel the mark covers wholly changing the most.
			var columns = new double[one.Width];
			var rows = new double[one.Height];
			for (var y = 0; y < one.Height; y++)
				for (var x = 0; x < one.Width; x++)
				{
					var i = (y * one.Width + x) * 4;
					double w = Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
					columns[x] = Math.Max(columns[x], w);
					rows[y] = Math.Max(rows[y], w);
				}
			var most = columns.Max();
			Assert.IsTrue(most > 0, "The mark was drawn the same in both colours, or not at all.");
			return new PointF((float)Middle(columns.Select(x => x / most).ToArray()), (float)Middle(rows.Select(x => x / most).ToArray()));
		}

		/// <summary>
		/// Halfway between a covered stretch's two edges: where the coverage rises through a half and where it last falls
		/// through it, each found between the middles of the pixels either side, which is where a straight edge lies.
		/// </summary>
		static double Middle(double[] coverage)
		{
			var first = Array.FindIndex(coverage, x => x >= 0.5);
			var last = Array.FindLastIndex(coverage, x => x >= 0.5);
			Assert.IsTrue(first > 0 && last < coverage.Length - 1, "The mark reaches the edge of the picture.");
			var start = first - 0.5 + (0.5 - coverage[first - 1]) / (coverage[first] - coverage[first - 1]);
			var end = last + 0.5 + (coverage[last] - 0.5) / (coverage[last] - coverage[last + 1]);
			return (start + end) / 2;
		}

		/// <summary>
		/// The middle of a button as drawn: the centre of the pixels its cap covers, each counted by how much of it the cap
		/// covers. The cap's grey and the grey round it are the commonest just inside and just outside its rim; a pixel
		/// between the two is that far covered, and one darker than the cap wholly, so a letter on the cap counts as cap and
		/// pulls nothing off the middle. The Guide is measured by its dark ring alone, the ring's outer edge being its rim and
		/// the pixels more than 4 inside it left out, so its logo pulls nothing off the middle either. Back and Start are
		/// rounded bars, whose middle this is too. The guess then moves to the centre found and the cap is measured again,
		/// three times.
		/// </summary>
		/// <param name="guess">A first guess at the middle, in the picture's pixels.</param>
		/// <param name="pixelsPerMm">Pixels to a millimetre of the art.</param>
		static PointF ButtonMiddle(Bitmap bitmap, PointF guess, float pixelsPerMm, MapCode code)
		{
			var guide = code == MapCode.ButtonGuide;
			var menu = code == MapCode.ButtonBack || code == MapCode.ButtonStart;
			// The rim's nearest and farthest from the middle, in millimetres: a face button's cap 70.9 round, the Guide's ring
			// 99.5, and Back's and Start's bar 106 by 83.
			var near = (guide ? 99.5f : menu ? 41.5f : 70.9f) * pixelsPerMm;
			var far = (guide ? 99.5f : menu ? 53f : 70.9f) * pixelsPerMm;
			var inner = guide ? far - 4 : 0.0;
			var rgb = Pixels(bitmap);
			var brightness = new int[bitmap.Width * bitmap.Height];
			for (var i = 0; i < brightness.Length; i++)
				brightness[i] = (int)Math.Round(0.299 * rgb[i * 4 + 2] + 0.587 * rgb[i * 4 + 1] + 0.114 * rgb[i * 4]);
			double cx = guess.X, cy = guess.Y;
			for (var pass = 0; pass < 3; pass++)
			{
				var cap = Commonest(brightness, bitmap.Width, cx, cy, near - 1.1, near - 0.3);
				var round = Commonest(brightness, bitmap.Width, cx, cy, far + 0.3, far + 1.1);
				Assert.IsTrue(round > cap, code + ": the cap is not darker than what lies round it.");
				// Three pixels past the rim, where everything is as light as what lies round the cap, or lighter.
				var reach = far + 3;
				double sum = 0, sx = 0, sy = 0;
				for (var y = 0; y < bitmap.Height; y++)
					for (var x = 0; x < bitmap.Width; x++)
					{
						double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
						var squared = dx * dx + dy * dy;
						if (squared > reach * reach || squared < inner * inner)
							continue;
						var w = Math.Max(0, Math.Min(1, (round - brightness[y * bitmap.Width + x]) / (double)(round - cap)));
						sum += w;
						sx += w * (x + 0.5);
						sy += w * (y + 0.5);
					}
				cx = sx / sum;
				cy = sy / sum;
			}
			return new PointF((float)cx, (float)cy);
		}

		/// <summary>The commonest brightness of the pixels whose middles lie between two distances from a point, in pixels.</summary>
		static int Commonest(int[] brightness, int width, double cx, double cy, double from, double to)
		{
			var counts = new int[256];
			var height = brightness.Length / width;
			for (var y = 0; y < height; y++)
				for (var x = 0; x < width; x++)
				{
					double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
					var distance = Math.Sqrt(dx * dx + dy * dy);
					if (distance >= from && distance <= to)
						counts[brightness[y * width + x]]++;
				}
			return Array.IndexOf(counts, counts.Max());
		}

		/// <summary>A bitmap's pixels as blue, green, red and alpha bytes, row after row.</summary>
		static byte[] Pixels(Bitmap bitmap)
		{
			var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), System.Drawing.Imaging.ImageLockMode.ReadOnly,
				System.Drawing.Imaging.PixelFormat.Format32bppArgb);
			try
			{
				var bytes = new byte[bitmap.Width * bitmap.Height * 4];
				for (var y = 0; y < bitmap.Height; y++)
					System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * bitmap.Width * 4, bitmap.Width * 4);
				return bytes;
			}
			finally
			{
				bitmap.UnlockBits(data);
			}
		}

		#endregion

	}
}
