// @under-test: App.v4/Controls/PadTabPages/General/CursorArt.cs, App.v4/Controls/PadTabPages/General/CursorArt.Generated.cs, App.v4/Controls/PadTabPages/General/InputChipGroup.cs
// @area: pad-images   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using x360ce.App.Controls;

namespace x360ce.Tests
{
	/// <summary>
	/// The pointer over an input that can be picked up is an open hand, from the press on it until the release a closed one,
	/// and over a box that will not take it the closed one with a stop sign, made from Windows' own hand, or drawn from the
	/// owner's art where Windows' hand is shaped otherwise, at the size the screen shows pointers at, each made once.
	/// </summary>
	[TestClass]
	public class CursorArtTest
	{
		public TestContext TestContext { get; set; }

		[TestMethod, TestCategory("pad-images")]
		[Description("The generated file records the SHA-256 of each pointer SVG master, and each is the master's own, so it was made from the art as it is")]
		public void The_generated_file_is_current()
		{
			var folder = Path.Combine(Ui.RepoRoot.FullName, "scripts", "art", "cursors");
			var generated = File.ReadAllText(Path.Combine(Ui.RepoRoot.FullName, "App.v4", "Controls", "PadTabPages", "General", "CursorArt.Generated.cs"));
			var recorded = Regex.Matches(generated, @"^// (\S+\.svg) sha256 ([0-9a-f]{64})\r?$", RegexOptions.Multiline).Cast<Match>()
				.ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
			var masters = Directory.GetFiles(folder, "*.svg").Select(Path.GetFileName).ToArray();
			CollectionAssert.AreEquivalent(new[] { "Open_Hand.svg", "Grabbing_Hand.svg", "Grabbing_Hand_Sign.svg" }, masters, "scripts/art/cursors holds other art than the hands and the sign.");
			CollectionAssert.AreEquivalent(masters, recorded.Keys.ToArray(), "The generated file does not record every SVG in scripts/art/cursors, and no other.");
			foreach (var name in masters)
				Assert.AreEqual(recorded[name], ControllerArtTest.Sha256(Path.Combine(folder, name)),
					name + " changed after CursorArt.Generated.cs was made: run scripts/art/build_controller_vector.");
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("Each pointer is drawn at every pointer size a screen asks for: a square of that size with nothing in its corners, the hand as large as Windows' hand (the art's where that is shaped otherwise), centred, white outlined in black, the sign red, only on the stop pointer and over the middle of the hand's lowest row with white below it, and the three differ")]
		public void The_pointers_are_drawn_at_every_pointer_size_holding_their_middle()
		{
			DrawnAtEverySize(false);
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The art, which draws the pointers where Windows' hand is shaped otherwise, passes the same checks at every pointer size with the hand at its fixed part of the square")]
		public void The_art_is_drawn_at_every_pointer_size_holding_its_middle()
		{
			DrawnAtEverySize(true);
		}

		/// <summary>Checks the three pointers at every pointer size, as the program draws them or drawn from the art.</summary>
		static void DrawnAtEverySize(bool fromArt)
		{
			var file = CursorArt.WindowsHandFile();
			foreach (var size in new[] { 32, 40, 48, 64, 96 })
			{
				// The height of the hand Windows shows at this size, when the hands are made from it.
				var held = CursorArt.HeldSize(file, size);
				var windows = held == 0 ? null : CursorArt.LoadPointer(file, held);
				var windowsHand = fromArt || CursorArt.FromWindowsHand(windows, held) == null
					? 0f : CursorArt.Reach(windows, held).Height * (float)size / held;
				var drawn = new List<int[]>();
				var reach = new Dictionary<CursorArt.Look, Rectangle>();
				foreach (CursorArt.Look look in Enum.GetValues(typeof(CursorArt.Look)))
				{
					var name = look + " at " + size + " px " + (windowsHand > 0 ? "from Windows' hand" : "from the art");
					using (var picture = fromArt ? CursorArt.DrawArt(look, size) : CursorArt.Draw(look, size))
					{
						Assert.AreEqual(new Size(size, size), picture.Size, name + ": drawn at another size.");
						foreach (var corner in new[] { new Point(0, 0), new Point(size - 1, 0), new Point(0, size - 1), new Point(size - 1, size - 1) })
							Assert.AreEqual(0, picture.GetPixel(corner.X, corner.Y).A, name + ": the picture reaches the corner " + corner + ".");
						var colours = new HashSet<int>();
						var dark = false;
						var red = false;
						int left = size, top = size, right = -1, bottom = -1;
						var pixels = new int[size * size];
						for (var y = 0; y < size; y++)
							for (var x = 0; x < size; x++)
							{
								var c = picture.GetPixel(x, y);
								pixels[y * size + x] = c.ToArgb();
								if (c.A == 255)
									colours.Add(c.ToArgb());
								// The outline is as thin as a pixel at the smallest size, so its pixels are only partly covered.
								if (c.A >= 100 && c.R < 80 && c.G < 80 && c.B < 80)
									dark = true;
								if (c.A == 255 && c.R > 180 && c.G < 140 && c.B < 140)
									red = true;
								if (c.A > 0)
								{
									left = Math.Min(left, x);
									top = Math.Min(top, y);
									right = Math.Max(right, x);
									bottom = Math.Max(bottom, y);
								}
							}
						Assert.IsTrue(colours.Contains(Color.White.ToArgb()) && dark, name + ": not white outlined in black.");
						Assert.AreEqual(look == CursorArt.Look.GrabbingHandStop, red, name + ": the stop sign is " + (red ? "" : "not ") + "there.");
						var longer = Math.Max(right - left + 1, bottom - top + 1);
						var wanted = windowsHand > 0 ? windowsHand : size * CursorArt.HandFill;
						if (look == CursorArt.Look.OpenHand)
						{
							Assert.IsTrue(Math.Abs(longer - wanted) <= 2, name + ": the hand is " + longer + " pixels, not " + wanted + ".");
							Assert.IsTrue(Math.Abs((left + right) / 2.0 - (size - 1) / 2.0) <= 1.5 && Math.Abs((top + bottom) / 2.0 - (size - 1) / 2.0) <= 1.5, name + ": the hand is off the middle.");
						}
						else
							Assert.IsTrue(longer <= wanted + 2 && longer >= wanted / 2, name + ": the hand is " + longer + " pixels, more than " + wanted + " or under half of it.");
						reach[look] = new Rectangle(left, top, right - left + 1, bottom - top + 1);
						Assert.AreEqual(255, picture.GetPixel(size / 2, size / 2).A, name + ": the middle of the picture, the pointer's point, is not on the hand.");
						drawn.Add(pixels);
					}
				}
				Assert.AreEqual(reach[CursorArt.Look.GrabbingHand], reach[CursorArt.Look.GrabbingHandStop], size + " px: the sign moves or enlarges the hand.");
				if (windowsHand > 0)
					SignStandsClearOnTheLowestRow(drawn[1], drawn[2], size);
				for (var i = 0; i < drawn.Count; i++)
					for (var j = i + 1; j < drawn.Count; j++)
						Assert.IsFalse(drawn[i].SequenceEqual(drawn[j]), size + " px: pointers " + i + " and " + j + " are the same picture.");
			}
		}

		/// <summary>
		/// Checks the stop sign on the closed hand made from Windows' hand: its middle within a pixel of the middle of the hand's
		/// lowest row, and white below it in every column it covers, clear of the outline. The sign is where the stop pointer
		/// differs from the closed hand by more than a trace.
		/// </summary>
		static void SignStandsClearOnTheLowestRow(int[] grab, int[] stop, int n)
		{
			var columns = new List<int>();
			for (var x = 0; x < n; x++)
			{
				var lowest = -1;
				for (var y = 0; y < n; y++)
				{
					Color a = Color.FromArgb(grab[y * n + x]), b = Color.FromArgb(stop[y * n + x]);
					if (Math.Abs(a.A - b.A) + Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24)
						lowest = y;
				}
				if (lowest < 0)
					continue;
				columns.Add(x);
				Assert.IsTrue(White(stop[(lowest + 1) * n + x]), n + " px: the stop sign touches the outline below it in column " + x + ".");
			}
			var bottom = Enumerable.Range(0, n).Last(y => Enumerable.Range(0, n).Any(x => Color.FromArgb(grab[y * n + x]).A >= 128));
			var solid = Enumerable.Range(0, n).Where(x => Color.FromArgb(grab[bottom * n + x]).A >= 128).ToArray();
			Assert.IsTrue(Math.Abs(columns.First() + columns.Last() - solid.First() - solid.Last()) <= 2, n + " px: the stop sign is off the middle of the hand's lowest row.");
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("Made from each of Windows' link hands at every size it holds: in the open hand the middle finger is the longest, the pointing and ring fingers two thirds of a width shorter, the little finger a width shorter still; in the closed hand the fingers curl lower, the middle one highest, the pointing one level with the ring one, and the thumb folds against the palm, its side bending round into the palm's edge; both keep Windows' colours, soft round fingertips, fingers and palm")]
		public void The_hands_made_from_Windows_hand_have_a_hands_fingers()
		{
			var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Cursors");
			Assert.IsTrue(File.Exists(Path.Combine(folder, "aero_link.cur")), "Windows' link hand is missing.");
			foreach (var name in new[] { "aero_link.cur", "aero_link_l.cur", "aero_link_xl.cur" })
			{
				var file = Path.Combine(folder, name);
				if (!File.Exists(file))
					continue;
				foreach (var held in new[] { 32, 48, 64, 96, 128 }.Select(x => CursorArt.HeldSize(file, x)).Distinct())
				{
					var at = name + " at " + held + " px";
					var windows = CursorArt.LoadPointer(file, held);
					var hands = CursorArt.FromWindowsHand(windows, held);
					Assert.IsNotNull(hands, at + ": no hands made from it.");
					var colours = new HashSet<int>(windows);
					Assert.IsTrue(hands.All(hand => hand.All(colours.Contains)), at + ": a hand has a colour Windows' hand does not.");
					Func<int[], int[]> tip = p => p.Skip(CursorArt.Reach(p, held).Top * held).Take(held).Where(c => c != 0).ToArray();
					Assert.IsTrue(tip(windows).Any(c => Color.FromArgb(c).A < 255) && hands.All(hand => tip(hand).SequenceEqual(tip(windows))), at + ": a fingertip is not Windows' soft round one.");
					int[] fingers, curled;
					var open = FingerTops(hands[0], held, out fingers);
					var closed = FingerTops(hands[1], held, out curled);
					TestContext.WriteLine(at + ": finger columns " +string.Join(", ", fingers) + ", open tops " + string.Join(", ", open) + ", closed tops " + string.Join(", ", closed));
					var pitch = (fingers[3] - fingers[0]) / 3.0;
					for (var k = 1; k < 4; k++)
						Assert.IsTrue(Math.Abs(fingers[k] - fingers[k - 1] - pitch) <= 1, at + ": the fingers are not a finger apart.");
					CollectionAssert.AreEqual(fingers, curled, at + ": the fingers move when the hand closes.");
					Assert.IsTrue(open[1] < open[0] && open[0] == open[2] && open[2] < open[3], at + ": the open hand's fingers are not as long as a hand's.");
					Assert.IsTrue(Math.Abs(open[0] - open[1] - pitch * 2 / 3) <= 1 && Math.Abs(open[3] - open[2] - pitch) <= 1, at + ": the open hand's fingers do not end 2/3 and 1 width apart.");
					Assert.IsTrue(closed[1] < closed[0] && closed[0] == closed[2] && closed[2] < closed[3], at + ": the closed hand's fingers do not curl as a hand's.");
					for (var k = 0; k < 4; k++)
						Assert.IsTrue(closed[k] > open[k], at + ": finger " + k + " is not curled lower in the closed hand.");
					var thumb = Top(hands[1], held, fingers[0] - (int)Math.Round(pitch));
					Assert.IsTrue(thumb > closed[0] && thumb < held, at + ": the closed hand's thumb is not folded beside the pointing finger.");
					var openReach = CursorArt.Reach(hands[0], held);
					var closedReach = CursorArt.Reach(hands[1], held);
					Assert.IsTrue(closedReach.Left > openReach.Left, at + ": the closed hand's thumb sticks out as far as the open hand's.");
					Assert.IsTrue(CornerTurn(hands[1], held) < 0.4, at + ": the thumb's straight side meets the palm's slanting edge at a sharp corner.");
					Assert.AreEqual(openReach.Right, closedReach.Right, at + ": the palm's side moves when the hand closes.");
					Assert.AreEqual(openReach.Bottom, closedReach.Bottom, at + ": the wrist moves when the hand closes.");
					var wrist = (openReach.Bottom - 1) * held;
					CollectionAssert.AreEqual(hands[0].Skip(wrist).Take(held).ToArray(), hands[1].Skip(wrist).Take(held).ToArray(), at + ": the wrist changes when the hand closes.");
				}
			}
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("No hands are made from a pointer not shaped as Windows' link hand, such as the arrow, nor from no picture or an empty one, and no picture is read from a missing file, an empty one or an animated pointer, so the pointers are drawn from the art")]
		public void A_pointer_not_shaped_as_Windows_hand_leaves_the_hands_to_the_art()
		{
			Assert.IsNull(CursorArt.FromWindowsHand(null, 32), "Hands made from no picture.");
			Assert.IsNull(CursorArt.FromWindowsHand(new int[32 * 32], 32), "Hands made from an empty picture.");
			var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Cursors");
			var arrow = Path.Combine(folder, "aero_arrow.cur");
			foreach (var size in new[] { 32, 48, 64, 96, 128 })
			{
				var held = CursorArt.HeldSize(arrow, size);
				Assert.IsTrue(held > 0, "No picture read from the arrow for " + size + " px.");
				Assert.IsNull(CursorArt.FromWindowsHand(CursorArt.LoadPointer(arrow, held), held), "Hands made from the arrow at " + held + " px.");
			}
			var busy = Path.Combine(folder, "aero_busy.ani");
			Assert.IsTrue(File.Exists(busy), "Windows' animated busy pointer is missing.");
			Assert.AreEqual(0, CursorArt.HeldSize(busy, 32), "A picture read from the animated pointer.");
			var empty = Path.GetTempFileName();
			try
			{
				Assert.AreEqual(0, CursorArt.HeldSize(empty, 32), "A picture read from an empty file.");
				File.Delete(empty);
				Assert.AreEqual(0, CursorArt.HeldSize(empty, 32), "A picture read from a missing file.");
				Assert.IsNull(CursorArt.LoadPointer(empty, 32), "A pointer loaded from a missing file.");
			}
			finally
			{
				File.Delete(empty);
			}
		}

		/// <summary>
		/// The tops of a hand's pointing, middle, ring and little finger, as rows, and the columns down their middles: the four
		/// furthest right of the white fills in the highest row that crosses the most fills, the four as wide as each other,
		/// so below the round of every fingertip.
		/// </summary>
		static int[] FingerTops(int[] hand, int n, out int[] middles)
		{
			var most = new List<Point>();
			for (var y = 0; y < n; y++)
			{
				var row = new List<Point>();
				for (var x = 0; x < n; x++)
					if (White(hand[y * n + x]) && (x == 0 || !White(hand[y * n + x - 1])))
					{
						var end = x;
						while (end + 1 < n && White(hand[y * n + end + 1]))
							end++;
						row.Add(new Point(x, end));
					}
				if (row.Count > most.Count && row.Skip(row.Count - 4).Select(run => run.Y - run.X).Distinct().Count() == 1)
					most = row;
			}
			Assert.IsTrue(most.Count >= 4, "No row of the hand crosses four fingers as wide as each other.");
			var columns = most.Skip(most.Count - 4).Select(run => (run.X + run.Y) / 2).ToArray();
			middles = columns;
			return columns.Select(x => Top(hand, n, x)).ToArray();
		}

		/// <summary>
		/// How sharply the closed hand's left edge turns from the thumb's straight side into the palm's slanting edge: its first
		/// step right below the straight side, as a part of the slanting edge's own step further down. A row's edge is how far
		/// in from the left the hand starts, a soft pixel counted by how much of it is clear.
		/// </summary>
		static double CornerTurn(int[] hand, int n)
		{
			var edge = Enumerable.Range(0, n).Select(y => Enumerable.Range(0, n / 2).Sum(x => 1 - Color.FromArgb(hand[y * n + x]).A / 255.0)).ToArray();
			var straight = edge.Min();
			var k = Array.FindLastIndex(edge, e => e < straight + 0.05);
			while (edge[k + 1] - edge[k] <= 0.05)
				k++;
			var below = k + Math.Max(2, n / 16);
			return (edge[k + 1] - edge[k]) / ((edge[below + 3] - edge[below]) / 3);
		}

		/// <summary>The first row down the column where the hand is at least half opaque, or the square's size where it never is.</summary>
		static int Top(int[] hand, int n, int x)
		{
			var y = 0;
			while (y < n && Color.FromArgb(hand[y * n + x]).A < 128)
				y++;
			return y;
		}

		/// <summary>Whether a pixel is the white of a hand's fill.</summary>
		static bool White(int argb)
		{
			var c = Color.FromArgb(argb);
			return c.A >= 224 && c.R >= 224 && c.G >= 224 && c.B >= 224;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The pointers are made once for the pointer size the screen shows: the same three objects every time, each as large as Windows' own pointers, with its point in the middle of the picture, and made again with nothing left behind")]
		public void Each_hand_is_made_once_with_its_point_in_the_middle()
		{
			Ui.OnUiThread(() =>
			{
				var size = SystemInformation.CursorSize.Width;
				var open = CursorArt.OpenHand;
				var grabbing = CursorArt.GrabbingHand;
				var stop = CursorArt.GrabbingHandStop;
				Assert.AreSame(open, CursorArt.OpenHand, "The open hand is made again on every ask.");
				Assert.AreSame(grabbing, CursorArt.GrabbingHand, "The closed hand is made again on every ask.");
				Assert.AreSame(stop, CursorArt.GrabbingHandStop, "The closed hand with a stop sign is made again on every ask.");
				Assert.AreNotSame(open, grabbing);
				Assert.AreNotSame(grabbing, stop);
				foreach (var cursor in new[] { open, grabbing, stop })
				{
					Assert.AreEqual(SystemInformation.CursorSize, cursor.Size, "The pointer is not as large as Windows' own pointers.");
					ICONINFO info;
					Assert.IsTrue(GetIconInfo(cursor.Handle, out info), "Windows does not know the pointer.");
					try
					{
						Assert.AreEqual(size / 2, info.xHotspot, "The pointer's point is not the middle across.");
						Assert.AreEqual(size / 2, info.yHotspot, "The pointer's point is not the middle down.");
					}
					finally
					{
						DeleteObject(info.hbmMask);
						DeleteObject(info.hbmColor);
					}
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("200 hovers over a chip and away, 200 drags of a chip and 200 times the pointers made again leave the program's GDI and USER object counts where they were")]
		public void Hovering_and_dragging_cost_no_handles()
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
				using (var group = new InputChipGroup { Dock = DockStyle.Fill })
				{
					group.Chips = InputChips.Create(4, 0, 0, 0);
					form.Controls.Add(group);
					form.Show();
					Application.DoEvents();
					var bounds = group.BoundsOf(group.Chips[0]);
					var over = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
					var away = new Point(group.Width - 1, group.Height - 1);
					var feedback = typeof(Control).GetMethod("OnGiveFeedback", BindingFlags.Instance | BindingFlags.NonPublic);
					Action cycle = () =>
					{
						Ui.Hover(group, over);
						Assert.AreSame(CursorArt.OpenHand, group.Cursor, "The pointer over a chip is not the open hand.");
						Ui.Hover(group, away);
						Assert.AreEqual(Cursors.Default, group.Cursor);
						feedback.Invoke(group, new object[] { new GiveFeedbackEventArgs(DragDropEffects.Copy, true) });
						Assert.AreEqual(CursorArt.GrabbingHand.Handle, Cursor.Current.Handle, "The pointer while a chip is carried is not the closed hand.");
					};
					// Everything the first cycles make is made before the count is taken.
					for (var i = 0; i < 200; i++)
						cycle();
					for (var i = 0; i < 20; i++)
					{
						CursorArt.Release();
						Assert.IsNotNull(CursorArt.OpenHand);
						Assert.IsNotNull(CursorArt.GrabbingHand);
						Assert.IsNotNull(CursorArt.GrabbingHandStop);
					}
					GC.Collect();
					GC.WaitForPendingFinalizers();
					var before = MemoryLeak.Measure(Process.GetCurrentProcess());
					for (var i = 0; i < 200; i++)
						cycle();
					for (var i = 0; i < 200; i++)
					{
						CursorArt.Release();
						Assert.IsNotNull(CursorArt.OpenHand);
						Assert.IsNotNull(CursorArt.GrabbingHand);
						Assert.IsNotNull(CursorArt.GrabbingHandStop);
					}
					GC.Collect();
					GC.WaitForPendingFinalizers();
					var after = MemoryLeak.Measure(Process.GetCurrentProcess());
					TestContext.WriteLine("before: " + before + "\r\nafter:  " + after);
					Assert.IsTrue(after.GdiHandles <= before.GdiHandles + 2, "GDI objects grew from " + before.GdiHandles + " to " + after.GdiHandles + ".");
					Assert.IsTrue(after.UserHandles <= before.UserHandles + 2, "USER objects grew from " + before.UserHandles + " to " + after.UserHandles + ".");
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("Which pointer each state gets: the open hand over a chip with no button down, plain elsewhere, the closed hand while a button holds a chip, and the stop sign only where the place under the closed hand refuses the chip")]
		public void Each_state_gets_its_pointer()
		{
			Ui.OnUiThread(() =>
			{
				foreach (var overChip in new[] { false, true })
					foreach (var takes in new bool?[] { null, true, false })
					{
						var state = "over a chip " + overChip + ", takes " + takes;
						Assert.AreEqual(overChip ? CursorArt.OpenHand : Cursors.Default, InputChipGroup.PointerFor(overChip, false, takes), "No button down, " + state);
						Assert.AreSame(takes == false ? CursorArt.GrabbingHandStop : CursorArt.GrabbingHand, InputChipGroup.PointerFor(overChip, true, takes), "Button down, " + state);
					}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("From the press on a chip until the release the pointer is the closed hand wherever it is reported, the open hand shows only with no button down, and a press on nothing grabs nothing")]
		public void The_pointer_is_the_closed_hand_from_the_press_until_the_release()
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
				using (var group = new InputChipGroup { Dock = DockStyle.Fill })
				{
					group.Chips = InputChips.Create(4, 0, 0, 0);
					form.Controls.Add(group);
					form.Show();
					Application.DoEvents();
					var bounds = group.BoundsOf(group.Chips[0]);
					var over = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
					var near = new Point(over.X + 1, over.Y);
					var away = new Point(group.Width - 1, group.Height - 1);
					Send(group, WM_MOUSEMOVE, 0, over);
					Assert.AreSame(CursorArt.OpenHand, group.Cursor, "Over a chip with no button down.");
					Send(group, WM_LBUTTONDOWN, MK_LBUTTON, over);
					Assert.AreSame(CursorArt.GrabbingHand, group.Cursor, "At the press, before the pointer has moved.");
					Send(group, WM_MOUSEMOVE, MK_LBUTTON, near);
					Assert.AreSame(CursorArt.GrabbingHand, group.Cursor, "Moving a little with the button down.");
					Send(group, WM_MOUSEMOVE, 0, away);
					Assert.AreSame(CursorArt.GrabbingHand, group.Cursor, "The pointer reported off the chip before the release.");
					Send(group, WM_LBUTTONUP, 0, over);
					Assert.AreSame(CursorArt.OpenHand, group.Cursor, "Released over the chip.");
					Send(group, WM_LBUTTONDOWN, MK_LBUTTON, over);
					Send(group, WM_LBUTTONUP, 0, away);
					Assert.AreEqual(Cursors.Default, group.Cursor, "Released away from the chip.");
					Send(group, WM_LBUTTONDOWN, MK_LBUTTON, away);
					Assert.AreEqual(Cursors.Default, group.Cursor, "A press on no chip.");
					Send(group, WM_LBUTTONUP, 0, away);
				}
			});
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("While a chip is in the air the feedback is the closed hand, with the stop sign only where the place under the pointer says it will not take the chip, and the system's own pointers are not used")]
		public void The_feedback_in_the_air_is_the_closed_hand_and_the_stop_sign_where_refused()
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
				using (var group = new InputChipGroup { Dock = DockStyle.Fill })
				{
					group.Chips = InputChips.Create(4, 0, 0, 0);
					form.Controls.Add(group);
					form.Show();
					Application.DoEvents();
					var feedback = typeof(Control).GetMethod("OnGiveFeedback", BindingFlags.Instance | BindingFlags.NonPublic);
					var dragging = typeof(InputChipGroup).GetField("_Dragging", BindingFlags.Instance | BindingFlags.NonPublic);
					dragging.SetValue(group, group.Chips[0]);
					try
					{
						foreach (var takes in new bool?[] { null, true, false, true, null })
						{
							group.TakesAt = (point, payload) => takes;
							var args = new GiveFeedbackEventArgs(DragDropEffects.Copy, true);
							feedback.Invoke(group, new object[] { args });
							Assert.IsFalse(args.UseDefaultCursors, "The system's pointers are used.");
							var expected = takes == false ? CursorArt.GrabbingHandStop : CursorArt.GrabbingHand;
							Assert.AreEqual(expected.Handle, Cursor.Current.Handle, "Over a place that takes: " + takes);
						}
					}
					finally
					{
						dragging.SetValue(group, null);
					}
				}
			});
		}

		const int WM_MOUSEMOVE = 0x0200;
		const int WM_LBUTTONDOWN = 0x0201;
		const int WM_LBUTTONUP = 0x0202;
		const int MK_LBUTTON = 0x0001;

		/// <summary>Sends a mouse message to a control as the window system would, at a client point.</summary>
		static void Send(Control control, int message, int keys, Point at)
		{
			SendMessage(control.Handle, message, new IntPtr(keys), new IntPtr((at.Y << 16) | (at.X & 0xFFFF)));
		}

		[DllImport("user32.dll")]
		static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

		[StructLayout(LayoutKind.Sequential)]
		struct ICONINFO
		{
			public bool fIcon;
			public int xHotspot;
			public int yHotspot;
			public IntPtr hbmMask;
			public IntPtr hbmColor;
		}

		[DllImport("user32.dll")]
		static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);

		[DllImport("gdi32.dll")]
		static extern bool DeleteObject(IntPtr handle);
	}
}
