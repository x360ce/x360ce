// @under-test: App.v4/Controls/PadTabPages/General/CursorArt.cs, App.v4/Controls/PadTabPages/General/CursorArt.Generated.cs, App.v4/Controls/PadTabPages/General/InputChipGroup.cs
// @area: pad-images   @layer: unit
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;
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
	/// and over a box that will not take it Windows' own prohibition sign. The hands are drawn from the art as tall as Windows'
	/// hand at the size the screen shows pointers at, each made once.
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
			CollectionAssert.AreEquivalent(new[] { "Hand_Open_Icon_128.svg", "Hand_Closed_Icon_128.svg" }, masters, "scripts/art/cursors holds other art than the hands.");
			CollectionAssert.AreEquivalent(masters, recorded.Keys.ToArray(), "The generated file does not record every SVG in scripts/art/cursors, and no other.");
			foreach (var name in masters)
				Assert.AreEqual(recorded[name], ControllerArtTest.Sha256(Path.Combine(folder, name)),
					name + " changed after CursorArt.Generated.cs was made: run scripts/art/build_controller_vector.");
		}

		/// <summary>How wide Windows' link hand, aero_link.cur, is outlined in each picture it holds, in pixels, by the picture's size.</summary>
		static readonly Dictionary<int, int> WindowsOutline = new Dictionary<int, int> { { 32, 1 }, { 48, 1 }, { 64, 1 }, { 96, 2 }, { 128, 2 } };

		[TestMethod, TestCategory("pad-images")]
		[Description("At every size Windows' own link hand, aero_link.cur, holds a picture of, each hand is drawn in a square of that size with nothing in its corners and the art under the pointer's point: the open hand exactly as tall as Windows' hand and in the middle, the hands white and outlined in black as wide as Windows' hand is, and the two differ")]
		public void The_hands_are_as_tall_as_Windows_hand_at_every_pointer_size()
		{
			foreach (var size in WindowsOutline.Keys)
			{
				int height;
				using (var windows = PointerPicture(AeroLink, size))
				{
					Assert.IsNotNull(windows, "aero_link.cur holds no 32-bit picture " + size + " pixels wide.");
					height = RowsShowing(windows);
				}
				var drawn = new List<int[]>();
				foreach (CursorArt.Look look in Enum.GetValues(typeof(CursorArt.Look)))
				{
					var name = look + " at " + size + " px";
					using (var picture = CursorArt.Draw(look, size, height))
					{
						Assert.AreEqual(new Size(size, size), picture.Size, name + ": drawn at another size.");
						var pixels = new int[size * size];
						int left = size, top = size, right = -1, bottom = -1;
						bool white = false, dark = false;
						for (var y = 0; y < size; y++)
							for (var x = 0; x < size; x++)
							{
								var c = picture.GetPixel(x, y);
								pixels[y * size + x] = c.ToArgb();
								if (c.A == 0)
									continue;
								white |= IsWhite(c);
								// A line a pixel wide only partly covers most of its pixels.
								dark |= c.A >= 100 && c.R < 80 && c.G < 80 && c.B < 80;
								left = Math.Min(left, x);
								top = Math.Min(top, y);
								right = Math.Max(right, x);
								bottom = Math.Max(bottom, y);
							}
						foreach (var corner in new[] { 0, size - 1, size * (size - 1), size * size - 1 })
							Assert.AreEqual(0, Color.FromArgb(pixels[corner]).A, name + ": the picture reaches a corner.");
						Assert.AreEqual(255, picture.GetPixel(size / 2, size / 2).A, name + ": the pointer's point, the middle of the picture, is not on the art.");
						Assert.IsTrue(white, name + ": nothing is white.");
						Assert.IsTrue(dark, name + ": not outlined in black.");
						TestContext.WriteLine("{0}: {1} x {2} pixels, Windows' hand {3} tall", name, right - left + 1, bottom - top + 1, height);
						if (look == CursorArt.Look.OpenHand)
						{
							Assert.AreEqual(height, bottom - top + 1, name + ": the hand is not as tall as Windows' hand.");
							Assert.IsTrue(Math.Abs((left + right + 1) / 2f - size / 2f) <= 1 && Math.Abs((top + bottom + 1) / 2f - size / 2f) <= 1, name + ": the hand is off the middle.");
						}
						var width = OutlineAcross(pixels, size, size / 2);
						Assert.IsTrue(Math.Abs(width - WindowsOutline[size]) <= 0.25, name + ": the outline is " + width.ToString("0.00") + " pixels wide, not " + WindowsOutline[size] + " as Windows' hand's is.");
						drawn.Add(pixels);
					}
				}
				Assert.IsFalse(drawn[0].SequenceEqual(drawn[1]), size + " px: the open and the closed hand are the same picture.");
			}
		}

		[TestMethod, TestCategory("pad-images")]
		[Description("The hands are made as tall as the hand Windows shows over a link now: the pointer scheme's hand at the pointer size, as its file holds it, not WinForms' own older hand")]
		public void The_hands_take_their_height_from_the_hand_Windows_shows()
		{
			var size = SystemInformation.CursorSize.Width;
			var file = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Cursors", "Hand", null) as string;
			file = string.IsNullOrEmpty(file) ? AeroLink : Environment.ExpandEnvironmentVariables(file);
			using (var windows = PointerPicture(file, size))
			{
				if (windows == null)
					Assert.Inconclusive(file + " holds no 32-bit picture " + size + " pixels wide to compare with.");
				Assert.AreEqual(RowsShowing(windows), CursorArt.WindowsHandHeight(size), "Not the height of " + file + " at " + size + " pixels.");
			}
		}

		/// <summary>Windows' own hand over a link.</summary>
		static readonly string AeroLink = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Cursors", "aero_link.cur");

		/// <summary>The picture of the given width a pointer file holds, read from its bytes: a PNG or a 32-bit one; or null when it holds none.</summary>
		static Bitmap PointerPicture(string file, int size)
		{
			if (!File.Exists(file))
				return null;
			var bytes = File.ReadAllBytes(file);
			for (var i = 0; i < BitConverter.ToUInt16(bytes, 4); i++)
			{
				// Each picture is listed in 16 bytes after the first 6: its width, 0 meaning 256, then where its data is.
				var entry = 6 + i * 16;
				if ((bytes[entry] == 0 ? 256 : bytes[entry]) != size)
					continue;
				var offset = BitConverter.ToInt32(bytes, entry + 12);
				if (bytes[offset] == 0x89 && bytes[offset + 1] == 'P')
					using (var stream = new MemoryStream(bytes, offset, BitConverter.ToInt32(bytes, entry + 8)))
					using (var png = new Bitmap(stream))
						return new Bitmap(png);
				if (BitConverter.ToUInt16(bytes, offset + 14) != 32)
					return null;
				// The rows are stored from the bottom up, each pixel as blue, green, red and alpha.
				var start = offset + BitConverter.ToInt32(bytes, offset);
				var picture = new Bitmap(size, size);
				for (var y = 0; y < size; y++)
					for (var x = 0; x < size; x++)
						picture.SetPixel(x, size - 1 - y, Color.FromArgb(BitConverter.ToInt32(bytes, start + (y * size + x) * 4)));
				return picture;
			}
			return null;
		}

		/// <summary>How many rows a picture's pixels that show at all take, from the first to the last.</summary>
		static int RowsShowing(Bitmap picture)
		{
			int top = -1, bottom = -1;
			for (var y = 0; y < picture.Height; y++)
				for (var x = 0; x < picture.Width; x++)
					if (picture.GetPixel(x, y).A > 0)
					{
						if (top < 0)
							top = y;
						bottom = y;
						break;
					}
			return top < 0 ? 0 : bottom - top + 1;
		}

		static bool IsWhite(Color c)
		{
			return c.A == 255 && c.R == 255 && c.G == 255 && c.B == 255;
		}

		/// <summary>
		/// How wide a hand's outline is at the right end of a row: from the picture's right edge in to the white fill, each pixel
		/// counted by how much of it is black, its opacity times its darkness; or -1 when the row reaches no white.
		/// </summary>
		static double OutlineAcross(int[] pixels, int n, int y)
		{
			var width = 0.0;
			for (var x = n - 1; x >= 0; x--)
			{
				var c = Color.FromArgb(pixels[y * n + x]);
				if (IsWhite(c))
					return width;
				width += c.A / 255.0 * (1 - (c.R + c.G + c.B) / 765.0);
			}
			return -1;
		}

		[TestMethod, TestCategory("pad-images"), TestCategory("ui")]
		[Description("The hands are made once for the pointer size the screen shows: the same two objects every time, each as large as Windows' own pointers, with its point in the middle of the picture, and made again with nothing left behind")]
		public void Each_hand_is_made_once_with_its_point_in_the_middle()
		{
			Ui.OnUiThread(() =>
			{
				var size = SystemInformation.CursorSize.Width;
				var open = CursorArt.OpenHand;
				var grabbing = CursorArt.GrabbingHand;
				Assert.AreSame(open, CursorArt.OpenHand, "The open hand is made again on every ask.");
				Assert.AreSame(grabbing, CursorArt.GrabbingHand, "The closed hand is made again on every ask.");
				Assert.AreNotSame(open, grabbing);
				foreach (var cursor in new[] { open, grabbing })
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
		[Description("Which pointer each state gets: the open hand over a chip with no button down, plain elsewhere, the closed hand while a button holds a chip, and Windows' prohibition sign only where the place under the pointer refuses the chip")]
		public void Each_state_gets_its_pointer()
		{
			Ui.OnUiThread(() =>
			{
				foreach (var overChip in new[] { false, true })
					foreach (var takes in new bool?[] { null, true, false })
					{
						var state = "over a chip " + overChip + ", takes " + takes;
						Assert.AreEqual(overChip ? CursorArt.OpenHand : Cursors.Default, InputChipGroup.PointerFor(overChip, false, takes), "No button down, " + state);
						Assert.AreSame(takes == false ? Cursors.No : CursorArt.GrabbingHand, InputChipGroup.PointerFor(overChip, true, takes), "Button down, " + state);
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
		[Description("While a chip is in the air the feedback is the closed hand, and Windows' prohibition sign only where the place under the pointer says it will not take the chip, and the default drag pointers are not used")]
		public void The_feedback_in_the_air_is_the_closed_hand_and_the_prohibition_sign_where_refused()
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
							Assert.IsFalse(args.UseDefaultCursors, "The default drag pointers are used.");
							var expected = takes == false ? Cursors.No : CursorArt.GrabbingHand;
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
