using JocysCom.ClassLibrary.Controls.Themes;
using SharpDX.XInput;
using System;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using x360ce.Engine;

namespace x360ce.App
{
	public class ImageInfo
	{
		public ImageInfo(MapCode code, Control label, Control control, GamepadButtonFlags button = GamepadButtonFlags.None)
		{
			Label = label;
			Control = control;
			Button = button;
			Code = code;
		}

		/// <summary>
		/// Whether the controller is given something for this part now: a button pressed or a D-Pad direction held, or a
		/// trigger, a stick axis or a stick direction that moved within the last <see cref="x360ce.App.Controls.InputChips.HoldMs"/>. Set from the
		/// controller's output (<see cref="x360ce.App.Controls.PadControlImager.DrawState"/>), so it is the same whatever its box
		/// holds, a control or a formula; its name, its box and its mark are lit green by it.
		/// </summary>
		public bool Active;

		/// <summary>When and from where a trigger, a stick axis or a stick direction last moved, which lights it as a source's axis is lit.</summary>
		public readonly x360ce.App.Controls.AxisMotion Motion = new x360ce.App.Controls.AxisMotion();

		/// <summary>What this control maps, in words: "D-Pad Up", "Left Thumb Axis X".</summary>
		/// <remarks>
		/// A combo box reports its selected text as its accessible name, so every mapping control
		/// announced what it currently held instead of what it sets. Two of them answered to the
		/// name of a different control and five answered to the same one, which is enough for a
		/// screen reader or an assistant to change the wrong mapping, and the name moved every time
		/// a mapping changed. The map code is the part that never moves, so the name comes from it.
		/// </remarks>
		public string Name => GetName(Code);

		/// <summary>Turn a map code into the words a person would use for it.</summary>
		public static string GetName(MapCode code)
		{
			var text = code.ToString();
			var sb = new StringBuilder(text.Length + 8);
			foreach (var c in text)
			{
				if (char.IsUpper(c) && sb.Length > 0)
					sb.Append(' ');
				sb.Append(c);
			}
			// "D Pad" is one term rather than two words.
			return sb.Replace("D Pad", "D-Pad").ToString();
		}

		/// <summary>Whether this part's box maps something, a control or a formula; an empty box maps nothing.</summary>
		public bool IsMapped
		{
			get
			{
				var box = Control as ComboBox;
				return box == null || !string.IsNullOrEmpty(box.Text);
			}
		}

		/// <summary>The emulated controller's value for this part, the one the controller picture is drawn from.</summary>
		/// <returns>
		/// A trigger 0 to 255; a stick axis -32768 to 32767; a stick direction the axis while it points that way, otherwise 0;
		/// the D-Pad its directions added up, up 1, down 2, left 4 and right 8, as XInput holds them; a button 1 while pressed,
		/// otherwise 0. Always 0 for a part whose box maps nothing, even when another box moves the same stick: a stick's
		/// right reads 0 while only its X axis is mapped.
		/// </returns>
		public int GetValue(Gamepad gp)
		{
			if (!IsMapped)
				return 0;
			switch (Code)
			{
				case MapCode.LeftTrigger: return gp.LeftTrigger;
				case MapCode.RightTrigger: return gp.RightTrigger;
				case MapCode.LeftThumbAxisX: return gp.LeftThumbX;
				case MapCode.LeftThumbAxisY: return gp.LeftThumbY;
				case MapCode.RightThumbAxisX: return gp.RightThumbX;
				case MapCode.RightThumbAxisY: return gp.RightThumbY;
				case MapCode.LeftThumbRight: return Math.Max((int)gp.LeftThumbX, 0);
				case MapCode.LeftThumbLeft: return Math.Min((int)gp.LeftThumbX, 0);
				case MapCode.LeftThumbUp: return Math.Max((int)gp.LeftThumbY, 0);
				case MapCode.LeftThumbDown: return Math.Min((int)gp.LeftThumbY, 0);
				case MapCode.RightThumbRight: return Math.Max((int)gp.RightThumbX, 0);
				case MapCode.RightThumbLeft: return Math.Min((int)gp.RightThumbX, 0);
				case MapCode.RightThumbUp: return Math.Max((int)gp.RightThumbY, 0);
				case MapCode.RightThumbDown: return Math.Min((int)gp.RightThumbY, 0);
				case MapCode.DPad: return (int)(gp.Buttons & DPadButtons);
				default: return Button != GamepadButtonFlags.None && (gp.Buttons & Button) != 0 ? 1 : 0;
			}
		}

		const GamepadButtonFlags DPadButtons = GamepadButtonFlags.DPadUp | GamepadButtonFlags.DPadDown
			| GamepadButtonFlags.DPadLeft | GamepadButtonFlags.DPadRight;

		/// <summary>Writes this part's value under its name, only when it differs from the value written there last.</summary>
		public void ShowValue(Gamepad gp)
		{
			ShowValueColor();
			var value = GetValue(gp);
			if (ValueLabel == null || value == _ShownValue)
				return;
			_ShownValue = value;
			ValueLabel.Text = value.ToString(CultureInfo.InvariantCulture);
		}

		/// <summary>
		/// Colours the value under the name: green for a part that is mapped, the theme's grey text for one whose box maps
		/// nothing. The label is touched only when the part's box was filled or emptied since.
		/// </summary>
		/// <param name="force">Colour it again, as when the theme changed.</param>
		public void ShowValueColor(bool force = false)
		{
			var mapped = IsMapped;
			if (ValueLabel == null || !force && mapped == _ShownMapped)
				return;
			_ShownMapped = mapped;
			ValueLabel.ForeColor = mapped ? AppHelper.VirtualOutputColor : MutedColor(ValueLabel);
		}

		/// <summary>The text colour of the control's surroundings, faded two thirds towards what it stands on: grey in either theme, and readable on it.</summary>
		static System.Drawing.Color MutedColor(System.Windows.Forms.Control control)
		{
			var back = System.Drawing.Color.Empty;
			for (var c = control.Parent; c != null && back.IsEmpty; c = c.Parent)
				if (c.BackColor.A == 255)
					back = c.BackColor;
			var fore = control.Parent == null ? control.ForeColor : control.Parent.ForeColor;
			if (back.IsEmpty)
				back = System.Drawing.SystemColors.Control;
			Func<int, int, int> mix = (f, b) => (f * 2 + b) / 3;
			return System.Drawing.Color.FromArgb(mix(fore.R, back.R), mix(fore.G, back.G), mix(fore.B, back.B));
		}

		/// <summary>The value the label shows, which is 0 until the first other value arrives.</summary>
		int _ShownValue;

		/// <summary>Whether the label was coloured for a mapped part, which is how it starts.</summary>
		bool _ShownMapped = true;

		public Control Label { get; set; }

		/// <summary>The small number under <see cref="Label"/>, which shows <see cref="GetValue"/>.</summary>
		public Label ValueLabel { get; set; }

		public Control Control { get; set; }
		public GamepadButtonFlags Button { get; set; }
		public MapCode Code { get; set; }
	}
}
