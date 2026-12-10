// @under-test: Engine/JocysCom/Controls/Themes/Default.Forms.cs, App.v4/Controls/PadTabPages/General/PadControlImager.cs
// @area: interface   @layer: unit
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;

namespace x360ce.Tests
{
	/// <summary>
	/// A control with the keyboard focus shows one mark, the same on every control: a dotted line one pixel wide with two off,
	/// round the control in the colour of its text, its corners rounded as the control's are. Windows Forms' own focus
	/// rectangle and an outline in the selection colour are not drawn.
	/// </summary>
	[TestClass]
	public class FocusMarkTest
	{
		public TestContext TestContext { get; set; }

		const int WM_UPDATEUISTATE = 0x0128;
		const int UIS_CLEAR = 2;
		const int UISF_HIDEFOCUS = 1;
		const int UISF_HIDEACCEL = 2;
		const int TBM_GETTHUMBRECT = 0x0419;

		[StructLayout(LayoutKind.Sequential)]
		struct RECT
		{
			public int Left, Top, Right, Bottom;
		}

		[DllImport("user32.dll")]
		static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

		[DllImport("user32.dll")]
		static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

		static readonly PropertyInfo ShowFocusCues = typeof(Control).GetProperty("ShowFocusCues", BindingFlags.Instance | BindingFlags.NonPublic);

		/// <summary>One kind of control, and where its focus mark is.</summary>
		class Case
		{
			public string Name;

			/// <summary>Adds the control and what stands beside it to the window, and gives back the control to focus.</summary>
			public Func<Form, Control> Make;

			/// <summary>Where the mark is drawn, in the picture of the control; none where it is found from what the focus changes.</summary>
			public Func<Control, Rectangle> Mark = control => new Rectangle(Point.Empty, control.Size);

			/// <summary>Where else the focus changes the picture: a check box's box, a slider's thumb.</summary>
			public Func<Control, Rectangle[]> Elsewhere = control => new Rectangle[0];

			/// <summary>The colour of the mark.</summary>
			public Func<Control, Color> Colour = control => control.ForeColor;

			/// <summary>Whether the control's left side stands against another button's, so its corners there are square.</summary>
			public bool JoinedLeft;
		}

		static Button Push(string text, int x, int width)
		{
			return new Button { Text = text, Location = new Point(x, 20), Size = new Size(width, 32) };
		}

		static int Pixels(double value)
		{
			return (int)Math.Round(value * ControlsHelper.DpiScale);
		}

		static readonly Case[] Cases =
		{
			new Case { Name = "Button", Make = form => { var b = Push("Save", 20, Pixels(120)); form.Controls.Add(b); return b; } },
			new Case
			{
				Name = "Split button's arrow half",
				JoinedLeft = true,
				Make = form =>
				{
					var copy = Push("Copy", 20, Pixels(100));
					var arrow = Push("▾", copy.Right, Pixels(32));
					form.Controls.Add(copy);
					form.Controls.Add(arrow);
					return arrow;
				},
			},
			new Case
			{
				Name = "Check box",
				Make = form => { var c = new CheckBox { Text = "Enabled", Location = new Point(20, 20), Size = new Size(Pixels(160), 24), Checked = true }; form.Controls.Add(c); return c; },
				Elsewhere = control => new[] { new Rectangle(0, 0, Pixels(24), control.Height) },
			},
			new Case
			{
				Name = "Radio button",
				Make = form => { var r = new RadioButton { Text = "Option", Location = new Point(20, 20), Size = new Size(Pixels(160), 24), Checked = true }; form.Controls.Add(r); return r; },
				Elsewhere = control => new[] { new Rectangle(0, 0, Pixels(24), control.Height) },
			},
			new Case
			{
				Name = "Drop-down list",
				Make = form =>
				{
					var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(20, 20), Width = Pixels(160) };
					c.Items.AddRange(new object[] { "One", "Two" });
					c.SelectedIndex = 0;
					form.Controls.Add(c);
					return c;
				},
			},
			new Case
			{
				Name = "Mapping box lit",
				Make = form =>
				{
					var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(20, 20), Width = Pixels(160) };
					c.Items.AddRange(new object[] { "Button 1", "Button 2" });
					c.SelectedIndex = 0;
					form.Controls.Add(c);
					return c;
				},
				Colour = control => FormsTheme.LightPalette["ForegroundBlack"],
			},
			new Case
			{
				Name = "Tab header",
				Make = form =>
				{
					var tabs = new TabControl { Location = new Point(20, 20), Size = new Size(Pixels(300), Pixels(120)) };
					tabs.TabPages.Add("General");
					tabs.TabPages.Add("Buttons");
					form.Controls.Add(tabs);
					return tabs;
				},
				Mark = null,
				Colour = control => FormsTheme.GetColor("ForegroundBlack"),
			},
			new Case
			{
				Name = "Slider",
				Make = form =>
				{
					var t = new TrackBar { Location = new Point(20, 20), Width = Pixels(240), Maximum = 100, Value = 50, TickStyle = TickStyle.None };
					form.Controls.Add(t);
					return t;
				},
				Elsewhere = control =>
				{
					var thumb = new RECT();
					SendMessage(control.Handle, TBM_GETTHUMBRECT, IntPtr.Zero, ref thumb);
					return new[] { new Rectangle(thumb.Left - Pixels(8), 0, thumb.Right - thumb.Left + Pixels(16), control.Height) };
				},
			},
			new Case
			{
				Name = "List item",
				Make = form =>
				{
					var l = new ListBox { Location = new Point(20, 20), Size = new Size(Pixels(160), Pixels(100)) };
					l.Items.AddRange(new object[] { "One", "Two", "Three" });
					l.SelectedIndex = 1;
					form.Controls.Add(l);
					return l;
				},
				Mark = control =>
				{
					var list = (ListBox)control;
					var origin = list.PointToScreen(Point.Empty);
					var window = list.Parent.PointToScreen(list.Location);
					var edge = new Point(origin.X - window.X, origin.Y - window.Y);
					var item = list.GetItemRectangle(list.SelectedIndex);
					item.Offset(edge);
					return item;
				},
				Colour = control => FormsTheme.GetColor("SelectedForeground", SystemColors.HighlightText),
			},
		};

		[TestMethod, TestCategory("interface")]
		[Description("A focused button, a split button's half, check box, radio button, drop-down list, lit mapping box, tab, slider and list item each show one dotted mark round them in the colour of their text, with the corners rounded as theirs are, and no other mark: not Windows Forms' own rectangle, not an outline in the selection colour; in both themes")]
		public void Every_control_shows_the_same_dotted_focus_mark()
		{
			var faults = new List<string>();
			TestContext.WriteLine("The screen's scale is " + ControlsHelper.DpiScale + ".");
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
						foreach (var test in Cases)
							faults.AddRange(Check(test, theme));
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

		[TestMethod, TestCategory("interface")]
		[Description("The mark is one pixel wide, two from 200 %, dotted one on and two off, and its corners are rounded by 4 device-independent pixels at 100, 125, 150 and 200 %, in both themes")]
		public void The_mark_keeps_its_shape_at_every_scale()
		{
			var faults = new List<string>();
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
						foreach (var dpi in new[] { 96, 120, 144, 192 })
							faults.AddRange(Draw(theme, dpi));
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
			Assert.AreEqual(0, faults.Count, faults.Count + " fault(s):" + Environment.NewLine + string.Join(Environment.NewLine, faults));
		}

		/// <summary>Faults of the mark drawn on a surface of a screen's resolution.</summary>
		static IEnumerable<string> Draw(ThemeType theme, int dpi)
		{
			var faults = new List<string>();
			var at = theme + " at " + dpi * 100 / 96 + " %: ";
			var scale = dpi / 96f;
			var line = Math.Max(1, (int)Math.Floor(scale));
			var radius = (int)Math.Round(4 * scale);
			using (var form = new Form { ClientSize = new Size(300, 120), StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
			{
				var button = new Button { Text = "Save", Location = new Point(20, 20), Size = new Size(120, 32) };
				form.Controls.Add(button);
				form.Show();
				FormsTheme.SetTheme(theme);
				FormsTheme.Apply(form);
				ShowCues(form);
				button.Focus();
				Application.DoEvents();
				var size = new Size((int)Math.Round(120 * scale), (int)Math.Round(32 * scale));
				using (var picture = new Bitmap(size.Width, size.Height))
				{
					picture.SetResolution(dpi, dpi);
					using (var g = Graphics.FromImage(picture))
					{
						g.Clear(button.BackColor);
						FormsTheme.DrawFocus(button, g, new Rectangle(Point.Empty, size), button.ForeColor, true, false);
					}
					SavePicture(picture, "focus-mark-" + theme + "-" + dpi * 100 / 96);
					var face = button.BackColor.ToArgb();
					Func<int, int, bool> on = (x, y) => picture.GetPixel(x, y).ToArgb() != face;
					var run = Enumerable.Range(radius + 2, size.Width - radius * 2 - 4).ToList();
					var dots = run.Count(x => on(x, 0));
					if (dots < run.Count * 0.2 || dots > run.Count * 0.8)
						faults.Add(at + "the top has " + dots + " dots in " + run.Count + " pixels, not a dotted line.");
					if (run.Count(x => on(x, line - 1)) < run.Count * 0.2)
						faults.Add(at + "the line is not " + line + " pixels wide.");
					if (run.Any(x => on(x, line)))
						faults.Add(at + "the line is wider than " + line + " pixels.");
					if (!Enumerable.Range(0, radius).Any(y => on(0, y)))
						faults.Add(at + "the left side is joined to another button and its corners are not square.");
					if (Enumerable.Range(0, radius - 3).Any(y => on(size.Width - 1, y)))
						faults.Add(at + "the right corners are not rounded.");
				}
			}
			return faults;
		}

		/// <summary>The folder a picture of each step is saved in, to be looked at, when the environment names one.</summary>
		static readonly string PictureFolder = Environment.GetEnvironmentVariable("X360CE_TEST_PICTURES");

		/// <summary>Saves a picture in <see cref="PictureFolder"/>, four times as large, when the environment names one.</summary>
		static void SavePicture(Bitmap picture, string name)
		{
			if (string.IsNullOrEmpty(PictureFolder))
				return;
			Directory.CreateDirectory(PictureFolder);
			using (var large = new Bitmap(picture.Width * 4, picture.Height * 4))
			{
				using (var g = System.Drawing.Graphics.FromImage(large))
				{
					g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
					g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
					g.DrawImage(picture, new Rectangle(0, 0, large.Width, large.Height));
				}
				large.Save(Path.Combine(PictureFolder, name + ".png"), ImageFormat.Png);
			}
		}

		/// <summary>Faults of one kind of control's focus mark in one theme.</summary>
		static List<string> Check(Case test, ThemeType theme)
		{
			var faults = new List<string>();
			var at = theme + " " + test.Name + ": ";
			using (var form = new Form { ClientSize = new Size(Pixels(420), Pixels(200)), StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
			{
				var control = test.Make(form);
				var other = new TextBox { Location = new Point(20, Pixels(160)), Width = Pixels(100) };
				form.Controls.Add(other);
				form.Show();
				FormsTheme.SetTheme(theme);
				FormsTheme.Apply(form);
				ShowCues(form);
				var imager = test.Name == "Mapping box lit" ? Light((ComboBox)control) : null;
				other.Focus();
				Application.DoEvents();
				var before = Picture(control);
				control.Focus();
				Application.DoEvents();
				if (!control.Focused || !(bool)ShowFocusCues.GetValue(control, null))
				{
					faults.Add(at + "the control " + (control.Focused ? "has the focus without its cues" : "did not take the focus") + ", so this proves nothing.");
					return faults;
				}
				var after = Picture(control);
				SavePicture(after, "focus-mark-" + theme + "-" + test.Name.Replace(" ", "-").Replace((char)39, '-'));
				try
				{
					faults.AddRange(Compare(test, control, before, after).Select(x => at + x));
				}
				finally
				{
					before.Dispose();
					after.Dispose();
					if (imager != null)
						imager.Dispose();
				}
			}
			return faults;
		}

		/// <summary>Shows the focus cues, as pressing a key does, of a control and of everything on it.</summary>
		static void ShowCues(Control control)
		{
			SendMessage(control.Handle, WM_UPDATEUISTATE, (IntPtr)(((UISF_HIDEFOCUS | UISF_HIDEACCEL) << 16) | UIS_CLEAR), IntPtr.Zero);
			foreach (Control child in control.Controls)
				ShowCues(child);
		}

		/// <summary>Lights a mapping box as the program does, in the colour of the state the pointer gives it; the lit box is drawn until the imager is disposed.</summary>
		static PadControlImager Light(ComboBox box)
		{
			var imager = new PadControlImager();
			typeof(PadControlImager).GetMethod("SetBoxColor", BindingFlags.Instance | BindingFlags.NonPublic)
				.Invoke(imager, new object[] { box, PadControlImager.LightColor(NavImageType.Over) });
			return imager;
		}

		static Bitmap Picture(Control control)
		{
			var picture = new Bitmap(control.Width, control.Height);
			control.DrawToBitmap(picture, new Rectangle(Point.Empty, control.Size));
			return picture;
		}

		static IEnumerable<string> Compare(Case test, Control control, Bitmap before, Bitmap after)
		{
			var line = Math.Max(1, (int)Math.Floor(ControlsHelper.DpiScale));
			var radius = Pixels(4);
			var band = line * 3;
			var elsewhere = test.Elsewhere(control);
			var selection = FormsTheme.GetColor("SelectedBackground");
			var colour = test.Colour(control);
			var changed = new List<Point>();
			for (var y = 0; y < after.Height; y++)
				for (var x = 0; x < after.Width; x++)
					if (before.GetPixel(x, y).ToArgb() != after.GetPixel(x, y).ToArgb())
						changed.Add(new Point(x, y));
			if (changed.Count == 0)
			{
				yield return "no focus mark is drawn.";
				yield break;
			}
			var mark = test.Mark != null ? test.Mark(control)
				: Rectangle.FromLTRB(changed.Min(p => p.X), changed.Min(p => p.Y), changed.Max(p => p.X) + 1, changed.Max(p => p.Y) + 1);
			Func<Point, bool> onLine = p => mark.Contains(p) && (p.X - mark.Left < band || mark.Right - 1 - p.X < band || p.Y - mark.Top < band || mark.Bottom - 1 - p.Y < band);
			Func<Point, bool> exempt = p => elsewhere.Any(r => r.Contains(p));
			var stray = changed.Where(p => !exempt(p) && !onLine(p)).ToList();
			if (stray.Count > 0)
				yield return stray.Count + " pixels change away from the mark's line, the first at " + stray[0] + ": a rectangle of Windows Forms' own.";
			var outline = changed.Where(p => !exempt(p) && onLine(p) && after.GetPixel(p.X, p.Y).ToArgb() == selection.ToArgb()).ToList();
			if (outline.Count > 0)
				yield return outline.Count + " pixels of the mark's line are in the selection colour, the first at " + outline[0] + ".";
			var top = Enumerable.Range(mark.Left + radius + 2, Math.Max(0, mark.Width - radius * 2 - 4))
				.Where(x => !elsewhere.Any(r => r.Top <= mark.Top && mark.Top < r.Bottom && r.Left <= x && x < r.Right)).ToList();
			var dots = top.Where(x => before.GetPixel(x, mark.Top).ToArgb() != after.GetPixel(x, mark.Top).ToArgb()).ToList();
			if (top.Count == 0 || dots.Count < top.Count * 0.2 || dots.Count > top.Count * 0.8)
				yield return "the top of the mark has " + dots.Count + " dots in " + top.Count + " pixels, not a dotted line.";
			var strength = 0.0;
			foreach (var x in dots)
			{
				var face = before.GetPixel(x, mark.Top);
				var shown = after.GetPixel(x, mark.Top);
				double mix;
				if (!Mixed(face, shown, colour, out mix))
				{
					yield return "a dot on the top of the mark at " + x + " is " + shown + ", not " + colour + " over " + face + ".";
					break;
				}
				strength = Math.Max(strength, mix);
			}
			if (dots.Count > 0 && strength < 0.5)
				yield return "no dot on the top of the mark is as strong as half of " + colour + ".";
			var run = 0;
			foreach (var x in top)
			{
				run = dots.Contains(x) ? run + 1 : 0;
				if (run > line * 2)
				{
					yield return "the top of the mark is not dotted: a dot is more than " + line * 2 + " wide at " + x + ".";
					break;
				}
			}
			var square = changed.Any(p => p.X == mark.Left && p.Y >= mark.Top && p.Y < mark.Top + radius);
			if (test.JoinedLeft && !square)
				yield return "the left side stands against another button, and its corners there are not square.";
			if (!test.JoinedLeft && changed.Any(p => !exempt(p) && p.X == mark.Left && p.Y >= mark.Top && p.Y < mark.Top + radius - 3))
				yield return "the left corners are not rounded.";
			if (changed.Any(p => !exempt(p) && p.X == mark.Right - 1 && p.Y >= mark.Top && p.Y < mark.Top + radius - 3))
				yield return "the right corners are not rounded.";
		}

		/// <summary>
		/// Whether a pixel is a face's with a colour laid over it, the same share of the way to the colour in every channel, as
		/// a line drawn smoothly over it is; and how much of the colour it has.
		/// </summary>
		static bool Mixed(Color face, Color shown, Color mark, out double mix)
		{
			var gap = new[] { mark.R - face.R, mark.G - face.G, mark.B - face.B };
			var moved = new[] { shown.R - face.R, shown.G - face.G, shown.B - face.B };
			var main = Array.IndexOf(gap, gap.OrderByDescending(Math.Abs).First());
			mix = 1;
			if (Math.Abs(gap[main]) < 8)
				return true;
			var share = moved[main] / (double)gap[main];
			mix = share;
			return Enumerable.Range(0, 3).All(i => Math.Abs(moved[i] - share * gap[i]) <= 16);
		}
	}
}
