// @under-test: App.v4/Controls/PadTabPages/General/CursorArt.WindowsHand.cs
// @area: pad-images   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using x360ce.App.Controls;

namespace x360ce.Tests
{
	/// <summary>
	/// The open and the closed hand are made from the hand Windows shows over a link, with its outline and colours and a hand's
	/// fingers, and only from a hand shaped as Windows' own: from any other pointer, no picture or no file, the art draws them.
	/// </summary>
	[TestClass]
	public class CursorArtWindowsHandTest
	{
		public TestContext TestContext { get; set; }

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
		internal static bool White(int argb)
		{
			var c = Color.FromArgb(argb);
			return c.A >= 224 && c.R >= 224 && c.G >= 224 && c.B >= 224;
		}
	}
}
