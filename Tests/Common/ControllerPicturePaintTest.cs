// @under-test: App.v4/Controls/PadTabPages/General/XboxImageUserControl.cs, App.v4/Controls/PadTabPages/General/ControllerArt.cs, Resources/Images/v4/xbox/ControllerLight.emf, Resources/Images/v4/xbox/ControllerDark.emf, Engine/Common/EngineHelper.cs, Engine/JocysCom/Controls/ControlsHelper.Windows.cs, scripts/art/build_controller_vector/Program.cs
// @area: pad-images   @layer: unit
using JocysCom.ClassLibrary.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using x360ce.App.Controls;

namespace x360ce.Tests
{
	/// <summary>
	/// The controller pictures: the same controller in both themes, each filling its frame at every size it is drawn at,
	/// and the picture keeps painting when GDI+ runs short of memory.
	/// </summary>
	/// <remarks>
	/// An exception that leaves a paint makes Windows Forms draw a red cross in that control for the rest of the session.
	/// GDI+ reports a scaled draw it found no memory for as out of memory, and a person reported the red cross that
	/// followed. GDI+ cannot be made to run out of memory on demand, so the paint's catch is read from its source.
	/// </remarks>
	[TestClass]
	public class ControllerPicturePaintTest
	{
		/// <summary>The size the bodies are compared at: 512 pixels wide, in the art's proportions.</summary>
		static Size CompareSize
		{
			get { return new Size(512, (int)Math.Round(512 * ControllerArt.CanvasHeight / ControllerArt.CanvasWidth)); }
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("critical")]
		[Description("The controller picture paints onto a bitmap")]
		public void The_picture_paints()
		{
			Ui.OnUiThread(() =>
			{
				using (var picture = new XboxImageUserControl())
				using (var bitmap = new Bitmap(picture.Width, picture.Height))
				{
					picture.DrawToBitmap(bitmap, new Rectangle(Point.Empty, picture.Size));
					var back = picture.BackColor.ToArgb();
					var drawn = false;
					for (var x = 0; x < bitmap.Width && !drawn; x += 4)
						for (var y = 0; y < bitmap.Height && !drawn; y += 4)
							drawn = bitmap.GetPixel(x, y).ToArgb() != back;
					Assert.IsTrue(drawn, "Nothing of the controller was drawn.");
				}
			});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The dark controller body is the light one in other colours: the same outline, in the same place")]
		public void Dark_pictures_keep_the_light_outline()
		{
			using (var light = ControllerArt.RenderBody(false, CompareSize))
			using (var dark = ControllerArt.RenderBody(true, CompareSize))
			{
				int both = 0, either = 0;
				for (var y = 0; y < light.Height; y++)
					for (var x = 0; x < light.Width; x++)
					{
						var inLight = light.GetPixel(x, y).A > 127;
						var inDark = dark.GetPixel(x, y).A > 127;
						if (inLight && inDark)
							both++;
						if (inLight || inDark)
							either++;
					}
				var overlap = both / (double)either;
				Console.WriteLine("The outlines overlap {0:P2}.", overlap);
				Assert.IsTrue(overlap > 0.97, "The outlines overlap " + overlap.ToString("P1") +
					"; the dark body must show the same controller in the same place.");
			}
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("Each controller body is an EMF+ picture with the art's proportions that fills its frame when drawn")]
		public void Each_body_is_an_emf_plus_picture_filling_its_frame()
		{
			var size = new Size(1075, 1190);
			foreach (var dark in new[] { false, true })
			{
				var name = dark ? "ControllerDark.emf" : "ControllerLight.emf";
				var body = ControllerArt.GetBody(dark);
				var header = body.GetMetafileHeader();
				Assert.IsTrue(header.IsEmfPlus(), name + " is not an EMF+ picture.");
				Assert.AreEqual(MetafileType.EmfPlusDual, header.Type, name + " is not EMF+ Dual, which older readers can still show.");
				var proportions = header.Bounds.Width / (double)header.Bounds.Height;
				var art = ControllerArt.CanvasWidth / (double)ControllerArt.CanvasHeight;
				Assert.AreEqual(art, proportions, art * 0.001, name + " is " + header.Bounds.Width + " by " + header.Bounds.Height + ", not in the art's proportions.");
				// A picture recorded at another resolution than it plays at fills only part of its frame: two thirds at 150 %.
				using (var drawn = ControllerArt.RenderBody(dark, size))
				{
					int left = drawn.Width, top = drawn.Height, right = -1, bottom = -1;
					for (var y = 0; y < drawn.Height; y++)
						for (var x = 0; x < drawn.Width; x++)
						{
							if (drawn.GetPixel(x, y).A == 0)
								continue;
							left = Math.Min(left, x);
							right = Math.Max(right, x);
							top = Math.Min(top, y);
							bottom = Math.Max(bottom, y);
						}
					var across = (right - left + 1) / (double)drawn.Width;
					var down = (bottom - top + 1) / (double)drawn.Height;
					Console.WriteLine("{0}: {1} x {2} pixels, bounds {3}; drawn across {4:P1} and down {5:P1}", name, size.Width, size.Height, header.Bounds, across, down);
					Assert.IsTrue(across >= 0.97 && down >= 0.97, name + " fills " + across.ToString("P1") + " of its frame across and "
						+ down.ToString("P1") + " down.");
				}
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("memory")]
		[Description("Every controller page draws one shared copy of each body, and closing a page leaves it to the others")]
		public void Pages_share_one_copy_of_each_picture()
		{
			Assert.AreSame(ControllerArt.GetBody(false), ControllerArt.GetBody(false),
				"Each page loaded its own copy of the body.");
			Ui.OnUiThread(() =>
			{
				using (var closed = new XboxImageUserControl())
				using (var bitmap = new Bitmap(closed.Width, closed.Height))
					closed.DrawToBitmap(bitmap, new Rectangle(Point.Empty, closed.Size));
				using (var open = new XboxImageUserControl())
				using (var bitmap = new Bitmap(open.Width, open.Height))
				{
					open.DrawToBitmap(bitmap, new Rectangle(Point.Empty, open.Size));
					var back = open.BackColor.ToArgb();
					var drawn = false;
					for (var x = 0; x < bitmap.Width && !drawn; x += 4)
						for (var y = 0; y < bitmap.Height && !drawn; y += 4)
							drawn = bitmap.GetPixel(x, y).ToArgb() != back;
					Assert.IsTrue(drawn, "A page opened after another closed drew nothing of the controller.");
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("critical")]
		[Description("A picture asked for again on the same thread while it loads is loaded once more, and the first one kept is shared")]
		public void A_picture_asked_for_while_it_loads_is_shared()
		{
			// 19 of 26 crash reports on 4.32.25.0: a paint that reached the body while another paint on the interface
			// thread was loading it added it first, and the outer load then added the same theme again.
			var cache = new System.Collections.Generic.Dictionary<bool, Bitmap>();
			Bitmap inner = null;
			var loads = 0;
			Bitmap extra = null;
			Func<bool, Bitmap> load = null;
			load = dark =>
			{
				loads++;
				var picture = new Bitmap(1, 1);
				if (loads == 1)
				{
					extra = picture;
					inner = x360ce.Engine.EngineHelper.GetOrLoad(cache, dark, load);
				}
				return picture;
			};
			var outer = x360ce.Engine.EngineHelper.GetOrLoad(cache, true, load);
			Assert.AreEqual(2, loads, "The nested request did not load the picture.");
			Assert.AreSame(inner, outer, "The two paints got different pictures.");
			Assert.AreNotSame(extra, outer, "The picture loaded second was kept over the first.");
			// GDI+ answers a disposed picture with "Parameter is not valid".
			var disposed = false;
			try { extra.GetPixel(0, 0); }
			catch (ArgumentException) { disposed = true; }
			Assert.IsTrue(disposed, "The picture loaded second was not disposed.");
			Assert.AreSame(inner, x360ce.Engine.EngineHelper.GetOrLoad(cache, true, load), "The picture kept is not the one shared.");
			Assert.AreEqual(2, loads, "A kept picture was loaded again.");
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("critical")]
		[Description("A faded copy is the picture at half its opacity, pixel for pixel, in both themes")]
		public void Faded_pictures_are_half_as_opaque()
		{
			foreach (var dark in new[] { false, true })
			{
				var name = dark ? "Dark" : "Light";
				using (var source = ControllerArt.RenderBody(dark, CompareSize))
				using (var faded = x360ce.Engine.EngineHelper.Faded(source))
				{
					Assert.AreEqual(source.Size, faded.Size, name + ": the faded picture is another size.");
					int worstAlpha = 0, worstColour = 0;
					for (var y = 0; y < faded.Height; y++)
						for (var x = 0; x < faded.Width; x++)
						{
							var p = source.GetPixel(x, y);
							var f = faded.GetPixel(x, y);
							var alpha = p.A * x360ce.Engine.EngineHelper.DisabledOpacity;
							worstAlpha = Math.Max(worstAlpha, (int)Math.Round(Math.Abs(f.A - alpha)));
							// What a pixel adds to the screen is its colour times its opacity, so a faint pixel's
							// colour, which GDI+ keeps with less precision, is held to what it shows.
							worstColour = Math.Max(worstColour, (int)Math.Round(new[] { f.R * f.A - p.R * alpha, f.G * f.A - p.G * alpha, f.B * f.A - p.B * alpha }
								.Max(d => Math.Abs(d)) / 255.0));
						}
					Console.WriteLine("{0} {1}: alpha within {2}, colour on screen within {3}", name, source.Size, worstAlpha, worstColour);
					Assert.IsTrue(worstAlpha <= 1 && worstColour <= 1, name + " " + source.Size + ": the faded picture is off by "
						+ worstAlpha + " in opacity and " + worstColour + " in colour on screen from the picture at half its opacity.");
				}
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("critical")]
		[Description("A switched-off controller picture paints halfway between the picture and the background, and costs about what a full one does")]
		public void A_switched_off_picture_paints_half_as_strong()
		{
			Ui.OnUiThread(() =>
			{
				using (var picture = new XboxImageUserControl())
				using (var on = new Bitmap(picture.Width, picture.Height))
				using (var off = new Bitmap(picture.Width, picture.Height))
				{
					var bounds = new Rectangle(Point.Empty, picture.Size);
					var onMs = PaintMs("switched on", picture, on, bounds);
					picture.SetEnabled(false);
					var offMs = PaintMs("switched off", picture, off, bounds);
					var back = picture.BackColor;
					int compared = 0, worst = 0;
					for (var y = 0; y < on.Height; y += 2)
						for (var x = 0; x < on.Width; x += 2)
						{
							var full = on.GetPixel(x, y);
							var faded = off.GetPixel(x, y);
							var part = new[] { full.R - back.R, full.G - back.G, full.B - back.B };
							if (part.Max(Math.Abs) < 40)
								continue;
							compared++;
							var half = new[] { back.R + part[0] / 2, back.G + part[1] / 2, back.B + part[2] / 2 };
							worst = Math.Max(worst, new[] { faded.R - half[0], faded.G - half[1], faded.B - half[2] }.Max(Math.Abs));
						}
					Console.WriteLine("{0} pixels of the controller compared; furthest from halfway: {1}", compared, worst);
					Assert.IsTrue(compared > 1000, "Only " + compared + " pixels of the controller differ from the background.");
					Assert.IsTrue(worst <= 3, "A switched-off pixel is " + worst + " away from halfway between the picture and the background.");
					// Both states draw the picture kept at its size, switched off with opacity; a copy made pixel by pixel cost half a second.
					Assert.IsTrue(offMs <= onMs * 3 + 2, "A switched-off paint takes " + offMs.ToString("0.00") + " ms against "
						+ onMs.ToString("0.00") + " ms switched on.");
				}
			});
		}

		/// <summary>Paints the control into the bitmap twenty times and prints the cost of one paint with the machine's state.</summary>
		/// <param name="state">What is painted, for the line printed.</param>
		internal static double PaintMs(string state, System.Windows.Forms.Control control, Bitmap bitmap, Rectangle bounds)
		{
			control.DrawToBitmap(bitmap, bounds);
			using (var power = new MachinePower())
			{
				var watch = System.Diagnostics.Stopwatch.StartNew();
				for (var i = 0; i < 20; i++)
					control.DrawToBitmap(bitmap, bounds);
				var ms = watch.Elapsed.TotalMilliseconds / 20;
				Console.WriteLine("{0}: {1:0.00} ms a paint; {2}", state, ms, power);
				return ms;
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("critical")]
		[Description("A paint GDI+ finds no memory for is skipped and written once, and nothing else is caught")]
		public void A_draw_without_memory_skips_one_paint()
		{
			var text = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Controls", "PadTabPages", "General", "XboxImageUserControl.cs"));
			var paint = Ui.Between(text, "protected override void OnPaint(PaintEventArgs e)", "void DrawMark(");
			var tryAt = paint.IndexOf("\ttry");
			var firstDraw = paint.IndexOf("PaintedBody(");
			var lastDraw = paint.IndexOf("DrawHelpText(e.Graphics);");
			var catchAt = paint.IndexOf("catch (OutOfMemoryException ex)");
			Assert.IsTrue(tryAt > 0 && firstDraw > tryAt && lastDraw > firstDraw && catchAt > lastDraw,
				"A draw that runs out of memory leaves the paint, and the picture is a red cross until the program restarts.");
			Assert.AreEqual(1, Ui.Count(paint, "catch"), "The paint catches more than running out of memory.");
			StringAssert.Contains(paint, "if (!_PaintFaultWritten)", "Every failed paint is written, and the pictures paint ten times a second.");
			Assert.AreEqual(1, Ui.Count(paint, "WriteException(ex);"));
			StringAssert.Contains(text, "static bool _PaintFaultWritten;");
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Drawing at partial opacity scales the alpha channel")]
		public void Drawing_with_opacity_scales_the_alpha_channel()
		{
			using (var source = new Bitmap(8, 8, PixelFormat.Format32bppArgb))
			{
				using (var g = Graphics.FromImage(source))
					g.Clear(Color.FromArgb(255, 200, 30, 30));

				Assert.AreEqual(255, Alpha(source, 0.0f, draw: false), "control: the surface starts empty");
				Assert.AreEqual(255, Alpha(source, 1.0f), "fully opaque should stay opaque");

				var half = Alpha(source, 0.5f);
				Assert.IsTrue(half > 100 && half < 155,
					"Half opacity produced alpha " + half + ", which is not about half of 255.");

				var faint = Alpha(source, 0.2f);
				Assert.IsTrue(faint < half,
					"Lower opacity produced alpha " + faint + ", which is not fainter than " + half + ".");
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Zero opacity draws nothing at all")]
		public void Drawing_with_zero_opacity_draws_nothing()
		{
			using (var source = new Bitmap(8, 8, PixelFormat.Format32bppArgb))
			{
				using (var g = Graphics.FromImage(source))
					g.Clear(Color.FromArgb(255, 200, 30, 30));
				Assert.AreEqual(0, Alpha(source, 0f),
					"An invisible picture still marked the surface.");
			}
		}

		/// <summary>Alpha at the centre of a transparent surface after drawing the source onto it.</summary>
		static int Alpha(Bitmap source, float opacity, bool draw = true)
		{
			using (var target = new Bitmap(8, 8, PixelFormat.Format32bppArgb))
			{
				using (var g = Graphics.FromImage(target))
				{
					g.Clear(Color.Transparent);
					if (draw)
						ControlsHelper.DrawImageWithOpacity(g, source, new Rectangle(0, 0, 8, 8), opacity);
					else
						g.Clear(Color.FromArgb(255, 0, 0, 0));
				}
				return target.GetPixel(4, 4).A;
			}
		}
	}
}
