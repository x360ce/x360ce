// @under-test: App.v4/Controls/PadTabPages/General/ControllerArt.cs, App.v4/Controls/PadTabPages/General/ControllerArt.Generated.cs, App.v4/Controls/PadTabPages/General/XboxImageUserControl.cs, scripts/art/build_controller_vector/Program.cs, scripts/art/controller
// @area: pad-images   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;

namespace x360ce.Tests
{
	/// <summary>
	/// The vector art of the controller picture: a mark for every part the mapping list draws, the letters and the axis
	/// dots on them, the generated file kept in step with the art, and the picture's pointer, cache and paint cost.
	/// </summary>
	/// <remarks>
	/// The converter names the art's unnamed shapes by where each one sits, so these tests are what stops a moved or
	/// redrawn shape from being given another part's name, or the generated file from falling behind the art.
	/// </remarks>
	[TestClass]
	public class ControllerArtTest
	{
		public TestContext TestContext { get; set; }

		/// <summary>The buttons that carry a letter or icon: A, B, X, Y, Back, Start and the Guide.</summary>
		static readonly MapCode[] Lettered =
		{
			MapCode.ButtonA, MapCode.ButtonB, MapCode.ButtonX, MapCode.ButtonY,
			MapCode.ButtonBack, MapCode.ButtonStart, MapCode.ButtonGuide,
		};

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Every part the mapping list draws has a mark in the art, and the art has 26 marks, none other")]
		public void Every_part_has_a_mark()
		{
			var drawn = PadGeometryTest.RealMappings().Select(x => x.Code).Where(PadGeometryTest.DrawsItsOwnMark).ToArray();
			foreach (var code in drawn)
				Assert.IsNotNull(ControllerArt.GetMark(code), code + " has no mark in the art.");
			Assert.AreEqual(26, ControllerArt.MarkCodes.Length, "The art has " + ControllerArt.MarkCodes.Length + " marks.");
			CollectionAssert.AreEquivalent(drawn, ControllerArt.MarkCodes, "The art's marks are not the parts the mapping list draws.");
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("Every letter and icon lies on its mark, and A, B, X, Y, Back, Start and the Guide each have one")]
		public void Every_symbol_lies_on_its_mark()
		{
			CollectionAssert.AreEquivalent(Lettered, ControllerArt.SymbolCodes, "The letters and icons are not those of A, B, X, Y, Back, Start and the Guide.");
			foreach (var code in ControllerArt.SymbolCodes)
			{
				var bounds = ControllerArt.GetSymbol(code).GetBounds();
				var middle = new PointF(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
				Assert.IsTrue(ControllerArt.GetMark(code).IsVisible(middle), "The symbol of " + code + " does not lie on its mark.");
			}
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("smoke")]
		[Description("The four axis dots exist, rest where the pointer shows their marks, and stay on the picture at full travel")]
		public void Axis_dots_rest_in_their_groups_and_stay_on_the_picture()
		{
			var canvas = new RectangleF(0, 0, ControllerArt.CanvasWidth, ControllerArt.CanvasHeight);
			var rests = new Dictionary<MapCode, PointF>();
			foreach (var code in new[] { MapCode.LeftTrigger, MapCode.RightTrigger, MapCode.LeftThumbButton, MapCode.RightThumbButton })
			{
				PointF rest;
				float radius;
				Assert.IsTrue(ControllerArt.TryGetAxisDot(code, out rest, out radius), "The art has no axis dot for " + code + ".");
				Assert.IsTrue(radius > 0, code + ": the dot has no size.");
				rests.Add(code, rest);
				var ends = code == MapCode.LeftTrigger || code == MapCode.RightTrigger
					? new[] { XboxImageUserControl.TriggerDotPoint(rest, 0f), XboxImageUserControl.TriggerDotPoint(rest, 1f) }
					: new[] { new PointF(-1, -1), new PointF(-1, 1), new PointF(1, -1), new PointF(1, 1) }.Select(x => XboxImageUserControl.ThumbDotPoint(rest, x)).ToArray();
				foreach (var end in ends)
				{
					var dot = RectangleF.FromLTRB(end.X - radius, end.Y - radius, end.X + radius, end.Y + radius);
					Assert.IsTrue(canvas.Contains(dot), code + ": the dot at " + end + " leaves the picture.");
				}
			}
			OnPicture(1f, (picture, imager) =>
			{
				foreach (var pair in rests)
				{
					Ui.Hover(picture, Point.Truncate(PadGeometryTest.ToPixels(picture.BodyBounds, pair.Value)));
					Assert.IsTrue(GroupShown(imager, pair.Key), "The pointer on the resting dot of " + pair.Key + " does not show its marks.");
				}
			});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The generated file records the SHA-256 of every SVG master, and each is the master's own, so it was made from the art as it is")]
		public void The_generated_file_is_current()
		{
			var folder = Path.Combine(Ui.RepoRoot.FullName, "scripts", "art", "controller");
			var generated = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Controls", "PadTabPages", "General", "ControllerArt.Generated.cs"));
			var recorded = Regex.Matches(generated, @"^// (\S+\.svg) sha256 ([0-9a-f]{64})\r?$", RegexOptions.Multiline).Cast<Match>()
				.ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
			var masters = Directory.GetFiles(folder, "*.svg").Select(Path.GetFileName).ToArray();
			CollectionAssert.AreEquivalent(masters, recorded.Keys.ToArray(), "The generated file does not record every SVG in scripts/art/controller, and no other.");
			foreach (var name in masters)
				Assert.AreEqual(recorded[name], Sha256(Path.Combine(folder, name)),
					name + " changed after ControllerArt.Generated.cs was made: run scripts/art/build_controller_vector.");
		}

		/// <summary>
		/// The SHA-256 of a master with its line endings as LF, as the repository stores it, so every checkout of the same file
		/// gives the same value; the converter computes it the same way.
		/// </summary>
		static string Sha256(string file)
		{
			var bytes = File.ReadAllBytes(file);
			var lf = new List<byte>(bytes.Length);
			for (var i = 0; i < bytes.Length; i++)
				if (bytes[i] != '\r' || i + 1 >= bytes.Length || bytes[i + 1] != '\n')
					lf.Add(bytes[i]);
			using (var sha = SHA256.Create())
				return string.Concat(sha.ComputeHash(lf.ToArray()).Select(x => x.ToString("x2")));
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("At 100 % and 150 %, a click on the middle of each mark lands on a mapping drawn on that mark")]
		public void A_click_on_a_mark_lands_on_its_mapping()
		{
			foreach (var scale in PadGeometryTest.CheckedScales)
				OnPicture(scale, (picture, imager) =>
				{
					foreach (var code in ControllerArt.MarkCodes)
					{
						var pixel = Point.Truncate(PadGeometryTest.ToPixels(picture.BodyBounds, ControllerArt.MarkCentre(code)));
						var info = picture.HitTest(pixel);
						Assert.IsNotNull(info, scale.ToString("P0") + ": a click on the middle of the " + code + " mark lands on nothing.");
						Assert.AreEqual(code, ControllerArt.GetNameCode(info.Code), scale.ToString("P0") + ": a click on the middle of the " + code + " mark lands on " + info.Code + ".");
					}
				});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("At 100 % and 150 %, a click on any pixel of a mark lands on a mapping drawn on that mark")]
		public void A_click_anywhere_on_a_mark_lands_on_its_mapping()
		{
			foreach (var scale in PadGeometryTest.CheckedScales)
				OnPicture(scale, (picture, imager) =>
				{
					var body = picture.BodyBounds;
					var missed = new List<string>();
					foreach (var code in ControllerArt.MarkCodes)
					{
						var mark = ControllerArt.GetMark(code);
						var bounds = ControllerArt.MarkBounds(code);
						var from = Point.Truncate(PadGeometryTest.ToPixels(body, bounds.Location));
						var to = Point.Ceiling(PadGeometryTest.ToPixels(body, new PointF(bounds.Right, bounds.Bottom)));
						for (var y = from.Y; y <= to.Y; y++)
							for (var x = from.X; x <= to.X; x++)
							{
								// The pixel's middle, in millimetres, as the picture reads the pointer.
								var at = new PointF((x + 0.5f - body.X) * ControllerArt.CanvasWidth / body.Width,
									(y + 0.5f - body.Y) * ControllerArt.CanvasHeight / body.Height);
								if (!mark.IsVisible(at))
									continue;
								var info = picture.HitTest(new Point(x, y));
								if (info == null || ControllerArt.GetNameCode(info.Code) != code)
									missed.Add(code + " at " + x + "," + y + (info == null ? " lands on nothing" : " lands on " + info.Code));
							}
					}
					Assert.AreEqual(0, missed.Count, scale.ToString("P0") + ": " + string.Join("; ", missed.Take(10)));
				});
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("At 100 % and 150 %, a click lands on a bumper, which has no mark near it, from just inside the hit radius on every side, and on nothing just outside it")]
		public void A_click_lands_within_the_hit_radius()
		{
			// A pixel's middle is within a pixel of the point asked for: 8.4 mm at 100 %.
			const float room = 20f;
			foreach (var scale in PadGeometryTest.CheckedScales)
				OnPicture(scale, (picture, imager) =>
				{
					foreach (var code in new[] { MapCode.LeftShoulder, MapCode.RightShoulder })
					{
						var middle = ControllerArt.MarkCentre(code);
						foreach (var side in new[] { new PointF(1, 0), new PointF(-1, 0), new PointF(0, 1), new PointF(0, -1) })
						{
							var inside = Pixel(picture, middle, side, XboxImageUserControl.HitRadius - room);
							var info = picture.HitTest(inside);
							Assert.AreEqual(code, info == null ? (MapCode?)null : info.Code,
								scale.ToString("P0") + ": a click just inside the hit radius of the " + code + " mark, at " + inside + ", misses it.");
							var outside = Pixel(picture, middle, side, XboxImageUserControl.HitRadius + room);
							Assert.IsNull(picture.HitTest(outside),
								scale.ToString("P0") + ": a click just outside the hit radius of the " + code + " mark, at " + outside + ", lands on a mapping.");
						}
					}
				});
		}

		/// <summary>The pixel a distance from a point of the art, in millimetres, to one side.</summary>
		static Point Pixel(XboxImageUserControl picture, PointF middle, PointF side, float distance)
		{
			return Point.Truncate(PadGeometryTest.ToPixels(picture.BodyBounds, new PointF(middle.X + side.X * distance, middle.Y + side.Y * distance)));
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The pointer on the middle of each mark shows that mark's group and points at that mark")]
		public void The_pointer_on_a_mark_shows_its_group()
		{
			OnPicture(1f, (picture, imager) =>
			{
				foreach (var code in ControllerArt.MarkCodes)
				{
					Ui.Hover(picture, Point.Truncate(PadGeometryTest.ToPixels(picture.BodyBounds, ControllerArt.MarkCentre(code))));
					Assert.IsTrue(GroupShown(imager, code), "The pointer on the " + code + " mark does not show its group.");
					Assert.AreEqual(code, imager.PointedMark, "The pointer on the " + code + " mark points at another.");
				}
			});
		}

		static readonly Dictionary<MapCode, Color> FaceButtonColors = new Dictionary<MapCode, Color>
		{
			{ MapCode.ButtonA, Color.FromArgb(0x42, 0xC7, 0x65) },
			{ MapCode.ButtonB, Color.FromArgb(0xFF, 0x6B, 0x66) },
			{ MapCode.ButtonX, Color.FromArgb(0x66, 0x99, 0xFF) },
			{ MapCode.ButtonY, Color.FromArgb(0xFF, 0xCC, 0x66) },
		};

		[TestMethod, TestCategory("pad-images")]
		[Description("On a bare cap, in both themes, each letter and icon shows clearly on its cap and A, B, X and Y keep their colours")]
		public void Every_symbol_shows_on_its_bare_cap()
		{
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { JocysCom.ClassLibrary.Controls.Themes.ThemeType.Light, JocysCom.ClassLibrary.Controls.Themes.ThemeType.Dark })
					{
						JocysCom.ClassLibrary.Controls.Themes.FormsTheme.SetTheme(theme);
						using (var picture = new XboxImageUserControl { Size = PadGeometryTest.PictureSize(2f) })
						using (var drawn = PadGeometryTest.Draw(picture))
							foreach (var code in Lettered)
							{
								Point inside, cap;
								SymbolPixels(picture, code, out inside, out cap);
								var letter = drawn.GetPixel(inside.X, inside.Y);
								var round = drawn.GetPixel(cap.X, cap.Y);
								var message = string.Format("{0}: the {1} symbol is drawn {2} on a cap drawn {3}.", theme, code,
									ColorTranslator.ToHtml(letter), ColorTranslator.ToHtml(round));
								Color expected;
								if (FaceButtonColors.TryGetValue(code, out expected))
									Assert.IsTrue(Unlike(letter, expected) <= 12, message + " Expected " + ColorTranslator.ToHtml(expected) + ".");
								Assert.IsTrue(Unlike(letter, round) >= 120, message);
							}
					}
				}
				finally
				{
					JocysCom.ClassLibrary.Controls.Themes.FormsTheme.SetTheme(JocysCom.ClassLibrary.Controls.Themes.ThemeType.Light);
				}
			});
		}

		/// <summary>How unlike two colours are: the sum of the differences of their channels.</summary>
		static int Unlike(Color a, Color b)
		{
			return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
		}

		/// <summary>
		/// A pixel wholly on a mapping's letter or icon, and one wholly on its mark a pixel clear of the letter, each as near the
		/// letter's middle as there is one.
		/// </summary>
		static void SymbolPixels(XboxImageUserControl picture, MapCode code, out Point inside, out Point cap)
		{
			var body = picture.BodyBounds;
			var mmX = ControllerArt.CanvasWidth / body.Width;
			var mmY = ControllerArt.CanvasHeight / body.Height;
			var mark = ControllerArt.GetMark(code);
			var symbol = ControllerArt.GetSymbol(code);
			var bounds = ControllerArt.MarkBounds(code);
			var letter = symbol.GetBounds();
			var middle = new PointF(letter.X + letter.Width / 2, letter.Y + letter.Height / 2);
			double bestInside = double.MaxValue, bestCap = double.MaxValue;
			inside = cap = Point.Empty;
			using (var bitmap = new Bitmap(1, 1))
			using (var g = Graphics.FromImage(bitmap))
				for (var y = body.Y + (int)(bounds.Top / mmY); y <= body.Y + (int)(bounds.Bottom / mmY); y++)
					for (var x = body.X + (int)(bounds.Left / mmX); x <= body.X + (int)(bounds.Right / mmX); x++)
					{
						var pixel = new RectangleF((x - body.X) * mmX, (y - body.Y) * mmY, mmX, mmY);
						var round = RectangleF.Inflate(pixel, mmX, mmY);
						var dx = (x + 0.5 - body.X) * mmX - middle.X;
						var dy = (y + 0.5 - body.Y) * mmY - middle.Y;
						var distance = dx * dx + dy * dy;
						using (var off = new Region(pixel))
						{
							off.Exclude(symbol);
							if (off.IsEmpty(g) && distance < bestInside)
							{
								bestInside = distance;
								inside = new Point(x, y);
								continue;
							}
						}
						using (var off = new Region(round))
						using (var on = new Region(round))
						{
							off.Exclude(mark);
							on.Intersect(symbol);
							if (off.IsEmpty(g) && on.IsEmpty(g) && distance < bestCap)
							{
								bestCap = distance;
								cap = new Point(x, y);
							}
						}
					}
			Assert.IsTrue(bestInside < double.MaxValue, "No pixel lies wholly on the " + code + " symbol.");
			Assert.IsTrue(bestCap < double.MaxValue, "No pixel of the " + code + " mark is clear of its symbol.");
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("memory")]
		[Description("A picture painted at two sizes keeps one body, of the second size, and lets the first go")]
		public void The_picture_keeps_one_body()
		{
			Ui.OnUiThread(() =>
			{
				using (var picture = new XboxImageUserControl { Size = PadGeometryTest.PictureSize(1f) })
				{
					using (PadGeometryTest.Draw(picture)) { }
					var first = picture.CachedBody;
					Assert.IsNotNull(first, "The picture keeps no body after a paint.");
					picture.Size = PadGeometryTest.PictureSize(1.5f);
					using (PadGeometryTest.Draw(picture)) { }
					var second = picture.CachedBody;
					Assert.AreNotSame(first, second, "The body kept for the first size was painted at the second.");
					Assert.AreEqual(picture.BodyBounds.Size, second.Size, "The body kept is not of the size last painted.");
					// A disposed bitmap refuses to tell its size.
					Assert.ThrowsExactly<ArgumentException>(() => { var width = first.Width; }, "The body of the first size is still held.");
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("critical")]
		[Description("A paint with all 26 marks lit costs no more than three times a bare paint and 2 ms")]
		public void Lit_marks_cost_little_to_paint()
		{
			var infos = PadGeometryTest.RealMappings();
			Ui.OnUiThread(() =>
			{
				using (var picture = new XboxImageUserControl())
				using (var bare = new Bitmap(picture.Width, picture.Height))
				using (var lit = new Bitmap(picture.Width, picture.Height))
				{
					picture.InitializeImages(infos, null, MapTo.Controller1);
					var bounds = new Rectangle(Point.Empty, picture.Size);
					var bareMs = ControllerPicturePaintTest.PaintMs("bare", picture, bare, bounds);
					foreach (var code in ControllerArt.MarkCodes)
						picture.SetImage(code, NavImageType.Normal, true);
					var litMs = ControllerPicturePaintTest.PaintMs("all 26 marks lit", picture, lit, bounds);
					Assert.IsTrue(litMs <= bareMs * 3 + 2, "A paint with every mark lit takes " + litMs.ToString("0.00") + " ms against "
						+ bareMs.ToString("0.00") + " ms bare.");
				}
			});
		}

		/// <summary>
		/// A picture at a screen scale, the size its body fills, with the real mapping list and a pad's lights behind it, for
		/// the pointer to move over. Runs on the interface thread.
		/// </summary>
		static void OnPicture(float scale, Action<XboxImageUserControl, PadControlImager> check)
		{
			var infos = PadGeometryTest.RealMappings();
			Ui.OnUiThread(() =>
			{
				using (var imager = new PadControlImager())
				using (var picture = new XboxImageUserControl { Size = PadGeometryTest.PictureSize(scale) })
				{
					imager.Infos = infos;
					imager.ImageControl = picture;
					picture.InitializeImages(infos, imager, MapTo.Controller1);
					check(picture, imager);
				}
			});
		}

		/// <summary>Whether the marks of the group a mapping belongs to are shown, the pointer being near them.</summary>
		static bool GroupShown(PadControlImager imager, MapCode code)
		{
			if (SettingsConverter.LeftThumbCodes.Contains(code))
				return imager.ShowLeftThumbButtons;
			if (SettingsConverter.RightThumbCodes.Contains(code))
				return imager.ShowRightThumbButtons;
			if (SettingsConverter.DPadCodes.Contains(code))
				return imager.ShowDPadButtons;
			if (SettingsConverter.MainButtonCodes.Contains(code))
				return imager.ShowMainButtons;
			if (SettingsConverter.MenuButtonCodes.Contains(code))
				return imager.ShowMenuButtons;
			if (SettingsConverter.TriggerButtonCodes.Contains(code))
				return imager.ShowTriggerButtons;
			if (SettingsConverter.ShoulderButtonCodes.Contains(code))
				return imager.ShowShoulderButtons;
			Assert.Fail(code + " belongs to no group.");
			return false;
		}
	}
}
