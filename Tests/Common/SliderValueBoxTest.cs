// @under-test: App.v4/Common/SliderValueBox.cs, App.v4/Common/DeadZoneControlsLink.cs, App.v4/Controls/PadControl.cs, App.v4/Controls/AxisMapUserControl.cs, App.v4/Controls/AxisToButtonUserControl.cs, App.v4/Controls/MouseStickUserControl.cs
// @area: ui   @layer: unit
using JocysCom.ClassLibrary.Controls.Themes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using x360ce.App;
using x360ce.App.Controls;
using x360ce.Engine;

namespace x360ce.Tests
{
	/// <summary>
	/// The read-only box beside a slider shows the slider's value in its unit, and a click on it lets the person type the value
	/// in that unit: Enter or leaving the box moves the slider, Escape or a text that is no number leaves it as it is.
	/// </summary>
	[TestClass]
	public class SliderValueBoxTest
	{
		const int WM_KEYDOWN = 0x0100;
		const int WM_KEYUP = 0x0101;
		const int WM_KILLFOCUS = 0x0008;

		[DllImport("user32.dll")]
		static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

		/// <summary>A slider and the box beside it, on a form as a page holds them.</summary>
		sealed class Pair : IDisposable
		{
			public Pair(string format = "{0} %", int unitsPerStep = 1, string zeroText = null, int minimum = 0, int maximum = 100, int value = 50)
			{
				Form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false };
				Slider = new TrackBar { Minimum = minimum, Maximum = maximum, Value = value, Location = new Point(10, 10) };
				Box = new TextBox { ReadOnly = true, TabStop = false, Location = new Point(10, 60), Width = 80 };
				Form.Controls.Add(Slider);
				Form.Controls.Add(Box);
				Helper = SliderValueBox.Attach(Slider, Box, format, unitsPerStep, zeroText);
				Slider.ValueChanged += (s, e) => Changes++;
				Form.Show();
			}

			public readonly Form Form;
			public readonly TrackBar Slider;
			public readonly TextBox Box;
			public readonly SliderValueBox Helper;

			/// <summary>How many times the slider's value changed since the pair was made.</summary>
			public int Changes;

			public void Dispose()
			{
				Form.Dispose();
			}

			/// <summary>Clicks the box, as the mouse does.</summary>
			public void Click()
			{
				Ui.Click(Box, new Point(3, 3));
			}

			/// <summary>Types a text in the box.</summary>
			public void Type(string text)
			{
				Box.Text = text;
			}

			/// <summary>Clicks the box, types a text in it and presses Enter.</summary>
			public void Enter(string text)
			{
				Click();
				Type(text);
				Press(Box, Keys.Enter);
			}
		}

		static void Press(Control control, Keys key)
		{
			SendMessage(control.Handle, WM_KEYDOWN, (IntPtr)(int)key, IntPtr.Zero);
			SendMessage(control.Handle, WM_KEYUP, (IntPtr)(int)key, IntPtr.Zero);
		}

		/// <summary>Takes the focus off a control, as moving to another one does.</summary>
		static void LoseFocus(Control control)
		{
			SendMessage(control.Handle, WM_KILLFOCUS, IntPtr.Zero, IntPtr.Zero);
		}

		[TestMethod, TestCategory("ui")]
		[Description("The box shows the slider's value in the format, follows the slider, and is read-only until it is clicked")]
		public void The_box_shows_the_slider_value_and_is_read_only_at_rest()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					Assert.AreEqual("50 %", p.Box.Text);
					Assert.IsTrue(p.Box.ReadOnly, "The box can be typed in before it is clicked.");
					p.Slider.Value = 80;
					Assert.AreEqual("80 %", p.Box.Text);
					Assert.AreSame(p.Helper, SliderValueBox.Of(p.Box));
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A click lets the person type the value, and Enter moves the slider once, as a slider move does")]
		public void A_click_then_Enter_moves_the_slider()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					p.Click();
					Assert.IsTrue(p.Helper.Editing, "The click did not start the typing.");
					Assert.IsFalse(p.Box.ReadOnly, "The box cannot be typed in while it is edited.");
					p.Type("75");
					Press(p.Box, Keys.Enter);
					Assert.IsFalse(p.Helper.Editing);
					Assert.IsTrue(p.Box.ReadOnly, "The box can be typed in after Enter.");
					Assert.AreEqual(75, p.Slider.Value);
					Assert.AreEqual(1, p.Changes, "The slider's value changed once for one value typed.");
					Assert.AreEqual("75 %", p.Box.Text);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("The value typed is taken when the box is left")]
		public void Leaving_the_box_applies_the_value()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					p.Click();
					p.Type("40");
					LoseFocus(p.Box);
					Assert.AreEqual(40, p.Slider.Value);
					Assert.AreEqual("40 %", p.Box.Text);
					Assert.IsTrue(p.Box.ReadOnly);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("Escape leaves the slider and the box as they were")]
		public void Escape_cancels()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					p.Click();
					p.Type("10");
					Press(p.Box, Keys.Escape);
					Assert.AreEqual(50, p.Slider.Value);
					Assert.AreEqual(0, p.Changes);
					Assert.AreEqual("50 %", p.Box.Text);
					Assert.IsTrue(p.Box.ReadOnly);
					// Leaving the box afterwards takes nothing.
					LoseFocus(p.Box);
					Assert.AreEqual(50, p.Slider.Value);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A value out of the slider's range is held to the nearest end of it")]
		public void A_value_out_of_range_is_held_to_the_range()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair(minimum: 1, maximum: 400, value: 100))
				{
					p.Enter("999");
					Assert.AreEqual(400, p.Slider.Value);
					Assert.AreEqual("400 %", p.Box.Text);
					p.Enter("-5");
					Assert.AreEqual(1, p.Slider.Value);
					Assert.AreEqual("1 %", p.Box.Text);
					p.Enter("0");
					Assert.AreEqual(1, p.Slider.Value);
					p.Enter("1e30");
					Assert.AreEqual(1, p.Slider.Value, "A text with an exponent is no number.");
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A text that is no number puts the value back")]
		public void A_text_that_is_no_number_puts_the_old_value_back()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					foreach (var text in new[] { "abc", "", "  ", "%", "12 ms", "NaN", "Infinity", "5 5" })
					{
						p.Enter(text);
						Assert.AreEqual(50, p.Slider.Value, "'" + text + "' moved the slider.");
						Assert.AreEqual("50 %", p.Box.Text, "'" + text + "' was left in the box.");
						Assert.IsTrue(p.Box.ReadOnly);
					}
					Assert.AreEqual(0, p.Changes);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("The value is taken with its unit or without it, and a fraction to the nearest step")]
		public void The_unit_is_taken_with_or_without_it()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					p.Enter("75");
					Assert.AreEqual(75, p.Slider.Value);
					p.Enter("30%");
					Assert.AreEqual(30, p.Slider.Value);
					p.Enter("  60 %  ");
					Assert.AreEqual(60, p.Slider.Value);
					p.Enter("12.4");
					Assert.AreEqual(12, p.Slider.Value);
					p.Enter("12.5");
					Assert.AreEqual(13, p.Slider.Value);
					p.Enter("+7");
					Assert.AreEqual(7, p.Slider.Value);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A slider that counts in steps of several units takes the value in the unit the box shows")]
		public void The_value_is_typed_in_the_unit_the_box_shows_not_in_steps()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair("{0}", unitsPerStep: 4, value: 25))
				{
					Assert.AreEqual("100", p.Box.Text);
					p.Enter("200");
					Assert.AreEqual(50, p.Slider.Value);
					Assert.AreEqual("200", p.Box.Text);
					p.Enter("101");
					Assert.AreEqual(25, p.Slider.Value);
					p.Enter("102");
					Assert.AreEqual(26, p.Slider.Value);
					p.Enter("5000");
					Assert.AreEqual(100, p.Slider.Value);
					Assert.AreEqual("400", p.Box.Text);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A unit with its own spacing is taken as the box shows it, and a word the box shows for zero takes the slider to zero")]
		public void A_unit_and_a_word_for_zero_are_taken_as_shown()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair("{0}° ", zeroText: "Stop ", value: 30))
				{
					Assert.AreEqual("30° ", p.Box.Text);
					p.Enter("45°");
					Assert.AreEqual(45, p.Slider.Value);
					p.Enter("stop");
					Assert.AreEqual(0, p.Slider.Value);
					Assert.AreEqual("Stop ", p.Box.Text);
					p.Enter("20 °");
					Assert.AreEqual(20, p.Slider.Value);
					Assert.AreEqual("20° ", p.Box.Text);
				}
				using (var p = new Pair("{0} km/h ", value: 10))
				{
					p.Enter("80 km/h");
					Assert.AreEqual(80, p.Slider.Value);
					Assert.AreEqual("80 km/h ", p.Box.Text);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("While the box is typed in, a slider that moves does not change its text, and the typed value is the one applied")]
		public void The_typing_wins_over_the_slider_moving()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					p.Click();
					p.Type("33");
					p.Slider.Value = 90;
					Assert.AreEqual("33", p.Box.Text, "The slider's move rewrote the text being typed.");
					Press(p.Box, Keys.Enter);
					Assert.AreEqual(33, p.Slider.Value);
					Assert.AreEqual("33 %", p.Box.Text);
					// Cancelled, the box shows the value the slider has by then, not the value before the typing.
					p.Click();
					p.Type("5");
					p.Slider.Value = 70;
					Press(p.Box, Keys.Escape);
					Assert.AreEqual(70, p.Slider.Value);
					Assert.AreEqual("70 %", p.Box.Text);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A box or a slider that is greyed out cannot be typed in, and a box greyed out while typed in takes what was typed, as leaving it does")]
		public void A_greyed_out_box_cannot_be_typed_in()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					p.Box.Enabled = false;
					p.Click();
					Assert.IsFalse(p.Helper.Editing);
					p.Box.Enabled = true;
					p.Slider.Enabled = false;
					p.Click();
					Assert.IsFalse(p.Helper.Editing, "A box beside a greyed out slider was typed in.");
					Assert.IsTrue(p.Box.ReadOnly);
					p.Slider.Enabled = true;
					p.Click();
					p.Type("12");
					Assert.IsTrue(p.Helper.Editing);
					p.Box.Enabled = false;
					Assert.IsFalse(p.Helper.Editing);
					Assert.AreEqual(12, p.Slider.Value);
					Assert.AreEqual("12 %", p.Box.Text);
					Assert.IsTrue(p.Box.ReadOnly);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("Typed in, the box looks like any box that can be changed in the light and the dark theme, and like a read-only box again after")]
		public void The_box_looks_editable_while_typed_in_in_both_themes()
		{
			Ui.OnUiThread(() =>
			{
				try
				{
					foreach (var theme in new[] { ThemeType.Light, ThemeType.Dark })
					{
						FormsTheme.SetTheme(theme);
						using (var p = new Pair())
						{
							var editable = new TextBox { Location = new Point(120, 60), Width = 80 };
							var readOnly = new TextBox { Location = new Point(220, 60), Width = 80, ReadOnly = true };
							p.Form.Controls.Add(editable);
							p.Form.Controls.Add(readOnly);
							FormsTheme.Apply(p.Form);
							Assert.AreNotEqual(editable.BackColor, readOnly.BackColor, theme + ": the theme draws a read-only box as an editable one.");
							Assert.AreEqual(readOnly.BackColor, p.Box.BackColor, theme + ": the box at rest does not look read-only.");
							p.Click();
							Assert.AreEqual(editable.BackColor, p.Box.BackColor, theme + ": the box typed in does not look editable.");
							Assert.AreEqual(editable.ForeColor, p.Box.ForeColor, theme + ": the text typed in has another colour.");
							Press(p.Box, Keys.Escape);
							Assert.AreEqual(readOnly.BackColor, p.Box.BackColor, theme + ": the box does not look read-only again.");
						}
					}
				}
				finally
				{
					FormsTheme.SetTheme(ThemeType.Light);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A box takes one helper, and a format needs a place for the value")]
		public void A_box_has_one_helper()
		{
			Ui.OnUiThread(() =>
			{
				using (var p = new Pair())
				{
					Assert.ThrowsExactly<ArgumentException>(() => SliderValueBox.Attach(p.Slider, p.Box, "{0} %"));
					Assert.ThrowsExactly<ArgumentException>(() => SliderValueBox.Attach(new TrackBar(), new TextBox(), "no value"));
					Assert.IsNull(SliderValueBox.Of(new TextBox()));
				}
			});
		}

		/// <summary>The slider and read-only box pairs under a control, named {Name}TrackBar and {Name}TextBox in one parent.</summary>
		static List<KeyValuePair<TrackBar, TextBox>> PairsUnder(Control root)
		{
			var pairs = new List<KeyValuePair<TrackBar, TextBox>>();
			foreach (var slider in All(root).OfType<TrackBar>())
			{
				if (slider.Parent == null || !slider.Name.EndsWith("TrackBar", StringComparison.Ordinal))
					continue;
				var name = slider.Name.Substring(0, slider.Name.Length - "TrackBar".Length) + "TextBox";
				var box = slider.Parent.Controls.OfType<TextBox>().FirstOrDefault(x => x.Name == name);
				if (box != null && box.ReadOnly)
					pairs.Add(new KeyValuePair<TrackBar, TextBox>(slider, box));
			}
			return pairs;
		}

		static IEnumerable<Control> All(Control root)
		{
			foreach (Control child in root.Controls)
			{
				yield return child;
				foreach (var below in All(child))
					yield return below;
			}
		}

		/// <summary>Clicks a pair's box, types the text the box showed at the slider's top, and checks the slider is back there.</summary>
		static void AssertRoundTrip(KeyValuePair<TrackBar, TextBox> pair, string where)
		{
			var slider = pair.Key;
			var box = pair.Value;
			var helper = SliderValueBox.Of(box);
			Assert.IsNotNull(helper, where + ": " + box.Name + " has no SliderValueBox.");
			slider.Enabled = true;
			box.Enabled = true;
			var top = slider.Maximum;
			var start = slider.Value;
			slider.Value = top;
			var atTop = box.Text;
			slider.Value = slider.Minimum;
			Assert.AreNotEqual(atTop, box.Text, where + ": " + box.Name + " does not follow its slider.");
			Ui.Click(box, new Point(3, 3));
			Assert.IsTrue(helper.Editing, where + ": a click on " + box.Name + " does not start the typing.");
			box.Text = atTop;
			Press(box, Keys.Enter);
			Assert.AreEqual(top, slider.Value, where + ": '" + atTop + "' typed in " + box.Name + " did not move its slider to the top.");
			Assert.AreEqual(atTop, box.Text, where + ": " + box.Name + " reads differently after the value is typed in.");
			Assert.IsTrue(box.ReadOnly, where + ": " + box.Name + " stays editable.");
			slider.Value = start;
		}

		/// <summary>The controller page as the main window makes it, on a form shown off the screen.</summary>
		static void OnPad(Action<Form, PadControl> test)
		{
			Ui.OnUiThread(() =>
			{
				using (var form = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, -3000), ShowInTaskbar = false })
				using (var page = new PadControl(MapTo.Controller1))
				{
					page.Dock = DockStyle.Fill;
					form.ClientSize = page.Size;
					form.Controls.Add(page);
					page.InitPadControl();
					form.Show();
					// The Wheel and Mouse pages are shown for a wheel and a mouse only, and no device is selected here.
					foreach (var tab in new[] { page.WheelTabPage, page.MouseTabPage })
						if (!page.PadTabControl.TabPages.Contains(tab))
							page.PadTabControl.TabPages.Add(tab);
					Application.DoEvents();
					test(form, page);
				}
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("Every slider on the controller's pages that has a read-only box beside it has the helper on it: the pad's own, the axis, button and mouse rows")]
		public void Every_slider_box_on_the_pad_pages_has_the_helper()
		{
			OnPad((form, page) =>
			{
				var pairs = PairsUnder(page);
				var padOwn = new[]
				{
					"AxisToDPadDeadZone", "AxisToDPadOffset", "ForceOverall", "ForceSpringStrength", "ForceSpringCentre", "ForceSpringPeak",
					"ForceSpringLightening", "ForceSpringDamping", "ForceSpringSpeed", "ForceSpringFriction", "LeftMotorStrength",
					"RightMotorStrength", "LeftMotorTest", "RightMotorTest", "LeftMotorPeriod", "RightMotorPeriod",
				};
				foreach (var name in padOwn)
					Assert.IsTrue(pairs.Any(x => x.Key.Name == name + "TrackBar" && x.Value.FindForm() == form),
						name + " has no slider and box pair on the pad.");
				// The rows the pad holds: six axes with three sliders each, fourteen buttons and two sticks with four.
				Assert.AreEqual(6 * 3, pairs.Count(x => FindOwner<AxisMapUserControl>(x.Key) != null), "The axis rows' sliders with a box.");
				Assert.AreEqual(14, pairs.Count(x => FindOwner<AxisToButtonUserControl>(x.Key) != null), "The button rows' sliders with a box.");
				Assert.AreEqual(2 * 4, pairs.Count(x => FindOwner<MouseStickUserControl>(x.Key) != null), "The mouse sticks' sliders with a box.");
				foreach (var pair in pairs)
					Assert.IsNotNull(SliderValueBox.Of(pair.Value), pair.Value.Name + " beside " + pair.Key.Name + " has no SliderValueBox.");
			});
		}

		static T FindOwner<T>(Control control) where T : Control
		{
			for (var c = control.Parent; c != null; c = c.Parent)
			{
				var owner = c as T;
				if (owner != null)
					return owner;
			}
			return null;
		}

		[TestMethod, TestCategory("ui")]
		[Description("On each real pair, a click and the value the box showed at the top of its slider, typed in, moves the slider to the top")]
		public void Each_pair_on_the_pad_pages_moves_its_slider_from_a_typed_value()
		{
			OnPad((form, page) =>
			{
				var tested = 0;
				foreach (var pair in PairsUnder(page))
				{
					// Moving a test slider sends vibration to the controller the main window selected.
					if (pair.Key.Name.EndsWith("MotorTestTrackBar"))
						continue;
					AssertRoundTrip(pair, FindOwner<AxisMapUserControl>(pair.Key) != null ? "axis row" : "pad");
					tested++;
				}
				Assert.IsTrue(tested >= 50, "Only " + tested + " pairs were tried.");
			});
		}

		[TestMethod, TestCategory("ui")]
		[Description("A period typed in milliseconds sets the slider in steps of 4, and the box reads back the milliseconds")]
		public void The_motor_period_is_typed_in_milliseconds()
		{
			OnPad((form, page) =>
			{
				var slider = page.LeftMotorPeriodTrackBar;
				var box = (TextBox)page.Controls.Find("LeftMotorPeriodTextBox", true).Single();
				slider.Value = 10;
				Assert.AreEqual("40", box.Text);
				Ui.Click(box, new Point(3, 3));
				box.Text = "100";
				Press(box, Keys.Enter);
				Assert.AreEqual(25, slider.Value);
				Assert.AreEqual("100", box.Text);
			});
		}
	}
}
