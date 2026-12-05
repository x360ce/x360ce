using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace x360ce.App
{
	/// <summary>
	/// A slider's value shown, in its unit, in the read-only box beside it, which a click turns into a box the person types the
	/// value in.
	/// </summary>
	/// <remarks>
	/// The value is typed in the unit the box shows, with or without the unit. Enter, or leaving the box, moves the slider, so
	/// the slider's ValueChanged handlers and the setting bound to it run as for a slider move; a value out of the slider's range
	/// is taken as the nearest end of it. Escape, or a text that is no number, leaves the slider as it is. While the box is typed
	/// in, a slider that moves does not change its text. Until it is clicked the box is read-only, so the theme draws it as a box
	/// that cannot be changed, and as one that can be changed while it is typed in.
	/// </remarks>
	public sealed class SliderValueBox
	{
		SliderValueBox(TrackBar slider, TextBox box, string format, int unitsPerStep, string zeroText)
		{
			var at = format.IndexOf("{0}", StringComparison.Ordinal);
			if (at < 0)
				throw new ArgumentException("The format has no {0} for the value.", nameof(format));
			if (unitsPerStep < 1)
				throw new ArgumentOutOfRangeException(nameof(unitsPerStep));
			_Slider = slider;
			_Box = box;
			_Format = format;
			_Prefix = format.Substring(0, at).Trim();
			_Suffix = format.Substring(at + 3).Trim();
			_UnitsPerStep = unitsPerStep;
			_ZeroText = zeroText;
			box.ReadOnly = true;
			slider.ValueChanged += (s, e) => Show();
			box.MouseUp += Box_MouseUp;
			box.KeyDown += Box_KeyDown;
			box.LostFocus += (s, e) => End(true);
			Show();
		}

		static readonly ConditionalWeakTable<TextBox, SliderValueBox> Attached = new ConditionalWeakTable<TextBox, SliderValueBox>();

		readonly TrackBar _Slider;
		readonly TextBox _Box;
		readonly string _Format;
		readonly string _Prefix;
		readonly string _Suffix;
		readonly int _UnitsPerStep;
		readonly string _ZeroText;
		bool _Editing;

		/// <summary>Shows a slider's value in a box beside it, which the person can click to type the value in.</summary>
		/// <param name="slider">The slider whose value is shown and set.</param>
		/// <param name="box">The box beside the slider, which becomes read-only.</param>
		/// <param name="format">How the value is shown, with {0} for it, such as "{0} %". It is typed in the same unit.</param>
		/// <param name="unitsPerStep">How many of the format's units one step of the slider is.</param>
		/// <param name="zeroText">What the box shows, and takes, for a slider at 0, when it is not the number.</param>
		public static SliderValueBox Attach(TrackBar slider, TextBox box, string format, int unitsPerStep = 1, string zeroText = null)
		{
			if (Of(box) != null)
				throw new ArgumentException("The box already shows a slider's value.", nameof(box));
			var attached = new SliderValueBox(slider, box, format, unitsPerStep, zeroText);
			Attached.Add(box, attached);
			return attached;
		}

		/// <summary>The helper attached to a box, or null.</summary>
		public static SliderValueBox Of(TextBox box)
		{
			SliderValueBox attached;
			return Attached.TryGetValue(box, out attached) ? attached : null;
		}

		/// <summary>Whether the box is being typed in.</summary>
		public bool Editing
		{
			get { return _Editing; }
		}

		/// <summary>Shows the slider's value, unless the box is being typed in.</summary>
		void Show()
		{
			if (_Editing)
				return;
			var value = _Slider.Value;
			var text = value == 0 && _ZeroText != null
				? _ZeroText
				: string.Format(CultureInfo.CurrentCulture, _Format, value * _UnitsPerStep);
			if (_Box.Text != text)
				_Box.Text = text;
		}

		/// <summary>Lets the person type the value, with the box's text selected.</summary>
		void Begin()
		{
			if (_Editing || !_Box.Enabled || !_Slider.Enabled)
				return;
			_Editing = true;
			_Box.ReadOnly = false;
			if (!_Box.Focused)
				_Box.Focus();
			_Box.SelectAll();
		}

		/// <summary>Ends the typing, moving the slider to the value typed when applying, and shows the slider's value.</summary>
		void End(bool apply)
		{
			if (!_Editing)
				return;
			var text = _Box.Text;
			_Editing = false;
			_Box.ReadOnly = true;
			int steps;
			if (apply && TryRead(text, out steps) && steps != _Slider.Value)
				_Slider.Value = steps;
			Show();
		}

		/// <summary>A click: the left button let go over the box.</summary>
		void Box_MouseUp(object sender, MouseEventArgs e)
		{
			if (e.Button == MouseButtons.Left && _Box.ClientRectangle.Contains(e.Location))
				Begin();
		}

		void Box_KeyDown(object sender, KeyEventArgs e)
		{
			if (!_Editing || (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape))
				return;
			e.Handled = true;
			e.SuppressKeyPress = true;
			End(e.KeyCode == Keys.Enter);
		}

		/// <summary>Reads the value typed as steps of the slider, held to its range, or false when the text is no number.</summary>
		bool TryRead(string text, out int steps)
		{
			steps = 0;
			var s = (text ?? "").Trim();
			double number = 0;
			var isZeroText = _ZeroText != null && string.Equals(s, _ZeroText.Trim(), StringComparison.CurrentCultureIgnoreCase);
			if (!isZeroText)
			{
				if (_Prefix.Length > 0 && s.StartsWith(_Prefix, StringComparison.CurrentCultureIgnoreCase))
					s = s.Substring(_Prefix.Length).Trim();
				if (_Suffix.Length > 0 && s.EndsWith(_Suffix, StringComparison.CurrentCultureIgnoreCase))
					s = s.Substring(0, s.Length - _Suffix.Length).Trim();
				if (!double.TryParse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out number)
					|| double.IsNaN(number) || double.IsInfinity(number))
					return false;
			}
			var value = Math.Round(number / _UnitsPerStep, MidpointRounding.AwayFromZero);
			steps = (int)Math.Max(_Slider.Minimum, Math.Min(_Slider.Maximum, value));
			return true;
		}
	}
}
